"""Tests for the options added after Fraud: PvP (and coins at players), which player has the keyboard, boss rooms
that seal without locking (Gabriel), the Cyber Grind and the Sandbox.

Same setup as the other tests (TestBridge and SplitWithoutController on). Loads its own levels. Puts the options
it changes back (PvP off, coins on, player 1 on the keyboard).

    python tools/test_modes.py
    python tools/test_modes.py options pvp       # only some parts
"""
import sys

from splittest import check, ok, players, pos, report, track_leaks, wait
from test_stage9_levels import load

LOG_PARTS = ("options", "controls", "pvp", "bossroom", "cybergrind", "sandbox")


def hp():
    return [p["hp"] for p in players()]


def face_off(distance=10.0):
    """Player 1 at the 1-1 start, player 2 <distance> m in front facing them, both at full health."""
    ok("tp 1 0 0.5 253 0")
    ok(f"tp 2 0 0.5 {253 + distance} 180")
    wait(1.2)
    ok("heal 1 100")
    ok("heal 2 100")


def fire(player, slot, variation=0, hold=150):
    ok(f"weapon {player} {slot} {variation}")
    wait(1.5)
    ok(f"aimat {player}")
    if player == 1:
        ok(f"click left {hold}")
    else:
        ok(f"pad trigger right 1 {hold}")
    wait(1.5)


def options():
    ok("optionsopen")
    tab = [m for m in ok("optionstab") if m.get("tabShown")][0]
    keys = [i["key"] for i in tab["items"]]
    for key in ("splitscreen.controls", "splitscreen.pvp", "splitscreen.pvpCoins"):
        check(f"the SPLITSCREEN tab has {key}", key in keys, str(keys))
    labels = {i["key"]: (i["label"], i["choice"]) for i in tab["items"]}
    check("keyboard option reads PLAYER 1", labels.get("splitscreen.controls") == ("KEYBOARD AND MOUSE", "PLAYER 1"), str(labels.get("splitscreen.controls")))
    check("PvP reads OFF", labels.get("splitscreen.pvp") == ("PVP", "OFF"), str(labels.get("splitscreen.pvp")))
    ok("optionsitem splitscreen.pvp 1")
    check("turning PvP on in the menu turns it on", ok("pvp")["pvp"] is True)
    ok("optionsitem splitscreen.pvp 0")
    check("and off again", ok("pvp")["pvp"] is False)
    ok("optionsitem splitscreen.controls 1")
    check("the keyboard option changed in the menu waits for the menu to close", ok("controls")["keyboardPlayer"] == 1)
    ok("optionsclose")
    ok("key Escape 100")
    wait(1.0)
    check("closing the menu gives player 2 the keyboard", ok("controls")["keyboardPlayer"] == 2)
    ok("controls 1")


def controls():
    ok("controls 2")
    c = ok("controls")
    check("option: player 2 has the keyboard", c["keyboardPlayer"] == 2 and c["controllerPlayer"] == 1, str(c))
    devices = {p["player"]: p["devices"] for p in c["players"]}
    check("player 1's controls hear only the controller", devices[1] == [c["pad"]], str(devices[1]))
    check("player 2's controls hear the keyboard and mouse", "Keyboard" in devices[2] and "Mouse" in devices[2] and c["pad"] not in devices[2], str(devices[2]))
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 3 0.5 253 0")
    wait(1.0)
    before = players()
    ok("key W 800")
    wait(1.2)
    after = players()
    check("W moves player 2 only", pos(after[1])[2] - pos(before[1])[2] > 3 and abs(pos(after[0])[2] - pos(before[0])[2]) < 0.5,
          f"{before[0]['position']}->{after[0]['position']} / {before[1]['position']}->{after[1]['position']}")
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 3 0.5 253 0")
    wait(1.0)
    before = players()
    ok("pad stick left 0 1 800")
    wait(1.2)
    after = players()
    check("the stick moves player 1 only", pos(after[0])[2] - pos(before[0])[2] > 3 and abs(pos(after[1])[2] - pos(before[1])[2]) < 0.5,
          f"{before[0]['position']}->{after[0]['position']} / {before[1]['position']}->{after[1]['position']}")
    ok("pad button start 100")
    wait(0.8)
    paused = ok("paused")
    check("the controller's pause button opens the menu for player 1", paused["paused"] and paused["owner"] == 1, str(paused))
    ok("key Escape 100")
    wait(0.8)
    check("the keyboard can't close player 1's menu", ok("paused")["paused"])
    ok("pad button start 100")
    wait(0.8)
    ok("key Escape 100")
    wait(0.8)
    paused = ok("paused")
    check("Escape opens the menu for player 2 (the keyboard player)", paused["paused"] and paused["owner"] == 2, str(paused))
    ok("key Escape 100")
    wait(0.8)
    ok("controls 1")
    c = ok("controls")
    check("back: player 1 has the keyboard", c["keyboardPlayer"] == 1 and c["players"][1]["devices"] == [c["pad"]], str(c))


