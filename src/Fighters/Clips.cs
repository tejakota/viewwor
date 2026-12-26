using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>
/// Motion-captured clips (Mixamo FBX → tools/blender/extract_clips.py → convert_clips.py → assets/clips.lbc),
/// retargeted onto the game rig's 17 driven joints. A clip pose overrides the procedural joint rotations with a
/// per-joint weight; the procedural Euler values in the same Pose then act as additive offsets on top of it, so hit
/// springs, fatigue and injury still layer over motion-captured movement.
/// </summary>
public static class Slot
{
    public const int Pelvis = 0, Abd = 1, Chest = 2, Neck = 3, Head = 4, LUp = 5, LFore = 6, LHand = 7, RUp = 8, RFore = 9, RHand = 10,
        LThigh = 11, LShin = 12, LFoot = 13, RThigh = 14, RShin = 15, RFoot = 16, Count = 17;
    public static readonly int[] Legs = { LThigh, LShin, LFoot, RThigh, RShin, RFoot };
    public static readonly int[] Arms = { LUp, LFore, LHand, RUp, RFore, RHand };
    public static readonly int[] Spine = { Abd, Chest };
    public static readonly int[] HeadNeck = { Neck, Head };
    public static readonly int[] Hips = { Pelvis };
    public static readonly int[] All = Enumerable.Range(0, Count).ToArray();
}

/// <summary>Per-joint clip rotations and their weights.</summary>
public sealed class ClipPose
{
    public readonly Quaternion[] Q = new Quaternion[Slot.Count];
    public readonly float[] W = new float[Slot.Count];
    public ClipPose() { for (int i = 0; i < Slot.Count; i++) Q[i] = Quaternion.Identity; }

    public ClipPose Clone()
    {
        var c = new ClipPose();
        Array.Copy(Q, c.Q, Slot.Count); Array.Copy(W, c.W, Slot.Count);
        return c;
    }

    public static ClipPose Blend(ClipPose a, ClipPose b, float t)
    {
        if (a == null && b == null) return null;
        var r = new ClipPose();
        for (int i = 0; i < Slot.Count; i++)
        {
            float wa = a?.W[i] ?? 0, wb = b?.W[i] ?? 0;
            if (wa <= 0 && wb <= 0) { r.Q[i] = Quaternion.Identity; r.W[i] = 0; continue; }
            if (wa <= 0) r.Q[i] = b.Q[i];
            else if (wb <= 0) r.Q[i] = a.Q[i];
            else r.Q[i] = Quaternion.Slerp(a.Q[i], b.Q[i], t);
            r.W[i] = wa + (wb - wa) * t;
        }
        return r;
    }
}

public sealed class Clip
{
    public string Name = "";
    public float Fps = 30;
    public int Frames;
    public bool Loop;
    public Quaternion[] Q = Array.Empty<Quaternion>();   // Frames * 17
    public Vector3[] Root = Array.Empty<Vector3>();       // hips offset from rest (game units)
    public Vector2[] Open = Array.Empty<Vector2>();       // hand openness L, R
    public float Duration => (Frames - 1) / Fps;
    /// <summary>For walk cycles: the frames where the left thigh is furthest forward / back (phase sync with the
    /// game's stride phase, where the left leg leads at a quarter cycle).</summary>
    public int LeftFwdFrame, LeftBackFrame;
    /// <summary>For loops: each joint's average rotation over the cycle (the centre its swing goes either side of).</summary>
    public Quaternion[] Mean = Array.Empty<Quaternion>();
    /// <summary>For loops: the hips' average offset.</summary>
    public Vector3 MeanRoot;
    /// <summary>Which way the body faces at the clip's last frame (radians about +Y, from +Z).</summary>
    public float EndYaw;

