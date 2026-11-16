"""python -m training.train --config training/configs/ppo-offline.json"""
import argparse
from .toolkit_config import load
from .session import run


def main():
    parser = argparse.ArgumentParser(description="Single-instance PPO; game backend requires manual authorization")
    parser.add_argument("--config", required=True)
    args = parser.parse_args()
    try:
        print(run(load(args.config)))
    except (ValueError, TypeError, RuntimeError, OSError) as exc:
        parser.exit(2, str(exc) + "\n")


if __name__ == "__main__":
    main()
