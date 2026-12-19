"""
In-game check for Marco's "My RV is stuck" choice with a save whose RV was left away from home (Yoink#33: a player's
RV wedged against a building, the choice missing in the Questline quest mode).

1. After the load the RV stands on its chassis at the saved away pose.
2. Marco's conversation offers "My RV is stuck".
3. Picking it moves the RV to Marco's yard (or home when the yard is taken).
4. The RV can be driven afterwards.

    python tests/stuck_choice.py <slot>

Needs a Debug build of this worktree in the slot and a loaded save as host whose RV is away from home. Screenshots
go to tests/out/. One run per fresh load: afterwards the RV stands in Marco's yard, where the choice is hidden.

    pwsh -File Workspace/tools/session/session.ps1 -Slot <slot> -Build <worktree> -Template <save template> -NoApp
"""
import math
import re
import sys

from check import Run
from elfrige_reports import cam_shot

YARD = (11.72, -18.0)             # the middle of the yard's parking spot (MarcosBodyshop MarcoGarage.YardParkSpot)
CHOICE = "My RV is stuck"
CHOICE_DE = "Mein Wohnmobil steckt fest"   # the slot may run the game in German


def main():
    slot = sys.argv[1] if len(sys.argv) > 1 else "mptest3"
    r = Run(slot)
    log0 = (r.log_path(), 0)

    r.begin("after the load")
    restored = r.lines(log0, r"\[Mobile\] (the RV was parked away|RV on the chassis|spawn|putting the RV|the chassis vanished)")
    for l in restored:
        r.note(l.split("[RVRepairVan] ", 1)[-1])
    r.check("the RV is restored on its chassis at the away pose", any("RV on the chassis" in l for l in restored), restored)
    mode = r.lines(log0, r"\[Questline\] Marco dialogue injected|\[Marco\] RV repair dialogue injected")
    r.note("dialogue path: %s" % (mode[-1].split("] ", 2)[-1] if mode else "none logged"))

    r.begin("Marco's conversation")
    r.talk("marco")
    found = r.continue_to_choices()
    r.note("choices: %r" % found)
    r.shot("stuck-choice-marco")
    label = next((c for c in found if CHOICE in (c or "") or CHOICE_DE in (c or "")), None)
    shown = label is not None
    r.check("Marco offers \"%s\"" % CHOICE, shown, found)
    if not shown:
        r.close_dialog()
        sys.exit(r.summary())

    m = r.mark()
    r.check("the choice can be clicked", r.click(CHOICE if CHOICE in label else CHOICE_DE))
    moved = r.wait_line(m, r"\[Garage\] (Marco recovered the RV into his yard|.*send(s)? the RV home)|\[Mobile\] send home", timeout=10)
    r.check("picking it moves the RV", bool(moved), r.lines(m, r"\[Garage\]|\[Mobile\]"))
    at = re.search(r"into his yard at \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)", moved[-1]) if moved else None
    if at:
        r.check("the RV stands on the yard's parking spot",
                math.dist((float(at.group(1)), float(at.group(3))), YARD) < 1.0, moved[-1])
    r.close_dialog()

    r.begin("driving afterwards")
    m = r.mark()
    r.cmd("rvdrive", wait=2)
    r.check("the driver gets into the RV", bool(r.wait_line(m, r"\[Mobile\] entering the RV as driver", timeout=15)),
            r.lines(m, r"\[Mobile\]"))
    r.cmd("rvdrive exit", wait=1.5)
    cam_shot(r, "stuck-choice-yard", (24, 12, -2), (11.7, 1, -18))
    errors = r.lines(log0, r"\[ERROR\] \[RVRepairVan\]")
    r.check("no RV errors in the log", not errors, errors)
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