    /// <summary>Clip time for a stride phase (radians, one cycle per 2π); backward walks sync the trailing leg.</summary>
    public float PhaseTime(float phase, bool backward = false)
    {
        float k = phase / MathF.Tau - 0.25f + (backward ? LeftBackFrame : LeftFwdFrame) / (float)(Frames - 1);
        k -= MathF.Floor(k);
        return k * Duration;
    }

    /// <summary>Hip offset at a time (for root motion).</summary>
    public Vector3 RootAt(float t)
    {
        float f = t * Fps;
        if (Loop) { f %= Frames - 1; if (f < 0) f += Frames - 1; }
        else f = Math.Clamp(f, 0, Frames - 1);
        int a = (int)MathF.Floor(f), b = Math.Min(a + 1, Frames - 1);
        return Vector3.Lerp(Root[a], Root[b], f - a);
    }

    /// <summary>Samples the clip at a time in seconds (clamped, or wrapped for loops).</summary>
    public void Sample(float t, out ClipPose pose, out Vector3 root, out Vector2 open)
    {
        float f = t * Fps;
        if (Loop) { f %= Frames - 1; if (f < 0) f += Frames - 1; }
        else f = Math.Clamp(f, 0, Frames - 1);
        int a = (int)MathF.Floor(f), b = Math.Min(a + 1, Frames - 1);
        float k = f - a;
        pose = new ClipPose();
        for (int i = 0; i < Slot.Count; i++)
        {
            pose.Q[i] = Quaternion.Slerp(Q[a * Slot.Count + i], Q[b * Slot.Count + i], k);
            pose.W[i] = 1;
        }
        root = Vector3.Lerp(Root[a], Root[b], k);
        open = Vector2.Lerp(Open[a], Open[b], k);
    }
}

/// <summary>How an attack plays its clip: the game's startup / active / recovery windows are mapped onto the clip's
/// own wind-up, contact and recovery (frames at 30 fps, measured in tools/blender/convert_clips.py).</summary>
public enum Limb { Auto, LFist, RFist, LFoot, RFoot, LElbow, RElbow, LKnee, RKnee }

public sealed class ClipMove
{
    public string Clip = "";
    /// <summary>What lands the blow (Auto = the fist/foot/elbow that travels furthest from wind-up to contact).</summary>
    public Limb Limb;
    public int Start, Hit, End;
    public float Speed = 1;
    public bool RootMotion, EndsDown;
    /// <summary>Measured moment of contact in the clip (seconds); 0 until measured.</summary>
    public float HitTime;
    /// <summary>Contact speed of the striking surface from published measurements (m/s); the clip's playback speed is
    /// set so the captured strike lands at it. 0 = play at <see cref="Speed"/>.</summary>
    public float Contact;
    /// <summary>Search for contact from this frame (default: Start); for strikes with a run-up.</summary>
    public int From = -1;
    /// <summary>For rising strikes (uppercut): contact when the fist comes up to this height (m, scale 1).</summary>
    public float ContactY;
    /// <summary>Contact at the Hit frame itself, not where the limb's speed falls off (a kick that has been aimed in
    /// the clip: the leg's full extension is the contact).</summary>
    public bool AtHit;
}

public static class Clips
{
    static readonly Dictionary<string, Clip> clips = new();
    public static bool Loaded => clips.Count > 0;
    public static Clip Get(string name) => clips.TryGetValue(name, out var c) ? c : null;

