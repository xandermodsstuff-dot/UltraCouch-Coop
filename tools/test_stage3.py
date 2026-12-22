"""Stage 3 check: player 2's weapons, arms and weapon switching, each player's own.

Same setup as test_stage2.py (TestBridge on, `pad add` before loading a split level, e.g. Level 1-1).

    python tools/test_stage3.py
"""
import sys

from splittest import check, counts, delta, get, ok, players, report, turned, wait


def hook_states():
    """Each player's whiplash over the next moment: "Ready" only if it never left (a throw into the air lasts about 0.15 s)."""
    seen = ["Ready", "Ready"]
    for _ in range(10):
        for player in (1, 2):
            state = get(player, "HookArm", "state")
            if state != "Ready":
                seen[player - 1] = state
        wait(0.02)
    return seen


def main():
    # Every slot fires for its own player only.
    filled = [len(s) > 0 for s in ok("loadout")[0]["slots"]]
    for slot in range(1, 6):
        if not filled[slot - 1]:
            # The save's loadout has nothing equipped there; switching would keep the last weapon (a railcannon
            # that hasn't recharged yet).
            print(f"skip slot {slot}: nothing equipped in it")
            continue
        try:
            a = ok(f"weapon 1 {slot}")
            b = ok(f"weapon 2 {slot}")
        except RuntimeError as e:
            print(f"skip slot {slot}: {e}")
            continue
        wait(1.2)
        c0 = counts()
        ok("click left 120")
        wait(0.9)
        c1 = counts()
        ok("pad trigger right 1 120")
        wait(0.9)
        c2 = counts()
        p1 = delta(c0, c1, "shoot")
        p2 = delta(c1, c2, "shoot")
        check(f"slot {slot} ({a}): click fires player 1 only, trigger player 2 only",
              p1[0] >= 1 and p1[1] == 0 and p2[0] == 0 and p2[1] >= 1, f"click {p1}, trigger {p2}")

    # Alt-fire: the magnet nailgun's right click / left trigger shoots a magnet.
    names = [ok(f"weapon 1 3"), ok(f"weapon 2 3")]
    wait(1.2)
    if all("Magnet" in n for n in names):
        c0 = counts()
        ok("click right 150")
        wait(0.9)
        c1 = counts()
        ok("pad trigger left 1 150")
        wait(0.9)
        c2 = counts()
        check("alt-fire (magnet): right click player 1 only, left trigger player 2 only",
              delta(c0, c1, "magnet") == [1, 0] and delta(c1, c2, "magnet") == [0, 1],
              f"{delta(c0, c1, 'magnet')}, {delta(c1, c2, 'magnet')}")
    else:
        print(f"skip alt-fire: slot 3 is {names}")

    # Variations: E for player 1, Y (North) for player 2.
    ok("weapon 1 1")
    ok("weapon 2 1")
    wait(1.0)
    v1, v2 = get(1, "GunControl", "currentVariationIndex"), get(2, "GunControl", "currentVariationIndex")
    ok("key E 100")
    wait(0.8)
    v1b, v2b = get(1, "GunControl", "currentVariationIndex"), get(2, "GunControl", "currentVariationIndex")
    check("E changes player 1's variation only", v1b != v1 and v2b == v2, f"p1 {v1}->{v1b}, p2 {v2}->{v2b}")
    ok("pad button North 100")
    wait(0.8)
    v1c, v2c = get(1, "GunControl", "currentVariationIndex"), get(2, "GunControl", "currentVariationIndex")
    check("Y changes player 2's variation only", v2c != v2b and v1c == v1b, f"p1 {v1b}->{v1c}, p2 {v2b}->{v2c}")

    # Arms: player 1's Change Fist key (if they have one bound), d-pad down for player 2.
    fist_key = [b for b in ok("bindings 1") if b.startswith("Change Fist = ")][0].split("= ")[1]
    if "/Keyboard/" in fist_key:
        key = fist_key.split("/Keyboard/")[1].split(",")[0]
        c0 = counts()
        ok(f"key {key.upper() if len(key) == 1 else key} 100")
        wait(0.8)
        c1 = counts()
        check(f"{key} changes player 1's arm only", delta(c0, c1, "armChange")[0] >= 1 and delta(c0, c1, "armChange")[1] == 0, str(delta(c0, c1, "armChange")))
    else:
        print("skip: player 1 has no key bound to Change Fist")
    if ok("loadout")[1]["arms"] > 1:
        c1 = counts()
        ok("pad button DpadDown 100")
        wait(0.8)
        c2 = counts()
        check("d-pad down changes player 2's arm only", delta(c1, c2, "armChange")[1] >= 1 and delta(c1, c2, "armChange")[0] == 0, str(delta(c1, c2, "armChange")))
    else:
        print("skip: the save slot has only one arm (no Knuckleblaster yet), so there's nothing to change to")

    # Last used weapon: Q for player 1, d-pad up for player 2.
    ok("weapon 1 1")
    ok("weapon 2 1")
    wait(0.8)
    ok("weapon 1 2")
    ok("weapon 2 2")
    wait(0.8)
    last_key = [b for b in ok("bindings 1") if b.startswith("Last Used Weapon = ")][0].split("= ")[1]
    if "/Keyboard/" in last_key:
        key = last_key.split("/Keyboard/")[1].split(",")[0]
        ok(f"key {key.upper() if len(key) == 1 else key} 100")
        wait(0.8)
        s1 = (get(1, "GunControl", "currentSlotIndex"), get(2, "GunControl", "currentSlotIndex"))
        check(f"{key} swaps player 1 back to the last weapon only", s1 == ("1", "2"), f"slots {s1}")
    else:
        print("skip: player 1 has no key bound to Last Used Weapon")
    before_p1 = get(1, "GunControl", "currentSlotIndex")
    ok("pad button DpadUp 100")
    wait(0.8)
    s2 = (get(1, "GunControl", "currentSlotIndex"), get(2, "GunControl", "currentSlotIndex"))
    check("d-pad up swaps player 2 back to the last weapon only", s2 == (before_p1, "1"), f"slots after d-pad up {s2}")

    # Whiplash: R for player 1, a shoulder button for player 2 (only if the save slot has it).
    if get(1, "HookArm", "equipped") != "True":
        print("skip whiplash: the save slot doesn't have it equipped")
    else:
        h1, h2 = get(1, "HookArm", "state"), get(2, "HookArm", "state")
        ok("key R 300")
        h1b, h2b = hook_states()
        check("R throws player 1's whiplash only", h1 == "Ready" and h1b != "Ready" and h2b == "Ready", f"p1 {h1}->{h1b}, p2 {h2}->{h2b}")
        wait(1.5)
        # The game's controller layout throws the whiplash with both shoulder buttons together.
        ok("pad button LeftShoulder 300")
        # The chord's first button must be down in an earlier frame than the second (at 240 fps two bridge presses
        # a few milliseconds apart can land in one frame, and then the game doesn't see a chord).
        wait(0.05)
        ok("pad button RightShoulder 300")
        h1c, h2c = hook_states()
        check("LB+RB throws player 2's whiplash only", h2c != "Ready" and h1c == "Ready", f"p1 {h1c}, p2 {h2c}")
        wait(1.5)

    # Weapon wheel: holding RB opens player 2's own wheel; player 1's camera stays free.
    before = players()
    ok("pad button RightShoulder 1500")
    wait(0.6)
    w1 = ok("find WeaponWheel")
    open_wheels = [w["path"] for w in w1 if w["active"]]
    check("holding RB opens only player 2's wheel", len(open_wheels) == 1 and "Player 2" in open_wheels[0], str(open_wheels))
    ok("mouse 400 0")
    ok("pad stick right 1 0 300")
    wait(0.5)
    during = players()
    check("player 1 can still look around while player 2's wheel is open", turned(before[0], during[0]), f"p1 yaw {before[0]['yaw']:.0f}->{during[0]['yaw']:.0f}")
    check("player 2's right stick picks on the wheel instead of turning", not turned(before[1], during[1]), f"p2 yaw {before[1]['yaw']:.0f}->{during[1]['yaw']:.0f}")
    wait(1.2)
    w2 = ok("find WeaponWheel")
    check("the wheel closes when RB is let go", not any(w["active"] for w in w2), str([w["path"] for w in w2 if w["active"]]))

    # Remembered weapon: player 2's switches go to player 2's file, not the game's registry.
    ok("weapon 1 1")
    wait(0.5)
    game_before = ok("memory")["CurSlo"]["game"]
    ok("weapon 2 3")
    wait(0.5)
    memory = ok("memory")
    check("player 2's weapon switch doesn't change the game's remembered weapon",
          memory["CurSlo"]["game"] == game_before and memory["CurSlo"]["player2"] == 3, str(memory["CurSlo"]))

    # Things player 2 fires belong to player 2.
    ok("weapon 1 1")
    ok("weapon 2 1")
    wait(1.0)
    ok("pad trigger right 1 120")
    wait(0.05)
    beams = ok("spawned RevolverBeam")
    check("player 2's shots are tagged as player 2's", any(b["owner"] == 2 for b in beams), str(beams[:3]))
    wait(1.0)
    ok("click left 120")
    wait(0.05)
    beams = ok("spawned RevolverBeam")
    check("player 1's shots aren't tagged as player 2's", beams and all(b["owner"] != 2 for b in beams), str(beams[:3]))

    # Coins: player 2's marksman revolver throws coins that are player 2's.
    ok("weapon 2 1")
    wait(0.8)
    for _ in range(3):
        if "Ricochet" in str(players()[1]["weapon"]):
            break
        ok("pad button North 100")
        wait(0.8)
    if "Ricochet" in str(players()[1]["weapon"]):
        c0 = counts()
        ok("pad trigger left 1 150")
        wait(0.3)
        coins = ok("spawned Coin")
        check("player 2's coin toss throws a player 2 coin", delta(c0, counts(), "coin") == [0, 1] and any(c["owner"] == 2 for c in coins),
              f"{delta(c0, counts(), 'coin')} {coins[:2]}")
        wait(2.0)
    else:
        print("skip coins: player 2 has no marksman revolver")

    # Rocket freeze: player 2's freeze stops player 2's rockets only.
    # Both face down the corridor, so rockets fly for a while before hitting anything.
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 1.5 0.5 253 0")
    a = b = ""
    for variation in range(3):
        a, b = ok(f"weapon 1 5 {variation}"), ok(f"weapon 2 5 {variation}")
        wait(1.2)
        a, b = players()[0]["weapon"] or "", players()[1]["weapon"] or ""
        if "Freeze" in a and "Freeze" in b:
            break
    if "Freeze" in a and "Freeze" in b:
        ok("click left 100")
        ok("pad trigger right 1 100")
        wait(0.05)
        ok("pad trigger left 1 1500")
        wait(0.15)
        r0 = {r["id"]: r for r in ok("spawned Grenade")}
        wait(0.3)
        r1 = {r["id"]: r for r in ok("spawned Grenade")}
        import ast
        def travelled(rid):
            if rid not in r1:
                return 999.0  # exploded: it kept flying
            p0, p1 = ast.literal_eval(r0[rid]["position"]), ast.literal_eval(r1[rid]["position"])
            return sum((x - y) ** 2 for x, y in zip(p0, p1)) ** 0.5
        mine = [travelled(i) for i in r0 if r0[i]["owner"] == 2]
        theirs = [travelled(i) for i in r0 if r0[i]["owner"] != 2]
        check("player 2's freeze stops player 2's rocket but not player 1's",
              mine and theirs and max(mine) < 0.5 and min(theirs) > 2.0, f"p2 rockets moved {mine}, p1 rockets moved {theirs}")
        wait(2.0)
    else:
        print(f"skip rocket freeze: slot 5 is {a} / {b}")

    return report()


if __name__ == "__main__":
    sys.exit(main())
