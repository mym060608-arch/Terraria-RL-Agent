"""Small standard-library client used by manage-service.ps1; never starts training."""
import argparse
import json
from pathlib import Path
import socket
import time

ROOT = Path(__file__).resolve().parents[1]


def request(command, port=7779):
    with socket.create_connection(("127.0.0.1", port), timeout=3) as client:
        client.sendall(json.dumps(dict(command=command)).encode() + b"\n")
        response = json.loads(client.makefile("rb").readline())
    if response.get("state") == "rejected":
        raise RuntimeError(response.get("error", "service_rejected"))
    return response


def stop_service(port=7779, timeout=60):
    status = request("status", port)
    if status.get("service_version", 0) < 2:
        raise RuntimeError("旧服务不支持安全退出。请先在游戏停止保存，再在任务计划程序结束并运行服务一次。")
    if Path(status["service_root"]).resolve() != ROOT:
        raise RuntimeError("port_owned_by_another_repository")
    request("stop", port)
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        status = request("status", port)
        if status["state"] in ("idle", "completed", "stopped", "paused", "error"):
            if "save_failed" in status.get("error", ""):
                raise RuntimeError("保存失败，保留服务供检查: " + status["error"])
            # Server atomically rejects new training once shutdown is accepted.
            try:
                return request("shutdown", port)
            except RuntimeError as exc:
                if "stop_and_save_before_shutdown" not in str(exc):
                    raise
        time.sleep(.25)
    raise TimeoutError("等待安全保存超时；未强杀服务。")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["status", "stop"])
    args = parser.parse_args()
    try:
        result = request("status") if args.command == "status" else stop_service()
        print(json.dumps(result, ensure_ascii=False))
    except Exception as exc:
        print(str(exc))
        raise SystemExit(1)


if __name__ == "__main__":
    main()
