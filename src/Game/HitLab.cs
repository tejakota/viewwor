using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>
/// Test bench: Arjun stands in his guard and does nothing while one gang member at a time hits him with each of
/// their blows, filmed from the side. Logs how his body responds to each hit (head, trunk, whole body, feet).
///   Viewwor --autotest 0 60 out/ --lab [--record out/lab.mp4]
/// </summary>
public class HitLab
{
    public static readonly (EKind kind, AttackDef atk, ItemKind? item, float dist, string label)[] Seq =
    {
        (EKind.Thug, AttackDef.EQuick, null, 1.0f, "Jab to the head"),
        (EKind.Thug, AttackDef.EPunch, null, 1.0f, "Cross to the head"),
        (EKind.Brawler, AttackDef.EHeavy, null, 1.1f, "Heavy swing (Pehlwan)"),
        (EKind.Thug, AttackDef.EKick, null, 1.3f, "Kick to the body"),
        (EKind.Stick, AttackDef.EStick, ItemKind.Lathi, 1.5f, "Lathi, overhand"),
        (EKind.Stick, AttackDef.EStick, ItemKind.Pipe, 1.5f, "Steel pipe, overhand"),
        (EKind.Vicky, AttackDef.VHaymaker, null, 1.1f, "Vicky's haymaker"),
    };
    /// <summary>Dodge lab: the same blows, but Arjun reads each one and gets out of the way, then counters -
    /// filmed with the game's own camera (the slow-motion defence shot).</summary>
    public static readonly (EKind kind, AttackDef atk, ItemKind? item, float dist, string label)[] DodgeSeq =
    {
        (EKind.Thug, AttackDef.EQuick, null, 1.1f, "Jab - slip"),
        (EKind.Thug, AttackDef.EPunch, null, 1.1f, "Cross - slip"),
        (EKind.Brawler, AttackDef.EHeavy, null, 1.2f, "Swing - duck"),
        (EKind.Thug, AttackDef.EKick, null, 1.4f, "Kick - step back"),
        (EKind.Stick, AttackDef.EStick, ItemKind.Lathi, 1.6f, "Lathi - side-step"),
        (EKind.Thug, AttackDef.EPunch, null, 1.1f, "Cross - pull back"),
    };
    public bool Dodges, Gait, Far;
    /// <summary>Gait lab: one man walks across in front of a side camera - fighting footwork forward, back, sideways
    /// at the speeds the game uses, then walking, jogging and running freely.</summary>
    public static (string label, bool free, float fwd, float side, float secs)[] GaitSeq = Environment.GetEnvironmentVariable("LB_CALIBRATE") == "1"
        // calibration: free walking / running at the middle of every 0.5 m/s band, long enough for the stride to settle
        ? Enumerable.Range(0, 13).Select(i => ($"Free {0.25f + 0.5f * i:0.00} m/s", true, 0.25f + 0.5f * i, 0f, 5f)).ToArray()
        : new (string label, bool free, float fwd, float side, float secs)[]
    {
        ("Footwork forward 0.6 m/s", false, 0.6f, 0, 3), ("Footwork back 0.6 m/s", false, -0.6f, 0, 3),
        ("Footwork sideways 0.8 m/s", false, 0, 0.8f, 3), ("Footwork forward 1.4 m/s", false, 1.4f, 0, 3),
        ("Footwork back 1.8 m/s", false, -1.8f, 0, 3), ("Footwork back 2.7 m/s", false, -2.7f, 0, 3),
        ("Walk 0.7 m/s", true, 0.7f, 0, 3), ("Walk 1.4 m/s", true, 1.4f, 0, 3),
        ("Jog 3 m/s", true, 3f, 0, 3), ("Run 5 m/s", true, 5f, 0, 2.6f),
    };
    /// <summary>Manoeuvre lab (--lab --moves): what men do in a fight between blows, the same every run - starting
    /// and stopping, the speeds between a walk and a run, turning, circling, changing direction. Each scene is a
    /// script: the velocity asked for and the facing, by time. (The constant-speed walks of the gait lab were clean
    /// when a fight was not: the slide was in the changes.)</summary>
    public bool Moves;
    static Vector3 X(float v) => new(v, 0, 0);
    const float PiH = MathF.PI / 2;
    static (Vector3, float) Along(Vector3 v, float fallback) => (v, v.LengthSquared() > 0.01f ? MathF.Atan2(v.X, v.Z) : fallback);
    public static readonly (string label, bool free, float secs, Vector3 start, Func<float, (Vector3 vel, float facing)> drive)[] MoveSeq =
    {
        ("Walk 1.8: start, 2 s, stop (twice)", true, 6.4f, new Vector3(-4, 0, 3.2f), t => { float u = t % 3.2f; return (X(u > 0.4f && u < 2.4f ? 1.8f : 0), PiH); }),
        ("Run 3.2: start, 2 s, stop (twice)", true, 6.4f, new Vector3(-6.5f, 0, 3.2f), t => { float u = t % 3.2f; return (X(u > 0.3f && u < 2.3f ? 3.2f : 0), PiH); }),
        ("Fast walk 1.8 m/s", true, 3f, new Vector3(-2.7f, 0, 3.2f), t => (X(1.8f), PiH)),
        ("Change-over 2.0 m/s", true, 3f, new Vector3(-3f, 0, 3.2f), t => (X(2.0f), PiH)),
        ("Slow run 2.4 m/s", true, 3f, new Vector3(-3.6f, 0, 3.2f), t => (X(2.4f), PiH)),
        ("Speed ramp 0.3 to 3.6 and back", true, 8f, new Vector3(-7.5f, 0, 3.2f), t => (X(0.3f + 3.3f * (1 - MathF.Abs(t - 4f) / 4f)), PiH)),
        ("Walk a circle, r 2 m at 1.6 m/s", true, 6f, new Vector3(0, 0, 1.2f), t => { float a = t * 0.8f; return Along(new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 1.6f, PiH); }),
        ("Zigzag walk 1.5 m/s", true, 5.4f, new Vector3(-3.5f, 0, 3.2f), t => { float a = ((int)(t / 0.9f) % 2 == 0 ? 50 : -50) * MathF.PI / 180; return Along(new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 1.5f, PiH); }),
        ("Guard: circle a point, r 2.5 m at 1.2 m/s", false, 6f, new Vector3(2.5f, 0, 3.2f), t => { float a = t * 0.48f; return (new Vector3(-MathF.Sin(a), 0, MathF.Cos(a)) * 1.2f, MathF.Atan2(-MathF.Cos(a), -MathF.Sin(a))); }),
        ("Guard: back 1.5, forward 1.5, every 0.8 s", false, 4.8f, new Vector3(0, 0, 3.2f), t => (X((int)(t / 0.8f) % 2 == 0 ? -1.5f : 1.5f), PiH)),
        ("Guard: start and stop 1.4", false, 4.8f, new Vector3(-1.6f, 0, 3.2f), t => { float u = t % 1.6f; return (X(u > 0.2f && u < 1.1f ? 1.4f : 0), PiH); }),
        ("Guard: turn 90 degrees every 0.7 s", false, 4.2f, new Vector3(0, 0, 3.2f), t => (Vector3.Zero, PiH + ((int)(t / 0.7f) % 2) * PiH)),
        ("Stand: turn 120 degrees every 0.9 s", true, 4.5f, new Vector3(0, 0, 3.2f), t => (Vector3.Zero, PiH + ((int)(t / 0.9f) % 3) * 2.094f)),
        ("Guard to free and back at 1.6 m/s", true, 4f, new Vector3(-3.2f, 0, 3.2f), t => (X(1.6f), PiH)),
    };
    int gi = -1; float gt; Enemy walker;
    static readonly float GaitLong = Environment.GetEnvironmentVariable("LB_GAIT_LONG") is { } gl ? float.Parse(gl) : 1f;
    (EKind kind, AttackDef atk, ItemKind? item, float dist, string label)[] S => Dodges ? DodgeSeq : Seq;
    bool dodged, countered;
    public const float Phase = 3.4f;
    public int Index = -1;
    float phaseT;
    Enemy cur;
    bool swung;
    public string Label => Moves ? (gi >= 0 && gi < MoveSeq.Length ? MoveSeq[gi].label : "") : Gait ? (gi >= 0 && gi < GaitSeq.Length ? GaitSeq[gi].label : "") : Index >= 0 && Index < S.Length ? S[Index].label : "";
    public bool Finished => Moves ? gi >= MoveSeq.Length : Gait ? gi >= GaitSeq.Length : Index >= S.Length;

