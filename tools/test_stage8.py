"""Stage 8 check: combat rooms wait for both players, checkpoints, doors, level events, teleports, regroup, messages
on each half, cutscenes and the level end.

Same setup as test_stage2.py (TestBridge and SplitWithoutController on). The test adds the virtual controller and
loads Level 1-1 and Level 0-2 itself, several times.

The level-end check finishes 1-1, and the game saves what a level end saves (unlocks, secrets, shop points, the rank;
the mod keeps the time out); with the test bridge on that's kept in memory (DevSandbox).

    python tools/test_stage8.py
"""
import ast
import os
import sys

from splittest import check, ok, report, track_leaks, wait

ARENA_1_1 = "6 - Waterfall Arena/6 Stuff(Clone)/Enemies/EnemyTrigger"
WAY_IN_1_1 = "LargeDoor (4)"
WAY_ON_1_1 = "LargeDoor (5)#1"
SIM_ARENA_0_2 = "8 - Sim Arena/8 Contents(Clone)/Trigger"
SIM_DOOR_0_2 = "Door (Large) With Controllers (5)/Door (Large)"
PIT_1_1 = "13 - End Room/13 Stuff(Clone)/FinalRoom/Pit/Cube (1)"
START = (0.0, 0.5, 253.0)
LOG = os.path.join(os.environ["APPDATA"], r"r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen\BepInEx\LogOutput.log")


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
        raise RuntimeError(f"{level} didn't load in split-screen")
    wait(1.0)


def start_1_1():
    load("Level 1-1")
    ok(f"tp 1 {START[0]} {START[1]} {START[2]} 0")
    ok(f"tp 2 {START[0] + 3} {START[1]} {START[2]} 0")
    wait(0.5)


def gate():
    return ok("gate")


def flow():
    return ok("levelflow")


def door(path):
    return ok(f'doorstate "{path}"')


def awake():
    return len(ok("enemies"))


def battle():
    return ok("music")["battle"]


def positions():
    return [ast.literal_eval(p["position"]) for p in ok("state")["players"]]


def distance(a, b):
    return sum((x - y) ** 2 for x, y in zip(a, b)) ** 0.5


def combat_room_1_1():
    """1-1's Waterfall Arena (an arena with a way in and a way on)."""
    start_1_1()
    ok(f'doorpass 1 "{WAY_IN_1_1}" 0')
    wait(1.5)
    ok(f'gotopath 1 "{ARENA_1_1}"')
    wait(2.0)
    g = gate()
    pending = g["pending"][0] if g["pending"] else {}
    check("1-1: player 1 alone in the Waterfall Arena: the fight waits (no enemies, no battle music)",
          pending.get("touched") == [1] and awake() == 0 and not battle() and g["started"] == 0, str(pending.get("touched")))
    on, way_in = door(WAY_ON_1_1), door(WAY_IN_1_1)
    check("1-1: the way on (door 5) is shut and locked straight away", on["locked"] and not on["open"], str(on))
    check("1-1: the way in (door 4, which player 1 came through) stays unlocked for player 2",
          pending.get("entry") == WAY_IN_1_1 and not way_in["locked"], f"{pending.get('entry')} {way_in}")
    hints = flow()["hints"]
    check("1-1: player 1's half says the fight waits for player 2; player 2's says where player 1 is and how to regroup",
          "WAITING FOR PLAYER 2" in hints[0] and "PLAYER 1 IS WAITING IN A COMBAT ROOM" in hints[1] and "REGROUP" in hints[1], str(hints))

    ok(f'doorpass 1 "{WAY_ON_1_1}" 0')
    wait(1.5)
    on = door(WAY_ON_1_1)
    check("1-1: player 1 walking up to the way on: it stays shut", on["locked"] and not on["open"] and g["started"] == 0, str(on))
    ok(f'doorpass 2 "{WAY_IN_1_1}" 0')
    wait(1.0)
    check("1-1: the way in opens for player 2", door(WAY_IN_1_1)["open"])
    ok(f'gotopath 2 "{ARENA_1_1}"')
    wait(2.5)
    g = gate()
    on, way_in = door(WAY_ON_1_1), door(WAY_IN_1_1)
    check("1-1: player 2 walking in starts the fight as the game does: both doors lock, enemies wake, battle music",
          g["started"] == 1 and not g["pending"] and on["locked"] and way_in["locked"] and awake() > 0 and battle(),
          f"started {g['started']}, doors {on['locked']}/{way_in['locked']}, enemies {awake()}")
    check("1-1: the hints are gone once the fight starts", flow()["hints"] == ["", ""], str(flow()["hints"]))


