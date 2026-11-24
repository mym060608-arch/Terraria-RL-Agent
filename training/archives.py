"""Local experiment catalog; directory identities never derive from display names."""
from __future__ import annotations
import csv
import math
import re
import gc
import zipfile
import json
import os
from datetime import datetime, timezone
from pathlib import Path
from collections import deque
from rl_agent.boss_reward import reward_parameters


def now():
    return datetime.now(timezone.utc).isoformat(timespec="seconds")


def stamp(moment=None):
    """Archive identity timestamp: local time to the millisecond."""
    moment = moment if moment is not None else datetime.now()
    return moment.strftime("%Y%m%d-%H%M%S-") + f"{moment.microsecond // 1000:03d}"


def atomic_json(path, data):
    pending = path.with_suffix(".tmp")
    with pending.open("w", encoding="utf-8") as stream:
        json.dump(data, stream, ensure_ascii=False, indent=2)
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(pending, path)


PRESETS = {
    key: dict(weapon=weapon, ammo="MusketBall", ammo_count=999,
              armor=["GoldHelmet", "GoldChainmail", "GoldGreaves"],
              accessories=["HermesBoots", "ShinyRedBalloon", "FrogLeg", "EoCShield", "SandstorminaBottle"],
              life=100, mana=20, prefix=0)
    for key, weapon in [("musket", "Musket"), ("undertaker", "TheUndertaker")]
}
VERSIONS = dict(observation_version="boss-12-v1", action_version="boss-multidiscrete-v1", reward_version="boss-v1")


def environment(time_of_day="day", weather="clear"):
    if time_of_day not in ("day", "night") or weather not in ("clear", "rain"):
        raise ValueError("invalid_training_environment")
    return dict(time_of_day=time_of_day, weather=weather)


def config(seconds=30, preset="musket", boss="king_slime", reward_version="boss-v3",
           time_of_day="day", weather="clear", boss_initial_hp_percent=100):
    health_percent(boss_initial_hp_percent)
    if boss != "king_slime":
        raise ValueError("boss_unavailable")
    if preset not in PRESETS:
        raise ValueError("loadout_unavailable")
    cfg = dict(seconds=seconds, boss_id=boss, loadout_id=preset, loadout=PRESETS[preset],
                **VERSIONS, seed=42, action_ticks=12,
                ppo=dict(n_steps=128, batch_size=64, n_epochs=4, learning_rate=0.0003,
                         gamma=0.99, gae_lambda=0.95, clip_range=0.2, ent_coef=0.0,
                         vf_coef=0.5, max_grad_norm=0.5))
    cfg.update(environment(time_of_day, weather), boss_initial_hp_percent=boss_initial_hp_percent)
    cfg.update(reward_version=reward_version, reward_params=reward_parameters(reward_version))
    return cfg


def health_percent(value):
    if type(value) is not int or not 1 <= value <= 100:
        raise ValueError("invalid_boss_initial_hp_percent")
    return value


def directory_label(name):
    """Windows-safe display segment; identity is stored separately in metadata."""
    label = re.sub(r'[<>:"/\\|?*\x00-\x1f\x7f]', '_', name).strip().rstrip('. ')
    # Limit UTF-16 units too (astral characters take two on Windows).
    label = label.encode('utf-16-le')[:96].decode('utf-16-le', errors='ignore').rstrip('. ')
    if not label:
        label = '训练'
    if re.fullmatch(r'(?i:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])', label.split('.')[0].rstrip()):
        label = '_' + label
    return label


