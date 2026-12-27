#!/usr/bin/env python3
"""The engine's checks: scripted scenes run without a window, measured by the engine's own audit, held to limits.

    ./run test            everything (under two minutes on two cores)
    ./run test quick      the walking and manoeuvre labs only
    ./run test <name>...  only the named checks (gait moves hits far dodges bench fights game arcade trail)

What is measured (docs/TESTING.md has the definitions):
  feet   - a foot carrying weight on the floor that moves faster than 0.3 m/s is sliding; a knee, thigh or ankle
           that goes there, back and there again within three steps is shaking
  blows  - where the striking fist or foot is drawn at the instant the blow is counted
  bodies - momentum through a collision, a standing man against a man on the floor, the furthest any body is moved
           in one step

The limits are set above what the engine measures today (in the table each check prints) with room for the
differences between machines - a fight is not repeatable across builds, so its limits are wide. A check fails when a
change makes the engine measurably worse, when the engine crashes, or when it stops producing its report.

VIEWWOR_BIN: the folder with the built engine (default: bin/Release/net8.0).
"""
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
from concurrent.futures import ThreadPoolExecutor

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BIN = os.environ.get("VIEWWOR_BIN") or os.path.join(ROOT, "bin", "Release", "net8.0")
EXE = os.path.join(BIN, "Viewwor.exe" if os.name == "nt" else "Viewwor")
WORK = os.environ.get("VIEWWOR_TEST_OUT") or tempfile.mkdtemp(prefix="viewwor-test-")


def engine(name, args, env=None, draw=False, timeout=900):
    """Runs the engine on one scripted scene; returns (exit code, its report, its console output)."""
    out = os.path.join(WORK, name)
    cmd = [EXE] + [a.replace("{out}", out) for a in args]
    if sys.platform.startswith("linux") and not os.environ.get("DISPLAY") and not os.environ.get("WAYLAND_DISPLAY"):
        if not shutil.which("xvfb-run"):
            sys.exit("no display and no xvfb-run: install xvfb (apt install xvfb)")
        cmd = ["xvfb-run", "-a", "-s", "-screen 0 1280x720x24"] + cmd
    e = dict(os.environ, LB_ENGINELOG="1", LB_NODRAW="0" if draw else "1")
    e.update(env or {})
    t0 = time.time()
    try:
        p = subprocess.run(cmd, cwd=BIN, env=e, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout)
        code, console = p.returncode, p.stdout.decode("utf-8", "replace")
    except subprocess.TimeoutExpired as x:
        code, console = -9, (x.stdout or b"").decode("utf-8", "replace") + "\n(timed out)"
    log = ""
    f = os.path.join(out, "log.txt")
    if os.path.exists(f):
        with open(f, encoding="utf-8", errors="replace") as h:
            log = h.read()
    return code, log, console, time.time() - t0


def num(pattern, text, default=None):
    m = re.search(pattern, text)
    return float(m.group(1)) if m else default


class Check:
    def __init__(self, name):
        self.name, self.rows, self.failed, self.secs = name, [], False, 0.0

    def limit(self, what, value, most=None, least=None, unit=""):
        """One measured value against its limit; a value the report does not contain is a failure."""
        ok = value is not None and (most is None or value <= most) and (least is None or value >= least)
        lim = f"at most {most:g}" if most is not None else f"at least {least:g}"
        self.rows.append((ok, what, "missing from the report" if value is None else f"{value:g}{unit}", lim + unit))
        self.failed |= not ok

    def ran(self, code, log, console):
        ok = code == 0 and "ENGINE" in log and not re.search(r"Unhandled exception|Exception:", console)
        why = "" if ok else (console.strip().splitlines() or ["no output"])[-1][:160]
        self.rows.append((ok, "the engine ran and wrote its report", "yes" if ok else f"no (exit {code}) {why}", "yes"))
        self.failed |= not ok
        return ok


def feet(c, log, slide, cm, shake):
    c.limit("feet sliding, of the steps a foot is on the floor", num(r"feet total: ([\d.]+)%", log), most=slide, unit=" %")
    c.limit("slid per fighter-second", num(r"feet total: [\d.]+% of foot-on-floor steps sliding, ([\d.]+) cm", log), most=cm, unit=" cm")
    c.limit("leg shakes per fighter-second", num(r"leg shake ([\d.]+) per fighter-second", log), most=shake)


def lab(name, args, slide, cm, shake):
    def run():
        c = Check(name)
        code, log, console, c.secs = engine(name, args)
        if c.ran(code, log, console):
            feet(c, log, slide, cm, shake)
        return c
    return run