def downed_partner():
    """With player 2 down, player 1 alone starts the fight."""
    start_1_1()
    ok("hurt 2 999")
    wait(1.0)
    ok(f'doorpass 1 "{WAY_IN_1_1}" 0')
    wait(1.5)
    ok(f'gotopath 1 "{ARENA_1_1}"')
    wait(2.5)
    g = gate()
    check("1-1: with player 2 down, player 1 alone starts the fight", g["started"] == 1 and not g["pending"] and awake() > 0, str(g["started"]))


def regroup():
    """Holding the regroup button (the controller's View / Tab) for 2 s brings a player next to the other."""
    start_1_1()
    ok(f'doorpass 1 "{WAY_IN_1_1}" 0')
    wait(1.5)
    ok(f'gotopath 1 "{ARENA_1_1}"')
    wait(1.5)
    ok("pad button Select 1000")
    wait(0.6)
    f = flow()
    check("regroup: holding View shows a countdown on player 2's half", "REGROUPING WITH PLAYER 1" in f["hints"][1], str(f["hints"][1]))
    wait(1.0)
    p = positions()
    check("regroup: letting go before 2 s does nothing", distance(p[1], (START[0] + 3, START[1], START[2])) < 1.0 and flow()["regroups"] == 0, str(p))
    ok("pad button Select 2600")
    wait(3.5)
    p = positions()
    g = gate()
    check("regroup: holding View for 2 s puts player 2 next to player 1", distance(p[0], p[1]) < 3.5 and flow()["regroups"] == 1, str(p))
    check("regroup: it counts as walking into the combat room player 1 waits in: the fight starts", g["started"] == 1 and not g["pending"] and awake() > 0)
    ok(f"tp 2 {START[0]} {START[1]} {START[2]} 0")
    wait(1.0)
    ok("key Tab 2600")
    wait(3.5)
    p = positions()
    check("regroup: player 1 holding Tab for 2 s goes to player 2", distance(p[0], p[1]) < 3.5 and flow()["regroups"] == 2, str(p))


def combat_room_0_2():
    """0-2's Swordsmachine room: an event trigger that locks two blockers and wakes the boss."""
    load("Level 0-2")
    ok(f'doorpass 1 "{SIM_DOOR_0_2}" 0')
    wait(1.5)
    ok("tp 2 -58 -8 277 90")
    wait(1.5)
    ok(f'gotopath 1 "{SIM_ARENA_0_2}"')
    wait(2.0)
    g = gate()
    pending = g["pending"][0] if g["pending"] else {}
    doors = pending.get("doors", [])
    check("0-2: player 1 alone in the Swordsmachine room: no boss, no enemies, the arena and its event trigger both wait",
          awake() == 0 and sorted(pending.get("held", [])) == ["ActivateArena", "ObjectActivator"], str(pending.get("held")))
    check("0-2: the far blocker is locked, the one player 2 comes through isn't",
          len(doors) == 2 and sum("unlocked open" in d for d in doors) == 1 and sum("locked closed" in d and "unlocked" not in d for d in doors) == 1, str(doors))
    ok(f'gotopath 2 "{SIM_ARENA_0_2}"')
    wait(2.5)
    g = gate()
    types = [e["type"] for e in ok("enemies")]
    check("0-2: player 2 walking in: both blockers lock and the Swordsmachine wakes",
          g["started"] == 1 and all("locked closed" in d and "unlocked" not in d for d in g["known"][0]["doors"]) and "Swordsmachine" in types, str(types))


