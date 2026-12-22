"""Check of a keyboard and mouse for each player (the "BOTH PLAYERS" choice of the keyboard option).

Same setup as test_stage2.py (TestBridge and SplitWithoutController on). The test plugs in made-up keyboards and mice
whose messages take the same path as real ones from Windows, so it can't tell whether two real keyboards arrive: only
someone with two can. It loads Level 1-1 itself and puts back player 2's keyboard file and the option.

    python tools/test_keyboards.py
    python tools/test_keyboards.py rebinding back     # only these parts (after pairing)
"""
import os
import sys

from splittest import PROFILE, check, counts, delta, get, ok, players, pos, report, track_leaks, turned, wait
from test_stage9_levels import load

FOLDER = os.path.join(PROFILE, r"BepInEx\config\UltrakillSplitscreen")
BINDS2 = os.path.join(FOLDER, "player2-keyboard.json")
DEVICES = os.path.join(FOLDER, "devices.json")
STORE2 = os.path.join(FOLDER, "player2.json")


def read(path):
    if not os.path.exists(path):
        return None
    with open(path, "rb") as f:
        return f.read()


def status():
    return ok("rawstatus")


def prompts():
    return [p or "" for p in status()["prompts"]]


def side_by_side():
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 3 0.5 253 0")
    wait(0.7)


def walked(before, after, player):
    return pos(after[player - 1])[2] - pos(before[player - 1])[2]


def pairing():
    ok("rawdevices test")
    c = ok("controls both")
    devices = {p["player"]: p["devices"] for p in c["players"]}
    check("each player's controls hear a keyboard and mouse of their own",
          devices == {1: ["SplitscreenKeyboard1", "SplitscreenMouse1"], 2: ["SplitscreenKeyboard2", "SplitscreenMouse2"]}, str(devices))
    wait(0.2)
    p = prompts()
    check("player 1 is asked for theirs first", "PRESS ANY KEY" in p[0] and "CLICK YOUR MOUSE" in p[0] and "NEXT" in p[1], str(p))
    ok("rawkey kb1 G 60")
    wait(0.2)
    ok("rawkey kb2 G 60")
    wait(0.2)
    p = prompts()
    check("player 1's key press is taken; another keyboard then waits its turn", "KEYBOARD READY" in p[0] and "CLICK YOUR MOUSE" in p[0], str(p))
    ok("rawclick mouse1 left 60")
    wait(0.2)
    p = prompts()
    check("after player 1's click it's player 2's turn", p[0] == "" and "PRESS ANY KEY" in p[1], str(p))
    ok("rawkey kb1 G 60")
    ok("rawkey kb1extra G 60")
    ok("rawclick mouse1 left 60")
    wait(0.2)
    p = prompts()
    check("player 1's own devices don't count for player 2", "PRESS ANY KEY" in p[1] and "CLICK YOUR MOUSE" in p[1], str(p))
    ok("rawkey kb2 G 60")
    wait(0.2)
    ok("rawclick mouse2 left 60")
    wait(0.2)
    check("with player 2's too, nothing is asked any more", prompts() == ["", ""] and status()["state"]["turn"] == 0, str(prompts()))


