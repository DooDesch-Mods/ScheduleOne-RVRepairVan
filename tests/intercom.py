"""
In-game check for the RV's save intercom (board #146: it stands 90 degrees off and pokes through the wall).

1. `rvsave scan` lists every intercom in the scene with the back axis read from its collider: every vanilla one is +x.
2. The RV's intercom is rebuilt from each of them in turn (`rvsave from <n>`): the wall behind it is 0.012 m away and
   the copy stands with the same local rotation every time, so the template does not matter.
3. Two screenshots from different angles, for a person to open.

    python tests/intercom.py <slot>

Needs a Debug build of this worktree in the slot and a loaded save as host.
"""
import re
import sys
import time

from check import Run

SCAN = re.compile(r"rvsave scan: (.+?) active=\w+ euler=\(([\d., -]+)\) right=\(([\d., -]+)\) back axis (\([^)]*\)|-)")
WALL = re.compile(r"surface at (-?[\d.]+): (\S+)")
EULER = re.compile(r"localEuler=\(([^)]*)\)")


def main():
    slot = sys.argv[1] if len(sys.argv) > 1 else "mptest"
    r = Run(slot)
    r.begin("setup")
    r.cmd("rvrepair", wait=1.5)
    r.cmd("rvupg 30", wait=1.5)

    r.begin("every intercom in the scene")
    scan = [SCAN.search(l) for l in r.cmd("rvsave scan", wait=1.0)]
    scan = [m for m in scan if m]
    others = [m for m in scan if "RVRepairVan_SavePoint" not in m.group(1)]
    r.check("the scan finds the vanilla intercoms", len(others) >= 3, len(others))
    for m in others:
        r.check("the back axis of %s is local +x" % m.group(1).split("/")[-3], [float(v) for v in m.group(4).strip("()").split(",")] == [1.0, 0.0, 0.0], m.group(4))

    r.begin("the RV's intercom from each template")
    eulers = set()
    for n in range(len(others)):
        lines = r.cmd("rvsave from %d" % n, wait=1.5)
        wall = next((WALL.search(l) for l in lines if "surface at" in l), None)
        euler = next((EULER.search(l) for l in lines if "rvsave from" in l), None)
        r.check("template %d: the wall behind the RV intercom is 0.012 m away" % n, bool(wall) and abs(float(wall.group(1)) - 0.012) < 0.006,
                wall.group(0) if wall else lines[-3:])
        r.check("template %d: the copy's wall is the RV's door-side wall" % n, bool(wall) and wall.group(2).endswith("Collider_RightRear"), wall.group(2) if wall else "")
        if euler:
            eulers.add(euler.group(1))
    r.check("every template gives the same local rotation", len(eulers) == 1, eulers)

    r.begin("two angles, back to the first template")
    r.cmd("rvsave from 0", wait=1.5)
    for name, args in (("front", "0.9 0.0"), ("side", "0.6 0.9")):
        r.cmd("rvsave look %s" % args, wait=1.0)
        time.sleep(1.5)
        r.shot("intercom-%s" % name)
    r.cmd("rvsave look off", wait=0.5)
    errors = r.lines((r.log_path(), 0), r"\[ERROR\] \[RVRepairVan\]")
    r.check("no RV errors in the log", not errors, errors)
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