    void UpdateMoves(Game g, float dt)
    {
        g.IntroT = MathF.Max(g.IntroT, 3f); g.TimeLeft = 170;
        if (gi >= MoveSeq.Length) return;
        gt += dt;
        if (gi < 0 || gt > MoveSeq[gi].secs)
        {
            gi++; gt = 0;
            if (gi >= MoveSeq.Length) { EngineLog.Scope = ""; return; }
            var m = MoveSeq[gi];
            EngineLog.Scope = m.label; EngineLog.ScopeFeet = true;
            walker = g.LabEnemy(EKind.Thug, null, m.start, m.drive(0).facing);
            walker.LabFree = m.free; walker.LabScript = m.drive;
            g.Hero.Pos = new Vector3(0, 0, -6); g.Hero.Facing = 0;
        }
        // (the last scene changes between guard footwork and free gait every second, as a man does who comes in and out of reach)
        if (gi == MoveSeq.Length - 1) walker.LabFree = (int)(gt / 1f) % 2 == 0;
        var w = walker.Pos;
        g.LabCam = new Camera3D(w + new Vector3(0, 1.05f, -4.2f), w + new Vector3(0, 0.85f, 0), Vector3.UnitY, 40, CameraProjection.Perspective);
    }

    void UpdateGait(Game g, float dt)
    {
        g.IntroT = MathF.Max(g.IntroT, 3f); g.TimeLeft = 170;
        if (gi >= GaitSeq.Length) return;
        gt += dt;
        if (gi < 0 || gt > GaitSeq[gi].secs * GaitLong)
        {
            gi++; gt = 0;
            if (gi >= GaitSeq.Length) { EngineLog.Scope = ""; return; }
            EngineLog.Scope = GaitSeq[gi].label; EngineLog.ScopeFeet = true;
            var (_, free, fwd, side, secs) = GaitSeq[gi];
            float sp = MathF.Sqrt(fwd * fwd + side * side);
            // across the room along X, facing +X when going forward (sideways: facing -Z, moving +X)
            float facing = side != 0 ? -MathF.PI / 2 * 0 + MathF.PI : fwd >= 0 ? MathF.PI / 2 : -MathF.PI / 2;
            var dirX = new Vector3(1, 0, 0);
            var start = new Vector3(-sp * secs * GaitLong * 0.5f, 0, 3.2f);
            walker = g.LabEnemy(EKind.Thug, null, start, facing);
            walker.LabFree = free; walker.LabVel = dirX * sp;
            g.Hero.Pos = new Vector3(0, 0, -4); g.Hero.Facing = 0;
        }
        var w = walker.Pos;
        g.LabCam = new Camera3D(w + new Vector3(0, 0.95f, -3.4f), w + new Vector3(0, 0.85f, 0), Vector3.UnitY, 40, CameraProjection.Perspective);
    }
    float PhaseLen => Dodges ? 5.0f : Phase;

