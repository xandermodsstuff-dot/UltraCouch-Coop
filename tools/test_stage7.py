"""Stage 7 check: a player goes down instead of dying, blood revives them, both down restarts with both alive.

Same setup as test_stage2.py (TestBridge on, `pad add` before loading a split level). The test loads Level 1-1
itself, several times.

    python tools/test_stage7.py
"""
import ast
import sys

from splittest import check, ok, report, track_leaks, wait

START = (0.0, 0.5, 253.0)


def fresh_level():
    # A load sent while the game is still starting a scene can be ignored; send it again until the level is up.
    for attempt in range(40):
        if attempt % 15 == 0:
            ok('load "Level 1-1"')
        wait(1.0)
        try:
            state = ok("state")
        except (RuntimeError, OSError):
            continue
        if attempt > 2 and state["split"] and all(p["activated"] for p in state["players"]):
            break
    else:
        raise RuntimeError("Level 1-1 didn't load in split-screen")
    wait(1.0)
    place(1, 0.0)
    place(2, 3.0)
    wait(0.5)


def place(player, x, z=START[2], yaw=0):
    ok(f"tp {player} {x} {START[1]} {z} {yaw}")


def death():
    return ok("death")


def players():
    return {p["player"]: p for p in death()["players"]}


def distance(a, b):
    pa, pb = ast.literal_eval(a), ast.literal_eval(b)
    return sum((x - y) ** 2 for x, y in zip(pa, pb)) ** 0.5


def down_and_revive():
    """Player 2 goes down; player 1 plays on; blood fills the meter; at 200 player 2 gets up beside player 1."""
    ok("hurt 2 999")
    wait(1.0)
    d = death()
    p = {x["player"]: x for x in d["players"]}
    check("player 2 at 0 health goes down: no death screen, no slowdown",
          p[2]["dead"] and not p[1]["dead"] and d["down"] == 2 and not d["deathScreen"] and d["timeScale"] == 1 and d["controlPitch"],
          str({k: d[k] for k in ("down", "deathScreen", "timeScale", "controlPitch")}))
    check("player 2's half shows player 1's picture; player 1's shows their own", p[2]["shows"] == 1 and p[1]["shows"] == 1, str([p[1]["shows"], p[2]["shows"]]))
    hud = d["hud"]
    check("the revive meter shows on both halves, DOWN only on player 2's",
          hud[0]["visible"] and hud[1]["visible"] and hud[1]["down"] and not hud[0]["down"]
          and "REVIVE PLAYER 2" in hud[0]["label"] and "WAITING FOR PLAYER 1" in hud[1]["label"], str(hud))

    before = ok("state")["players"][0]["position"]
    ok("key W 600")
    wait(0.8)
    after = ok("state")["players"][0]["position"]
    check("player 1 can still move", distance(before, after) > 0.5, f"{before} -> {after}")
    ok("click left 100")
    wait(0.5)
    check("player 1's fire doesn't restart while player 1 is alive", death()["down"] == 2)

    # An enemy near the downed player 2 (and far enough from player 1 that its blood can't reach them).
    ok("spawnat Idol 8 0 262")
    wait(2.0)
    idol = [e for e in ok("enemies") if e["type"] == "Idol"]
    ok("killenemies")
    check("enemies go after player 1, not the downed player 2", idol and idol[0]["target"] == 1, str(idol[:1]))
    wait(1.5)

    place(1, -10.0)
    wait(1.0)
    m0 = death()["meter"]
    ok("blood 2 50")
    wait(1.0)
    check("blood landing on the downed player 2 doesn't count", death()["meter"] == m0, f"{m0} -> {death()['meter']}")
    hp1 = players()[1]["hp"]
    ok("blood 1 50")
    wait(0.8)
    d = death()
    check("blood player 1 collects at full health fills the meter by its amount", hp1 == 100 and d["meter"] == m0 + 50, f"hp {hp1}, meter {m0} -> {d['meter']}")
    check("and the bar shows it", abs(d["hud"][0]["fill"] - d["meter"] / 200) < 0.01, str(d["hud"][0]["fill"]))
    rest = 190 - d["meter"]
    ok(f"blood 1 {int(rest)}")
    wait(0.8)
    check("the meter keeps counting up to 200", death()["meter"] == 190 and death()["down"] == 2, str(death()["meter"]))
    ok("blood 1 20")
    wait(1.0)
    d = death()
    p = {x["player"]: x for x in d["players"]}
    check("at 200, player 2 gets up at full health", not p[2]["dead"] and p[2]["hp"] >= 100 and d["down"] == 0 and d["revives"] == 1, str(p[2]))
    check("next to player 1 (about 2 m)", distance(p[1]["position"], p[2]["position"]) < 3.5, f"{p[1]['position']} / {p[2]['position']}")
    check("with their own view back and the meter gone", p[2]["shows"] == 2 and not d["hud"][0]["visible"] and not d["hud"][1]["visible"])
    before = ok("state")["players"][1]["position"]
    ok("pad stick left 0 1 600")
    wait(0.8)
    state = ok("state")["players"][1]
    check("and can move and hold a gun again", distance(before, state["position"]) > 0.5 and state["weapon"], f"{before} -> {state['position']}, {state['weapon']}")


