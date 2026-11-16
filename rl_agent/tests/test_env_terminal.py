"""P03-T04 D 批：终态 / 中断 / 软重置 / V2 观测与版本守卫（本机模拟 TCP）。

覆盖 MASTER-SPEC §9 与测试矩阵第 4/5/6/7/8/10 项：
- 成功 / 截断 / 可信死亡 / 不可信死亡 / 通信中断；
- 准入失败不产生 transition、不推进奖励与步数；
- 失败 step 不产生可拼接 transition，reset 从新基线开始；
- 软重置保留连接；中断后 reset 重连并重新校验授权（不自动 enable）；
- V1 2755 维与 V2 3493 维 policy 观测、合同/版本不匹配构造期拒绝。
"""
import unittest

import numpy as np

import test_terraria_env as baseline
from rl_agent.movement_reward import MovementRewardConfig
from rl_agent.policy_observation import (NORMALIZATION_VERSION, POLICY_DIMENSION,
                                         POLICY_SCHEMA, TASK_STATE_OFFSET)
from rl_agent.terraria_env import EpisodeInterrupted, TerrariaEnv
from rl_agent.tcp_client import Observation, decode_snapshot

V1_DIMENSION = 2755
TASK_DIRECTION, TASK_SIGNED_PROGRESS, TASK_DISTANCE, TASK_BEST, TASK_STEP, TASK_VALID = range(6)


