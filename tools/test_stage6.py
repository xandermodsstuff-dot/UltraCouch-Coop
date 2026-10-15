"""Stage 6 check: enemies target and damage either player.

Same setup as test_stage2.py (TestBridge on, `pad add` before loading a split level). The test loads Level 1-1
itself, more than once (players can't come back from death until stage 7, so it starts fresh where needed).

    python tools/test_stage6.py
"""
import os
import sys

from splittest import check, get, ok, players, report, track_leaks, wait

# Spots in 1-1's first room: the players' start, and a spot 8 m further in.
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
    place(2, 1.5)


def place(player, x, z=START[2], yaw=0):
    ok(f"tp {player} {x} {START[1]} {z} {yaw}")


def hp():
    return [p["hp"] for p in players()]


def alive():
    return [not p["dead"] for p in players()]


def heal():
    ok("heal 1 200")
    ok("heal 2 200")


def enemies():
    return ok("enemies")


def target_of(path_part):
    for e in enemies():
        if path_part in e["path"]:
            return e
    return None


def explosions():
    """Explosions: who they hurt, and the friendly-fire option."""
    place(1, 0.0)
    place(2, 1.0)
    wait(1.5)
    before = hp()
    ok("explode 1 level 10")
    wait(1.0)
    after = hp()
    check("an explosion between both players hurts both (each once)", after[0] < before[0] and after[1] < before[1], f"{before} -> {after}")
    wait(2.0)

    place(1, 0.0)
    place(2, 4.0)
    wait(1.5)
    before = hp()
    ok("explode 2 1 30")
    wait(1.0)
    after = hp()
    check("player 1's explosion doesn't hurt player 2 (friendly fire off)", after[1] == before[1], f"{before} -> {after}")
    wait(2.0)
    before = hp()
    ok("explode 1 1 20")
    wait(1.0)
    after = hp()
    check("player 1's own explosion still hurts player 1", after[0] < before[0] and after[1] == before[1], f"{before} -> {after}")
    wait(2.0)
    heal()
    ok("friendlyfire true")
    before = hp()
    ok("explode 1 2 20")
    wait(1.0)
    after = hp()
    ok("friendlyfire false")
    check("with friendly fire on, player 2's explosion hurts player 1", after[0] < before[0], f"{before} -> {after}")
    wait(2.0)
    heal()
    before = hp()
    ok("explode 2 enemy 20")
    wait(1.0)
    after = hp()
    check("an enemy's explosion hurts player 2 (friendly fire doesn't protect from enemies)", after[1] < before[1], f"{before} -> {after}")
    wait(2.0)
    heal()


def hazards():
    """A damage zone (lava, acid, spikes) hurts whoever stands in it, and only them."""
    place(1, 0.0)
    place(2, 6.0)
    wait(1.5)
    heal()
    before = hp()
    ok("hurtzone 2 10")
    wait(2.5)
    after = hp()
    ok("hurtzone off")
    check("a damage zone under player 2 hurts player 2, not player 1", after[1] < before[1] and after[0] == before[0], f"{before} -> {after}")
    wait(1.0)
    heal()
    before = hp()
    ok("hurtzone 1 10")
    wait(2.5)
    after = hp()
    ok("hurtzone off")
    check("a damage zone under player 1 hurts player 1, not player 2", after[0] < before[0] and after[1] == before[1], f"{before} -> {after}")
    wait(1.0)
    place(2, 1.0)
    wait(1.0)
    heal()
    before = hp()
    ok("hurtzone 1 10")
    wait(2.5)
    after = hp()
    ok("hurtzone off")
    check("a damage zone under both players hurts both", after[0] < before[0] and after[1] < before[1], f"{before} -> {after}")
    heal()


def ray_attacks():
    """A beam hurts the player it hit, not necessarily the one its shooter was after."""
    place(1, 0.0)
    place(2, 6.0)
    wait(1.5)
    before = hp()
    ok("beamat 1 2")
    wait(1.0)
    after = hp()
    check("a beam from an enemy after player 1 that hits player 2 hurts player 2", after[1] < before[1] and after[0] == before[0], f"{before} -> {after}")
    wait(2.0)
    before = hp()
    ok("beamat 2 1")
    wait(1.0)
    after = hp()
    check("a beam from an enemy after player 2 that hits player 1 hurts player 1", after[0] < before[0] and after[1] == before[1], f"{before} -> {after}")
    heal()


