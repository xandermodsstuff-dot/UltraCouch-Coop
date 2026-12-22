"""Check of the two bugs players reported on 0.1.0: holding a ground slam bounced the player who slammed, and a
dual-wield power-up went to whoever it had appeared for instead of whoever picked it up.

Same setup as test_stage2.py (TestBridge and SplitWithoutController on). The test adds the virtual controller and loads
the Sandbox itself (open ground).

    python tools/test_slam_pickups.py
"""
import sys

from splittest import check, get, ok, players, pos, report, track_leaks, wait
from test_stage9_levels import load


def powerups():
    return {p["player"]: p["dualWields"] for p in ok("powerups")}


def slam(player, press):
    """A held slam from a height: how far each player is thrown up after the landing, and the health it costs."""
    ground = pos(players()[player - 1])
    partner = pos(players()[2 - player])
    before = players()[player - 1]["hp"]
    ok(f"tp {player} {ground[0]} {ground[1] + 45} {ground[2]}")
    wait(0.9)
    press()
    falling = False
    for _ in range(20):
        falling = falling or get(player, "GroundCheck", "heavyFall") in (True, "True")
        if pos(players()[player - 1])[1] < ground[1] + 0.6:
            break
        wait(0.03)
    top = partner_top = 0.0
    for _ in range(35):
        now = players()
        top = max(top, pos(now[player - 1])[1] - ground[1])
        partner_top = max(partner_top, pos(now[2 - player])[1] - partner[1])
        wait(0.03)
    return falling, top, partner_top, before - players()[player - 1]["hp"]


def main():
    check("the Sandbox loads split", load("uk_construct"))
    track_leaks()
    # Where the players start: open ground, partly sloped. Player 2 goes where it's level with player 1.
    wait(1.5)
    x, y, z = pos(players()[0])
    level = False
    for dx, dz in ((8, 0), (-8, 0), (0, 8), (0, -8), (12, 0), (-12, 0), (0, 12)):
        ok(f"tp 2 {x + dx} {y + 1} {z + dz}")
        wait(1.0)
        spot = pos(players()[1])
        level = abs(spot[1] - y) < 0.2 and abs(spot[0] - x - dx) + abs(spot[2] - z - dz) < 0.3
        if level:
            break
    check("both players stand on level ground, a few metres apart", level, f"{(x, y, z)} {spot}")
    for player, press in ((1, lambda: ok("key LeftCtrl 2500")), (2, lambda: ok("pad button East 2500"))):
        falling, top, partner_top, lost = slam(player, press)
        check(f"player {player} slams", falling)
        check(f"player {player} holding the slam stays on the ground", falling and top < 1.5, f"thrown up {top:.1f} m")
        check(f"player {3 - player}, close by, isn't thrown up either", falling and partner_top < 1.5, f"thrown up {partner_top:.1f} m")
        check(f"player {player}'s own shockwave doesn't hurt them", lost <= 0, f"lost {lost} hp")
        wait(1.5)

    for maker in (1, 2):
        for taker in (1, 2):
            before = powerups()
            ok(f"powerup {taker} {maker}")
            wait(0.6)
            after = powerups()
            check(f"a power-up that appeared for player {maker}, picked up by player {taker}, is player {taker}'s",
                  after[taker] == before[taker] + 1 and after[3 - taker] == before[3 - taker], f"{before} -> {after}")
    return report()


if __name__ == "__main__":
    sys.exit(main())
