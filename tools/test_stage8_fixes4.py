"""Check of the fix after the user's fourth stage 8 report ("parts of the level still disappear for one player"):
rooms that level event triggers switch off stay on for a player who can still see them, and go off once they can't.

Most levels switch rooms with invisible event triggers more than with doors (1-2: "4 - Fire Hallway/4 Nonstuff/Cube"
turns "1 - First Room" off). Before this fix only the floor right under the other player stayed, and only until they
were 15 m away: a room the other player was looking at, or jumping over, vanished.

Same setup as test_stage2.py (TestBridge and SplitWithoutController on). The test adds the virtual controller and
loads Level 1-2 itself.

    python tools/test_stage8_fixes4.py
"""
import os
import sys

from splittest import check, ok, report, track_leaks, wait

LOG = os.path.join(os.environ["APPDATA"], r"r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen\BepInEx\LogOutput.log")
FIRE_TRIGGER = "4 - Fire Hallway/4 Nonstuff/Cube"  # 1-2: turns "1 - First Room" off
TEST_TRIGGER = "Splitscreen test room trigger"


def load(level):
    # A load sent while the game is still starting a scene can be ignored; send it again until the level is up.
    ok("pad add")
    for attempt in range(45):
        if attempt % 15 == 0:
            ok(f'load "{level}"')
        wait(1.0)
        try:
            state = ok("state")
        except (RuntimeError, OSError):
            continue
        if attempt > 2 and state["scene"] == level and state["split"] and all(p["activated"] for p in state["players"]):
            break
    else:
        raise RuntimeError(f"{level} didn't load")
    wait(1.0)


def on(name):
    return ok(f'room "{name}"')["activeSelf"]


def managed():
    return ok("rooms")["managed"]


def setup():
    """Both players through 1-2's first door; player 2 on into the room above ("2 - Upper Way")."""
    load("Level 1-2")
    ok("doorpass 1 LargeDoor")
    wait(1.5)
    ok('tproom 1 "1 - First Room"')
    ok('tproom 2 "1 - First Room"')
    wait(1.0)
    ok('doorpass 2 "LargeDoor (1)"')
    wait(1.5)
    ok('tproom 2 "2 - Upper Way"')
    ok('setactive "4 - Fire Hallway" true')
    wait(1.0)


def level_trigger():
    setup()
    ok(f'gotopath 1 "{FIRE_TRIGGER}"')
    wait(1.5)
    m = managed()
    check("1-2's trigger: player 2 isn't standing in the first room (the old rule only kept the floor under them)",
          m["floors"][1] != "1 - First Room", str(m["floors"]))
    check("1-2's trigger: player 1 sets off 'turn the first room off'; it stays on for player 2 in the next room",
          on("1 - First Room"), str(m["pending"]))
    check("it's off in player 1's view, still on in player 2's", "1 - First Room" in m["offFor"][0] and "1 - First Room" not in m["offFor"][1],
          str(m["offFor"]))
    ok(f'gotopath 2 "{FIRE_TRIGGER}"')
    wait(1.5)
    check("once player 2 walks through the same trigger, the room goes off (as in single-player)", not on("1 - First Room"))

    # Again, then player 2 regroups instead: they see what player 1 sees.
    ok('doorpass 2 "LargeDoor (1)"')
    wait(1.5)
    ok('tproom 2 "2 - Upper Way"')
    ok("tp 1 -41 34 430 0")
    wait(1.0)
    ok(f'gotopath 1 "{FIRE_TRIGGER}"')
    wait(1.5)
    kept = on("1 - First Room")
    ok("regroup 2")
    wait(1.5)
    check("a regroup gives player 2 player 1's view: the room player 1 left behind goes off", kept and not on("1 - First Room"),
          f"kept before: {kept}")


def one_time_trigger():
    """A one-time trigger only fires for the first player through; the second still gets its rooms."""
    ok("tp 1 -41 34 430 0")
    ok("tp 2 -41 34 418 0")
    wait(1.0)
    ok('roomevent 1 true - "5 - Double Hallway"')
    wait(1.5)
    check("one-time trigger: it turns its room on for player 1", on("5 - Double Hallway"))
    ok('setactive "5 - Double Hallway" false')
    wait(0.5)
    before = managed()["turnedOnPassing"]
    ok(f'gotopath 2 "{TEST_TRIGGER}"')
    wait(1.5)
    check("player 2 walking through it later gets the room back (the trigger won't fire twice)",
          on("5 - Double Hallway") and managed()["turnedOnPassing"] == before + 1)
    ok("roomevent off")


def script_event():
    """A level script (no trigger) turning a room off: kept while a player is in it, off once they've left."""
    ok('doorpass 2 "LargeDoor (1)"')
    wait(1.5)
    ok('tproom 2 "2 - Upper Way"')
    ok("tp 1 -40 34 458 0")
    wait(1.0)
    ok('roomevent script false "2 - Upper Way"')
    wait(1.0)
    check("level script: a room switched off with player 2 in it stays on", on("2 - Upper Way"))
    ok("tp 2 -40 34 452 0")
    wait(1.5)
    check("and goes off once player 2 has left it", not on("2 - Upper Way"))


def swap():
    """A room swapped for another version of itself goes for both, or the two versions would overlap."""
    ok('doorpass 2 "LargeDoor (1)"')
    wait(1.5)
    ok('tproom 2 "2 - Upper Way"')
    ok("tp 1 -40 34 458 0")
    wait(1.0)
    ok('roomevent 1 false "2 - Upper Way" swap')
    wait(1.5)
    check("swap: the room goes off even with player 2 in it, and its other version comes on",
          not on("2 - Upper Way") and ok('active "Splitscreen test replacement"')["activeSelf"])
    ok("roomevent off")
    ok('doorpass 2 "LargeDoor (1)"')
    wait(1.5)


def stale_doorway():
    """A player teleported out of a doorway (regroup, revive) no longer holds that door open."""
    ok('doorpass 1 "LargeDoor (3)"')
    wait(2.0)
    opened = ok('doorstate "LargeDoor (3)"')["open"]
    ok("tp 1 -40 34 458 0")
    wait(1.0)
    ok("tp 2 0 -8 384")
    wait(0.5)
    ok("doorpass 2 LargeDoor")
    wait(2.5)
    state = ok('doorstate "LargeDoor (3)"')
    check("a door player 1 was teleported out of closes when player 2 opens another one", opened and not state["open"], str(state))


def main():
    with open(LOG, encoding="utf-8", errors="replace") as f:
        log_start = len(f.read())
    level_trigger()
    track_leaks()
    one_time_trigger()
    script_event()
    swap()
    stale_doorway()
    m = managed()
    check("no room went off under a player some other way during the test", m["lostUnderPlayer"] == 0, str(m["lostUnderPlayer"]))
    with open(LOG, encoding="utf-8", errors="replace") as f:
        new = f.read()[log_start:]
    lines = new.splitlines()
    # 1-2's falling zombies throw this when they load, with or without split-screen (the game's own).
    errors = [line for i, line in enumerate(lines) if "Exception" in line and "Bridge command" not in line and "GroundCheck::Start" not in " ".join(lines[i + 1:i + 3])]
    check("no errors in the log", not errors, "\n".join(errors[:5]))
    return report()


if __name__ == "__main__":
    sys.exit(main())
