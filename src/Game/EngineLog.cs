using System.Numerics;

namespace Viewwor;

/// <summary>
/// Physics audit for the automated tests (LB_ENGINELOG=1). Everything a viewer reads as "unreal" is measured on every
/// simulation step, in SI units, against what a human body on a floor can do - so a change to the engine is judged by
/// numbers, before and after:
///   bones        - does a thigh, shin, upper arm or forearm ever change length?
///   inertia      - a body's horizontal acceleration. A man moves himself only by pushing on the floor, so it cannot
///                  exceed the grip of his shoes: a = mu g, about 9 m/s^2 (mu ~ 0.9, rubber on concrete). Anything
///                  above that, outside the instant of a blow, is the code moving a body without a force.
///   velocity     - top speed of the body, and of the striking fist / foot against measured human limits.
///   contact      - at the moment a blow is counted as landed: how far the fist / foot, as drawn, is from the skin;
///                  and how far the limb is then moved in one step to touch it.
///   momentum     - per blow: J delivered, what the target gained (m dv) and what the attacker lost (third law).
///   collision    - bodies sharing space: standing men's legs inside a body lying on the floor.
///   falls        - time from losing balance to the floor.
/// </summary>
public static class EngineLog
{
    public static readonly bool On = Environment.GetEnvironmentVariable("LB_ENGINELOG") == "1";
    public const float Grip = 0.9f * 9.81f;         // the most a pair of shoes can push sideways on a dry floor, m/s^2
    public const float FistMax = 12f, FootMax = 18f; // m/s: the fastest measured punches and kicks of trained fighters
    /// <summary>A label for the test scenario under way (the lab sets it): hits and worst cases are reported with it.</summary>
    public static string Scope = "";
    /// <summary>Report the feet per test scene (the gait lab) rather than per state only.</summary>
    public static bool ScopeFeet;

    // ---------------------------------------------------------------- bones
    static readonly (string name, int a, int b)[] Segs =
    {
        ("thigh.L", Skin.LThigh, Skin.LShin), ("thigh.R", Skin.RThigh, Skin.RShin), ("shin.L", Skin.LShin, Skin.LFoot), ("shin.R", Skin.RShin, Skin.RFoot),
        ("upperarm.L", Skin.LUp, Skin.LFore), ("upperarm.R", Skin.RUp, Skin.RFore), ("forearm.L", Skin.LFore, Skin.LHand), ("forearm.R", Skin.RFore, Skin.RHand),
    };
    static readonly Dictionary<Look, float[]> rest = new();
    static float boneWorst; static string boneAt = ""; static int boneFrames, boneOff;

    /// <summary>Called for every drawn fighter (bones as drawn).</summary>
    public static void Sample(Fighter f)
    {
        if (!On || !f.HasBones) return;
        if (!rest.TryGetValue(f.Look, out var r))
        {
            var b = new Matrix4x4[Skin.BoneCount]; Rig.Capture(f.Look, b, aPose: true);
            rest[f.Look] = r = Segs.Select(s => (b[s.b].Translation - b[s.a].Translation).Length()).ToArray();
        }
        boneFrames++; bool any = false;
        for (int i = 0; i < Segs.Length; i++)
        {
            float len = (f.Bones[Segs[i].b].Translation - f.Bones[Segs[i].a].Translation).Length() / f.Scale, d = MathF.Abs(len / r[i] - 1);
            if (d > boneWorst) { boneWorst = d; boneAt = $"{Segs[i].name} of {f.Name}, {What(f)}"; }
            if (d > 0.01f) any = true;
        }
        if (any) boneOff++;
    }

    static string What(Fighter f) => f.State == FState.Attack && f.Atk != null ? "Attack " + f.Atk.Kind : f.State == FState.Dodge ? "Dodge" : f.State.ToString();

    // ---------------------------------------------------------------- per-step kinematics
    class Track
    {
        public Vector3 Pos, Vel, Smooth; public bool Has, HasVel; public float HitT = -9;
        public readonly Queue<(float t, Vector3 v)> Hist = new();
        public Vector3 Strike; public bool HasStrike; public AttackDef Atk; public float StrikeSpeed, StrikeRel;
        public float FallT = -1;
    }
    static readonly Dictionary<Fighter, Track> tracks = new();
    class Stat { public int N, Over; public float MaxA, MaxV, MaxJump; public string At = ""; }
    static readonly SortedDictionary<string, Stat> kin = new();
    class LimbStat { public int N, Over; public float Peak, PeakRel, Snap; public string At = ""; }
    static readonly SortedDictionary<string, LimbStat> limb = new();
    static int legTicks, legIn; static float legWorst; static string legAt = "";
    static readonly Dictionary<string, (int n, int inside, float worst)> legByScope = new();
    static readonly List<float> fallTimes = new();
    static float simT;
    public static float SimT => simT;

