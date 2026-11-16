"""本机模拟 TCP 服务：不启动 Terraria，不冒充真实游戏验证。

P03-T04 扩展：
- V1 快照可选择追加 observation-quality-1 质量扩展（默认不加，保持旧测试字节兼容）；
- 支持 V2 请求（帧版本 1、类型 3 -> 响应 132，3487 float32-be；无快照 130）；
- 增加可信死亡 / 不可信死亡 / 死亡但动作未完成或取消等脚本化模式；
- 支持同一端口多次连接（软重置后重连/重新授权的测试替身）。
"""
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
from rl_agent.observation_v2_layout import (DIMENSION as V2_DIMENSION,
                                            FIELDS as V2_FIELDS,
                                            GROUPS as V2_GROUPS,
                                            QUALITY_SCHEMA,
                                            SCHEMA as V2_SCHEMA)
from rl_agent.tcp_client import frame, BridgeTimeout
from rl_agent.terraria_env import TerrariaEnv, EpisodeInterrupted


FINGERPRINT = 'equipment-v1:' + '0123456789abcdef' * 4
# 死亡相关模式：动作执行后玩家死亡。trusted_death 满足全部证据，其余为不可信死亡。
DEATH_MODES = ('death', 'trusted_death', 'dead_invalid_player', 'cancel_death',
               'bad_ticks_death', 'partial_death', 'trusted_death_stale', 'v2_dead_read_error')

V2_FIELD_OFFSETS = {name: offset for name, offset, _length in V2_FIELDS}
V2_FIELD_LENGTHS = {name: length for name, _offset, length in V2_FIELDS}


def _v2_fields_metadata():
    return [{'name': name, 'offset': offset, 'length': length}
            for name, offset, length in V2_FIELDS]


def _quality_group(read_status='ok', support_status='known', present=False, reason_codes=()):
    return {'read_status': read_status, 'support_status': support_status,
            'present': present, 'reason_codes': list(reason_codes)}


def quality_payload(*, capture_fault=False, alive=True, player_read_status='ok',
                    movement_support='known', terrain_read_status='ok',
                    fingerprint=FINGERPRINT):
    """构造严格符合 observation-quality-1 的质量对象（测试替身，非真实采集）。"""
    player = (_quality_group(present=player_read_status == 'ok')
              if player_read_status == 'ok'
              else _quality_group(read_status=player_read_status,
                                  support_status='unknown', present=False))
    terrain = (_quality_group(present=True) if terrain_read_status == 'ok'
               else _quality_group(read_status=terrain_read_status,
                                   support_status='unknown', present=False))
    groups = {
        'player': player,
        'target': _quality_group(),
        'aim': _quality_group(present=True),
        'weapon': _quality_group(support_status='unknown'),
        'buff': _quality_group(),
        'hook': _quality_group(),
        'movement': _quality_group(present=True, support_status=movement_support),
        'terrain': terrain,
        'environment': _quality_group(present=True),
        'projectiles': _quality_group(),
    }
    return {
        'capture_fault': capture_fault,
        'capture_fault_codes': ['player_read_failed'] if capture_fault else [],
        'context': {'alive': alive, 'input_available': True, 'lifecycle_normal': True},
        'fingerprint': {'version': 'equipment-v1', 'value': fingerprint},
        'groups': groups,
        'weapon': {'read_ok': True, 'measurement_valid': True,
                   'measurement_reason_codes': [], 'profile_id': 'fixture',
                   'profile_matches': True, 'profile_differences': []},
        'movement': {'read_ok': True, 'field_known': [True] * 12,
                     'supported_sources': [], 'unsupported_sources': [], 'reason_codes': []},
        'terrain': {'cells_total': 289,
                    'cells_known': 289 if terrain_read_status == 'ok' else 0,
                    'cells_unknown': 0 if terrain_read_status == 'ok' else 289,
                    'cells_error': 0},
        'environment': {'cells_total': 289, 'cells_known': 289,
                        'cells_unknown': 0, 'cells_error': 0},
        'target': {'read_ok': True, 'scan_complete': True, 'present': False},
        'projectiles': {'read_ok': True, 'coverage_complete': True,
                        'unsupported_count': 0, 'overflow': False},
    }


