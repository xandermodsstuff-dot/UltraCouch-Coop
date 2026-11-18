"""Stage 9 check (first part): sound for both players, messages that name a control, level stats, power-ups, shop
terminals with player 2's controller, player 2's own Limbo sky, and each player's own fog. All in Level 1-1.

Same setup as test_stage2.py (TestBridge and SplitWithoutController on). The test adds the virtual controller and
loads Level 1-1 itself. The level stats checks need 1-1 finished once on the save slot (the game only shows them when
replaying a level); without that they're skipped.

    python tools/test_stage9.py
"""
import os
import sys

from splittest import check, ok, report, track_leaks, wait

LOG = os.path.join(os.environ["APPDATA"], r"r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen\BepInEx\LogOutput.log")
SHOP = "FirstRoom/Room/Shop"
WEAPONS_BUTTON = SHOP + "/Canvas/Background/Main Panel/Main Menu/Buttons/WeaponsButton"
WEAPONS_PAGE = SHOP + "/Canvas/Background/Main Panel/Weapons"


def load(level):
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


def gain(player, metres):
    ok(f"soundat {player} {metres}")
    wait(0.5)
    g = ok("soundgain") or [0.0, 0.0]
    return max(g)


def sound():
    # 41 m apart; a test sound fades out at 40 m. Player 2 stands in the first field, facing on.
    ok("doorpass 1 LargeDoor")
    wait(1.5)
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 0 4.2 294 0")
    wait(1.0)
    near2 = gain(2, 3)
    near1 = gain(1, -3)
    check("sound: a sound right by player 2 (out of player 1's hearing) is heard", near2 > 0.3, f"{near2:.2f}")
    check("sound: a sound right by player 1 is still heard", near1 > 0.3, f"{near1:.2f}")
    ok("setdead 2 true")
    wait(0.3)
    check("sound: while player 2 is down, their head stops counting", gain(2, 3) < 0.05)
    ok("setdead 2 false")
    ok("setdead 1 true")
    moved = ok("audio")["movedOutputs"]
    wait(0.3)
    by2 = gain(2, 3)
    by1 = gain(1, -3)
    check("sound: while player 1 is down, sounds are heard from player 2's head", by2 > 0.3 and by1 < 0.05 and ok("audio")["movedOutputs"] > moved,
          f"by player 2 {by2:.2f}, by player 1 {by1:.2f}")
    ok("setdead 1 false")
    ok("soundat off")


def messages():
    ok("keymessage Jump")
    wait(2.5)
    halves = [p for p in ok("mirror")["pieces"] if p["name"] == "MessageHud"][0]["halves"]
    texts = [h["text"] for h in halves]
    check("messages: a message naming a control shows each player their own (keyboard key / controller button)",
          texts[0] != texts[1] and all("TO JUMP" in t for t in texts), str(texts))


def level_stats():
    if not ok("mirror")["pieces"] or not any(p["name"] == "Level Stats Controller" and p["sourceActive"] for p in ok("mirror")["pieces"]):
        print("skip: the level stats only show when replaying a finished level (1-1 isn't finished on this save slot)")
        return
    ok("pad button Select 900")
    wait(0.4)
    p2 = ok("stage9")["levelStats"]
    wait(1.0)
    ok("key Tab 900")
    wait(0.4)
    p1 = ok("stage9")["levelStats"]
    wait(1.0)
    check("level stats: player 2 holding View shows them on player 2's half only", p2 == [False, True], str(p2))
    check("level stats: player 1 holding Tab shows them on player 1's half only", p1 == [True, False], str(p1))


def power_ups():
    # Apart, so only the one it's put by walks into it.
    ok("tp 1 -4 0.5 253 0")
    ok("tp 2 4 0.5 253 0")
    wait(1.0)
    ok("powerup 2")
    wait(1.5)
    after2 = ok("powerups")
    check("power-ups: player 2 picking one up fills player 2's meter, not player 1's",
          after2[1]["juice"] > 20 and after2[0]["juice"] == 0 and after2[1]["dualWields"] == 1 and after2[0]["dualWields"] == 0, str(after2))
    ok("powerup 1")
    wait(1.5)
    after1 = ok("powerups")
    check("power-ups: player 1's fills player 1's", after1[0]["juice"] > 20 and after1[0]["dualWields"] == 1, str(after1))


def terminal():
    ok("tp 1 0 0.5 253 0")
    ok(f'gotopath 2 "{SHOP}"')
    wait(1.0)
    ok(f'lookat 2 "{WEAPONS_BUTTON}"')
    wait(1.0)
    shopping = [a["shopping"] for a in ok("arms")]
    ok("click left 150")
    wait(0.8)
    by_mouse = ok(f'active "{WEAPONS_PAGE}"')["activeSelf"]
    ok("pad trigger right 1 200")
    wait(1.0)
    by_pad = ok(f'active "{WEAPONS_PAGE}"')["activeSelf"]
    check("terminal: player 2 at a shop terminal looking at it (gun lowered)", shopping == [False, True], str(shopping))
    check("terminal: player 1's click elsewhere doesn't press its buttons", not by_mouse)
    check("terminal: player 2's trigger presses the button in the middle of player 2's view", by_pad, ok("stage9")["pointer"])


def fog():
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 4 0.5 253 0")
    wait(1.0)
    before = ok("fog")
    ok("fogarea 1 on 0 6")
    wait(1.0)
    one = ok("fog")
    draws = one["ownFogDraws"]
    wait(0.5)
    ok("tp 2 0 0.5 253 0")
    wait(1.0)
    both = ok("fog")
    ok("tp 1 4 0.5 253 0")
    wait(0.5)
    ok("fogarea 1 off")
    wait(1.0)
    off = ok("fog")
    ok("fogarea remove")
    # Fog descriptions end with their colour ("on 0-6 m #990000"); only the distances are compared here.
    def short(text):
        return text.split(" #")[0] if isinstance(text, str) else text

    check("fog: player 1 walking into a fog area gets its fog; player 2 keeps theirs",
          short(one["world"]) == "on 0-6 m" and [short(x) for x in one["own"]] == [None, short(before["world"])], str(one))
    check("fog: player 2's camera draws with player 2's own fog", ok("fog")["ownFogDraws"] > draws or off["ownFogDraws"] > draws)
    check("fog: player 2 walking into the same area gets it too", both["own"] == [None, None], str(both))
    check("fog: player 1 walking out into 'no fog' leaves player 2 in the fog",
          short(off["world"]) == "off" and [short(x) for x in off["own"]] == [None, "on 0-6 m"], str(off))


def sky():
    s9 = ok("stage9")
    check("sky: player 2's camera draws its own Limbo sky", s9["limboSkies"] == 1 and s9["skyDrawsForPlayer2"] > 0, str(s9["skyDrawsForPlayer2"]))


def main():
    with open(LOG, encoding="utf-8", errors="replace") as f:
        log_start = len(f.read())
    load("Level 1-1")
    track_leaks()
    sky()
    messages()
    level_stats()
    power_ups()
    terminal()
    fog()
    sound()
    with open(LOG, encoding="utf-8", errors="replace") as f:
        lines = f.read()[log_start:].splitlines()
    errors = [line for i, line in enumerate(lines) if "Exception" in line and "Bridge command" not in line and "GroundCheck::Start" not in " ".join(lines[i + 1:i + 3])]
    check("no errors in the log", not errors, "\n".join(errors[:5]))
    return report()


if __name__ == "__main__":
    sys.exit(main())
