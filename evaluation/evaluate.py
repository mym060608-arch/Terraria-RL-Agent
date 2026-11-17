"""独立评估；中断结束会话，报告未完成评估预算。"""
import argparse
from dataclasses import asdict
from pathlib import Path
import uuid
from training.session import checkpoint_metadata, load_checkpoint, make_env, await_authorization
from training.toolkit_config import TrainConfig, load
from training.records import RecordedEnv, Store, atomic_json
from rl_agent.terraria_env import EpisodeInterrupted


def evaluate(path, config=None):
    path, meta = checkpoint_metadata(path, config)
    config = config or TrainConfig(**meta["config"])
    model = load_checkpoint(path, config)
    store = Store(Path(config.output_dir) / (config.name + "-eval-" + uuid.uuid4().hex[:12]))
    atomic_json(store.root / "config.snapshot.json", asdict(config))
    atomic_json(store.root / "manifest.json", {"kind": "independent_evaluation", "backend": config.backend,
                "model": str(path), "deterministic": True})
    store.checkpoint = str(path)
    env = RecordedEnv(make_env(config), config, store)
    attempted = 0
    interruption = None
    try:
        await_authorization(env.unwrapped, config)
        model.set_env(env, force_reset=True)
        for episode in range(config.evaluation_episodes):
            attempted += 1
            obs, _ = env.reset(seed=config.validate().seed + episode)
            done = False
            while not done:
                action, _ = model.predict(obs, deterministic=True)
                obs, _, terminated, truncated, _ = env.step(int(action))
                done = terminated or truncated
    except EpisodeInterrupted as exc:
        interruption = str(exc)
        store.append("events/interruptions", {"scope": "evaluation", "reason": interruption})
    finally:
        env.close()
    from .report import summarize
    report = summarize(store.root)
    report.update(requested=config.evaluation_episodes, attempted=attempted, scenario=config.scenario,
                  backend=config.backend, model=str(path), interruption=interruption)
    atomic_json(store.root / "evaluation.json", report)
    return store.root, report


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--model", required=True)
    parser.add_argument("--config")
    args = parser.parse_args()
    try:
        print(evaluate(args.model, load(args.config) if args.config else None))
    except (ValueError, TypeError, RuntimeError, OSError) as exc:
        parser.exit(2, str(exc) + "\n")


if __name__ == "__main__":
    main()