    // ---------------------------------------------------------------- feet and legs
    // sliding: a foot whose sole is on the floor does not move over it. Each step, for each foot that carries the
    // body - its lowest sole point within 5 mm of the floor, now and a step ago (a foot that was in the air a step ago
    // has come down in this step: that is a landing, not a slide) - the least horizontal travel of the sole points
    // near the floor is the slide; more than 0.3 m/s is counted.
    // shaking: a knee, a thigh or an ankle that goes one way and straight back the other within two steps.
    static readonly Vector3[] Sole = { new(0, -0.10f, -0.045f), new(0, -0.10f, 0.15f), new(0, -0.095f, 0.22f) };
    class FootTrack { public readonly Vector3[] P = new Vector3[3]; public bool Has; public float LowWas = 1; public float Knee, dKnee; public Vector3 Thigh, dThigh, Ank, dAnk; public bool HasD, RK, RT, RA; }
    class Feet { public readonly FootTrack[] F = { new(), new() }; public Vector3 Pos; }
    static readonly Dictionary<Fighter, Feet> feet = new();
    class SlideStat { public int Slow, NoFoot; public int Down, Sliding; public float Slid, Travel, Secs; public int KneeFlick, ThighFlick, AnkFlick; public float WorstSlide; public string At = ""; }
    static readonly SortedDictionary<string, SlideStat> slide = new();
    // ---- which part of a step moved a body furthest (a body should never be put somewhere: every cause of a jump is named)
    static readonly Dictionary<Fighter, Vector3> stagePos = new();
    static readonly List<string> bigJumps = new();
    static readonly Dictionary<Fighter, float> stageKnock = new();
    static readonly SortedDictionary<string, (int n, float max, string at)> jumpBy = new();
    public static void Stage(Game g, string stage)
    {
        if (!On) return;
        foreach (var f in g.Fighters)
        {
            if (f.Removed) continue;
            if (stage != "start" && stagePos.TryGetValue(f, out var p0))
            {
                float d = U.Flat(f.Pos - p0).Length();
                if (d > 0.4f && bigJumps.Count < 12) bigJumps.Add($"ENGINE   big jump t={simT:0.00} {stage}: {f.Name} {f.State} t={f.StateT:0.00} {d * 100:0} cm from {p0.X:0.0},{p0.Z:0.0} to {f.Pos.X:0.0},{f.Pos.Z:0.0}; vel {U.Flat(f.Vel).Length():0.0} knock {U.Flat(f.Knock).Length():0.0} ignoreBounds={f.IgnoreBounds}");
                if (d > 0.12f)
                {
                    string k = $"{stage,-18} {(f.IsPlayer ? "Arjun " : "others")} {f.State}";
                    var v = jumpBy.GetValueOrDefault(k);
                    jumpBy[k] = (v.n + 1, MathF.Max(v.max, d), d > v.max ? $"{f.Name} t={simT:0.0}" : v.at);
                }
            }
            {
                float kn = U.Flat(f.Knock).Length(), k0 = stageKnock.GetValueOrDefault(f);
                if (kn > k0 + 6f && bigJumps.Count < 24) bigJumps.Add($"ENGINE   knock t={simT:0.00} during {stage}: {f.Name} {f.State} t={f.StateT:0.00} knock {k0:0.0} -> {kn:0.0} m/s, vel {U.Flat(f.Vel).Length():0.0}, at {f.Pos.X:0.0},{f.Pos.Z:0.0}{(f is Enemy en ? " kind " + en.Kind : "")}");
                stageKnock[f] = kn;
            }
            stagePos[f] = f.Pos;
        }
    }
    static readonly SortedDictionary<string, (int n, float slid)> slideBy = new();
    static readonly bool Detail = Environment.GetEnvironmentVariable("LB_FEETDETAIL") == "1";

