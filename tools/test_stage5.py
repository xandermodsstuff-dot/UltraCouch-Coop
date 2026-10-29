"""Stage 5 check: per-player settings (FOV, sensitivity, controls, assists) and the shared pause.

Same setup as test_stage2.py (TestBridge on, `pad add` before loading a split level, e.g. Level 1-1).
It changes player 1's and player 2's settings files; back up BepInEx\\config\\UltrakillSplitscreen first and put
them back afterwards (the agent does this).

    python tools/test_stage5.py
"""
import hashlib
import sys

from splittest import check, get, ok, players, report, track_leaks, turned, wait

PREFS = r"D:\SteamLibrary\steamapps\common\ULTRAKILL\Preferences"


def file_hash(name):
    with open(f"{PREFS}\\{name}", "rb") as f:
        return hashlib.sha1(f.read()).hexdigest()


def pause_by(player):
    ok("pad button Start 100" if player == 2 else "key Escape 100")
    wait(0.7)
    state = ok("paused")
    if not state["paused"] or state["owner"] != player:
        raise RuntimeError(f"pause by player {player} failed: {state}")
    return state


def unpause_by(player):
    ok("pad button Start 100" if player == 2 else "key Escape 100")
    wait(0.7)
    if ok("paused")["paused"]:
        raise RuntimeError("still paused")


def stick_turn():
    before = players()[1]["yaw"]
    ok("pad stick right 1 0 250")
    wait(0.6)
    after = players()[1]["yaw"]
    d = abs(after - before) % 360
    return min(d, 360 - d)