def targeting():
    """Each enemy goes after the nearest player, sticks with them, turns on attackers, leaves a downed player."""
    place(1, 0.0)
    place(2, 1.5)
    wait(0.5)
    # Idols don't move or attack, so distances stay put.
    # The idol stands 3 m to the side of the line the players move along; distances below are to it.
    ok(f"spawnat Idol 3 0 {START[2] + 10}")
    wait(1.5)
    place(1, 0.0, START[2] + 4)   # 6.7 m
    place(2, 0.0, START[2] - 3)   # 13.3 m
    wait(2.0)
    idol = target_of("Idol")
    check("with player 1 nearer, it goes after player 1", idol and idol["target"] == 1, str(idol))
    check("and the enemy's own code is after player 1 too", idol and idol["gameTarget"] in (None, "player 1"), str(idol))
    place(2, 0.0, START[2] + 5)   # 5.8 m: nearer, but not by much
    wait(2.5)
    idol = target_of("Idol")
    check("it doesn't switch for a player only slightly nearer", idol and idol["target"] == 1, str(idol))
    place(2, 0.0, START[2] + 8)   # 3.6 m
    wait(2.5)
    idol = target_of("Idol")
    check("it switches to a player who is much nearer", idol and idol["target"] == 2, str(idol))

    ok("hitenemy 1 0.01")
    wait(0.3)
    idol = target_of("Idol")
    check("it turns on a player who hurts it, straight away", idol and idol["target"] == 1, str(idol))
    wait(1.5)
    idol = target_of("Idol")
    check("and stays on them for a while, even with the other player nearer", idol and idol["target"] == 1, str(idol))

    # Player 1 much nearer again (the grudge is over by now): it goes back to player 1...
    place(1, 0.0, START[2] + 8)
    place(2, 0.0, START[2] - 3)
    wait(3.0)
    idol = target_of("Idol")
    check("once the grudge is over it goes back to the nearer player", idol and idol["target"] == 1, str(idol))
    # ...until player 1 is down.
    ok("setdead 1 true")
    wait(2.0)
    idol = target_of("Idol")
    ok("setdead 1 false")
    check("it leaves a downed player for the living one", idol and idol["target"] == 2, str(idol))
    ok("killenemies")


def attacks():
    """An enemy after player 2 attacks player 2; player 1 killing it gets the style."""
    place(1, 10.0, START[2] - 5, 180)
    place(2, 0.0, START[2] + 2, 0)
    wait(1.0)
    ok("spawnenemy 2 10 Stray")
    wait(1.5)
    stray = target_of("Zombie")
    check("a Stray spawned in front of player 2 goes after player 2", stray and stray["target"] == 2 and stray["gameTarget"] == "player 2", str(stray))
    before = hp()
    owners = set()
    for _ in range(20):
        owners.update(s["owner"] for s in ok("spawned Projectile"))
        wait(0.3)
    after = hp()
    check("its shots hurt player 2, not player 1", after[1] < before[1] and after[0] == before[0], f"{before} -> {after}")
    check("its shots act for player 2", owners == {2}, str(owners))
    ok("killenemies")
    heal()

    # Player 1 shoots an enemy that's after player 2: the kill and style are player 1's.
    place(1, 0.0, START[2], 0)
    place(2, 1.5, START[2] - 4, 0)
    ok("weapon 1 1 0")
    wait(1.0)
    ok("spawnenemy 1 7 Stray")
    wait(0.5)
    ok("settarget 2")
    meter0 = (float(get(1, "StyleHUD", "currentMeter")), float(get(2, "StyleHUD", "currentMeter")))
    kills0 = int(ok("single StatsManager kills"))
    for _ in range(4):
        ok("click left 100")
        wait(0.5)
    meter1 = (float(get(1, "StyleHUD", "currentMeter")), float(get(2, "StyleHUD", "currentMeter")))
    check("player 1 shooting an enemy that's after player 2 fills player 1's style meter",
          meter1[0] > meter0[0] + 20 and meter1[1] <= meter0[1] + 0.5, f"{meter0} -> {meter1}")
    check("and the kill counts", int(ok("single StatsManager kills")) > kills0)
    ok("killenemies")
    heal()


