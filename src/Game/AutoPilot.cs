using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>
/// Plays the game by itself for automated testing:
///   Viewwor --autotest &lt;arena 0-4&gt; &lt;seconds&gt; &lt;screenshot folder&gt; [--master] [--hard] [--shots N] [--record video.mp4]
/// It fights like a (decent) player and saves screenshots at regular intervals plus a log.
/// With --record it instead films every other 60 Hz step as a 30 fps video (needs ffmpeg on the PATH), with the game's own sound.
/// </summary>
public class AutoPilot
{
    public int Arena; public float Duration; public string Dir = "autotest"; public bool ForceMaster, God, ForceVicky; public Diff Difficulty = Diff.Normal;
    public int Shots = 8;
    /// <summary>Output video path when filming.</summary>
    public string Record;
    public HitLab Lab; public PhysLab PLab;
    public static bool OverlapLog = Environment.GetEnvironmentVariable("LB_OVERLAP") == "1";
    int ovN, ovOver; float ovWorst; string ovWho = "";
    int solN, solBody, solItem; float solBodyW, solItemW; string solBodyWho = "", solItemWho = "";
    System.Diagnostics.Process enc; int steps, recFrames; byte[] frameBuf;
    public bool Done;
    /// <summary>Guards never grow sure of what they see: for walking a level through from end to end (--ghost).</summary>
    public bool Ghost;
    float stuckT, stuckSide = 1;
    static Vector3? Errand(Game g)
    {
        if (!g.Fighting) return null;
        Vector3? best = null; float bd = float.MaxValue;
        foreach (var p in g.Arena.Pickups) if (!p.Taken && U.FlatDist(p.Pos, g.Hero.Pos) is var d && d < bd) { bd = d; best = p.Pos; }
        if (best == null && g.Arena.Goal != null && g.GoalOpen) best = g.Arena.Goal.Pos;
        return best;
    }
    float maxSuspicion;
    void Result(Game g)
    {
        foreach (var e in g.Enemies) if (e.Alive) log.Add($"ENGINE left standing: {e.Def.Id} {e.State} at ({e.Pos.X:0.0}, {e.Pos.Z:0.0}), hp {e.HP:0}{(e.OnGuard ? ", on guard" : "")}");
        log.Add($"ENGINE guards: surest any was of having seen him {maxSuspicion * 100:0}%");
        Result2(g);
    }
    void Result2(Game g) => log.Add($"ENGINE result: {(g.Screen == Screen.Victory ? "victory" : g.Screen == Screen.Defeat ? "defeat (" + g.DefeatReason + ")" : "unfinished")} at {t:0.0} s; collected {g.Collected} of {g.PickupsTotal}; gang down {g.GangDown} of {g.GangTotal}; game code errors {Scripts.Errors}");
    float t, nextShot, think, blockT, cooldown;
    int shot, focusShots;
    bool holdFocus;
    InputFrame last;
    readonly List<string> log = new();
    readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
    double frameMs; int frames;

    public static bool TryParse(string[] args, out AutoPilot a)
    {
        a = null;
        int i = Array.IndexOf(args, "--autotest");
        if (i < 0 || args.Length < i + 4) return false;
        a = new AutoPilot { Arena = int.Parse(args[i + 1]), Duration = float.Parse(args[i + 2], System.Globalization.CultureInfo.InvariantCulture), Dir = args[i + 3] };
        a.ForceMaster = args.Contains("--master");
        a.God = args.Contains("--god");
        a.ForceVicky = args.Contains("--vicky");
        a.Ghost = args.Contains("--ghost");
        if (args.Contains("--hard")) a.Difficulty = Diff.Hard;
        if (args.Contains("--easy")) a.Difficulty = Diff.Easy;
        if (args.Contains("--lab")) a.Lab = new HitLab(a.log) { Dodges = args.Contains("--dodges"), Gait = args.Contains("--gait"), Moves = args.Contains("--moves"), Far = args.Contains("--far") };
        if (args.Contains("--physlab")) a.PLab = new PhysLab(a.log);
        int r = Array.IndexOf(args, "--record");
        if (r >= 0 && r + 1 < args.Length) a.Record = args[r + 1];
        int s = Array.IndexOf(args, "--shots");
        if (s >= 0 && s + 1 < args.Length) a.Shots = int.Parse(args[s + 1]);
        Directory.CreateDirectory(a.Dir);
        a.nextShot = 3.2f;
        return true;
    }

