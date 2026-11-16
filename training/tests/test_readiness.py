"""training/readiness.py：JSON 报告、返回码、离线 acceptance 命令。"""
from __future__ import annotations

import contextlib
import io
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import unittest

import helpers
from training import experiment, readiness


def _run_main(arguments):
    buffer = io.StringIO()
    with contextlib.redirect_stdout(buffer):
        code = readiness.main(arguments)
    return code, buffer.getvalue()


@unittest.skipUnless(helpers.runtime_available(), "rl_agent runtime modules unavailable")
class ReadinessCliTest(unittest.TestCase):
    def test_offline_config_reports_ready(self):
        code, output = _run_main(["--config", str(helpers.CONFIG_PATH)])
        self.assertEqual(code, 0, msg=output)
        report = json.loads(output)
        self.assertEqual(report["schema"], readiness.READINESS_SCHEMA)
        self.assertTrue(report["ok"])
        self.assertTrue(report["preflight"]["ok"])
        self.assertEqual(report["preflight"]["errors"], [])
        config = experiment.load_config(helpers.CONFIG_PATH)
        self.assertEqual(report["config"]["fingerprint"], config.fingerprint())
        self.assertEqual(report["config"]["model_version"], config.model_version())
        self.assertEqual(report["config"]["num_envs"], 1)
        self.assertEqual(report["runtime"]["policy_dimension"], 3493)
        self.assertEqual(report["runtime"]["policy_schema"], "policy-observation-1")
        self.assertTrue(report["notes"])
        check_names = [check["name"] for check in report["preflight"]["checks"]]
        self.assertIn("mask_binary", check_names)
        self.assertIn("terminal_observation", check_names)

    def test_missing_config_returns_exit_2(self):
        missing = pathlib.Path(tempfile.gettempdir()) / "missing-training-config.json"
        if missing.exists():
            missing.unlink()
        code, output = _run_main(["--config", str(missing)])
        self.assertEqual(code, 2)
        report = json.loads(output)
        self.assertFalse(report["ok"])
        self.assertEqual(report["error"]["code"], "config_unreadable")

    def test_version_mismatch_config_returns_exit_2(self):
        config = helpers.make_config(policy={"policy_observation_version": "policy-observation-0"})
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "bad.json"
            path.write_text(config.to_json(indent=2), encoding="utf-8")
            code, output = _run_main(["--config", str(path)])
        self.assertEqual(code, 2)
        report = json.loads(output)
        self.assertEqual(report["error"]["code"], "policy_schema_mismatch")

    def test_invalid_sample_steps_returns_exit_2(self):
        code, output = _run_main(["--config", str(helpers.CONFIG_PATH), "--sample-steps", "0"])
        self.assertEqual(code, 2)
        self.assertEqual(json.loads(output)["error"]["code"], "invalid_arguments")

    def test_output_file_option(self):
        with tempfile.TemporaryDirectory() as directory:
            target = pathlib.Path(directory) / "readiness.json"
            code, output = _run_main(["--config", str(helpers.CONFIG_PATH), "--output", str(target)])
            self.assertEqual(code, 0)
            self.assertTrue(target.is_file())
            self.assertEqual(json.loads(target.read_text(encoding="utf-8")), json.loads(output))

    def test_acceptance_command_from_repository_root(self):
        environment = dict(os.environ)
        environment["PYTHONIOENCODING"] = "utf-8"
        completed = subprocess.run(
            [sys.executable, "-m", "training.readiness",
             "--config", "training/configs/movement-v2-offline.json"],
            cwd=str(helpers.REPO_ROOT),
            capture_output=True,
            text=True,
            encoding="utf-8",
            env=environment,
            timeout=120,
            check=False,
        )
        self.assertEqual(completed.returncode, 0, msg=completed.stdout + completed.stderr)
        report = json.loads(completed.stdout)
        self.assertTrue(report["ok"])
        self.assertTrue(report["preflight"]["synthetic"])


if __name__ == "__main__":
    unittest.main()
