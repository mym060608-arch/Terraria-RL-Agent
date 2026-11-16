"""恢复到新实验目录；total_timesteps 是额外预算，不声称物理世界确定性恢复。"""
import argparse
from .toolkit_config import TrainConfig, load
from .session import checkpoint_metadata, run


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--checkpoint", required=True)
    parser.add_argument("--config")
    args = parser.parse_args()
    try:
        _, meta = checkpoint_metadata(args.checkpoint)
        config = load(args.config) if args.config else TrainConfig(**meta["config"])
        print(run(config, args.checkpoint))
    except (ValueError, TypeError, RuntimeError, OSError) as exc:
        parser.exit(2, str(exc) + "\n")


if __name__ == "__main__":
    main()
