"""
In-game checks for three RV reports from the test kitchen:

1. The night starts while the host sits at the RV's wheel: afterwards the vehicle camera drives the view again
   instead of leaving it at the spot where the driver got in.
2. Marco's "My vehicle is stuck" puts the RV in his yard, free of the shop sign, the hall and the phone booth.
3. The windshield is drawn when the player stands right at it while the RV is away from home.

    python tests/elfrige_reports.py <slot> [stage ...]     stages: sleep marco glass (default: all)

Needs a Debug build of this worktree in the slot and a loaded save as host. The night is ended by clicking through
the daily summary and level-up screens. Screenshots go to tests/out/.
"""
import math
import os
import re
import shutil
import subprocess
import sys
import time

from check import Run, OUT, _workspace_bridge

LOT = (11.72, -18.0, 90)          # Marco's yard, where the windshield is measured
AWAY = (40.0, -60.0, 90)          # a road spot away from home and from Marco's
YARD = (11.72, -18.0)             # the middle of the yard's parking spot (MarcosBodyshop MarcoGarage.YardParkSpot)
S1 = os.path.join(_workspace_bridge(), "s1.py")
CAM = re.compile(r"playerCam=\S+ \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\) overridden=(\w+) parent=(\S+)")


def cam_shot(r, name, eye, target):
    """A free-camera shot copied to tests/out/<name>.png. A person looks at it."""
    out = subprocess.run([sys.executable, S1, "--slot", r.slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target),
                          "--sight", "off", "--hud", "hide"], capture_output=True, text=True, timeout=30)
    found = re.search(r'"path":\s*"([^"]+\.png)"', out.stdout)
    path = found.group(1).replace("\\\\", "\\") if found else None
    if not path or not os.path.isfile(path):
        r.note("cam shot failed: " + (out.stdout + out.stderr).strip()[-300:])
        return None
    os.makedirs(OUT, exist_ok=True)
    target_path = os.path.join(OUT, name + ".png")
    shutil.copyfile(path, target_path)
    r.note("screenshot: " + target_path)
    return target_path


def enter(r):
    m = r.mark()
    r.cmd("rvdrive", wait=2)
    return r.wait_line(m, r"\[Mobile\] entering the RV as driver", timeout=15)


def camera(r):
    for l in r.cmd("rvdrive info", wait=1.0):
        c = CAM.search(l)
        if c:
            return (float(c.group(1)), float(c.group(2)), float(c.group(3))), c.group(4) == "True", c.group(5)
    return None, None, None


def click_through(r, until, timeout=120):
    """Click every Continue the end of the night shows until `until` is logged."""
    m = r.mark()
    end = time.time() + timeout
    while time.time() < end:
        hit = r.lines(m, until)
        if hit:
            return hit
        try:
            r.g.call("ui_click", {"query": "Continue"}, timeout_ms=5000)
        except Exception as e:  # no Continue on screen yet - the night is still running
            r.note("click Continue: %s" % e)
        time.sleep(2)
    return None


def stage_sleep(r):
    r.begin("the night starts at the RV's wheel")
    r.check("the driver gets into the RV", enter(r) is not None)
    before, over_before, _ = camera(r)
    r.check("the vehicle camera holds the view before the night", over_before is True, before)
    m = r.mark()
    r.cmd("rvdrive sleep", wait=2)
    r.check("the night starts", bool(r.wait_line(m, r"\[Debug\] sleep: the night starts now", timeout=10)), r.lines(m, r"\[Debug\]"))
    back = click_through(r, r"\[Mobile\] the night ended at the RV's wheel - the vehicle camera is back")
    r.check("the RV gives the camera back to the vehicle after the night", bool(back), r.lines(m, r"\[Mobile\]"))
    time.sleep(2)
    after, over_after, parent = camera(r)
    r.check("the camera is still overridden after the night", over_after is True, (after, parent))
    near = before is not None and after is not None and math.dist(before, after) < 12
    r.check("the camera stays at the RV after the night", near, "before %s after %s" % (before, after))
    r.shot("elfrige-after-night")
    go_home(r)


