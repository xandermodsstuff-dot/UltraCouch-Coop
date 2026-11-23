"""Frame timing per level, split-screen on and off (the test bridge's `perf` command).

    python tools/perf_levels.py                      # the default level list, split and single
    python tools/perf_levels.py "Level 7-1" --split  # one level, split only

Lifts the frame cap and vsync for the run (not saved), loads each level, lets it settle, then times 6 s with both
players standing at the start (--enemies N spawns a fight first, split only: tools/perf_combat.py times the same
fight split and single). Prints one line per level and mode, and the slowest steps and cameras.
"""
import argparse
import json
import time

import bridge

ENEMIES = ["Filth", "Stray", "Schism", "Soldier", "Drone", "Streetcleaner", "Swordsmachine", "Mindflayer", "Cerberus", "Virtue"]
LEVELS = ["Level 1-1", "Level 2-1", "Level 3-1", "Level 5-1", "Level 6-1", "Level 7-1", "Level 7-3", "Level P-2"]


def s(command):
    reply = bridge.send(command)
    if "ok" not in reply:
        raise RuntimeError(f"{command}: {reply}")
    return reply["ok"]


def load(level, split):
    s(f"enable {str(split).lower()}")
    s(f'load "{level}"')
    deadline = time.time() + 90
    sent = time.time()
    while time.time() < deadline:
        time.sleep(1)
        try:
            ping = s("ping")
        except Exception:
            continue
        if ping["scene"] == level and ping["split"] == split:
            return True
        if ping["scene"] != level and time.time() - sent > 15:
            s(f'load "{level}"')
            sent = time.time()
    return False


def measure(seconds):
    s("perf read")
    time.sleep(seconds)
    return s("perf read 8")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("levels", nargs="*", default=LEVELS)
    parser.add_argument("--split", action="store_true", help="split-screen only")
    parser.add_argument("--seconds", type=float, default=6)
    parser.add_argument("--enemies", type=int, default=0, help="spawn this many enemies around the players first")
    parser.add_argument("--json", help="write every result to this file")
    args = parser.parse_args()
    s("perf uncap")
    s("perf start")
    results = []
    try:
        for level in args.levels:
            for split in ([True] if args.split else [True, False]):
                if not load(level, split):
                    print(f"{level} split={split}: didn't load")
                    continue
                time.sleep(4)
                # The game puts its frame cap back on every level load.
                s("perf uncap")
                # spawnenemy needs split-screen; for a fight timed both ways use perf_combat.py.
                for i in range(args.enemies if split else 0):
                    s(f"spawnenemy {1 + i % 2} {6 + i % 4} {ENEMIES[i % len(ENEMIES)]}")
                if args.enemies and split:
                    time.sleep(2)
                r = measure(args.seconds)
                results.append({"level": level, "split": split, **r})
                print(f"{level:10} {'split ' if split else 'single'} {r['fps']:7.1f} fps  avg {r['ms']['avg']:.2f} ms  "
                      f"p99 {r['ms']['p99']:.2f}  alloc {r['allocKBPerFrame']} KB/f  gc {r['gcCollections']}")
                print("    phases:", ", ".join(r["phases"][:4]))
                print("    steps:", ", ".join(r["steps"][:5]))
                print("    cameras:", ", ".join(r["cameras"][:8]))
                if r["mod"]:
                    print("    mod:", ", ".join(r["mod"][:5]))
    finally:
        s("enable true")
        s("perf stop")
        s("perf cap")
    if args.json:
        with open(args.json, "w", encoding="utf-8") as f:
            json.dump(results, f, indent=1)


if __name__ == "__main__":
    main()
