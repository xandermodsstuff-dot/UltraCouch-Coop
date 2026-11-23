"""Fraud (layer 8) checks: portals and mirrors drawn for both players, both players walk through portals, the
theatre sky per player, and no errors in any Fraud level.

Same setup as the other tests (TestBridge and SplitWithoutController on). Loads its own levels:
- 8-1: both players walk into the hotel hallway; a test portal pair is put in front of them (its far side opens
  further down the hallway). Both see a view through it, the halves match, and with player 2's portal handling
  switched off (as before) player 2's half doesn't. Then each walks through it.
- 8-2: the theatre sky has a twin for player 2, each picture is the size of a half, each camera binds its own.
- 8-2's opening street, split in two by the canal portal: one player on each half doesn't make its music switches
  fire each other every physics step (it ran at 5 fps); the frame rate stays up.
- 8-1, the hotel room past the "15 -> 16" portal (checkpoint 4): the view through the portal isn't tinted red in either
  half (the stain overlay read the other player's stain picture), and is with that fix switched off.
- 8-1 to 8-4: each starts split with both players up and no errors from the mod.

    python tools/test_fraud.py
"""
import ast
import os
import tempfile

from PIL import Image, ImageChops, ImageStat

from splittest import check, ok, report, track_leaks, wait

LOG = os.path.join(os.environ["APPDATA"], r"r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen\BepInEx\LogOutput.log")
OUT = os.path.join(tempfile.gettempdir(), "splitscreen_fraud")


def load(level):
    ok("pad add")
    for attempt in range(60):
        if attempt % 20 == 0:
            ok(f'load "{level}"')
        wait(1.0)
        try:
            state = ok("state")
        except (RuntimeError, OSError):
            continue
        if attempt > 2 and state["scene"] == level and state["split"] and all(p["activated"] for p in state["players"]):
            return True
    return False


def players():
    return ok("state")["players"]


def capture(name):
    path = os.path.join(OUT, name)
    if os.path.exists(path):
        os.remove(path)
    ok(f'capture "{path}"')
    for _ in range(40):
        wait(0.25)
        if os.path.exists(path):
            wait(0.5)
            return path
    raise RuntimeError("no capture")


