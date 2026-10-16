"""Check of the fixes after the user's third stage 8 report: every weapon and arm pickup in the campaign reaches both
players, either player's fire button goes on from the results screen, and 4-4's sky after V2 is both players'.

Same setup as test_stage2.py (TestBridge and SplitWithoutController on). The test adds the virtual controller and loads
the levels itself. A pickup adds the weapon to the save and equips it, and finishing a level saves points, as in the
game; with the test bridge on those are kept in memory (DevSandbox), so the user's files aren't touched.

    python tools/test_stage8_fixes3.py
"""
import os
import sys

from splittest import check, ok, report, track_leaks, wait

LOG = os.path.join(os.environ["APPDATA"], r"r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen\BepInEx\LogOutput.log")

# Level -> pickups (the room copies a checkpoint keeps 10 km away are the ones without "(Clone)"; these are the live ones).
PICKUPS = {
    "Level 0-1": ["3 - Gun Room/TitleActivator/Cube"],
    "Level 0-2": ["10B - Swordsmachine Arena/10B Contents(Clone)/ShotgunPickUp"],
    "Level 0-3": ["6 - Path 1 - Boss Arena/Boss Arena Contents/ShotgunPickUp"],
    "Level 1-1": ["9 - Castle Hall/9 Nonstuff/Weapon Pickup"],
    "Level 1-2": ["1 - First Room/Weapon Pickup"],
    "Level 1-4": ["V2 - Arena/V2 Stuff(Clone)/EscapeTarget/RedArmPickup", "3DLS - Revolver Altar/RevolverAltar/RevolverPickup"],
    "Level 2-2": ["4 - Railcannon Room/4 Stuff/Railcannon (1)"],
    "Level 4-4": ["8 - Outro/8 Stuff/V2 Target/RedArmPickup", "3 - Ground Floor/Super Secret/NailgunPickup"],
    "Level 5-3": ["7 - Rocket Launcher Hallway/7 Stuff(Clone)/Skeleton Altar/WeaponPickUp"],
    "Level 7-2": ["Casket/Cube/Hammer/Cube (1)"],
}


def load(level):
    # A load sent while the game is still starting a scene can be ignored; send it again until the level is up.
    ok("pad add")
    for attempt in range(60):
        if attempt % 20 == 0:
            ok(f'load "{level}"')
        wait(1.0)
        try:
            state = ok("state")
        except (RuntimeError, OSError):
            continue
        if attempt > 3 and state["scene"] == level and state["split"]:
            break
    else:
        raise RuntimeError(f"{level} didn't load")
    wait(2.0)


def arsenal():
    out = []
    for p in ok("loadout"):
        hook = ok(f"get {p['player']} HookArm equipped")
        out.append({"weapons": sorted(w for s in p["slots"] for w in s), "arms": p["arms"], "hook": hook})
    return out


def pickups():
    for level, paths in PICKUPS.items():
        load(level)
        for path in paths:
            before = arsenal()
            ok(f'setactive "{path}" true')
            wait(0.5)
            ok(f'gotopath 2 "{path}"')
            wait(2.5)
            after = arsenal()
            changed = after[1] != before[1]
            check(f"{level} {path.split('/')[-1]}: player 2's pickup reaches player 1 too",
                  after[0] == after[1], f"p1 {after[0]} / p2 {after[1]} (player 2 changed: {changed})")
        if level == "Level 4-4":
            # The outro switched the sky on (it was dark for player 2).
            skies = [ok(f"get {p} CameraController cam.clearFlags") for p in (1, 2)]
            check("4-4 outro: both players' cameras show the sky", skies[0] == skies[1] == "Skybox", str(skies))


def results_screen():
    """Player 2 finishes 1-1 and goes on from the results screen with their own fire button."""
    pit = "13 - End Room/13 Stuff(Clone)/FinalRoom/Pit/Cube (1)"
    load("Level 1-1")
    ok(f'setactive "{pit}" true')
    ok('setactive "13 - End Room/13 Stuff(Clone)/FinalRoom/Pit (2)/Cube (1)" true')
    wait(0.5)
    ok(f'intopit 2 "{pit}"')
    for _ in range(20):
        wait(1.0)
        panels = [x for x in ok("uifind FinalRank") if x["path"].startswith("Player/")]
        if panels and ok(f'inspect FinalRank {panels[0]["path"]}')["complete"] == "True":
            break
    ok("pad trigger right 1 150")
    wait(1.0)
    ok("pad trigger right 1 150")
    for _ in range(20):
        wait(1.0)
        if ok("ping")["scene"] == "Level 1-2":
            break
    check("results: player 2's fire button goes on to the next level", ok("ping")["scene"] == "Level 1-2", ok("ping")["scene"])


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
    load("Level 0-1")
    track_leaks()
    pickups()
    results_screen()
    errors = new_errors(log_start)
    check("no exceptions in the log during the test", not errors, "\n  ".join(errors[:5]))
    return report()


if __name__ == "__main__":
    sys.exit(main())
