"""Stands player 2 in front of player 1, facing them, and takes a picture of the game (V1 colour checks).

    python tools/v1pose.py out.png            # pose and capture
    python tools/v1pose.py out.png --no-pose  # capture only
"""
import argparse
import math
import os
import time

import bridge


def s(command):
    reply = bridge.send(command)
    if "ok" not in reply:
        raise RuntimeError(f"{command}: {reply}")
    return reply["ok"]


def pose(distance=3.0):
    state = s("state")
    p1 = state["players"][0]
    x, y, z = (float(v) for v in p1["position"].strip("()").split(","))
    yaw = float(p1.get("yaw", 0))
    rad = math.radians(yaw)
    fx, fz = math.sin(rad), math.cos(rad)
    s(f"tp 2 {x + fx * distance:.2f} {y:.2f} {z + fz * distance:.2f} {(yaw + 180) % 360:.1f}")
    s(f"tp 1 {x:.2f} {y:.2f} {z:.2f} {yaw:.1f}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("out")
    parser.add_argument("--no-pose", action="store_true")
    parser.add_argument("--distance", type=float, default=3.0)
    args = parser.parse_args()
    if not args.no_pose:
        pose(args.distance)
        time.sleep(0.5)
    out = os.path.abspath(args.out)
    if os.path.exists(out):
        os.remove(out)
    s(f"capture {out}")
    for _ in range(40):
        time.sleep(0.25)
        if os.path.exists(out) and os.path.getsize(out) > 0:
            break
    print(out)


if __name__ == "__main__":
    main()
