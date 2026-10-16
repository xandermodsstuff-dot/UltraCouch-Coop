"""Check of the fixes after the user's second stage 8 report: the first weapon pickup of a level reaches both players,
the parry flash is the parrying player's, water with one player in and one out, rooms don't vanish because the other
player walked away, and a level end saves the rank but not the time.

Same setup as test_stage2.py (TestBridge and SplitWithoutController on). The test adds the virtual controller and
loads Levels 0-1, 2-1 and 1-1 itself. The rank check saves the level as a level end does; with the test bridge on the
save is kept in memory (DevSandbox), so the user's files aren't touched.

    python tools/test_stage8_fixes2.py
"""
import os
import sys

from splittest import check, ok, players, report, track_leaks, wait

LOG = os.path.join(os.environ["APPDATA"], r"r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen\BepInEx\LogOutput.log")
GUN_ROOM = ["3 - Gun Room/TitleActivator", "3 - Gun Room/TitleActivator/Cube"]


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


def first_pickup():
    for picker in (2, 1):
        load("Level 0-1")
        start = ok("loadout")
        for path in GUN_ROOM:
            ok(f'setactive "{path}" true')
        wait(0.5)
        ok(f'gotopath {picker} "{GUN_ROOM[-1]}"')
        wait(2.0)
        after = ok("loadout")
        counts = [[len(s) for s in p["slots"]] for p in after]
        check(f"0-1: both players start unarmed", all(p["noWeapons"] for p in start))
        check(f"0-1: player {picker} picking up the revolver arms both players alike", counts[0] == counts[1] and sum(counts[0]) > 0, str(counts))
        check(f"0-1: both have a gun in their hands", all(p["current"] and p["currentActive"] and p["activeWeapons"] == 1 for p in after),
              str([(p["current"], p["currentActive"]) for p in after]))


def parry_flash():
    shown = ok("parry 2")
    wait(0.5)
    gone = ok("parryflash")
    check("player 2's parry flashes player 2's half only", shown == [False, True], str(shown))
    check("and it goes away", gone == [False, False], str(gone))
    shown = ok("parry 1")
    wait(0.5)
    check("player 1's parry flashes player 1's half only", shown == [True, False], str(shown))


def water():
    load("Level 2-1")

    def state():
        d = ok("water")
        return [p["touching"] for p in d["players"]], any(p["playerTouching"] for p in d["pools"]), [s["keywords"]["UNDERWATER"] for s in d["screen"]], d["muffled"]

    ok("tp 1 -2 -10.5 320 0")
    ok("tp 2 2 -10.5 330 0")
    wait(1.5)
    both = state()
    ok("tp 1 0 0.5 253 0")
    wait(1.5)
    one = state()
    ok("tp 2 0 0.5 256 0")
    wait(1.5)
    none = state()
    check("water: both players wade into the same pool", both[0] == [1, 1], str(both))
    check("water: player 1 climbs out, player 2 is still in", one[0] == [0, 1] and one[1], str(one))
    check("water: player 2 climbs out too: nobody's in the water any more", none[0] == [0, 0] and not none[1], str(none))
    ok("dive 2 on")
    wait(0.5)
    under2 = state()
    ok("dive 1 on")
    wait(0.5)
    under_both = state()
    ok("dive 1 off")
    wait(0.5)
    under2_again = state()
    ok("dive 2 off")
    wait(0.5)
    dry = state()
    check("water: player 2 going under gives only player 2's view the underwater look; the sound (player 1's ears) stays clear",
          under2[2] == [False, True] and not under2[3], str(under2))
    check("water: player 1 going under muffles the sound", under_both[2] == [True, True] and under_both[3], str(under_both))
    check("water: player 1 coming up clears their view and the sound; player 2 is still under",
          under2_again[2] == [False, True] and not under2_again[3], str(under2_again))
    check("water: player 2 coming up clears their view", dry[2] == [False, False] and not dry[3], str(dry))


def rooms():
    load("Level 1-1")

    def on(name):
        return ok(f'room "{name}"')["activeSelf"]

    ok("doorpass 1 LargeDoor")
    wait(1.5)
    ok('tproom 2 "1 - First Field"')
    wait(0.5)
    ok('doorpass 1 "LargeDoor (2)"')
    wait(1.5)
    ok("tp 2 0 0.5 253 0")
    wait(2.0)
    check("rooms: the rooms player 2 hasn't left behind stay on while they walk around", on("1 - First Field") and on("2 - Indoors"))
    ok("regroup 2")
    wait(1.0)
    views = ok("rooms")["managed"]["offFor"]
    check("rooms: regrouping gives player 2 player 1's view of the rooms", views[0] == views[1] and len(views[0]) > 0, str(views))


def rank():
    before = ok("rankdata")
    d = before["difficulty"]
    time_before = (before["stats"][d] or "0.0s").split("s")[0]
    ok("saverank 12 1.5")
    after = ok("rankdata")
    time_after = (after["stats"][d] or "0.0s").split("s")[0]
    check("rank: a P rank at the level end is saved (the level select shows it)", after["ranks"][d] == 12, str(after["ranks"]))
    check("rank: the level's saved time stays what it was", float(time_after) == float(time_before), f"{time_before} -> {time_after}")
    ok("saverank 3 99")
    worse = ok("rankdata")
    check("rank: a worse rank later doesn't replace it (as the game does)", worse["ranks"][d] == 12, str(worse["ranks"]))


def new_errors(since):
    with open(LOG, encoding="utf-8", errors="replace") as f:
        f.seek(since)
        text = f.read()
    lines = text.splitlines()
    errors = [lines[i] + " | " + (lines[i + 2] if i + 2 < len(lines) else "") for i, line in enumerate(lines) if "Exception" in line and "Bridge command" not in line]
    # The game's own: its settings menu sets the colour palette once in the intro screen, which has no renderer.
    return [e for e in errors if "GraphicsSettings.SetColorPalette" not in e]


def main():
    log_start = os.path.getsize(LOG)
    first_pickup()
    track_leaks()
    parry_flash()
    water()
    rooms()
    rank()
    errors = new_errors(log_start)
    check("no exceptions in the log during the test", not errors, "\n  ".join(errors[:5]))
    return report()


if __name__ == "__main__":
    sys.exit(main())