    static readonly string feetTrace = Environment.GetEnvironmentVariable("LB_FEETTRACE");
    // LB_TRACEWHO=<part of a name> LB_TRACET=<from>,<to>: in a fight, trace that fighter's feet between those times
    static readonly string traceWho = Environment.GetEnvironmentVariable("LB_TRACEWHO");
    static readonly float traceT0 = float.Parse((Environment.GetEnvironmentVariable("LB_TRACET") ?? "0,1e9").Split(',')[0], System.Globalization.CultureInfo.InvariantCulture),
                          traceT1 = float.Parse((Environment.GetEnvironmentVariable("LB_TRACET") ?? "0,1e9").Split(',')[1], System.Globalization.CultureInfo.InvariantCulture);
    static readonly List<string> feetLines = new();
    /// <summary>LB_SLIDESTRICT=1: a foot's landing step counts as a slide too (as it was first measured).</summary>
    static readonly bool BothEnds = Environment.GetEnvironmentVariable("LB_SLIDESTRICT") != "1";
    static readonly List<string> slideLog = Environment.GetEnvironmentVariable("LB_SLIDELOG") != null ? new() : null;
    static float slideNow;
    static void FeetStep(Game g, float dt)
    {
        foreach (var f in g.Fighters)
        {
            if (f.Removed || f.WasPlaced || !f.HasBones || f.Pos.Y > 0.01f || f.State is FState.Falling or FState.Grabbed or FState.Entering or FState.Fall or FState.Down or FState.KO or FState.GetUp)
            { feet.Remove(f); continue; }
            if (!feet.TryGetValue(f, out var ft)) feet[f] = ft = new Feet { Pos = f.Pos };
            string key = (f.IsPlayer ? "Arjun  " : "others ") + (f.State == FState.Attack && f.AtkPace <= 0 && Phys.On ? "Attack (stepping in)" : f.State == FState.Attack ? "Attack" : What(f));
            if (ScopeFeet && Scope != "") key = Scope + " / " + key;
            // which feet carry him: the lower sole, and the other one too if it is level with it (both on the floor)
            float lowL = float.MaxValue, lowR = float.MaxValue;
            for (int i = 0; i < 3; i++) { lowL = MathF.Min(lowL, Vector3.Transform(Sole[i], f.Bones[Skin.LFoot]).Y); lowR = MathF.Min(lowR, Vector3.Transform(Sole[i], f.Bones[Skin.RFoot]).Y); }
            float lowest = MathF.Min(lowL, lowR);
            if (!slide.TryGetValue(key, out var st)) slide[key] = st = new SlideStat();
            st.Secs += dt; st.Travel += U.Flat(f.Pos - ft.Pos).Length(); ft.Pos = f.Pos;
            // (kept honest: a foot that is lifted does not slide - so how often a body that is not running has neither
            // foot on the floor is counted too)
            if (U.Flat(f.Vel + f.Knock).Length() < 2f * f.Scale) { st.Slow++; if (lowest - f.Pos.Y > 0.015f * f.Scale) { st.NoFoot++;
                if (slideLog != null && slideLog.Count < 20000) slideLog.Add($"AIR {g.FightTime:0.000} {f.Name.Replace(' ', '_')} {(f.State == FState.Attack && f.Atk != null ? "Attack:" + f.Atk.Kind : f.State.ToString())} L={f.FootModeOf(0).Split(' ')[0]} R={f.FootModeOf(1).Split(' ')[0]} fw={(f.SteppedFootwork ? "fw" : "free")} low={(lowest - f.Pos.Y) * 100:0.0} at={f.AtkT:0.00} v={U.Flat(f.Vel + f.Knock).Length():0.0} g={f.Pose.Ground}"); } }
            for (int s = 0; s < 2; s++)
            {
                var k = ft.F[s];
                int fb = s == 0 ? Skin.LFoot : Skin.RFoot, sb = s == 0 ? Skin.LShin : Skin.RShin, tb = s == 0 ? Skin.LThigh : Skin.RThigh;
                var m = f.Bones[fb];
                int low = 0; float lowY = float.MaxValue; var now = new Vector3[3];
                for (int i = 0; i < 3; i++) { now[i] = Vector3.Transform(Sole[i], m); if (now[i].Y < lowY) { lowY = now[i].Y; low = i; } }
                var hip = f.Bones[tb].Translation; var knee = f.Bones[sb].Translation; var ank = m.Translation;
                var thigh = Vector3.Normalize(knee - hip);
                float kneeAng = MathF.Acos(Math.Clamp(Vector3.Dot(thigh, Vector3.Normalize(ank - knee)), -1, 1)) * 57.2958f;
                var ankRel = ank - f.Pos;                       // against the body: shaking, not travelling
                if (k.Has)
                {
                    slideNow = -1;
                    if (lowY - lowest < 0.004f * f.Scale && lowY - f.Pos.Y < 0.005f * f.Scale && (k.LowWas < 0.005f * f.Scale || !BothEnds))
                    {
                        float d = float.MaxValue;
                        for (int i = 0; i < 3; i++) if (now[i].Y - lowY < 0.015f * f.Scale) d = MathF.Min(d, U.Flat(now[i] - k.P[i]).Length());
                        st.Down++;
                        if (d / dt > 0.3f)
                        {
                            string mk = $"{(f.IsPlayer ? "Arjun " : "others")} {(f.State == FState.Attack ? (f.AtkPace <= 0 && Phys.On ? "Attack-stepping-in" : "Attack") + (Detail && f.Atk != null ? " " + f.Atk.Name : "") : f.State.ToString()),-18} {(f.SteppedFootwork ? "footwork" : "free    ")} foot {f.FootModeOf(s).Split(' ')[0],-7} {(d / dt > 2 ? "fast" : "slow")}{(Detail ? (U.Flat(f.Vel + f.Knock).Length() is var bv && bv < 0.5f ? " body<0.5" : bv < 2 ? " body<2" : " body>2") : "")}";
                            var sb0 = slideBy.GetValueOrDefault(mk); slideBy[mk] = (sb0.n + 1, sb0.slid + d);
                        }
                        if (d / dt > 0.3f && slideLog != null && slideLog.Count < 20000) slideLog.Add($"{g.FightTime:0.000} {f.Name} {What(f)} {(f.Atk != null && f.State == FState.Attack ? f.Atk.Kind.ToString() : "-")} {(s == 0 ? 'L' : 'R')} {f.FootModeOf(s).Split(' ')[0]} {(f.SteppedFootwork ? "fw" : "free")} slide={d / dt:0.00} d={d * 1000:0.0}mm body={U.Flat(f.Vel + f.Knock).Length():0.0} dt={dt * 1000:0.0}");
                        slideNow = d / dt;
                        if (d / dt > 0.3f) { st.Sliding++; st.Slid += d; if (d / dt > st.WorstSlide) { st.WorstSlide = d / dt; st.At = $"{f.Name} t={simT:0.0}{(Scope != "" ? " " + Scope : "")}"; } }
                    }
                    if (feetTrace != null && (traceWho != null ? f.Name.Contains(traceWho) && g.FightTime >= traceT0 && g.FightTime <= traceT1 : feetTrace.StartsWith("@") ? f.IsPlayer && Scope.Contains(feetTrace.Substring(1)) : Scope.Contains(feetTrace) && !f.IsPlayer) && f.State != FState.Spectate && feetLines.Count < 9000)
                        feetLines.Add($"{simT:0.000} {Scope} {f.Name} {What(f)} v={U.Flat(f.Vel + f.Knock).Length():0.00} {(s == 0 ? 'L' : 'R')} low={low} y={(lowY - f.Pos.Y) * 100:0.0}cm other={(lowY - lowest) * 100:0.0} kn={U.Flat(f.Knock).Length():0.0} mv={U.Flat(f.MoveVel).Length():0.0} slide={slideNow:0.00} speed={U.Flat(now[low] - k.P[low]).Length() / dt:0.00} knee={kneeAng:0} mode={f.FootModeOf(s)} | {(f.SteppedFootwork ? "footwork" : "free")} {f.GaitMode} t={f.StateT:0.00} dir={(U.Flat(f.Vel + f.Knock).Length() > 0.1f ? U.Wrap(MathF.Atan2((f.Vel + f.Knock).X, (f.Vel + f.Knock).Z) - f.Facing) * 57.3f : 0):0} face={f.Facing * 57.3f:0}");
                    float dK = kneeAng - k.Knee; var dT = thigh - k.Thigh; var dA = ankRel - k.Ank;
                    if (k.HasD)
                    {
                        // a shake is there-back-there: two reversals on consecutive steps (one reversal alone is a leg
                        // changing direction, as it does at every toe-off)
                        bool rk = dK * k.dKnee < 0 && MathF.Min(MathF.Abs(dK), MathF.Abs(k.dKnee)) > 2.5f;
                        bool rt = Vector3.Dot(dT, k.dThigh) < 0 && MathF.Min(dT.Length(), k.dThigh.Length()) > 0.035f;     // ~2 degrees
                        bool ra = Vector3.Dot(dA, k.dAnk) < 0 && MathF.Min(dA.Length(), k.dAnk.Length()) > 0.015f * f.Scale;
                        if (slideLog != null && (rk && k.RK || rt && k.RT || ra && k.RA) && slideLog.Count < 20000)
                            slideLog.Add($"SHAKE {g.FightTime:0.000} {f.Name.Replace(' ', '_')} {(f.State == FState.Attack && f.Atk != null ? "Attack:" + f.Atk.Kind : f.State.ToString())} {(s == 0 ? 'L' : 'R')} {f.FootModeOf(s).Split(' ')[0]} led={(f.LegGuarded(s) ? 1 : 0)} {(rk && k.RK ? "K" : "")}{(rt && k.RT ? "T" : "")}{(ra && k.RA ? "A" : "")} knee={dK:0.0}/{k.dKnee:0.0} thigh={dT.Length() * 57.3f:0.0} ank={dA.Length() * 100:0.0}cm dt={dt * 1000:0.0} v={U.Flat(f.Vel + f.Knock).Length():0.0}");
                        if (rk && k.RK) st.KneeFlick++; if (rt && k.RT) st.ThighFlick++; if (ra && k.RA) st.AnkFlick++;
                        k.RK = rk; k.RT = rt; k.RA = ra;
                    }
                    k.dKnee = dK; k.dThigh = dT; k.dAnk = dA; k.HasD = true;
                }
                Array.Copy(now, k.P, 3); k.Knee = kneeAng; k.Thigh = thigh; k.Ank = ankRel; k.Has = true; k.LowWas = lowY - f.Pos.Y;
            }
        }
    }

