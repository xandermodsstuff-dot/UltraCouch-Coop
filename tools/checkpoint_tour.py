"""Tours a level's checkpoints with both players side by side and compares the two halves of the screen.

At each checkpoint player 1 is put on it (which takes it, as walking in would) and player 2 next to them, facing the
same way, then both look in four directions. With the players two metres apart the halves should look almost the
same; a big difference (a portal, sky or room that only one half shows) is listed with its picture, for a look.
Works in either layout. Needs TestBridge on and the virtual pad added.

    python tools/checkpoint_tour.py "Level 8-2" [--out DIR] [--threshold 18]
"""
import argparse
import ast
import os

from PIL import Image, ImageChops, ImageStat

from splittest import ok, wait


def halves(path, layout):
    image = Image.open(path).convert("RGB")
    w, h = image.size
    if layout == "TopAndBottom":
        a, b = image.crop((0, 0, w, h // 2)), image.crop((0, h // 2, w, h))
    else:
        a, b = image.crop((0, 0, w // 2, h)), image.crop((w // 2, 0, w, h))
    return a, b


def difference(path, layout):
    """Mean difference (0-255) of the middle of the two halves (the HUD, guns and partner's body are left out)."""
    a, b = halves(path, layout)
    w, h = a.size
    box = (int(w * 0.3), int(h * 0.05), int(w * 0.7), int(h * 0.6))
    a = a.crop(box).resize((64, 36))
    b = b.crop(box).resize((64, 36))
    return sum(ImageStat.Stat(ImageChops.difference(a, b)).mean) / 3


def load(level):
    ok("pad add")
    ok(f'load "{level}"')
    for _ in range(60):
        wait(1.0)
        try:
            state = ok("state")
        except (RuntimeError, OSError):
            continue
        if state["scene"] == level and state["split"] and all(p["activated"] for p in state["players"]):
            return True
    return False


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("level")
    parser.add_argument("--out", default=os.path.join(os.environ.get("TEMP", "."), "checkpoint_tour"))
    parser.add_argument("--threshold", type=float, default=18.0)
    args = parser.parse_args()
    os.makedirs(args.out, exist_ok=True)
    if not load(args.level):
        print(f"FAIL {args.level} didn't start split")
        return 1
    wait(3.0)
    layout = ok("state")["layout"]
    flagged = []
    index = 0
    seen = set()
    while True:
        try:
            target = ok(f"goto 1 CheckPoint {index}")
        except RuntimeError:
            break
        index += 1
        x, y, z = ast.literal_eval(target["position"])
        if abs(x) > 5000 or abs(z) > 5000 or target["target"] in seen:
            continue  # a checkpoint's saved room copy, 10 km away
        seen.add(target["target"])
        wait(1.5)
        for yaw in (0, 90, 180, 270):
            p1 = ok("state")["players"][0]
            px, py, pz = ast.literal_eval(p1["position"])
            ok(f"tp 1 {px} {py} {pz} {yaw}")
            ok("regroup 2")
            wait(1.2)
            name = f"{args.level.replace(' ', '_')}_cp{index - 1}_{yaw}.png"
            path = os.path.join(args.out, name)
            ok(f'capture "{path}"')
            for _ in range(20):
                wait(0.25)
                if os.path.exists(path):
                    break
            wait(0.5)
            diff = difference(path, layout)
            mark = "LOOK" if diff > args.threshold else "ok  "
            print(f"{mark} {diff:5.1f}  {target['target']}  yaw {yaw}  {path}")
            if diff > args.threshold:
                flagged.append(path)
    errors = ok("state").get("contextLeaks", 0)
    print(f"\n{len(seen)} checkpoints, {len(flagged)} views to look at; context leaks {errors}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
