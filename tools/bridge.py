"""Client for the mod's test bridge (TestBridge = true in the mod's config).

    python tools/bridge.py ping
    python tools/bridge.py load "Level 0-1"
    python tools/bridge.py dump
    python tools/bridge.py --wait 60 ping      # retry until the game answers (after a launch)

Prints the game's one-line JSON reply. Exit code 1 if the game answered with an error or can't be reached.
"""
import argparse
import json
import socket
import sys
import time

PORT = 27631


def send(command: str, timeout: float = 65.0) -> dict:
    with socket.create_connection(("127.0.0.1", PORT), timeout=timeout) as sock:
        sock.sendall((command + "\n").encode("utf-8"))
        data = b""
        while not data.endswith(b"\n"):
            chunk = sock.recv(65536)
            if not chunk:
                break
            data += chunk
    return json.loads(data.decode("utf-8"))


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--wait", type=float, default=0, help="keep retrying for this many seconds")
    parser.add_argument("command", nargs="+")
    args = parser.parse_args()
    command = " ".join(f'"{w}"' if " " in w else w for w in args.command)
    deadline = time.time() + args.wait
    while True:
        try:
            reply = send(command)
            break
        except OSError as e:
            if time.time() >= deadline:
                print(json.dumps({"error": f"can't reach the game: {e}"}))
                return 1
            time.sleep(1)
    print(json.dumps(reply, indent=1))
    return 1 if "error" in reply else 0


if __name__ == "__main__":
    sys.exit(main())