def bench():
    c = Check("bench")
    code, log, console, c.secs = engine("bench", ["--autotest", "1", "90", "{out}", "--physlab"])
    if not c.ran(code, log, console):
        return c
    c.limit("blows landed, of the 10 thrown", num(r"blows total: (\d+) landed", log), least=9)
    c.limit("blows counted with the limb still short of the skin", num(r"blows total: \d+ landed; (\d+) counted", log), most=0)
    c.limit("worst gap between limb and skin when a blow is counted", num(r"mean gap [\d.]+ cm, worst ([\d.]+) cm", log), most=5, unit=" cm")
    c.limit("blows that missed a man standing still", num(r"misses with the target still locked[^:]*: (\d+)", log), most=1)
    c.limit("times a walker went through the man on the floor, of 3", float(len(re.findall(r"HE WENT THROUGH HIM", log))), most=0)
    c.limit("times he stepped over him or went round him, of 3", float(len(re.findall(r"he stepped over him|he went round him", log))), least=3)
    c.limit("times he stepped over him", float(len(re.findall(r"he stepped over him", log))), least=1)
    m = re.search(r"collision \(run into a standing man\).*?later Arjun ([\d.]+) m/s, he ([\d.]+) m/s.*?momentum before (\d+) kg\.m/s, after (\d+).*?both at ([\d.]+) m/s", log)
    if m:
        va, vb, p0, p1, v = map(float, m.groups())
        c.limit("momentum through a collision, after / before", round(p1 / p0, 3), most=1.08)
        c.limit("momentum through a collision, after / before ", round(p1 / p0, 3), least=0.85)
        c.limit("speed after the collision, off the inelastic value", round(max(abs(va - v), abs(vb - v)), 2), most=0.6, unit=" m/s")
    else:
        c.limit("the collision was measured", None, most=0)
    feet(c, log, 1.5, 6, 1.2)
    return c


def fights():
    """Two seeded, autoplayed fights. The same seed gives the same fight only on the same build and the same machine
    (CI's school yard fight shook its legs 2.3 times a second where this fight, built here, did 1.7), so these are wide."""
    c = Check("fights")
    for arena, seed in ((1, 11), (0, 12)):
        tag = f"fight{arena}"
        code, log, console, secs = engine(tag, ["--autotest", str(arena), "40", "{out}", "--god"], env={"LB_SEED": str(seed), "LB_OVERLAP": "1"})
        c.secs += secs
        if not c.ran(code, log, console):
            continue
        where = "school yard" if arena == 1 else "warehouse"
        c.limit(f"{where}: feet sliding", num(r"feet total: ([\d.]+)%", log), most=2.5, unit=" %")
        c.limit(f"{where}: leg shakes per fighter-second", num(r"leg shake ([\d.]+) per fighter-second", log), most=1.8)
        c.limit(f"{where}: neither foot on the floor, at under 2 m/s", num(r"of the floor in ([\d.]+)% of steps", log), most=14, unit=" %")
        c.limit(f"{where}: an arm or leg over 3 cm inside another man", num(r"standing body in ([\d.]+)% of frames", log), most=5, unit=" % of frames")
        c.limit(f"{where}: any parts over 10 cm into each other", num(r"more than 6 cm, ([\d.]+)% more than 10 cm", log), most=6, unit=" % of frames")
        over = [float(x) for x in re.findall(r"([\d.]+)% of steps above the limit", "\n".join(l for l in log.splitlines() if "peak=" in l))]
        c.limit(f"{where}: a blow drawn faster than a limb moves", max(over) if over else None, most=3, unit=" % of steps")
        c.limit(f"{where}: a limp man's bones stretched", num(r"limp bodies: \d+, bones stretched by at most ([\d.]+)%", log), most=20, unit=" %")
        jumps = [float(x) for x in re.findall(r"jump= *([\d.]+)", log)]
        c.limit(f"{where}: furthest a body is moved in one step", max(jumps) if jumps else None, most=30, unit=" cm")
        c.limit(f"{where}: blows landed", num(r"blows total: (\d+) landed", log), least=5)
    return c


