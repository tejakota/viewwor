#!/usr/bin/env python3
"""The engine's checks: scripted scenes run without a window, measured by the engine's own audit, held to limits.

    ./run test            everything (under two minutes on two cores)
    ./run test quick      the walking and manoeuvre labs only
    ./run test <name>...  only the named checks (gait moves hits far dodges bench fights game arcade cli samples)

What is measured (docs/TESTING.md has the definitions):
  feet   - a foot carrying weight on the floor that moves faster than 0.3 m/s is sliding; a knee, thigh or ankle
           that goes there, back and there again within three steps is shaking
  blows  - where the striking fist or foot is drawn at the instant the blow is counted
  bodies - momentum through a collision, a standing man against a man on the floor, the furthest any body is moved
           in one step
  cli    - the command line (new, check, inspect, list, schema, doctor): what it prints and how it exits
  samples - the games in games/, played to their end by the autopilot: each ends as its rules say it should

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


def tool(args, cwd=None, timeout=300):
    """Runs the engine's command line (no window, no display needed); returns (exit code, stdout, stderr)."""
    p = subprocess.run([EXE] + args, cwd=cwd or BIN, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=timeout)
    return p.returncode, p.stdout.decode("utf-8", "replace"), p.stderr.decode("utf-8", "replace")


def yes(c, what, ok, detail=""):
    c.rows.append((bool(ok), what, "yes" if ok else ("no " + str(detail))[:60], "yes"))
    c.failed |= not ok


GAMES = ("starter", "duel", "trail", "holdout")


def cli():
    """The command line: new, check, inspect, list, schema, doctor - none of it opens a window."""
    import json
    c = Check("cli")
    t0 = time.time()
    code, out, _ = tool(["version"])
    yes(c, "version", code == 0 and out.startswith("viewwor "))
    code, out, _ = tool(["doctor", "--json"])
    try:
        d = json.loads(out)
    except ValueError:
        d = {}
    yes(c, "doctor: this machine can run the engine", code == 0 and d.get("ok") is True, out[-200:])
    code, out, _ = tool(["list", "--json"])
    try:
        words = json.loads(out)
    except ValueError:
        words = {}
    yes(c, "list: every vocabulary as JSON", code == 0 and all(words.get(k) for k in ("moves", "enemies", "props", "items", "rules", "texts", "poses")))
    code, out, _ = tool(["schema"])
    try:
        schema = json.loads(out)
    except ValueError:
        schema = {}
    yes(c, "schema: a JSON Schema of game.json", code == 0 and "arenas" in schema.get("properties", {}) and "rules" in schema.get("$defs", {}))
    code, _, err = tool(["list", "nonsense"])
    yes(c, "a command not understood exits with 2", code == 2 and "nonsense" in err)

    # the games that ship with the engine have nothing wrong with them (their code is built first, where there is any)
    for g in GAMES:
        folder = os.path.join(ROOT, "games", g)
        if os.path.isdir(os.path.join(folder, "code")):
            code, out, err = tool(["build", folder])
            yes(c, f"build games/{g}: its C# compiles against the engine", code == 0, out + err)
        code, out, _ = tool(["check", folder, "--json", "--strict"])
        try:
            rep = json.loads(out)
        except ValueError:
            rep = {"issues": [{"message": out[-200:]}]}
        yes(c, f"check games/{g}: no errors, no warnings", code == 0 and rep.get("ok") is True, rep.get("issues"))

    # a game.json full of mistakes: each one is found and named
    code, out, _ = tool(["check", os.path.join(ROOT, "tests", "games", "broken"), "--json"])
    try:
        rep = json.loads(out)
    except ValueError:
        rep = {}
    msgs = " | ".join(f"{i['where']}: {i['message']}" for i in rep.get("issues", []))
    yes(c, "check: a broken game exits with 1", code == 1 and rep.get("ok") is False)
    c.limit("check: mistakes found in the broken game", float(rep.get("errors", 0)), least=13)
    for what, needle in (("a mistyped key is suggested", 'did you mean "title"'), ("a mistyped move is suggested", 'did you mean "Jab"'),
                         ("a mistyped rule is suggested", 'did you mean "collect"'), ("a missing model is named", "models/nobody.glb"),
                         ("a kind of enemy without a base is explained", '"base": "Thug"'), ("a hero placed outside the arena", "heroStart at [40, 0] is outside"),
                         ("a pickup inside a crate", "inside a solid prop"), ("rules that cannot be won", "nowhere to get to")):
        yes(c, "check: " + what, needle in msgs, msgs[:80])

    # a character file: the skeleton is read and tied to the engine's bones
    code, out, _ = tool(["inspect", os.path.join(BIN, "assets", "kit", "kabir.glb"), "--json"])
    try:
        m = json.loads(out)
    except ValueError:
        m = {}
    yes(c, "inspect: a sample character is usable", code == 0 and m.get("usable") is True and m.get("character") is True)
    yes(c, "inspect: every part of the body has a joint", m.get("rig") and all(m["rig"].get(k) for k in ("Hips", "Head", "LeftHand", "RightFoot")))
    code, out, _ = tool(["inspect", os.path.join(BIN, "assets", "body.lbm")])
    yes(c, "inspect: a file that is not a model exits with 1", code == 1)

    # a new game from each template checks clean (without --strict: a template with code is not built yet)
    work = os.path.join(WORK, "cli-new")
    shutil.rmtree(work, ignore_errors=True)
    for t in ("brawl", "duel", "trail"):
        folder = os.path.join(work, t)
        code, out, err = tool(["new", folder, "--template", t, "--title", "Test " + t])
        code2, out2, _ = tool(["check", folder, "--json", "--strict"])
        try:
            rep = json.loads(out2)
        except ValueError:
            rep = {}
        yes(c, f"new --template {t}: a game that checks clean", code == 0 and code2 == 0 and rep.get("title") == "Test " + t, (out + err + out2)[-200:])
    folder = os.path.join(work, "coded")
    code, out, err = tool(["new", folder, "--code"])
    code2, out2, err2 = tool(["build", folder])
    code3, out3, _ = tool(["check", folder, "--json", "--strict"])
    yes(c, "new --code: the C# it writes builds and loads", code == 0 and code2 == 0 and code3 == 0 and "1 script" in out3, (out2 + err2 + out3)[-300:])
    code, _, _ = tool(["new", folder])
    yes(c, "new: a folder that has a game is left alone", code == 1)
    c.secs = time.time() - t0
    return c