    /// <summary>A blow or a wall has just changed this body's velocity: an impulse, not self-propulsion.</summary>
    public static void Struck(Fighter f) { if (On) T(f).HitT = simT; }
    /// <summary>A test moved this body by hand: start measuring it afresh.</summary>
    public static void Placed(Fighter f) { if (On) { tracks.Remove(f); feet.Remove(f); } }
    static Track T(Fighter f) { if (!tracks.TryGetValue(f, out var t)) tracks[f] = t = new Track(); return t; }

    public static Vector3 StrikePoint(Fighter f, Limb l)
    {
        var (bone, off) = l switch
        {
            Limb.LFist => (Skin.LHand, new Vector3(0, -0.085f, 0)), Limb.RFist => (Skin.RHand, new Vector3(0, -0.085f, 0)),
            Limb.LFoot => (Skin.LFoot, new Vector3(0, -0.05f, 0.075f)), Limb.RFoot => (Skin.RFoot, new Vector3(0, -0.05f, 0.075f)),
            Limb.LKnee => (Skin.LShin, new Vector3(0, 0, 0.045f)), Limb.RKnee => (Skin.RShin, new Vector3(0, 0, 0.045f)),
            Limb.LElbow => (Skin.LFore, new Vector3(0, 0, -0.035f)), _ => (Skin.RFore, new Vector3(0, 0, -0.035f))
        };
        return Vector3.Transform(off, f.Bones[bone]);
    }