def leave_at(r, spot):
    """Get out at home and move the RV away at once: left standing on its spot it goes home about a second later."""
    m = r.mark()
    r.cmd("rvdrive exit", wait=0.2)
    r.cmd("rvdrive tp %s %s %s" % spot, wait=2.5)
    return m


def go_home(r):
    """Out of the RV at its spot: it goes home and the chassis is despawned, so the next stage starts fresh."""
    m = r.mark()
    r.cmd("rvdrive exit", wait=1)
    r.wait_line(m, r"\[Mobile\] chassis despawned", timeout=20)


def stage_marco(r):
    r.begin("Marco recovers the RV")
    r.check("the driver gets into the RV", enter(r) is not None)
    m = leave_at(r, AWAY)
    r.check("the RV stays where it was left", not r.lines(m, r"\[Mobile\] RV back on its spot"), r.lines(m, r"\[Mobile\]|\[Drive\]"))
    m = r.mark()
    r.cmd("rvdrive marco", wait=3)
    yard = r.lines(m, r"\[Garage\] Marco recovered the RV into his yard")
    r.check("Marco puts the RV in his yard", bool(yard), r.lines(m, r"\[Garage\]|\[Debug\] marco|\[Mobile\]"))
    at = re.search(r"into his yard at \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)", yard[-1]) if yard else None
    spot = at is not None and math.dist((float(at.group(1)), float(at.group(3))), YARD) < 1.0
    r.check("the RV stands on the yard's parking spot", spot, yard)
    time.sleep(2)
    cam_shot(r, "elfrige-marco-yard", (24, 12, -2), (11.7, 1, -18))


def stage_glass(r):
    r.begin("the windshield up close, away from home")
    r.check("the driver gets into the RV", enter(r) is not None)
    m = leave_at(r, LOT)
    r.check("the RV stands at Marco's yard", not r.lines(m, r"\[Mobile\] RV back on its spot"), r.lines(m, r"\[Mobile\]|\[Drive\]"))
    lines = r.cmd("rvdrive glass", wait=1.0)
    for l in lines:
        if "[Debug] glass" in l:
            r.note(l.split("[Debug] ", 1)[-1])
    r.check("the redraw has see-through parts", any("see-through slice" in l for l in lines), lines)
    # Standing on the dashboard, facing the windshield, in clear noon light: the glass tint shows or it does not.
    subprocess.run([sys.executable, S1, "--slot", r.slot, "fog", "off"], capture_output=True, timeout=30)
    subprocess.run([sys.executable, S1, "--slot", r.slot, "time", "1200"], capture_output=True, timeout=30)
    r.tp(15.6, 2.1, -17.85, yaw=90)
    time.sleep(1)
    r.check("the bounds margin can be taken off", any("back to their own boxes" in l for l in r.cmd("rvdrive glass narrow")), "")
    time.sleep(1)
    r.shot("elfrige-glass-without-margin")
    r.check("the bounds margin is back on", any("widened" in l for l in r.cmd("rvdrive glass widen")), "")
    time.sleep(1)
    r.shot("elfrige-glass-with-margin")


def main():
    slot = sys.argv[1] if len(sys.argv) > 1 else "mptest"
    stages = sys.argv[2:] or ["sleep", "marco", "glass"]
    r = Run(slot)
    r.begin("setup")
    r.cmd("rvrepair", wait=1.5)
    r.cmd("rvupg 30", wait=1.5)
    for s in stages:
        {"sleep": stage_sleep, "marco": stage_marco, "glass": stage_glass}[s](r)
    errors = r.lines((r.log_path(), 0), r"\[ERROR\] \[RVRepairVan\]")
    r.check("no RV errors in the log", not errors, errors)
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