def main():
    track_leaks()
    prefs_before = (file_hash("Prefs.json"), file_hash("LocalPrefs.json"), file_hash("Binds.json"))
    fov0 = ok("pref float fieldOfView")

    # Pause: either player, both frozen, owner-only close.
    state = pause_by(2)
    check("player 2's Start pauses both players", not state["p1Moving"] and not state["p2Moving"] and not state["p1Camera"] and not state["p2Camera"], str(state))
    # The options menu's own title is gone when Plugin Configurator is installed (it rebuilds that menu).
    check("the menus say it's player 2's", "PLAYER 2" in (state["pauseTitle"] or "") and (state["optionsTitle"] is None or "PLAYER 2" in state["optionsTitle"]), f"{state['pauseTitle']} / {state['optionsTitle']}")
    module = ok("uimodule")
    check("only player 2's controller moves through player 2's menu", "SplitscreenTestPad" in module["move"] and "Keyboard" not in module["move"], module["move"][:90])
    ok("key Escape 100")
    wait(0.6)
    check("player 1 can't close player 2's menu", ok("paused")["paused"])

    # FOV: player 2's menu changes player 2's only.
    ok("menuset float fieldOfView 80")
    wait(0.2)
    fov = ok("pref float fieldOfView")
    check("player 2's FOV setting changes only player 2's", fov[1] == 80 and fov[0] == fov0[0], f"{fov0} -> {fov}")
    cams = (float(get(1, "CameraController", "defaultFov")), float(get(2, "CameraController", "defaultFov")))
    check("player 2's camera uses the new FOV, player 1's doesn't", abs(cams[1] - 80) < 0.1 and abs(cams[0] - fov0[0]) < 0.1, str(cams))
    check("player 2's settings page shows player 2's FOV", abs(float(ok("menuvalue fieldOfView")) - 80) < 0.1, str(ok("menuvalue fieldOfView")))

    # Controls page: player 2 sees their controller layout.
    ok("controlsrows open")
    wait(0.3)
    rows = ok("controlsrows read")
    check("player 2's controls page shows the controller layout", any(w in r.upper() for r in rows for w in ("STICK", "| LS", "| RT", "| LT", "| B |", "| A |")), str(rows[:3]))

    # Assists: player 2 takes half damage, player 1 doesn't.
    ok("menuset bool majorAssist true")
    ok("menuset float damageTaken 0.5")
    wait(0.2)
    check("player 2's assist settings are only player 2's",
          get(2, "AssistController", "damageTaken") == "0.5" and get(1, "AssistController", "damageTaken") != "0.5",
          f"p1 {get(1, 'AssistController', 'damageTaken')}, p2 {get(2, 'AssistController', 'damageTaken')}")

    # Sensitivity: lower player 2's stick sensitivity.
    unpause_by(2)
    state = ok("paused")
    check("player 2's Start closes their menu and both players move again", state["p1Moving"] and state["p2Moving"] and state["baseline"] == 1, str(state))
    sens0 = ok("pref float mouseSensitivity local")
    pause_by(2)
    ok("menuset float mouseSensitivity 30 local")
    unpause_by(2)
    turn_before = stick_turn()
    pause_by(2)
    ok("menuset float mouseSensitivity 10 local")
    unpause_by(2)
    turn_after = stick_turn()
    sens1 = ok("pref float mouseSensitivity local")
    check("player 2's lower stick sensitivity turns player 2 slower", turn_after < turn_before * 0.6, f"{turn_before:.1f} -> {turn_after:.1f} degrees")
    check("player 1's mouse sensitivity is unchanged", sens1[0] == sens0[0], f"{sens0} -> {sens1}")

    # Damage with the assist.
    hp0 = [p["hp"] for p in players()]
    ok("hurt 2 20")
    wait(2.0)
    ok("hurt 1 20")
    wait(0.2)
    hp1 = [p["hp"] for p in players()]
    check("player 2 takes half damage (their assist), player 1 full", hp0[1] - hp1[1] == 10 and hp0[0] - hp1[0] == 20, f"{hp0} -> {hp1}")

    # World-wide assists stay the same for both.
    check("game speed and boss difficulty stay shared",
          get(1, "AssistController", "gameSpeed") == get(2, "AssistController", "gameSpeed")
          and get(1, "AssistController", "difficultyOverride") == get(2, "AssistController", "difficultyOverride"))

    # Player 1's own menu edits player 1.
    pause_by(1)
    ok("controlsrows open")
    wait(0.3)
    rows = ok("controlsrows read")
    check("player 1's controls page shows keyboard and mouse", any(w in r.upper() for r in rows for w in ("SHIFT", "W/A/S/D", "CONTROL", "SPACE")), str(rows[:3]))
    check("player 1's settings page shows player 1's FOV", abs(float(ok("menuvalue fieldOfView")) - fov0[0]) < 0.1, str(ok("menuvalue fieldOfView")))
    ok("menuset float fieldOfView 115")
    wait(0.2)
    fov = ok("pref float fieldOfView")
    check("player 1's FOV setting changes only player 1's", fov[0] == 115 and fov[1] == 80, str(fov))
    unpause_by(1)

    # Player 2's controller layout is saved in their own file.
    bound = ok("rebind2 Jump <Gamepad>/buttonNorth")
    check("player 2's controller layout can change", any("buttonNorth" in b for b in bound), str(bound))
    ok("rebind2 reset")

    # Put back what this test changed.
    pause_by(2)
    ok("menuset bool majorAssist false")
    ok("menuset float damageTaken 1")
    ok(f"menuset float mouseSensitivity {sens0[1]} local")
    ok(f"menuset float fieldOfView {fov0[1]}")
    unpause_by(2)
    pause_by(1)
    ok(f"menuset float fieldOfView {fov0[0]}")
    unpause_by(1)

    auto_aim()
    shop_zones()
    gun_lights()

    prefs_after = (file_hash("Prefs.json"), file_hash("LocalPrefs.json"), file_hash("Binds.json"))
    check("the game's own settings and key binds files weren't changed", prefs_before == prefs_after, f"{prefs_before} -> {prefs_after}")

    rooms()
    return report()


def set_auto_aim(player, on):
    pause_by(player)
    ok(f"menuset bool autoAim {str(on).lower()}")
    unpause_by(player)


def auto_aim():
    """Bug 1: auto-aim on in one player's settings turned it on for both (the game keeps it in one static)."""
    before = ok("pref bool autoAim")
    # At strength 0 the game never picks a target (the user's own player 1 setting is 0): 0.15 while testing.
    strength = ok("pref float autoAimAmount")
    for player in (1, 2):
        pause_by(player)
        ok("menuset float autoAimAmount 0.15")
        unpause_by(player)
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 1.5 0.5 253 0")
    for p1, p2 in ((False, True), (True, False)):
        set_auto_aim(1, p1)
        set_auto_aim(2, p2)
        wait(0.3)
        live = [get(1, "CameraFrustumTargeter", "isEnabled"), get(2, "CameraFrustumTargeter", "isEnabled")]
        check(f"auto-aim {'on' if p1 else 'off'} for player 1 and {'on' if p2 else 'off'} for player 2 stays that way",
              live == [str(p1), str(p2)], str(live))
    # With an enemy in front of each, only the player with auto-aim on gets a target.
    ok("spawnenemy 1 8 Filth")
    ok("spawnenemy 2 8 Filth")
    wait(1.0)
    targets = [get(1, "CameraFrustumTargeter", "CurrentTarget"), get(2, "CameraFrustumTargeter", "CurrentTarget")]
    check("only the player with auto-aim on aims at something", targets[0] not in (None, "null") and targets[1] in (None, "null"), str(targets))
    ok("killenemies")
    ok("heal 1 200")
    ok("heal 2 200")
    set_auto_aim(1, before[0])
    set_auto_aim(2, before[1])
    for player in (1, 2):
        pause_by(player)
        ok(f"menuset float autoAimAmount {strength[player - 1]}")
        unpause_by(player)


