"""不接游戏；可选 SB3 测试只运行小规模 CPU 合成训练。"""
from dataclasses import asdict, replace
from pathlib import Path
import json
import tempfile
import unittest
from unittest.mock import patch
import zipfile

import numpy as np
from training.toolkit_config import load, compatibility
from training.records import Store, RecordedEnv, read_jsonl
from training.session import make_env, dependencies, checkpoint_metadata, require_framework, run, await_authorization
from rl_agent.terraria_env import EpisodeInterrupted
from evaluation.report import summarize

ROOT = Path(__file__).resolve().parents[2]


class ToolkitTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.config = load(ROOT / "training/configs/ppo-offline.json")

    def wrapped(self, base=None, **changes):
        config = replace(self.config, **changes)
        env = RecordedEnv(base or make_env(config), config, Store(self.root / "run"))
        self.addCleanup(env.close)
        return env

    def test_invalid_parameters(self):
        for key, value in {"n_steps": 1, "batch_size": 3, "gamma": float("nan"), "ent_coef": -1,
                           "name": "../escape", "death_window": False, "backend": "other",
                           "device": "typo", "reward_version": "old"}.items():
            with self.subTest(key=key), self.assertRaises((ValueError, TypeError)):
                replace(self.config, **{key: value}).validate()

    def test_spaces_and_success_log(self):
        env = self.wrapped()
        obs, _ = env.reset()
        self.assertEqual(obs.shape, (3493,))
        self.assertEqual(env.action_space.n, 3)
        for _ in range(200):
            obs, reward, terminated, truncated, info = env.step(2)
            if terminated or truncated:
                break
        self.assertTrue(terminated)
        np.testing.assert_equal(obs, info["terminal_observation"])
        rows = list(read_jsonl(env.store.root / "metrics/episodes.jsonl"))
        self.assertEqual(rows[0]["reason"], "goal_reached")
        self.assertAlmostEqual(rows[0]["reward"], 1)

    def test_truncation(self):
        env = self.wrapped()
        env.reset()
        for _ in range(200):
            _, _, term, trunc, _ = env.step(0)
        self.assertFalse(term)
        self.assertTrue(trunc)
        self.assertEqual(summarize(env.store.root)["truncation_rate"], 1)

    def test_interruption_no_fabricated_step(self):
        from training.synthetic import SyntheticMovementEnv
        base = SyntheticMovementEnv(self.config.validate(), scripted_interruptions={1: "disconnected"})
        env = self.wrapped(base)
        env.reset()
        env.step(2)
        with self.assertRaises(EpisodeInterrupted):
            env.step(2)
        self.assertEqual(env.steps, 1)
        self.assertEqual(len(env.window), 1)
        row = list(read_jsonl(env.store.root / "metrics/episodes.jsonl"))[0]
        self.assertFalse(row["complete"])
        self.assertFalse(row["terminated"])
        self.assertFalse(row["truncated"])
        self.assertEqual(summarize(env.store.root)["interruption_rate"], 1)

    def test_death_evidence(self):
        base = make_env(self.config)
        original = base.step
        def death(action):
            obs, reward, _, _, info = original(action)
            info.update(end_reason="player_dead", terminal={"cause": "death", "evidence": {"fixture": True}}, terminal_observation=obs.copy())
            return obs, reward, True, False, info
        base.step = death
        env = self.wrapped(base)
        env.reset()
        env.step(2)
        row = list(read_jsonl(env.store.root / "events/deaths.jsonl"))[0]
        self.assertEqual(row["cause"], "unknown")
        self.assertEqual(len(row["window"]), 1)
        self.assertIn("quality", row["last_observed"])

    def test_reset_dead_is_interruption(self):
        base = make_env(self.config)
        def fail(**kwargs):
            raise EpisodeInterrupted("player_dead")
        base.reset = fail
        env = self.wrapped(base)
        with self.assertRaises(EpisodeInterrupted):
            env.reset()
        self.assertFalse((env.store.root / "events/deaths.jsonl").exists())
        self.assertFalse(list(read_jsonl(env.store.root / "metrics/episodes.jsonl"))[0]["complete"])

    def test_tail_detection(self):
        path = self.root / "bad.jsonl"
        for payload in ('{}\n{"x":', '{}\n{}', '{}\nBAD\n'):
            path.write_text(payload)
            with self.assertRaisesRegex(ValueError, "JSONL"):
                list(read_jsonl(path))

    def test_budget_and_bounded_window(self):
        env = self.wrapped(data_level="detailed", trajectory_max_bytes=100, death_window=2)
        env.reset()
        for _ in range(8):
            env.step(0)
        self.assertEqual(len(env.window), 2)
        path = env.store.root / "trajectories/sampled.jsonl"
        self.assertTrue(not path.exists() or path.stat().st_size <= 100)

    def test_directory_isolation(self):
        Store(self.root / "one")
        with self.assertRaises(FileExistsError):
            Store(self.root / "one")
        Store(self.root / "two")

    def test_checkpoint_contract_rejection(self):
        path = self.root / "fixture.zip"
        meta = {"schema": "ppo-checkpoint-1", "config": asdict(self.config),
                "compatibility": compatibility(self.config), "dependencies": dependencies()}
        with zipfile.ZipFile(path, "w") as z:
            z.writestr("toolkit.json", json.dumps(meta))
        checkpoint_metadata(path, self.config)
        for config in (replace(self.config, gamma=0.5), replace(self.config, backend="game")):
            with self.assertRaisesRegex(ValueError, "incompatible"):
                checkpoint_metadata(path, config)

    def test_checkpoint_failed_save_preserves_pointer(self):
        from training.session import save_checkpoint
        from unittest.mock import Mock
        store = Store(self.root / "checkpoint-run")
        model = Mock(num_timesteps=8)
        def save(f):
            with zipfile.ZipFile(f, "w") as z:
                z.writestr("dummy", "not an SB3 model")
        model.save.side_effect = save
        torch = Mock()
        torch.get_rng_state.return_value.tolist.return_value = [1, 2]
        torch.cuda.is_available.return_value = False
        with patch.dict("sys.modules", {"torch": torch}):
            first = save_checkpoint(model, self.config, store)
            pointer = (store.root / "checkpoints/latest.json").read_bytes()
            model.save.side_effect = OSError("disk full")
            with self.assertRaises(OSError):
                save_checkpoint(model, self.config, store)
        self.assertTrue(first.exists())
        self.assertEqual(pointer, (store.root / "checkpoints/latest.json").read_bytes())

    def test_missing_optional_dependencies(self):
        with patch("training.session.dependencies", return_value={"torch": None}):
            with self.assertRaisesRegex(RuntimeError, "torch"):
                require_framework()

    def test_manual_authorization_only(self):
        from unittest.mock import Mock
        env = Mock()
        env._status.side_effect = [
            dict(transport_instance_id="a", action_world_id="b", enabled=False, safe=True),
            dict(transport_instance_id="a", action_world_id="b", enabled=True, safe=True)]
        with patch("training.session.time.sleep"):
            await_authorization(env, replace(self.config, backend="game"))
        env.client.connect.assert_called_once()
        env.step.assert_not_called()
        env.client.action.assert_not_called()

    def test_authorization_identity_change_aborts(self):
        from unittest.mock import Mock
        env = Mock()
        env._status.side_effect = [
            dict(transport_instance_id="a", action_world_id="b", enabled=False, safe=True),
            dict(transport_instance_id="a", action_world_id="c", enabled=True, safe=True)]
        with patch("training.session.time.sleep"), self.assertRaises(EpisodeInterrupted):
            await_authorization(env, replace(self.config, backend="game"))
        env.client.connect.assert_called_once()

    @unittest.skipUnless(all(dependencies().values()), "optional torch/SB3/TensorBoard not installed")
    def test_real_sb3_smoke_resume_evaluate(self):
        from evaluation.evaluate import evaluate
        from stable_baselines3 import PPO
        config = replace(self.config, output_dir=str(self.root), total_timesteps=16, n_steps=8,
                         batch_size=4, n_epochs=1, checkpoint_interval=8, evaluation_episodes=1)
        root = run(config)
        path, meta = checkpoint_metadata(root / "checkpoints/latest.json", config)
        self.assertEqual(meta["timesteps"], 16)
        files = sorted((root / "checkpoints").glob("step-0-*.zip"))
        before, after = PPO.load(files[0]), PPO.load(path)
        self.assertTrue(any(not np.array_equal(a.detach().numpy(), b.detach().numpy())
                            for a, b in zip(before.policy.parameters(), after.policy.parameters())))
        resumed = run(config, path)
        _, resumed_meta = checkpoint_metadata(resumed / "checkpoints/latest.json", config)
        self.assertEqual(resumed_meta["timesteps"], 32)
        _, report = evaluate(path, config)
        self.assertEqual(report["attempted"], 1)


if __name__ == "__main__":
    unittest.main()
