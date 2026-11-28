"""Content-based local update detection; no downloads, process kills or training imports."""
import hashlib
from pathlib import Path

PROTOCOL_VERSION = 8
UPDATE_EXIT_CODE = 75  # Task Scheduler RestartOnFailure, delayed and bounded.
BUSY = {'connecting', 'awaiting_authorization', 'running', 'waiting_game', 'saving'}


def source_version(root):
    root = Path(root)
    code, dependencies = hashlib.sha256(), hashlib.sha256()
    for required in ('training/service.py', 'training/archives.py', 'rl_agent/boss_env.py'):
        if not (root / required).is_file():
            raise ValueError('incomplete_local_repository: ' + required)
    for folder in ('training', 'rl_agent', 'evaluation'):
        for path in sorted((root / folder).rglob('*.py')):
            if 'tests' in path.parts or '__pycache__' in path.parts:
                continue
            raw = path.read_bytes()
            compile(raw, str(path), 'exec')  # Validate syntax only; never execute updated code here.
            code.update(path.relative_to(root).as_posix().encode() + b'\0' + raw)
        if folder == 'evaluation': continue
        dependencies.update(folder.encode() + b'\0' + (root / folder / 'requirements.txt').read_bytes())
    return code.hexdigest(), dependencies.hexdigest()


class LocalUpdate:
    def __init__(self, root, clock):
        self.root, self.clock = root, clock
        self.loaded, self.dependencies = source_version(root)
        self.disk = self.loaded
        self.state, self.reason = 'current', ''
        self.next_check = 0
        self.candidate, self.candidate_since = None, 0
        self.idle_since = None

    def check(self, status, worker_alive, *, force=False):
        now = self.clock()
        busy = worker_alive or status['state'] in BUSY
        if busy:
            self.idle_since = None
        elif self.idle_since is None:
            self.idle_since = now
        if 'save_failed' in status.get('error', ''):
            self.state, self.reason = 'save_failed', '保存失败，禁止自动重启；请检查磁盘和日志'
            return False
        if force or now >= self.next_check:
            self.next_check = now + 30
            try:
                self.disk, dependencies = source_version(self.root)
                if dependencies != self.dependencies:
                    self.state, self.reason = 'dependencies_changed', '依赖清单已更新，请停止保存后运行一键安装入口'
                    return False
                if self.disk == self.loaded:
                    self.candidate = None
                    self.state, self.reason = 'current', ''
                    return False
                self.state, self.reason = "checking", "正在确认本地代码更新"
                if self.candidate != self.disk:
                    self.candidate, self.candidate_since = self.disk, now
            except (OSError, ValueError, SyntaxError) as exc:
                self.candidate = None
                self.state, self.reason = 'invalid_local_code', '本地代码不完整或语法错误，请完成仓库更新：' + str(exc)
                return False
        if self.state in ('dependencies_changed', 'invalid_local_code'):
            return False
        if self.candidate is None:
            return False
        if busy:
            self.state, self.reason = 'waiting_training', '本地代码已更新，等待训练结束并保存后重启'
            return False
        self.state, self.reason = 'restart_pending', '本地代码已更新，空闲确认后重启（约 1–2 分钟）'
        return now - self.candidate_since >= 30 and now - self.idle_since >= 10

    def metadata(self):
        return dict(service_version=PROTOCOL_VERSION, service_build=self.loaded,
                    disk_build=self.disk, update_state=self.state, update_reason=self.reason)