def pvp():
    ok("pvpoption pvp false")
    face_off()
    fire(1, 1)
    check("PvP off: player 1's revolver doesn't hurt player 2", hp() == [100, 100], str(hp()))
    ok("pvpoption pvp true")
    face_off()
    fire(1, 1)
    check("PvP on: player 1's revolver hurts player 2", hp()[1] < 100 and hp()[0] == 100, str(hp()))
    face_off()
    fire(2, 1)
    check("player 2's revolver (controller) hurts player 1", hp()[0] < 100 and hp()[1] == 100, str(hp()))
    for slot, variation, name in ((2, 1, "shotgun"), (3, 1, "nailgun"), (4, 1, "railcannon"), (5, 0, "rocket launcher")):
        face_off()
        fire(1, slot, variation, hold=400)
        check(f"player 1's {name} hurts player 2", hp()[1] < 100, str(hp()))
    face_off(2.2)
    ok("aimat 1")
    ok("key F 100")
    wait(1.0)
    check("player 1's punch hurts player 2", hp()[1] < 100, str(hp()))
    face_off()
    taken = ok("pvp")["taken"][1]
    ok("pvpcoin 1 2")
    wait(0.3)
    ok("pvpcoin shoot")
    wait(1.0)
    state = ok("pvp")
    check("a coin bounces player 1's shot at player 2", state["taken"][1] > taken and state["lastCoin"] == "shot player 2", f"{state['lastCoin']} {state['taken']}")
    ok("pvpoption coins false")
    face_off()
    ok("pvpcoin 1 2")
    wait(0.3)
    ok("pvpcoin shoot")
    wait(1.0)
    check("with coins at players off, the coin leaves player 2 alone", hp()[1] == 100, str(hp()))
    ok("pvpoption coins true")
    # Enemies still hurt players and players still hurt enemies with PvP on (the hit-boxes aren't in the way).
    face_off()
    ok("explode 1 enemy 30")
    wait(0.5)
    check("an enemy's explosion still hurts a player with PvP on", hp()[0] < 100, str(hp()))
    ok("spawnenemy 1 8 Filth")
    wait(1.5)
    enemies = ok("enemies")
    ok("hitenemy 1 100")
    wait(1.0)
    after = ok("enemies")
    check("player 1 still kills enemies with PvP on", len(enemies) > 0 and len(after) < len(enemies), f"{len(enemies)} -> {len(after)}")
    ok("pvpoption pvp false")