def samples():
    """The games that ship with the engine, played through by the autopilot without a window: each must end as its
    rules say - a trail followed to its end, a duel won, a yard crossed unseen, a guard who sees, waves held off by code."""
    c = Check("samples")
    g = lambda name: os.path.join(ROOT, "games", name)
    tool(["build", g("holdout")])
    runs = (
        ("duel: the walk - three clues, then the marker", ["--game", g("duel"), "--autotest", "0", "90", "{out}"], r"result: victory .*collected 3 of 3"),
        ("duel: the fight - one man, no gang, no clock", ["--game", g("duel"), "--autotest", "1", "200", "{out}", "--god"], r"result: victory"),
        ("trail: evidence found and the gate reached", ["--game", g("trail"), "--autotest", "0", "150", "{out}", "--ghost"], r"result: victory .*collected 3 of 3; gang down 0"),
        ("a guard who sees the hero ends the game", ["--game", os.path.join(ROOT, "tests", "games", "caught"), "--autotest", "0", "40", "{out}"], r"result: defeat \(caught\)"),
        ("holdout: five waves sent in and counted by C#", ["--game", g("holdout"), "--autotest", "0", "330", "{out}", "--god"], r"result: victory .*gang down (\d+) of \1; game code errors 0"),
    )
    def one(i):
        what, args, want = runs[i]
        code, log, console, secs = engine(f"sample{i}", args, timeout=1500)
        m = re.search(r"ENGINE result: .*", log)
        return what, code, log, console, secs, bool(re.search(want, log)), m.group(0)[15:] if m else "no result"
    with ThreadPoolExecutor(2) as pool:
        for what, code, log, console, secs, ok, got in pool.map(one, range(len(runs))):
            c.secs += secs
            crashed = code != 0 or re.search(r"Unhandled exception|Exception:", console)
            c.rows.append((ok and not crashed, what, got[:44] if not crashed else f"exit {code}", "as its rules say"))
            c.failed |= not ok or bool(crashed)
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
    "cli":    (cli, True),
    "samples": (samples, False),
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
