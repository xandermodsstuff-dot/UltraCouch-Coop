"""Stage 2 check: keyboard and mouse drive only player 1, the controller only player 2.

Needs the game running with TestBridge = true, the virtual pad added before the level loaded
(python tools/bridge.py pad add), and a split level loaded. Prints PASS/FAIL per check.

    python tools/test_stage2.py
"""
import ast
import sys
import time

from bridge import send


def ok(command):
    reply = send(command)
    if "error" in reply:
        raise RuntimeError(f"{command}: {reply['error']}")
    return reply["ok"]


def players():
    state = ok("state")
    if not state["split"]:
        raise RuntimeError("not in split-screen")
    return state["players"]


def pos(p):
    return ast.literal_eval(p["position"])


def moved(before, after, threshold=0.5):
    return sum((a - b) ** 2 for a, b in zip(pos(before), pos(after))) ** 0.5 > threshold


def turned(before, after, threshold=5.0):
    d = abs(after["yaw"] - before["yaw"]) % 360
    return min(d, 360 - d) > threshold


def counts():
    return ok("counts")


def delta(c0, c1, label):
    a = c0.get(label, [0, 0, 0])
    b = c1.get(label, [0, 0, 0])
    return [b[0] - a[0], b[1] - a[1]]


results = []


def check(name, condition, detail=""):
    results.append(condition)
    print(f"{'PASS' if condition else 'FAIL'}  {name}  {detail}")


def main():
    # Movement
    p0 = players()
    ok("key W 1000")
    time.sleep(1.5)
    p1 = players()
    check("W moves player 1", moved(p0[0], p1[0]), f"{p0[0]['position']} -> {p1[0]['position']}")
    check("W doesn't move player 2", not moved(p0[1], p1[1]), f"{p0[1]['position']} -> {p1[1]['position']}")

    ok("pad stick left 0 1 1000")
    time.sleep(1.5)
    p2 = players()
    check("left stick moves player 2", moved(p1[1], p2[1]), f"{p1[1]['position']} -> {p2[1]['position']}")
    check("left stick doesn't move player 1", not moved(p1[0], p2[0]), f"{p1[0]['position']} -> {p2[0]['position']}")

    # Looking
    ok("mouse 400 0")
    time.sleep(0.5)
    p3 = players()
    check("mouse turns player 1", turned(p2[0], p3[0]), f"yaw {p2[0]['yaw']:.0f} -> {p3[0]['yaw']:.0f}")
    check("mouse doesn't turn player 2", not turned(p2[1], p3[1]), f"yaw {p2[1]['yaw']:.0f} -> {p3[1]['yaw']:.0f}")

    ok("pad stick right 1 0 400")
    time.sleep(0.8)
    p4 = players()
    check("right stick turns player 2", turned(p3[1], p4[1]), f"yaw {p3[1]['yaw']:.0f} -> {p4[1]['yaw']:.0f}")
    check("right stick doesn't turn player 1", not turned(p3[0], p4[0]), f"yaw {p3[0]['yaw']:.0f} -> {p4[0]['yaw']:.0f}")

    # Actions, counted per player in the game
    c = counts()
    ok("key Space 100")
    time.sleep(0.8)
    c2 = counts()
    check("Space jumps player 1 only", delta(c, c2, "jump") == [1, 0], str(delta(c, c2, "jump")))

    ok("pad button South 100")
    time.sleep(0.8)
    c3 = counts()
    check("A jumps player 2 only", delta(c2, c3, "jump") == [0, 1], str(delta(c2, c3, "jump")))

    s0 = players()
    ok("key LeftShift 100")
    time.sleep(0.6)
    s1 = players()
    check("Shift dashes player 1 only", s1[0]["stamina"] < s0[0]["stamina"] and s1[1]["stamina"] >= s0[1]["stamina"],
          f"stamina p1 {s0[0]['stamina']:.0f}->{s1[0]['stamina']:.0f}, p2 {s0[1]['stamina']:.0f}->{s1[1]['stamina']:.0f}")
    time.sleep(2.5)

    s2 = players()
    ok("pad button LeftStick 100")
    time.sleep(0.6)
    s3 = players()
    check("left-stick click dashes player 2 only", s3[1]["stamina"] < s2[1]["stamina"] and s3[0]["stamina"] >= s2[0]["stamina"],
          f"stamina p1 {s2[0]['stamina']:.0f}->{s3[0]['stamina']:.0f}, p2 {s2[1]['stamina']:.0f}->{s3[1]['stamina']:.0f}")
    time.sleep(2.5)

    c4 = counts()
    ok("key LeftCtrl 600")
    time.sleep(0.9)
    c5 = counts()
    check("Ctrl slides player 1 only", delta(c4, c5, "slide") == [1, 0], str(delta(c4, c5, "slide")))

    ok("pad button East 600")
    time.sleep(0.9)
    c6 = counts()
    check("B slides player 2 only", delta(c5, c6, "slide") == [0, 1], str(delta(c5, c6, "slide")))

    # Both on the revolver (slot 0) so one press is one shot.
    ok("weapon 1 0")
    ok("weapon 2 0")
    time.sleep(1.0)
    c6 = counts()
    ok("click left 100")
    time.sleep(0.8)
    c7 = counts()
    shots = delta(c6, c7, "shoot")
    check("left click fires player 1 only", shots[0] >= 1 and shots[1] == 0, str(shots))

    ok("pad trigger right 1 100")
    time.sleep(0.8)
    c8 = counts()
    shots = delta(c7, c8, "shoot")
    check("right trigger fires player 2 only", shots[0] == 0 and shots[1] >= 1, str(shots))

    ok("key F 100")
    time.sleep(0.8)
    c9 = counts()
    check("F punches player 1 only", delta(c8, c9, "punch") == [1, 0], str(delta(c8, c9, "punch")))

    ok("pad button West 100")
    time.sleep(0.8)
    c10 = counts()
    check("X punches player 2 only", delta(c9, c10, "punch") == [0, 1], str(delta(c9, c10, "punch")))

    w0 = players()
    ok("scroll 1")
    time.sleep(0.8)
    c11 = counts()
    w1 = players()
    check("mouse wheel never switches player 2's weapon", delta(c10, c11, "switchWeapon")[1] == 0 and w0[1]["weapon"] == w1[1]["weapon"],
          f"switches {delta(c10, c11, 'switchWeapon')}, p2 {w0[1]['weapon']} -> {w1[1]['weapon']}")

    ok("pad button RightShoulder 100")
    time.sleep(0.8)
    c12 = counts()
    check("RB switches player 2's weapon only", delta(c11, c12, "switchWeapon")[0] == 0 and delta(c11, c12, "switchWeapon")[1] >= 1,
          str(delta(c11, c12, "switchWeapon")))

    state = ok("state")
    check("each player's last used device is their own",
          state["players"][0]["lastDevice"] in ("Keyboard", "Mouse") and state["players"][1]["lastDevice"] == "SplitscreenTestPad",
          f"{state['players'][0]['lastDevice']} / {state['players'][1]['lastDevice']}")

    print(f"\n{sum(results)}/{len(results)} passed")
    return 0 if all(results) else 1


if __name__ == "__main__":
    sys.exit(main())