    // reaction measurement
    readonly Matrix4x4[] pre = new Matrix4x4[Skin.BoneCount];
    bool havePre, measuring;
    float hitT, lastHit = -99;
    float maxHeadAng, maxTrunkAng, maxHeadMove, maxFeet, minMargin;
    Vector3 com0;
    readonly List<string> log;
    string hitInfo;

    public HitLab(List<string> log) { this.log = log; }

    public void Update(Game g, float dt)
    {
        if (Moves) { UpdateMoves(g, dt); return; }
        if (Gait) { UpdateGait(g, dt); return; }
        var hero = g.Hero;
        g.IntroT = MathF.Max(g.IntroT, 3f);
        g.TimeLeft = 170;
        phaseT += dt;
        if (Index < 0 || (phaseT > PhaseLen && !g.DodgeCineActive))
        {
            Finish();
            Index++; phaseT = 0; swung = false; dodged = countered = false;
            if (Finished) return;
            var (kind, atk, item, dist, _) = S[Index];
            hero.HP = hero.MaxHP; hero.Balance = hero.BalanceMax; hero.Stamina = 100; hero.Knock = Vector3.Zero;
            if (hero.State != FState.Idle) hero.SetState(FState.Idle);
            // (--far: the same blows started from 1.6 m further out, so that the attacker has to come in to land them -
            // what he does in a fight, where the feet under a travelling blow were the largest part of the sliding left)
            cur = g.LabEnemy(kind, item, hero.Pos + hero.Fwd * (dist + (Far ? 1.6f : 0)), hero.Facing + MathF.PI);
            EngineLog.Scope = S[Index].label + (Far ? " (from far)" : ""); EngineLog.ScopeFeet = true;
        }
        // hold Arjun facing his attacker until the blow is under way
        if (!swung) hero.Facing = U.YawTo(hero.Pos, cur.Pos);
        if (!swung && phaseT > 0.7f && cur.State is FState.Idle or FState.Move)
        {
            cur.LockTarget = hero; cur.StartAttack(S[Index].atk); swung = true;
        }
        if (Dodges) { g.LabCam = null; return; }
        // side-on camera on the pair
        var mid = (hero.Pos + cur.Pos) * 0.5f;
        var side = U.Right(U.YawTo(hero.Pos, cur.Pos));
        g.LabCam = new Camera3D(mid + side * 3.6f + new Vector3(0, 1.25f, 0), mid + new Vector3(0, 0.95f, 0), Vector3.UnitY, 42, CameraProjection.Perspective);
    }