    /// <summary>Attack → clip segment. Players' strikes run faster than the source capture (game feel), gang members
    /// at capture speed (readable wind-ups), the Master slower and heavier.</summary>
    public static readonly Dictionary<AtkKind, ClipMove> Moves = new()
    {
        // contact speeds: fist punches (Adamec et al. 2021, 50 volunteers): dominant hand 7.7 m/s, non-dominant 6.1 m/s
        // (the jab and the uppercut are thrown with the lead/left hand, the cross and the hooks with the right);
        // kicks (Corcoran et al. 2024 review): roundhouse 6.9-18.3 m/s, front kick 5.2-16.7 m/s - the low end of the
        // range (untrained kickers) for the gang, a little above it for Arjun and Vicky.
        [AtkKind.Jab] = new() { Clip = "Punch_Combo", Limb = Limb.LFist, Start = 11, Hit = 19, End = 28, Contact = 6.1f },
        [AtkKind.Cross] = new() { Clip = "Cross_Punch", Limb = Limb.RFist, Start = 13, Hit = 24, End = 44, Contact = 7.7f },
        [AtkKind.Hook] = new() { Clip = "Hook_Punch", Limb = Limb.RFist, Start = 16, Hit = 32, End = 52, Contact = 7.7f },
        [AtkKind.Uppercut] = new() { Clip = "Uppercut", Limb = Limb.LFist, Start = 5, Hit = 15, End = 34, Contact = 6.1f, ContactY = 1.52f },
        // kicks: CMU karate captures (subject 135), thrown with the rear (right) leg off the planted lead foot - a
        // front kick (knee chambered, ball of the foot driven straight out, trunk upright, fists kept up) and a
        // roundhouse (hip turned over, shin whipping round). They start at the chamber (clip frames 14 / 15, where
        // the kicking foot passes under the hips), straight out of the guard, and end as the foot comes back (frames 25 / 29: the capture then steps
        // through forward, which the game's recovery replaces with the leg returning to the guard). The push kick and the roundhouse used
        // to share one MMA side kick, thrown leaning far back with the arms flung open.
        [AtkKind.FrontKick] = new() { Clip = "CMU_FrontKick", Limb = Limb.RFoot, Start = 13, Hit = 20, End = 25, Contact = 8.5f },
        [AtkKind.SpinKick] = new() { Clip = "CMU_Roundhouse", Limb = Limb.RFoot, Start = 14, Hit = 21, End = 29, Contact = 9.5f },
        // the kick chain's second and third kicks. Side kick: the MMA side kick (Mixamo) with the lead (left) leg - the
        // trunk tilts away, the hip rolls over and the leg drives out straight from the side (the karate capture's
        // yoko-geri, thrown with an upright trunk, read as half a roundhouse). Jump kick: CMU 75_16, a standing flying
        // front kick - a crouch, both feet off the floor with the left knee tucked, the right foot out at face height,
        // a two-footed landing; played with its forward travel as root motion (the arms are held in the guard and the
        // landing settles into the stance: see Anim.Attack).
        [AtkKind.SideKick] = new() { Clip = "Mma_Kick", Limb = Limb.LFoot, Start = 7, Hit = 19, End = 34, Contact = 8.5f },
        [AtkKind.JumpKick] = new() { Clip = "CMU_JumpKick", Limb = Limb.RFoot, Start = 3, Hit = 17, AtHit = true, End = 32, Speed = 1.1f, RootMotion = true },
        [AtkKind.Throw] = new() { Clip = "Throw_Object", Start = 52, Hit = 72, End = 100, Speed = 1.7f },
        [AtkKind.EQuick] = new() { Clip = "Punch_Combo", Limb = Limb.LFist, Start = 9, Hit = 19, End = 28, Contact = 6.1f },
        [AtkKind.EPunch] = new() { Clip = "Cross_Punch", Limb = Limb.RFist, Start = 8, Hit = 24, End = 46, Contact = 7.7f },
        [AtkKind.EHeavy] = new() { Clip = "Hook_Punch", Limb = Limb.RFist, Start = 10, Hit = 32, End = 54, Contact = 7.7f },
        [AtkKind.VHaymaker] = new() { Clip = "Hook_Punch", Limb = Limb.RFist, Start = 10, Hit = 32, End = 54, Contact = 7.7f },
        [AtkKind.EKick] = new() { Clip = "CMU_FrontKick", Limb = Limb.RFoot, Start = 12, Hit = 20, End = 25, Contact = 7.0f },
        [AtkKind.MasterBody] = new() { Clip = "Elbow_Punching", Limb = Limb.RElbow, Start = 2, Hit = 13, End = 30, Speed = 1.0f },
        [AtkKind.MasterHook] = new() { Clip = "Hook_Punch", Limb = Limb.RFist, Start = 12, Hit = 32, End = 54, Contact = 7.7f },
        [AtkKind.VFlip] = new() { Clip = "Flip_Kick", Limb = Limb.RFoot, Start = 0, From = 24, ContactY = 1.6f, Hit = 30, End = 61, Speed = 1.0f, RootMotion = true },
    };

