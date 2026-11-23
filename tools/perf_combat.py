"""Frame timing in a fight: the same enemies at the same spots, split-screen and single-player.

    python tools/perf_combat.py "Level 7-1" [--enemies 16] [--seconds 8] [--at x y z] [--json out.json]

Loads the level split, puts both players at the level start (or --at), spawns a ring of enemies around them (they
attack; the players are kept alive by healing), and times it. Then loads the level again single-player, puts the
player at the same spot with the same enemies, and times that. Prints both, and the steps and cameras that cost more
split. Needs TestBridge on and the virtual pad.
"""
import argparse
import ast
import json
import math
import threading
import time

import bridge
from perf_levels import ENEMIES, load, s


def heal_loop(stop, players):
    while not stop.is_set():
        for p in players:
            try:
                bridge.send(f"heal {p} 200 silent")
            except Exception:
                pass
        time.sleep(0.3)


def timed(seconds, players):
    stop = threading.Event()
    healer = threading.Thread(target=heal_loop, args=(stop, players), daemon=True)
    healer.start()
    try:
        s("perf read")
        time.sleep(seconds)
        return s("perf read 14")
    finally:
        stop.set()
        healer.join()


def table(entries):
    out = {}
    for e in entries:
        name, _, value = e.rpartition(" ")
        out[name.replace(" (P1)", "")] = float(value)
    return out


def fight(where, count):
    x, y, z = where
    for i in range(count):
        angle = 2 * math.pi * i / count
        r = 9 + (i % 3) * 3
        s(f"spawnat {ENEMIES[i % len(ENEMIES)]} {x + r * math.cos(angle):.1f} {y + 0.5:.1f} {z + r * math.sin(angle):.1f}")
    time.sleep(3)


def run(level, split, where, args):
    if not load(level, split):
        raise RuntimeError(f"{level} didn't load (split={split})")
    time.sleep(4)
    if split:
        s("playeractivator")
        time.sleep(1)
        # Let the ahead-of-time wrapping finish (a few seconds after a level starts), so the fight is timed as played.
        for _ in range(60):
            if not s("warmup")["warming"]:
                break
            time.sleep(0.5)
    if where is None:
        where = ast.literal_eval(s("state")["players"][0]["position"]) if split else None
    x, y, z = where
    s(f"tp 1 {x} {y} {z} 0")
    if split:
        s(f"tp 2 {x + 1.5} {y} {z} 0")
    time.sleep(1)
    s("perf uncap")
    fight(where, args.enemies)
    return timed(args.seconds, [1, 2] if split else [1]), where


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("level")
    parser.add_argument("--enemies", type=int, default=16)
    parser.add_argument("--seconds", type=float, default=8)
    parser.add_argument("--at", type=float, nargs=3)
    parser.add_argument("--json")
    args = parser.parse_args()
    s("pad add")
    s("perf start")
    try:
        split, where = run(args.level, True, tuple(args.at) if args.at else None, args)
        single, _ = run(args.level, False, where, args)
    finally:
        s("enable true")
        s("perf stop")
        s("perf cap")
    for name, r in (("split", split), ("single", single)):
        print(f"{args.level:10} {name:6} {r['fps']:7.1f} fps  avg {r['ms']['avg']:.2f} ms  p95 {r['ms']['p95']:.2f}  "
              f"p99 {r['ms']['p99']:.2f}  max {r['ms']['max']:.1f}  alloc {r['allocKBPerFrame']} KB/f  "
              f"switches {r['switchesPerFrame']}  wrapped {r['wrappedCallsPerFrame']}")
    for key in ("phases", "steps", "cameras"):
        a, b = table(split[key]), table(single[key])
        diff = sorted(((a.get(k, 0) - b.get(k, 0), k) for k in set(a) | set(b)), reverse=True)
        print(f"    {key} split - single:", ", ".join(f"{k} {d:+.2f}" for d, k in diff[:7]))
    print("    mod (split):", ", ".join(split["mod"][:8]))
    if args.json:
        with open(args.json, "w", encoding="utf-8") as f:
            json.dump({"level": args.level, "at": where, "split": split, "single": single}, f, indent=1)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
