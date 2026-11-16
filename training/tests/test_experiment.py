"""training/experiment.py：schema、校验、指纹、版本追溯、JSON 往返。"""
from __future__ import annotations

import pathlib
import tempfile
import unittest

import helpers
from training import experiment
from training.experiment import ExperimentConfig, ExperimentConfigError


class ExperimentConfigTest(unittest.TestCase):
    def assert_code(self, code, callable_, *args, **kwargs):
        with self.assertRaises(ExperimentConfigError) as raised:
            callable_(*args, **kwargs)
        self.assertEqual(raised.exception.code, code, msg=str(raised.exception))
        return raised.exception

    def test_valid_config_validate_with_injected_runtime(self):
        config = helpers.make_config()
        config.validate(runtime_versions=helpers.FAKE_RUNTIME)
        self.assertEqual(config.schema, experiment.EXPERIMENT_SCHEMA)
        self.assertEqual(config.env.num_envs, 1)

    def test_offline_config_file_matches_schema_and_validates(self):
        config = experiment.load_config(helpers.CONFIG_PATH)
        config.validate(runtime_versions=helpers.FAKE_RUNTIME)
        self.assertEqual(config.env.observation_version, "v2")
        self.assertEqual(config.env.task_contract, "movement-generalization-1")
        self.assertEqual(config.policy.policy_observation_version, "policy-observation-1")
        self.assertEqual(config.versions.quality_schema, "observation-quality-1")
        self.assertEqual(config.versions.admission_schema, "task-admission-1")
        self.assertEqual(config.versions.action_protocol, "tcp-action-v2")
        self.assertEqual(config.versions.control, "remote-actions-1")
        self.assertTrue(config.model.version, "offline config must be stamped with model.version")
        self.assertEqual(config.model.version, config.model_version())
        self.assertEqual(len(config.fingerprint()), 64)

    def test_json_round_trip(self):
        config = helpers.make_config()
        restored = ExperimentConfig.from_json(config.to_json(indent=2))
        self.assertEqual(config.to_dict(), restored.to_dict())
        self.assertEqual(config.fingerprint(), restored.fingerprint())
        self.assertEqual(config.model_version(), restored.model_version())

    def test_fingerprint_stable_and_ignores_model_version(self):
        config = helpers.make_config()
        first = config.fingerprint()
        self.assertEqual(first, config.fingerprint())
        self.assertRegex(first, r"^[0-9a-f]{64}$")
        stamped = helpers.make_config(model={"version": "mv-0123456789abcdef"})
        self.assertEqual(first, stamped.fingerprint())
        other = helpers.make_config(seed=8)
        self.assertNotEqual(first, other.fingerprint())

    def test_model_version_changes_with_versions_and_revision(self):
        config = helpers.make_config()
        baseline = config.model_version()
        self.assertRegex(baseline, r"^mv-[0-9a-f]{16}$")
        self.assertEqual(baseline, config.model_version())
        moved_revision = helpers.make_config(reproducibility={"code_revision": "deadbeef"})
        self.assertNotEqual(baseline, moved_revision.model_version())
        moved_seed = helpers.make_config(seed=9)
        self.assertNotEqual(baseline, moved_seed.model_version())

    def test_stored_model_version_must_match_derived(self):
        config = helpers.make_config()
        stamped = helpers.make_config(model={"version": config.model_version()})
        stamped.validate(runtime_versions=helpers.FAKE_RUNTIME)
        stale = helpers.make_config(model={"version": "mv-ffffffffffffffff"})
        self.assert_code("model_version_stale", stale.validate, runtime_versions=helpers.FAKE_RUNTIME)

    def test_unknown_schema_rejected(self):
        data = helpers.make_config_dict()
        data["schema"] = "experiment-config-2"
        self.assert_code("unsupported_experiment_schema", ExperimentConfig.from_dict, data)

    def test_unknown_or_missing_keys_rejected(self):
        extra = helpers.make_config_dict()
        extra["extra_key"] = 1
        self.assert_code("invalid_config", ExperimentConfig.from_dict, extra)
        missing = helpers.make_config_dict()
        del missing["reward"]
        self.assert_code("invalid_config", ExperimentConfig.from_dict, missing)

    def test_invalid_json_rejected(self):
        self.assert_code("invalid_config_json", ExperimentConfig.from_json, "{not json")

    def test_single_instance_rule(self):
        data = helpers.make_config_dict()
        data["env"]["num_envs"] = 2
        self.assert_code("invalid_config", ExperimentConfig.from_dict, data)
        config = helpers.make_config()
        broken = experiment.EnvSettings(num_envs=2, port=config.env.port,
                                        action_ticks=config.env.action_ticks,
                                        max_episode_steps=config.env.max_episode_steps,
                                        timeout=config.env.timeout,
                                        observation_version=config.env.observation_version,
                                        task_contract=config.env.task_contract,
                                        required_fingerprint=None)
        self.assert_code("invalid_single_instance", broken.validate)

    def test_range_validation(self):
        cases = [
            ("env.action_ticks", 0),
            ("env.action_ticks", 31),
            ("env.max_episode_steps", 0),
            ("env.timeout", 0),
            ("env.timeout", 6.0),
            ("env.port", 0),
            ("env.port", 65536),
            ("reward.direction", 2),
            ("reward.target_distance_px", 0),
            ("reward.max_step_displacement_px", -1.0),
            ("seed", -1),
        ]
        for path, value in cases:
            with self.subTest(path=path, value=value):
                data = helpers.make_config_dict()
                node = data
                keys = path.split(".")
                for key in keys[:-1]:
                    node = node[key]
                node[keys[-1]] = value
                self.assert_code("invalid_config", ExperimentConfig.from_dict, data)

    def test_observation_version_and_contract_mismatch(self):
        mismatched = helpers.make_config_dict(env={"observation_version": "v2",
                                                   "task_contract": "legacy-v1-1"},
                                              versions={"observation_schema": "observation-v2-1"})
        config = ExperimentConfig.from_dict(mismatched)
        self.assert_code("contract_observation_version_mismatch", config.validate,
                         runtime_versions=helpers.FAKE_RUNTIME)
        unknown = helpers.make_config_dict(env={"task_contract": "movement-contract-9"})
        config = ExperimentConfig.from_dict(unknown)
        self.assert_code("unknown_task_contract", config.validate,
                         runtime_versions=helpers.FAKE_RUNTIME)

    def test_observation_schema_mismatch(self):
        data = helpers.make_config_dict(versions={"observation_schema": "observation-v2-0"})
        config = ExperimentConfig.from_dict(data)
        self.assert_code("observation_schema_mismatch", config.validate,
                         runtime_versions=helpers.FAKE_RUNTIME)

    def test_policy_and_normalization_version_mismatch(self):
        wrong_policy = helpers.make_config_dict(policy={"policy_observation_version": "policy-observation-2"})
        self.assert_code("policy_schema_mismatch",
                         ExperimentConfig.from_dict(wrong_policy).validate,
                         runtime_versions=helpers.FAKE_RUNTIME)
        wrong_norm = helpers.make_config_dict(policy={"normalization_version": "policy-normalization-2"})
        self.assert_code("normalization_version_mismatch",
                         ExperimentConfig.from_dict(wrong_norm).validate,
                         runtime_versions=helpers.FAKE_RUNTIME)
        wrong_quality = helpers.make_config_dict(versions={"quality_schema": "observation-quality-2"})
        self.assert_code("quality_schema_mismatch",
                         ExperimentConfig.from_dict(wrong_quality).validate,
                         runtime_versions=helpers.FAKE_RUNTIME)
        wrong_admission = helpers.make_config_dict(versions={"admission_schema": "task-admission-2"})
        self.assert_code("admission_schema_mismatch",
                         ExperimentConfig.from_dict(wrong_admission).validate,
                         runtime_versions=helpers.FAKE_RUNTIME)

    def test_action_and_control_protocol_are_fixed(self):
        wrong_action = helpers.make_config_dict(versions={"action_protocol": "tcp-action-v1"})
        self.assert_code("invalid_action_protocol", ExperimentConfig.from_dict, wrong_action)
        wrong_control = helpers.make_config_dict(versions={"control": "manual-1"})
        self.assert_code("invalid_control_protocol", ExperimentConfig.from_dict, wrong_control)

    def test_required_fingerprint_rules(self):
        legacy = helpers.make_v1_config()
        self.assertIsNone(legacy.env.required_fingerprint)
        legacy_with_fingerprint = helpers.make_v1_config(
            env={"required_fingerprint": "equipment-v1:deadbeef"})
        self.assert_code("required_fingerprint_not_supported",
                         legacy_with_fingerprint.validate,
                         runtime_versions=helpers.FAKE_RUNTIME)
        validation = helpers.make_v1_config(
            env={"task_contract": "movement-validation-1",
                 "required_fingerprint": "equipment-v1:deadbeef"})
        validation.validate(runtime_versions=helpers.FAKE_RUNTIME)
        malformed = helpers.make_config_dict(env={"required_fingerprint": "not-a-fingerprint"})
        self.assert_code("invalid_config", ExperimentConfig.from_dict, malformed)

    def test_v1_config_uses_v1_runtime_versions(self):
        config = helpers.make_v1_config()
        config.validate(runtime_versions=helpers.FAKE_RUNTIME)
        self.assertEqual(config.env.observation_version, "v1")
        self.assertEqual(config.env.task_contract, "legacy-v1-1")
        # 显式 v1 schema 不匹配（把 v2 schema 塞进 v1 配置）
        data = helpers.v1_config_dict()
        data["versions"]["observation_schema"] = "observation-v2-1"
        config = ExperimentConfig.from_dict(data)
        self.assert_code("observation_schema_mismatch", config.validate,
                         runtime_versions=helpers.FAKE_RUNTIME)

    def test_timestamp_must_be_utc(self):
        for value in ("not-a-timestamp", "2026-11-16T00:00:00", "2026-11-16T00:00:00+08:00"):
            with self.subTest(value=value):
                data = helpers.make_config_dict(reproducibility={"created_at_utc": value})
                self.assert_code("invalid_config", ExperimentConfig.from_dict, data)

    def test_load_config_reports_unreadable_path(self):
        with self.assertRaises(ExperimentConfigError) as raised:
            experiment.load_config(pathlib.Path(tempfile.gettempdir()) / "does-not-exist-training.json")
        self.assertEqual(raised.exception.code, "config_unreadable")

    def test_load_config_from_temp_file(self):
        config = helpers.make_config()
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "config.json"
            path.write_text(config.to_json(indent=2), encoding="utf-8")
            restored = experiment.load_config(path)
        self.assertEqual(config.to_dict(), restored.to_dict())

    def test_git_state_is_read_only_best_effort(self):
        state = experiment.git_state(helpers.REPO_ROOT)
        self.assertIsInstance(state, dict)
        self.assertIn("code_revision", state)
        self.assertIsInstance(state["dirty"], bool)
        self.assertIsInstance(state["available"], bool)
        capture = experiment.capture_reproducibility(helpers.REPO_ROOT)
        self.assertTrue(capture.created_at_utc.endswith("Z"))
        self.assertIsInstance(capture.dirty, bool)

    @unittest.skipUnless(helpers.runtime_available(), "rl_agent runtime modules unavailable")
    def test_validate_against_real_runtime_constants(self):
        config = experiment.load_config(helpers.CONFIG_PATH)
        config.validate()  # 使用真实 rl_agent 运行时常量
        self.assertIn(config.env.observation_version, ("v1", "v2"))


if __name__ == "__main__":
    unittest.main()
