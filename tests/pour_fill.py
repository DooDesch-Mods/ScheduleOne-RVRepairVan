"""
In-game check that a pour at an RV station fills its vessel with the RV parked away (Nexus report: chemistry and mixing
station pour nothing once the RV left its spot). A beaker is held tipped above the boiling flask and above the mixing
bowl; the result line says how much liquid arrived. Without the fix ('rvpour hit vanilla') the stream hits the chassis
and nothing arrives away from home; that run is the reproduction and is reported, not judged.

    python tests/pour_fill.py <slot> [chem,mix]

Needs a Debug build of this worktree in the slot and a loaded save. It repairs the RV, gives it the engine and the
workshop floor, places a chemistry and a mixing station on the RV floor if they are missing, and drives the RV off home
through the debug commands.
"""
import re
import sys

from check import Run

AWAY = "10.05 -18.7 90"   # Marco's yard, far from the RV's own spot
RESULT = re.compile(r"\[Pour\] fill result: (FILLED|NOT FILLED) .*got (-?[\d.]+) L.*Hit fix (on|off), chassis (\w+)\. Stream hits: (.*)\.$")


def fill(r, which, label):
    m = r.mark()
    r.cmd("rvpour fill %s 3" % which, wait=0.5)
    line = r.wait_line(m, r"\[Pour\] fill (result|: no|: the)", timeout=20)
    if line is None or "fill result" not in line:
        r.check(label + ": the fill ran", False, r.lines(m, r"\[Pour\]"))
        return None
    r.note(line.split("[Pour] ", 1)[-1])
    g = RESULT.search(line)
    return {"filled": g.group(1) == "FILLED", "got": float(g.group(2)), "fix": g.group(3) == "on",
            "chassis": g.group(4), "hits": g.group(5)} if g else None


def hit_fix(r, on):
    want = "hit fix on" if on else "hit fix off"
    lines = r.cmd("rvpour hit vanilla", wait=0.5)
    if not any(want in l for l in lines):
        lines = r.cmd("rvpour hit vanilla", wait=0.5)
    r.check("stream fix switched " + ("on" if on else "off"), any(want in l for l in lines), lines)


def ensure_station(r, which, item):
    m = r.mark()
    r.cmd("rvpour fill %s 0.2" % which, wait=0.5)
    if r.lines(m, r"no (chemistry|mixing) station in the RV"):
        lines = r.cmd("rvplace %s 90" % item, wait=3)
        r.check("a %s is placed on the RV floor" % item, any("rvplace: '%s'" % item in l for l in lines), lines)
        m = r.mark()
        r.cmd("rvpour fill %s 0.2" % which, wait=0.5)
    trial = r.wait_line(m, r"\[Pour\] fill result", timeout=10)
    r.check("a trial fill runs at the %s" % item, trial is not None, r.lines(m, r"\[Pour\]"))
    return trial is not None


def main():
    slot = sys.argv[1] if len(sys.argv) > 1 else "mptest"
    vessels = sys.argv[2].split(",") if len(sys.argv) > 2 else ["chem", "mix"]
    r = Run(slot)
    repro = []

    r.begin("setup")
    r.cmd("rvdrive home", wait=3)
    r.cmd("rvrepair", wait=1.5)
    r.cmd("rvupg 18", wait=1.5)   # workshop floor (the build grid) and engine
    # Aboard: with the player away the RV's grid loses a newly built item, and the stations keep their colliders off.
    r.cmd("rvdrive board", wait=2)
    items = {"chem": "chemistrystation", "mix": "mixingstation"}
    # The chemistry station first: every fill pours a beaker from it.
    ok = all(ensure_station(r, v, items[v]) for v in sorted(vessels, key=lambda v: v != "chem"))
    if not ok:
        r.note("setup failed - no station to pour at, the rest of the run would measure nothing")
        sys.exit(r.summary())
    hit_fix(r, True)

    r.begin("at home")
    for which in vessels:
        res = fill(r, which, "home " + which)
        r.check("at home the %s vessel fills" % which, res is not None and res["filled"] and res["chassis"] == "home", res)

    r.begin("parked away")
    m = r.mark()
    r.cmd("rvdrive", wait=3)
    r.cmd("rvdrive exit", wait=0.5)
    r.cmd("rvdrive tp " + AWAY, wait=4)
    bad = r.lines(m, r"\[(Mobile|Drive)\] .*(not ready|no chassis out)")
    r.check("the RV is out on its chassis", not bad, bad)
    if bad:
        r.note("setup failed - the RV did not leave home, the away stages would measure the home floor")
        sys.exit(r.summary())
    for which in vessels:
        hit_fix(r, False)
        before = fill(r, which, "away %s, fix off" % which)
        if before is not None:
            repro.append((which, before))
        hit_fix(r, True)
        after = fill(r, which, "away %s, fix on" % which)
        r.check("parked away the %s vessel fills with the fix" % which,
                after is not None and after["filled"] and after["chassis"] == "out", after)

    r.begin("reproduction without the fix")
    for which, res in repro:
        r.note("%-5s %s, got %.3f L, hits: %s" % (which, "FILLED" if res["filled"] else "NOT FILLED", res["got"], res["hits"]))
    r.check("without the fix a pour away from home fills nothing (the reported bug)",
            any(not res["filled"] for _, res in repro), repro)

    log = r.lines((r.log_path(), 0), r"\[Pour\]")
    r.check("the log names the stream credited to a vessel", any("credited to" in l for l in log), log[-5:])
    errors = r.lines((r.log_path(), 0), r"\[ERROR\] \[RVRepairVan\].*Pour")
    r.check("no pour errors in the log", not errors, errors)

    r.cmd("rvdrive home", wait=3)
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