    public InputFrame Make(Game g, float dt)
    {
        t += dt;
        if (NoDraw && Record == null && OverlapLog && (++ovSteps & 1) == 0 && t > 0.5f)
        {   // (without drawing: the same overlap samples, 30 a second, taken from the simulation)
            var (sb, sbw, si, siw) = g.MeasureSolids();
            solN++; if (sb > 0.03f) solBody++; if (si > 0.03f) solItem++;
            if (sb > solBodyW) { solBodyW = sb; solBodyWho = sbw + $" at {t:0.0}s"; }
            if (si > solItemW) { solItemW = si; solItemWho = siw + $" at {t:0.0}s"; }
            var (dep, who) = g.MeasureBodyOverlap();
            ovN++; if (dep > 0.03f) ovOver++; if (dep > 0.06f) ov6++; if (dep > 0.10f) ov10++;
            if (dep > ovWorst) { ovWorst = dep; ovWho = who + $" at {t:0.0}s"; }
            var (sd, swho, sstrike) = g.MeasureSkinDepth();
            if (sd > 0.03f) { sk3++; if (sstrike) sk3s++; } if (sd > 0.06f) sk6++; if (sd > 0.10f) sk10++;
            if (sd > skWorst) { skWorst = sd; skWho = swho + $" at {t:0.0}s"; }
            if (sd > 0.06f && OvTrace && ovLines < 60) { ovLines++; log.Add($"SKINTRACE t={t:0.00} {sd * 100:0.0} cm {swho}"); }
            if (false && dep > 0.08f && OvTrace && ovLines < 60)
            {
                ovLines++;
                string info = "";
                foreach (var zf in g.Fighters) if (!zf.Removed && zf.State == FState.Attack && zf.Atk != null && who.Contains(zf.Name))
                    info += $" | {zf.Name} {zf.Atk.Kind} t={zf.AtkT:0.00}/{zf.Atk.Startup:0.00}+{zf.Atk.Active:0.00} pace={zf.AtkPace:0.00} reachW={zf.ReachW:0.00} off={zf.ReachOffLen * 100:0}cm lock={zf.LockTarget?.Name} hit={(zf.HitSet.OfType<Fighter>().FirstOrDefault()?.Name)} conn={zf.Connected?.Name} weapon={zf.Atk.UsesWeapon}";
                log.Add($"OVTRACE t={t:0.00} {dep * 100:0.0} cm {who}{info}");
            }
        }
        if (PLab != null)
        {
            g.Lab = true;
            PLab.Update(g, dt);
            if (PLab.Finished) Duration = MathF.Min(Duration, t);
            return PLab.Input(g);
        }
        if (Lab != null)
        {
            g.Lab = true;
            Lab.Update(g, dt);
            if (Lab.Finished) Duration = MathF.Min(Duration, t);
            return Lab.Input(g);
        }
        if (ForceVicky && t > 3f && g.Vicky != null && !g.Vicky.Engaged) g.EngageVicky();
        if (ForceMaster && t > 4f && !g.MasterPhase && g.TimeLeft > 2) g.TimeLeft = 2f;
        var f = new InputFrame();
        var hero = g.Hero;
        if (God) { hero.HP = hero.MaxHP; hero.Stamina = 100; }
        think -= dt; cooldown -= dt; blockT -= dt;

        Fighter target = g.MasterPhase && g.Master != null && g.Master.Arrived ? g.Master : null;
        if (target == null)
        {
            float best = 99;
            foreach (var e in g.Enemies)
                if (e.Alive && e.State is not (FState.Entering or FState.Spectate or FState.Watch))
                { float d = U.FlatDist(e.Pos, hero.Pos); if (d < best) { best = d; target = e; } }
            if (target == null && g.Vicky != null && g.Vicky.Alive && g.Vicky.Engaged) target = g.Vicky;
        }
        // a game of things to find and a place to get to: with nobody to fight (or no blows to fight with) he walks
        // to the nearest thing still lying there, then to the goal
        maxSuspicion = MathF.Max(maxSuspicion, g.Suspicion);
        if (Ghost) foreach (var e in g.Enemies) if (e.OnGuard) e.Suspicion = 0;
        if ((target == null || target is Enemy { OnGuard: true } || !Rules.HeroAttacks) && Errand(g) is { } errand)
        {
            var et = U.Flat(errand - hero.Pos); float ed = et.Length();
            if (ed > 0.15f)
            {
                var dir = et / ed; var cF = U.Dir(g.Cam.Yaw); var cR = U.Right(g.Cam.Yaw);
                f.Move = new Vector2(Vector3.Dot(dir, cR), Vector3.Dot(dir, cF));
                f.CamYaw = U.Wrap(MathF.Atan2(et.X, et.Z) - g.Cam.Yaw) * 2.5f * dt;
                // stuck against something for a second: step round it
                if (U.Flat(hero.Vel).Length() < 0.4f) stuckT += dt; else stuckT = MathF.Max(0, stuckT - dt * 2);
                if (stuckT > 0.8f) { f.Move = new Vector2(Vector3.Dot(U.Right(MathF.Atan2(dir.X, dir.Z)) * stuckSide, cR) * 1f + f.Move.X * 0.3f, Vector3.Dot(U.Right(MathF.Atan2(dir.X, dir.Z)) * stuckSide, cF) + f.Move.Y * 0.3f); if (stuckT > 2.2f) { stuckT = 0; stuckSide = -stuckSide; } }
            }
            return f;
        }
        Vector3 goal = target?.Pos ?? hero.Pos;
        // pick up a nearby weapon now and then
        if (hero.Held == null && g.Prompt.StartsWith("[E] Pick") && U.Chance(0.02f)) f.Interact = true;

        var to = U.Flat(goal - hero.Pos); float dist = to.Length();
        var camF = U.Dir(g.Cam.Yaw); var camR = U.Right(g.Cam.Yaw);
        if (target != null)
        {
            float yawTo = MathF.Atan2(to.X, to.Z);
            f.CamYaw = U.Wrap(yawTo - g.Cam.Yaw) * 2.5f * dt;
            bool threat = target.State == FState.Attack && dist < 2.4f;
            if (threat && blockT <= 0 && U.Chance(0.5f)) blockT = 0.45f;
            if (blockT > 0) f.BlockHeld = true;
            else if (dist > 1.5f)
            {
                var dir = to / MathF.Max(dist, 0.01f);
                f.Move = new Vector2(Vector3.Dot(dir, camR), Vector3.Dot(dir, camF));
            }
            else if (cooldown <= 0)
            {
                holdFocus = hero.Focus >= Player.FocusCost && U.Chance(0.3f);
                if (hero.Held != null && hero.Held.Def.Throwable) f.Light = true;
                else if (kicksOnly || U.Chance(0.25f)) f.Heavy = true; else f.Light = true;
                cooldown = U.F(0.12f, 0.3f);
                if (hero.Stamina < 20 && U.Chance(0.5f)) { cooldown = 0.6f; f.Light = false; f.Heavy = false; }
            }
            if (target.State == FState.Attack && dist < 2f && U.Chance(0.05f)) f.Dodge = true;
            // defences: like a fighter reading the blow - get out of the way just before it lands, then counter
            if (Environment.GetEnvironmentVariable("LB_DODGE_EARLY") == "1" && hero.State is FState.Idle or FState.Move && hero.Stamina > 20)
                foreach (var e in g.Fighters)   // test: a dodge a moment before the man throws (reading him, not the blow)
                    if (e != hero && e.Alive && e.State == FState.Move && U.Flat(e.Pos - hero.Pos).Length() < 1.9f && U.Chance(0.03f)) { f.Dodge = true; log.Add($"defence t={t:0.00}: early dodge, {e.GetType().Name} not yet attacking"); break; }
            foreach (var e in g.Fighters)
            {
                if (e == hero || e.State != FState.Attack || e.LockTarget != hero || e.Atk == null || e == lastDodged) continue;
                float eta = (e.Atk.Startup - e.AtkT) / MathF.Max(0.2f, e.AtkSpeed);
                if (eta > 0.05f && eta < 0.22f && U.Flat(e.Pos - hero.Pos).Length() < 3.2f && hero.Stamina > 20 && U.Chance(0.6f))
                {
                    f.Dodge = true; f.BlockHeld = false; blockT = 0; lastDodged = e;
                    if (U.Chance(0.35f)) f.Move = new Vector2(U.Chance(0.5f) ? -1 : 1, 0);
                    log.Add($"defence t={t:0.00}: {e.GetType().Name} {e.Atk.Kind} coming (eta {eta:0.00}s)");
                    break;
                }
            }
            if (hero.State == FState.Dodge && hero.StateT > hero.DodgeTime * 0.6f && !counterPressed)
            {
                f.Light = true; counterPressed = true; f.Dodge = false;
                log.Add($"defence t={t:0.00}: {hero.DodgeType} -> counter {Defence.Counter(hero.DodgeType).Name}");
            }
            if (hero.State != FState.Dodge) counterPressed = false;
        }
        f.Focus = holdFocus && (f.Light || f.Heavy || g.FocusActive);
        last = f;
        return f;
    }

