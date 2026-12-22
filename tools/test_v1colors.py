"""V1 colours: each player picks their own at a shop terminal's "V1 Color" page, with their own device, and the
other player sees their V1 in those colours. In Level 1-1.

Same setup as test_stage2.py (TestBridge and SplitWithoutController on). Adds the virtual controller and loads 1-1
itself. Changes both players' colours in their per-player files (back them up first and put them back after), and
uses the top-and-bottom layout while it runs.

    python tools/test_v1colors.py
"""
import json
import math
import os
import time

from PIL import Image

from splittest import PROFILE, check, ok, report, track_leaks, wait

SHOP = "FirstRoom/Room/Shop"
PANEL = SHOP + "/Canvas/Background/Main Panel"
BUTTON = PANEL + "/Main Menu/Buttons/Splitscreen V1 ColorButton"
PAGE = PANEL + "/Splitscreen V1 Color"
WINDOW = PAGE + "/Main Window/Window"
CONFIG = os.path.join(PROFILE, r"BepInEx\config\UltrakillSplitscreen")


def load(level):
    ok("pad add")
    ok(f'load "{level}"')
    for _ in range(60):
        wait(1.0)
        ping = ok("ping")
        if ping["scene"] == level and ping["split"]:
            break
    wait(2.0)
    ok("playeractivator")
    wait(1.5)


def press(player, path, u=None, v=None):
    """Aims a player's view at a terminal control and presses their fire button (mouse or trigger)."""
    ok(f'lookat {player} "{path}"' + (f" {u} {v}" if u is not None else ""))
    wait(0.4)
    if player == 1:
        ok("click left 150")
    else:
        ok("pad trigger right 1 200")
    wait(0.8)


def page_title():
    pages = ok("v1page")
    return pages[0]["title"] if pages else None


def colours(player):
    return ok(f"v1color {player}")


def body_share(viewer, wanted):
    """How much of the box around the other player's V1 has a colour, as the viewer's half shows it (0 to 1)."""
    pixels = body_pixels(viewer, 60)
    return sum(1 for p in pixels if wanted(*p)) / len(pixels)


def green(r, g, b):
    return g > r + 25 and g > b + 10


def body_colour(viewer):
    """The average colour in the middle of the other player's V1, as the viewer's half shows it."""
    pixels = body_pixels(viewer, 4)
    pixels = [p for p in pixels if max(p) - min(p) > 40] or pixels
    return tuple(round(sum(p[i] for p in pixels) / len(pixels)) for i in range(3))


def body_pixels(viewer, across):
    """The picture around the other player's V1, chest to thighs, this many 400ths of the half to each side."""
    state = ok("state")["players"]
    me, other = state[viewer - 1], state[2 - viewer]
    x, y, z = (float(c) for c in me["position"].strip("()").split(","))
    yaw = me["yaw"]
    fx, fz = math.sin(math.radians(yaw)), math.cos(math.radians(yaw))
    ok(f"tp {3 - viewer} {x + fx * 3:.2f} {y:.2f} {z + fz * 3:.2f} {(yaw + 180) % 360:.1f}")
    ok(f"tp {viewer} {x:.2f} {y:.2f} {z:.2f} {yaw:.1f}")
    wait(0.6)
    out = os.path.join(os.environ["TEMP"], f"v1colors_view{viewer}.png")
    if os.path.exists(out):
        os.remove(out)
    ok(f"capture {out}")
    for _ in range(40):
        wait(0.2)
        if os.path.exists(out) and os.path.getsize(out) > 0:
            break
    wait(0.3)
    image = Image.open(out).convert("RGB")
    w, h = image.size
    # The viewer's half, "(x:0.00, y:0.50, width:1.00, height:0.50)" (from the bottom left), in picture rows from the top.
    vx, vy, vw, vh = (float(part.split(":")[1]) for part in me["viewport"].strip("()").split(", "))
    x_mid = vx + vw / 2
    y_top = 1 - (vy + vh)
    # The averages count only coloured pixels (not V1's dark joints).
    return [image.getpixel((int(w * (x_mid + vw * dx / 400)), int(h * (y_top + vh * (0.36 + dy / 100)))))
            for dx in range(-across, across + 1) for dy in range(0, 35)]


