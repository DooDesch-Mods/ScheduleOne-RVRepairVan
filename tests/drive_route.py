"""
In-game check of issue #121: the RV must not be moved by the game or a mod while it drives over open road.

    python tests/drive_route.py <slot> [seconds per leg]

Each leg puts the parked chassis on the road short of a spot, sits the driver in it, holds the throttle and samples the
chassis position twice a second. A leg fails when
  - the game's own relocation rules ran on the RV ([Warp] lines: water warp, stuck button, Marco's recovery,
    out-of-bounds, AI stuck rule), or
  - the position jumps further between two samples than the RV can drive, or
  - the chassis never gets within 25 m of the spot it was aimed at.
Needs a Debug build of this worktree in the slot (the drive commands are Debug-only) and a loaded save. It repairs the
RV and gives it the engine. A last check runs Marco's recovery and expects the probe to name it.
"""
import math
import re
import sys
import time

from check import Run

# name, start x, start z, heading (0 = +z, 90 = +x), aimed-at x, z. Roads of Hyland Point. The west road is left out:
# the highway deck runs over it, and 'rvdrive tp' sets the chassis down on the highest surface.
LEGS = [
    ("north road east", -24, 51, 90, 40, 51),
    ("east road south", 32, 85, 180, 32, 0),
    ("south road east", -8, -105, 90, 44, -105),
]
POS = re.compile(r"\[Drive\] stat \S+ pos=\(([-\d.]+), ([-\d.]+), ([-\d.]+)\) speed=([-\d.]+) km/h")
JUMP = re.compile(r"\[Cargo\] the RV jumped ([\d.]+) m in one frame")
MAX_STEP = 22.0      # metres between two samples 0.5 s apart: 160 km/h
NEAR = 25.0


def sample(r, tag):
    """One position and speed from 'rvdrive stat'."""
    for line in r.cmd("rvdrive stat " + tag, wait=0.2):
        g = POS.search(line)
        if g:
            return float(g.group(1)), float(g.group(2)), float(g.group(3)), float(g.group(4))
    return None


def leg(r, name, sx, sz, heading, ax, az, seconds):
    r.begin(name)
    r.cmd("rvdrive exit", wait=1.0)
    r.cmd("rvdrive tp %s %s %s" % (sx, sz, heading), wait=3)
    r.cmd("rvdrive", wait=2)
    # The set-down itself shows as a jump; only what happens once the driver holds the throttle counts.
    m = r.mark()
    r.cmd("rvdrive gas 1 0", wait=0.3)
    track = []
    end = time.time() + seconds
    while time.time() < end:
        s = sample(r, "t")
        if s:
            track.append(s)
        time.sleep(0.3)
    r.cmd("rvdrive gas off", wait=0.3)
    jumps = [(math.hypot(b[0] - a[0], b[2] - a[2]), a, b) for a, b in zip(track, track[1:])]
    worst = max(jumps, key=lambda j: j[0]) if jumps else None
    nearest = min((math.hypot(p[0] - ax, p[2] - az) for p in track), default=None)
    probe = r.lines(m, r"\[Warp\] ")
    big = [l for l in r.lines(m, JUMP.pattern) if float(JUMP.search(l).group(1)) >= MAX_STEP]
    covered = max((math.hypot(p[0] - sx, p[2] - sz) for p in track), default=0.0)
    r.check(name + ": the RV drove", len(track) >= 5 and covered >= 20, "%d sample(s), %.0f m from the start" % (len(track), covered))
    r.check(name + ": no relocation rule ran on the RV", not probe, probe[:3])
    r.check(name + ": no jump between samples", worst is None or worst[0] <= MAX_STEP,
            "largest step %.1f m from %s to %s" % ((worst[0], worst[1][:3], worst[2][:3]) if worst else (0, None, None)))
    r.check(name + ": no frame jump of %d m or more" % MAX_STEP, not big, big[:3])
    r.check(name + ": reached the spot", nearest is not None and nearest <= NEAR,
            "closest %.1f m, last position %s" % (nearest if nearest is not None else -1, track[-1][:3] if track else None))
    r.cmd("rvdrive exit", wait=1.0)


def main():
    slot = sys.argv[1] if len(sys.argv) > 1 else "mptest6"
    seconds = float(sys.argv[2]) if len(sys.argv) > 2 else 14.0
    r = Run(slot)
    r.begin("setup")
    r.cmd("rvdrive home", wait=3)
    r.cmd("rvrepair", wait=1.5)
    r.cmd("rvupg 16", wait=1.5)
    r.cmd("rvdrive", wait=3)
    for name, sx, sz, heading, ax, az in LEGS:
        leg(r, name, sx, sz, heading, ax, az, seconds)
    # The probe itself: Marco's recovery puts the parked RV in his yard, and the log must name that relocation.
    r.begin("the relocation probe names a move")
    r.cmd("rvdrive tp 10 -40 90", wait=3)
    m = r.mark()
    r.cmd("rvdrive marco", wait=3)
    named = r.lines(m, r"\[Warp\] ")
    r.check("Marco's recovery of the RV is named in the log", bool(named), named[:2])
    errors = r.lines((r.log_path(), 0), r"\[ERROR\] \[RVRepairVan\]")
    r.check("no RV Repair Van errors in the log", not errors, errors[-5:])
    r.cmd("rvdrive home", wait=3)
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