    /// <summary>Dodge lab input: dodge as the blow is about to land (pull back: stick held back), then counter.</summary>
    public InputFrame Input(Game g)
    {
        if (Gait) return new InputFrame();
        var f = new InputFrame();
        if (!Dodges || cur == null) return f;
        var hero = g.Hero;
        if (!dodged && cur.State == FState.Attack && cur.Atk != null)
        {
            float eta = (cur.Atk.Startup - cur.AtkT) / MathF.Max(0.2f, cur.AtkSpeed);
            if (eta < 0.2f && eta > 0.03f)
            {
                f.Dodge = true; dodged = true;
                if (S[Index].label.Contains("pull back"))
                {   // stick held away from him: pull back instead of slipping
                    var camF = U.Dir(g.Cam.Yaw); var camR = U.Right(g.Cam.Yaw); var away = -hero.Fwd;
                    f.Move = new Vector2(Vector3.Dot(away, camR), Vector3.Dot(away, camF));
                }
            }
        }
        if (dodged && !countered && hero.State == FState.Dodge && hero.StateT > hero.DodgeTime * 0.6f) { f.Light = true; countered = true; }
        return f;
    }

    /// <summary>Called after each drawn frame (bones are fresh).</summary>
    public void Measure(Game g)
    {
        if (Gait) return;
        var hero = g.Hero;
        if (hero.LastHitTime != lastHit && havePre)
        {
            lastHit = hero.LastHitTime;
            Finish();
            measuring = true; hitT = hero.Time;
            maxHeadAng = maxTrunkAng = maxHeadMove = maxFeet = 0; minMargin = 9;
            com0 = Rig.CentreOfMass(pre);
            var J = hero.LastImpulse;
            hitInfo = $"{Label}: state={hero.State} J={J.Length():0.0} N·s knock={hero.Knock.Length():0.00} m/s stun={hero.StunTime:0.00}s";
        }
        if (measuring)
        {
            var b = hero.Bones;
            float Ang(Vector3 a, Vector3 c) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(c)), -1, 1)) * 57.3f;
            // head: rotation of the head relative to the chest; trunk: chest relative to the pelvis + pelvis to world
            maxHeadAng = MathF.Max(maxHeadAng, Ang(Vector3.TransformNormal(Vector3.UnitZ, b[Skin.Head]), Vector3.TransformNormal(Vector3.UnitZ, pre[Skin.Head])));
            maxTrunkAng = MathF.Max(maxTrunkAng, Ang(Vector3.TransformNormal(Vector3.UnitY, b[Skin.Chest]), Vector3.TransformNormal(Vector3.UnitY, pre[Skin.Chest])));
            var hp = Rig.SegmentCentre(b, Skin.Head) - Rig.SegmentCentre(b, Skin.Pelvis);
            var hp0 = Rig.SegmentCentre(pre, Skin.Head) - Rig.SegmentCentre(pre, Skin.Pelvis);
            maxHeadMove = MathF.Max(maxHeadMove, (hp - hp0).Length());
            float feet = MathF.Max(U.Flat(b[Skin.LFoot].Translation - pre[Skin.LFoot].Translation).Length(), U.Flat(b[Skin.RFoot].Translation - pre[Skin.RFoot].Translation).Length());
            maxFeet = MathF.Max(maxFeet, feet);
            if (!float.IsNaN(hero.StaticMargin)) minMargin = MathF.Min(minMargin, hero.StaticMargin);
            if (hero.Time - hitT > 0.8f) Finish();
        }
        else if (hero.State is FState.Idle) { Array.Copy(hero.Bones, pre, Skin.BoneCount); havePre = true; }
    }

    void Finish()
    {
        if (!measuring) return;
        measuring = false;
        log.Add($"hit {hitInfo} | head turned {maxHeadAng:0} deg, head moved {maxHeadMove * 100:0} cm vs hips, trunk tilted {maxTrunkAng:0} deg, feet moved {maxFeet * 100:0} cm, worst balance margin {minMargin * 100:0} cm");
    }
}