class EnvTerminalTests(unittest.TestCase):
    def make(self, mode='normal', *, peer_observation='v1', peer_quality=False, **env_kwargs):
        peer = baseline.Peer(mode, observation_version=peer_observation,
                             with_quality=peer_quality)
        kwargs = dict(timeout=.15)
        kwargs.update(env_kwargs)
        env = TerrariaEnv(peer.port, **kwargs)
        self.addCleanup(peer.close)
        self.addCleanup(env.close)
        return env, peer

    # ---- 构造期版本/合同守卫 ----------------------------------------------
    def test_defaults_contracts_and_version_guards(self):
        v1 = TerrariaEnv(1)
        self.assertEqual(v1.observation_version, 'v1')
        self.assertEqual(v1.task_contract, 'legacy-v1-1')
        self.assertIsNone(v1.required_fingerprint)
        self.assertEqual(v1.observation_space.shape, (V1_DIMENSION,))
        v2 = TerrariaEnv(1, observation_version='v2')
        self.assertEqual(v2.task_contract, 'movement-generalization-1')
        self.assertEqual(v2.observation_space.shape, (POLICY_DIMENSION,))
        self.assertEqual(v2.observation_space.dtype, np.float32)
        v1.close()
        v2.close()

        invalid = (
            {'observation_version': 'v3'},
            {'observation_version': None},
            {'task_contract': 'unknown-contract'},
            {'observation_version': 'v1', 'task_contract': 'movement-generalization-1'},
            {'observation_version': 'v1', 'task_contract': 'movement-validation-1',
             'required_fingerprint': None},
            {'observation_version': 'v2', 'task_contract': 'legacy-v1-1'},
            {'observation_version': 'v2', 'task_contract': 'movement-validation-1'},
            {'task_contract': 'legacy-v1-1', 'required_fingerprint': 'equipment-v1:ab'},
            {'observation_version': 'v2', 'required_fingerprint': ''},
            {'observation_version': 'v2', 'required_fingerprint': 7},
        )
        for kwargs in invalid:
            if kwargs == {'observation_version': 'v1', 'task_contract': 'movement-validation-1',
                          'required_fingerprint': None}:
                # 该组合本身合法；仅确认构造期不连接网络（后续用独立测试覆盖）。
                env = TerrariaEnv(1, **kwargs)
                self.assertEqual(env.observation_version, 'v1')
                env.close()
                continue
            with self.subTest(kwargs=kwargs), self.assertRaises(ValueError):
                TerrariaEnv(1, **kwargs)

        env = TerrariaEnv(1, observation_version='v2',
                          required_fingerprint='equipment-v1:' + 'ab' * 32)
        self.assertEqual(env.required_fingerprint, 'equipment-v1:' + 'ab' * 32)
        env.close()

    # ---- V1 默认行为与终态观测 --------------------------------------------
    def test_v1_legacy_default_info_and_truncation_terminal_observation(self):
        env, peer = self.make(max_episode_steps=1)
        obs, info = env.reset(seed=1)
        self.assertEqual(obs.shape, (V1_DIMENSION,))
        self.assertEqual(info['observation_version'], 'v1')
        self.assertEqual(info['task_contract'], 'legacy-v1-1')
        self.assertTrue(info['admission']['eligible'])
        self.assertNotIn('policy_schema', info)
        self.assertFalse(info['quality_summary']['available'])
        obs, reward, terminated, truncated, info = env.step(0)
        self.assertFalse(terminated)
        self.assertTrue(truncated)
        self.assertEqual(info['end_reason'], 'step_limit')
        self.assertEqual(obs.shape, (V1_DIMENSION,))
        np.testing.assert_array_equal(info['terminal_observation'], obs)
        self.assertTrue(np.any(info['terminal_observation'] != 0))  # 真实末观测，非补零
        self.assertEqual(env._steps, 1)

    def test_v1_quality_extension_movement_validation_contract(self):
        env, peer = self.make(peer_quality=True,
                              task_contract='movement-validation-1')
        obs, info = env.reset()
        self.assertEqual(obs.shape, (V1_DIMENSION,))
        self.assertEqual(info['admission']['contract'], 'movement-validation-1')
        self.assertTrue(info['admission']['eligible'])
        summary = info['quality_summary']
        self.assertTrue(summary['available'])
        self.assertFalse(summary['capture_fault'])
        self.assertEqual(summary['groups']['player']['read_status'], 'ok')
        self.assertEqual(summary['terrain']['cells_known'], 289)
        self.assertTrue(summary['fingerprint']['value'].startswith('equipment-v1:'))
        obs, reward, terminated, truncated, info = env.step(2)
        self.assertFalse(terminated or truncated)
        self.assertEqual(obs.shape, (V1_DIMENSION,))

    # ---- V2 policy 观测 ---------------------------------------------------
    def test_v2_policy_observation_reset_step_and_truncation(self):
        env, peer = self.make(peer_observation='v2', observation_version='v2',
                              max_episode_steps=3)
        obs, info = env.reset(seed=7)
        self.assertEqual(obs.shape, (POLICY_DIMENSION,))
        self.assertEqual(obs.dtype, np.float32)
        self.assertTrue(np.isfinite(obs).all())
        self.assertTrue(env.observation_space.contains(obs))
        self.assertEqual(info['observation_version'], 'v2')
        self.assertEqual(info['task_contract'], 'movement-generalization-1')
        self.assertEqual(info['policy_schema'], POLICY_SCHEMA)
        self.assertEqual(info['policy_normalization'], NORMALIZATION_VERSION)
        self.assertEqual(info['observation_metadata']['schema_version'], 'observation-v2-1')
        self.assertTrue(info['admission']['eligible'])
        task = obs[TASK_STATE_OFFSET:]
        self.assertEqual(float(task[TASK_DIRECTION]), 1.0)
        self.assertEqual(float(task[TASK_BEST]), 0.0)
        self.assertEqual(float(task[TASK_STEP]), 0.0)
        self.assertEqual(float(task[TASK_VALID]), 1.0)
        for _ in range(3):
            obs, reward, terminated, truncated, info = env.step(2)
            self.assertEqual(obs.shape, (POLICY_DIMENSION,))
            self.assertTrue(np.isfinite(obs).all())
            self.assertTrue(env.observation_space.contains(obs))
        self.assertFalse(terminated)
        self.assertTrue(truncated)
        self.assertEqual(info['end_reason'], 'step_limit')
        self.assertEqual(info['quality_summary']['available'], True)
        np.testing.assert_array_equal(info['terminal_observation'], obs)
        self.assertTrue(np.any(info['terminal_observation'] != 0))

    def test_v2_success_terminal_observation(self):
        env, peer = self.make(peer_observation='v2', observation_version='v2',
                              max_episode_steps=5,
                              reward_config=MovementRewardConfig(target_distance_px=10))
        env.reset()
        peer.x = 12
        obs, reward, terminated, truncated, info = env.step(2)
        self.assertTrue(terminated)
        self.assertFalse(truncated)
        self.assertEqual(reward, 1.0)
        self.assertEqual(info['end_reason'], 'goal_reached')
        self.assertEqual(obs.shape, (POLICY_DIMENSION,))
        np.testing.assert_array_equal(info['terminal_observation'], obs)
        self.assertTrue(np.any(info['terminal_observation'] != 0))
        task = obs[TASK_STATE_OFFSET:]
        self.assertEqual(float(task[TASK_BEST]), 1.0)
        self.assertNotIn('terminal', info)

    def test_v2_optional_group_errors_are_tolerated(self):
        env, peer = self.make('v2_optional_error', peer_observation='v2',
                              observation_version='v2')
        obs, info = env.reset()
        self.assertTrue(info['admission']['eligible'])
        ignored = info['admission']['ignored_group_errors']
        self.assertTrue(any(code.startswith('terrain') for code in ignored))
        obs, reward, terminated, truncated, info = env.step(0)
        self.assertFalse(terminated or truncated)
        self.assertEqual(obs.shape, (POLICY_DIMENSION,))
        self.assertTrue(any(code.startswith('terrain')
                            for code in info['admission']['ignored_group_errors']))

    # ---- 准入失败：无 transition / 无拼接 ---------------------------------
    def test_v2_required_field_unknown_blocks_transition_without_stitching(self):
        env, peer = self.make('v2_required_unknown', peer_observation='v2',
                              observation_version='v2')
        env.reset()
        peer.x = 40
        with self.assertRaisesRegex(EpisodeInterrupted, 'task_ineligible') as raised:
            env.step(2)
        self.assertEqual(env._steps, 0)
        self.assertEqual(env._reward._best, 0.0)
        self.assertIsNone(env.client.sock)
        admission = raised.exception.diagnostics['admission']
        self.assertFalse(admission['eligible'])
        self.assertTrue(any('run_acceleration' in code or 'speed_cap' in code
                            for code in admission['reason_codes']))
        # 失败 step 不得被旧观测或部分进度补齐；服务端回到空闲后 reset 从新基线开始。
        peer.action = None
        obs, info = env.reset()
        self.assertEqual(env._steps, 0)
        self.assertEqual(env._reward._best, 0.0)
        self.assertEqual(info['reward_components'], {'new_progress': 0.0})
        self.assertEqual(info['start_x_px'], 40.0)
        self.assertEqual(info['best_progress'], 0.0)

    # ---- 死亡终态 ---------------------------------------------------------
    def test_trusted_death_v1_terminal(self):
        env, peer = self.make('trusted_death')
        env.reset()
        obs, reward, terminated, truncated, info = env.step(0)
        self.assertTrue(terminated)
        self.assertFalse(truncated)
        self.assertEqual(reward, 0.0)
        self.assertEqual(info['end_reason'], 'player_dead')
        evidence = info['terminal']['evidence']
        self.assertEqual(evidence['player_dead'], 1.0)
        self.assertEqual(evidence['player_validity'], 1.0)
        self.assertFalse(evidence['capture_fault'])
        self.assertEqual(obs.shape, (V1_DIMENSION,))
        self.assertEqual(obs[3], 1.0)
        np.testing.assert_array_equal(info['terminal_observation'], obs)
        self.assertTrue(np.any(info['terminal_observation'] != 0))
        self.assertEqual(env._reward._best, 0.0)
        self.assertEqual(env._steps, 1)
        self.assertFalse(env._active)
        with self.assertRaisesRegex(EpisodeInterrupted, 'reset_required'):
            env.step(0)

    def test_trusted_death_v2_terminal(self):
        env, peer = self.make('trusted_death', peer_observation='v2',
                              observation_version='v2')
        env.reset()
        obs, reward, terminated, truncated, info = env.step(1)
        self.assertTrue(terminated)
        self.assertFalse(truncated)
        self.assertEqual(reward, 0.0)
        self.assertEqual(info['end_reason'], 'player_dead')
        evidence = info['terminal']['evidence']
        self.assertEqual(evidence['player_read_status'], 'ok')
        self.assertEqual(evidence['player_dead'], 1.0)
        self.assertEqual(evidence['player_dead_mask'], 1.0)
        self.assertFalse(evidence['capture_fault'])
        self.assertEqual(obs.shape, (POLICY_DIMENSION,))
        np.testing.assert_array_equal(info['terminal_observation'], obs)
        self.assertTrue(np.any(info['terminal_observation'] != 0))
        self.assertEqual(env._reward._best, 0.0)

    def test_death_with_sequence_not_advanced_interrupts(self):
        # 死亡样本序号没有越过屏障（过期缓存/重复采样）时只能中断，不能当终态。
        env, peer = self.make('trusted_death_stale')
        env.reset()
        with self.assertRaises(EpisodeInterrupted):
            env.step(0)
        self.assertIsNone(env.client.sock)
        self.assertEqual(env._steps, 0)
        self.assertEqual(env._reward._best, 0.0)

    def test_death_evidence_sequence_guard_is_explicit(self):
        # 白盒校验证据链第 2 条：死亡样本 seq 必须严格大于屏障序号。
        peer = baseline.Peer('trusted_death')
        try:
            peer.action = {'move_x': 0, 'jump': False, 'ticks': 4}
            metadata, values = decode_snapshot(peer.snapshot())
        finally:
            peer.close()
        env = TerrariaEnv(1, timeout=.15)
        self.addCleanup(env.close)
        env._identity = {'transport_instance_id': metadata['transport_instance_id'],
                         'action_world_id': 'b' * 32}
        env._session = metadata['world_session_id']
        sample = Observation(metadata, values, 'advanced', None)
        status = {'state': 'completed', 'applied_ticks': 4, 'action_id': 1}
        with self.assertRaisesRegex(EpisodeInterrupted, 'sequence_not_advanced'):
            env._death_evidence(sample, status, 1, metadata['sample_sequence'])
        evidence = env._death_evidence(sample, status, 1,
                                       metadata['sample_sequence'] - 1)
        self.assertEqual(evidence['player_dead'], 1.0)

    def test_unverified_death_never_returns_transition(self):
        cases = (('death', 'v1'), ('dead_invalid_player', 'v1'),
                 ('death', 'v2'), ('v2_dead_read_error', 'v2'))
        for mode, observation_version in cases:
            with self.subTest(mode=mode):
                env, peer = self.make(
                    mode,
                    peer_observation=observation_version,
                    observation_version=observation_version)
                env.reset()
                with self.assertRaisesRegex(EpisodeInterrupted, 'player_dead_unverified'):
                    env.step(0)
                self.assertIsNone(env.client.sock)
                self.assertFalse(env._active)
                self.assertEqual(env._steps, 0)
                self.assertEqual(env._reward._best, 0.0)

    def test_trusted_death_keeps_connection_for_soft_reset(self):
        env, peer = self.make('trusted_death')
        env.reset()
        obs, reward, terminated, truncated, info = env.step(0)
        self.assertTrue(terminated)
        # 终态后连接可以保留：step 必须先拒绝，reset 才能开始新回合。
        self.assertIsNotNone(env.client.sock)
        connections = peer.connections
        with self.assertRaisesRegex(EpisodeInterrupted, 'reset_required'):
            env.step(0)
        peer.action = None  # 模拟游戏内重生/服务端恢复 enabled && safe
        obs, info = env.reset()
        self.assertEqual(peer.connections, connections)  # 软重置不重连
        self.assertTrue(env._active)
        self.assertEqual(env._steps, 0)
        self.assertEqual(info['best_progress'], 0.0)

    # ---- 软重置 / 重新授权 ------------------------------------------------
    def test_soft_reset_after_truncation_keeps_connection(self):
        env, peer = self.make(peer_observation='v2', observation_version='v2',
                              max_episode_steps=1)
        env.reset()
        connections = peer.connections
        obs, reward, terminated, truncated, info = env.step(0)
        self.assertTrue(truncated)
        self.assertIsNotNone(env.client.sock)
        obs, info = env.reset()
        self.assertEqual(peer.connections, connections)
        self.assertEqual(env._steps, 0)
        self.assertEqual(env._reward._best, 0.0)
        self.assertTrue(env._active)
        self.assertEqual(obs.shape, (POLICY_DIMENSION,))

    def test_reset_after_interruption_reconnects_and_reauthorizes(self):
        env, peer = self.make('cancel')
        env.reset()
        with self.assertRaisesRegex(EpisodeInterrupted, 'action_cancelled'):
            env.step(2)
        self.assertIsNone(env.client.sock)
        self.assertEqual(peer.connections, 1)
        obs, info = env.reset()
        self.assertEqual(peer.connections, 2)
        self.assertTrue(env._active)
        self.assertEqual(env._steps, 0)
        self.assertEqual(env._reward._best, 0.0)
        self.assertEqual(obs.shape, (V1_DIMENSION,))
        with self.assertRaisesRegex(EpisodeInterrupted, 'action_cancelled'):
            env.step(2)

    def test_reset_after_interruption_rejects_unauthorized_context(self):
        env, peer = self.make('cancel')
        env.reset()
        with self.assertRaises(EpisodeInterrupted):
            env.step(2)
        peer.status['enabled'] = False
        with self.assertRaisesRegex(EpisodeInterrupted, 'not_authorized'):
            env.reset()
        self.assertFalse(env._active)
        self.assertIsNone(env.client.sock)
        # 不自动 enable / 不自动重试动作：未授权期间没有任何新动作请求。
        self.assertEqual(sum(k == 11 for _, k in peer.requests), 1)

    def test_v2_no_snapshot_reset_interrupts(self):
        env, peer = self.make('none', peer_observation='v2', observation_version='v2')
        with self.assertRaisesRegex(EpisodeInterrupted, 'no_snapshot'):
            env.reset()
        self.assertFalse(env._active)
        self.assertIsNone(env.client.sock)
        self.assertFalse(any(k == 11 for _, k in peer.requests))


if __name__ == '__main__':
    unittest.main()
