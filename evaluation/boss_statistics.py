"""Boss CSV analytics. Missing historical measurements remain None."""
import csv
import math
from collections import deque, Counter
from pathlib import Path

RESULTS = ('victory', 'death', 'timeout', 'despawn')
PARTS = ('boss_damage_reward', 'player_hurt_penalty', 'terminal_reward', 'step_penalty')
METRICS = ('reward', 'boss_ratio', 'player_ratio', 'survival_seconds', 'kill_seconds', 'boss_remaining_life') + PARTS

def number(value):
    try:
        value = float(value)
        return value if math.isfinite(value) else None
    except (ValueError, TypeError):
        return None

def normalize(row):
    if row.get('result') not in RESULTS or number(row.get('reward')) is None:
        return None
    out = dict(row)
    for key in METRICS + ('model_steps',):
        out[key] = number(row.get(key))
    def ratio(n, d):
        n, d = number(row.get(n)), number(row.get(d))
        return n / d if n is not None and d is not None and d > 0 else None
    out['boss_ratio'] = ratio('boss_damage', 'boss_initial_life')
    out['player_ratio'] = ratio('player_life_lost', 'player_max_life')
    out['kill_seconds'] = out['survival_seconds'] if row['result'] == 'victory' else None
    out['win'] = int(row['result'] == 'victory')
    return out

def read_rows(path):
    seen = set()
    legacy_files = {}
    for file in sorted(Path(path).glob('episodes*.csv'), key=lambda p: ({'episodes.csv':0,'episodes-v2.csv':1,'episodes-v3.csv':2,'episodes-stats.csv':3}.get(p.name,4),p.name)):
        if file.is_symlink():
            continue
        with file.open(encoding='utf-8-sig', newline='') as stream:
            for raw in csv.DictReader(stream):
                row = normalize(raw)
                if row is None:
                    continue
                identity = raw.get('episode_id')
                if identity:
                    if identity in seen: continue
                    seen.add(identity)
                else:
                    # 旧回合号会在重启后复用；仅消除跨文件的相同记录，保留同文件重复轮次。
                    key = tuple(raw.get(k, '') for k in ('round', 'result', 'survival_seconds', 'boss_damage', 'reward'))
                    if key in legacy_files and legacy_files[key] != file.name: continue
                    legacy_files[key] = file.name
                yield row

def mean(rows, key):
    values = [r[key] for r in rows if r.get(key) is not None]
    return dict(value=sum(values)/len(values) if values else None, n=len(values))

class Statistics:
    def __init__(self, rows=(), *, evaluation=False):
        self.evaluation = evaluation
        self.counts = Counter()
        self.sums = Counter()
        self.samples = Counter()
        self.recent = deque(maxlen=100)
        self.points = deque(maxlen=400)
        self.best = None
        for row in rows: self.add(row)

    def add(self, row):
        if row is None: return
        self.counts[row['result']] += 1
        self.recent.append(row)
        self.best = row['reward'] if self.best is None else max(self.best, row['reward'])
        for key in METRICS:
            if row.get(key) is not None:
                self.sums[key] += row[key]
                self.samples[key] += 1
        self.points.append(dict(steps=sum(self.counts.values()) if self.evaluation else row.get('model_steps'), reward=row['reward'], average=mean(list(self.recent)[-10:], 'reward')['value']))

    def summary(self):
        total = sum(self.counts.values())
        result = dict(episodes=total or None, wins=self.counts['victory'] if total else None,
                      win_rate=self.counts['victory']/total if total else None, best_reward=self.best,
                      last_reward=self.recent[-1]['reward'] if total else None,
                      distribution={k: dict(count=self.counts[k], ratio=self.counts[k]/total if total else None) for k in RESULTS})
        for key in METRICS:
            result[key] = dict(value=self.sums[key]/self.samples[key] if self.samples[key] else None, n=self.samples[key])
        for size in (10, 100):
            rows = list(self.recent)[-size:]
            result['recent_'+str(size)] = {key: mean(rows, key) for key in ('reward', 'win', 'boss_ratio')}
        result['boss_remaining_life'] = result['boss_remaining_life']['value']
        result.update(recent_win_rate=result['recent_100']['win']['value'], recent_reward=result['recent_100']['reward']['value'])
        return result

def chart(rows, metric='reward', window=10, limit=400, evaluation=False):
    if metric not in ('reward', 'win', 'damage', 'time') or window not in (1, 10, 100):
        raise ValueError('invalid_chart_settings')
    keys = {'reward': ('reward',), 'win': ('win',), 'damage': ('boss_ratio', 'player_ratio'), 'time': ('survival_seconds', 'kill_seconds')}[metric]
    recent = deque(maxlen=window)
    points = []
    for ordinal, row in enumerate(rows, 1):
        recent.append(row)
        point = dict(steps=ordinal if evaluation else row.get('model_steps'))
        for key in keys: point[key] = mean(recent, key)['value']
        if metric == 'reward': point['raw_reward'] = row['reward']
        points.append(point)
    if len(points) > limit:
        points = [points[round(i*(len(points)-1)/(limit-1))] for i in range(limit)]
    return dict(metric=metric, window=window, keys=list(keys) + (['raw_reward'] if metric == 'reward' else []), points=points,
                axis='episode' if evaluation else 'steps', missing_steps=0 if evaluation else sum(r.get('model_steps') is None for r in rows))