/// <summary>Balance statistics per fighter role and state (centre of mass vs. the base of support).</summary>
public static class BalanceLog
{
    public static bool On = Environment.GetEnvironmentVariable("LB_BALANCE") == "1";
    class Acc { public int N, Out, OutDyn; public float Sum, Worst = 9; public string WorstAt = ""; }
    static readonly SortedDictionary<string, Acc> acc = new();

    public static void Add(Fighter f, float stat, float dyn, float speed, int feet)
    {
        if (f.State is FState.Fall or FState.Down or FState.KO or FState.GetUp or FState.Falling or FState.Grabbed) return;
        string role = f is Player ? "Arjun" : f is Enemy e ? (e.IsBoss ? "Vicky" : e.Kind.ToString()) : "Master";
        string st = f.State == FState.Attack && f.Atk != null ? "Attack." + f.Atk.Kind : f.State == FState.Dodge && f is Player p ? "Dodge." + p.DodgeType : f.State.ToString();
        string key = $"{role,-8} {st,-22} {(feet == 2 ? "both feet" : "one foot ")} {(speed > 0.6f ? "moving" : "still")}";
        if (!acc.TryGetValue(key, out var a)) acc[key] = a = new Acc();
        a.N++; a.Sum += stat;
        if (stat < -0.02f) a.Out++;
        if (dyn < -0.05f) a.OutDyn++;
        if (stat < a.Worst) { a.Worst = stat; a.WorstAt = $"t={f.Time:0.0}"; }
    }

    public static void Dump(List<string> log)
    {
        // summary per role: planted on both feet (must be balanced) vs one foot (gait, kicks, steps)
        foreach (var role in acc.Keys.Select(k => k.Split(' ')[0]).Distinct())
            foreach (var feet in new[] { "both feet", "one foot " })
            {
                var sel = acc.Where(kv => kv.Key.StartsWith(role + " ") && kv.Key.Contains(feet)).Select(kv => kv.Value).ToList();
                int n = sel.Sum(a => a.N), o = sel.Sum(a => a.Out);
                if (n > 0) log.Add($"balance summary {role,-8} {feet}: {n,6} frames, centre of mass outside the feet {100f * o / n:0.0}%");
            }
        log.Add("balance (centre of mass over the feet): frames, % outside the base of support (>2 cm), % XCoM outside (>5 cm), mean / worst margin cm");
        foreach (var (k, a) in acc)
            log.Add($"  {k} n={a.N,5} out={100f * a.Out / a.N,5:0}% xcom-out={100f * a.OutDyn / a.N,5:0}% mean={100 * a.Sum / a.N,6:0.0} worst={100 * a.Worst,6:0.0} ({a.WorstAt})");
    }
}
