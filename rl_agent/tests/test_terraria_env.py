"""本机模拟 TCP 服务：不启动 Terraria，不冒充真实游戏验证。"""
import json
import socket
import struct
import threading
import time
import unittest

import numpy as np
from gymnasium.utils.env_checker import check_reset_return_type
from gymnasium.utils.passive_env_checker import env_step_passive_checker

from rl_agent.observation_layout import DIMENSION, FIELDS, SCHEMA
from rl_agent.tcp_client import frame, BridgeTimeout
from rl_agent.terraria_env import TerrariaEnv, EpisodeInterrupted


class Peer:
    def __init__(self, mode='normal'):
        self.mode = mode
        self.listener = socket.socket()
        self.listener.bind(('127.0.0.1', 0))
        self.listener.listen()
        self.port = self.listener.getsockname()[1]
        self.requests = []
        self.errors = []
        self.seq = 0
        self.polls = 0
        self.action = None
        self.status = dict(transport_instance_id='a'*32, action_world_id='b'*32,
                           enabled=mode != 'unauthorized', safe=mode != 'unsafe',
                           action_id=0, state='idle', reason='', applied_ticks=0)
        self.thread = threading.Thread(target=self.run, daemon=True)
        self.thread.start()

    def snapshot(self):
        self.seq += 1
        seq = 1 if self.mode == 'stale' else self.seq
        values = [0.] * DIMENSION
        values[2] = 1.
        values[3] = float(self.mode == 'dead_reset' or (self.mode == 'death' and self.action is not None))
        values[2746:] = [1.] * 9
        values[0] = self.seq / 10
        m = dict(schema_version=SCHEMA, dtype='float32-be', dimension=DIMENSION,
                 transport_instance_id='a'*32, world_session_id=2 if self.mode == 'session' and self.action else 1,
                 sample_sequence=seq, game_tick=self.seq, sample_usable=self.mode != 'unusable' and not bool(values[3]),
                 profile_matches=True, capture_fault=False, player_center_world=[0, 0],
                 active_profile_id='fixture', target_identity=None, invalid_reasons=['']*9,
                 fields=[dict(name=n, offset=o, length=l) for n,o,l in FIELDS])
        raw = json.dumps(m).encode()
        return struct.pack('!I', len(raw)) + raw + struct.pack(f'!{DIMENSION}f', *values)

    def run(self):
        try:
            conn, _ = self.listener.accept()
            with conn:
                conn.settimeout(2)
                def exact(n):
                    out = b''
                    while len(out) < n:
                        part = conn.recv(n-len(out))
                        if not part:
                            raise EOFError
                        out += part
                    return out
                while True:
                    n, = struct.unpack('!I', exact(4))
                    raw = exact(n)
                    version, kind, rid = struct.unpack('!BBI', raw[:6])
                    self.requests.append((version, kind))
                    if kind == 1:
                        payload = self.snapshot()
                        response = 129
                        if self.mode == 'none':
                            response, payload = 130, b''
                    else:
                        if kind == 11:
                            self.action = json.loads(raw[6:])
                            self.status.update(action_id=self.status['action_id']+1, state='received', applied_ticks=0)
                            result = dict(state='received', action_id=self.status['action_id'])
                            if self.mode == 'reject':
                                result = dict(state='rejected', reason='unsafe_context')
                            if self.mode == 'disconnect':
                                return
                            if self.mode == 'timeout':
                                time.sleep(.3)
                                return
                        else:
                            if self.action:
                                self.polls += 1
                                self.status['state'] = 'received' if self.polls == 1 else 'completed'
                                self.status['applied_ticks'] = 0 if self.polls == 1 else self.action['ticks']
                                if self.mode in ('cancel', 'server_timeout'):
                                    self.status.update(state='cancelled', reason='timeout' if self.mode == 'server_timeout' else 'unsafe_context', applied_ticks=1)
                                if self.mode in ('world', 'instance'):
                                    self.status['action_world_id' if self.mode == 'world' else 'transport_instance_id'] = 'c'*32
                                if self.mode == 'wrong_id':
                                    self.status['action_id'] += 1
                                if self.mode == 'bad_ticks':
                                    self.status.update(state='completed', applied_ticks=0)
                                if self.mode == 'never_complete':
                                    self.status.update(state='received', applied_ticks=0)
                            result = self.status
                        response, payload = 140, json.dumps(result).encode()
                    conn.sendall(frame(response, rid, payload, version))
        except (EOFError, ConnectionResetError, BrokenPipeError):
            pass
        except Exception as exc:
            self.errors.append(exc)
        finally:
            self.listener.close()

    def close(self):
        self.thread.join(3)
        if self.thread.is_alive():
            raise AssertionError('mock server did not exit')
        if self.errors:
            raise AssertionError(self.errors)


