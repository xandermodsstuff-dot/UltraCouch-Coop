"""Stage 4 check: separate HUD, health, stamina and style meter for each player.

Same setup as test_stage2.py (TestBridge on, `pad add` before loading a split level, e.g. Level 1-1).

    python tools/test_stage4.py
"""
import sys

from splittest import check, get, ok, players, report, track_leaks, wait


def hurt_flash():
    fx = ok("screenfx")
    return [float(p["colors"]["_HurtScreenColor"].split(",")[3].strip(" )")) for p in fx]


def meters():
    return float(get(1, "StyleHUD", "currentMeter")), float(get(2, "StyleHUD", "currentMeter"))


def main():
    track_leaks()
    # Each player's flat HUD pieces are their own, on their own half.
    for field, label in [("NewMovement hurtScreen", "hurt screen"), ("CameraController parryFlash", "parry flash"),
                         ("UnderwaterController overlay", "underwater tint"), ("CameraFrustumTargeter crosshair", "crosshair")]:
        a, b = get(1, *field.split()), get(2, *field.split())
        check(f"each player has their own {label}", a.startswith("Player 1 Overlay/") and b.startswith("Player 2 Overlay/"), f"{a} | {b}")

    # Damage and the hurt flash.
    wait(1.5)
    hp0 = [p["hp"] for p in players()]
    ok("hurt 2 25")
    wait(0.05)
    hp1 = [p["hp"] for p in players()]
    flash = hurt_flash()
    check("hurting player 2 lowers only player 2's health", hp1[1] == hp0[1] - 25 and hp1[0] == hp0[0], f"{hp0} -> {hp1}")
    check("hurting player 2 flashes only player 2's half", flash[1] > 0.1 and flash[0] < 0.01, f"flash {flash}")
    wait(2.0)
    ok("hurt 1 25")
    wait(0.05)
    hp2 = [p["hp"] for p in players()]
    flash = hurt_flash()
    check("hurting player 1 lowers only player 1's health", hp2[0] == hp1[0] - 25 and hp2[1] == hp1[1], f"{hp1} -> {hp2}")
    check("hurting player 1 flashes only player 1's half", flash[0] > 0.1 and flash[1] < 0.01, f"flash {flash}")
    wait(1.5)

    # Healing.
    ok("heal 2 10")
    wait(0.1)
    hp3 = [p["hp"] for p in players()]
    check("healing player 2 heals only player 2", hp3[1] > hp2[1] and hp3[0] == hp2[0], f"{hp2} -> {hp3}")

    # Stamina.
    wait(2.5)
    s0 = [p["stamina"] for p in players()]
    ok("pad button LeftStick 100")
    wait(0.4)
    s1 = [p["stamina"] for p in players()]
    check("player 2's dash uses only player 2's stamina", s1[1] < s0[1] and s1[0] >= s0[0], f"{s0} -> {s1}")

    # Style: real shots at an enemy.
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 1.5 0.5 253 0")
    ok("weapon 1 1 0")
    ok("weapon 2 1 0")
    wait(1.5)
    ok("spawnenemy 2 7 Stray")
    wait(1.0)
    m0 = meters()
    kills0 = int(ok("single StatsManager kills"))
    for _ in range(4):
        ok("pad trigger right 1 100")
        wait(0.6)
    m1 = meters()
    check("player 2's hits fill only player 2's style meter", m1[1] > m0[1] + 20 and m1[0] <= m0[0] + 0.5, f"{m0} -> {m1}")
    check("the kill counts in the shared level total", int(ok("single StatsManager kills")) > kills0)
    wait(1.0)
    ok("spawnenemy 1 7 Stray")
    wait(1.0)
    m2 = meters()
    for _ in range(4):
        ok("click left 100")
        wait(0.6)
    m3 = meters()
    check("player 1's hits fill only player 1's style meter", m3[0] > m2[0] + 20 and m3[1] <= m2[1] + 0.5, f"{m2} -> {m3}")

    # Level end hides both HUDs and shows both again.
    hidden = ok("hidehud true")
    check("the level-end hide hides both players' crosshair and gun panel",
          hidden and not hidden["p1Crosshair"] and not hidden["p2Crosshair"] and not hidden["p1Guns"] and not hidden["p2Guns"], str(hidden))
    shown = ok("hidehud false")
    check("and shows both again", shown and shown["p1Crosshair"] and shown["p2Crosshair"] and shown["p1Guns"] and shown["p2Guns"], str(shown))
    ok("weapon 1 1")
    ok("weapon 2 1")

    return report()


if __name__ == "__main__":
    sys.exit(main())
