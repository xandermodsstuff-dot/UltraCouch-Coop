"""Stage 5 check: per-player settings (FOV, sensitivity, controls, assists) and the shared pause.

Same setup as test_stage2.py (TestBridge on, `pad add` before loading a split level, e.g. Level 1-1).
It changes player 1's and player 2's settings files; back up BepInEx\\config\\UltrakillSplitscreen first and put
them back afterwards (the agent does this).

    python tools/test_stage5.py
"""
import hashlib
import sys

from splittest import check, get, ok, players, report, turned, wait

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
    prefs_before = (file_hash("Prefs.json"), file_hash("LocalPrefs.json"), file_hash("Binds.json"))
    fov0 = ok("pref float fieldOfView")

    # Pause: either player, both frozen, owner-only close.
    state = pause_by(2)
    check("player 2's Start pauses both players", not state["p1Moving"] and not state["p2Moving"] and not state["p1Camera"] and not state["p2Camera"], str(state))
    check("the menus say it's player 2's", "PLAYER 2" in (state["pauseTitle"] or "") and "PLAYER 2" in (state["optionsTitle"] or ""), f"{state['pauseTitle']} / {state['optionsTitle']}")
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

    prefs_after = (file_hash("Prefs.json"), file_hash("LocalPrefs.json"), file_hash("Binds.json"))
    check("the game's own settings and key binds files weren't changed", prefs_before == prefs_after, f"{prefs_before} -> {prefs_after}")
    return report()


if __name__ == "__main__":
    sys.exit(main())