class Archives:
    def __init__(self, root):
        self.root = Path(root) / "runs"
        self.cache = {}

    def paths(self):
        return sorted(p for p in self.root.glob("boss-*") if p.is_dir() and not p.is_symlink()
                      and p.resolve().parent == self.root.resolve())

    def path(self, identity):
        # Existing metadata IDs stay unchanged; legacy folders without metadata keep their old ID.
        matches = []
        for path in self.paths():
            try:
                if self.identity(path) == identity:
                    matches.append(path)
            except (ValueError, OSError, KeyError):
                continue
        if len(matches) > 1:
            raise ValueError("duplicate_archive_id")
        if not matches:
            raise ValueError("archive_not_found")
        return matches[0]

    @staticmethod
    def identity(path):
        meta = path / "archive.json"
        if not meta.exists():
            return path.name
        identity = json.loads(meta.read_text(encoding="utf-8"))["id"]
        if not isinstance(identity, str) or not identity:
            raise ValueError("invalid_archive_id")
        return identity

    def read(self, path):
        meta = path / "archive.json"
        if meta.exists():
            data = json.loads(meta.read_text(encoding="utf-8"))
            self.identity(path)
            data["config"].setdefault("boss_id", "king_slime")
            data["config"].setdefault("boss_initial_hp_percent", 100)
            data["config"].setdefault("time_of_day", "day")
            data["config"].setdefault("weather", "clear")
            return data
        old = json.loads((path / "config.json").read_text(encoding="utf-8")) if (path / "config.json").exists() else {}
        cfg = config(old.get("seconds", 30), reward_version=old.get("reward_version", "boss-v1"),
                     boss_initial_hp_percent=old.get("boss_initial_hp_percent", 100))
        cfg.update({k: old[k] for k in ("seed", "action_ticks") if k in old})
        return dict(id=path.name, name=path.name, favorite=False, legacy=True,
                    created_at=datetime.fromtimestamp(path.stat().st_ctime, timezone.utc).isoformat(),
                    last_trained=None, state="legacy", inherited_steps=0, source=None, config=cfg,
                    legacy_note="T06/T07 contract; missing round limit defaults to 30 seconds")

    def write(self, data):
        atomic_json(self.path(data["id"]) / "archive.json", data)

    @staticmethod
    def checkpoints(path):
        # 只接受服务端枚举的本档案文件。排除临时文件、链接及越界路径。
        files = {}
        latest = path / "last.zip"
        if latest.is_file() and not latest.is_symlink() and latest.resolve().parent == path.resolve():
            files["last.zip"] = latest
        folder = path / "checkpoints"
        if folder.is_dir() and folder.resolve() == path.resolve() / "checkpoints":
            for file in sorted(folder.glob("*.zip")):
                if file.is_file() and not file.is_symlink() and file.resolve().parent == folder.resolve():
                    files["checkpoints/" + file.name] = file
        return files

    def inspect(self, path, cfg, *, full=True, model_path=None):
        model_path = model_path if model_path is not None else path / "last.zip"
        if not model_path.exists():
            return None, "no_saved_model", None
        signature = (str(model_path), model_path.stat().st_mtime_ns, model_path.stat().st_size, json.dumps(cfg, sort_keys=True), full)
        if signature in self.cache:
            return self.cache[signature]
        model = None
        try:
            environment(cfg.get("time_of_day", "day"), cfg.get("weather", "clear"))
            health_percent(cfg.get("boss_initial_hp_percent", 100))
            for key, value in VERSIONS.items():
                if key != "reward_version" and cfg.get(key) != value:
                    raise ValueError("incompatible_" + key)
            params = reward_parameters(cfg.get("reward_version"))
            if cfg.get("reward_params", params) != params:
                raise ValueError("incompatible_reward_parameters")
            if cfg["boss_id"] != "king_slime" or cfg["loadout_id"] not in PRESETS:
                raise ValueError("unsupported_boss_or_loadout")
            if not 10 <= cfg["seconds"] <= 600 or not 4 <= cfg["action_ticks"] <= 30:
                raise ValueError("invalid_saved_config")
            if cfg.get("loadout") != PRESETS[cfg["loadout_id"]]:
                raise ValueError("incompatible_loadout_definition")
            with zipfile.ZipFile(model_path) as archive:
                if not {"policy.pth", "policy.optimizer.pth", "data"}.issubset(archive.namelist()):
                    raise ValueError("missing_policy_or_optimizer")
                if not full:
                    summary = json.loads(archive.read("data"))
                    steps = summary.get("num_timesteps")
                    if type(steps) is not int or steps < 0:
                        raise ValueError("invalid_model_steps")
                    # JSON scalars only: never unpickle spaces/policies just to browse archives.
                    actual = dict(cfg["ppo"])
                    for key in actual:
                        value = summary.get(key)
                        if type(value) in (int, float):
                            actual[key] = value
                    result = (steps, "", actual)
                    self.cache = {key: value for key, value in self.cache.items() if key[0] != str(model_path)}
                    self.cache[signature] = result
                    return result
            from stable_baselines3 import PPO
            import numpy as np
            model = PPO.load(model_path, device="cpu")
            if model.observation_space.shape != (12,) or not np.array_equal(getattr(model.action_space, "nvec", []), [3, 2, 2, 3, 2]):
                raise ValueError("incompatible_observation_or_action_space")
            if not model.policy.optimizer.state_dict().get("param_groups"):
                raise ValueError("missing_optimizer")
            # 模型本身是 PPO 参数的依据，尤其旧配置可能未记录全部超参数。
            actual = {}
            for key in config()["ppo"]:
                value = getattr(model, key)
                actual[key] = value(1.0) if callable(value) else value
            result = (int(model.num_timesteps), "", actual)
        except Exception as exc:
            result = (None, f"{type(exc).__name__}: {exc}", None)
        finally:
            if model is not None:
                model = None
                gc.collect()
        # Do not retain stale entries after repeated checkpoint replacement.
        self.cache = {key: value for key, value in self.cache.items() if key[0] != str(model_path)}
        self.cache[signature] = result
        return result

    def stats(self, path):
        count = wins = 0
        recent = deque(maxlen=100)
        life_sum = life_count = 0
        files = [file for file in (path / "episodes.csv", path / "episodes-v2.csv", path / "episodes-v3.csv") if file.exists()]
        for file in files:
            with file.open(encoding="utf-8", newline="") as stream:
                for row in csv.DictReader(stream):
                    try:
                        if row["result"] not in ("victory", "death", "timeout", "despawn"):
                            continue
                        reward = float(row["reward"])
                        if not math.isfinite(reward):
                            continue
                        win = row["result"] == "victory"
                        count += 1
                        wins += win
                        recent.append((win, reward))
                        if row.get("boss_remaining_life"):
                            life_sum += float(row["boss_remaining_life"])
                            life_count += 1
                    except (ValueError, KeyError, TypeError):
                        continue  # Interrupted final CSV lines are not completed episodes.
        return dict(episodes=count if files else None, wins=wins if files else None,
                    win_rate=wins/count if count else None,
                    recent_win_rate=sum(w for w, _ in recent)/len(recent) if recent else None,
                    recent_reward=sum(r for _, r in recent)/len(recent) if recent else None,
                    boss_remaining_life=life_sum/life_count if life_count else None)

    def detail(self, identity, *, full=True):
        path = self.path(identity)
        data = self.read(path)
        steps, error, actual = self.inspect(path, data["config"], full=full)
        if actual is not None:
            data["config"]["ppo"] = actual
        data = dict(data, model_steps=steps, added_steps=max(0, steps-data.get("inherited_steps", 0)) if steps is not None else None,
                    compatible=not error, validation="full" if full else "summary", incompatibility=error, stats=self.stats(path))
        if not data.get("last_trained") and (path / "last.zip").exists():
            data["last_trained"] = datetime.fromtimestamp((path / "last.zip").stat().st_mtime, timezone.utc).isoformat()
        if data.get("state") in ("running", "connecting"):
            data["state"] = "interrupted_or_active"
        if not full:
            data["checkpoints"] = []
            for key, file in self.checkpoints(path).items():
                count, issue, _ = self.inspect(path, data["config"], full=False, model_path=file)
                data["checkpoints"].append(dict(key=key, steps=count, error=issue))
        return data

    def listing(self):
        result = []
        for path in self.paths():
            try:
                item = self.detail(self.identity(path), full=False)
            except Exception as exc:
                item = dict(id=path.name, name=path.name, compatible=False, incompatibility=str(exc), state="invalid")
            result.append(item)
        return sorted(result, key=lambda x: x.get("last_trained") or "", reverse=True)

    def new_identity(self, label, moment=None):
        # 毫秒时间戳作稳定 ID；同一毫秒冲突时追加 -1、-2…，绝不依赖目录名解析。
        base = "boss-" + stamp(moment)
        suffix = 0
        while True:
            identity = base if suffix == 0 else f"{base}-{suffix}"
            if not self.identity_used(identity) and not (self.root / f"{identity}-{label}").exists():
                return identity
            suffix += 1

    def identity_used(self, identity):
        for path in self.paths():
            try:
                if self.identity(path) == identity:
                    return True
            except (ValueError, OSError, KeyError):
                continue
        return False

    def create(self, name, cfg, source=None, moment=None):
        name = self.name(name)
        label = directory_label(name)
        for _ in range(100):
            identity = self.new_identity(label, moment)
            path = self.root / f"{identity}-{label}"
            try:
                path.mkdir(parents=True, exist_ok=False)
                break
            except FileExistsError:
                continue  # 目录在校验与创建之间被占用，换下一个后缀。
        else:
            raise ValueError("archive_directory_conflict")
        data = dict(id=identity, name=name, favorite=False, created_at=now(), last_trained=None,
                    state="created", config=cfg, inherited_steps=source["model_steps"] if source else 0,
                    source=dict(id=source["id"], model_steps=source["model_steps"], optimizer="inherited via PPO.load") if source else None)
        atomic_json(path / "archive.json", data)
        atomic_json(path / "config.json", cfg)
        return data

    @staticmethod
    def name(value):
        if not isinstance(value, str) or len(value) > 80:
            raise ValueError("invalid_name_max_80")
        value = "".join(c for c in value if ord(c) >= 32 and ord(c) != 127)
        return value.strip() or "史莱姆王 " + now()