def level_arena():
    """The level's own enemies: 1-1's first arena, woken with only player 2 there, goes after player 2."""
    ok("doorpass 1 LargeDoor")
    wait(1.5)
    place(1, 0.0)
    paths = sorted(x["path"] for x in ok("find ActivateArena"))
    ok(f"goto 2 ActivateArena {paths.index('1 - First Field/1 Stuff/Enemies/Trigger')}")
    wait(1.0)
    ok('arena "1 - First Field/1 Stuff/Enemies/Trigger"')
    wait(2.5)
    targets = [e["target"] for e in enemies()]
    ok("killenemies")
    check("1-1's first arena wakes up after player 2, the player who's there", len(targets) >= 5 and all(t == 2 for t in targets), str(targets))


def cheats():
    """The game's 'enemies ignore player' and 'blind enemies' cheats work for both players."""
    for cheat, label in (("ignoreplayer", "Enemies ignore player"), ("blind", "Blind enemies")):
        ok(f"cheat {cheat} on")
        place(1, 0.0)
        place(2, 1.5)
        wait(0.5)
        ok("spawnenemy 1 4 Filth")
        ok("spawnenemy 2 4 Filth")
        before = hp()
        wait(3.0)
        after = hp()
        targets = [e["gameTarget"] for e in enemies() if e["type"] == "Filth"]
        ok("killenemies")
        ok(f"cheat {cheat} off")
        check(f"'{label}' keeps enemies off both players", after == before and all(t is None for t in targets), f"{before} -> {after}, targets {targets}")
        heal()
        wait(0.5)


LOG = os.path.expandvars(r"%APPDATA%\r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen\BepInEx\LogOutput.log")

# Enemy types that attack within a few seconds of spawning in 1-1's first room (bosses with intros left out).
SWEEP = ["Filth", "Stray", "Schism", "Soldier", "Drone", "Streetcleaner", "Swordsmachine", "Mindflayer", "MaliciousFace",
         "Cerberus", "HideousMass", "Virtue", "Turret", "Gutterman", "Guttertank", "Mannequin", "Ferryman", "V2",
         "Providence", "Minotaur"]


def log_errors():
    with open(LOG, encoding="utf-8", errors="replace") as f:
        return [line.rstrip() for line in f if "Exception" in line]


def enemy_types():
    """Many enemy types: each goes after the player it's near and hurts them, without errors."""
    for enemy_type in SWEEP:
        if not all(alive()):
            fresh_level()
        heal()
        place(1, 0.0, START[2] - 3)
        place(2, 0.0, START[2] + 9)
        wait(0.5)
        errors0 = len(log_errors())
        before = hp()
        ok(f"spawnat {enemy_type} 0 0 {START[2] + 14} 180")
        first = None
        targets = set()
        # Turrets charge, and V2 sometimes slides around, for a while before the first shot.
        for _ in range(20 if enemy_type in ("Turret", "V2") else 12):
            wait(0.5)
            found = [e for e in enemies() if e["type"] == enemy_type]
            if found:
                targets.add(found[0]["target"])
                if first is None:
                    first = found[0]["target"]
        after = hp()
        errors = log_errors()[errors0:]
        ok("killenemies")
        # Fights move players around (kicks, knock-back), so an enemy may fairly switch to player 1 midway.
        hurt_its_target = after[1] < before[1] or (1 in targets and after[0] < before[0])
        check(f"{enemy_type}: goes after the nearer player (2) and hurts the player it's after, no errors",
              first == 2 and hurt_its_target and not errors,
              f"targets {first} then {sorted(targets)}, hp {before} -> {after}{', ' + errors[0][:120] if errors else ''}")
        wait(1.0)


def main():
    fresh_level()
    track_leaks()
    ok("friendlyfire false")
    explosions()
    hazards()
    ray_attacks()
    if not all(alive()):
        fresh_level()
    targeting()
    if not all(alive()):
        fresh_level()
    cheats()
    if not all(alive()):
        fresh_level()
    attacks()
    fresh_level()
    level_arena()
    fresh_level()
    enemy_types()
    return report()


if __name__ == "__main__":
    sys.exit(main())