    // ------------------------------------------------------------------ contact and momentum
    /// <summary>The striking surface at the moment of contact, measured by posing the game skeleton with the clip:
    /// where it is in the attacker's own frame (origin between the feet, facing +Z, scale 1) and how fast it is moving
    /// there at speed 1 (m/s).</summary>
    public readonly struct Strike
    {
        public readonly Vector3 Pos, Vel; public readonly Limb Limb;
        public Strike(Vector3 p, Vector3 v, Limb l) { Pos = p; Vel = v; Limb = l; }
    }
    static readonly Dictionary<AtkKind, Strike?> strikes = new();
    static readonly Matrix4x4[] mb = new Matrix4x4[Skin.BoneCount];

    public static bool Contact(AttackDef a, out Strike s)
    {
        s = default;
        if (!Moves.TryGetValue(a.Kind, out var m) || Get(m.Clip) is not { } c || a.Kind is AtkKind.Throw) return false;
        if (!strikes.TryGetValue(a.Kind, out var v)) strikes[a.Kind] = v = Measure(c, m);
        if (v == null) return false;
        s = v.Value;
        return true;
    }

    /// <summary>Effective mass of each strike (kg): the share of the body's mass the blow carries into the target,
    /// from impulse / velocity measurements. Punches: Walilko et al. 2005 (Olympic boxers, straight punches,
    /// 2.9 kg) and Adamec et al. 2021 (fist punches, 2.6-3.3 kg). Turning (roundhouse) kick: ~18-20 % of body mass
    /// (Gora et al. 2024; Wasik et al. 2025). Front kick: ~22 kg (impulse-based, military front kicks, 2026 preprint).</summary>
    public static float EffectiveMass(AttackDef a, float attackerMass) => a.Kind switch
    {
        AtkKind.Jab or AtkKind.EQuick => 2.8f,
        AtkKind.Cross or AtkKind.EPunch or AtkKind.Hook or AtkKind.EHeavy or AtkKind.VHaymaker or AtkKind.MasterHook => 2.9f,
        AtkKind.Uppercut => 2.8f,
        AtkKind.MasterBody => 2.9f,
        AtkKind.FrontKick => 22f * attackerMass / 84f,
        AtkKind.SpinKick or AtkKind.EKick or AtkKind.VFlip or AtkKind.SideKick => 0.19f * attackerMass,
        AtkKind.JumpKick => 0.22f * attackerMass,          // the whole body is travelling with the foot
        _ => 0
    };

    static Vector3[] Strikers(Clip c, float t, bool rootMotion = false)
    {
        // a move with root motion carries the fighter's position along: its reach is measured from where he is then
        var p = Anim.WithClip(default, c, t, 1, Part.All, !rootMotion);
        Rig.Measure(p, Looks.Hero(), mb);
        Vector3 P(int bone, Vector3 off) => Vector3.Transform(off, mb[bone]);
        var fist = new Vector3(0, -0.085f, 0);         // knuckles, from the wrist along the closed hand
        var instep = new Vector3(0, -0.05f, 0.075f);   // middle of the foot, from the ankle
        var elbow = new Vector3(0, 0, -0.035f);        // point of the elbow, behind the joint
        var knee = new Vector3(0, 0, 0.045f);          // the kneecap, in front of the joint
        return new[] { default, P(Skin.LHand, fist), P(Skin.RHand, fist), P(Skin.LFoot, instep), P(Skin.RFoot, instep), P(Skin.LFore, elbow), P(Skin.RFore, elbow), P(Skin.LShin, knee), P(Skin.RShin, knee) };
    }