def separation():
    for keyboard, player in (("kb1", 1), ("kb2", 2)):
        side_by_side()
        before = players()
        ok(f"rawkey {keyboard} W 700")
        wait(1.0)
        after = players()
        check(f"W on player {player}'s keyboard moves player {player} only",
              walked(before, after, player) > 3 and abs(walked(before, after, 3 - player)) < 0.3, f"{walked(before, after, 1):.1f} / {walked(before, after, 2):.1f} m")
    side_by_side()
    before = players()
    ok("rawkey kb1 W 700")
    ok("rawkey kb2 S 700")
    wait(1.0)
    after = players()
    check("both at once: player 1 walks forward while player 2 walks back", walked(before, after, 1) > 3 and walked(before, after, 2) < -2,
          f"{walked(before, after, 1):.1f} / {walked(before, after, 2):.1f} m")
    for mouse, player in (("mouse1", 1), ("mouse2", 2)):
        before = players()
        ok(f"rawmouse {mouse} 300 0")
        wait(0.3)
        after = players()
        check(f"player {player}'s mouse turns player {player} only", turned(before[player - 1], after[player - 1]) and not turned(before[2 - player], after[2 - player], 0.5),
              f"{before[0]['yaw']}->{after[0]['yaw']} / {before[1]['yaw']}->{after[1]['yaw']}")
    side_by_side()
    for slot in (1, 2):
        ok(f"weapon {slot} 1")
    wait(1.0)
    for mouse, player in (("mouse1", 1), ("mouse2", 2)):
        c0 = counts()
        ok(f"rawclick {mouse} left 120")
        wait(0.6)
        shots = delta(c0, counts(), "shoot")
        check(f"player {player}'s click fires player {player}'s gun only", shots[player - 1] >= 1 and shots[2 - player] == 0, str(shots))
    for keyboard, player in (("kb1", 1), ("kb2", 2)):
        c0 = counts()
        ok(f"rawkey {keyboard} Space 100")
        wait(0.9)
        jumps = delta(c0, counts(), "jump")
        check(f"Space on player {player}'s keyboard makes player {player} jump only", jumps[player - 1] == 1 and jumps[2 - player] == 0, str(jumps))
    before = [get(n, "GunControl", "currentSlotIndex") for n in (1, 2)]
    ok("rawkey kb2 Digit2 100")
    wait(0.6)
    after = [get(n, "GunControl", "currentSlotIndex") for n in (1, 2)]
    check("2 on player 2's keyboard changes player 2's weapon only", after[1] == "2" and after[0] == before[0], f"{before} -> {after}")
    if get(1, "InputManager", "ScrOn") == "True":
        c0 = counts()
        ok("rawscroll mouse2 -1")
        wait(0.6)
        switched = delta(c0, counts(), "switchWeapon")
        check("player 2's wheel changes player 2's weapon only", switched[1] >= 1 and switched[0] == 0, str(switched))


def parts():
    side_by_side()
    c0 = counts()
    ok("rawkey kb1extra Space 100")
    wait(0.9)
    c1 = counts()
    check("a key a keyboard sends as a second keyboard is still its player's", delta(c0, c1, "jump") == [1, 0], str(delta(c0, c1, "jump")))
    ok("rawkey mouse2keys Space 100")
    wait(0.9)
    c2 = counts()
    check("a mouse's macro button is its player's", delta(c1, c2, "jump") == [0, 1], str(delta(c1, c2, "jump")))
    before = players()
    ok("pad stick left 0 1 600")
    wait(0.9)
    after = players()
    check("a controller plays nobody", abs(walked(before, after, 1)) < 0.3 and abs(walked(before, after, 2)) < 0.3)


def unplugging():
    side_by_side()
    ok("rawkey kb2 W 5000")
    wait(0.4)
    ok("rawdevices test kb1 kb1extra mouse1 mouse2 mouse2keys")
    wait(0.2)
    p = prompts()
    check("player 2's keyboard unplugged: they're asked for one, not for a mouse", "PRESS ANY KEY" in p[1] and "MOUSE READY" in p[1] and p[0] == "", str(p))
    wait(0.4)
    before = players()
    wait(0.5)
    after = players()
    check("the key they held is let go", abs(walked(before, after, 2)) < 0.3, f"{walked(before, after, 2):.1f} m")
    ok("rawdevices test")
    wait(0.2)
    check("plugged in again: it's theirs without asking", prompts() == ["", ""], str(prompts()))


