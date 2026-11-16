"""Survey: in every campaign level, the trigger boxes that seal a room (lock or close doors, switch on a wall) and
whether the combat-room gate counts each as a fight (so it waits for both players). Writes JSON.

    python tools/seal_survey.py out.json
    python tools/seal_survey.py out.json "Level 3-2" "Level 6-2"
"""
import json
import sys

from splittest import ok
from test_stage9_levels import LEVELS, load


def main():
    out = sys.argv[1]
    levels = sys.argv[2:] or LEVELS
    result = {}
    for level in levels:
        if not load(level):
            result[level] = "did not load"
            continue
        result[level] = ok("sealsurvey")
        fights = sum(1 for box in result[level] if box["info"]["fight"])
        print(f"{level}: {len(result[level])} sealing boxes, {fights} counted as fights", flush=True)
        with open(out, "w", encoding="utf-8") as f:
            json.dump(result, f, indent=1)


if __name__ == "__main__":
    main()