    /// <summary>Once per simulation step, after everything has moved (and the bones follow this step's pose).</summary>
    public static void Step(Game g, float dt)
    {
        if (!On || dt <= 1e-5f) return;
        simT += dt; lastDt = dt;
        AfterBones();
        foreach (var f in g.Fighters)
        {
            if (f.Removed || f.WasPlaced || f.State is FState.Falling or FState.Grabbed or FState.Entering or FState.Spectate) { tracks.Remove(f); continue; }
            var t = T(f);
            var pos = U.Flat(f.Pos);
            if (t.Has)
            {
                var v = (pos - t.Pos) / dt;
                string key = (f.IsPlayer ? "Arjun  " : "others ") + What(f);
                if (!kin.TryGetValue(key, out var s)) kin[key] = s = new Stat();
                s.N++; s.MaxV = MathF.Max(s.MaxV, v.Length());
                if (t.HasVel)
                {
                    // acceleration over 0.1 s (what the eye sees; a single step's value is noise from the solvers)
                    // (the velocity itself averaged over ~3 steps: contact solvers jitter a body by a centimetre a step)
                    t.Smooth = Vector3.Lerp(t.Smooth, v, 0.4f);
                    t.Hist.Enqueue((simT, t.Smooth));
                    while (t.Hist.Count > 1 && simT - t.Hist.Peek().t > 0.1f) t.Hist.Dequeue();
                    var (t0, v0) = t.Hist.Peek();
                    bool struck = simT - t.HitT < 0.13f;
                    if (!struck && simT - t0 > 0.08f)
                    {
                        float a = (t.Smooth - v0).Length() / (simT - t0);
                        if (a > s.MaxA) { s.MaxA = a; s.At = $"{f.Name} t={simT:0.0}{(Scope != "" ? " " + Scope : "")}"; }
                        if (a > Grip) s.Over++;
                    }
                    if (!struck) s.MaxJump = MathF.Max(s.MaxJump, (v - t.Vel).Length() * dt);
                }
                if (!t.HasVel) t.Smooth = v;
                t.Vel = v; t.HasVel = true;
            }
            t.Pos = pos; t.Has = true;

            // the striking fist / foot
            if (f.HasBones && f.State == FState.Attack && f.Atk != null && !f.Atk.UsesWeapon && Clips.Contact(f.Atk, out var st))
            {
                var p = StrikePoint(f, st.Limb);
                if (t.HasStrike && t.Atk == f.Atk)
                {
                    float sp = (p - t.Strike).Length() / dt, rel = ((p - t.Strike) / dt - t.Vel).Length();
                    t.StrikeSpeed = sp; t.StrikeRel = rel;
                    string key = (f.IsPlayer ? "Arjun  " : "others ") + f.Atk.Kind;
                    if (!limb.TryGetValue(key, out var ls)) limb[key] = ls = new LimbStat();
                    ls.N++;
                    if (sp > ls.Peak) { ls.Peak = sp; ls.At = $"t={simT:0.0} at {f.AtkT:0.00}s of {f.Atk.Startup:0.00}+{f.Atk.Active:0.00}+{f.Atk.Recovery:0.00}, dt={dt * 1000:0.0}ms pace={f.AtkPace:0.00}"; }
                    if (sp > (st.Limb is Limb.LFoot or Limb.RFoot ? FootMax : FistMax) * f.Scale) ls.Over++;
                    ls.PeakRel = MathF.Max(ls.PeakRel, rel);
                }
                t.Strike = p; t.HasStrike = true; t.Atk = f.Atk;
            }
            else t.HasStrike = false;

            // falls
            if (f.State == FState.Fall && t.FallT < 0) t.FallT = simT;
            if (f.State != FState.Fall && t.FallT >= 0) { if (f.State is FState.Down or FState.KO) fallTimes.Add(simT - t.FallT); t.FallT = -1; }
        }
        Legs(g);
        FeetStep(g, dt);
    }

    // ---------------------------------------------------------------- legs in bodies on the floor
    static readonly List<Rig.Shape> shapes = new(); static readonly List<(Vector3 c, float r, int bone)> balls = new();
    static readonly (int a, int b, float r)[] LegSegs = { (Skin.LThigh, Skin.LShin, 0.07f), (Skin.RThigh, Skin.RShin, 0.07f), (Skin.LShin, Skin.LFoot, 0.05f), (Skin.RShin, Skin.RFoot, 0.05f) };