    unsafe void Film(Game g)
    {
        int w = GetScreenWidth(), h = GetScreenHeight();
        if (enc == null)
        {
            var psi = new System.Diagnostics.ProcessStartInfo("ffmpeg") { RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var x in new[] { "-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgba", "-s", $"{w}x{h}", "-r", "30", "-i", "-",
                     "-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-pix_fmt", "yuv420p", Path.Combine(Dir, "video_only.mp4") })
                psi.ArgumentList.Add(x);
            enc = System.Diagnostics.Process.Start(psi);
            frameBuf = new byte[w * h * 4];
        }
        Rlgl.DrawRenderBatchActive();
        var img = LoadImageFromScreen();
        new ReadOnlySpan<byte>(img.Data, w * h * 4).CopyTo(frameBuf);
        UnloadImage(img);
        enc.StandardInput.BaseStream.Write(frameBuf);
        recFrames++;
        if (OverlapLog)
        {
            var (sb, sbw, si, siw) = g.MeasureSolids();
            solN++; if (sb > 0.03f) solBody++; if (si > 0.03f) solItem++;
            if (sb > solBodyW) { solBodyW = sb; solBodyWho = sbw + $" at {recFrames / 30f:0.0}s"; }
            if (si > solItemW) { solItemW = si; solItemWho = siw + $" at {recFrames / 30f:0.0}s"; }
            var (dep, who) = g.MeasureBodyOverlap();
            ovN++; if (dep > 0.03f) ovOver++;
            if (dep > ovWorst) { ovWorst = dep; ovWho = who + $" at {recFrames / 30f:0.0}s"; }
        }
        if (GaitLog.On) GaitLog.Sample(g, recFrames / 30f);
        if (MotionLog.On) { MotionLog.Sample(g, recFrames / 30f); MotionLog.SampleCam(g.Cam.Cam, recFrames / 30f, g.DodgeCineActive || g.Cam.CineBlend > 0.01f); }
        if (recFrames % 300 == 0)
            log.Add($"t={t:0.0} screen={g.Screen} time={g.TimeLeft:0.0} heroHP={g.Hero?.HP:0} gangLeft={g.GangRemaining}/{g.GangTotal} heroState={g.Hero?.State} hr={g.Hero?.Stress.HeartRate:0} avgFrameMs={frameMs / frames:0}");
        bool end = g.Screen is Screen.Victory or Screen.Defeat;
        float rt = steps / 60f;
        if (end && endHold < 0) endHold = rt + 3f;   // keep the result screen on for 3 seconds
        if ((endHold > 0 && rt >= endHold) || rt >= Duration)
        {
            Done = true;
            Result(g);
            enc.StandardInput.Close(); enc.WaitForExit();
            double secs = recFrames / 30.0;
            string wav = Path.Combine(Dir, "sound.wav");
            Sfx.WriteWav(wav, secs);
            var mux = new System.Diagnostics.ProcessStartInfo("ffmpeg") { UseShellExecute = false };
            foreach (var x in new[] { "-y", "-loglevel", "error", "-i", Path.Combine(Dir, "video_only.mp4"), "-i", wav, "-c:v", "copy", "-c:a", "aac", "-b:a", "160k", "-shortest", "-movflags", "+faststart", Record })
                mux.ArgumentList.Add(x);
            System.Diagnostics.Process.Start(mux).WaitForExit();
            if (BalanceLog.On) BalanceLog.Dump(log);
            if (GaitLog.On) GaitLog.Dump(log);
            EngineLog.Dump(log);
            MotionLog.Close();
            log.Add("free gait calibration (per 0.5 m/s): stride " + string.Join(", ", Fighter.FreeStride.Select(x => x.ToString("0.00"))) + " | swing " + string.Join(", ", Fighter.FreeAmp.Select(x => x.ToString("0.00"))));
            log.Add($"planted feet: {Fighter.Plants} plants, {Fighter.Lifts} lifted by the animation, {Fighter.Steps} steps ({Fighter.StepsStretch} leg at full stretch, {Fighter.StepsTurn} turning, {Fighter.StepsTidy} tidying the stance); IK check: worst ankle error {Fighter.IKErr * 1000:0.0} mm");
            log.Add($"limb controller: largest difference between a limb's end as solved and as the skeleton had it {Fighter.GuardWorstError * 100:0.0} cm");
            if (OverlapLog) log.Add("overlapping parts (frames >3 cm): " + string.Join(", ", Game.OverlapParts.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}")));
            if (OverlapLog) log.Add($"bodies in crates / walls: {100f * solBody / MathF.Max(1, solN):0.0}% of frames more than 3 cm, deepest {solBodyW * 100:0.0} cm ({solBodyWho})");
            if (OverlapLog) log.Add($"items on the floor in a body / box / item: {100f * solItem / MathF.Max(1, solN):0.0}% of frames more than 3 cm, deepest {solItemW * 100:0.0} cm ({solItemWho})");
            if (OverlapLog) log.Add($"held sticks: {Rig.HeldChecks} frames, deepest into anything before clearing {Rig.WorstHeldPenBefore * 100:0.0} cm, after {Rig.WorstHeldPenAfter * 100:0.0} cm ({Rig.WorstHeldWhat})");
            if (Fighter.PlantLog != null) File.WriteAllLines("/tmp/planttrace.txt", Fighter.PlantTrace);
            if (JointFilter.Debug != null) File.WriteAllLines("/tmp/filterlog.txt", JointFilter.Debug);
            log.Add($"leg stabiliser: {JointFilter.Reversals} of {JointFilter.Steps} joint steps held back (a joint flicking back the way it came)");
            if (OverlapLog) log.Add("limbs left >3 cm in after one solve (the first of the two passes included, so before the other body has moved its own part): " + string.Join(", ", Rig.LimbLeftWhat.OrderByDescending(k => k.Value).Take(8).Select(k => $"{k.Key} {k.Value}")));
            if (OverlapLog) log.Add($"limb solver: {Rig.LimbSolves} limbs found in another body, {Rig.LimbLeft3} ({100f * Rig.LimbLeft3 / MathF.Max(1, Rig.LimbSolves):0.0}%) still more than 3 cm in after solving; worst before {Rig.WorstLimbPenBefore * 100:0.0} cm, worst left after solving {Rig.WorstLimbPenAfter * 100:0.0} cm ({Rig.WorstLimbNote})");
            if (OverlapLog) log.Add($"bodies: {ovN} frames, {100f * ovOver / MathF.Max(1, ovN):0.0}% with two bodies more than 3 cm into each other; deepest {ovWorst * 100:0.0} cm ({ovWho}); before separation the deepest was {Game.WorstBodyOverlap * 100:0.0} cm ({Game.WorstBodyPair})");
            log.Add($"hinges (elbows, knees) held inside their range: {Rig.HingeClamps} joint draws, worst {Rig.WorstHinge:0} degrees past the limit; bent BACKWARDS before the limit held them: {Rig.BackBends} joint draws, worst {Rig.WorstBack:0} degrees ({Rig.WorstBackWhat})");
            if (Rig.HingeTrace != null) log.AddRange(Rig.HingeTrace);
            log.Add("sounds: " + Sfx.EventSummary());
            log.Add($"recorded {recFrames} frames ({secs:0.0} s) -> {Record}");
            log.Add($"defences: {g.Hero.Dodges} dodges ({g.DodgeCineCount} in slow motion), {g.Hero.Counters} counters");
            ImpactReport();
            log.Add($"END screen={g.Screen} reason={g.DefeatReason} kos={g.Hero?.KOs} maxCombo={g.Hero?.MaxCombo} dmgTaken={g.Hero?.DamageTaken:0}");
            File.WriteAllLines(Path.Combine(Dir, "log.txt"), log);
        }
    }
    float endHold = -1;

    bool MoveMoment(Game g)
    {
        // Vicky's flip kick and every knockout collapse / get-up get a frame of their own
        var v = g.Vicky;
        if (moveShots < 6 && v != null && v.State == FState.Attack && v.Atk.Kind == AtkKind.VFlip && v.AtkT > lastMoveT + 0.3f)
        { lastMoveT = v.AtkT; log.Add($"vicky flip kick t={v.AtkT:0.00} pos={v.Pos.X:0.0},{v.Pos.Z:0.0}"); return true; }
        if (v != null && v.State != FState.Attack) lastMoveT = -1;
        return false;
    }
    int moveShots, contactShots, dodgeShots; float lastMoveT = -1;
    Fighter lastDodged; bool counterPressed; float lastDodgeShot = -9;

    bool FocusMoment(Game g) => g.FocusActive && focusShots < 3 && g.Hero.State == FState.Attack && g.Hero.AtkT > g.Hero.Atk.Startup * 0.95f && g.Hero.AtkT < g.Hero.Atk.Startup + g.Hero.Atk.Active;
    void ImpactReport()
    {
        if (Game.ImpactLog is { Count: > 0 } il)
            {
                log.Add($"impact effects: {il.Count} blows; the old fixed spot was off from the real landing point by median {il.Select(x => x.err).OrderBy(x => x).ElementAt(il.Count / 2) * 100:0} cm, worst {il.Max(x => x.err) * 100:0} cm; striking surface to skin: median {il.Select(x => x.gap).OrderBy(x => x).ElementAt(il.Count / 2) * 100:0.0} cm, worst {il.Max(x => x.gap) * 100:0.0} cm");
                foreach (var grp in il.GroupBy(x => x.kind)) log.Add($"   {grp.Key,-12} n={grp.Count(),3} old spot off by median {grp.Select(x => x.err).OrderBy(x => x).ElementAt(grp.Count() / 2) * 100:0} cm, max {grp.Max(x => x.err) * 100:0}; gap median {grp.Select(x => x.gap).OrderBy(x => x).ElementAt(grp.Count() / 2) * 100:0.0} cm, max {grp.Max(x => x.gap) * 100:0.0}");
                // while a landed blow is held on the skin (StrikeReach): the striking surface's distance to it, frame by frame
                if (Fighter.ReachLog is { Count: > 0 } rl)
                {
                    log.Add($"held on the skin: {rl.Count} frames; striking surface to skin: median {rl.Select(x => MathF.Abs(x.gap)).OrderBy(x => x).ElementAt(rl.Count / 2) * 100:0.0} cm, 90th percentile {rl.Select(x => MathF.Abs(x.gap)).OrderBy(x => x).ElementAt(rl.Count * 9 / 10) * 100:0.0} cm");
                    foreach (var grp in rl.GroupBy(x => x.kind)) log.Add($"   held {grp.Key,-12} n={grp.Count(),4} |gap| median {grp.Select(x => MathF.Abs(x.gap)).OrderBy(x => x).ElementAt(grp.Count() / 2) * 100:0.0} cm, 90th pct {grp.Select(x => MathF.Abs(x.gap)).OrderBy(x => x).ElementAt(grp.Count() * 9 / 10) * 100:0.0} cm");
                    foreach (var grp in (Fighter.ImpactFrameLog ?? new()).GroupBy(x => x.kind)) log.Add($"   impact {grp.Key,-12} n={grp.Count(),4} |gap| median {grp.Select(x => MathF.Abs(x.gap)).OrderBy(x => x).ElementAt(grp.Count() / 2) * 100:0.0} cm, max {grp.Max(x => MathF.Abs(x.gap)) * 100:0.0} cm");
                }
            }
    }

    static readonly bool kicksOnly = Environment.GetEnvironmentVariable("LB_KICKS") == "1";   // test: kick strings only
    // test: LB_CLOSE=1 films every frame of the hero's jump kick from close beside him (the kicking leg's side)
    static readonly bool closeKick = Environment.GetEnvironmentVariable("LB_CLOSE") == "1";
    int closeShots; bool closeOn;
    bool CloseKick(Game g)
    {
        var h = g.Hero;
        closeOn = closeKick && closeShots < 400 && h != null && h.State == FState.Attack && h.Atk.Kind == AtkKind.JumpKick;
        if (!closeKick) return false;
        if (!closeOn) { g.LabCam = null; return false; }
        var fwd = h.Fwd; var right = Vector3.Normalize(Vector3.Cross(fwd, Vector3.UnitY));
        var mid = h.Pos + fwd * 0.5f + new Vector3(0, 1.0f, 0);
        g.LabCam = new Camera3D(mid + right * 3.2f - fwd * 0.6f + new Vector3(0, 0.25f, 0), mid, Vector3.UnitY, 40, CameraProjection.Perspective);
        return true;
    }
    /// <summary>LB_NODRAW=1: simulate without drawing (one frame in 60), for measuring - the audit reads the
    /// simulation, not the picture, and a lab that took five minutes takes half of one.</summary>
    static readonly bool NoDraw = Environment.GetEnvironmentVariable("LB_NODRAW") == "1";
    int ndSteps, ovSteps, ov6, ov10, ovLines, sk3, sk3s, sk6, sk10; float skWorst; string skWho = "";
    static readonly bool OvTrace = Environment.GetEnvironmentVariable("LB_OVTRACE") == "1";
    public bool ShouldDraw(Game g) => NoDraw && Record == null ? (++ndSteps % 60) == 0 : CloseKick(g) || Record != null || Lab != null || PLab != null ? (++steps & 1) == 0 : g.DodgeCineActive || (g.LastContact != null && contactShots < 40) || (g.Vicky != null && g.Vicky.State == FState.Attack && g.Vicky.Atk.Kind == AtkKind.VFlip) || FocusMoment(g) || t >= nextShot || t >= Duration || g.Screen is Screen.Victory or Screen.Defeat;

    public void AfterDraw(Game g)
    {
        if (Done) return;
        frameMs += sw.Elapsed.TotalMilliseconds; frames++; sw.Restart();
        if (PLab != null) DrawText(PLab.Label, 24, 24, 30, Color.White);
        if (Lab != null)
        {
            Lab.Measure(g);
            DrawText(Lab.Label, 24, 24, 30, Color.White);
            if (Record == null && (int)(t * 30) % 3 == 0)
            {   // without a video: a frame every 0.1 s for the contact sheet
                Rlgl.DrawRenderBatchActive();
                var li = LoadImageFromScreen();
                ExportImage(li, Path.Combine(Dir, $"lab_{Lab.Index}_{(int)(t * 100):00000}.png"));
                UnloadImage(li);
            }
        }
        if (closeOn)
        {
            Rlgl.DrawRenderBatchActive();
            var ki = LoadImageFromScreen();
            ExportImage(ki, Path.Combine(Dir, $"jk_{closeShots:000}_{g.Hero.AtkT:0.000}.png"));
            UnloadImage(ki); closeShots++;
        }
        if (Record != null) { Film(g); return; }
        if (g.LastContact is { } lc && contactShots < 40)
        {
            g.LastContact = null;
            Rlgl.DrawRenderBatchActive();
            var ci = LoadImageFromScreen();
            ExportImage(ci, Path.Combine(Dir, $"contact_{contactShots:00}_{lc.kind}_{lc.res}.png"));
            UnloadImage(ci);
            log.Add($"limbs: worst fist/foot into a body {Rig.WorstLimbPenBefore * 100:0} cm before, {Rig.WorstLimbPenAfter * 100:0.0} cm after ({Rig.WorstLimbNote})");
            log.Add($"held: {Rig.HeldChecks} stick frames, worst into a body {Rig.WorstHeldPenBefore * 100:0} cm before clearing, {Rig.WorstHeldPenAfter * 100:0.0} cm after");
            log.Add($"contact t={t:0.00} {lc.attacker.GetType().Name} {lc.kind} -> {lc.res} dist={U.FlatDist(lc.attacker.Pos, lc.target.Pos):0.00} knock={lc.target.Knock.Length():0.00} J={lc.target.LastImpulse.Length():0.0} gap={lc.attacker.StrikeGap(lc.attacker.Atk, lc.target):0.00}m");
            contactShots++;
        }
        else g.LastContact = null;
        if (g.DodgeCineActive && dodgeShots < 16 && (t - lastDodgeShot) > 0.12f)
        {
            lastDodgeShot = t;
            Rlgl.DrawRenderBatchActive();
            var di = LoadImageFromScreen();
            ExportImage(di, Path.Combine(Dir, $"defence_{dodgeShots:00}_{g.Hero.State}_{g.Hero.DodgeType}.png"));
            UnloadImage(di);
            dodgeShots++;
        }
        if (MoveMoment(g))
        {
            Rlgl.DrawRenderBatchActive();
            var mi = LoadImageFromScreen();
            ExportImage(mi, Path.Combine(Dir, $"move_{moveShots:00}_{(int)t:000}s.png"));
            UnloadImage(mi);
            moveShots++;
        }
        if (FocusMoment(g))
        {
            Rlgl.DrawRenderBatchActive();
            var fi = LoadImageFromScreen();
            ExportImage(fi, Path.Combine(Dir, $"focus_{focusShots:00}_{(int)t:000}s.png"));
            UnloadImage(fi);
            focusShots++;
            log.Add($"focus shot at t={t:0.0} atk={g.Hero.Atk.Kind}");
        }
        bool end = g.Screen is Screen.Victory or Screen.Defeat;
        if (t >= nextShot || end || t >= Duration)
        {
            Rlgl.DrawRenderBatchActive();
            var img = LoadImageFromScreen();
            string name = Path.Combine(Dir, $"shot_{shot:00}_{(int)t:000}s.png");
            ExportImage(img, name);
            UnloadImage(img);
            shot++;
            nextShot += Duration / Shots;
            log.Add($"t={t:0.0} screen={g.Screen} time={g.TimeLeft:0.0} heroHP={g.Hero?.HP:0} st={g.Hero?.Stamina:0} gangLeft={g.GangRemaining}/{g.GangTotal} down={g.GangDown} master={g.MasterPhase} heroState={g.Hero?.State} hr={g.Hero?.Stress.HeartRate:0} enemies={g.Enemies.Count} items={g.Items.Count} parts={Fx.Parts.Count} avgFrameMs={(frames > 0 ? frameMs / frames : 0):0.0} skinMs={(frames > 0 ? Skin.ProfDeform / frames : 0):0.0}");
            frameMs = 0; frames = 0; Skin.ProfDeform = 0;
        }
        if (end || t >= Duration)
        {
            Done = true;
            Result(g);
            log.Add($"defences: {g.Hero.Dodges} dodges ({g.DodgeCineCount} in slow motion), {g.Hero.Counters} counters");
            ImpactReport();
            if (BalanceLog.On) BalanceLog.Dump(log); EngineLog.Dump(log);
            if (GaitLog.On) GaitLog.Dump(log);
            if (OverlapLog && ovN > 0)
            {
                log.Add($"limb controller: largest difference between a limb's end as solved and as the skeleton had it {Fighter.GuardWorstError * 100:0.0} cm");
                if (Fighter.PlantLog != null) File.WriteAllLines("/tmp/planttrace.txt", Fighter.PlantTrace);
                if (Game.PairCount.Count > 0) log.Add("pairs deeper than 6 cm (pair-frames): " + string.Join(", ", Game.PairCount.OrderByDescending(k => k.Value).Take(26).Select(k => $"{k.Key} {k.Value}")));
                log.Add("overlapping parts (frames >3 cm): " + string.Join(", ", Game.OverlapParts.OrderByDescending(k => k.Value).Take(8).Select(k => $"{k.Key} {k.Value}")));
                log.Add($"bodies in crates / walls: {100f * solBody / MathF.Max(1, solN):0.0}% of frames more than 3 cm, deepest {solBodyW * 100:0.0} cm ({solBodyWho})");
                log.Add($"bodies: {ovN} frames, {100f * ovOver / MathF.Max(1, ovN):0.0}% with two bodies more than 3 cm into each other; deepest {ovWorst * 100:0.0} cm ({ovWho})");
                log.Add($"bodies deeper: {100f * ov6 / MathF.Max(1, ovN):0.0}% of frames more than 6 cm, {100f * ov10 / MathF.Max(1, ovN):0.0}% more than 10 cm");
                log.Add($"under the skin: a limb more than 3 cm inside another standing body in {100f * sk3 / MathF.Max(1, ovN):0.0}% of frames (the striking limb in {100f * sk3s / MathF.Max(1, ovN):0.0}%), more than 6 cm in {100f * sk6 / MathF.Max(1, ovN):0.0}%, more than 10 cm in {100f * sk10 / MathF.Max(1, ovN):0.0}%; deepest {skWorst * 100:0.0} cm ({skWho})");
                log.Add("under the skin by part: " + string.Join(", ", Game.SkinParts.OrderByDescending(kv => kv.Value).Take(14).Select(kv => $"{kv.Key} {kv.Value}")));
            }
        log.Add($"END screen={g.Screen} reason={g.DefeatReason} kos={g.Hero?.KOs} slams={g.Hero?.Slams} ringouts={g.Hero?.RingOuts} maxCombo={g.Hero?.MaxCombo} dmgTaken={g.Hero?.DamageTaken:0}");
            File.WriteAllLines(Path.Combine(Dir, "log.txt"), log);
        }
    }
}
