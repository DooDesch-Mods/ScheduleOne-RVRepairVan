"""
In-game check that Marco's RV choices stay listed and grey out with a reason instead of disappearing, the way the
game shows "Pimp my ride" while no vehicle is in the shop.

1. RV in Marco's shop: "My RV is stuck" and "Can you do more to the RV?" are greyed out, "Already in the shop".
   Picking the greyed "My RV is stuck" does nothing.
2. RV at home: "My RV is stuck" is greyed out, "The RV is at home".
3. Engine but no work floor: "Make room for a crew" is greyed out, "Needs the work floor".

    python tests/greyed_choices.py <slot>

Run it right after tests/stuck_choice.py in the same game: that one puts the RV in Marco's yard. Needs a Debug build
of this worktree in the slot, a repaired RV with build-outs, and the host's save. The bridge's UI search does not
list a greyed choice, so validity is read with `rvdrive choices`, which asks the game the way the dialogue canvas
does. Screenshots go to tests/out/ and show the red reasons. Restores the build-out mask it found (rvupg) at the end.
"""
import re
import sys
import time

from check import Run

# The slot may run the game in German; every text is matched in both languages.
STUCK = ("My RV is stuck", "Mein Wohnmobil steckt fest")
MORE = ("Can you do more to the RV?", "Kannst du noch mehr am Wohnmobil machen?")
CREW = ("Make room for a crew", "Platz für eine Crew")
IN_SHOP = ("Already in the shop", "Schon in der Werkstatt")
AT_HOME = ("The RV is at home", "Das Wohnmobil ist zu Hause")
NEEDS_FLOOR = ("Needs the work floor", "Braucht den Arbeitsboden")
LINE = re.compile(r"\[Debug\] choices: '(.*)' valid=(True|False)(?: reason='(.*)')?")


def match(text, words):
    return any(w.lower() in (text or "").lower() for w in words)


def open_marco(r, shot):
    """Open Marco's conversation; every shown choice as (text, valid, reason), with a screenshot."""
    r.talk("marco")
    r.continue_to_choices()
    time.sleep(0.6)
    r.shot(shot)
    out = []
    for l in r.cmd("rvdrive choices", wait=1.0):
        m = LINE.search(l)
        if m:
            out.append((m.group(1), m.group(2) == "True", m.group(3) or ""))
    r.note("choices: %r" % out)
    return out


def greyed(r, choices, label, words, reason):
    c = next((c for c in choices if match(c[0], words)), None)
    r.check("%s is listed" % label, c is not None, choices)
    if c:
        r.check("%s is greyed out with \"%s\"" % (label, reason[0]), not c[1] and match(c[2], reason), c)


def mask(r):
    for l in r.cmd("rvupg", wait=1.0):
        m = re.search(r"mask[=: ]+(\d+)", l)
        if m:
            return int(m.group(1))
    return None


def main():
    slot = sys.argv[1] if len(sys.argv) > 1 else "mptest3"
    r = Run(slot)
    log0 = (r.log_path(), 0)
    start_mask = mask(r)
    r.note("build-out mask at start: %s" % start_mask)

    r.begin("RV in Marco's shop")
    choices = open_marco(r, "greyed-in-shop")
    greyed(r, choices, "\"My RV is stuck\"", STUCK, IN_SHOP)
    greyed(r, choices, "\"Can you do more\"", MORE, IN_SHOP)
    m = r.mark()
    r.cmd("rvdrive marcorv", wait=1.5)
    r.check("the greyed \"My RV is stuck\" does nothing when picked", not r.lines(m, r"\[Garage\] Marco recovered"),
            r.lines(m, r"\[Garage\]"))
    r.close_dialog()

    r.begin("RV at home")
    m = r.mark()
    r.cmd("rvdrive home", wait=3)
    r.note("home: %r" % r.wait_line(m, r"\[Mobile\].*(home|despawned)", timeout=15))
    choices = open_marco(r, "greyed-at-home")
    greyed(r, choices, "\"My RV is stuck\"", STUCK, AT_HOME)
    r.close_dialog()

    r.begin("engine without the work floor")
    r.cmd("rvupg 16", wait=1.5)
    choices = open_marco(r, "greyed-crew")
    greyed(r, choices, "\"Make room for a crew\"", CREW, NEEDS_FLOOR)
    r.close_dialog()
    if start_mask is not None:
        r.cmd("rvupg %d" % start_mask, wait=1.5)
        r.note("build-out mask restored to %d" % start_mask)

    errors = r.lines(log0, r"\[ERROR\] \[RVRepairVan\]")
    r.check("no RV errors in the log", not errors, errors)
    unreg = r.lines(log0, r"grey-out for .* not registered|\[Swallowed\] (ChoiceValidity|CheckChoicePatch)")
    r.check("every grey-out registered and ran clean", not unreg, unreg)
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