    /// <summary>Contact velocity of a straight punch is ~78 % of its peak (lead straight: 5.56 vs 7.16 m/s,
    /// PMC9798280): the fist meets the target while still travelling, about a hand's length before full extension.</summary>
    public const float ContactOfPeak = 0.78f;

    /// <summary>Finds the moment of contact on the captured strike: after the striking surface reaches its peak
    /// speed, the first instant its speed has fallen to <see cref="ContactOfPeak"/> of that peak.</summary>
    static Strike? Measure(Clip c, ClipMove m)
    {
        try
        {
            const float dt = 1 / 120f;
            float t0 = (m.From >= 0 ? m.From : m.Start) / 30f, t1 = MathF.Min((m.Hit + 4) / 30f, c.Duration);
            int limb = (int)m.Limb;
            if (m.Limb == Limb.Auto)
            {
                var from = Strikers(c, t0); var to = Strikers(c, m.Hit / 30f);
                float best = -1;
                for (int i = 1; i < to.Length; i++) { float d = (to[i] - from[i]).Length(); if (d > best) { best = d; limb = i; } }
            }
            var ts = new List<float>(); var ps = new List<Vector3>();
            for (float t = t0; t <= t1; t += dt) { ts.Add(t); ps.Add(Strikers(c, t, m.RootMotion)[limb]); }
            int n = ps.Count, peak = 1; float vPeak = 0;
            var sp = new float[n];
            for (int i = 1; i < n; i++) { sp[i] = (ps[i] - ps[i - 1]).Length() / dt; if (sp[i] > vPeak) { vPeak = sp[i]; peak = i; } }
            int hit = n - 1;
            if (m.AtHit) { float best = float.MaxValue; for (int i = 1; i < n; i++) { float d = MathF.Abs(ts[i] - m.Hit / 30f); if (d < best) { best = d; hit = i; } } }
            else if (m.ContactY > 0) { for (int i = 1; i < n; i++) if (ps[i].Y >= m.ContactY && ps[i].Y > ps[i - 1].Y) { hit = i; break; } }
            else for (int i = peak; i < n; i++) if (sp[i] <= vPeak * ContactOfPeak) { hit = i; break; }
            var vel = (ps[hit] - ps[hit - 1]) / dt;
            m.HitTime = ts[hit];
            if (m.Contact > 0) m.Speed = Math.Clamp(m.Contact / MathF.Max(vel.Length(), 0.5f), 0.65f, 2.2f);
            Raylib.TraceLog(TraceLogLevel.Info, $"LASTBELL: {m.Clip} {(Limb)limb}: peak {vPeak:0.0} m/s at f{ts[peak] * 30:0.0}, contact f{ts[hit] * 30:0.0} " +
                $"at ({ps[hit].X:0.00}, {ps[hit].Y:0.00}, {ps[hit].Z:0.00}) moving {vel.Length():0.0} m/s (game x{m.Speed:0.00}: {vel.Length() * m.Speed:0.0} m/s)");
            return new Strike(ps[hit], vel, (Limb)limb);
        }
        catch (Exception e) { Raylib.TraceLog(TraceLogLevel.Warning, "LASTBELL: contact " + e.Message); return null; }
    }

