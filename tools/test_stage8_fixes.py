"""Check of the changes after the user's stage 8 test: blood heals whoever touches it, the shared arsenal, the
15 second revive window with the checkpoint fallback, the enemy and boss health option and the SPLITSCREEN settings
tab (screen split, enemy and boss health, blood to revive).

Same setup as test_stage2.py (TestBridge and SplitWithoutController on). The test adds the virtual controller and
loads the main menu and Level 1-1 itself. It changes the mod's options and puts back the ones it found. It doesn't
touch the game's saves or prefs: check with `um backup diff` afterwards.

    python tools/test_stage8_fixes.py
"""
import ast
import os
import sys

from splittest import check, ok, players, report, track_leaks, wait

START = (0.0, 0.5, 253.0)
LOG = os.path.join(os.environ["APPDATA"], r"r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen\BepInEx\LogOutput.log")
CONFIG = os.path.join(os.environ["APPDATA"], r"r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen\BepInEx\config\ultrakill.splitscreen.cfg")


def load(level, split=True):
    # A load sent while the game is still starting a scene can be ignored; send it again until the level is up.
    ok("pad add")
    for attempt in range(45):
        if attempt % 15 == 0:
            ok(f'load "{level}"')
        wait(1.0)
        try:
            state = ok("state") if split else ok("ping")
        except (RuntimeError, OSError):
            continue
        if attempt > 2 and state["scene"] == level and (not split or (state["split"] and all(p["activated"] for p in state["players"]))):
            break
    else:
        raise RuntimeError(f"{level} didn't load")
    wait(1.0)


def apart():
    ok(f"tp 1 {START[0]} {START[1]} {START[2]} 0")
    ok(f"tp 2 {START[0]} {START[1]} {START[2] + 10} 180")
    wait(1.0)
    for p in (1, 2):
        ok(f"heal {p} 200")


def hp():
    return [p["hp"] for p in players()]


def distance(a, b):
    return sum((x - y) ** 2 for x, y in zip(ast.literal_eval(a), ast.literal_eval(b))) ** 0.5


def config_value(name):
    with open(CONFIG, encoding="utf-8") as f:
        for line in f:
            if line.startswith(name + " ="):
                return line.split("=", 1)[1].strip()
    return None


def options_tab_main_menu():
    load("Main Menu", split=False)
    menus = ok("optionstab")
    check("main menu: every settings menu has a SPLITSCREEN tab after SAVES",
          all(m["button"] == "SPLITSCREEN" for m in menus if "PlatformerController" not in m["path"])
          and all(m["rail"].index("Splitscreen") == m["rail"].index("Saves") + 1 for m in menus if m["button"]), str([m["path"] for m in menus]))
    links = [l for l in menus[0]["links"] if l.startswith(("Saves", "Splitscreen", "Text (8)", "HUD"))]
    check("a controller moves SAVES -> SPLITSCREEN -> HUD and back", "Saves: up Assist, down Splitscreen" in links
          and "Splitscreen: up Saves, down HUD" in links and "HUD: up Splitscreen, down Colors" in links, str(links))
    menu = ok("optionsopen")
    wait(0.5)
    menu = ok("optionsopen")
    items = {i["key"]: i for i in menu["items"]}
    check("the tab opens on its own page", menu["tabShown"] and menu["pages"] == ["Splitscreen"], str(menu["pages"]))
    check("it has the three options, showing the current values",
          items.get("splitscreen.layout", {}).get("choice") == "SIDE BY SIDE"
          and items.get("splitscreen.enemyHealth", {}).get("choice") == "NORMAL"
          and items.get("splitscreen.reviveBlood", {}).get("shown") == "200", str(items))
    ok("optionsitem splitscreen.reviveBlood 4")
    ok("optionsitem splitscreen.enemyHealth 1")
    wait(0.5)
    opts = ok("options")
    check("the slider sets the blood to revive in steps of 25 (4 -> 100), saved to the mod's config",
          opts["reviveBlood"] == 100 and config_value("ReviveBlood") == "100", f"{opts['reviveBlood']} / file {config_value('ReviveBlood')}")
    check("DOUBLE enemy and boss health saved", opts["enemyHealth"] == "Double" and config_value("EnemyHealth") == "Double")
    reset = ok("optionsreset splitscreen.reviveBlood")
    ok("optionsreset splitscreen.enemyHealth")
    wait(0.5)
    check("the reset buttons put back 200 and NORMAL", ok("options")["reviveBlood"] == 200 and ok("options")["enemyHealth"] == "Normal"
          and not reset["resetShown"], str(reset))
    ok("optionsclose")


