"""Waits for the test bridge after a launch, adds the virtual pad and loads a level split, with both players up.

    python tools/start_level.py "Level 1-1"
"""
import sys
import time

import bridge


def main():
    level = sys.argv[1] if len(sys.argv) > 1 else "Level 1-1"
    for _ in range(90):
        try:
            bridge.send("ping")
            break
        except Exception:
            time.sleep(2)
    bridge.send("pad add")
    sent = 0.0
    for _ in range(90):
        ping = bridge.send("ping")["ok"]
        if ping["scene"] == level and ping.get("split"):
            break
        if (ping["scene"] != level or not ping.get("split")) and time.time() - sent > 12:
            bridge.send(f'load "{level}"')
            sent = time.time()
        time.sleep(2)
    time.sleep(2)
    bridge.send("playeractivator")
    time.sleep(2)
    print(bridge.send("ping")["ok"])


if __name__ == "__main__":
    main()
