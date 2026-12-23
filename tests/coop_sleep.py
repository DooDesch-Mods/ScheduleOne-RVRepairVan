"""
Co-op: one player drives the RV while the partner sleeps (board #145, related #133).

    python tests/coop_sleep.py <host slot> <client slot> [part ...]

Start with a joined pair on a fresh save (tests/coop_up.ps1). Parts, run in this order by default:

    join       the client finishes its character creator
    host       the host drives; the client opens the RV's bed menu and presses Sleep ("Waiting for others...")
    night      the night starts while the host is at the wheel: after the summary the vehicle camera is back and the
               RV still answers the wheel and syncs
    client     the same with the roles swapped: the client drives, the host waits in the bed menu, the night runs
    glass      board #134 in co-op: the partner's flashlight on the RV windshield (screenshots only)

PASS or FAIL per check; the screenshots go to tests/out/ for a person to open. The RV is driven with `rvdrive gas`
(reverse first, so it moves away from the wall behind its spot, then forward on the way back).
"""
import json
import math
import re
import subprocess
import sys
import time

from check import Run
from coop import join
from elfrige_reports import LOT, S1, camera, enter, go_home, leave_at

POS = re.compile(r"\[Drive\] away=\S+ id=\S+ driving=(\w+) .*?pos=\((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\).*?speed=(-?[\d.]+)")


def rv_state(r):
    """(driving, position, speed) of the RV as this machine sees it, or None."""
    for l in r.cmd("rvdrive info", wait=1.0):
        m = POS.search(l)
        if m:
            return m.group(1) == "True", (float(m.group(2)), float(m.group(3)), float(m.group(4))), float(m.group(5))
    return None


def drive(r, throttle, seconds):
    r.cmd("rvdrive gas %s 0" % throttle, wait=0.5)
    time.sleep(seconds)
    r.cmd("rvdrive gas off", wait=0.5)


def synced(a, b, name):
    time.sleep(1.5)
    x, y = rv_state(a), rv_state(b)
    a.note("%s sees the RV: %s" % (a.slot, x))
    a.note("%s sees the RV: %s" % (b.slot, y))
    ok = x is not None and y is not None and math.dist(x[1], y[1]) < 4.0
    a.check("%s: the RV is at the same place on both machines" % name, ok, (x, y))


CAB = (-3.6, 0.9, 0.0)   # where a rider stands in the cab, relative to the chassis at home (9.4, 1.4, -84.0 with the chassis at 13.0, 0.5, -83.7)


def player_pos(r):
    out = subprocess.run([sys.executable, S1, "--slot", r.slot, "where"], capture_output=True, text=True, timeout=30)
    try:
        p = json.loads(out.stdout)["position"]
        return (p[0], p[1], p[2])
    except (ValueError, KeyError, TypeError):
        r.note("where failed: " + (out.stdout + out.stderr)[-200:])
        return None


def rides_along(partner, driver, name):
    """The partner stood in the cab: wherever the RV is now, they are still in it."""
    rv, me = rv_state(driver), player_pos(partner)
    ok = bool(rv and me and abs(me[0] - (rv[1][0] + CAB[0])) < 3.0 and abs(me[2] - rv[1][2]) < 3.0)
    partner.check("%s: the partner in the cab is carried with the RV" % name, ok, (rv and rv[1], me))


def repair_both(h, c):
    """The debug repair is local to one machine; both must see a repaired RV or the client cannot put it on the chassis."""
    for r in (h, c):
        r.cmd("rvrepair", wait=1.5)
        r.cmd("rvupg 30", wait=1.5)


def press_sleep(r):
    """The partner's real path: the bed's interaction opens the sleep menu, its button makes the player ready."""
    r.cmd("rvbed use", wait=1.5)
    r.shot("coop-sleep-%s-menu" % r.slot)
    ok = _click(r, "Sleep")
    time.sleep(1.5)
    r.shot("coop-sleep-%s-waiting" % r.slot)
    return ok


def wait_for_partner(h, c, driver, partner):
    driver.begin("%s drives while %s waits in the bed menu" % (driver.slot, partner.slot))
    repair_both(h, c)
    partner.tp(9.4, 1.4, -84.0, yaw=270)
    driver.check("%s gets into the RV" % driver.slot, enter(driver) is not None)
    time.sleep(2)
    partner.check("%s presses Sleep" % partner.slot, press_sleep(partner))
    before = rv_state(driver)
    drive(driver, -0.7, 3)
    after = rv_state(driver)
    driver.check("the RV moved under the driver's hands while the partner waits", before and after and math.dist(before[1], after[1]) > 3.0, (before, after))
    synced(driver, partner, "after driving")
    rides_along(partner, driver, "after driving")
    driver.shot("coop-sleep-%s-driving" % driver.slot)
    cam, over, _ = camera(driver)
    driver.check("the driver's vehicle camera holds the view", over is True, cam)


