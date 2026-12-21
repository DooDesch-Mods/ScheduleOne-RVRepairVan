"""
In-game check for the windshield with the phone flashlight on while the RV stands away from home (board #134: the glass
disappears up close and flickers with the reflection, the viewing angle and the distance).

Parks the RV at Marco's yard, then takes a shot per (time of day, flashlight, spot) into tests/out/. A person looks at
the shots; the checks only assert that the setup ran. The log lines of `rvdrive glass` name the redrawn glass parts.

    python tests/glass_flash.py <slot> [shot-name-suffix]

Needs a Debug build of this worktree in the slot and a loaded save as host.
"""
import subprocess
import sys
import time

from check import Run
from elfrige_reports import LOT, S1, enter, leave_at, go_home

# (label, x, y, z, yaw): inside on the dashboard facing the windshield, behind it, and outside in front of the glass.
SPOTS = [
    ("dash", 15.6, 2.1, -17.85, 90),
    ("cab-mid", 14.4, 2.1, -17.85, 90),
    ("cab-left", 15.2, 2.1, -17.1, 60),
    ("outside-near", 20.5, 0.2, -17.85, 270),
    ("outside-far", 28.0, 0.2, -17.85, 270),
]


def s1(r, *args):
    subprocess.run([sys.executable, S1, "--slot", r.slot, *args], capture_output=True, timeout=30)


def main():
    slot = sys.argv[1] if len(sys.argv) > 1 else "mptest"
    suffix = sys.argv[2] if len(sys.argv) > 2 else ""
    r = Run(slot)
    r.begin("setup")
    r.cmd("rvrepair", wait=1.5)
    r.cmd("rvupg 30", wait=1.5)
    r.check("the driver gets into the RV", enter(r) is not None)
    m = leave_at(r, LOT)
    r.check("the RV stands at Marco's yard", not r.lines(m, r"\[Mobile\] RV back on its spot"), r.lines(m, r"\[Mobile\]|\[Drive\]"))
    glass = r.cmd("rvdrive glass", wait=1.0)
    for l in glass:
        if "[Debug] glass" in l:
            r.note(l.split("[Debug] ", 1)[-1])
    r.check("the redraw has see-through parts", any("see-through slice" in l for l in glass), glass)
    s1(r, "fog", "off")
    for tod in ("2030", "1200"):
        s1(r, "time", tod)
        for flash in ("off", "on"):
            r.begin("time %s, flashlight %s" % (tod, flash))
            r.cmd("rvdrive glass flash" if flash == "on" else "rvdrive glass flashoff", wait=0.5)
            for label, x, y, z, yaw in SPOTS:
                r.tp(x, y, z, yaw=yaw)
                time.sleep(1.0)
                r.shot("glass-%s-%s-%s%s" % (tod, flash, label, suffix))
                if tod == "2030":
                    for l in r.cmd("rvdrive glass lights", wait=0.5):
                        if "glass: light" in l:
                            r.note(label + ": " + l.split("glass: ", 1)[-1][:230])
    r.cmd("rvdrive glass flashoff", wait=0.5)
    go_home(r)
    errors = r.lines((r.log_path(), 0), r"\[ERROR\] \[RVRepairVan\]")
    r.check("no RV errors in the log", not errors, errors)
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
