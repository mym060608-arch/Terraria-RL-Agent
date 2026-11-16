"""真实 C# TCP 实现 + 合成快照；不代表游戏内验证。先 dotnet build 测试宿主。"""
import json
from pathlib import Path
import socket
import struct
import subprocess
import threading
import time
import unittest

from rl_agent.tcp_client import (BridgeClient, BridgeTimeout, ConnectionError,
                                 ProtocolError, decode_snapshot, frame, receive)

ROOT = Path(__file__).resolve().parents[2]
HOST = ROOT / "terraria_mod/tests/TcpBridge.Tests/bin/Debug/net8.0/TcpBridge.Tests.dll"


class IntegrationTests(unittest.TestCase):
    def setUp(self):
        self.process = subprocess.Popen(["dotnet", str(HOST)], stdin=subprocess.PIPE,
                                        stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        self.port = int(self.process.stdout.readline())
        self.client = BridgeClient(self.port, 1)
        try:
            self.client.connect()
        except Exception:
            self.process.communicate("stop\n", timeout=3)
            raise

    def tearDown(self):
        self.client.close()
        if self.process.poll() is None:
            self.process.stdin.write("stop\n"); self.process.stdin.flush()
        self.process.communicate(timeout=3)
        self.assertEqual(self.process.returncode, 0)

    def publish(self, command):
        self.process.stdin.write(command + "\n"); self.process.stdin.flush()
        self.assertEqual(self.process.stdout.readline().strip(), "ready")

    def test_round_trip_and_disconnect(self):
        self.assertIsNone(self.client.observation())
        self.publish("1 2 true")
        sample = self.client.observation()
        self.assertEqual(len(sample.values), 2755)
        self.assertTrue(all(type(x) is float for x in sample.values))
        self.assertEqual(sample.values[:2746], tuple(i / 4096 for i in range(2746)))
        self.assertEqual(sample.values[2746:], (1.0,) * 9)
        self.client.disconnect()
        self.assertIsNone(self.client.sock)

    def test_unusable_and_none(self):
        self.publish("9 10 false")
        self.assertFalse(self.client.observation().metadata["sample_usable"])
        self.publish("none")
        self.assertIsNone(self.client.observation())

    def test_reconnect_sequences(self):
        self.publish("1 100 true")
        self.assertEqual(self.client.observation().sequence_state, "first")
        self.client.disconnect(); self.client.connect()
        self.assertEqual(self.client.observation().sequence_state, "duplicate")
        self.publish("1 102 true")
        self.assertEqual(self.client.observation().sequence_state, "advanced")
        self.publish("2 1 true")
        self.assertEqual(self.client.observation().sequence_state, "new_session")
        self.publish("2 0 false")
        with self.assertRaises(ProtocolError): self.client.observation()

    def test_fragment_and_coalescing(self):
        sock = self.client.sock
        message = frame(1, 11)
        for byte in message:
            sock.sendall(bytes([byte]))
        self.assertEqual(receive(sock, time.monotonic()+1)[:2], (130, 11))
        sock.sendall(frame(1, 12) + frame(1, 13))
        for request_id in (12, 13):
            self.assertEqual(receive(sock, time.monotonic()+1)[:2], (130, request_id))

    def test_server_restart_identity(self):
        self.publish("1 100 true")
        self.client.observation()
        self.client.close()
        self.process.communicate("stop\n", timeout=3)
        self.process = subprocess.Popen(["dotnet", str(HOST)], stdin=subprocess.PIPE,
                                        stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        self.client.port = int(self.process.stdout.readline())
        self.client.connect()
        self.publish("1 1 true")
        self.assertEqual(self.client.observation().sequence_state, "new_server")

    def test_bad_requests(self):
        bad = [struct.pack("!I", n) for n in (0, 5, 65537, 2**32-1)]
        bad += [b"\0\0\0\6\2\1\0\0\0\1", frame(3, 1, b"x"), frame(1, 1, b"x")]
        for packet in bad:
            with self.subTest(packet=packet):
                self.client.sock.sendall(packet)
                self.assertEqual(receive(self.client.sock, time.monotonic()+1)[0], 255)
                self.assertEqual(self.client.sock.recv(1), b"")
                self.client.connect()

    def test_peer_abort_and_server_timeout(self):
        self.client.sock.sendall(frame(1, 1)[:7])
        self.client.close(); self.client.connect()
        self.assertIsNone(self.client.observation())
        time.sleep(.5)
        with self.assertRaises(ConnectionError): self.client.observation()
        self.client.connect()
        self.assertIsNone(self.client.observation())

    def test_stop_during_partial_request(self):
        self.client.sock.sendall(b"\0")
        self.process.stdin.write("stop\n"); self.process.stdin.flush()
        self.process.wait(timeout=2)
        with self.assertRaises(ConnectionError): self.client.observation()

    def test_snapshot_validation(self):
        self.publish("18446744073709551615 18446744073709551615 true")
        _, payload = self.client._request(1)
        metadata, vector = decode_snapshot(payload)
        self.assertEqual(metadata["world_session_id"], 2**64-1)
        length, = struct.unpack("!I", payload[:4])
        raw = payload[4+length:]
        def packed(m, values=raw):
            encoded = json.dumps(m).encode()
            return struct.pack("!I", len(encoded)) + encoded + values
        cases = [payload[:-1], payload+b"x", b"", packed(metadata, struct.pack("!f", float('nan'))+raw[4:]),
                 packed(metadata, struct.pack("!f", float('inf'))+raw[4:])]
        for malformed in (b"\xff", b"{", b'{"x":1,"x":2}', b"[]"):
            cases.append(struct.pack("!I", len(malformed)) + malformed + raw)
        for key, value in (("schema_version", "wrong"), ("dtype", "float64"), ("dimension", 2754),
                           ("world_session_id", True), ("sample_usable", 1), ("invalid_reasons", []),
                           ("fields", list(reversed(metadata["fields"]))), ("player_center_world", [float('nan'), 0]),
                           ("transport_instance_id", "bad")):
            cases.append(packed({**metadata, key: value}))
        for case in cases:
            with self.subTest(size=len(case)), self.assertRaises(ProtocolError): decode_snapshot(case)


    def test_v2_observation_path_and_versions(self):
        # 无快照：V1 与 V2 均返回 None（130），不伪造空向量。
        self.assertIsNone(self.client.observation())
        self.assertIsNone(self.client.observation_v2())
        # 同一 Tick 发布 V1+V2 bundle：V2 走类型 3 -> 132，V1 类型 1 -> 129，二者同一次采样。
        self.publish("v2 3 77 true")
        v2 = self.client.observation_v2()
        self.assertIsNotNone(v2)
        self.assertEqual(len(v2.values), 3487)
        self.assertEqual(v2.metadata["schema_version"], "observation-v2-1")
        self.assertEqual(v2.metadata["dimension"], 3487)
        self.assertEqual(v2.metadata["world_session_id"], 3)
        self.assertEqual(v2.metadata["sample_sequence"], 77)
        self.assertIsNotNone(v2.quality)
        self.assertEqual(v2.quality.schema, "observation-quality-1")
        self.assertFalse(v2.quality.capture_fault)
        self.assertEqual(len(v2.quality.groups), 10)
        v1 = self.client.observation()
        self.assertIsNotNone(v1)
        self.assertEqual(len(v1.values), 2755)
        self.assertEqual(v1.metadata["schema_version"], "observation-v1-proposal-3")
        self.assertEqual(v1.metadata["world_session_id"], 3)
        self.assertIsNotNone(v1.quality)
        # V1-only 发布：V1 无 quality 扩展，V2 请求为 None（不允许把 V1 冒充 V2）。
        self.publish("1 5 true")
        self.assertIsNone(self.client.observation_v2())
        v1_only = self.client.observation()
        self.assertIsNotNone(v1_only)
        self.assertNotIn("quality_schema", v1_only.metadata)
        self.assertIsNone(v1_only.quality)
        self.client.disconnect()

class FakePeerTests(unittest.TestCase):
    def run_peer(self, response, action, delay=0):
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0)); listener.listen()
            def peer():
                with listener.accept()[0] as conn:
                    conn.recv(100)
                    time.sleep(delay)
                    if response: conn.sendall(response)
            worker = threading.Thread(target=peer)
            worker.start()
            client = BridgeClient(listener.getsockname()[1], .1)
            try:
                client.connect(); action(client)
                self.assertIsNone(client.sock)
            finally:
                client.close(); worker.join(1)

    def test_client_timeout(self):
        def check(c):
            with self.assertRaises(BridgeTimeout): c.observation()
        self.run_peer(b"", check, .2)

    def test_client_truncation_and_protocol(self):
        for response, error in ((b"\0\0", ConnectionError), (frame(130, 99), ProtocolError),
                                (frame(130, 1, b"x"), ProtocolError), (b"\0\0\0\0", ProtocolError),
                                (b"\0\0\0\6\2\1\0\0\0\1", ProtocolError)):
            def check(c):
                with self.assertRaises(error): c.observation()
            self.run_peer(response, check)


if __name__ == "__main__":
    unittest.main()