def options_tab_in_level():
    # Player 2 pauses and changes the screen split from their own menu.
    ok("pad button start 100")
    wait(1.0)
    paused = ok("paused")
    ok("optionsopen")
    wait(0.5)
    ok("optionsopen")
    ok("optionsitem splitscreen.layout 1")
    wait(1.0)
    state = ok("state")
    check("player 2's menu has the tab and switches to top and bottom at once",
          paused["owner"] == 2 and [p["viewport"] for p in state["players"]] == ["(x:0.00, y:0.50, width:1.00, height:0.50)", "(x:0.00, y:0.00, width:1.00, height:0.50)"]
          and all(p["picture"] == state["screen"].split("x")[0] + "x" + str(int(state["screen"].split("x")[1]) // 2) for p in state["players"]),
          str([(p["viewport"], p["picture"]) for p in state["players"]]))
    ok("optionsitem splitscreen.layout 0")
    wait(1.0)
    state = ok("state")
    check("and back to side by side", state["players"][0]["viewport"] == "(x:0.00, y:0.00, width:0.50, height:1.00)" and config_value("Layout") == "SideBySide")
    title = ok("paused")["optionsTitle"]
    # No title at all when Plugin Configurator is installed (it rebuilds the options menu without it).
    check("the menu still says whose it is", title in ("--PLAYER 2 OPTIONS--", None), title)
    for _ in range(3):
        if not ok("paused")["paused"]:
            break
        ok("pad button start 100")
        wait(1.0)
    check("player 2 closes the menu", not ok("paused")["paused"])


def blood_heals_whoever_touches_it():
    check("new blood made during player 2's own action carries no player", not ok("spawnblood 2")["tagged"])
    check("new blood made during player 1's own action carries no player", not ok("spawnblood 1")["tagged"])
    apart()
    for target, owner in ((1, 2), (2, 1)):
        ok(f"hurt {target} 50")
        wait(1.5)
        before = hp()
        ok(f"taggedblood {target} 20 {owner}")
        wait(1.0)
        after = hp()
        gained = [a - b for a, b in zip(after, before)]
        check(f"blood marked as player {owner}'s still heals player {target}, who touched it", gained[target - 1] > 0 and gained[2 - target] == 0, f"hp {before} -> {after}")
    for mover in (2, 1):
        apart()
        ok(f"regroup {mover}")
        wait(1.0)
        ok(f"tp {3 - mover} {START[0]} {START[1]} {START[2] - 10} 0")
        wait(1.0)
        ok(f"hurt {mover} 40")
        wait(1.5)
        before = hp()
        ok(f"blood {mover} 20")
        wait(1.0)
        after = hp()
        check(f"player {mover} heals from blood right after regrouping", after[mover - 1] > before[mover - 1], f"hp {before} -> {after}")


def shared_arsenal():
    ok("weapon 1 2")
    ok("weapon 2 1")
    wait(0.5)
    start = ok("loadout")
    full = [len(s) for s in start[0]["slots"]]
    ok("dropslot 2 3")
    wait(0.5)
    ok("resetweapons 1")
    wait(1.0)
    a = ok("loadout")
    check("rebuilding player 1's weapons (a shop or a pickup) gives player 2 the same weapons", [len(s) for s in a[1]["slots"]] == full, str([len(s) for s in a[1]["slots"]]))
    check("player 2 still holds their revolver, drawn", a[1]["current"] and a[1]["current"].startswith("Revolver") and a[1]["currentActive"] and a[1]["activeWeapons"] == 1, f"{a[1]['current']}")
    ok("weapon 1 2")
    ok("dropslot 1 4")
    wait(0.5)
    ok("resetweapons 2")
    wait(1.0)
    b = ok("loadout")
    check("and the other way round", [len(s) for s in b[0]["slots"]] == full and b[0]["current"] and b[0]["currentActive"], str([len(s) for s in b[0]["slots"]]))
    m = b[0]["mirrored"]
    ok("resetfists 1")
    wait(1.0)
    c = ok("loadout")
    check("rebuilding one player's arms rebuilds the other's", c[1]["mirrored"] == m + 1 and c[1]["arms"] == start[1]["arms"] and c[1]["armActive"] == 1)
    ok("weapon 1 2")
    ok("weapon 2 1")


def revive_window():
    apart()
    ok("hurt 2 999")
    wait(0.5)
    d = ok("death")
    labels = [h["label"] for h in d["hud"]]
    check("a downed player has a 15 second window, shown on both halves", d["down"] == 2 and 13.5 < d["timeLeft"] <= 15 and all("SECONDS LEFT" in l for l in labels), str(labels))
    wait(2.0)
    check("the clock counts down", ok("death")["timeLeft"] < d["timeLeft"] - 1.5)
    ok("key Escape 100")
    wait(0.5)
    t0 = ok("death")["timeLeft"]
    wait(1.5)
    t1 = ok("death")["timeLeft"]
    ok("key Escape 100")
    wait(0.5)
    check("the clock stops while paused", abs(t0 - t1) < 0.05, f"{t0:.2f} -> {t1:.2f}")
    ok("blood 1 50")
    wait(1.0)
    ok("downtimer 0.3")
    wait(1.5)
    d = ok("death")
    labels = [h["label"] for h in d["hud"]]
    check("out of time: player 2 waits for the next checkpoint, the meter is emptied", d["down"] == 2 and d["waiting"] and d["meter"] == 0
          and "NEXT CHECKPOINT" in labels[0] and "NEXT CHECKPOINT" in labels[1] and not any(h["bars"] for h in d["hud"]), str(labels))
    ok("blood 1 250")
    wait(1.0)
    check("blood doesn't revive once the time is up", ok("death")["down"] == 2)
    ok("goto 1 CheckPoint 0")
    wait(1.5)
    d = ok("death")
    ps = players()
    check("player 1 taking a checkpoint brings player 2 back next to them at full health",
          d["down"] == 0 and not ps[1]["dead"] and ps[1]["hp"] >= 100 and distance(ps[0]["position"], ps[1]["position"]) < 4, f"down={d['down']} hp={ps[1]['hp']}")
    apart()
    ok("hurt 1 999")
    wait(0.5)
    ok("goto 2 CheckPoint 1")
    wait(1.5)
    check("a checkpoint taken during the window brings the downed player back too", ok("death")["down"] == 0 and not players()[0]["dead"])
    apart()
    ok("menuset float splitscreen.reviveBlood 100")
    ok("hurt 2 999")
    wait(0.5)
    check("the meter asks for the chosen blood (100)", "/ 100" in ok("death")["hud"][0]["label"])
    ok("blood 1 60")
    wait(1.0)
    check("60 of 100 isn't enough", ok("death")["down"] == 2)
    ok("blood 1 50")
    wait(1.0)
    check("100 is", ok("death")["down"] == 0)
    ok("menuset float splitscreen.reviveBlood 200")
    apart()
    ok("hurt 2 999")
    wait(0.5)
    ok("downtimer 0.1")
    wait(1.0)
    ok("hurt 1 999")
    wait(1.0)
    check("both down while one waits: the death screen", ok("death")["bothDown"])
    ok("restart")
    wait(3.0)
    d = ok("death")
    check("the restart brings both back with nothing pending", not any(p["dead"] for p in players()) and d["down"] == 0 and not d["waiting"])


def enemy_health():
    apart()
    ok("cheat ignoreplayer on")
    drops = {}
    for value, name in ((0, "NORMAL"), (1, "DOUBLE")):
        ok(f"menuset int splitscreen.enemyHealth {value}")
        for kind in ("Stray", "Swordsmachine"):
            ok("killenemies")
            wait(0.5)
            ok(f"spawnenemy 1 6 {kind}")
            wait(1.5)
            e0 = [e for e in ok("enemyhealth") if not e["dead"] and "Clone" in e["name"]]
            ok("hitenemy 1 0.5")
            wait(0.3)
            e1 = [e for e in ok("enemyhealth") if not e["dead"] and "Clone" in e["name"]]
            drops[(name, kind)] = e0[0]["health"] - e1[0]["health"] if e0 and e1 else None
    for kind in ("Stray", "Swordsmachine"):
        n, d = drops[("NORMAL", kind)], drops[("DOUBLE", kind)]
        check(f"{kind}: on DOUBLE the same hit takes half as much health", n and d and abs(d - n / 2) < 1e-3, f"{n} vs {d}")
    ok("menuset int splitscreen.enemyHealth 0")
    ok("killenemies")
    ok("cheat ignoreplayer off")


def new_errors(since):
    with open(LOG, encoding="utf-8", errors="replace") as f:
        f.seek(since)
        text = f.read()
    lines = text.splitlines()
    errors = [lines[i] + " | " + (lines[i + 2] if i + 2 < len(lines) else "") for i, line in enumerate(lines) if "Exception" in line and "Bridge command" not in line]
    # The game's own: its settings menu sets the colour palette once in the intro screen, which has no renderer.
    return [e for e in errors if "GraphicsSettings.SetColorPalette" not in e]


def put_back(found):
    layout = {"SideBySide": 0, "TopAndBottom": 1}[found["layout"]]
    health = {"Normal": 0, "Double": 1}[found["enemyHealth"]]
    ok(f"menuset int splitscreen.layout {layout}")
    ok(f"menuset int splitscreen.enemyHealth {health}")
    ok(f"menuset float splitscreen.reviveBlood {found['reviveBlood']}")


def main():
    log_start = os.path.getsize(LOG)
    load("Main Menu", split=False)
    found = ok("options")
    # The checks start from the defaults.
    put_back({"layout": "SideBySide", "enemyHealth": "Normal", "reviveBlood": 200})
    options_tab_main_menu()
    load("Level 1-1")
    track_leaks()
    options_tab_in_level()
    blood_heals_whoever_touches_it()
    shared_arsenal()
    revive_window()
    enemy_health()
    put_back(found)
    opts = ok("options")
    check("options put back as they were", (opts["layout"], opts["enemyHealth"], opts["reviveBlood"]) == (found["layout"], found["enemyHealth"], found["reviveBlood"]), str(opts))
    errors = new_errors(log_start)
    check("no exceptions in the log during the test", not errors, "\n  ".join(errors[:5]))
    return report()


if __name__ == "__main__":
    sys.exit(main())
