"""V2 real loopback tests; stdin is the synthetic local/main-thread authority."""
import time
import unittest
import test_tcp_bridge as baseline
from rl_agent.tcp_client import BridgeClient, frame, receive

class ActionIntegrationTests(unittest.TestCase):
    setUp = baseline.IntegrationTests.setUp
    tearDown = baseline.IntegrationTests.tearDown
    publish = baseline.IntegrationTests.publish
    def arm(self):
        self.publish('action:enable')
        return self.client.action_status()

    def test_arena_status_is_read_only_and_preserves_actions(self):
        before = self.client.action_status()
        status = self.client.arena_status()
        self.assertEqual(status['arena']['schema'], 'boss-arena-1')
        self.assertEqual(status['arena']['phase'], 'stopped')
        self.assertEqual(self.client.action_status(), before)
        identity = self.arm()
        self.assertEqual(self.client.action(identity, 1, False, 1)['state'], 'received')

    def test_action_lifecycle(self):
        identity = self.arm()
        result = self.client.action(identity, -1, True, 2)
        self.assertEqual(result['state'], 'received')
        self.assertEqual(self.client.action_status()['applied_ticks'], 0)
        self.assertEqual(self.client.action(identity)['reason'], 'busy')
        self.publish('action:tick')
        self.assertEqual(self.client.action_status()['state'], 'applied')
        self.publish('action:tick'); self.publish('action:tick')
        status = self.client.action_status()
        self.assertEqual(status['state'], 'completed')
        self.assertEqual(status['applied_ticks'], 2)

    def test_enable_before_new_connection_is_revoked(self):
        # 等待旧连接完整结束，再通过测试宿主 stdin 模拟连接前人工 enable。
        self.client.disconnect()
        self.process.communicate('stop\n', timeout=3)
        import subprocess
        self.process = subprocess.Popen(['dotnet', str(baseline.HOST)], stdin=subprocess.PIPE,
                                        stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        self.client.port = int(self.process.stdout.readline())
        self.publish('action:enable')
        self.client.connect()
        status = self.client.action_status()
        self.assertFalse(status['enabled'])
        self.assertEqual(self.client.action(status, 1, False, 4)['reason'], 'unauthorized')
        identity = self.arm()
        self.assertTrue(identity['enabled'])
        self.assertEqual(self.client.action(identity, 1, False, 4)['state'], 'received')

    def test_authority_identity_and_parameters(self):
        identity = self.client.action_status()
        self.assertEqual(self.client.action(identity)['reason'], 'unauthorized')
        identity = self.arm()
        self.assertEqual(self.client.action({**identity, 'action_world_id': 'old'})['reason'], 'world_mismatch')
        self.assertEqual(self.client.action({**identity, 'transport_instance_id': 'old'})['reason'], 'instance_mismatch')
        data = {**self.client._identity(identity), 'move_x': 0, 'jump': False, 'ticks': 1}
        for key, value in [('move_x', 2), ('move_x', True), ('jump', 1), ('ticks', 0), ('ticks', 31), ('ticks', 1.5), ('extra', 1)]:
            with self.subTest(key=key, value=value):
                self.assertEqual(self.client._action_request(11, {**data, key:value})['reason'], 'invalid_parameters')
        for bad in [b'{', b'[]', b'null', b'{"move_x":1,"move_x":2}']:
            kind, payload = self.client._request(11, bad, 2)
            self.assertIn(b'rejected', payload)
        self.publish('action:world')
        self.assertFalse(self.client.action_status()['enabled'])
        self.assertEqual(self.client.action(identity)['reason'], 'world_mismatch')

    def test_disconnect_and_reconnect_revoke(self):
        identity = self.arm(); self.client.action(identity, ticks=30)
        self.client.close(); self.client.connect()
        status = self.client.action_status()
        self.assertFalse(status['enabled'])
        self.assertEqual(status['state'], 'cancelled')
        self.assertEqual(status['reason'], 'disconnected')

    def test_stop_emergency_unsafe(self):
        for command in ['action:emergency', 'action:unsafe', 'remote_stop']:
            identity = self.arm(); self.client.action(identity, ticks=30)
            self.publish('action:tick')
            if command == 'remote_stop':
                self.assertEqual(self.client.stop_action(identity)['state'], 'received')
            else:
                self.publish(command)
            self.assertEqual(self.client.action_status()['state'], 'cancelled')
            self.publish('action:tick')
            self.assertEqual(self.client.action_status()['applied_ticks'], 1)

    def test_action_deadline_without_next_action(self):
        identity = self.arm(); self.client.action(identity, ticks=30)
        # Keep TCP alive with read-only status; no main-thread tick or new action.
        for _ in range(5):
            time.sleep(.17); status = self.client.action_status()
        self.assertEqual(status['state'], 'cancelled')
        self.assertEqual(status['reason'], 'timeout')
        self.publish('action:tick')
        self.assertEqual(self.client.action_status()['applied_ticks'], 0)

    def test_v1_cannot_execute_action(self):
        self.arm()
        self.client.sock.sendall(frame(11, 99))
        self.assertEqual(receive(self.client.sock, time.monotonic()+1)[0], 255)
        self.client.connect()
        self.assertEqual(self.client.action_status()['applied_ticks'], 0)

    def test_idle_timeout_releases(self):
        identity = self.arm(); self.client.action(identity, ticks=30)
        time.sleep(.5)
        self.client.close(); self.client.connect()
        status = self.client.action_status()
        self.assertFalse(status['enabled'])
        self.assertEqual(status['state'], 'cancelled')
        self.assertEqual(status['reason'], 'disconnected')

    def test_restart_revokes_and_rejects_old_identity(self):
        import subprocess
        identity = self.arm(); self.client.action(identity, ticks=30)
        self.client.close()
        self.process.communicate('stop\n', timeout=3)
        self.assertEqual(self.process.returncode, 0)
        self.process = subprocess.Popen(['dotnet', str(baseline.HOST)], stdin=subprocess.PIPE,
                                        stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        self.client.port = int(self.process.stdout.readline()); self.client.connect()
        status = self.client.action_status()
        self.assertFalse(status['enabled'])
        self.assertNotEqual(status['transport_instance_id'], identity['transport_instance_id'])
        self.assertEqual(self.client.action(identity)['reason'], 'instance_mismatch')

    def test_v2_fragment_coalescing(self):
        packet = frame(10, 41, version=2)
        for byte in packet: self.client.sock.sendall(bytes([byte]))
        self.assertEqual(receive(self.client.sock, time.monotonic()+1, 2)[:2], (140,41))
        self.client.sock.sendall(frame(10,42,version=2)+frame(10,43,version=2))
        for i in (42,43): self.assertEqual(receive(self.client.sock,time.monotonic()+1,2)[:2],(140,i))

class ActionClientTests(unittest.TestCase):
    def test_local_validation(self):
        c=BridgeClient()
        for x,j,t in [(True,False,1),(2,False,1),(0,1,1),(0,False,0),(0,False,31),(0,False,True)]:
            with self.assertRaises(ValueError): c.action({},x,j,t)

if __name__ == '__main__': unittest.main()
