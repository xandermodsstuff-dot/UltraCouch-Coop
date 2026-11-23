"""Checks the 2026-11-22 fixes (after the user's Fraud play).

    python tools/test_polish.py

- Ahead-of-time wrapping: after a level starts, the spawnable types are wrapped within a few seconds, and a fight
  afterwards wraps (almost) nothing mid-level (each mid-level wrap was a 1-80 ms hitch).
- The two game tips that name a key in their own text (level stats, the shop's variations): each half shows its own
  player's key or button.
- Blood on DOUBLE enemy health: a hit that makes a full blood spray at normal health still does (it made the
  smallest one, 10 blood instead of 20-50).
- Gore zones that hide their blood by distance (Fraud's outdoor rooms, 250 m) stay shown while either player is near.

Loads Level 1-1, then Level 8-1. Needs TestBridge on and the virtual pad. Puts the enemy health option back as it was.
"""
import time

from splittest import check, ok, report, track_leaks, wait
from test_stage9_levels import load


def warmed(timeout=60.0):
    deadline = time.time() + timeout
    while time.time() < deadline:
        w = ok("warmup")
        if not w["warming"]:
            return w
        wait(0.5)
    return ok("warmup")


def tip_versions(kind, marker):
    ok(f"hudmessage tip {kind}")
    wait(4.0)
    texts = []

    def walk(node):
        if isinstance(node, dict):
            for v in node.values():
                walk(v)
        elif isinstance(node, list):
            for v in node:
                walk(v)
        elif isinstance(node, str) and marker in node:
            texts.append(node)

    walk(ok("mirror"))
    return texts


def set_health(value):
    """The SPLITSCREEN tab's ENEMY AND BOSS HEALTH (0 = normal, 1 = double), as the menu sets it (the game pauses)."""
    ok("optionsopen")
    wait(0.5)
    ok("optionsopen")
    ok(f"optionsitem splitscreen.enemyHealth {value}")
    wait(0.3)
    ok("optionsclose")
    wait(0.8)


def blood_kinds(multiplier):
    ok("bleed clear")
    hit = ok(f"hitenemy 1 {multiplier}")
    wait(0.3)
    made = [r for r in ok("bleed")["recent"] if r["Enemy"] and r["Enemy"] in hit["enemy"]]
    return hit, [r["Kind"] for r in made]


def main():
    track_leaks()
    started = load("Level 1-1")
    check("Level 1-1 starts split", started)
    if not started:
        return report()
    ok("playeractivator")
    wait(1.0)

    # Ahead-of-time wrapping.
    w = warmed()
    # Types stay wrapped for the whole game run: a level loaded again (or after another) may have none left to queue.
    check("the level's spawnable types are wrapped ahead of time", w["left"] == 0 and not w["warming"],
          f"{w['queued']} types queued, {w['warmedMethods']} methods, {w['ms']} ms over {w['frames']} frames")
    check("the wrapping took at most about 3 ms a frame on average", w["frames"] == 0 or w["ms"] / w["frames"] < 3.0,
          f"{w['ms'] / max(1, w['frames']):.2f} ms a frame")

    # Tips that name a key.
    stats = tip_versions("stats", "to see current stats")
    check("the level stats tip names each player's own key", len(set(stats)) >= 2 and any(">Tab<" in t or ">TAB<" in t for t in stats),
          " | ".join(sorted(set(t[:40] for t in stats))))
    variation = tip_versions("variation", "variations with")
    check("the shop's variation tip names each player's own key", len(set(variation)) >= 2,
          " | ".join(sorted(set(t[-24:] for t in variation))))

    # Blood on DOUBLE enemy health.
    before = ok("options")["enemyHealth"]
    try:
        set_health(1)
        check("enemy health is DOUBLE for the blood check", ok("options")["multiplier"] == 2.0)
        print("   spawned", ok("spawnenemy 1 5 Soldier")["spawned"])
        wait(1.5)
        hit, kinds = blood_kinds(1.2)
        check("on DOUBLE, a hit worth a full spray at normal health makes a full one", kinds and all(k in ("Head", "Body", "Limb") for k in kinds),
              f"{hit['enemy'].split('/')[-1]}: {kinds}")
        hit, kinds = blood_kinds(0.4)
        check("on DOUBLE, a small hit still makes the small spray", kinds and all(k == "Small" for k in kinds), f"{kinds}")
        set_health(0)
        hit, kinds = blood_kinds(1.2)
        check("on NORMAL, a full hit makes a full spray as before", kinds and all(k in ("Head", "Body", "Limb") for k in kinds), f"{kinds}")
    finally:
        set_health(1 if before == "Double" else 0)
    check("the enemy health option is back as it was", ok("options")["enemyHealth"] == before, before)
    ok("killenemies")

    # A fight after the warm-up wraps (almost) nothing mid-level.
    for i, kind in enumerate(["Filth", "Stray", "Schism", "Soldier", "Drone", "Streetcleaner"]):
        ok(f"spawnenemy {1 + i % 2} {8 + i} {kind}")
    t0 = time.time()
    while time.time() - t0 < 10:
        ok("heal 1 200 silent")
        ok("heal 2 200 silent")
        wait(0.3)
    after = ok("warmup")["onDemandAfter"]
    check("a fight after the warm-up wraps (almost) no types mid-level", after <= 2, f"{after} wrapped mid-level")
    ok("killenemies")

    # Gore zones in Fraud.
    started = load("Level 8-1")
    check("Level 8-1 starts split", started)
    if not started:
        return report()
    wait(2.0)
    for i in range(7):
        if ok(f"goto 1 CheckPoint {i}")["target"].endswith("(3)"):
            break
    wait(2.0)
    ok("regroup 2")
    wait(2.0)
    zones = [z for z in ok("gorezones") if "14 - Rooftops" in z["path"]]
    found = bool(zones) and zones[0]["goreRenderDistance"] > 0
    check("8-1's rooftop gore zone hides by distance", found, str(zones[:1]))
    if not found:
        return report()
    x, y, z = [float(v) for v in zones[0]["at"].strip("()").split(",")]
    far = zones[0]["goreRenderDistance"] + 100

    def hidden():
        wait(0.4)
        return [g for g in ok("gorezones") if "14 - Rooftops" in g["path"]][0]["hidden"]

    ok(f"tp 1 {x + far} {y + 50} {z} 0")
    ok(f"tp 2 {x} {y + 2} {z} 0")
    check("shown while only player 2 is near it", not hidden())
    ok(f"tp 2 {x - far} {y + 50} {z} 0")
    check("hidden while both players are far from it", hidden())
    ok(f"tp 1 {x} {y + 2} {z} 0")
    check("shown again when player 1 comes back", not hidden())
    return report()


if __name__ == "__main__":
    raise SystemExit(main())