class Peer:
    def __init__(self, mode='normal', *, observation_version='v1', with_quality=False):
        self.mode = mode
        self.observation_version = observation_version
        self.with_quality = with_quality
        self.listener = socket.socket()
        self.listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self.listener.bind(('127.0.0.1', 0))
        self.listener.listen()
        self.listener.settimeout(.2)
        self.port = self.listener.getsockname()[1]
        self.requests = []
        self.errors = []
        self.connections = 0
        self.seq = 0
        self.x = 0.0
        self.polls = 0
        self.action = None
        self._stop = False
        self.status = dict(transport_instance_id='a'*32, action_world_id='b'*32,
                           enabled=mode != 'unauthorized', safe=mode != 'unsafe',
                           action_id=0, state='idle', reason='', applied_ticks=0)
        self.thread = threading.Thread(target=self.run, daemon=True)
        self.thread.start()

    # ---- 状态解释 ---------------------------------------------------------
    def _dead(self):
        if self.mode == 'dead_reset':
            return True
        return self.action is not None and self.mode in DEATH_MODES

    def _capture_fault(self):
        return bool(self.action is not None and self.mode in ('death', 'v2_dead_read_error'))

    def _next_sequence(self):
        self.seq += 1
        if self.mode == 'stale':
            return 1
        # 死亡样本序号不推进：动作后固定回一个旧序号，模拟过期缓存。
        if self.mode == 'trusted_death_stale' and self.action is not None:
            return 1
        return self.seq

    def _world_session_id(self):
        return 2 if self.mode == 'session' and self.action else 1

    def _quality(self):
        dead = self._dead()
        return quality_payload(
            capture_fault=self._capture_fault(),
            alive=not dead,
            player_read_status='error' if (dead and self.mode == 'v2_dead_read_error') else 'ok',
            movement_support='partial' if self.mode == 'v2_required_unknown' and self.action else 'known',
            terrain_read_status='error' if self.mode == 'v2_optional_error' else 'ok')

    # ---- 快照生成 ---------------------------------------------------------
    def snapshot(self):
        sequence = self._next_sequence()
        dead = self._dead()
        capture_fault = self._capture_fault()
        values = [0.] * DIMENSION
        values[2] = 1.
        values[0] = self.seq / 10
        values[3] = float(dead)
        values[2746:] = [1.] * 9
        if dead and self.mode == 'dead_invalid_player':
            values[2746] = 0.
        m = dict(schema_version=SCHEMA, dtype='float32-be', dimension=DIMENSION,
                 transport_instance_id='a'*32, world_session_id=self._world_session_id(),
                 sample_sequence=sequence, game_tick=self.seq,
                 sample_usable=(self.mode != 'unusable' and not dead
                                and not (self.mode == 'invalid_step' and self.action)),
                 profile_matches=True, capture_fault=capture_fault,
                 player_center_world=[self.x, 0],
                 active_profile_id='fixture', target_identity=None, invalid_reasons=['']*9,
                 fields=[dict(name=n, offset=o, length=l) for n, o, l in FIELDS])
        if self.with_quality:
            m['quality_schema'] = QUALITY_SCHEMA
            m['quality'] = self._quality()
        raw = json.dumps(m).encode()
        return struct.pack('!I', len(raw)) + raw + struct.pack(f'!{DIMENSION}f', *values)

    def snapshot_v2(self):
        sequence = self._next_sequence()
        dead = self._dead()
        capture_fault = self._capture_fault()
        bad_movement = self.mode == 'v2_required_unknown' and self.action is not None
        player_read_error = dead and self.mode == 'v2_dead_read_error'
        quality = self._quality()
        values = [0.] * V2_DIMENSION

        def write(name, data):
            offset, length = V2_FIELD_OFFSETS[name], V2_FIELD_LENGTHS[name]
            if len(data) != length:
                raise AssertionError('v2 field length mismatch: ' + name)
            values[offset:offset + length] = [float(item) for item in data]

        flags = []
        for group in V2_GROUPS:
            facts = quality['groups'][group]
            flags.extend([facts['read_status'] == 'ok', facts['read_status'] == 'missing',
                          facts['read_status'] == 'error', facts['support_status'] == 'known',
                          facts['support_status'] == 'partial', facts['support_status'] == 'unknown',
                          facts['present']])
        write('quality_flags', flags)
        write('player_values', [0., 0., 1., 1. if dead else 0., 1., 1.])
        write('player_masks', [1.] * 6)
        write('target_values', [0.] * 5)
        write('target_masks', [0.] * 5)
        write('aim_values', [1., 0.])
        write('aim_masks', [1., 1.])
        # weapon_onehot = 6 类 + 5 模式，两段各自恰好一个 1（空手 -> empty + unknown）。
        write('weapon_onehot', [1., 0., 0., 0., 0., 0., 0., 0., 0., 0., 1.])
        write('weapon_values', [0.] * 10)
        write('weapon_ammo', [1., 0., 0., 0.])
        write('weapon_masks', [0.] * 10)
        write('buff_values', [0., 1., 0., 0., 0., 0., 0., 0., 1., 1., 1., 1., 1., 1.,
                              0., 0., 1., 1., 1., 0., 1., 100., 1., 0., 1.])
        write('hook_values', [0.] * 6)
        write('hook_masks', [0.] * 6)
        movement_values = [0., 0., 0., 0., 0., 0., 3., 4., 0.1, 5.2, 15., 0.]
        movement_masks = [1.] * 12
        if bad_movement:
            for index in (6, 7, 8):
                movement_values[index] = 0.
                movement_masks[index] = 0.
        write('movement_values', movement_values)
        write('movement_masks', movement_masks)
        write('terrain_solid', [0.] * 289)
        write('terrain_platform', [0.] * 289)
        write('terrain_liquid', [0.] * 1156)
        if quality['groups']['terrain']['read_status'] == 'ok':
            write('terrain_geometry_known', [1.] * 289)
            write('terrain_support_known', [1.] * 17)
        else:
            write('terrain_geometry_known', [0.] * 289)
            write('terrain_support_known', [0.] * 17)
        write('terrain_geometry_error', [0.] * 289)
        write('terrain_center_offset', [0., 0.])
        write('terrain_center_offset_mask', [1., 1.])
        write('terrain_support_drop', [0.] * 17)
        write('terrain_support_found', [0.] * 17)
        write('environment_hazard', [0.] * 289)
        write('environment_hazard_known', [1.] * 289)
        write('environment_hazard_error', [0.] * 289)
        write('environment_breath_ratio', [1.])
        write('environment_breath_mask', [1.])
        write('projectile_slots', [0.] * 48)
        write('projectile_slots_present', [0.] * 8)
        write('projectile_overflow', [0.])
        write('projectile_coverage_complete', [1.])
        write('projectile_hazard_unknown', [0.])
        metadata = dict(
            transport_instance_id='a'*32, schema_version=V2_SCHEMA, dtype='float32-be',
            dimension=V2_DIMENSION, fields=_v2_fields_metadata(),
            world_session_id=self._world_session_id(), sample_sequence=sequence,
            game_tick=self.seq, player_center_world=[self.x, 0.], target_identity=None,
            active_profile_id='fixture',
            legacy_sample_usable=(not dead and self.mode != 'unusable'),
            legacy_profile_matches=True, legacy_capture_fault=capture_fault,
            invalid_reasons=[''] * 10,
            quality_schema=QUALITY_SCHEMA, quality=quality)
        raw = json.dumps(metadata).encode()
        return struct.pack('!I', len(raw)) + raw + struct.pack(f'!{V2_DIMENSION}f', *values)

    # ---- 服务循环 ---------------------------------------------------------
    def run(self):
        try:
            while not self._stop:
                try:
                    conn, _ = self.listener.accept()
                except socket.timeout:
                    continue
                except OSError:
                    return
                self.connections += 1
                try:
                    with conn:
                        conn.settimeout(2)
                        self._serve(conn)
                except (EOFError, ConnectionResetError, BrokenPipeError, socket.timeout):
                    continue
        except Exception as exc:  # 测试替身自身异常必须暴露
            self.errors.append(exc)
        finally:
            try:
                self.listener.close()
            except OSError:
                pass

    def _serve(self, conn):
        def exact(n):
            out = b''
            while len(out) < n:
                part = conn.recv(n - len(out))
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
                if self.mode == 'none':
                    response, payload = 130, b''
                else:
                    response, payload = 129, self.snapshot()
            elif kind == 3:
                if self.mode == 'none':
                    response, payload = 130, b''
                else:
                    response, payload = 132, self.snapshot_v2()
            else:
                if kind == 11:
                    self.action = json.loads(raw[6:])
                    self.status.update(action_id=self.status['action_id']+1,
                                       state='received', applied_ticks=0)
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
                        if self.seq >= 4 and self.mode in ('late_unsafe', 'late_disabled'):
                            self.status['safe' if self.mode == 'late_unsafe' else 'enabled'] = False
                        self.polls += 1
                        self.status['state'] = 'received' if self.polls == 1 else 'completed'
                        self.status['applied_ticks'] = 0 if self.polls == 1 else self.action['ticks']
                        if self.mode in ('cancel', 'server_timeout', 'cancel_death'):
                            self.status.update(
                                state='cancelled',
                                reason='timeout' if self.mode == 'server_timeout' else 'unsafe_context',
                                applied_ticks=1)
                        if self.mode == 'bad_ticks_death':
                            self.status.update(state='completed', applied_ticks=0)
                        if self.mode == 'partial_death':
                            self.status.update(state='completed', applied_ticks=2)
                        if self.mode in ('world', 'instance'):
                            self.status['action_world_id' if self.mode == 'world'
                                        else 'transport_instance_id'] = 'c'*32
                        if self.mode == 'wrong_id':
                            self.status['action_id'] += 1
                        if self.mode == 'bad_ticks':
                            self.status.update(state='completed', applied_ticks=0)
                        if self.mode == 'never_complete':
                            self.status.update(state='received', applied_ticks=0)
                    result = self.status
                response, payload = 140, json.dumps(result).encode()
            conn.sendall(frame(response, rid, payload, version))

    def close(self):
        self._stop = True
        try:
            self.listener.close()
        except OSError:
            pass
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
        self.assertEqual(sum(k == 11 for _, k in peer.requests), 3)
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
                self.assertFalse(any(k == 11 for _, k in peer.requests))

    def test_step_failures_never_return_transition_or_retry(self):
        for mode in ('cancel', 'server_timeout', 'timeout', 'disconnect', 'world', 'instance',
                     'session', 'wrong_id', 'bad_ticks', 'reject', 'never_complete'):
            with self.subTest(mode=mode):
                env, peer = self.make(mode)
                env.reset()
                with self.assertRaises(EpisodeInterrupted): env.step(1)
                self.assertIsNone(env.client.sock)
                with self.assertRaises(EpisodeInterrupted): env.step(1)
                self.assertEqual(sum(k == 11 for _, k in peer.requests), 1)

    def test_trusted_death_returns_real_terminal_observation(self):
        # 新规范（§9.2）：证据完整的死亡是 terminated 终态，必须是真实死亡观测。
        env, _ = self.make('trusted_death')
        env.reset()
        observation, reward, terminated, truncated, info = env.step(0)
        self.assertTrue(terminated)
        self.assertFalse(truncated)
        self.assertEqual(reward, 0.0)
        self.assertEqual(info['end_reason'], 'player_dead')
        self.assertEqual(info['terminal']['cause'], 'death')
        evidence = info['terminal']['evidence']
        self.assertEqual(evidence['player_dead'], 1.0)
        self.assertEqual(evidence['player_validity'], 1.0)
        self.assertFalse(evidence['capture_fault'])
        self.assertGreater(evidence['sample_sequence'], evidence['barrier_sample_sequence'])
        self.assertEqual(observation.shape, (2755,))
        self.assertEqual(observation[3], 1.0)
        np.testing.assert_array_equal(info['terminal_observation'], observation)
        self.assertFalse(env._active)
        self.assertEqual(env._reward._best, 0.0)

    def test_unverified_death_interrupts_without_terminal_observation(self):
        for mode in ('death', 'dead_invalid_player'):
            with self.subTest(mode=mode):
                env, _ = self.make(mode)
                env.reset()
                with self.assertRaisesRegex(EpisodeInterrupted, 'player_dead_unverified'):
                    env.step(0)
                self.assertIsNone(env.client.sock)
                self.assertEqual(env._steps, 0)
                self.assertEqual(env._reward._best, 0.0)

    def test_death_before_action_completion_never_fabricates_terminal(self):
        for mode in ('cancel_death', 'bad_ticks_death', 'partial_death'):
            with self.subTest(mode=mode):
                env, _ = self.make(mode)
                env.reset()
                with self.assertRaises(EpisodeInterrupted) as raised:
                    env.step(0)
                self.assertNotIn('terminal_observation', raised.exception.diagnostics)
                self.assertIsNone(env.client.sock)
                self.assertEqual(env._steps, 0)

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