def arms():
    return {a["player"]: a for a in ok("arms")}


def gun_up(a):
    return a["gunActivated"] and a["gunShown"] and not a["shopping"]


def shop_zones():
    """Bug 2: the shop remembered the first player's gun, so player 1 shopping lowered and locked player 2's."""
    out1, out2 = "tp 1 0 0.5 253 0", "tp 2 1.5 0.5 253 0"
    ok(out1)
    ok(out2)
    wait(0.8)
    ok("goto 2 ShopZone 1")
    wait(0.8)
    a = arms()
    check("player 2 at the shop lowers only player 2's gun", not gun_up(a[2]) and gun_up(a[1]), str(a))
    ok(out2)
    wait(0.8)
    ok("goto 1 ShopZone 1")
    wait(0.8)
    a = arms()
    check("then player 1 at the same shop lowers only player 1's gun", not gun_up(a[1]) and gun_up(a[2]), str(a))
    ok("goto 2 ShopZone 1")
    wait(0.8)
    ok(out1)
    wait(0.8)
    a = arms()
    check("player 1 leaving gets player 1's gun back; player 2, still there, keeps shopping", gun_up(a[1]) and not gun_up(a[2]), str(a))
    ok(out2)
    wait(0.8)
    a = arms()
    check("player 2 leaving gets player 2's gun back", gun_up(a[1]) and gun_up(a[2]), str(a))
    switched = ok("weapon 2 2")
    ok("weapon 2 1")
    check("and player 2 can switch weapons again", switched and "Revolver" not in switched, str(switched))


def gun_lights():
    """Bug 2: lights that start lighting the gun later (the sun outdoors, spawned lights) skipped player 2's gun."""
    outside = ok("sun add")
    ok("sun remove")
    check("the sun lights player 2's gun whenever it lights player 1's",
          all(l["lightsGun"] and l["lightsLayer3"] for l in outside), str(outside[:2]))
    spawned = ok("spawnlight")
    check("a spawned light that lights the gun lights player 2's gun too", spawned["lightsGun"] and spawned["lightsLayer3"], str(spawned))


def room_on(name):
    return ok(f'room "{name}"')["activeSelf"]


def rooms():
    """
    Bug 3 (and the "map disappearing" report after stage 8): a door turns rooms off for the player walking through
    it; a room goes off only once both players have left it behind (passed a door that turns it off).
    """
    ok("doorpass 1 LargeDoor")
    wait(1.5)
    check("1-1's first big door turns its rooms on", room_on("1 - First Field") and room_on("2 - Indoors"))
    ok('tproom 2 "1 - First Field"')
    wait(0.5)
    ok('doorpass 1 "LargeDoor (2)"')
    wait(1.5)
    check("player 1 at the next door leaves player 2's room on", room_on("1 - First Field"))
    check("and the room player 2 can still see through the open door", room_on("2 - Indoors"))
    ok('tproom 2 "2 - Indoors"')
    wait(1.0)
    ok('tp 2 0 0.5 253 0')
    wait(1.0)
    check("rooms don't go off just because player 2 walked away from them", room_on("2 - Indoors") and room_on("1 - First Field"))
    ok('doorpass 2 "LargeDoor (2)"')
    wait(1.0)
    check("once player 2 has gone through the same door too, the rooms behind both go off",
          not room_on("1 - First Field") and not room_on("2 - Indoors"))
    ok('tproom 1 "4 - Altar Field"')
    wait(1.5)
    door = [d for d in ok("rooms")["doors"] if d["path"] == "LargeDoor (2)"][0]
    check("a door stays open while the other player is still in its doorway", door["open"], str(door))


if __name__ == "__main__":
    sys.exit(main())