def menus():
    ok("rawkey kb2 Escape 80")
    wait(0.6)
    state = ok("paused")
    check("player 2's Escape opens their menu", state["paused"] and state["owner"] == 2, str(state["owner"]))
    ok("rawkey kb1 Escape 80")
    wait(0.6)
    check("player 1's Escape doesn't close it", ok("paused")["paused"])
    sensitivity = ok("pref float mouseSensitivity local")
    ok("menuset float mouseSensitivity 33 local")
    wait(0.2)
    changed = ok("pref float mouseSensitivity local")
    check("player 2's mouse sensitivity is their own", changed[1] == 33 and changed[0] == sensitivity[0], f"{sensitivity} -> {changed}")
    ok("controlsrows open")
    wait(0.3)
    rows = ok("controlsrows read")
    check("player 2's controls page shows keyboard keys", any(w in r.upper() for r in rows for w in ("SHIFT", "W/A/S/D", "CONTROL", "SPACE")), str(rows[:3]))
    ok("rawkey kb2 Escape 80")
    wait(0.6)
    check("player 2's Escape closes it", not ok("paused")["paused"])
    ok("rawkey kb1 Escape 80")
    wait(0.6)
    ok("menuset float mouseSensitivity 44 local")
    wait(0.2)
    both = ok("pref float mouseSensitivity local")
    check("player 1's mouse sensitivity is their own", both == [44, 33], str(both))
    ok(f"menuset float mouseSensitivity {sensitivity[0]} local")
    ok("rawkey kb1 Escape 80")
    wait(0.6)
    ok("rawkey kb2 Escape 80")
    wait(0.6)
    ok(f"menuset float mouseSensitivity {sensitivity[1]} local")
    ok("rawkey kb2 Escape 80")
    wait(0.6)


def jump_keys(player):
    return [p["jump"] for p in ok("controls")["players"]][player - 1]


def rebinding():
    first = jump_keys(1)
    check("rebinding waits for a key", ok("rebindkey 2 Jump")["waiting"])
    wait(0.2)
    ok("rawkey kb1 K 80")
    wait(0.4)
    check("player 1's keyboard can't set player 2's key", "<Keyboard>/k" not in jump_keys(2), str(jump_keys(2)))
    ok("rawkey kb2 U 80")
    wait(0.5)
    check("player 2's Jump is now U, player 1's hasn't changed", "<Keyboard>/u" in jump_keys(2) and jump_keys(1) == first, f"{jump_keys(1)} / {jump_keys(2)}")
    ok("rebindkey 2 Move")
    for key in "IKJL":
        wait(0.3)
        ok(f"rawkey kb2 {key} 80")
    wait(0.5)
    moves = [b for b in ok("bindings 2") if b.startswith("Move = ")][0]
    check("four keys in a row for moving each count once", all(f"/SplitscreenKeyboard2/{k}" in moves for k in "ikjl"), moves)
    side_by_side()
    before = players()
    ok("rawkey kb2 I 600")
    wait(0.9)
    after = players()
    check("player 2 walks with their new key", walked(before, after, 2) > 2 and abs(walked(before, after, 1)) < 0.3, f"{walked(before, after, 2):.1f} m")
    check("player 2's binds are saved in their own file", b"<Keyboard>/i" in (read(BINDS2) or b""), BINDS2)


def controls_page():
    # Player 1 opens the page first: it used to stay on their keys for player 2 as well.
    ok("rawkey kb1 Escape 80")
    wait(0.6)
    ok("controlsrows open")
    wait(0.3)
    first = [r for r in ok("controlsrows read") if r.startswith("JUMP")]
    ok("rawkey kb1 Escape 80")
    wait(0.6)
    ok("rawkey kb2 Escape 80")
    wait(0.6)
    ok("controlsrows open")
    wait(0.4)
    clicked = ok("controlsclick JUMP")
    check("player 2's page shows their own key for JUMP", clicked["waiting"] and "SPACE" in str(first), f"player 1's: {first}; clicked: {clicked}")
    before = jump_keys(1)
    wait(0.2)
    ok("rawkey kb2 Y 80")
    wait(0.5)
    rows = [r for r in ok("controlsrows read") if r.startswith("JUMP")]
    check("a key chosen on the page is player 2's", "<Keyboard>/y" in jump_keys(2) and jump_keys(1) == before and "| Y" in str(rows), f"{jump_keys(1)} / {jump_keys(2)} {rows}")
    check("and saved at once", b"<Keyboard>/y" in (read(BINDS2) or b""))
    ok("rawkey kb2 Escape 80")
    wait(0.6)
    check("the menu closes after that", not ok("paused")["paused"])
    ok("rebindkey 2 Jump")
    wait(0.2)
    ok("rawkey kb2 U 80")
    wait(0.4)