def checkpoints():
    """Either player takes a checkpoint for both; a downed body can't."""
    start_1_1()
    ok("hurt 2 999")
    wait(1.0)
    ok("doorpass 1 LargeDoor")
    wait(1.5)
    ok("tp 1 0 0.5 345 0")
    ok("goto 2 CheckPoint 0")
    wait(1.5)
    check("checkpoints: player 2's downed body landing on a checkpoint doesn't take it", ok("single StatsManager currentCheckPoint") in (None, "null"))
    ok("revive 2")
    wait(1.0)
    ok("goto 2 CheckPoint 0")
    wait(1.5)
    f = flow()
    check("checkpoints: player 2 takes 1-1's first checkpoint (for both)", ok("single StatsManager currentCheckPoint") not in (None, "null") and f["checkpointTakenBy"] == 2, str(f["checkpointTakenBy"]))
    ok(f"tp 1 {START[0]} {START[1]} {START[2]} 0")
    wait(0.5)
    ok("hurt 1 999")
    wait(0.5)
    ok("hurt 2 999")
    wait(2.5)
    ok("click left 100")
    wait(3.0)
    d = ok("death")
    p = {x["player"]: x for x in d["players"]}
    pos1 = ast.literal_eval(p[1]["position"])
    check("checkpoints: both down restarts at player 2's checkpoint, both up next to each other",
          not p[1]["dead"] and not p[2]["dead"] and distance(pos1, (46.0, 0.5, 388.5)) < 3.0 and distance(pos1, ast.literal_eval(p[2]["position"])) < 3.5, str(p))


def doors():
    """A door a player stands in stays open when the other player opens another door."""
    start_1_1()
    ok("doorpass 1 LargeDoor")
    wait(1.5)
    ok(f'doorpass 2 "{WAY_IN_1_1}" 1')
    wait(1.5)
    ok(f'doorpass 1 "{WAY_ON_1_1}" 1')
    wait(2.0)
    check("doors: player 1 opening the next door doesn't shut the door player 2 is standing in", door(WAY_ON_1_1)["open"] and door(WAY_IN_1_1)["open"],
          f"{door(WAY_ON_1_1)} {door(WAY_IN_1_1)}")


def level_events():
    """A level event switching off the floor under a player who isn't at its trigger."""
    ok(f"tp 1 {START[0]} {START[1]} {START[2] + 7} 0")
    ok(f"tp 2 {START[0] + 3} {START[1]} {START[2] + 7} 0")
    wait(1.0)
    floor = ok("eventroom 2 1")
    wait(1.5)
    check("level events: a floor switched off by player 1's trigger stays while player 2 stands on it", ok(f'active "{floor}"')["activeSelf"])
    ok(f"tp 2 {START[0] + 3} {START[1]} {START[2] + 7} 0")
    wait(1.5)
    check("level events: once player 2 has left it, it goes off", not ok(f'active "{floor}"')["activeSelf"])
    floor = ok("eventroom 1 1")
    wait(1.5)
    check("level events: the player who walked into the trigger gets the game's own result (the floor goes)", not ok(f'active "{floor}"')["activeSelf"])
    ok("eventroom off")
    ok(f"tp 1 {START[0]} {START[1]} {START[2]} 0")
    wait(1.0)


def teleports():
    """A level teleport moves both; out of bounds moves only the one who fell, next to the other."""
    ok(f"tp 1 {START[0]} {START[1]} {START[2]} 0")
    ok(f"tp 2 {START[0] + 3} {START[1]} {START[2]} 0")
    wait(1.0)
    ok("levelteleport 0 0.5 270")
    wait(1.0)
    p = positions()
    check("teleports: a level script teleporting the player takes both players there", distance(p[0], (0, 0.5, 270)) < 1.5 and distance(p[0], p[1]) < 3.5, str(p))
    ok(f"tp 2 {START[0] + 3} {START[1]} {START[2]} 0")
    wait(1.0)
    ok("oob 2")
    wait(1.5)
    ok("oob off")
    p = positions()
    check("teleports: player 2 falling out of bounds lands next to player 1 (only player 2 moves)",
          distance(p[0], (0, 0.5, 270)) < 1.5 and distance(p[0], p[1]) < 3.5 and flow()["outOfBoundsToPartner"] == 1, str(p))


