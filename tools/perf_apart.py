"""Frame timing with the players apart: player 1 on each checkpoint, player 2 on the next one (another part of the
level), both facing the way they arrived. Two players in different areas can make level scripts fight each other
(8-2's street switches looped between its two halves, 5 fps), so this looks for slow or spiky spots and for event
triggers the mod had to stop looping.

    python tools/perf_apart.py "Level 8-2" ["Level 8-3" ...] [--seconds 3]
Needs TestBridge on; loads each level itself.
"""
import argparse
import ast
import time

from splittest import ok
from test_stage9_levels import load


def checkpoints():
    """Every checkpoint the level has (not the saved room copies 10 km away), in the game's order."""
    found = []
    seen = set()
    index = 0
    while True:
        try:
            target = ok(f"goto 1 CheckPoint {index}")
        except RuntimeError:
            break
        index += 1
        x, y, z = ast.literal_eval(target["position"])
        if abs(x) > 5000 or abs(z) > 5000 or target["target"] in seen:
            continue
        seen.add(target["target"])
        time.sleep(1.2)
        p1 = ok("state")["players"][0]
        found.append((target["target"], p1["position"]))
    return found


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("levels", nargs="+")
    parser.add_argument("--seconds", type=float, default=3)
    args = parser.parse_args()
    for level in args.levels:
        if not load(level):
            print(f"{level}: didn't load")
            continue
        time.sleep(2)
        spots = checkpoints()
        ok("perf uncap")
        ok("perf start")
        held0 = ok("triggerloops")["held"]
        print(f"{level}: {len(spots)} checkpoints")
        for i, (name, pos) in enumerate(spots):
            other_name, other = spots[(i + 1) % len(spots)]
            x1, y1, z1 = ast.literal_eval(pos)
            x2, y2, z2 = ast.literal_eval(other)
            ok(f"tp 1 {x1} {y1} {z1} 0")
            ok(f"tp 2 {x2} {y2} {z2} 0")
            time.sleep(1.5)
            ok("perf read")
            time.sleep(args.seconds)
            r = ok("perf read 4")
            held = ok("triggerloops")
            flag = "SLOW" if r["fps"] < 60 or r["ms"]["max"] > 80 else "ok  "
            print(f"  {flag} {r['fps']:6.1f} fps  max {r['ms']['max']:6.1f} ms  loops held {held['held'] - held0}  "
                  f"P1 {name} / P2 {other_name}  | {r['steps'][0]}")
        ok("perf stop")
        ok("perf cap")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