def main():
    # The picture checks are made for top-and-bottom halves; the player's own layout is put back at the end.
    layout = ok("options")["layout"]
    ok("layout TopAndBottom")
    load("Level 1-1")
    track_leaks()
    for player in (1, 2):
        ok(f"v1color {player} custom off")
        ok(f"v1color {player} preset 0")
    plain = body_share(1, green)

    # Player 1 at the terminal, with the mouse.
    ok(f'gotopath 1 "{SHOP}"')
    ok("tp 2 0 0.5 253 0")
    wait(1.0)
    press(1, BUTTON)
    check("terminal: player 1 opens the V1 Color page", ok(f'active "{PAGE}"')["activeSelf"])
    check("terminal: it's titled for player 1", page_title() == "V1 Color: Player 1", page_title())
    press(1, WINDOW + "/Presets/Template 2")
    c1, c2 = colours(1), colours(2)
    check("preset: player 1's click picks Crimson for player 1", c1["preset"] == 1 and not c1["custom"], str(c1))
    check("preset: player 2's colours stay", c2["preset"] == 0 and not c2["custom"], str(c2))
    press(1, WINDOW + "/Type Selection/Custom Button")
    check("custom: the Custom tab switches player 1 to custom colours", colours(1)["custom"])
    check("custom: the colour sliders show", ok(f'active "{WINDOW}/Custom/Colors"')["inHierarchy"])
    press(1, WINDOW + "/Custom/Colors/Color 1/Sliders/Red/Slider", 0.97, 0.5)
    press(1, WINDOW + "/Custom/Colors/Color 1/Sliders/Blue/Slider", 0.03, 0.5)
    drawn = colours(1)["drawn"]
    check("custom: the paint's red and blue sliders set player 1's paint", drawn.startswith("Custom: RGBA(0.9") or drawn.startswith("Custom: RGBA(1.0"), drawn)
    press(1, WINDOW + "/Done")
    check("done: the page closes", not ok(f'active "{PAGE}"')["activeSelf"])

    # Player 2 at the terminal, with the controller.
    ok("tp 1 0 0.5 253 0")
    ok(f'gotopath 2 "{SHOP}"')
    wait(1.0)
    press(2, BUTTON)
    check("terminal: player 2 opens the page with their trigger", ok(f'active "{PAGE}"')["activeSelf"])
    check("terminal: it's titled for player 2", page_title() == "V1 Color: Player 2", page_title())
    press(2, WINDOW + "/Type Selection/Preset Button")
    press(2, WINDOW + "/Presets/Template 3")
    c1, c2 = colours(1), colours(2)
    check("preset: player 2's trigger picks Verdant for player 2", c2["preset"] == 2 and not c2["custom"], str(c2))
    check("preset: player 1 keeps their custom colours", c1["custom"], str(c1))
    press(2, WINDOW + "/Done")

    # Each sees the other in their colours.
    ok("tp 1 0 0.5 253 0")
    ok("tp 2 1.5 0.5 253 0")
    wait(0.5)
    p2_seen = body_share(1, green)
    p1_seen = body_colour(2)
    # Not the average colour: the gun they hold can cover their chest.
    check("view: player 1 sees player 2's V1 green", p2_seen > 0.03 and p2_seen > plain * 5, f"{p2_seen:.1%} of the picture (plain {plain:.1%})")
    check("view: player 2 sees player 1's V1 red", p1_seen[0] > p1_seen[1] + 30 and p1_seen[0] > p1_seen[2] + 30, str(p1_seen))

    # Each player's own first-person hands: the gun hand and every arm, whatever fist they hold.
    for player in (1, 2):
        hands = ok(f"v1arms {player}")
        names = " ".join(h["path"] for h in hands)
        painted = all("split-screen colours" in m for h in hands for m in h["materials"] if m)
        check(f"hands: player {player}'s gun hand, Feedbacker and whiplash are all painted",
              len(hands) >= 3 and "RightArm" in names and "Feedbacker" in names and "Hook Arm" in names and painted,
              str([(h["path"].split("/")[-1], h["materials"]) for h in hands]))
    ok("resetfists 1")
    ok("resetweapons 1")
    wait(0.5)
    hands = ok("v1arms 1")
    check("hands: arms and guns rebuilt mid-level (as a pickup does) are painted too",
          len(hands) >= 3 and all("split-screen colours" in m for h in hands for m in h["materials"] if m), str(len(hands)))
    ok("v1color 2 preset 0")
    hands = ok("v1arms 2")
    check("hands: Standard puts player 2's hands back to the game's own", hands and not any("split-screen colours" in m for h in hands for m in h["materials"] if m),
          str([h["materials"] for h in hands][:3]))
    hands = ok("v1arms 1")
    check("hands: player 1's stay painted", all("split-screen colours" in m for h in hands for m in h["materials"] if m))
    ok("v1color 2 preset 2")

    # Saved in each player's own file when the level ends.
    load("Level 1-1")
    files = [json.load(open(os.path.join(CONFIG, f"player{n}.json"), encoding="utf-8")) for n in (1, 2)]
    check("saved: player 1's file has their custom colours", files[0].get("v1Color.custom") is True and "v1Color.1" in files[0], str({k: v for k, v in files[0].items() if k.startswith("v1")}))
    check("saved: player 2's file has their preset", files[1].get("v1Color.preset") == 2 and files[1].get("v1Color.custom") is False, str({k: v for k, v in files[1].items() if k.startswith("v1")}))
    c1 = colours(1)
    check("saved: player 1's colours are back after a level load", c1["custom"] and "split-screen colours" in str(c1["materials"]), str(c1))
    ok(f"layout {layout}")
    return report()


if __name__ == "__main__":
    raise SystemExit(main())
