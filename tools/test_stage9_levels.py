"""Stage 9 smoke test: every campaign level starts in split-screen with both players, without errors, and with the
stage 9 pieces working: sound heard for both players, player 2's own Limbo sky, each player's own power-up meter.

Same setup as test_stage2.py (TestBridge and SplitWithoutController on). The test adds the virtual controller and loads
each level itself (about 15 s a level). Levels can be given on the command line:

    python tools/test_stage9_levels.py
    python tools/test_stage9_levels.py "Level 1-1" "Level 4-4"
"""
import os
import sys

from splittest import check, ok, report, wait

LOG = os.path.join(os.environ["APPDATA"], r"r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen\BepInEx\LogOutput.log")
LEVELS = ["Level 0-E", "Level 1-E", "Level 0-1", "Level 0-2", "Level 0-3", "Level 0-4", "Level 0-5", "Level 0-S",
          "Level 1-1", "Level 1-2", "Level 1-3", "Level 1-4", "Level 1-S",
          "Level 2-1", "Level 2-2", "Level 2-3", "Level 2-4",
          "Level 3-1", "Level 3-2",
          "Level 4-1", "Level 4-2", "Level 4-3", "Level 4-4", "Level 4-S",
          "Level 5-1", "Level 5-2", "Level 5-3", "Level 5-4", "Level 5-S",
          "Level 6-1", "Level 6-2",
          "Level 7-1", "Level 7-2", "Level 7-3", "Level 7-4", "Level 7-S",
          "Level 8-1", "Level 8-2", "Level 8-3", "Level 8-4",
          "Level P-1", "Level P-2"]


def load(level):
    ok("pad add")
    for attempt in range(45):
        if attempt % 15 == 0:
            ok(f'load "{level}"')
        wait(1.0)
        try:
            state = ok("state")
        except (RuntimeError, OSError):
            continue
        if attempt > 2 and state["scene"] == level and state["split"] and all(p["activated"] for p in state["players"]):
            return True
    return False


def log_errors(text):
    lines = text.splitlines()
    # 1-2's falling zombies throw this when they load, with or without split-screen (the game's own).
    return [line for i, line in enumerate(lines) if "Exception" in line and "Bridge command" not in line and "GroundCheck::Start" not in " ".join(lines[i + 1:i + 3])]


def visual_novel():
    """2-S is a visual novel (text and choices, no V1): it plays single-screen."""
    ok('load "Level 2-S"')
    for _ in range(20):
        wait(1.0)
        try:
            state = ok("state")
        except (RuntimeError, OSError):
            continue
        if state["scene"] == "Level 2-S":
            break
    wait(3.0)
    check("Level 2-S (the visual novel) plays single-screen", not ok("state")["split"])


def main():
    levels = sys.argv[1:] or LEVELS
    if not sys.argv[1:]:
        visual_novel()
    for level in levels:
        with open(LOG, encoding="utf-8", errors="replace") as f:
            start = len(f.read())
        loaded = load(level)
        check(f"{level}: starts in split-screen with both players up", loaded)
        if not loaded:
            continue
        wait(4.0)
        s9 = ok("stage9")
        audio = s9["audio"]
        check(f"{level}: sounds are heard for both players (player 2's head is a listening point)",
              audio["listening"] == 3 and audio["secondOutputs"] > 0, str(audio))
        if s9["limboSkies"] or s9["spaceSkies"]:
            check(f"{level}: player 2's camera draws its own sky", s9["skyDrawsForPlayer2"] > 0, str(s9))
        check(f"{level}: each player has their own power-up meter", s9["powerUpMeters"] == [True, True], str(s9["powerUpMeters"]))
        with open(LOG, encoding="utf-8", errors="replace") as f:
            errors = log_errors(f.read()[start:])
        check(f"{level}: no errors in the log", not errors, "\n".join(errors[:3]))
        print(f"      {level}: portals {s9['portals']}, Limbo skies {s9['limboSkies']}, space skies {s9['spaceSkies']}")
    return report()


if __name__ == "__main__":
    sys.exit(main())
