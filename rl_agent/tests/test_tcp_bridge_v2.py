"""V2（observation-v2-1）TCP 解码路径测试。

- 合成 peer 测试不启动游戏、不依赖 C# 构建：帧常量、V2 反序列化、130、序号、协议错误、V1 质量扩展。
- HostIntegrationTests 与真实 C# 编码器端到端对接（需要预构建 TcpBridge 测试宿主；DLL 缺失时跳过）。
  宿主数据是合成数据，不代表游戏内验证。
"""
import math
import socket
import struct
import subprocess
import threading
import time
import unittest
from pathlib import Path

from rl_agent import observation_v2_layout as L
from rl_agent import policy_observation as policy
from rl_agent import task_admission as admission
from rl_agent.observation_quality import QUALITY_SCHEMA
from rl_agent.tcp_client import (BridgeClient, BridgeTimeout, ConnectionError, ObservationV2,
                                 ProtocolError, decode_v2_snapshot, frame)

import test_observation_v2 as fixtures

HOST_DLL = Path(__file__).resolve().parents[2] / "terraria_mod/tests/TcpBridge.Tests/bin/Debug/net8.0/TcpBridge.Tests.dll"


class FakePeer:
    """单连接请求循环；responses 既可以是 (kind, payload)，也可以是 callable/raw bytes。"""

    def __init__(self, responses=None, delay=0.0):
        self.listener = socket.socket()
        self.listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self.listener.bind(("127.0.0.1", 0))
        self.listener.listen(1)
        self.port = self.listener.getsockname()[1]
        self.responses = list(responses or [])
        self.requests = []
        self.errors = []
        self.delay = delay
        self.thread = threading.Thread(target=self.run, daemon=True)
        self.thread.start()

    def run(self):
        try:
            with self.listener.accept()[0] as conn:
                conn.settimeout(3)

                def exact(size):
                    data = b""
                    while len(data) < size:
                        block = conn.recv(size - len(data))
                        if not block:
                            raise EOFError
                        data += block
                    return data

                while True:
                    prefix = exact(4)
                    length, = struct.unpack("!I", prefix)
                    body = exact(length)
                    version, kind, request_id = struct.unpack("!BBI", body[:6])
                    self.requests.append((version, kind, body[6:]))
                    if self.delay:
                        time.sleep(self.delay)
                    spec = self.responses.pop(0) if self.responses else (130, b"")
                    if spec is None:
                        return
                    if callable(spec):
                        spec = spec(version, kind, request_id)
                        if spec is None:
                            return
                    if isinstance(spec, tuple):
                        response_kind, payload = spec
                        conn.sendall(frame(response_kind, request_id, payload, version))
                    else:
                        conn.sendall(spec)
        except (EOFError, ConnectionResetError, BrokenPipeError, socket.timeout, OSError):
            pass
        except Exception as exc:  # pragma: no cover - 记录断言之用
            self.errors.append(exc)
        finally:
            self.listener.close()

    def close(self):
        self.listener.close()
        self.thread.join(3)
        if self.thread.is_alive():
            raise AssertionError("fake peer did not exit")
        if self.errors:
            raise AssertionError("fake peer failed: " + repr(self.errors))


def v2_payload(metadata=None, values=None, quality=None):
    quality = fixtures.default_quality() if quality is None else quality
    metadata = fixtures.v2_metadata(quality) if metadata is None else metadata
    values = fixtures.v2_values(quality) if values is None else values
    return fixtures.encode_v2(metadata, values)


def v1_payload(quality=None, values=None):
    return fixtures.encode_v1(fixtures.v1_metadata(quality),
                              fixtures.v1_values() if values is None else values)


