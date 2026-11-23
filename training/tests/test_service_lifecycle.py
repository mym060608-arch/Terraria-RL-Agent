import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time
import unittest
from unittest.mock import Mock, patch

from training.service import TrainingService, serve
from training.service_lifecycle import LocalUpdate, UPDATE_EXIT_CODE, PROTOCOL_VERSION
from training.service_control import idle_stop, ROOT


class LifecycleTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        for name in ('training/service.py', 'training/archives.py', 'rl_agent/boss_env.py',
                     'training/requirements.txt', 'rl_agent/requirements.txt'):
            path = self.root/name
            path.parent.mkdir(exist_ok=True)
            path.write_text('x = 1' if name.endswith('.py') else '', encoding='utf-8')
        self.now = 0
        self.monitor = LocalUpdate(self.root, lambda: self.now)
        self.status = dict(state='idle', error='')

    def change(self, text='x = 2'):
        path = self.root/'training/service.py'
        before = path.stat()
        path.write_text(text, encoding='utf-8')
        os.utime(path, ns=(before.st_atime_ns, before.st_mtime_ns))

    def test_idle_update_uses_content_not_size_or_mtime_and_debounces(self):
        self.change()
        self.assertFalse(self.monitor.check(self.status, False))
        self.assertNotEqual(self.monitor.loaded, self.monitor.disk)
        self.now = 29
        self.assertFalse(self.monitor.check(self.status, False))
        self.now = 30
        self.assertTrue(self.monitor.check(self.status, False))

    def test_active_and_saving_never_restart_then_terminal_grace(self):
        self.change()
        for instant, state in ((0,'running'), (40,'waiting_game'), (80,'saving')):
            self.now = instant
            self.status['state'] = state
            self.assertFalse(self.monitor.check(self.status, True))
            self.assertEqual(self.monitor.state, 'waiting_training')
        self.status['state'] = 'completed'
        self.now = 90
        self.assertFalse(self.monitor.check(self.status, False))
        self.now = 100
        self.assertTrue(self.monitor.check(self.status, False))

    def test_save_failure_blocks_exit_and_new_training(self):
        self.change()
        service = TrainingService(self.root)
        service.updates = self.monitor
        service.status.update(state='error', error='metadata_save_failed: disk full')
        service.check_update()
        self.now = 90
        service.check_update()
        self.assertFalse(service.shutdown_requested.is_set())
        self.assertEqual(self.monitor.state, 'save_failed')
        with self.assertRaisesRegex(ValueError, 'save_failed'):
            service.request(dict(command='shutdown'))
        with self.assertRaises(ValueError):
            service.request(dict(command='new'))
        self.assertFalse((self.root/'runs').exists())

    def test_partial_update_and_dependency_change_require_repair(self):
        self.change('def broken(')
        self.assertFalse(self.monitor.check(self.status, False))
        self.assertEqual(self.monitor.state, 'invalid_local_code')
        self.change()
        self.now = 30
        self.assertFalse(self.monitor.check(self.status, False))
        self.now = 60
        self.assertTrue(self.monitor.check(self.status, False))
        (self.root/'training/requirements.txt').write_text('new-dependency')
        self.now = 90
        self.assertFalse(self.monitor.check(self.status, False))
        self.assertEqual(self.monitor.state, 'dependencies_changed')

    def test_restart_sets_exit_code_atomically_and_rejects_new_work(self):
        service = TrainingService(self.root)
        service.updates = self.monitor
        self.change()
        service.check_update()
        self.now = 40
        service.check_update()
        self.assertEqual(service.exit_code, UPDATE_EXIT_CODE)
        self.assertTrue(service.shutdown_requested.is_set())
        with self.assertRaisesRegex(ValueError, 'shutting_down'):
            service.request(dict(command='new'))

    def test_real_save_failure_keeps_checkpoint_and_blocks_shutdown(self):
        from stable_baselines3 import PPO
        from training.tests.test_archives import fake_env
        with patch('rl_agent.boss_env.BossEnv', side_effect=fake_env):
            service = TrainingService(self.root)
            result = service.request(dict(command='new', steps=2))
            service.worker.join(30)
            self.assertEqual(service.status['state'], 'completed', service.status)
            checkpoint = service.latest()
            before = checkpoint.read_bytes()
            with patch.object(PPO, 'save', side_effect=OSError('simulated disk full')):
                service.request(dict(command='resume', archive_id=result['archive_id'], steps=2))
                service.worker.join(30)
            self.assertEqual(service.status['state'], 'error')
            self.assertIn('save_failed', service.status['error'])
            self.assertEqual(checkpoint.read_bytes(), before)
            with self.assertRaisesRegex(ValueError, 'save_failed'):
                service.request(dict(command='shutdown'))
            service.check_update()
            self.assertFalse(service.shutdown_requested.is_set())

    def test_protocol_mismatch_and_metadata_on_all_status_responses(self):
        service = TrainingService(self.root)
        for command in ('new', 'resume', 'branch'):
            with self.assertRaisesRegex(ValueError, 'incompatible_service_protocol'):
                service.request(dict(command=command, client_version=PROTOCOL_VERSION+1))
        for command in ('status', 'archives'):
            result = service.request(dict(command=command))
            self.assertEqual(result['service_version'], PROTOCOL_VERSION)
            self.assertEqual(len(result['service_build']), 64)
        self.assertIsNone(service.worker)

    def test_installer_never_stops_active_service_or_foreign_repository(self):
        for state in ('running', 'saving', 'awaiting_authorization'):
            status = dict(state=state, service_version=5, service_root=str(ROOT))
            with patch('training.service_control.request', return_value=status) as request:
                with self.assertRaisesRegex(RuntimeError, '训练或保存'):
                    idle_stop()
                self.assertEqual(request.call_count, 1)
        with patch('training.service_control.request', return_value=dict(service_root=str(self.root))):
            with self.assertRaisesRegex(RuntimeError, 'another_repository'):
                idle_stop()
        with patch('training.service_control.request', side_effect=ConnectionRefusedError):
            self.assertEqual(idle_stop()['state'], 'offline')
        with patch('training.service_control.request', side_effect=TimeoutError):
            with self.assertRaises(TimeoutError):
                idle_stop()

    @unittest.skipUnless(sys.platform == 'win32', 'Windows task recovery script')
    def test_panel_recovery_script_never_registers_or_restarts_running_tasks(self):
        import re
        source = (ROOT/'terraria_mod/TerrariaRLBridge/Training/TrainingServiceRecovery.cs').read_text(encoding='utf-8')
        script = re.search(r'const string script = """(.*?)""";', source, re.S).group(1)
        for state, missing, invalid, short_user, expected in (
            ('Ready', False, False, False, 'MOCK_START'),
            ('Ready', False, False, True, 'MOCK_START'),
            ('Ready', False, False, 'sid', 'MOCK_START'),
            ('Ready', False, False, 'foreign', '不匹配'),
            ('Running', False, False, False, '仍在运行'),
            ('Disabled', False, False, False, '已禁用'),
            ('Ready', True, False, False, '尚未初始化'),
            ('Ready', False, True, False, '不匹配')):
            task_root = str(ROOT).replace("'", "''")
            mock = f"""
function Get-ScheduledTask {{
    if (${str(missing).lower()}) {{ return $null }}
    $user={"'S-1-5-18'" if short_user == 'foreign' else '[System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value' if short_user == 'sid' else '[Environment]::UserName' if short_user else '[System.Security.Principal.WindowsIdentity]::GetCurrent().Name'}
    return [pscustomobject]@{{TaskName='TerrariaRLBridge-TrainingService';State='{state}';
      Principal=[pscustomobject]@{{UserId=$user}};
      Actions=@([pscustomobject]@{{Execute='{task_root}\\.venv-train\\Scripts\\pythonw.exe';
        WorkingDirectory='{task_root}';Arguments='{('wrong' if invalid else '-m training.service')}'}})}}
}}
function Start-ScheduledTask {{ Write-Output 'MOCK_START' }}
function Register-ScheduledTask {{ throw 'must not register' }}
function Stop-ScheduledTask {{ throw 'must not kill' }}
""".replace('\\\\', '\\')
            file = self.root/'recovery.ps1'
            file.write_text(mock+script, encoding='utf-8-sig')
            result = subprocess.run(['powershell.exe','-NoProfile','-NonInteractive','-File',str(file)],
                                    stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=20)
            output = result.stdout.decode('utf-8')
            self.assertIn(expected, output, result.stderr.decode(errors='replace'))
            self.assertEqual(output.count('MOCK_START'), 1 if expected == 'MOCK_START' else 0)

    def test_abnormal_process_exit_releases_port_and_new_instance_starts_idle(self):
        # Real subprocesses and sockets; no game, scheduled task, training or user archives.
        with socket.socket() as probe:
            probe.bind(('127.0.0.1', 0))
            port = probe.getsockname()[1]
        code = ('from training.service import TrainingService,serve; '
                f'serve(TrainingService({str(self.root)!r}),port={port})')
        def launch():
            return subprocess.Popen([sys.executable, '-c', code], stdout=subprocess.DEVNULL,
                                    stderr=subprocess.DEVNULL)
        def status(process):
            from training.service_control import request
            deadline = time.monotonic()+10
            while time.monotonic()<deadline:
                if process.poll() is not None:
                    self.fail('child exited before listening')
                try:
                    return request('status',port)
                except OSError:
                    time.sleep(.05)
            self.fail('child startup timeout')
        first = launch()
        try:
            self.assertEqual(status(first)['state'],'idle')
            duplicate = launch()
            try:
                self.assertNotEqual(duplicate.wait(timeout=10),0)
            finally:
                if duplicate.poll() is None: duplicate.kill(); duplicate.wait()
            first.kill(); first.wait(timeout=10)
            restarted = launch()
            try:
                self.assertEqual(status(restarted)['state'],'idle')
                from training.service_control import request
                request('shutdown',port)
                self.assertEqual(restarted.wait(timeout=10),0)
            finally:
                if restarted.poll() is None: restarted.kill(); restarted.wait()
        finally:
            if first.poll() is None: first.kill(); first.wait()


if __name__ == '__main__':
    unittest.main()
