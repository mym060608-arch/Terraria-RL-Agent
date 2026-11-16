"""仅标准库的本机只读客户端：python -m rl_agent.tcp_client。"""
from __future__ import annotations

import json
import math
import re
import socket
import struct
import time
from dataclasses import dataclass

from .observation_layout import DIMENSION, FIELDS, SCHEMA

MAX_BODY = 65536


class ProtocolError(Exception):
    pass


class ConnectionError(Exception):
    pass


class BridgeTimeout(ConnectionError):
    pass


def frame(kind: int, request_id: int, payload: bytes = b"", version: int = 1) -> bytes:
    body = struct.pack("!BBI", version, kind, request_id) + payload
    if len(body) > MAX_BODY:
        raise ProtocolError("invalid_length")
    return struct.pack("!I", len(body)) + body


def receive(sock: socket.socket, deadline: float, expected_version: int = 1) -> tuple[int, int, bytes]:
    def exact(size: int) -> bytes:
        data = bytearray()
        while len(data) < size:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise BridgeTimeout("response_timeout")
            sock.settimeout(remaining)
            block = sock.recv(size - len(data))
            if not block:
                raise ConnectionError("peer_closed_or_truncated")
            data.extend(block)
        return bytes(data)

    length, = struct.unpack("!I", exact(4))
    if not 6 <= length <= MAX_BODY:
        raise ProtocolError("invalid_length")
    body = exact(length)
    version, kind, request_id = struct.unpack("!BBI", body[:6])
    if version != expected_version:
        raise ProtocolError("unsupported_version")
    return kind, request_id, body[6:]


@dataclass(frozen=True)
class Observation:
    metadata: dict
    values: tuple[float, ...]
    sequence_state: str


def decode_snapshot(payload: bytes) -> tuple[dict, tuple[float, ...]]:
    def unique(pairs):
        result = {}
        for key, value in pairs:
            if key in result:
                raise ProtocolError("duplicate_json_key")
            result[key] = value
        return result

    try:
        length, = struct.unpack("!I", payload[:4])
        if len(payload) != 4 + length + 4 * DIMENSION:
            raise ProtocolError("invalid_snapshot_length")
        m = json.loads(payload[4:4+length].decode("utf-8"), object_pairs_hook=unique,
                       parse_constant=lambda _: (_ for _ in ()).throw(ProtocolError("non_finite_json")))
        if not isinstance(m, dict) or m.get("schema_version") != SCHEMA or m.get("dtype") != "float32-be":
            raise ProtocolError("incompatible_schema_or_dtype")
        if "target_identity" not in m:
            raise ProtocolError("missing_target_identity")
        if not isinstance(m.get("transport_instance_id"), str) or not re.fullmatch(r"[0-9a-f]{32}", m["transport_instance_id"]):
            raise ProtocolError("invalid_transport_instance")
        if type(m.get("dimension")) is not int or m["dimension"] != DIMENSION:
            raise ProtocolError("invalid_dimension")
        expected = [dict(name=n, offset=o, length=l) for n, o, l in FIELDS]
        if m.get("fields") != expected:
            raise ProtocolError("invalid_field_order")
        if any(type(f.get(k)) is not int for f in m["fields"] for k in ("offset", "length")):
            raise ProtocolError("invalid_field_type")
        for key, maximum in (("world_session_id", 2**64-1), ("sample_sequence", 2**64-1), ("game_tick", 2**32-1)):
            if type(m.get(key)) is not int or not 0 <= m[key] <= maximum:
                raise ProtocolError("invalid_metadata_integer")
        for key in ("sample_usable", "profile_matches", "capture_fault"):
            if type(m.get(key)) is not bool:
                raise ProtocolError("invalid_metadata_boolean")
        center = m.get("player_center_world")
        if not isinstance(center, list) or len(center) != 2 or any(type(x) not in (int, float) or not math.isfinite(x) for x in center):
            raise ProtocolError("invalid_center")
        if not isinstance(m.get("active_profile_id"), str) or (m.get("target_identity") is not None and not isinstance(m["target_identity"], str)):
            raise ProtocolError("invalid_identity")
        reasons = m.get("invalid_reasons")
        if not isinstance(reasons, list) or len(reasons) != 9 or any(not isinstance(x, str) for x in reasons):
            raise ProtocolError("invalid_reasons")
        values = struct.unpack(f"!{DIMENSION}f", payload[4+length:])
        if not all(map(math.isfinite, values)):
            raise ProtocolError("non_finite_vector")
        if any(x not in (0.0, 1.0) for x in values[2746:]):
            raise ProtocolError("invalid_validity")
        if m["sample_usable"] and (not all(values[2746:]) or not m["profile_matches"] or not m["world_session_id"] or not m["sample_sequence"]):
            raise ProtocolError("inconsistent_usable")
        return m, values
    except (ValueError, TypeError, KeyError, struct.error, OverflowError, RecursionError) as exc:
        raise ProtocolError("malformed_snapshot") from exc