def messages():
    """Level messages, subtitles and boss bars show on each half, not across the middle."""
    width, height = (int(v) for v in ok("state")["screen"].split("x"))

    def rect(r):
        a, b = r.split(" - ")
        x0, y0 = (float(v) for v in a.split(","))
        x1, y1 = (float(v) for v in b.split(","))
        return x0, y0, x1, y1

    def piece(name):
        return next(p for p in ok("mirror")["pieces"] if p["name"] == name)

    ok("hudmessage SPLITSCREEN TEST MESSAGE")
    wait(1.5)
    m = piece("MessageHud")
    left, right = rect(m["screens"][0]), rect(m["screens"][1])
    check("messages: a level message shows on both halves", all(h["textShown"] and "SPLITSCREEN TEST MESSAGE" in h["text"] for h in m["halves"]), str(m["halves"]))
    check("messages: each copy stays inside its own half (side by side)", left[2] <= width / 2 and right[0] >= width / 2, f"{left} {right}")
    check("messages: clear of each half's health and weapon panel (its left third)", left[0] >= width / 2 * 0.3 and right[0] >= width / 2 * 1.3, f"{left} {right}")
    ok("subtitle SPLITSCREEN TEST SUBTITLE")
    wait(1.0)
    s = piece("Subtitles")
    check("messages: a subtitle shows on both halves", all(h["textShown"] and "SPLITSCREEN TEST SUBTITLE" in h["text"] for h in s["halves"]), str(s["halves"]))
    ok("layout TopAndBottom")
    ok("hudmessage SPLITSCREEN SECOND MESSAGE")
    wait(1.5)
    m = piece("MessageHud")
    top, bottom = rect(m["screens"][0]), rect(m["screens"][1])
    check("messages: top-and-bottom: player 1's copy in the top half, player 2's in the bottom half",
          top[1] >= height / 2 and bottom[3] <= height / 2 and all("SECOND MESSAGE" in h["text"] for h in m["halves"]), f"{top} {bottom}")
    ok("layout SideBySide")
    wait(0.5)
    ok("cheat blind on")
    ok("bossbar 0 0.5 285")
    wait(2.0)
    b = piece("Boss Healths")
    ok("killenemies")
    ok("cheat blind off")
    shown = [h for h in b["halves"] if h and h["textShown"] and "SPLITSCREEN TEST BOSS" in h["text"]]
    bars = [rect(r) for r in b["bars"]]
    check("messages: a boss's health bar shows on both halves", len(shown) == 2, str(b["halves"]))
    check("messages: each half's boss bar fits inside its half", bars[0][0] >= 0 and bars[0][2] <= width / 2 + 1 and bars[1][0] >= width / 2 - 1 and bars[1][2] <= width + 1,
          str(b["bars"]))


def cutscene():
    """A non-player camera drawing: one full-screen view; level scripts' freezes reach both players."""
    ok("cutscenecam on")
    wait(1.0)
    f = flow()
    v = {x["player"]: x for x in f["viewports"]}
    width, height = ok("state")["screen"].split("x")
    check("cutscene: a cutscene camera drawing gives one full-screen view (player 1's), player 2's half and overlay off",
          f["fullScreen"] == 1 and "Cutscene" in f["fullScreenReasons"] and not v[2]["on"] and f["overlays"] == [True, False], str(f["viewports"]))
    check("cutscene: player 1's picture is drawn at the full screen size", v[1]["picture"] == f"{width}x{height}", str(v[1]["picture"]))
    ok("cutscenecam off")
    wait(1.0)
    f = flow()
    v = {x["player"]: x for x in f["viewports"]}
    check("cutscene: when it ends, the screen splits again", f["fullScreen"] == 0 and v[2]["on"] and f["overlays"] == [True, True] and v[1]["picture"] != f"{width}x{height}", str(f["viewports"]))
    results = {}
    for what in ("freeze", "unfreeze", "deactivate", "activate", "disable", "enable"):
        ok(f"playerutil {what}")
        wait(0.3)
        results[what] = flow()["players"]
    check("cutscene: a level script freezing the player freezes both", all(not p["moving"] and p["kinematic"] for p in results["freeze"]))
    check("cutscene: unfreezing frees both", all(p["moving"] and not p["kinematic"] for p in results["unfreeze"]))
    check("cutscene: deactivating / activating the player does both", all(not p["activated"] for p in results["deactivate"]) and all(p["activated"] for p in results["activate"]))
    check("cutscene: hiding / showing the player does both", all(not p["active"] for p in results["disable"]) and all(p["active"] for p in results["enable"]))