class EnvTests(unittest.TestCase):
    def make(self, mode='normal', **kwargs):
        peer = Peer(mode)
        env = TerrariaEnv(peer.port, timeout=.15, **kwargs)
        self.addCleanup(peer.close)
        self.addCleanup(env.close)
        return env, peer

    def test_standard_interface_and_three_actions(self):
        env, peer = self.make(max_episode_steps=3)
        obs, info = env.reset(seed=42)
        self.assertEqual(obs.dtype, np.float32)
        self.assertEqual(obs.shape, (2755,))
        self.assertTrue(env.observation_space.contains(obs))
        self.assertTrue(info['soft_reset'])
        previous = obs.copy()
        for a, direction in [(0, 0), (1, -1), (np.int64(2), 1)]:
            obs, reward, terminated, truncated, info = env.step(a)
            self.assertEqual(peer.action['move_x'], direction)
            self.assertFalse(peer.action['jump'])
            self.assertEqual(reward, 0.0)
            self.assertFalse(terminated)
            self.assertEqual(info['action_status']['applied_ticks'], 4)
            self.assertEqual(truncated, a == 2)
        self.assertEqual(previous[0], np.float32(.2))
        with self.assertRaises(EpisodeInterrupted): env.step(0)
        env.reset()
        self.assertEqual(env._steps, 0)
        self.assertEqual(sum(k == 11 for _,k in peer.requests), 3)
        self.assertEqual(len(FIELDS), 44)

    def test_gym_passive_contract_checks(self):
        env, _ = self.make()
        check_reset_return_type(env)
        env_step_passive_checker(env, 0)

    def test_invalid_actions_do_not_send(self):
        env, peer = self.make()
        env.reset()
        count = len(peer.requests)
        for action in (True, np.bool_(False), -1, 3, 1.0, '1', None):
            with self.assertRaises(ValueError): env.step(action)
        self.assertEqual(len(peer.requests), count)

    def test_reset_failures(self):
        for mode in ('unauthorized', 'unsafe', 'none', 'unusable', 'dead_reset', 'stale'):
            with self.subTest(mode=mode):
                env, peer = self.make(mode)
                with self.assertRaises((EpisodeInterrupted, BridgeTimeout)): env.reset()
                self.assertFalse(env._active)
                self.assertIsNone(env.client.sock)
                self.assertFalse(any(k == 11 for _,k in peer.requests))

    def test_step_failures_never_return_transition_or_retry(self):
        for mode in ('cancel', 'server_timeout', 'timeout', 'disconnect', 'world', 'instance',
                     'session', 'wrong_id', 'bad_ticks', 'reject', 'never_complete'):
            with self.subTest(mode=mode):
                env, peer = self.make(mode)
                env.reset()
                with self.assertRaises(EpisodeInterrupted): env.step(1)
                self.assertIsNone(env.client.sock)
                with self.assertRaises(EpisodeInterrupted): env.step(1)
                self.assertEqual(sum(k == 11 for _,k in peer.requests), 1)

    def test_death_does_not_fabricate_terminal_observation(self):
        env, _ = self.make('death')
        env.reset()
        with self.assertRaisesRegex(EpisodeInterrupted, 'player_dead'): env.step(0)
        self.assertIsNone(env.client.sock)

    def test_close_is_idempotent(self):
        env, _ = self.make()
        env.reset()
        env.close()
        env.close()
        with self.assertRaises(EpisodeInterrupted): env.step(0)

    def test_configuration(self):
        for kwargs in ({'action_ticks': 31}, {'action_ticks': True}, {'timeout': 6},
                       {'timeout': float('nan')}, {'max_episode_steps': 0}):
            with self.assertRaises(ValueError): TerrariaEnv(**kwargs)


if __name__ == '__main__':
    unittest.main()