def game():
    """The starter game: a game.json and models, loaded and drawn (three seconds, in software on CI)."""
    c = Check("game")
    folder = os.path.join(ROOT, "games", "starter")
    code, log, console, c.secs = engine("game", ["--game", folder, "--autotest", "0", "3", "{out}", "--god"], draw=True, timeout=1200)
    c.ran(code, log, console)
    shots = [f for f in os.listdir(os.path.join(WORK, "game")) if f.endswith(".png")] if os.path.isdir(os.path.join(WORK, "game")) else []
    c.limit("pictures of the game written", float(len(shots)), least=1)
    bad = re.search(r"game not loaded|game\.json: .*(missing|not found|cannot)", console)
    c.rows.append((not bad, "game.json read without complaint", "yes" if not bad else bad.group(0)[:120], "yes"))
    c.failed |= bool(bad)
    return c


def arcade():
    """LB_PHYS=0: the engine as it was before the physics work - the switch must still give a running game."""
    c = Check("arcade")
    code, log, console, c.secs = engine("arcade", ["--autotest", "1", "10", "{out}", "--god"], env={"LB_PHYS": "0", "LB_SEED": "11"})
    c.ran(code, log, console)
    return c


def trail():
    """The side-on game kind (docs/TRAIL.md): the example chapter is played through by its own written solution -
    the watchman waited out, both doors walked through - and must end at the exit."""
    c = Check("trail")
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    code, _, console, c.secs = engine("trail", ["--game", os.path.join(root, "games", "trail-starter"), "--verify", "--all"], timeout=300)
    done = re.findall(r"^VERIFY (ch\d+) (PASS|FAIL)", console, re.M)
    ok = code == 0 and not re.search(r"Unhandled exception|Exception:", console)
    c.rows.append((ok, "the engine ran the chapter", "yes" if ok else f"no (exit {code})", "yes")); c.failed |= not ok
    c.limit("chapters finished by their written solution", float(len({n for n, r in done if r == "PASS"})), least=1)
    c.limit("chapters that did not finish", float(len({n for n, r in done if r == "FAIL"})), most=0)
    return c


CHECKS = {
    # name: (function, in the quick set)                                         sliding %, cm / s, shakes / s
    "gait":   (lab("gait",   ["--autotest", "0", "30", "{out}", "--lab", "--gait"],     0.5, 1.0, 0.20), True),
    "moves":  (lab("moves",  ["--autotest", "0", "72", "{out}", "--lab", "--moves"],    1.0, 2.0, 0.30), True),
    "hits":   (lab("hits",   ["--autotest", "1", "26", "{out}", "--lab"],               1.0, 20,  0.30), False),
    "far":    (lab("far",    ["--autotest", "1", "26", "{out}", "--lab", "--far"],      1.0, 16,  0.30), False),
    "dodges": (lab("dodges", ["--autotest", "1", "22", "{out}", "--lab", "--dodges"],   1.0, 4,   0.30), False),
    "bench":  (bench, False),
    "fights": (fights, False),
    "game":   (game, False),
    "arcade": (arcade, False),
    "trail":  (trail, False),
}


def main():
    if not os.path.exists(EXE):
        sys.exit(f"no engine at {EXE}: build it first (./run build), or point VIEWWOR_BIN at a built one")
    names = [a for a in sys.argv[1:] if not a.startswith("-")]
    if names == ["quick"]:
        names = [n for n, (_, quick) in CHECKS.items() if quick]
    unknown = [n for n in names if n not in CHECKS]
    if unknown:
        sys.exit(f"no such check: {', '.join(unknown)} (there are: {', '.join(CHECKS)})")
    names = names or list(CHECKS)
    jobs = max(1, min(int(os.environ.get("VIEWWOR_JOBS", "0")) or (os.cpu_count() or 2), 4))
    print(f"viewwor engine checks: {', '.join(names)}  ({jobs} at a time; reports in {WORK})", flush=True)
    t0 = time.time()
    with ThreadPoolExecutor(jobs) as pool:
        results = list(pool.map(lambda n: CHECKS[n][0](), names))
    failed = 0
    for c in results:
        print(f"\n{c.name}  ({c.secs:.0f} s)  {'FAILED' if c.failed else 'ok'}")
        for ok, what, value, lim in c.rows:
            print(f"  {'ok  ' if ok else 'FAIL'}  {what:<58} {value:>22}   ({lim})")
        failed += c.failed
    print(f"\n{len(results) - failed} of {len(results)} checks passed in {time.time() - t0:.0f} s")
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as h:
            h.write("### Engine checks\n\n| check | measured | value | limit | |\n|---|---|---|---|---|\n")
            for c in results:
                for ok, what, value, lim in c.rows:
                    h.write(f"| {c.name} | {what} | {value} | {lim} | {'ok' if ok else '**FAILED**'} |\n")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