    // hit reactions, knockdown and getting up
    public const string HeadHit = "Taking_Punch", BodyHit = "Hit_To_Body", Collapse = "Stunned", Rise = "Crouch_To_Stand",
        Walk = "Walking", WalkBack = "Walking_Backwards", GuardClip = "Punch_Combo";
    /// <summary>Captured running strides (CMU mocap, tools/blender/cmu_clips.py), each one heel strike to the next,
    /// looped, in place, with the speed it was run at and its stride (m, two steps, game scale).</summary>
    public const string GuardLegs = "CMU_Guard";
    /// <summary>Getting up, captured (CMU 140_08 from the back, 139_16 from face down), and how fast they play:
    /// the captures take 5.0 s and 2.7 s; healthy adults get up from the floor in ~2-3 s when they mean to
    /// (Alexander et al. 2000; Schwickert et al. 2016).</summary>
    public const string RiseBack = "CMU_RiseBack", RiseFront = "CMU_RiseFront";
    public const float RiseBackSpeed = 1.75f, RiseFrontSpeed = 1.15f, RiseBlend = 0.35f;
    public static readonly (string Name, float Speed, float Stride)[] RunCycles =
        { ("CMU_Jog", 2.76f, 2.207f), ("CMU_Run", 3.44f, 2.631f), ("CMU_RunFast", 4.05f, 2.819f) };
    public const float HeadHitFrom = 7 / 30f, BodyHitFrom = 2 / 30f, HitSpeed = 1.5f;
    public const float CollapseSpeed = 1.15f, CollapseLand = 28 / 30f / CollapseSpeed;
    public const float RiseFrom = 12 / 30f, RiseTo = 46 / 30f, RiseSpeed = 1.4f;