    /// <summary>How deep a standing man's leg or foot is inside a body lying on the floor (m, 0 = clear).</summary>
    public static float LegDepth(Fighter u, Fighter d)
    {
        shapes.Clear(); Rig.BodyShapes(d.Bones, d.Scale, shapes, false); balls.Clear();
        foreach (var s in shapes) Rig.ToBalls(s, balls);
        float worst = -1;
        void Pt(Vector3 p, float r) { foreach (var (c, rr, _) in balls) worst = MathF.Max(worst, rr + r - (p - c).Length()); }
        foreach (var (a, b, r) in LegSegs)
        {
            var pa = u.Bones[a].Translation; var pb = u.Bones[b].Translation;
            for (int i = 1; i <= 5; i++) Pt(Vector3.Lerp(pa, pb, i / 5f), r * u.Scale);
        }
        foreach (int fb in new[] { Skin.LFoot, Skin.RFoot })
            for (int i = 0; i <= 3; i++) Pt(Vector3.Transform(new Vector3(0, -0.04f, 0.05f * i), u.Bones[fb]), 0.04f * u.Scale);
        return worst;
    }

    static void Legs(Game g)
    {
        foreach (var d in g.Fighters)
        {
            if (d.Removed || !d.HasBones || d.State is not (FState.Down or FState.KO)) continue;
            foreach (var u in g.Fighters)
            {
                if (u == d || u.Removed || !u.HasBones || u.State is FState.Down or FState.KO or FState.Fall or FState.Falling or FState.GetUp or FState.Grabbed or FState.Entering) continue;
                if (U.FlatDist(u.Pos, d.Pos) > 2.4f) continue;
                float w = LegDepth(u, d);
                if (w < -0.15f) continue;                // nowhere near it
                legTicks++;
                var sc = legByScope.GetValueOrDefault(Scope);
                sc.n++;
                if (w > 0.03f)
                {
                    legIn++; sc.inside++;
                    if (w > legWorst) { legWorst = w; legAt = $"{u.Name} {What(u)} in {d.Name} t={simT:0.0}"; }
                }
                sc.worst = MathF.Max(sc.worst, w);
                legByScope[Scope] = sc;
            }
        }
    }

    // ---------------------------------------------------------------- blows
    record struct Pre(float Gap, Vector3 TKnock, Vector3 AKnock, Vector3 AVel, float LimbSpeed, float TableSpeed, Vector3 Limb, float Dt);
    static float lastDt = 1f / 60;
    static Pre pre;
    class HitStat { public int N, Early; public float Wind; public float Gap, GapMax, Snap, SnapMax, J, Gained, Lost, Limb, Table; }
    static readonly SortedDictionary<string, HitStat> hits = new();
    static readonly List<string> hitLines = new();
    static readonly List<(Fighter a, AttackDef atk, Vector3 limb, string key, int age)> snapWatch = new();

    static int misses;
    public static void Miss(Fighter attacker, Fighter t, AttackDef a, string why)
    {
        if (!On) return;
        // (once for a blow, and only if it has not landed by the end of its window: in slow motion, or while the
        // blow's clock waits for its limb, the last fiftieth of a second of the window is several steps - the first of
        // them used to be reported as a miss though the blow landed in the next)
        float began = attacker.Time - attacker.StateT;
        if (pendingMiss.TryGetValue(attacker, out var was))
        {
            if (MathF.Abs(was.began - began) < 0.02f && was.t == t) return;
            CommitMiss(was.line);
        }
        pendingMiss[attacker] = (began, t, $"ENGINE miss t={simT:0.00} {Scope} {attacker.Name} {a.Kind} -> {t.Name} ({What(t)}): {why}");
    }
    static readonly Dictionary<Fighter, (float began, Fighter t, string line)> pendingMiss = new();
    static void CommitMiss(string line) { misses++; if (hitLines.Count < 400) hitLines.Add(line); }
    static void Landed(Fighter attacker, Fighter t)
    {
        if (pendingMiss.TryGetValue(attacker, out var was) && was.t == t && MathF.Abs(was.began - (attacker.Time - attacker.StateT)) < 0.02f) pendingMiss.Remove(attacker);
    }

    public static void PreHit(Fighter attacker, Fighter t, AttackDef a)
    {
        if (!On) return;
        Landed(attacker, t);
        float gap = float.NaN, table = 0; Vector3 lp = default;
        if (!a.UsesWeapon && Clips.Contact(a, out var st) && attacker.HasBones && t.HasBones)
        {
            attacker.ImpactPoint(a, t, out gap);
            table = attacker.StrikeVelocity(a, st).Length();
            lp = StrikePoint(attacker, st.Limb);
        }
        pre = new Pre(gap, t.Knock, attacker.Knock, attacker.Vel, T(attacker).StrikeSpeed, table, lp, lastDt);
    }