class V2ClientTests(unittest.TestCase):
    def make_client(self, responses, delay=0.0, timeout=1.0):
        peer = FakePeer(responses, delay=delay)
        client = BridgeClient(peer.port, timeout)
        client.connect()
        self.addCleanup(peer.close)
        self.addCleanup(client.close)
        return peer, client

    def test_v2_round_trip_and_request_shape(self):
        peer, client = self.make_client([(132, v2_payload())])
        snapshot = client.observation_v2()
        self.assertIsInstance(snapshot, ObservationV2)
        self.assertEqual(snapshot.sequence_state, "first")
        self.assertEqual(snapshot.metadata["schema_version"], L.SCHEMA)
        self.assertEqual(len(snapshot.values), L.DIMENSION)
        self.assertTrue(all(type(value) is float for value in snapshot.values))
        self.assertIsNotNone(snapshot.quality)
        self.assertEqual(snapshot.quality.group("player").read_status, "ok")
        self.assertEqual(peer.requests, [(1, 3, b"")])

    def test_no_snapshot_and_unexpected_response(self):
        peer, client = self.make_client([(130, b"")])
        self.assertIsNone(client.observation_v2())
        self.assertEqual(peer.requests, [(1, 3, b"")])

        peer, client = self.make_client([(129, v1_payload())])
        with self.assertRaises(ProtocolError) as raised:
            client.observation_v2()
        self.assertEqual(str(raised.exception), "unexpected_response")
        self.assertIsNone(client.sock)

        _peer, client = self.make_client([(130, b"x")])
        with self.assertRaises(ProtocolError):
            client.observation_v2()
        self.assertIsNone(client.sock)

    def test_server_error_and_request_id_mismatch(self):
        def wrong_id(version, kind, request_id):
            return frame(132, request_id + 1, v2_payload(), version)
        _peer, client = self.make_client([wrong_id])
        with self.assertRaises(ProtocolError) as raised:
            client.observation_v2()
        self.assertEqual(str(raised.exception), "request_id_mismatch")
        self.assertIsNone(client.sock)

        _peer, client = self.make_client([(255, b"unsupported_v2")])
        with self.assertRaises(ProtocolError) as raised:
            client.observation_v2()
        self.assertIn("unsupported_v2", str(raised.exception))
        self.assertIsNone(client.sock)

    def test_sequence_states_and_regression(self):
        def response(sequence, transport=fixtures.TRANSPORT_ID, session=1):
            return (132, v2_payload(metadata=fixtures.v2_metadata(
                sample_sequence=sequence, world_session_id=session,
                transport_instance_id=transport)))
        peer, client = self.make_client([
            response(5), response(6), response(6), response(7),
            response(1, session=2), response(7, transport="f" * 32),
        ])
        self.assertEqual(client.observation_v2().sequence_state, "first")
        self.assertEqual(client.observation_v2().sequence_state, "advanced")
        self.assertEqual(client.observation_v2().sequence_state, "duplicate")
        self.assertEqual(client.observation_v2().sequence_state, "advanced")
        self.assertEqual(client.observation_v2().sequence_state, "new_session")
        self.assertEqual(client.observation_v2().sequence_state, "new_server")
        self.assertEqual(len(peer.requests), 6)

        _peer, client = self.make_client([response(9), response(8)])
        self.assertEqual(client.observation_v2().sequence_state, "first")
        with self.assertRaises(ProtocolError) as raised:
            client.observation_v2()
        self.assertEqual(str(raised.exception), "sequence_regression")
        self.assertIsNone(client.sock)

    def test_malformed_v2_payloads(self):
        good = v2_payload()
        values_with_nan = fixtures.v2_values()
        values_with_nan[0] = float("nan")
        cases = [
            good[:-1],
            good + b"x",
            b"",
            struct.pack("!I", len(good)) + good,
            v2_payload(values=values_with_nan),
        ]
        for case in cases:
            with self.subTest(size=len(case)):
                _peer, client = self.make_client([(132, case)])
                with self.assertRaises(ProtocolError):
                    client.observation_v2()
                self.assertIsNone(client.sock)

    def test_v2_response_with_v1_payload_rejected(self):
        _peer, client = self.make_client([(132, v1_payload())])
        with self.assertRaises(ProtocolError):
            client.observation_v2()
        self.assertIsNone(client.sock)

    def test_timeout_and_connection_loss(self):
        _peer, client = self.make_client([(130, b"")], delay=0.3, timeout=0.1)
        with self.assertRaises(BridgeTimeout):
            client.observation_v2()
        self.assertIsNone(client.sock)

        _peer, client = self.make_client([None])
        with self.assertRaises(ConnectionError):
            client.observation_v2()
        self.assertIsNone(client.sock)


class V1QualityClientTests(unittest.TestCase):
    def make_client(self, responses):
        peer = FakePeer(responses)
        client = BridgeClient(peer.port, 1.0)
        client.connect()
        self.addCleanup(peer.close)
        self.addCleanup(client.close)
        return peer, client

    def test_v1_quality_extension_is_parsed_via_client(self):
        quality = fixtures.default_quality()
        peer, client = self.make_client([(129, v1_payload(quality))])
        snapshot = client.observation()
        self.assertIsNotNone(snapshot)
        self.assertEqual(snapshot.sequence_state, "first")
        self.assertIsNotNone(snapshot.quality)
        self.assertEqual(snapshot.quality.fingerprint_value, quality["fingerprint"]["value"])
        self.assertEqual(snapshot.quality.group("player").read_status, "ok")
        self.assertEqual(peer.requests, [(1, 1, b"")])

    def test_v1_without_extension_has_no_quality(self):
        _peer, client = self.make_client([(129, v1_payload())])
        snapshot = client.observation()
        self.assertIsNotNone(snapshot)
        self.assertIsNone(snapshot.quality)

    def test_v1_unsupported_quality_schema_is_protocol_error(self):
        metadata = fixtures.v1_metadata(fixtures.default_quality())
        metadata["quality_schema"] = "observation-quality-9"
        _peer, client = self.make_client([(129, fixtures.encode_v1(metadata, fixtures.v1_values()))])
        with self.assertRaises(ProtocolError) as raised:
            client.observation()
        self.assertEqual(str(raised.exception), "unsupported_quality_schema")
        self.assertIsNone(client.sock)

    def test_v2_and_v1_paths_share_sequence_tracking(self):
        peer, client = self.make_client([
            (129, v1_payload()),
            (132, v2_payload(metadata=fixtures.v2_metadata(sample_sequence=2))),
        ])
        self.assertEqual(client.observation().sequence_state, "first")
        self.assertEqual(client.observation_v2().sequence_state, "advanced")
        self.assertEqual([(version, kind) for version, kind, _payload in peer.requests],
                         [(1, 1), (1, 3)])