def fake_end():
    """A pit that isn't the level's end (the level carries on after the fall)."""
    start_1_1()
    ok("fakepit 2")
    wait(1.5)
    f = flow()
    check("fake end: player 2 dropping into a pit that isn't the end brings player 1 along; one full-screen view",
          f["levelEnded"] and f["finisher"] == 2 and f["fullScreen"] == 1, str(f["finisher"]))
    # The level would carry player 1 on to its next part, where a level-start trigger activates them.
    ok("tp 1 0 0.5 270 0")
    ok("playeractivator")
    wait(1.5)
    f = flow()
    p = positions()
    check("fake end: when the level carries on, player 2 is back next to player 1, playing, and the screen splits again",
          not f["levelEnded"] and f["fullScreen"] == 0 and distance(p[0], p[1]) < 3.5 and all(x["activated"] and not x["levelOver"] for x in f["players"]),
          f"{p} {[(x['activated'], x['levelOver']) for x in f['players']]}")
    check("fake end: nothing was saved for the level", not f["timeKept"])


def level_end():
    """Player 2 reaches the final pit first: the level ends for both; the rank is saved, the time isn't."""
    start_1_1()
    before = ok("rankdata")
    ok(f'setactive "{PIT_1_1}" true')
    wait(1.0)
    ok(f'intopit 2 "{PIT_1_1}"')
    wait(1.5)
    f = flow()
    p = {x["player"]: x for x in f["players"]}
    check("level end: player 2 reaching it first ends the level for both", f["levelEnded"] and f["finisher"] == 2 and p[1]["levelOver"] and p[2]["levelOver"], str(f["finisher"]))
    check("level end: player 2 stops (no controls, can't be hurt)", not p[2]["activated"] and not p[2]["cameraActivated"], str(p[2]))
    check("level end: the screen shows player 1's view whole (the results are in player 1's HUD)", f["fullScreen"] == 1 and "LevelEnd" in f["fullScreenReasons"] and f["overlays"] == [True, False])
    # The results appear line by line; the points go to the save when the last line is up.
    for _ in range(20):
        after = ok("rankdata")
        if flow()["timeKept"] and after["money"] > before["money"]:
            break
        wait(1.0)
    panel = [x for x in ok("uifind FinalRank") if x["path"].startswith("Player/")]
    check("level end: the results screen shows", panel and panel[0]["active"], str(panel))
    d = after["difficulty"]
    old_time = (before["stats"][d] or "0.0s").split("s")[0]
    new_time = (after["stats"][d] or "0.0s").split("s")[0]
    check("level end: the rank is saved as the game saves it (never worse than before); the level's time isn't",
          flow()["timeKept"] and after["ranks"][d] >= before["ranks"][d] and float(new_time) == float(old_time),
          f"rank {before['ranks'][d]} -> {after['ranks'][d]}, time {old_time} -> {new_time}")
    check("level end: secrets, unlocks and shop points are still saved", after["secrets"] == before["secrets"] and after["progress"] >= before["progress"] and after["money"] > before["money"],
          f"money {before['money']} -> {after['money']}")


def new_errors(since):
    with open(LOG, encoding="utf-8", errors="replace") as f:
        f.seek(since)
        text = f.read()
    lines = text.splitlines()
    errors = [lines[i] + " | " + (lines[i + 2] if i + 2 < len(lines) else "") for i, line in enumerate(lines) if "Exception" in line and "Bridge command" not in line]
    # The game's own: its settings menu sets the colour palette once in the intro screen, which has no renderer
    # (the log is written in batches, so it can land after the test started).
    return [e for e in errors if "GraphicsSettings.SetColorPalette" not in e]


def main():
    log_start = os.path.getsize(LOG)
    start_1_1()
    track_leaks()
    combat_room_1_1()
    downed_partner()
    regroup()
    combat_room_0_2()
    checkpoints()
    doors()
    start_1_1()
    level_events()
    teleports()
    messages()
    cutscene()
    fake_end()
    level_end()
    errors = new_errors(log_start)
    check("no exceptions in the log during the test", not errors, "\n  ".join(errors[:5]))
    return report()


if __name__ == "__main__":
    sys.exit(main())
