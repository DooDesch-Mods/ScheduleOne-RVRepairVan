"""
In-game check after a game update: the RV takes its chassis, drives, and still does after a save and a reload, with
its upgrades and a placed item kept.

    python tests/drive_reload.py <slot> <save slot> [seconds per leg]

Needs a Debug build in the slot and the save <save slot> loaded. It repairs the RV, gives it the engine and saves.
"""
import re
import sys

from check import Run
from drive_route import LEGS, leg

ATTACHED = r"\[Mobile\] chassis colliders: \d+ solid.*, [1-9]\d* wheel stand-in"
FAILED = r"putting the RV on the chassis failed|MissingMethodException|MissingFieldException|TypeLoadException"


def state(r):
    """The upgrade lines and how many placed items report."""
    upgrades = [l.split("[Debug]", 1)[1].strip() for l in r.cmd("rvupg", wait=1.5) if " owned=" in l or " mask=" in l]
    items = [l for l in r.cmd("rvtilt", wait=1.5) if "[Tilt]   " in l]
    for line in items:
        r.note(line)
    return upgrades, len(items)


def main():
    slot, save_slot = sys.argv[1], int(sys.argv[2])
    seconds = float(sys.argv[3]) if len(sys.argv) > 3 else 14.0
    r = Run(slot)

    r.begin("first drive")
    r.cmd("rvdrive home", wait=3)
    r.cmd("rvrepair", wait=1.5)
    r.cmd("rvupg 16", wait=1.5)
    r.cmd("rvplace plasticpot 0", wait=3)
    start = r.mark()
    r.cmd("rvdrive", wait=4)
    r.check("the chassis came out, with its wheel stand-ins found", bool(r.wait_line((r.log_path(), 0), ATTACHED, 10)))
    leg(r, *LEGS[0], seconds)
    r.shot("drive-before-save")

    r.begin("save and reload, parked away")
    before = state(r)
    r.save()
    loaded = r.load(save_slot)
    r.check("the RV is restored where it was parked",
            bool(r.wait_line(loaded, r"the RV was parked away at|\[Mobile\] chassis colliders:", 30)))
    after = state(r)
    r.check("upgrades are the same after the reload", before[0] == after[0] and after[0], (before[0], after[0]))
    r.check("placed items are the same after the reload", before[1] == after[1] and after[1], (before[1], after[1]))
    leg(r, *LEGS[1], seconds)
    r.shot("drive-after-reload")

    r.begin("log")
    bad = r.lines(start, FAILED) + r.lines(loaded, FAILED)
    r.check("no attach failure or missing member in the log", not bad, bad[:5])
    errors = r.lines(start, r"\[ERROR\]")
    r.check("no errors in the log", not errors, errors[:10])
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
