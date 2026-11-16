"""流式汇总多个实验；不依赖 TensorBoard，不忽略损坏记录。"""
import argparse
import json
from pathlib import Path
from training.records import read_jsonl


def summarize(root):
    count = complete = success = deaths = truncated = 0
    reward = steps = progress = 0.0
    for row in read_jsonl(Path(root) / "metrics/episodes.jsonl"):
        count += 1
        complete += int(row["complete"])
        success += int(row["complete"] and row["reason"] == "goal_reached")
        deaths += int(row["complete"] and row["reason"] == "player_dead")
        truncated += int(row["truncated"])
        if row["complete"]:
            reward += row["reward"]
            steps += row["steps"]
        progress = max(progress, row["max_progress"])
    return {"run": str(root), "episodes": count, "complete": complete,
            "mean_reward_complete": reward / complete if complete else None,
            "mean_steps_complete": steps / complete if complete else None,
            "success_rate": success / count if count else None, "death_rate": deaths / count if count else None,
            "truncation_rate": truncated / count if count else None,
            "interruption_rate": (count - complete) / count if count else None, "max_progress": progress,
            "rate_denominator": "all attempted episodes, including interrupted"}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("runs", nargs="+")
    args = parser.parse_args()
    print(json.dumps([summarize(p) for p in args.runs], ensure_ascii=False, indent=2))
