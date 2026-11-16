"""Frame timing at a level's checkpoints (Fraud has its heaviest views away from the level start).

Lifts the frame cap and vsync for the run (not saved), puts player 1 on each checkpoint (player 2 next to them,
facing the same way) and times a few seconds. Prints one line per spot and the slowest steps and cameras.

    python tools/perf_fraud.py "Level 8-2" [--seconds 4] [--single] [--every 2] [--occlusion on|off]
"""
import argparse
import ast
import time

from splittest import ok


def load(level, split):
    ok(f"enable {str(split).lower()}")
    ok("pad add")
    ok(f'load "{level}"')
    deadline = time.time() + 90
    while time.time() < deadline:
        time.sleep(1)
        try:
            ping = ok("ping")
        except Exception:
            continue
        if ping["scene"] == level and ping["split"] == split:
            time.sleep(4)
            return True
    return False


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("level")
    parser.add_argument("--seconds", type=float, default=4)
    parser.add_argument("--single", action="store_true", help="time single-player instead of split-screen")
    parser.add_argument("--every", type=int, default=1, help="only every n-th checkpoint")
    parser.add_argument("--occlusion", choices=["on", "off"], help="force the portal occlusion pass")
    parser.add_argument("--yaw", type=float, default=0)
    args = parser.parse_args()
    split = not args.single
    if not load(args.level, split):
        print("didn't load")
        return 1
    ok("perf uncap")
    ok("perf start")
    if args.occlusion and split:
        ok(f"portalocclusion {args.occlusion}")
    index = 0
    seen = []
    results = []
    while True:
        try:
            target = ok(f"goto 1 CheckPoint {index}")
        except RuntimeError:
            break
        index += 1
        x, y, z = ast.literal_eval(target["position"])
        if abs(x) > 5000 or abs(z) > 5000 or target["target"] in seen:
            continue
        seen.append(target["target"])
        if (len(seen) - 1) % args.every:
            continue
        time.sleep(1.0)
        if split:
            p1 = ok("state")["players"][0]
            px, py, pz = ast.literal_eval(p1["position"])
            ok(f"tp 1 {px} {py} {pz} {args.yaw}")
            ok("regroup 2")
        time.sleep(1.5)
        ok("perf read")
        time.sleep(args.seconds)
        r = ok("perf read 6")
        results.append(r["fps"])
        views = ok("portalstate")["views"] if split else "-"
        print(f"{r['fps']:6.1f} fps  {r['ms']['avg']:5.2f} ms  p99 {r['ms']['p99']:5.2f}  alloc {r.get('allocKBPerFrame', 0):4.1f} KB  views {views}  {target['target']}")
        print(f"        {', '.join(r['steps'][:4])}")
        print(f"        {', '.join(r['cameras'][:6])}")
    ok("perf stop")
    ok("perf cap")
    if results:
        print(f"\naverage {sum(results) / len(results):.1f} fps over {len(results)} spots ({'split' if split else 'single'})")
    ok("enable true")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