@unittest.skipUnless(HOST_DLL.exists(), "C# TcpBridge test host DLL not built")
class HostIntegrationTests(unittest.TestCase):
    """真实 C# 编码器 -> Python 严格解码器；只使用测试宿主的合成快照。"""

    def setUp(self):
        self.host = subprocess.Popen(["dotnet", str(HOST_DLL)], stdin=subprocess.PIPE,
                                     stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        self.port = int(self.host.stdout.readline())
        self.client = BridgeClient(self.port, 2.0)
        try:
            self.client.connect()
        except Exception:
            self.host.communicate("stop\n", timeout=3)
            raise

    def tearDown(self):
        self.client.close()
        if self.host.poll() is None:
            self.host.stdin.write("stop\n")
            self.host.stdin.flush()
        _out, err = self.host.communicate(timeout=5)
        self.assertEqual(self.host.returncode, 0, err)

    def publish(self, command):
        self.host.stdin.write(command + "\n")
        self.host.stdin.flush()
        self.assertEqual(self.host.stdout.readline().strip(), "ready")

    def test_real_csharp_v2_and_v1_payloads_decode(self):
        self.assertIsNone(self.client.observation_v2())
        self.publish("v2 7 11 true")
        snapshot = self.client.observation_v2()
        self.assertIsInstance(snapshot, ObservationV2)
        self.assertEqual(len(snapshot.values), L.DIMENSION)
        self.assertEqual(snapshot.metadata["schema_version"], L.SCHEMA)
        self.assertEqual(snapshot.metadata["world_session_id"], 7)
        self.assertEqual(snapshot.metadata["sample_sequence"], 11)
        self.assertEqual(snapshot.quality.schema, QUALITY_SCHEMA)
        self.assertEqual(snapshot.quality.group("player").read_status, "ok")
        self.assertEqual(snapshot.quality.fingerprint_value, "equipment-v1:0000")
        self.assertTrue(all(snapshot.quality.movement.field_known))
        # 同一 bundle 的 V1 路径与质量扩展
        v1 = self.client.observation()
        self.assertEqual(len(v1.values), 2755)
        self.assertIsNotNone(v1.quality)
        self.assertEqual(v1.quality.fingerprint_value, "equipment-v1:0000")
        decision = admission.evaluate(v1, "legacy-v1-1")
        self.assertTrue(decision.eligible, decision.reason_codes)
        # 合成宿主的 V1 向量所有槽位为 i/4096，因此 player_dead 非 0：
        # 严格验证合同必须拒绝（证明准入检查真实执行，而非伪造通过）。
        validation = admission.evaluate(v1, "movement-validation-1")
        self.assertFalse(validation.eligible)
        self.assertIn("player_dead", validation.reason_codes)
        # 合成宿主 V2 的 masks 全 0，因此泛化合同必须报未知必需字段。
        generalization = admission.evaluate(snapshot, "movement-generalization-1")
        self.assertFalse(generalization.eligible)
        self.assertIn("required_field_unknown:normal_run_speed_cap", generalization.reason_codes)

    def test_policy_observation_from_real_csharp_v2(self):
        self.publish("v2 1 2 true")
        snapshot = self.client.observation_v2()
        task = policy.TaskState(direction=1, signed_progress=0.1,
                                distance_to_target_normalized=0.5, best_progress=0.1,
                                step_fraction=0.05, valid=True)
        observation = policy.build_policy_observation(snapshot, task)
        self.assertEqual(observation.shape, (policy.POLICY_DIMENSION,))
        self.assertEqual(str(observation.dtype), "float32")
        self.assertTrue(all(math.isfinite(float(value)) for value in observation))
        self.assertEqual(observation[policy.TASK_STATE_OFFSET:].tolist(),
                         [1.0, 0.10000000149011612, 0.5, 0.10000000149011612,
                          0.05000000074505806, 1.0])


if __name__ == "__main__":
    unittest.main()