def reload_level():
    check("Level 1-1 loads again", load("Level 1-1"))
    wait(0.5)
    check("a new level doesn't ask again", prompts() == ["", ""] and ok("controls")["both"], str(prompts()))
    check("player 2 still has their own binds", "<Keyboard>/u" in jump_keys(2) and "<Keyboard>/u" not in jump_keys(1), f"{jump_keys(1)} / {jump_keys(2)}")


def ask_again():
    ok("rawforget")
    wait(0.2)
    p = prompts()
    check("ASK AGAIN asks both players again", "PRESS ANY KEY" in p[0] and "NEXT" in p[1], str(p))
    for command in ("rawkey kb2 G 60", "rawclick mouse2 left 60", "rawkey kb1 G 60", "rawclick mouse1 left 60"):
        ok(command)
        wait(0.2)
    side_by_side()
    before = players()
    ok("rawkey kb2 W 500")
    wait(0.8)
    after = players()
    check("the players can swap keyboards that way", walked(before, after, 1) > 2 and abs(walked(before, after, 2)) < 0.3)


def ask_again_in_menu():
    ok("rawkey kb1 Escape 80")
    wait(0.6)
    ok("rawforget")
    wait(0.2)
    ok("rawclick mouse1 left 60")
    ok("rawkey kb1 G 60")
    wait(0.3)
    seats = status()["state"]["seats"]
    check("in the pause menu, clicks and keys aren't taken as an answer", all(s["needsKeyboard"] and s["needsMouse"] for s in seats), str(seats))
    ok("rawkey kb1 Escape 80")
    wait(0.6)
    state = ok("paused")
    seats = status()["state"]["seats"]
    check("Escape still closes the menu, and only that", not state["paused"] and all(s["needsKeyboard"] for s in seats), str(seats))
    for command in ("rawkey kb1 G 60", "rawclick mouse1 left 60", "rawkey kb2 G 60", "rawclick mouse2 left 60"):
        ok(command)
        wait(0.2)
    check("then both answer", prompts() == ["", ""], str(prompts()))


def back():
    ok("controls 1")
    wait(0.3)
    c = ok("controls")
    check("back to one keyboard: player 1's, and the controller for player 2", not c["both"] and "Keyboard" in c["players"][0]["devices"] and c["players"][1]["devices"] == [c["pad"]], str(c["players"]))
    raw = status()["state"]["raw"]
    check("Unity has its keyboard and mouse input back", not raw["running"] and len(raw["targets"]) >= 2 and not any(t["mods"] for t in raw["targets"]), str(raw))
    names = [d["name"] for d in ok("devices")]
    check("the players' own keyboards and mice are gone", not any(n.startswith("SplitscreenKeyboard") or n.startswith("SplitscreenMouse") for n in names), str(names))
    side_by_side()
    before = players()
    ok("key W 600")
    wait(0.9)
    after = players()
    check("W moves player 1 again", walked(before, after, 1) > 2 and abs(walked(before, after, 2)) < 0.3)


PARTS = ("pairing", "separation", "parts", "unplugging", "menus", "rebinding", "controls_page", "reload_level", "ask_again", "ask_again_in_menu", "back")


def main():
    saved = {path: read(path) for path in (BINDS2, DEVICES, STORE2)}
    option = {"Player1Keyboard": "1", "Player1Controller": "2", "BothKeyboards": "both"}[ok("controls")["option"]]
    if os.path.exists(BINDS2):
        os.remove(BINDS2)
    ok("controls 1")
    try:
        check("Level 1-1 loads split", load("Level 1-1"))
        track_leaks()
        for part in PARTS:
            if part == "pairing" or part in (sys.argv[1:] or PARTS):
                globals()[part]()
        check("what a test pairs isn't saved as the players' own", read(DEVICES) == saved[DEVICES])
    finally:
        ok("rawdevices real")
        ok(f"controls {option}")
        for path in (BINDS2,):
            if saved[path] is None:
                if os.path.exists(path):
                    os.remove(path)
            else:
                with open(path, "wb") as f:
                    f.write(saved[path])
    return report()


if __name__ == "__main__":
    sys.exit(main())