def real_blood():
    """Shooting an enemy up close sprays blood that fills the meter."""
    place(1, 0.0)
    place(2, -3.0, START[2] - 3)
    # A shotgun: which variation of slot 2 is one depends on the player's loadout (a Jackhammer knocks the enemy
    # away before it bursts).
    for variation in range(3):
        if (ok(f"weapon 1 2 {variation}") or "").startswith("Shotgun"):
            break
    wait(1.0)
    ok("hurt 2 999")
    wait(1.0)
    # Blood sprays where it likes; keep shooting enemies up close until some lands on player 1. A lot of it can
    # finish the revive (which empties the meter), so that counts too.
    revives0 = death()["revives"]
    meter = 0
    for _ in range(3):
        # Up close: a one-shot kill 2.5 m away leaves its blood just out of reach (and slot 2's first variation
        # depends on the player's own loadout: a Jackhammer kills differently from a shotgun).
        ok("spawnenemy 1 1.0 Filth")
        wait(0.3)
        for _ in range(5):
            ok("click left 100")
            wait(0.5)
        d = death()
        meter = d["meter"] if d["revives"] == revives0 else 200
        ok("killenemies")
        if meter > 0:
            break
    check("player 1 shooting an enemy up close fills the meter with its blood", meter > 0, str(meter))
    ok("revive 2")
    wait(0.5)


def player1_down():
    """Player 1 down: the level's shared code follows player 2; then both down: the death screen and restart."""
    place(1, 0.0)
    place(2, 3.0)
    wait(0.5)
    ok("hurt 1 999")
    wait(1.0)
    d = death()
    p = {x["player"]: x for x in d["players"]}
    check("player 1 goes down; their half shows player 2's picture", d["down"] == 1 and p[1]["shows"] == 2 and not d["deathScreen"], str(d["down"]))
    check("shared code (the level's scripts) acts for player 2 meanwhile", d["baseline"] == 2, str(d["baseline"]))
    ok("hurt 2 999")
    wait(2.5)
    d = death()
    check("both down: the game's death screen, no meter", d["bothDown"] and d["deathScreen"] and not d["hud"][0]["visible"], str({k: d[k] for k in ("bothDown", "deathScreen")}))
    ok("pad trigger right 1 150")
    for _ in range(25):
        wait(1.0)
        try:
            d = death()
        except (RuntimeError, OSError):
            continue
        if not d["bothDown"]:
            break
    wait(2.0)
    d = death()
    check("player 2's fire restarts (no checkpoint yet: the level from the start), both alive",
          not any(p["dead"] for p in d["players"]) and not d["deathScreen"], str([(p["player"], p["dead"]) for p in d["players"]]))


def death_zone():
    """An instant-kill zone (pit, saw) kills whoever touches it."""
    place(1, 0.0)
    place(2, 4.0)
    wait(1.0)
    ok("deathzone 2")
    wait(1.0)
    d = death()
    check("a death zone under player 2 puts player 2 down, without the death screen", d["down"] == 2 and not d["deathScreen"], str(d["down"]))
    place(1, 4.0)
    wait(1.5)
    d = death()
    ok("deathzone off")
    check("the same zone then kills player 1 when they walk in (it used to only ever hit player 2)", d["bothDown"], str([(p["player"], p["dead"]) for p in d["players"]]))


def checkpoint():
    """Both down after a checkpoint: restart there, player 2 beside player 1, both at full health."""
    ok("doorpass 1 LargeDoor")
    wait(1.5)
    ok("goto 1 CheckPoint 0")
    wait(2.0)
    check("player 1 takes 1-1's first checkpoint", ok("single StatsManager currentCheckPoint") not in (None, "null"))
    ok("tp 2 46 2 395 0")
    wait(0.5)
    ok("hurt 2 999")
    wait(0.5)
    ok("hurt 1 999")
    wait(2.5)
    ok("click left 100")
    wait(3.0)
    d = death()
    p = {x["player"]: x for x in d["players"]}
    check("player 1's fire restarts at the checkpoint with both up at full health",
          not p[1]["dead"] and not p[2]["dead"] and p[1]["hp"] >= 100 and p[2]["hp"] >= 100 and not d["deathScreen"], str(p))
    check("player 2 beside player 1 there", 1.0 < distance(p[1]["position"], p[2]["position"]) < 3.5, f"{p[1]['position']} / {p[2]['position']}")

    # The pause menu's "checkpoint" with only player 2 down.
    ok("hurt 2 999")
    wait(1.0)
    ok("restart")
    wait(2.0)
    d = death()
    p = {x["player"]: x for x in d["players"]}
    check("a checkpoint restart with only player 2 down brings player 2 back too", not p[2]["dead"] and d["down"] == 0 and p[2]["shows"] == 2, str(p[2]))


def main():
    fresh_level()
    track_leaks()
    down_and_revive()
    real_blood()
    player1_down()
    fresh_level()
    death_zone()
    fresh_level()
    checkpoint()
    return report()


if __name__ == "__main__":
    sys.exit(main())