class BridgeClient:
    """单线程、单个在途请求；重连保留最后 session/seq，绝不自动重试请求。"""
    def __init__(self, port: int = 7778, timeout: float = 3.0):
        if not math.isfinite(timeout) or timeout <= 0:
            raise ValueError("timeout must be positive and finite")
        self.port, self.timeout = port, timeout
        self.sock: socket.socket | None = None
        self.request_id = 0
        self.last_sample: tuple[str, int, int] | None = None

    def connect(self) -> None:
        self.close()
        try:
            self.sock = socket.create_connection(("127.0.0.1", self.port), self.timeout)
        except TimeoutError as exc:
            raise BridgeTimeout("connect_timeout") from exc
        except OSError as exc:
            raise ConnectionError("connect_failed") from exc

    def close(self) -> None:
        if self.sock is not None:
            self.sock.close()
            self.sock = None

    def _request(self, kind: int, data: bytes = b"", version: int = 1) -> tuple[int, bytes]:
        if self.sock is None:
            raise ConnectionError("not_connected")
        self.request_id = self.request_id % (2**32-1) + 1
        try:
            deadline = time.monotonic() + self.timeout
            self.sock.settimeout(self.timeout)
            self.sock.sendall(frame(kind, self.request_id, data, version))
            response, request_id, payload = receive(self.sock, deadline, version)
            if response == 255:
                raise ProtocolError("server: " + payload.decode("utf-8", errors="replace"))
            if request_id != self.request_id:
                raise ProtocolError("request_id_mismatch")
            return response, payload
        except TimeoutError as exc:
            self.close()
            raise BridgeTimeout("response_timeout") from exc
        except OSError as exc:
            self.close()
            raise ConnectionError("connection_lost") from exc
        except (ProtocolError, ConnectionError):
            self.close()
            raise

    def action_status(self) -> dict:
        return self._action_request(10)

    def _action_request(self, kind: int, data: dict | None = None) -> dict:
        response, payload = self._request(kind, b"" if data is None else json.dumps(data).encode(), 2)
        try:
            result = json.loads(payload)
            if response != 140 or not isinstance(result, dict) or result.get("state") not in {"idle", "received", "applied", "completed", "cancelled", "rejected"}:
                raise ValueError("invalid_action_response")
            return result
        except (ValueError, UnicodeError) as exc:
            self.close()
            raise ProtocolError("invalid_action_response") from exc

    def action(self, identity: dict, move_x: int = 0, jump: bool = False, ticks: int = 1) -> dict:
        if type(move_x) is not int or move_x not in (-1, 0, 1) or type(jump) is not bool or type(ticks) is not int or not 1 <= ticks <= 30:
            raise ValueError("invalid_action_parameters")
        return self._action_request(11, {**self._identity(identity), "move_x": move_x, "jump": jump, "ticks": ticks})

    @staticmethod
    def _identity(identity: dict) -> dict:
        return {key: identity[key] for key in ("transport_instance_id", "action_world_id")}

    def stop_action(self, identity: dict) -> dict:
        return self._action_request(12, self._identity(identity))

    def observation(self) -> Observation | None:
        kind, payload = self._request(1)
        try:
            if kind == 130 and not payload:
                return None
            if kind != 129:
                raise ProtocolError("unexpected_response")
            metadata, values = decode_snapshot(payload)
            current = metadata["transport_instance_id"], metadata["world_session_id"], metadata["sample_sequence"]
            previous = self.last_sample
            state = "first" if previous is None else "new_server" if current[0] != previous[0] else "new_session" if current[1] != previous[1] else "duplicate" if current[2] == previous[2] else "advanced"
            if previous and current[:2] == previous[:2] and current[2] < previous[2]:
                raise ProtocolError("sequence_regression")
            self.last_sample = current
            return Observation(metadata, values, state)
        except ProtocolError:
            self.close()
            raise

    def disconnect(self) -> None:
        try:
            kind, payload = self._request(2)
            if kind != 131 or payload:
                raise ProtocolError("invalid_goodbye")
        finally:
            self.close()


def main() -> None:
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--count", type=int, default=1)
    parser.add_argument("--interval", type=float, default=0.25)
    args = parser.parse_args()
    client = BridgeClient()
    try:
        client.connect()
        for i in range(args.count):
            sample = client.observation()
            print("no_snapshot" if sample is None else json.dumps({
                **{k: sample.metadata[k] for k in ("transport_instance_id", "schema_version", "world_session_id", "sample_sequence", "game_tick", "sample_usable", "invalid_reasons")},
                "dimension": len(sample.values), "sequence_state": sample.sequence_state}, ensure_ascii=False), flush=True)
            if i + 1 < args.count:
                time.sleep(args.interval)
        client.disconnect()
    except (ConnectionError, ProtocolError) as exc:
        print(type(exc).__name__ + ": " + str(exc), flush=True)
        raise SystemExit(1)
    finally:
        client.close()


if __name__ == "__main__":
    main()