def bossroom():
    trigger = "4 - Heart Chamber/4 Stuff(Clone)/Cube"
    ok("setactive \"4 - Heart Chamber\" true")
    wait(1.0)
    ok(f'gotopath 1 "{trigger}"')
    wait(2.0)
    gate = ok("gate")
    pending = gate["pending"][0] if gate["pending"] else {}
    check("Gabriel's room (3-2) waits for player 2", pending.get("trigger") == trigger and pending.get("Pending"), str(pending))
    check("its back wall stays off and its door open", pending.get("walls") == ["Backwall"] and any("open" in d for d in pending.get("doors", [])), str(pending.get("doors")))
    ok(f'gotopath 2 "{trigger}"')
    wait(2.0)
    gate = ok("gate")
    known = [k for k in gate["known"] if k["trigger"] == trigger]
    check("player 2 walks in: the fight starts and the door closes", not gate["pending"] and known and known[0]["Released"]
          and any("closed" in d for d in known[0]["doors"]), str(known))


def cybergrind():
    ok("cybergrind start")
    wait(4.0)
    state = ok("cybergrind")
    check("the Cyber Grind starts its waves split", state["splitWaves"] >= 1, str(state))
    ok("hurt 1 200")
    wait(1.5)
    state = ok("cybergrind")
    check("player 1 dies: down, the run goes on", state["down"] == 1 and not state["over"] and state["gameOvers"] == 0, str(state))
    ok("downtimer 0.5")
    wait(1.5)
    check("time runs out: back at the next wave", ok("cybergrind")["waitingForWave"])
    wave = ok("cybergrind")["wave"]
    ok("killenemies")
    wait(4.0)
    state = ok("cybergrind")
    check("the next wave brings player 1 back at full health", state["wave"] == wave + 1 and state["down"] == 0
          and state["players"][0]["hp"] == 100 and not state["players"][0]["dead"], str(state))
    ok("hurt 2 200")
    wait(1.0)
    ok("hurt 1 200")
    wait(3.0)
    state = ok("cybergrind")
    check("both down: the run is over, results on the whole screen", state["over"] and state["gameOvers"] == 1 and state["view"] == "LevelEnd", str(state))


def sandbox():
    state = ok("sandbox2")
    check("player 2 has their own spawner arms", state["player2Arms"] and len(state["players"][1]["slot6"]) == 4, str(state["players"][1]))
    ok("weapon 2 6 0")
    wait(1.5)
    ok("spawnmenu 2")
    wait(0.5)
    state = ok("sandbox2")
    check("player 2 opens the spawn menu: it's theirs, their controller moves through it", state["menuOpen"] and state["menuOwner"] == 2
          and len(state["uiDevices"]) == 1, str(state))
    check("both players are stopped while it's open", state["frozen"] and not any(p["camera"] or p["gunEnabled"] for p in state["players"]), str(state["players"]))
    first = state["players"][0]["current"]
    ok("spawnmenu pick 14")
    wait(0.8)
    state = ok("sandbox2")
    check("what player 2 picks goes to player 2's arm", state["players"][1]["current"].endswith("Prop") and state["players"][0]["current"] == first, str(state["players"]))
    check("the menu closes and both can move again", not state["menuOpen"] and not state["frozen"] and all(p["camera"] and p["gunEnabled"] for p in state["players"]), str(state))
    check("the menus' controls go back to the keyboard and mouse", "Keyboard" in state["uiDevices"], str(state["uiDevices"]))


def main():
    parts = sys.argv[1:] or list(LOG_PARTS)
    if {"options", "controls", "pvp"} & set(parts):
        check("Level 1-1 loads split", load("Level 1-1"))
        track_leaks()
        for part in ("options", "controls", "pvp"):
            if part in parts:
                globals()[part]()
    if "bossroom" in parts:
        check("Level 3-2 loads split", load("Level 3-2"))
        bossroom()
    if "cybergrind" in parts:
        check("the Cyber Grind loads split", load("Endless"))
        cybergrind()
    if "sandbox" in parts:
        check("the Sandbox loads split", load("uk_construct"))
        sandbox()
    ok("pvpoption pvp false")
    ok("pvpoption coins true")
    ok("controls 1")
    return report()


if __name__ == "__main__":
    raise SystemExit(main())