    public static void PostHit(Fighter attacker, Fighter t, AttackDef a, HitResult res)
    {
        if (!On || res is HitResult.Miss or HitResult.Parried) return;
        Struck(t); Struck(attacker);
        float J = U.Flat(t.LastImpulse).Length();
        float gained = (t.Knock - pre.TKnock).Length() * t.Mass;
        float lost = Vector3.Dot(pre.AKnock + pre.AVel - attacker.Knock - attacker.Vel, U.Norm(U.Flat(t.LastImpulse))) * attacker.Mass;
        if (t.State is FState.Fall) gained = float.NaN;   // the fall takes the momentum over (the pendulum starts with it)
        string key = (attacker.IsPlayer ? "Arjun  " : "others ") + a.Kind;
        if (!hits.TryGetValue(key, out var h)) hits[key] = h = new HitStat();
        h.N++; h.Wind += attacker.StateT; h.J += J; h.Lost += lost; if (!float.IsNaN(gained)) h.Gained += gained; else h.Gained += J;
        if (!float.IsNaN(pre.Gap)) { if (pre.Gap > pre.LimbSpeed * pre.Dt + 0.02f) h.Early++; h.Gap += MathF.Abs(pre.Gap); h.GapMax = MathF.Max(h.GapMax, MathF.Abs(pre.Gap)); h.Limb += pre.LimbSpeed; h.Table += pre.TableSpeed; }
        hitLines.Add($"ENGINE hit t={simT:0.00} {Scope} {attacker.Name} {a.Kind} -> {t.Name} {res}: J={J:0.0} N.s, target gained {(float.IsNaN(gained) ? "(fell)" : $"{gained:0.0}")}, attacker lost {lost:0.0}; limb {pre.LimbSpeed:0.0} m/s as drawn (table {pre.TableSpeed:0.0}); gap to skin when counted {pre.Gap * 100:0.0} cm; {attacker.StateT:0.00} s from the start of the blow (timed {a.Startup:0.00}); {attacker.AimNote}");
        if (!float.IsNaN(pre.Gap)) snapWatch.Add((attacker, a, pre.Limb, key, 0));
    }

    /// <summary>After the bones of this step are final: how far a limb that has just "landed" was moved in the step
    /// (clip motion plus the reach onto the skin).</summary>
    public static void AfterBones()
    {
        if (!On) return;
        for (int i = snapWatch.Count - 1; i >= 0; i--)
        {
            var (a, atk, lp, key, age) = snapWatch[i];
            snapWatch.RemoveAt(i);
            if (a.State != FState.Attack || a.Atk != atk || !Clips.Contact(atk, out var st)) continue;
            float jump = (StrikePoint(a, st.Limb) - lp).Length();
            var h = hits[key]; h.Snap += jump; h.SnapMax = MathF.Max(h.SnapMax, jump);
        }
    }

