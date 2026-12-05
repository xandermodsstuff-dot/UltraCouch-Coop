"""Shared helpers for the stage test scripts (they drive the game through the test bridge)."""
import ast
import os
import time

from bridge import send

# The r2modman profile the game runs from: tests read its log and the mod's config files there. Set
# SPLITSCREEN_PROFILE to point them at another one (a clean profile with a release zip, for example).
PROFILE = os.environ.get("SPLITSCREEN_PROFILE") or os.path.join(
    os.environ["APPDATA"], r"r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen")

results = []
_leaks0 = None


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


def get(player, type_name, member):
    return ok(f"get {player} {type_name} {member}")


def wait(seconds):
    time.sleep(seconds)


def check(name, condition, detail=""):
    results.append(bool(condition))
    print(f"{'PASS' if condition else 'FAIL'}  {name}  {detail}")


def track_leaks():
    """Remember the mod's leak counter, so report() can check the current-player switch was always put back."""
    global _leaks0
    _leaks0 = ok("state")["contextLeaks"]


def report():
    if _leaks0 is not None:
        leaks = ok("state")["contextLeaks"] - _leaks0
        check("the current-player switch was always put back at the end of a frame", leaks == 0, f"{leaks} frames left switched")
    print(f"\n{sum(results)}/{len(results)} passed")
    return 0 if all(results) else 1
