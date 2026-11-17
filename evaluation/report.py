"""流式汇总多个实验；不依赖 TensorBoard，不忽略损坏记录。"""
import argparse
import json
from pathlib import Path
from training.records import read_jsonl


def optional_json(root, name):
    path = root / name
    return json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}


def optional_rows(root, name):
    path = root / name
    return read_jsonl(path) if path.exists() else iter(())


def summarize(root):
    root = Path(root)
    if not root.is_dir():
        raise ValueError("run directory does not exist")
    count = complete = success = deaths = truncated = 0
    reward = steps = progress = 0.0
    observed_steps = action_steps = 0
    actions = {str(a): 0 for a in range(3)}
    for row in optional_rows(root, "metrics/episodes.jsonl"):
        observed_steps += row["steps"]
        if "action_counts" in row:
            counts = row["action_counts"]
            if set(counts) != set(actions) or any(type(v) is not int or v < 0 for v in counts.values()) or sum(counts.values()) != row["steps"]:
                raise ValueError("invalid episode action counts")
            action_steps += row["steps"]
            for key in actions:
                actions[key] += counts[key]
        count += 1
        complete += int(row["complete"])
        success += int(row["complete"] and row["reason"] == "goal_reached")
        deaths += int(row["complete"] and row["reason"] == "player_dead")
        truncated += int(row["truncated"])
        if row["complete"]:
            reward += row["reward"]
            steps += row["steps"]
        progress = max(progress, row["max_progress"])
    config = optional_json(root, "config.snapshot.json")
    start = optional_json(root, "session-start.json")
    manifest = optional_json(root, "manifest.json")
    kind = manifest.get("kind", "training" if "backend" in manifest else "unknown")
    metrics = list(optional_rows(root, "metrics/training.jsonl"))
    last = metrics[-1] if metrics else {}
    # 历史恢复记录没有起始计数时不猜测本轮增量。
    origin = start.get("timesteps", 0 if manifest.get("parent_checkpoint") is None else None)
    updates_origin = start.get("n_updates", 0 if origin == 0 else None)
    checkpoint = {"state": "absent"}
    pointer = root / "checkpoints/latest.json"
    if pointer.exists():
        from training.session import checkpoint_metadata
        try:
            path, meta = checkpoint_metadata(pointer)
            checkpoint = {"state": "metadata_validated", "file": path.name, "timesteps": meta["timesteps"],
                          "note": "metadata only; use offline load_checkpoint for full state validation"}
        except Exception as exc:
            checkpoint = {"state": "invalid", "reason": str(exc)}
    return {"run": str(root), "kind": kind, "backend": config.get("backend"),
            "scenario": config.get("scenario"), "requested_additional_steps": config.get("total_timesteps"),
            "comparison": {"seed": config.get("experiment", {}).get("seed"),
                           "experiment": config.get("experiment"),
                           "ppo": {k: config.get(k) for k in ("n_steps", "batch_size", "n_epochs", "learning_rate")}},
            "observed_steps": observed_steps,
            "optimized_steps_session": (last.get("timesteps", origin) - origin) if origin is not None and kind == "training" else None,
            "ppo_epochs_session": (last.get("train/n_updates", updates_origin) - updates_origin) if updates_origin is not None and kind == "training" else None,
            "completed_rollouts_session": len(metrics) if kind == "training" else None,
            "action_counts": actions if action_steps == observed_steps else None,
            "action_distribution": {k: v / action_steps for k, v in actions.items()} if action_steps and action_steps == observed_steps else None,
            "action_count_coverage_steps": action_steps, "checkpoint": checkpoint,
            "status": optional_json(root, "status.json"),
            "interruptions": list(optional_rows(root, "events/interruptions.jsonl")),
            "interpretation": "training performance is not independent evaluation or evidence of generalization",
            "episodes": count, "complete": complete,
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
