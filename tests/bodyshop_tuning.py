"""
In-game check that the bodyshop tuning of the RV stays on it: parts put on the RV's chassis are still there after the RV
went home (the chassis is despawned there) and after a save and load, and a removed part stays removed. Also checks
that the stock Veeper does not show inside the RV while its chassis waits for the despawn.

    python tests/bodyshop_tuning.py <slot> [save slot]

Needs Debug builds of this worktree and of Chassis (the 'chassis tune' command) in the slot, plus Marco's Bodyshop,
and a loaded save. It repairs the RV and gives it every upgrade through the debug commands. A screenshot taken right
after the RV went home goes to tests/out/tuning-after-home.png.
"""
import os
import re
import shutil
import subprocess
import sys
import time

from check import Run, OUT, _workspace_bridge

PARTS = ["bodyshop_nitro", "bodyshop_tyres_grip"]


def enter(r):
    m = r.mark()
    r.cmd("rvdrive", wait=2)
    return r.wait_line(m, r"\[Mobile\] entering the RV as driver", timeout=15)


def tuning(r):
    """The tuning lines 'chassis tune' prints for the car the player sits in."""
    return [l for l in r.cmd("chassis tune", wait=1.0) if "[Chassis]" in l]


def has(lines, part):
    return any(part in l for l in lines)


MOVED_HOME = re.compile(r"player moved home with the RV .*from \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\) to \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)")
S1 = os.path.join(_workspace_bridge(), "s1.py")


def cab_shot(r, name):
    """From the cab into the RV's middle, where the old chassis waits for its despawn. A person looks at it."""
    out = subprocess.run([sys.executable, S1, "--slot", r.slot, "cam", "shot", "--eye", "9.6", "2.3", "-84.0",
                          "--target", "14.5", "1.2", "-83.8", "--sight", "off", "--hud", "hide"],
                         capture_output=True, text=True, timeout=30)
    found = re.search(r'"path":\s*"([^"]+\.png)"', out.stdout)
    path = found.group(1).replace("\\\\", "\\") if found else None
    if not path or not os.path.isfile(path):
        r.note("cam shot failed: " + (out.stdout + out.stderr).strip()[-300:])
        return None
    os.makedirs(OUT, exist_ok=True)
    target = os.path.join(OUT, name + ".png")
    shutil.copyfile(path, target)
    r.note("screenshot: " + target)
    return target


def go_home(r, shot=None):
    """Leave the wheel on the home spot and wait for the despawn. Returns the mark taken before the exit."""
    m = r.mark()
    r.cmd("rvdrive exit", wait=0.5)
    home = r.wait_line(m, r"\[Mobile\] RV back on its spot", timeout=30)
    if home and shot:
        time.sleep(0.8)
        cab_shot(r, shot)
    gone = r.wait_line(m, r"\[Mobile\] chassis despawned", timeout=15)
    return m, home, gone


def main():
    slot = sys.argv[1] if len(sys.argv) > 1 else "mptest"
    save_slot = int(sys.argv[2]) if len(sys.argv) > 2 else 5
    r = Run(slot)

    r.begin("setup")
    r.cmd("rvrepair", wait=1.5)
    r.cmd("rvupg 30", wait=1.5)
    r.check("the driver gets into the RV", enter(r) is not None)

    r.begin("parts on the chassis")
    m = r.mark()
    for part in PARTS:
        r.cmd("chassis tune part " + part, wait=0.8)
    now = tuning(r)
    for part in PARTS:
        r.check(part + " is on the chassis", has(now, part), now)
    stored = r.lines(m, r"\[Tuning\] the RV's .* stored with the RV")
    r.check("the RV stores the parts", len(stored) >= len(PARTS), r.lines(m, r"\[Tuning\]"))

    r.begin("after the trip home")
    m, home, gone = go_home(r, shot="tuning-after-home")
    r.check("the RV went home", home is not None, r.lines(m, r"\[Mobile\]"))
    r.check("the chassis was despawned", gone is not None, r.lines(m, r"\[Mobile\]"))
    moved = [MOVED_HOME.search(l) for l in r.lines(m, r"player moved home with the RV")]
    moved = [x for x in moved if x]
    lift = (float(moved[-1].group(5)) - float(moved[-1].group(2))) if moved else None
    r.check("the player stays at the same height when the RV snaps home", lift is not None and abs(lift) < 0.25,
            "lift %s m: %s" % (lift, r.lines(m, r"player moved")))
    kit = r.lines(m, r"\[Chassis\] \[Interior\] veeper net .* kit renderer")
    hidden = r.lines(m, r"\[Mobile\] the old chassis stayed hidden until its despawn")
    r.check("the old chassis stayed hidden until the despawn", bool(hidden), (kit, r.lines(m, r"\[Mobile\]")))
    r.check("the driver gets into the RV again", enter(r) is not None)
    m2 = r.mark()
    now = tuning(r)
    for part in PARTS:
        r.check(part + " is on the new chassis", has(now, part), now)

    r.begin("after a save and load")
    go_home(r)
    r.save()
    m = r.load(save_slot)
    loaded = r.lines(m, r"\[State\] loaded:")
    r.check("the save holds the tuning", any("tuning=" + str(len(PARTS)) in l for l in loaded), loaded)
    r.check("the driver gets into the RV after the load", enter(r) is not None)
    now = tuning(r)
    for part in PARTS:
        r.check(part + " is on the chassis after the load", has(now, part), now)

    r.begin("a removed part stays removed")
    m = r.mark()
    r.cmd("chassis tune remove booster", wait=1.0)
    r.check("the RV drops the nitro from its save", bool(r.lines(m, r"\[Tuning\] the RV's part\.booster is back to stock")), r.lines(m, r"\[Tuning\]"))
    go_home(r)
    r.check("the driver gets into the RV again", enter(r) is not None)
    now = tuning(r)
    r.check("bodyshop_nitro is gone", not has(now, "bodyshop_nitro"), now)
    r.check("bodyshop_tyres_grip is still on", has(now, "bodyshop_tyres_grip"), now)
    go_home(r)

    errors = r.lines((r.log_path(), 0), r"\[ERROR\] \[RVRepairVan\]")
    r.check("no RV errors in the log", not errors, errors)
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