def night_at_the_wheel(h, c, driver, partner):
    driver.begin("the night starts while %s is at the wheel" % driver.slot)
    m = driver.mark()
    h.cmd("rvdrive sleep", wait=2)
    driver.check("the night starts", bool(h.lines(m, r"\[Debug\] sleep: the night starts now")) or bool(driver.wait_line(m, r"night starts", timeout=5)))
    end = time.time() + 90
    back = None
    while time.time() < end and not back:
        for r in (h, c):
            try:
                r.g.call("ui_click", {"query": "Continue"}, timeout_ms=5000)
            except Exception:
                pass   # no summary on this machine at this moment
        time.sleep(2)
        back = driver.lines(m, r"\[Mobile\] the night ended at the RV's wheel - the vehicle camera is back")
    driver.check("the driver's camera is back on the vehicle after the night", bool(back), driver.lines(m, r"\[Mobile\]"))
    time.sleep(3)
    cam, over, parent = camera(driver)
    driver.check("the driver's camera is still overridden", over is True, (cam, parent))
    driver.shot("coop-sleep-%s-after-night" % driver.slot)
    partner.shot("coop-sleep-%s-after-night" % partner.slot)
    before = rv_state(driver)
    drive(driver, 0.7, 3)
    after = rv_state(driver)
    driver.check("the RV still answers the wheel after the night", before and after and math.dist(before[1], after[1]) > 3.0, (before, after))
    synced(driver, partner, "after the night")
    rides_along(partner, driver, "after the night")
    driver.cmd("rvdrive gas off", wait=0.3)
    go_home(driver)
    partner.cmd("rvdrive exit", wait=0.3)


def part_host(h, c):
    wait_for_partner(h, c, h, c)


def part_night(h, c):
    night_at_the_wheel(h, c, h, c)


def part_client(h, c):
    wait_for_partner(h, c, c, h)
    night_at_the_wheel(h, c, c, h)


def part_glass(h, c):
    """Board #134 in co-op: the partner's flashlight is a third-person light on the other machine."""
    h.begin("the windshield with the partner's flashlight, away from home")
    repair_both(h, c)
    h.check("the host gets into the RV", enter(h) is not None)
    m = leave_at(h, LOT)
    h.check("the RV stands at Marco's yard", not h.lines(m, r"\[Mobile\] RV back on its spot"), h.lines(m, r"\[Mobile\]"))
    for r in (h, c):
        subprocess.run([sys.executable, S1, "--slot", r.slot, "fog", "off"], capture_output=True, timeout=30)
        subprocess.run([sys.executable, S1, "--slot", r.slot, "time", "2030"], capture_output=True, timeout=30)
    c.cmd("rvdrive glass flash", wait=0.5)
    spots = [("dash", 15.6, 2.1, -17.85, 90), ("front", 21.0, 0.2, -17.85, 270), ("side", 20.0, 0.2, -12.0, 220)]
    for who, other in ((h, c), (c, h)):
        for label, x, y, z, yaw in spots:
            who.tp(x, y, z, yaw=yaw)
            other.tp(x - 2 if label == "dash" else x + 1.5, y, z + 1.0, yaw=yaw)
            time.sleep(1.5)
            who.shot("coop-glass-%s-%s" % (who.slot, label))
    c.cmd("rvdrive glass flashoff", wait=0.5)
    go_home(h)


def _click(r, query):
    try:
        r.g.call("ui_click", {"query": query}, timeout_ms=5000)
        return True
    except Exception as e:
        r.note("click %s: %s" % (query, e))
        return False


PARTS = {"join": join, "host": part_host, "night": part_night, "client": part_client, "glass": part_glass}


def main():
    if len(sys.argv) < 3:
        raise SystemExit(__doc__)
    h, c = Run(sys.argv[1]), Run(sys.argv[2])
    hm, cm = h.mark(), c.mark()
    for name in sys.argv[3:] or ["join", "host", "night", "client"]:
        PARTS[name](h, c)
    errors = h.lines(hm, r"\[ERROR\] \[RVRepairVan\]") + c.lines(cm, r"\[ERROR\] \[RVRepairVan\]")
    h.check("no RV errors in either log", not errors, errors)
    return h.summary()


if __name__ == "__main__":
    sys.exit(main())