def half_difference(path, layout, box=(0.35, 0.05, 0.65, 0.55)):
    """Mean difference (0-255) between the two halves, over a box of each half (fractions of the half)."""
    image = Image.open(path).convert("RGB")
    w, h = image.size
    if layout == "TopAndBottom":
        a, b = image.crop((0, 0, w, h // 2)), image.crop((0, h // 2, w, h))
    else:
        a, b = image.crop((0, 0, w // 2, h)), image.crop((w // 2, 0, w, h))
    hw, hh = a.size
    crop = (int(hw * box[0]), int(hh * box[1]), int(hw * box[2]), int(hh * box[3]))
    a = a.crop(crop).resize((64, 48))
    b = b.crop(crop).resize((64, 48))
    return sum(ImageStat.Stat(ImageChops.difference(a, b)).mean) / 3


def change(path_a, path_b, layout, slot):
    """How much one player's half changed between two pictures (0-255), around the middle of the half (from a fifth of
    the way down: the partner standing beside them can reach into the top of their view, and their body animates)."""
    a = Image.open(path_a).convert("RGB")
    b = Image.open(path_b).convert("RGB")
    w, h = a.size
    if layout == "TopAndBottom":
        x0, y0, x1, y1 = 0, slot * h // 2, w, (slot + 1) * h // 2
    else:
        x0, y0, x1, y1 = slot * w // 2, 0, (slot + 1) * w // 2, h
    hw, hh = x1 - x0, y1 - y0
    box = (x0 + int(hw * 0.40), y0 + int(hh * 0.2), x0 + int(hw * 0.60), y0 + int(hh * 0.6))
    diff = ImageChops.difference(a.crop(box).resize((96, 64)), b.crop(box).resize((96, 64)))
    return sum(ImageStat.Stat(diff).mean) / 3


def log_from(start):
    with open(LOG, encoding="utf-8", errors="replace") as f:
        return f.read()[start:]


def log_size():
    with open(LOG, encoding="utf-8", errors="replace") as f:
        return len(f.read())


def mod_errors(text):
    lines = text.splitlines()
    return [line for line in lines if ("Exception" in line or "[Error" in line) and "Bridge command" not in line
            and "Split-Screen" in line or ("Exception" in line and "UltrakillSplitscreen" in text)]


def portals_and_walking():
    check("8-1 starts in split-screen", load("Level 8-1"))
    wait(3.0)
    track_leaks()
    layout = ok("state")["layout"]
    state = ok("portalstate")
    check("8-1: player 2 has their own portal renderer, started", state["active"] and state["player2RenderStarted"], str(state))
    check("8-1: the portal manager moves player 1; player 2 is kept aside for their own check",
          state["traveller"] == "player 1" and state["player2Traveller"], str(state))

    # Into the hotel hallway (it switches on as you walk in).
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 1.5 0.5 253 0")
    wait(0.5)
    ok("key W 4000")
    ok("pad stick left 0 1 4000")
    wait(4.5)
    ok("tp 1 0.3 -8.5 307 0")
    ok("tp 2 1.2 -8.5 307 0")
    ok("testportal 0.75 -6 312 0 0.75 -6 322 180 2.8 6")
    wait(2.0)
    state = ok("portalstate")
    check("both players' cameras see the test portal (a portal view each)", state["views"][0] >= 1 and state["views"][1] >= 1, str(state["views"]))
    check("player 2's portal views are set up and drawn every frame", state["player2Setups"] > 0 and state["player2Draws"] > 0,
          f"{state['player2Setups']} set-ups, {state['player2Draws']} draws")
    check("each player's portal pictures are the size of their half", len(set(state["textures"])) == 1 and state["textures"][0] is not None, str(state["textures"]))
    with_views = capture("portal_on.png")
    on = half_difference(with_views, layout)
    ok("portalp2 off")
    wait(1.0)
    without = capture("portal_off.png")
    ok("portalp2 on")
    wait(1.0)
    p1_change = change(with_views, without, layout, 0)
    p2_change = change(with_views, without, layout, 1)
    print(f"      portal area: halves differ by {on:.1f}; switching player 2's portal views off changes "
          f"player 2's half by {p2_change:.2f}, player 1's by {p1_change:.2f}")
    check("through the portal both halves show the same view", on < 12, f"{on:.1f}")
    check("player 2's half shows their own portal view (it changes when that's switched off, as before the fix)",
          p2_change > 1.5 and p1_change < 0.5, f"player 2 {p2_change:.2f}, player 1 {p1_change:.2f}")

    before = state["travels"]
    ok("key W 1200")
    wait(1.6)
    ok("pad stick left 0 1 1200")
    wait(1.8)
    after = ok("portalstate")["travels"]
    p = players()
    check("player 1 walked through the portal", after[0] == before[0] + 1, f"{before} -> {after}")
    check("player 2 walked through the portal", after[1] == before[1] + 1, f"{before} -> {after}")
    check("both came out of the far side (past it, down the hallway)",
          all(ast.literal_eval(x["position"])[2] > 322 for x in p), str([x["position"] for x in p]))
    ok("testportal off")


def theatre_sky():
    check("8-2 starts in split-screen", load("Level 8-2"))
    wait(3.0)
    sky = ok("theatre")
    skies = sky["skies"]
    check("8-2: the theatre sky has a twin for player 2", len(skies) == 1 and skies[0]["twinOn"], str(skies))
    if skies:
        pictures = skies[0]["pictures"]
        state = ok("state")
        size = state["players"][0]["picture"]
        check("each theatre picture is the size of a half (not the whole screen)", pictures[0] == size and pictures[1] == size, f"{pictures} vs {size}")
    first = sky["binds"]
    wait(1.0)
    check("each camera binds its own theatre picture every frame", ok("theatre")["binds"] > first)


def canal_street():
    check("8-2 starts in split-screen (street)", load("Level 8-2"))
    wait(3.0)
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 1.5 0.5 253 0")
    wait(0.5)
    ok("key W 4500")
    ok("pad stick left 0 1 4500")
    wait(5.0)
    held = ok("triggerloops")["held"]
    ok("perf uncap")
    ok("perf start")
    ok("tp 1 -8 -11 330 0")
    ok("tp 2 292 -11 330 0")
    wait(2.0)
    ok("perf read")
    wait(3.0)
    r = ok("perf read 4")
    ok("perf stop")
    ok("perf cap")
    after = ok("triggerloops")
    print(f"      street halves apart: {r['fps']:.0f} fps, slowest frame {r['ms']['max']:.1f} ms, loops held {after['held'] - held} ({after['last']})")
    check("8-2: one player on each half of the canal street, the switches stop looping", after["held"] > held, str(after))
    check("8-2: ...and the frame rate stays up (it was 5 fps)", r["fps"] > 60 and r["ms"]["max"] < 60, f"{r['fps']:.0f} fps, max {r['ms']['max']:.1f} ms")


def red_portal():
    check("8-1 starts in split-screen (portal colours)", load("Level 8-1"))
    wait(3.0)
    # The route the checkpoint tour takes (each checkpoint taken, both players looking round it), which brings the
    # level's rooms along; jumping straight to checkpoint 4 leaves them switched off.
    index = 0
    seen = set()
    arrived = False
    while not arrived:
        target = ok(f"goto 1 CheckPoint {index}")
        index += 1
        x, y, z = ast.literal_eval(target["position"])
        if abs(x) > 5000 or abs(z) > 5000 or target["target"] in seen:
            continue
        seen.add(target["target"])
        wait(1.5)
        for yaw in (0, 90, 180, 270):
            p1 = players()[0]
            px, py, pz = ast.literal_eval(p1["position"])
            ok(f"tp 1 {px} {py} {pz} {yaw}")
            ok("regroup 2")
            wait(1.2)
            if target["target"] == "Checkpoints/Checkpoint (4)" and yaw == 180:
                arrived = True
                break
            wait(0.5)
    layout = ok("state")["layout"]

    def greenness(path):
        # Green over red in the top left of each half (the city seen through the portal); red-tinted it's near 0.
        image = Image.open(path).convert("RGB")
        w, h = image.size
        boxes = [(0, 0, w // 4, h // 6), (0, h // 2, w // 4, h // 2 + h // 6)] if layout == "TopAndBottom"             else [(0, 0, w // 8, h // 3), (w // 2, 0, w // 2 + w // 8, h // 3)]
        out = []
        for box in boxes:
            r, g, b = ImageStat.Stat(image.crop(box)).mean
            out.append(g / max(r, 1.0))
        return out

    good = greenness(capture("portal_colours.png"))
    ok("portalstains off")
    wait(1.0)
    bad = greenness(capture("portal_colours_old.png"))
    ok("portalstains on")
    print(f"      green/red through the portal: {good[0]:.2f} / {good[1]:.2f} (fix off: {bad[0]:.2f} / {bad[1]:.2f})")
    check("8-1: the view through the portal isn't red in either half", min(good) > 0.5, str(good))
    check("8-1: ...and is red with the stain fix switched off (as before)", max(bad) < 0.3, str(bad))


def every_level():
    for level in ("Level 8-1", "Level 8-2", "Level 8-3", "Level 8-4"):
        start = log_size()
        loaded = load(level)
        check(f"{level}: starts in split-screen with both players up", loaded)
        if not loaded:
            continue
        wait(5.0)
        state = ok("portalstate")
        check(f"{level}: player 2's portal renderer started", state["player2RenderStarted"], str(state))
        text = log_from(start)
        errors = [line for line in text.splitlines() if "Exception" in line and "Bridge command" not in line]
        check(f"{level}: no errors in the log", not errors, "\n".join(errors[:3]))


def main():
    os.makedirs(OUT, exist_ok=True)
    portals_and_walking()
    theatre_sky()
    canal_street()
    red_portal()
    every_level()
    return report()


if __name__ == "__main__":
    raise SystemExit(main())