    public static void Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var r = new BinaryReader(File.OpenRead(path));
            if (new string(r.ReadChars(4)) != "LBC1") return;
            int n = r.ReadInt32(), slots = r.ReadInt32();
            if (slots != Slot.Count) return;
            for (int c = 0; c < n; c++)
            {
                var clip = new Clip { Name = new string(r.ReadChars(r.ReadByte())) };
                clip.Fps = r.ReadSingle(); clip.Frames = r.ReadInt32(); clip.Loop = r.ReadInt32() != 0;
                clip.Q = new Quaternion[clip.Frames * Slot.Count]; clip.Root = new Vector3[clip.Frames]; clip.Open = new Vector2[clip.Frames];
                for (int f = 0; f < clip.Frames; f++)
                {
                    for (int i = 0; i < Slot.Count; i++)
                        clip.Q[f * Slot.Count + i] = Quaternion.Normalize(new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                    clip.Root[f] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    clip.Open[f] = new Vector2(r.ReadSingle(), r.ReadSingle());
                }
                float best = -9, worst = 9;
                for (int f = 0; f < clip.Frames; f++)
                {
                    float z = Vector3.Transform(-Vector3.UnitY, clip.Q[f * Slot.Count + Slot.LThigh]).Z;
                    if (z > best) { best = z; clip.LeftFwdFrame = f; }
                    if (z < worst) { worst = z; clip.LeftBackFrame = f; }
                }
                {
                    var fw = Vector3.Transform(Vector3.UnitZ, clip.Q[(clip.Frames - 1) * Slot.Count + Slot.Pelvis]);
                    clip.EndYaw = MathF.Atan2(fw.X, fw.Z);
                }
                if (clip.Loop)
                {
                    clip.Mean = new Quaternion[Slot.Count];
                    for (int i = 0; i < Slot.Count; i++)
                    {
                        var q0 = clip.Q[i]; var sum = Vector4.Zero;
                        for (int f = 0; f < clip.Frames - 1; f++)
                        {
                            var q = clip.Q[f * Slot.Count + i]; if (Quaternion.Dot(q, q0) < 0) q = -q;
                            sum += new Vector4(q.X, q.Y, q.Z, q.W);
                        }
                        sum = Vector4.Normalize(sum); clip.Mean[i] = new Quaternion(sum.X, sum.Y, sum.Z, sum.W);
                    }
                    for (int f = 0; f < clip.Frames - 1; f++) clip.MeanRoot += clip.Root[f] / (clip.Frames - 1);
                }
                clips[clip.Name] = clip;
            }
            AlignGuardLegs();
            ApplyTimings();
            Raylib.TraceLog(TraceLogLevel.Info, $"LASTBELL: {clips.Count} motion clips loaded");
        }
        catch (Exception e) { Raylib.TraceLog(TraceLogLevel.Warning, "LASTBELL: clips not loaded: " + e.Message); }
    }

    /// <summary>The captured boxer's hips and legs carry the captured punch's trunk, arms and head: the two
    /// actors stood turned differently to their opponent, so the legs' capture is turned about the vertical until its
    /// hips face where the punch capture's hips face (otherwise the head ended up ~40 degrees off the opponent).</summary>
    static void AlignGuardLegs()
    {
        var g = Get(GuardLegs); var m = Get(GuardClip);
        if (g == null || m == null) return;
        static float Yaw(Quaternion q) { var f = Vector3.Transform(Vector3.UnitZ, q); return MathF.Atan2(f.X, f.Z); }
        float target = Yaw(m.Q[Slot.Pelvis]);
        float sx = 0, sz = 0;
        for (int f = 0; f < g.Frames; f++) { float y = Yaw(g.Q[f * Slot.Count + Slot.Pelvis]); sx += MathF.Sin(y); sz += MathF.Cos(y); }
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, target - MathF.Atan2(sx, sz));
        for (int f = 0; f < g.Frames; f++) g.Q[f * Slot.Count + Slot.Pelvis] = Quaternion.Normalize(turn * g.Q[f * Slot.Count + Slot.Pelvis]);
        if (g.Mean.Length > 0) g.Mean[Slot.Pelvis] = Quaternion.Normalize(turn * g.Mean[Slot.Pelvis]);
    }

    /// <summary>Gives every clip-driven attack the timing of its capture: startup = wind-up to contact, a two-frame
    /// active window around contact, recovery = back to guard.</summary>
    static void ApplyTimings()
    {
        foreach (var f in typeof(AttackDef).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        {
            if (f.GetValue(null) is not AttackDef a || !Moves.TryGetValue(a.Kind, out var m) || Get(m.Clip) == null) continue;
            if (m.HitTime <= 0) { Contact(a, out _); if (m.HitTime <= 0) m.HitTime = m.Hit / 30f; }
            float fps = 30 * m.Speed;
            a.Startup = MathF.Max(0.06f, (m.HitTime - m.Start / 30f) * 30 / fps);
            a.Active = 2.5f / fps;
            a.Recovery = MathF.Max(0.1f, (m.End / 30f - m.HitTime) * 30 / fps - a.Active);
            Raylib.TraceLog(TraceLogLevel.Info, $"LASTBELL: {a.Name}: {m.Clip} x{m.Speed:0.00} startup {a.Startup:0.00}s active {a.Active:0.00}s recovery {a.Recovery:0.00}s");
        }
    }

    /// <summary>Clip time for an attack at game time t since it began.</summary>
    public static float AttackClipTime(AttackDef a, ClipMove m, float t)
    {
        float hit = m.HitTime > 0 ? m.HitTime : m.Hit / 30f;
        // the active window holds the strike at its contact frame (0.6 of a frame of travel, not 2.5): the window is
        // when the blow can land, and what is on screen when it does (and through the freeze-frame) must be the fist
        // on the face - with 2.5 frames the fast ones were drawn 20-25 cm past it (an uppercut over the head)
        float s = m.Start / 30f, h0 = hit, h1 = hit + 0.6f / 30f, e = m.End / 30f;
        if (t < a.Startup) return s + (h0 - s) * (t / a.Startup);
        if (t < a.Startup + a.Active) return h0 + (h1 - h0) * ((t - a.Startup) / a.Active);
        return h1 + (e - h1) * U.Clamp01((t - a.Startup - a.Active) / a.Recovery);
    }
}