    public static void Dump(List<string> log)
    {
        if (!On) return;
        log.Add($"ENGINE bones: {boneFrames} fighter-frames, {boneOff} with a limb segment more than 1% off its length; worst {boneWorst * 100:0.00}% ({boneAt})");
        log.Add($"ENGINE inertia: acceleration of the body over 0.1 s, blows excluded (limit: shoe grip {Grip:0.0} m/s^2) - state: steps, top speed m/s, worst acceleration m/s^2, % of steps above the limit, worst one-step velocity jump cm/step");
        int nAll = 0, overAll = 0;
        foreach (var (k, s) in kin)
        {
            nAll += s.N; overAll += s.Over;
            if (s.N >= 20) log.Add($"ENGINE   {k,-28} n={s.N,6} vmax={s.MaxV,5:0.0} amax={s.MaxA,6:0.0} over={100f * s.Over / s.N,5:0.0}% jump={s.MaxJump * 100,5:0.0} ({s.At})");
        }
        log.Add($"ENGINE inertia total: {100f * overAll / MathF.Max(1, nAll):0.00}% of {nAll} body-steps accelerate harder than shoes can grip");
        log.Add($"ENGINE limb speed (limits: fist {FistMax} m/s, foot {FootMax} m/s) - blow: steps, peak speed of the striking surface in the world, relative to the body");
        foreach (var (k, s) in limb) log.Add($"ENGINE   {k,-22} n={s.N,5} peak={s.Peak,5:0.0} m/s rel={s.PeakRel,5:0.0} m/s, {100f * s.Over / MathF.Max(1, s.N):0.0}% of steps above the limit ({s.At})");
        log.Add("ENGINE blows - kind: landed, time from start to contact, mean J N.s, target gained (m dv), attacker lost, limb speed as drawn vs table, mean / worst gap to the skin when counted (cm), mean / worst distance the limb moved in that step (cm)");
        foreach (var (k, h) in hits)
            log.Add($"ENGINE   {k,-22} n={h.N,3} t={h.Wind / h.N:0.00}s J={h.J / h.N,5:0.0} gained={h.Gained / h.N,5:0.0} lost={h.Lost / h.N,5:0.0} limb={h.Limb / h.N,4:0.0}/{h.Table / h.N,4:0.0} m/s gap={h.Gap / h.N * 100,4:0.0}/{h.GapMax * 100,4:0.0} moved={h.Snap / h.N * 100,4:0.0}/{h.SnapMax * 100,4:0.0}");
        int hn = hits.Values.Sum(h => h.N);
        if (hn > 0) log.Add($"ENGINE blows total: {hn} landed; {hits.Values.Sum(h => h.Early)} counted while the limb, as drawn, was still further from the skin than it travels in one step (+2 cm); third law: attackers took back {hits.Values.Sum(h => h.Lost) / MathF.Max(1e-3f, hits.Values.Sum(h => h.J)) * 100:0}% of the momentum they delivered (the rest goes into the floor through their planted feet); mean gap {hits.Values.Sum(h => h.Gap) / hn * 100:0.0} cm, worst {hits.Values.Max(h => h.GapMax) * 100:0.0} cm");
        log.Add($"ENGINE legs in a body on the floor: {legIn} of {legTicks} steps near one ({100f * legIn / MathF.Max(1, legTicks):0.0}%) more than 3 cm inside; deepest {legWorst * 100:0.0} cm ({legAt})");
        foreach (var (k, v) in legByScope) if (k != "") log.Add($"ENGINE   {k}: {v.inside} of {v.n} steps inside, deepest {MathF.Max(0, v.worst) * 100:0.0} cm");
        if (fallTimes.Count > 0) log.Add($"ENGINE falls: {fallTimes.Count}, balance lost to floor in {fallTimes.Average():0.00} s mean ({fallTimes.Min():0.00}-{fallTimes.Max():0.00}); people take about 0.7 s");
        if (feetTrace != null) File.WriteAllLines("/tmp/feettrace.txt", feetLines);
        if (slideLog != null) File.WriteAllLines(Environment.GetEnvironmentVariable("LB_SLIDELOG"), slideLog);
        log.Add("ENGINE feet - state: seconds, % of foot-on-floor steps in which the foot is sliding (> 0.3 m/s), metres slid per second, fastest slide m/s; leg shake: knee / thigh / ankle shakes (there, back and there again on consecutive steps) per second");
        float secs = 0, slid = 0; int down = 0, sliding = 0, flicks = 0;
        foreach (var (k, st) in slide)
        {
            secs += st.Secs; slid += st.Slid; down += st.Down; sliding += st.Sliding; flicks += st.KneeFlick + st.ThighFlick + st.AnkFlick;
            if (st.Secs > 0.5f) log.Add($"ENGINE   {k,-44} {st.Secs,6:0.0}s sliding={100f * st.Sliding / MathF.Max(1, st.Down),5:0.0}% {st.Slid / st.Secs,5:0.00} m/s-of-slide worst={st.WorstSlide,4:0.0} m/s | shake {st.KneeFlick / st.Secs,5:0.00} / {st.ThighFlick / st.Secs,5:0.00} / {st.AnkFlick / st.Secs,5:0.00} per s ({st.At})");
        }
        log.AddRange(bigJumps);
        foreach (var (k, v) in jumpBy.OrderByDescending(x => x.Value.max)) log.Add($"ENGINE   moved more than 12 cm in one step by {k}: {v.n} times, furthest {v.max * 100:0} cm ({v.at})");
        foreach (var (k, v) in slideBy.OrderByDescending(x => x.Value.slid).Take(Detail ? 40 : 16)) log.Add($"ENGINE   slid {v.slid:0.00} m in {v.n} steps: {k}");
        log.Add("ENGINE free gait calibration (per 0.5 m/s): stride " + string.Join(", ", Fighter.FreeStride.Select(x => x.ToString("0.00") + "f")) + " | swing " + string.Join(", ", Fighter.FreeAmp.Select(x => x.ToString("0.00") + "f")));
        log.Add($"ENGINE feet total: {100f * sliding / MathF.Max(1, down):0.0}% of foot-on-floor steps sliding, {slid / MathF.Max(0.01f, secs) * 100:0.0} cm slid per fighter-second; leg shake {flicks / MathF.Max(0.01f, secs):0.00} per fighter-second");
        {
            int slow = 0, nofoot = 0; foreach (var st in slide.Values) { slow += st.Slow; nofoot += st.NoFoot; }
            log.Add($"ENGINE feet off the floor: at under 2 m/s neither foot was within 1.5 cm of the floor in {100f * nofoot / MathF.Max(1, slow):0.0}% of steps" + string.Join("", slide.Where(x => x.Value.Slow > 60 && x.Value.NoFoot * 50 > x.Value.Slow).OrderByDescending(x => x.Value.NoFoot).Take(6).Select(x => $"; {x.Key.Trim()} {100f * x.Value.NoFoot / x.Value.Slow:0}%")));
        }
        log.Add($"ENGINE limp bodies: {Fighter.RagCount}, bones stretched by at most {Fighter.RagWorstStretch * 100:0.0}% (in the step a blow landed); a joint drawn at most {Fighter.RagWorstOff * 100:0.0} cm from where the body has it ({Fighter.RagWorstJoint}); worst by joint, cm: {Fighter.RagOffs}");
        foreach (var m in pendingMiss.Values) CommitMiss(m.line);
        pendingMiss.Clear();
        log.Add($"ENGINE misses with the target still locked at the end of the blow's window: {misses}");
        log.AddRange(hitLines.Take(400));
    }
}
