"""Runs every test in this order: a fresh Level 1-1 before each test that doesn't load its own level,
test_stage8_fixes3.py last (its in-memory save changes later tests), then optionally every campaign level.

    python tools/run_all.py            # stage tests
    python tools/run_all.py --levels   # and test_stage9_levels.py at the end (about 10 minutes more)

Prints each test's result line and a summary. Needs the game running with the test bridge on.
"""
import argparse
import os
import subprocess
import sys
import time

import bridge

HERE = os.path.dirname(os.path.abspath(__file__))
# (test, loads its own level)
TESTS = [
    ("test_stage2.py", False),
    ("test_stage3.py", False),
    ("test_stage4.py", False),
    ("test_stage5.py", False),
    ("test_stage6.py", False),
    ("test_stage7.py", False),
    ("test_stage8.py", True),
    ("test_stage8_fixes.py", True),
    ("test_stage8_fixes2.py", True),
    ("test_stage8_fixes4.py", True),
    ("test_stage9.py", True),
    ("test_v1colors.py", True),
    ("test_fraud.py", True),
    ("test_modes.py", True),
    ("test_polish.py", True),
    ("test_slam_pickups.py", True),
    ("test_keyboards.py", True),
    ("test_stage8_fixes3.py", True),
]


def fresh_level(level="Level 1-1"):
    """Loads the level anew (with the virtual pad added first) and waits for split-screen."""
    bridge.send("pad add")
    bridge.send(f'load "{level}"')
    sent = time.time()
    time.sleep(3)
    for _ in range(60):
        ping = bridge.send("ping")["ok"]
        if ping["scene"] == level and ping["split"] and ping["frame"] > 0:
            break
        if time.time() - sent > 15:
            bridge.send(f'load "{level}"')
            sent = time.time()
        time.sleep(1.5)
    time.sleep(3)


def run(test):
    started = time.time()
    proc = subprocess.run([sys.executable, os.path.join(HERE, test)], cwd=HERE, capture_output=True, text=True, timeout=1800)
    lines = (proc.stdout + proc.stderr).strip().splitlines()
    fails = [line for line in lines if line.startswith("FAIL")]
    summary = next((line for line in reversed(lines) if "passed" in line), lines[-1] if lines else "(no output)")
    return summary, fails, time.time() - started, proc.returncode


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--levels", action="store_true")
    parser.add_argument("--only", nargs="*")
    args = parser.parse_args()
    tests = TESTS + ([("test_stage9_levels.py", True)] if args.levels else [])
    if args.only:
        tests = [t for t in tests if t[0] in args.only]
    results = []
    for test, own_level in tests:
        if not own_level:
            fresh_level()
        summary, fails, seconds, code = run(test)
        results.append((test, summary, code))
        print(f"{test:28} {summary}  ({seconds:.0f} s)", flush=True)
        for line in fails:
            print("    " + line, flush=True)
    bad = [r for r in results if r[2] != 0]
    print(f"\n{len(results) - len(bad)}/{len(results)} tests passed" + (": " + ", ".join(r[0] for r in bad) if bad else ""))
    return 1 if bad else 0


if __name__ == "__main__":
    raise SystemExit(main())
