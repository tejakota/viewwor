using System.Numerics;

namespace Viewwor;

/// <summary>Body parts a clip can drive.</summary>
[Flags]
public enum Part { Pelvis = 1, Spine = 2, Head = 4, LArm = 8, RArm = 16, LLeg = 32, RLeg = 64, Arms = LArm | RArm, Legs = LLeg | RLeg, Upper = Spine | Head | Arms, All = 127 }

/// <summary>Procedural pose library: stances, locomotion, attacks and reactions, plus motion-captured clips layered in.</summary>
public static class Anim
{
    // ------------------------------------------------------------------ motion capture
    /// <summary>Layers a clip, sampled at time t, over a pose with weight w on the given parts. The procedural angles
    /// of those parts fade out by the same weight (what is left of them acts as an offset on the capture).</summary>
    public static Pose WithClip(Pose b, Clip c, float t, float w, Part parts = Part.All, bool root = true)
    {
        if (c == null || w <= 0.001f) return b;
        c.Sample(t, out var cp, out var r, out var open);
        return WithClipPose(b, cp, r, open, w, parts, root);
    }

    /// <summary>As WithClip, for a clip pose already sampled (and perhaps blended or scaled).</summary>
    public static Pose WithClipPose(Pose b, ClipPose cp, Vector3 r, Vector2 open, float w, Part parts = Part.All, bool root = true)
    {
        if (w <= 0.001f) return b;
        var C = b.C?.Clone() ?? new ClipPose();
        void S(int i) { float wb = C.W[i]; C.Q[i] = wb > 0.001f ? Quaternion.Slerp(C.Q[i], cp.Q[i], w) : cp.Q[i]; C.W[i] = wb + (1 - wb) * w; }
        float k = 1 - w;
        if (parts.HasFlag(Part.Pelvis))
        {
            S(Slot.Pelvis); b.LeanF *= k; b.LeanS *= k; b.Bob += (r.Y - b.Bob) * w;
            if (root) { b.RootX += (r.X - b.RootX) * w; b.RootZ += (r.Z - b.RootZ) * w; }
        }
        if (parts.HasFlag(Part.Spine)) { S(Slot.Abd); S(Slot.Chest); b.Twist *= k; b.Bend *= k; }
        if (parts.HasFlag(Part.Head)) { S(Slot.Neck); S(Slot.Head); b.HeadP *= k; b.HeadY *= k; b.HeadR *= k; }
        if (parts.HasFlag(Part.LArm)) { S(Slot.LUp); S(Slot.LFore); S(Slot.LHand); b.LShP *= k; b.LShR *= k; b.LShY *= k; b.LElb *= k; b.LOpen += (open.X - b.LOpen) * w; }
        if (parts.HasFlag(Part.RArm)) { S(Slot.RUp); S(Slot.RFore); S(Slot.RHand); b.RShP *= k; b.RShR *= k; b.RShY *= k; b.RElb *= k; b.ROpen += (open.Y - b.ROpen) * w; }
        if (parts.HasFlag(Part.LLeg)) { S(Slot.LThigh); S(Slot.LShin); S(Slot.LFoot); b.LHipP *= k; b.LHipR *= k; b.LKnee *= k; }
        if (parts.HasFlag(Part.RLeg)) { S(Slot.RThigh); S(Slot.RShin); S(Slot.RFoot); b.RHipP *= k; b.RHipR *= k; b.RKnee *= k; }
        b.C = C;
        return b;
    }

    /// <summary>Scales down the clip weights of some parts (k = what is kept).</summary>
    public static void FadeClip(ref Pose p, Part parts, float k)
    {
        if (p.C == null || k >= 1) return;
        var C = p.C.Clone();
        void F(params int[] s) { foreach (var i in s) C.W[i] *= k; }
        if (parts.HasFlag(Part.Pelvis)) F(Slot.Pelvis);
        if (parts.HasFlag(Part.Spine)) F(Slot.Abd, Slot.Chest);
        if (parts.HasFlag(Part.Head)) F(Slot.Neck, Slot.Head);
        if (parts.HasFlag(Part.LArm)) F(Slot.LUp, Slot.LFore, Slot.LHand);
        if (parts.HasFlag(Part.RArm)) F(Slot.RUp, Slot.RFore, Slot.RHand);
        if (parts.HasFlag(Part.LLeg)) F(Slot.LThigh, Slot.LShin, Slot.LFoot);
        if (parts.HasFlag(Part.RLeg)) F(Slot.RThigh, Slot.RShin, Slot.RFoot);
        if (parts.HasFlag(Part.Pelvis)) { p.RootX *= k; p.RootZ *= k; }
        p.C = C;
    }

    // ------------------------------------------------------------------ the guard, solved on the body
    // Arm angle offsets (LShP, LShR, LShY, LElb, RShP, RShR, RShY, RElb) laid over the captured guard. Each was solved
    // on the skeleton for where the fists and elbows must be (relative to the chin), with the skinned-mesh penetration
    // test (PenCheck) in the cost: 0 cm into the head, trunk or other arm in every one.
    /// <summary>Arjun's guard. The captured stance held the lead fist 38 cm out and 5 cm under the chin with the lead
    /// elbow flared 16 cm outside the shoulder line, and the rear fist 9 cm under the chin: an open chin. Now the lead
    /// fist is 29 cm out at chin height, the rear fist on the cheek (10 cm in front of the chin), both elbows tucked
    /// 3 cm inside the shoulders over the ribs.</summary>
    public static readonly float[] TightGuardArms = { 4.0f, -43.5f, 9.0f, 23.0f, 1.0f, 16.0f, 17.0f, 16.0f };
    /// <summary>Each defence at its deepest point, over the captured guard (DodgeKind order). The hands stay glued to
    /// the face while the head and body move: the fists 12-22 cm in front of the chin and level with it, elbows in.
    /// Before, the slip right and the side-steps dropped both fists 11-13 cm under the chin and the duck left the lead
    /// fist 35 cm out from the face.</summary>
    static readonly float[][] DefenceArms =
    {
        new[] { 4.5f, -44.0f, 41.5f, 48.5f, 22.0f, 2.0f, 3.5f, 1.5f },      // slip left
        new[] { 10.0f, -42.0f, 47.0f, 35.5f, 21.0f, 10.0f, -3.0f, 4.0f },   // slip right
        new[] { 20.0f, -32.5f, 59.0f, 43.5f, 0.0f, -6.5f, 16.0f, 22.0f },   // duck
        new[] { -8.0f, -42.0f, 17.0f, 26.5f, -1.5f, -7.5f, 19.0f, 25.5f },  // pull back (the lead hand stays out to parry)
        new[] { 2.5f, -48.0f, 32.0f, 35.0f, 12.5f, 4.0f, 7.5f, 11.0f },     // step back
        new[] { 5.5f, -44.0f, 42.0f, 49.0f, 24.0f, 2.0f, 3.0f, 0.0f },      // side-step left
        new[] { 11.5f, -41.0f, 48.5f, 36.5f, 24.0f, 15.0f, 0.0f, 0.0f },    // side-step right
    };
    /// <summary>Blocking a body shot or a kick, over the high guard: the elbows drop onto the ribs and the forearms
    /// cover the body, fists still at the chin.</summary>
    static readonly float[] BodyBlockArms = { -22.0f, -2.0f, -1.0f, 1.0f, -24.0f, -3.5f, -2.0f, 0.0f };   // elbows 11 cm lower, onto the ribs (forearms pressed on them: 2.1-2.7 cm into the clothed trunk, every build)

    public static void AddArms(ref Pose p, float[] o, float w)
    {
        if (w == 0) return;
        p.LShP += o[0] * w; p.LShR += o[1] * w; p.LShY += o[2] * w; p.LElb += o[3] * w;
        p.RShP += o[4] * w; p.RShR += o[5] * w; p.RShY += o[6] * w; p.RElb += o[7] * w;
    }

    /// <summary>Arjun's fighting stance: the captured guard, hands up and elbows in, chin tucked behind the lead
    /// shoulder.</summary>
    public static Pose HeroGuard(float time, float breathe = 1f)
    {
        var p = ClipGuard(time, breathe);
        if (p.C == null) return p;
        AddArms(ref p, TightGuardArms, 1);
        p.HeadP += 4;
        return p;
    }

    /// <summary>A defensive movement's envelope over its duration: in fast (the body gets there before the blow
    /// does), held while the blow passes, out loaded for the counter. A plain sine (half the time getting there, no
    /// hold) read as a slow, floaty sway - most of all in slow motion.</summary>
    static float DefEnv(float k) => Smooth01(k / 0.26f) * (1 - Smooth01((k - 0.7f) / 0.3f));
    /// <summary>How deep into the defence the body is at k (the duck has its own drop-hold-rise).</summary>
    static float DefWeight(float k, DodgeKind d) => d == DodgeKind.Duck ? DuckEnv(k) : DefEnv(k);
    static float DuckEnv(float k)
    {
        float s = MathF.Sin(MathF.Min(1, k * 1.25f) * MathF.PI);     // quick down, held, up
        if (k > 0.4f && k < 0.8f) s = MathF.Max(s, 0.92f);
        return s;
    }
    static float Smooth01(float x) { x = U.Clamp01(x); return x * x * (3 - 2 * x); }

    /// <summary>Fighting stance from motion capture (orthodox, bladed: left foot and shoulder lead), breathing.</summary>
    /// <summary>The guard's stance (pelvis and legs) from the boxing capture's average pose.</summary>
    static (ClipPose, Vector3)? guardLegs;
    public static (ClipPose, Vector3)? GuardLegPose()
    {
        if (guardLegs != null) return guardLegs;
        var g = Clips.Get(Clips.GuardLegs);
        if (g == null || g.Mean.Length == 0) return null;
        var cp = new ClipPose();
        for (int i = 0; i < Slot.Count; i++) { cp.Q[i] = g.Mean[i]; cp.W[i] = 1; }
        guardLegs = (cp, g.MeanRoot);
        return guardLegs;
    }
    public static Pose ClipGuard(float time, float breathe = 1f)
    {
        var c = Clips.Get(Clips.GuardClip);
        if (c == null) return Guard(time, breathe);
        var p = WithClip(default, c, 0, 1);
        // the legs and hips of a real fighter's guard (CMU boxing capture: its average stance over a second and a half
        // of guard): knees soft, hips a few cm under standing height, feet ~0.5 m apart - the captured punch's first
        // frame alone had the feet 0.69 m apart and the hips 13 cm down, a squat no fighter holds. The average, not
        // the capture itself: the boxer shuffles his feet 15-20 cm every second, which a street fighter does not.
        if (GuardLegPose() is var (gp, gr)) p = WithClipPose(p, gp, gr, new Vector2(p.LOpen, p.ROpen), 1, Part.Pelvis | Part.Legs, false);
        p.Bob += MathF.Sin(time * 3.2f) * 0.01f * breathe;
        p.Bend += MathF.Sin(time * 3.2f + 0.6f) * 1.2f * breathe;
        p.HeadP += MathF.Sin(time * 1.3f) * 1.5f * breathe;
        return p;
    }

    /// <summary>Flinch from a blow: the captured head snap-back (straight shots) or double-over (body); blows from
    /// the side or from below lean on the reaction springs instead (frontal = how straight-on it came).</summary>
    public static Pose HitClip(Zone zone, float t, float frontal = 1)
    {
        bool head = zone != Zone.Body;
        var c = Clips.Get(head ? Clips.HeadHit : Clips.BodyHit);
        if (c == null) { var p = Hit(0); p.LeanF = -4; return p; }
        float w = head ? 0.3f + 0.7f * frontal : 1;
        return WithClip(ClipGuard(0, 0), c, (head ? Clips.HeadHitFrom : Clips.BodyHitFrom) + t * Clips.HitSpeed, w);
    }

    // ------------------------------------------------------------------ falling and getting up
    /// <summary>A body falling as a pendulum about its feet: th = the physical lean angle (radians) from
    /// <see cref="Fighter"/>; buckle = how far the knees have given way. Conscious fallers tuck the chin, squat and
    /// put their hands out ~0.2-0.3 s after balance goes (the passive phase before reactions); a knocked-out body
    /// shows the fencing response - one arm stiffly extended, the other flexed - and the head lolls.</summary>
    public static Pose Fall(Pose from, float th, int sign, bool ko, float buckle, float t, float scale)
    {
        var lie = sign < 0 ? Down(0, ko) : DownFront(0, ko);
        float deg = MathF.Min(th, 1.5f) * 57.2958f;
        // the limbs leave the stance during the passive phase and head toward their reaction
        var p = Pose.Lerp(from, lie, U.EaseInOut(U.Clamp01(t / 0.45f)) * 0.5f);
        FadeClip(ref p, Part.Pelvis | Part.Legs, 1 - U.Clamp01(t / 0.12f));
        p.Yaw = 0; p.RootX = 0; p.RootZ = 0; p.LeanS *= 0.5f;
        p.LeanF = sign * deg;
        float hip = Rig.HipH * (1 - 0.25f * buckle);
        p.Bob = MathF.Max(hip * MathF.Cos(MathF.Min(th, 1.5f)), 0.13f) - Rig.HipH;
        // legs: the knees give way (KO) or flex into a squat (conscious), hips flex with them
        float knee = (ko ? 60 : 45) * buckle, hipF = (ko ? 35 : 30) * buckle;
        p.LKnee = knee; p.RKnee = knee * 0.85f; p.LHipP = hipF; p.RHipP = hipF * 0.8f; p.LHipR = 6; p.RHipR = 6;
        float react = U.EaseInOut(U.Clamp01((t - (ko ? 0 : 0.2f)) / (ko ? 0.15f : 0.25f)));
        Pose arms = p;
        if (ko)
        {   // fencing response
            arms.LShP = 115; arms.LShR = 10; arms.LShY = 0; arms.LElb = 5; arms.RShP = 45; arms.RShR = 25; arms.RShY = 10; arms.RElb = 115;
            arms.LOpen = 0.4f; arms.ROpen = 0.3f; arms.HeadP = -18; arms.HeadY = 10;
        }
        else if (sign < 0)
        {   // backward: hands reach back for the floor, chin tucked
            arms.LShP = -40; arms.LShR = 30; arms.LShY = 0; arms.LElb = 15; arms.RShP = -35; arms.RShR = 32; arms.RShY = 0; arms.RElb = 18;
            arms.LOpen = 1; arms.ROpen = 1; arms.HeadP = 28; arms.HeadY = 0;
        }
        else
        {   // forward: hands out in front, head turned aside
            arms.LShP = 95; arms.LShR = 15; arms.LShY = 0; arms.LElb = 25; arms.RShP = 90; arms.RShR = 18; arms.RShY = 0; arms.RElb = 28;
            arms.LOpen = 1; arms.ROpen = 1; arms.HeadP = -25; arms.HeadY = 35;
        }
        arms.C = p.C;
        if (p.C != null) FadeClip(ref arms, Part.Arms | Part.Head | Part.Spine, 1 - react);
        p = LerpUpper(p, arms, react);
        // just before the impact the body settles into the lying pose
        float settle = U.Clamp01((th - 1.15f) / 0.3f);
        if (settle > 0) { var q = Pose.Lerp(p, lie, settle * 0.6f); q.LeanF = p.LeanF; q.Bob = p.Bob; p = q; }
        return p;
    }

    static Pose LerpUpper(Pose a, Pose b, float k)
    {
        var r = a;
        float L(float x, float y) => x + (y - x) * k;
        r.LShP = L(a.LShP, b.LShP); r.LShR = L(a.LShR, b.LShR); r.LShY = L(a.LShY, b.LShY); r.LElb = L(a.LElb, b.LElb);
        r.RShP = L(a.RShP, b.RShP); r.RShR = L(a.RShR, b.RShR); r.RShY = L(a.RShY, b.RShY); r.RElb = L(a.RElb, b.RElb);
        r.LOpen = L(a.LOpen, b.LOpen); r.ROpen = L(a.ROpen, b.ROpen); r.HeadP = L(a.HeadP, b.HeadP); r.HeadY = L(a.HeadY, b.HeadY);
        r.C = b.C;
        return r;
    }

    /// <summary>Seconds from lying to the captured crouch (sit up 0.55 s + shift over the feet 0.45 s), and in all.</summary>
    public const float RiseSit = 0.55f, RiseToCrouch = 1.0f;
    public static float RiseTime => Clips.Get(Clips.Rise) == null ? 0.7f : RiseToCrouch + (Clips.RiseTo - Clips.RiseFrom) / Clips.RiseSpeed;

    /// <summary>Getting up the way young adults do (Alexander et al. 2000: "Sit and Crouch"): from the back, sit up
    /// with the hands pushing behind and the feet drawn in, then bring the weight forward over the feet into a crouch;
    /// from the front, push up onto hands and knees first. The captured crouch-to-stand finishes it.</summary>
    public static Clip RiseClip(int sign) => Clips.Get(sign < 0 ? Clips.RiseBack : Clips.RiseFront);
    public static float RiseSpeed(int sign) => sign < 0 ? Clips.RiseBackSpeed : Clips.RiseFrontSpeed;
    /// <summary>How long getting up takes (seconds), from the back (sign &lt; 0) or from the front.</summary>
    public static float RiseTimeFor(int sign) => RiseClip(sign) is { } rc ? rc.Duration / RiseSpeed(sign) : RiseTime;

    public static Pose Rise(in Pose from, float t, int sign, float time)
    {
        if (RiseClip(sign) is { } rc)
        {   // the captured get-up, eased in from however the body came to lie
            float w = U.EaseInOut(U.Clamp01(t / Clips.RiseBlend));
            return WithClip(from, rc, t * RiseSpeed(sign), w, Part.All, false);
        }
        var c = Clips.Get(Clips.Rise);
        if (c == null) return GetUp(U.Clamp01(t / 0.7f), time, sign);
        var crouch = WithClip(default, c, Clips.RiseFrom, 1, Part.All, false);
        Pose mid = default;
        if (sign < 0)
        {   // sitting, hands planted behind, one foot drawn in
            // geometry: hip joint ~0.13 m up (on the buttocks); thigh 0.44 m rising 40-50 deg, shin 0.40 m down to an
            // ankle ~0.10 m up - knees 91 / 120 deg - so buttocks and both feet are on the floor together
            mid.LeanF = -12; mid.Bob = -(Rig.HipH - 0.13f); mid.Bend = 22;
            mid.LHipP = 118; mid.RHipP = 128; mid.LKnee = 91; mid.RKnee = 120; mid.LHipR = 10; mid.RHipR = 8;
            mid.LShP = -38; mid.LShR = 26; mid.LElb = 10; mid.RShP = -34; mid.RShR = 28; mid.RElb = 12; mid.HeadP = 14;
        }
        else
        {   // hands and knees
            // trunk tilted 68 deg so the shoulders (~0.7 m) sit an arm's length above the floor; thighs and arms vertical
            mid.LeanF = 68; mid.Bob = -(Rig.HipH - 0.5f);
            mid.LHipP = 70; mid.RHipP = 70; mid.LKnee = 95; mid.RKnee = 95; mid.LHipR = 6; mid.RHipR = 6;
            mid.LShP = 68; mid.LShR = 8; mid.LElb = 5; mid.RShP = 68; mid.RShR = 8; mid.RElb = 5; mid.HeadP = -40;
        }
        mid.LOpen = mid.ROpen = 1;
        if (t < RiseSit) return Pose.Lerp(from, mid, U.EaseInOut(t / RiseSit));
        if (t < RiseToCrouch) return Pose.Lerp(mid, crouch, U.EaseInOut((t - RiseSit) / (RiseToCrouch - RiseSit)));
        return WithClip(default, c, Clips.RiseFrom + (t - RiseToCrouch) * Clips.RiseSpeed, 1, Part.All, false);
    }

    public static Pose Guard(float time) => Guard(time, 1f);

    public static Pose Guard(float time, float breathe)
    {
        Pose g = default;
        g.Bob = -0.06f + MathF.Sin(time * 3.2f) * 0.012f * breathe; g.LeanF = 6; g.Twist = -14; g.HeadP = 4;
        g.LShP = 52; g.LShR = 15; g.LShY = 14; g.LElb = 104; g.LWrist = 2;   // lead elbow off the ribs: it was 3 cm into the chest (PEN_FIX=brawl)
        g.RShP = 34; g.RShR = 8; g.RShY = 22; g.RElb = 114;
        g.LHipP = 18; g.LHipR = 6; g.LKnee = 22;
        g.RHipP = -8; g.RHipR = 8; g.RKnee = 18;
        return g;
    }

    public static Pose Relaxed(float time)
    {
        Pose p = default;
        p.Bob = MathF.Sin(time * 2f) * 0.006f;
        p.LShP = 4; p.LShR = 7; p.LElb = 12; p.RShP = 4; p.RShR = 7; p.RElb = 12; p.LOpen = 0.55f; p.ROpen = 0.55f;
        p.LHipR = 3; p.RHipR = 3; p.LKnee = 3; p.RKnee = 3;
        return p;
    }

    /// <summary>Leg cycle on top of a base upper-body pose. amt 0..1 walk, &gt;1 run.</summary>
    public static Pose Locomote(Pose b, float phase, float amt, bool guard)
    {
        float sw = MathF.Sin(phase);
        float A = 28 * MathF.Min(amt, 1.6f);
        b.LHipP = sw * A + (guard ? 6 : 0); b.RHipP = -sw * A + (guard ? 6 : 0);
        b.LHipR = 4; b.RHipR = 4;
        b.LKnee = 10 + MathF.Max(0, MathF.Sin(phase + 1.7f)) * 55 * MathF.Min(amt, 1.4f);
        b.RKnee = 10 + MathF.Max(0, MathF.Sin(phase + 1.7f + MathF.PI)) * 55 * MathF.Min(amt, 1.4f);
        b.Bob += -0.02f + MathF.Abs(MathF.Cos(phase)) * 0.035f * MathF.Min(amt, 1.3f) - (guard ? 0.03f : 0);
        b.Twist += sw * 6 * amt;
        if (!guard)
        {
            b.LShP = -sw * 26 * amt + 4; b.RShP = sw * 26 * amt + 4;
            b.LElb = 15 + 50 * MathF.Max(0, amt - 0.8f); b.RElb = b.LElb;
            b.LeanF = 4 + 8 * MathF.Max(0, amt - 0.9f);
        }
        return b;
    }

    public static Pose Block(float time) => Block(time, 0, 0);

    /// <summary>The block, shaped by what is coming: body = a body shot or a kick (elbows down over the ribs, a
    /// little crouched over them), over = an overhead stick (both forearms up over the head), else the high guard.</summary>
    public static Pose Block(float time, float body, float over)
    {
        var p = HighBlock(time);
        if (body > 0.001f)
        {
            AddArms(ref p, BodyBlockArms, body);
            p.Bend += 7 * body; p.LKnee += 8 * body; p.RKnee += 8 * body; p.LHipP += 5 * body; p.RHipP += 5 * body;
            p.Bob -= 0.025f * body; p.Twist -= 5 * body; p.HeadP += 4 * body;
        }
        if (over > 0.001f)
        {   // the cover against an overhead stick (as React's, solved on the body: GUARD_SOLVE=1 GS_HU=0.30)
            float k = over;
            p.LShP += (105.5f - p.LShP) * k; p.LShR += (9 - p.LShR) * k; p.LShY += (11.5f - p.LShY) * k; p.LElb += (98 - p.LElb) * k;
            p.RShP += (108 - p.RShP) * k; p.RShR += (9 - p.RShR) * k; p.RShY += (11.5f - p.RShY) * k; p.RElb += (96 - p.RElb) * k;
            p.LOpen += (0.8f - p.LOpen) * k; p.ROpen += (0.8f - p.ROpen) * k;
            p.HeadP += 14 * k; p.Bend += 8 * k; p.LKnee += 10 * k; p.RKnee += 10 * k; p.Bob -= 0.03f * k;
        }
        return p;
    }

    static Pose HighBlock(float time)
    {
        // the high guard: fists at the temples / cheekbones, forearms upright in front of the face, elbows down and
        // in in front of the ribs (solved on the body: GUARD_SOLVE=1). It was the upper arms driven across the body
        // with the elbows meeting in the middle and the fists out wide above the head - a V, not a guard
        var p = Guard(time, 0.3f);
        // (then the thumbs taken out of the head: they were 3 cm into the temples on the skinned mesh - PEN_FIX=block)
        p.LShP = 63.5f; p.LShR = 10; p.LShY = 18; p.LElb = 130; p.RShP = 63.5f; p.RShR = 10; p.RShY = 18; p.RElb = 130; p.LWrist = 2; p.RWrist = 2;
        p.LeanF = 12; p.Bob = -0.12f; p.LKnee = 30; p.RKnee = 28; p.HeadP = 12; p.Twist = -6;
        return p;
    }

    /// <summary>
    /// What a struck body does beyond being pushed (the push itself - head and trunk thrown by the blow, steps when
    /// balance goes - is physics, in Fighter). Reflexes: the startle / protective response starts ~65-120 ms after
    /// the impact (neck flexors within 120 ms, arm movements from ~65 ms) - chin tucks, shoulders and knees dip,
    /// the arms come up to cover where the blow came from; a blow to the body curls the trunk over the ribs;
    /// an overhand stick makes both forearms go up over the head. With pain (a weapon, a hard blow) a hand then goes
    /// to the spot that was hit. t: time since the hit; from: the side the blow came from (body space, x = his left);
    /// sev 0..1; hold: how long the cover is held before it relaxes.
    /// </summary>
    public static Pose React(Pose b, Zone zone, Vector3 from, float sev, bool overhead, bool pain, float t, float hold)
    {
        const float latency = 0.08f;
        float on = U.EaseInOut(U.Clamp01((t - latency) / 0.16f));
        float off = 1 - U.EaseInOut(U.Clamp01((t - latency - hold) / 0.4f));
        float w = on * off * (0.55f + 0.45f * sev);
        if (w <= 0.001f) return b;
        bool fromLeft = from.X > 0;           // body space: +x is his left
        var c = b;
        FadeClip(ref c, Part.Arms, 0);
        c.LOpen = c.ROpen = 0.3f;
        float dip;
        if (overhead)
        {
            // both forearms thrown up, upright and side by side in front of the face, the hands open above the head;
            // the head ducks between the shoulders (solved on the body: GUARD_SOLVE=1 GS_HU=0.30). It used to cross
            // the forearms in a V over the head
            c.LShP = 105.5f; c.LShR = 9; c.LShY = 11.5f; c.LElb = 98; c.RShP = 108; c.RShR = 9; c.RShY = 11.5f; c.RElb = 96;
            c.LOpen = c.ROpen = 0.8f;
            c.HeadP += 24; c.Bend += 14; dip = 26;
        }
        else if (zone == Zone.Body)
        {
            // elbows clamp onto the ribs, the trunk curls over the blow
            c.LShP = 32; c.LShR = 6; c.LShY = 24; c.LElb = 118; c.RShP = 32; c.RShR = 6; c.RShY = 24; c.RElb = 118;
            c.Bend += 10 + 16 * sev; c.LeanF += 4 + 6 * sev; c.HeadP += 14; dip = 14 + 14 * sev;
        }
        else if (zone == Zone.Legs)
        {
            c.LShP = 40; c.LShR = 14; c.LElb = 70; c.RShP = 40; c.RShR = 14; c.RElb = 70;
            c.Bend += 8; c.HeadP += 10; dip = 12;
            if (fromLeft) c.LKnee += 25 * sev; else c.RKnee += 25 * sev;
        }
        else
        {
            // a shell: the high guard (fists at the temples, forearms upright and parallel in front of the face,
            // elbows in), the side the blow came from a little higher and further out to cover the side of the head
            c.LShP = 71.5f; c.LShR = 16; c.LShY = 18; c.LElb = 130; c.RShP = 71.5f; c.RShR = 16; c.RShY = 18; c.RElb = 130;
            if (fromLeft) { c.LShP = 80; c.LShR = 26; c.LShY = 10; c.LElb = 126; } else { c.RShP = 80; c.RShR = 26; c.RShY = 10; c.RElb = 126; }
            c.HeadP += 12; c.Bend += 8; dip = 10;
        }
        c.LKnee += dip; c.RKnee += dip; c.LHipP += dip * 0.55f; c.RHipP += dip * 0.55f;
        c.Bob -= dip * 0.0022f;
        var r = Pose.Lerp(b, c, w);
        // pain: a hand goes to where it hurts once the first cover is down
        if (pain)
        {
            float k = U.EaseInOut(U.Clamp01((t - 0.45f) / 0.3f)) * (1 - U.EaseInOut(U.Clamp01((t - 0.75f - hold) / 0.5f))) * sev;
            if (k > 0.001f)
            {
                var h = r;
                FadeClip(ref h, Part.Arms, 0);
                if (zone == Zone.Body)
                {
                    if (fromLeft) { h.LShP = 22; h.LShR = 10; h.LShY = 40; h.LElb = 95; h.LOpen = 1; }
                    else { h.RShP = 22; h.RShR = 10; h.RShY = 40; h.RElb = 95; h.ROpen = 1; }
                }
                else
                {   // hand on the head where the stick landed, the other arm half up
                    if (fromLeft) { h.LShP = 145; h.LShR = 38; h.LShY = 12; h.LElb = 128; h.LOpen = 1; h.RShP = 60; h.RElb = 100; }
                    else { h.RShP = 145; h.RShR = 38; h.RShY = 12; h.RElb = 128; h.ROpen = 1; h.LShP = 60; h.LElb = 100; }
                    h.HeadP += 10; h.HeadR += fromLeft ? 8 : -8;
                }
                r = Pose.Lerp(r, h, k);
            }
        }
        return r;
    }

    public static Pose Hit(float seed)
    {
        Pose p = Guard(0, 0);
        p.LeanF = -16; p.HeadP = -26; p.Twist = seed > 0 ? 22 : -30; p.HeadY = seed * 25;
        p.LShP = 30; p.LShR = 35; p.LElb = 60; p.RShP = 25; p.RShR = 40; p.RElb = 50;
        p.Bob = -0.04f;
        return p;
    }

    public static Pose Stagger(float time)
    {
        Pose p = Guard(0, 0);
        p.LeanF = -12 + MathF.Sin(time * 9) * 5; p.HeadP = -10; p.HeadY = MathF.Sin(time * 6) * 20;
        p.LShP = 20; p.LShR = 55; p.LElb = 30; p.RShP = 20; p.RShR = 55; p.RElb = 30; p.LOpen = 0.8f; p.ROpen = 0.8f;
        return p;
    }

    public static Pose Airborne(float t)
    {
        Pose p = default;
        p.LeanF = -45 - U.Clamp01(t * 2) * 30; p.HeadP = -15;
        p.LShP = 130; p.LShR = 50; p.LElb = 30; p.RShP = 120; p.RShR = 55; p.RElb = 40;
        p.LHipP = 45; p.LKnee = 55; p.RHipP = 25; p.RKnee = 35; p.LOpen = 0.8f; p.ROpen = 0.8f;
        return p;
    }

    public static Pose Down(float time, bool ko)
    {
        Pose p = default;
        p.LeanF = -90; p.Bob = -(Rig.HipH - 0.15f);
        // solved on the body for floor contact (harness: every build): the arms lie on the floor, palms and fingers
        // within 1 cm of it, the heels on it, the back of the head resting. Before, the shoulders were flexed and the
        // elbows bent, so a man on his back held his hands 0.4-0.6 m up in the air and his heels 10-18 cm off the
        // floor - the 'floating' bodies
        p.LShP = -13; p.LShR = ko ? 80 : 65; p.LElb = 2; p.RShP = -14; p.RShR = ko ? 75 : 60; p.RElb = 3;
        p.LHipR = 12; p.RHipR = 10;
        if (ko) { p.LHipP = 2; p.LKnee = 13; p.RHipP = 3.5f; p.RKnee = 17; }
        else { p.LHipP = 10; p.LKnee = 30; p.RHipP = 25; p.RKnee = 63; }       // groggy: one knee drawn up, heel down
        p.HeadY = ko ? 35 : MathF.Sin(time * 2) * 10;
        p.HeadP = ko ? -17 : -16 + MathF.Sin(time * 1.3f) * 3; p.LOpen = 0.7f; p.ROpen = 0.7f;
        return p;
    }

    public static Pose DownFront(float time, bool ko)
    {
        Pose p = default;
        p.LeanF = 90; p.Bob = -(Rig.HipH - 0.13f);
        // the arms lie along the body on the floor (lying face down, any bend of the elbows or reach of the shoulders
        // would push the hands down through the floor and prop the body up off it)
        p.LShP = 0; p.LShR = ko ? 14 : 22; p.LShY = 0; p.LElb = 4; p.RShP = 0; p.RShR = ko ? 12 : 20; p.RShY = 0; p.RElb = 4;
        // legs flat, knees just off straight so the shins rise a little toward the stretched feet lying on their tops
        p.LHipP = 0; p.LKnee = 8; p.RHipP = 2; p.RKnee = ko ? 6 : 12; p.LHipR = 7; p.RHipR = 7;
        p.HeadY = ko ? 70 : 60 + MathF.Sin(time * 2) * 6; p.HeadP = -30;
        p.LOpen = 0.8f; p.ROpen = 0.8f;
        return p;
    }

    /// <summary>Toppling over: k 0..1, sign -1 falls on the back, +1 on the front.</summary>
    public static Pose Topple(Pose from, float k, int sign, float time)
    {
        var lie = sign < 0 ? Down(time, false) : DownFront(time, false);
        float e = k * k; // gravity-like acceleration
        var p = Pose.Lerp(from, lie, e);
        p.LShP += MathF.Sin(k * MathF.PI) * 50; p.RShP += MathF.Sin(k * MathF.PI) * 45; // arms flail to break the fall
        p.LOpen = 1; p.ROpen = 1;
        return p;
    }

    public static Pose GetUp(float k, float time, int sign = -1)
    {
        Pose crouch = Guard(time, 0);
        crouch.Bob = -0.38f; crouch.LeanF = 35; crouch.LKnee = 95; crouch.RKnee = 100; crouch.LHipP = 80; crouch.RHipP = 60;
        crouch.LShP = 50; crouch.RShP = 40; crouch.LElb = 40; crouch.RElb = 40;
        if (k < 0.5f) return Pose.Lerp(sign < 0 ? Down(time, false) : DownFront(time, false), crouch, U.EaseInOut(k * 2));
        return Pose.Lerp(crouch, Guard(time), U.EaseInOut((k - 0.5f) * 2));
    }

    /// <summary>A fighter's evasion: dip the knees, slip the head off the line and step (sideways or back), guard
    /// up, facing the threat; side = (to his right, forward) of the step.</summary>
    public static Pose Slip(Pose guard, float k, Vector2 side)
    {
        var p = guard;
        float s = DefEnv(k);                               // in fast, held while the blow passes, out
        float r = Math.Clamp(side.X, -1, 1), f = Math.Clamp(side.Y, -1, 1);
        p.Bob -= 0.11f * s;                                // knees bend: the head drops ~10 cm
        p.LKnee += 22 * s; p.RKnee += 22 * s; p.LHipP += 14 * s; p.RHipP += 14 * s;
        float lean = -r * 12 * s;
        p.LeanS += lean; p.LeanF += (0.6f * MathF.Abs(r) * 6 + f * 10) * s;   // the trunk carries the head off the line
        p.HeadR += -r * 10 * s; p.Twist += r * 10 * s;
        // the legs stay under him: the hips counter the pelvis tilt so both feet stay down (a small step, not a hop)
        p.LHipR -= lean; p.RHipR += lean;
        p.LHipR += MathF.Max(0, -r) * 4 * s; p.RHipR += MathF.Max(0, r) * 4 * s;
        p.LHipP += f * 8 * s; p.RHipP -= f * 6 * s;
        return p;
    }

    /// <summary>The pose of each defence at k (0..1) of its duration.</summary>
    public static Pose Defend(Pose guard, float k, DodgeKind d, bool tightGuard = false)
    {
        var p = DefendBody(guard, k, d);
        if (guard.C != null)
        {   // the hands: from the stance's guard to the defence's (solved at its deepest point), chin tucked
            var o = DefenceArms[(int)d];
            var rel = tightGuard ? o.Select((x, i) => x - TightGuardArms[i]).ToArray() : o;
            float a = DefWeight(k, d);    // the hands keep time with the head and body they protect
            AddArms(ref p, rel, a);
            p.HeadP += 5 * a;
        }
        return p;
    }

    static Pose DefendBody(Pose guard, float k, DodgeKind d) => d switch
    {
        DodgeKind.SlipLeft => Slip(guard, k, new Vector2(-1, 0)),
        DodgeKind.SlipRight => Slip(guard, k, new Vector2(1, 0)),
        DodgeKind.Duck => Duck(guard, k),
        DodgeKind.PullBack => PullBack(guard, k),
        DodgeKind.StepBack => Slip(guard, k, new Vector2(0, -1)),
        DodgeKind.SideStepLeft => Slip(guard, k, new Vector2(-1, 0.35f)),
        _ => Slip(guard, k, new Vector2(1, 0.35f)),
    };

    /// <summary>Duck / bob: the knees bend (not the waist) and the head drops ~30 cm under the swing, chin tucked,
    /// guard tight; it comes back up loaded on the legs.</summary>
    public static Pose Duck(Pose guard, float k)
    {
        var p = guard;
        float s = DuckEnv(k);
        p.Bob -= 0.30f * s;
        p.LKnee += 62 * s; p.RKnee += 62 * s; p.LHipP += 44 * s; p.RHipP += 44 * s;
        p.LeanF += 16 * s; p.Bend += 8 * s;                         // a little forward over the knees, back straight
        p.HeadP += 14 * s;                                            // chin tucked
        p.LElb += 8 * s; p.RElb += 8 * s;                             // hands in tight by the face
        return p;
    }

    /// <summary>Pull back (sway): the weight goes onto the back foot and the head moves back out of reach; feet stay.</summary>
    public static Pose PullBack(Pose guard, float k)
    {
        var p = guard;
        float s = DefEnv(k);
        p.LeanF -= 16 * s; p.Bend -= 6 * s; p.HeadP -= 8 * s;
        p.RKnee += 28 * s; p.RHipP += 18 * s; p.LKnee += 6 * s;       // sitting onto the rear leg
        p.Bob -= 0.05f * s; p.Twist += 8 * s;                         // the rear shoulder loads for the cross
        return p;
    }

    public static Pose Roll(float k)
    {
        Pose p = default;
        p.LeanF = U.EaseInOut(k) * 360; p.Bob = -0.42f * MathF.Sin(k * MathF.PI);
        float tuck = MathF.Sin(k * MathF.PI);
        p.LHipP = 100 * tuck; p.RHipP = 95 * tuck; p.LKnee = 120 * tuck; p.RKnee = 125 * tuck;
        p.LShP = 60 + 50 * tuck; p.RShP = 60 + 50 * tuck; p.LElb = 110; p.RElb = 110; p.HeadP = 30 * tuck;
        return p;
    }

    /// <summary>Gloating over a beaten opponent (variant 0-3): hands on hips with the chest out, laughing; arms folded,
    /// looking down at him; a slow mocking clap; pointing down at him and laughing. Laughter shows as small, quick
    /// shoulder and trunk shakes; nothing swings through big angles.</summary>
    public static Pose Taunt(float time) => Taunt(time, 0);

    public static Pose Taunt(float time, int variant)
    {
        var p = Relaxed(time);
        float laugh = MathF.Max(0, MathF.Sin(time * 1.7f)) * (0.6f + 0.4f * MathF.Sin(time * 15f));   // bursts of laughter
        p.LHipR = 9; p.RHipR = 9;
        switch (((variant % 4) + 4) % 4)
        {
            case 0: // hands on hips, chest out, chin up, laughing
                p.LShP = -12; p.LShR = 38; p.LShY = -25; p.LElb = 95; p.RShP = -12; p.RShR = 38; p.RShY = -25; p.RElb = 95;
                p.LOpen = 0.5f; p.ROpen = 0.5f; p.LeanF = -5; p.HeadP = -12 - laugh * 6; p.Bend = -laugh * 3; p.Bob += laugh * 0.006f;
                break;
            case 1: // arms folded, weight on one leg, looking down at him
                p = ArmsCrossed(time); p.HeadP = 16; p.HeadY = 6; p.LeanS = 3; p.LHipR = 6; p.RHipR = 12; p.Bend = laugh * 2;
                break;
            case 2: // slow clap
                float c = 0.5f + 0.5f * MathF.Sin(time * 7.5f);   // ~1.2 claps a second
                // the palms meet at the midline and open ~22 cm (palm centres measured, CLAP_SCAN): the old turn of
                // 38-50 degrees carried the hands past each other, forearm through forearm, and never apart
                p.LShP = 38; p.LShR = 24; p.LShY = 12 + 17 * c; p.LElb = 92; p.RShP = 38; p.RShR = 24; p.RShY = 12 + 17 * c; p.RElb = 92;
                p.LOpen = 1; p.ROpen = 1; p.HeadP = 4 - laugh * 5; p.Bob += laugh * 0.004f;
                break;
            default: // pointing down at him, other hand on the belly, laughing
                p.RShP = 55; p.RShR = 6; p.RShY = 8; p.RElb = 12; p.ROpen = 0.25f;
                p.LShP = 25.5f; p.LShR = 14; p.LShY = 36; p.LElb = 83; p.LOpen = 0.8f; p.LWrist = -3.5f;   // the hand on the belly, not in it (PEN_FIX=point)
                p.HeadP = 14 - laugh * 8; p.Bend = 6 + laugh * 6; p.Twist = 10; p.Bob += laugh * 0.006f;
                break;
        }
        return p;
    }

    /// <summary>Arms folded across the chest, as people really stand with them: the upper arms brought forward so
    /// the forearms pass in front of the chest (not through it), stacked near level across the lower chest - the left
    /// one underneath, its hand tucked in under the right upper arm just above the elbow; the right one over it,
    /// its hand round the outside of the left upper arm. Angles solved against those contacts on the body's solid
    /// shapes (Gallery FOLD_SOLVE), then moved the least that keeps every part out of the others on the skinned mesh
    /// past what cloth and flesh give (PEN_FIX=folded, Design/PenCheck); the old pose crossed the forearms in an X out in front with open hands sticking
    /// out past the sides.</summary>
    public static Pose ArmsCrossed(float time)
    {
        var p = Relaxed(time);
        p.LShP = 74.6f; p.LShR = 57.4f; p.LShY = 71.7f; p.LElb = 82.3f; p.RShP = 96.1f; p.RShR = 88.1f; p.RShY = 40.8f; p.RElb = 85.5f;
        p.LOpen = 0.68f; p.ROpen = 0.25f; p.LWrist = 19.5f; p.RWrist = 5.5f;   // then refined on the skinned mesh (PEN_FIX=folded)
        p.LHipR = 10; p.RHipR = 10; p.HeadP = -6; p.LeanF = -3;
        return p;
    }

    public static Pose Point(float time)
    {
        var p = Relaxed(time);
        p.RShP = 92; p.RShR = 4; p.RElb = 2; p.Twist = 20; p.ROpen = 0.3f; p.HeadP = -6; p.LShR = 15; p.LElb = 70; p.LShP = 10;
        p.LHipR = 8; p.RHipR = 8;
        return p;
    }

    public static Pose Victory(float time)
    {
        var p = Relaxed(time);
        p.RShP = 172; p.RShR = 8; p.RElb = 20 + 15 * MathF.Sin(time * 8); p.LShP = 10; p.LShR = 18; p.LElb = 60; p.HeadP = -14;
        p.LHipR = 8; p.RHipR = 8;
        return p;
    }

    public static Pose Scared(float time)
    {
        Pose p = default;
        p.Bob = -0.45f + MathF.Sin(time * 20) * 0.006f; p.LeanF = 28; p.HeadP = 30;
        p.LHipP = 85; p.RHipP = 80; p.LKnee = 110; p.RKnee = 105; p.LHipR = 10; p.RHipR = 10;
        p.LShP = 140; p.LShR = 5; p.LShY = 30; p.LElb = 130; p.RShP = 140; p.RShR = 5; p.RShY = 30; p.RElb = 130; p.LOpen = 1; p.ROpen = 1;
        return p;
    }

    public static Pose Hunched(float time)
    {
        var p = Guard(time, 0);
        p.LeanF = 38; p.Bend = 18; p.HeadP = 10; p.Bob = -0.14f;
        p.LShP = 40; p.LShR = -10; p.LElb = 80; p.RShP = 45; p.RShR = -10; p.RElb = 85;
        p.LKnee = 40; p.RKnee = 34;
        return p;
    }

    public static Pose Falling(float time)
    {
        Pose p = default;
        p.LeanF = -30 + MathF.Sin(time * 7) * 25; p.LeanS = MathF.Sin(time * 5) * 20;
        p.LOpen = 1; p.ROpen = 1;
        p.LShP = 150 + MathF.Sin(time * 14) * 25; p.LShR = 70; p.RShP = 140 + MathF.Sin(time * 13) * 25; p.RShR = 70;
        p.LHipP = 40 + MathF.Sin(time * 16) * 30; p.RHipP = 30 - MathF.Sin(time * 16) * 30; p.LKnee = 60; p.RKnee = 50;
        return p;
    }

    public static Pose MasterIdle(float time)
    {
        var p = Relaxed(time);
        p.LShR = 14; p.RShR = 14; p.LElb = 20; p.RElb = 22; p.LShP = 8; p.RShP = 8; p.LOpen = 0.25f; p.ROpen = 0.25f;
        p.LHipR = 9; p.RHipR = 9; p.LeanF = 4; p.HeadP = 8; p.Bob = -0.02f;
        return p;
    }

    // ------------------------------------------------------------------ attacks
    /// <summary>Returns the pose for an attack at time t since it began.</summary>
    public static Pose Attack(AttackDef a, float t, float time, float walkPhase, bool holdingRight = false)
    {
        if (Clips.Moves.TryGetValue(a.Kind, out var m) && Clips.Get(m.Clip) is { } clip)
        {
            var p = WithClip(default, clip, Clips.AttackClipTime(a, m, t), 1, Part.All, !m.RootMotion);
            // fists: the captures' hands drift open (the rear hand of the cross was a claw by the chin); a fighter
            // throwing punches and kicks keeps both hands closed (moves with no striking limb - the throw - keep theirs)
            if (m.Limb is not Limb.Auto) { p.LOpen = MathF.Min(p.LOpen, 0.08f); if (!holdingRight) p.ROpen = MathF.Min(p.ROpen, 0.08f); }
            // the other hand stays home: in the captures the non-punching arm drops (the uppercut's rear hand hung by
            // the hip, open); a boxer keeps it up by the chin. It is drawn most of the way back to the guard's arm
            // (held relative to the chest, so it follows the trunk's turn into the blow). A right hand holding a stick
            // is left to its own pose (the grip and the stick's clearance from the body are solved for it).
            if (m.Limb is Limb.LFist or Limb.RFist or Limb.LElbow or Limb.RElbow && ClipGuard(0, 0) is { C: { } gc }
                && !(holdingRight && m.Limb is Limb.LFist or Limb.LElbow))
            {
                var other = m.Limb is Limb.LFist or Limb.LElbow ? Part.RArm : Part.LArm;
                p = WithClipPose(p, gc, Vector3.Zero, new Vector2(p.LOpen, p.ROpen), 0.7f, other, false);
            }
            // punches: the captured punches stand in a wide, deep straddle (ankles 0.69 m apart, hips 13 cm down)
            // that the guard does not - the legs jumped apart with every blow. A punch is thrown off the guard's
            // own base: the legs mostly keep the guard's stance, while the hips, trunk and arms (the drive and
            // rotation of the blow) come from the capture; a third of the captured knee and weight shift is kept.
            if (m.Limb is Limb.LFist or Limb.RFist or Limb.LElbow or Limb.RElbow && !m.RootMotion && GuardLegPose() is var (gp, gr))
                p = WithClipPose(p, gp, gr, new Vector2(p.LOpen, p.ROpen), 0.65f, Part.Legs, false);
            // kicks end with the foot coming back (the capture's step-through is cut off): through the recovery the
            // legs and hips settle back into the guard's stance, so the kicking foot is set down where the guard
            // stands rather than left raised and snapped down when the next movement starts
            else if (m.Limb is Limb.LFoot or Limb.RFoot && !m.RootMotion && t > a.Startup + a.Active && GuardLegPose() is var (kp, kr))
            {
                float k = U.Clamp01((t - a.Startup - a.Active) / MathF.Max(0.01f, a.Recovery));
                p = WithClipPose(p, kp, kr, new Vector2(p.LOpen, p.ROpen), k * k * (3 - 2 * k), Part.Legs | Part.Pelvis, true);
            }
            // the flying kick: the captured actor flung both arms wide in the air and landed with the kicking leg still
            // up. A fighter keeps his hands up in the guard through the jump (they swing a little with the take-off and
            // the kick), and once both feet are down settles straight back into his stance.
            if (a.Kind == AtkKind.JumpKick)
            {
                if (ClipGuard(0, 0) is { C: { } jg })
                    p = WithClipPose(p, jg, Vector3.Zero, new Vector2(p.LOpen, p.ROpen), 0.8f, Part.LArm | Part.RArm, false);
                float land = a.Startup + a.Active + a.Recovery * 0.22f;
                if (t > land && GuardLegPose() is var (jp, jr))
                {
                    float k = U.Clamp01((t - land) / MathF.Max(0.01f, a.Startup + a.Active + a.Recovery - land));
                    p = WithClipPose(p, jp, jr, new Vector2(p.LOpen, p.ROpen), k * k * (3 - 2 * k), Part.Legs | Part.Pelvis, true);
                }
            }
            return p;
        }
        var g = Guard(time, 0);
        if (a.Kind is AtkKind.EStick or AtkKind.WeaponSwing or AtkKind.WeaponSmash) return Swing(a, t, g);
        var (w, s) = Keys(a.Kind, g);
        if (t < a.Startup)
            return Pose.Lerp(g, w, U.EaseOut(t / a.Startup));
        if (t < a.Startup + a.Active)
        {
            float k = (t - a.Startup) / a.Active;
            if (a.Kind == AtkKind.SpinKick) { s.Yaw = 50 * MathF.Sin(k * MathF.PI); return Pose.Lerp(w, s, MathF.Min(1, k * 3)); }
            if (a.Kind == AtkKind.VRush) return Locomote(s, walkPhase, 1.6f, true);
            return Pose.Lerp(w, s, U.EaseOut(MathF.Min(1, k * 2.2f)));
        }
        float r = (t - a.Startup - a.Active) / a.Recovery;
        if (a.Kind == AtkKind.SpinKick) s.Yaw = 0;
        if (a.Kind == AtkKind.MasterGrab) return Pose.Lerp(s, g, U.EaseInOut(MathF.Max(0, r * 1.6f - 0.6f)));
        return Pose.Lerp(s, g, U.EaseInOut(r));
    }

    /// <summary>
    /// A swung stick or pipe as a kinetic chain (the striking skills' proximal-to-distal sequence): every segment
    /// starts forward as the one before it is moving fastest - legs, hips and trunk first, then the shoulder, then the
    /// elbow straightens, and last the wrist snaps from cocked (radial) to ulnar - so the stick's tip is fastest at the
    /// moment it lands. The downswing accelerates into contact (u^2), the follow-through decelerates past it, the stick
    /// carrying on down and across the body before the recovery.
    /// </summary>
    /// <summary>Scales the swing's stroke durations (tuned so the striking point lands at ~20 m/s).</summary>
    public static float SwingWindow = 1.6f;
    /// <summary>When each segment (trunk, shoulder, elbow, wrist) starts forward, as a fraction of the wind-up.</summary>
    public static float[] SwingStart = { 0.35f, 0.45f, 0.53f, 0.60f };
    public static float ContactLead = Environment.GetEnvironmentVariable("SWING_LEAD") is { } sl ? float.Parse(sl, System.Globalization.CultureInfo.InvariantCulture) : 0.03f;

    static (Pose g, Pose w, Pose o, Pose c, Pose f) SwingKeys(AttackDef a, Pose g)
    {
        // the swing starts from where a man holds a stick ready: raised beside his head (Enemy.StickReady)
        (g.RShP, g.RShR, g.RShY, g.RElb) = Enemy.StickReady; g.RWrist = 10; g.ROpen = 0;
        Pose w = g, c = g, f = g;
        switch (a.Kind)
        {
            case AtkKind.EStick:     // one-handed overhand: lifted back over the shoulder, brought down onto head and shoulder
                w.RShP = 150; w.RShR = 25; w.RShY = -15; w.RElb = 118; w.RWrist = 20; w.Twist = -26; w.LeanF = -6; w.LeanS = 3;
                w.LShP = 62; w.LElb = 88; w.RHipP = 22; w.RKnee = 28; w.LKnee = 12; w.HeadP = -2;
                // at contact the arm is angled down and the wrist fully snapped (ulnar): in a hammer grip that is what
                // brings the stick level onto a head or a shoulder
                // the weight goes onto the front foot and the trunk turns into the blow; he stays upright enough to
                // see what he hits (a deep bow - 26 degrees of lean, 16 of spine bend, head down - read as a stumble)
                c.RShP = 55; c.RShR = 6; c.RShY = 10; c.RElb = 12; c.RWrist = -33; c.Twist = 26; c.LeanF = 9; c.Bend = 5;
                c.LShP = 42; c.LElb = 98; c.LKnee = 30; c.LHipP = 30; c.RKnee = 14; c.Bob = -0.05f;
                // follow-through: the arm carries on down and across his own body to the left hip; the free hand
                // stays in at the chest (it used to hang to the knee)
                f.RShP = 10; f.RShR = 4; f.RShY = 38; f.RElb = 4; f.RWrist = -34; f.Twist = 40; f.LeanF = 13; f.Bend = 7;
                f.LShP = 38; f.LElb = 100; f.LKnee = 32; f.LHipP = 28; f.Bob = -0.06f; f.HeadP = 3;
                break;
            case AtkKind.WeaponSwing: // a flat forehand swing across at head / chest height
                w.RShP = 85; w.RShR = 78; w.RShY = -35; w.RElb = 72; w.RWrist = 20; w.Twist = -55; w.LeanS = 4; w.RKnee = 22; w.LShP = 60; w.LElb = 85;
                c.RShP = 88; c.RShR = 10; c.RShY = 25; c.RElb = 26; c.RWrist = -28; c.Twist = 44; c.LeanF = 10; c.LShP = 35; c.LElb = 80; c.LKnee = 22;
                f.RShP = 76; f.RShR = -14; f.RShY = 55; f.RElb = 14; f.RWrist = -30; f.Twist = 58; f.LeanF = 13; f.LShP = 22; f.LKnee = 26;
                break;
            default:                 // WeaponSmash: the big overhead blow, everything into it
                w.RShP = 158; w.RShR = 10; w.RElb = 112; w.RWrist = 18; w.LShP = 140; w.LElb = 75; w.LeanF = -12; w.Twist = -12; w.RKnee = 24;
                c.RShP = 52; c.RShR = 2; c.RElb = 12; c.RWrist = -33; c.LShP = 45; c.LElb = 30; c.LeanF = 14; c.Bend = 5; c.Bob = -0.08f; c.LKnee = 38; c.LHipP = 32;
                f.RShP = 0; f.RElb = 3; f.RWrist = -34; f.LShP = 32; f.LElb = 85; f.LeanF = 18; f.Bend = 8; f.Bob = -0.09f; f.LKnee = 38; f.LHipP = 30; f.HeadP = 4;
                break;
        }
        var o = Pose.Lerp(w, c, 0.5f);
        ArmKeys(a.Kind, ref g, ref w, ref o, ref c, ref f);
        return (g, w, o, c, f);
    }

    /// <summary>A swing key's trunk / legs / left arm (for the arm solver: Design/StickIK).</summary>
    public static Pose StickKey(AttackDef a, string name)
    {
        var k = SwingKeys(a, Guard(0));
        return name switch { "ready" => k.g, "chamber" => k.w, "overtop" => k.o, "contact" => k.c, _ => k.f };
    }

    /// <summary>The stick arm at each key (shoulder pitch, abduction, rotation, elbow, wrist, forearm), solved by
    /// Design/StickIK for where the hand is and which way the stick points: ready (beside the head, stick up and
    /// back), chamber (cocked behind the head), over the top (hand leading forward, stick still up), contact, follow
    /// through.</summary>
    public static readonly Dictionary<AtkKind, float[][]> StickArm = new()
    {
        [AtkKind.EStick] = new[] {
            new[] { 11f, 10f, 8f, 134f, 5f, -24f },     // ready: hand in front of the shoulder, stick up and back
            new[] { 60f, -10f, -23f, 145f, -21f, -80f },  // chamber: hand by the ear, stick back over the shoulder
            new[] { 122f, 2f, -38f, 82f, -27f, -64f },    // over the top: the hand high over his head, the stick still back (it lags)
            new[] { 91f, -1f, -2f, 19f, -35f, -80f },     // contact: arm out at shoulder height, stick near level onto the head
            new[] { 74f, 62f, 18f, 0f, -35f, -6f } },     // follow-through: down and across his own body to the left
        // the flat forehand swing, found by a search over the arm's whole range (the local solver stuck at 17-28
        // degrees off): the pipe trailing level behind and then beside the right shoulder, level across onto the
        // head, wrapping round to the left; the forearm rolls from palm-down to palm-up through the swing, as in a
        // forehand. (It used to stand the pipe straight up as the blow began and land it as a rising diagonal.)
        [AtkKind.WeaponSwing] = new[] {
            new[] { 11f, 8f, 4f, 137f, 4f, -31f },
            new[] { 60f, -10f, -20f, 70f, 5f, -80f },     // wind-up: hand beside the right shoulder, pipe back, 20 degrees up
            new[] { 90f, -10f, -40f, 20f, -35f, -80f },   // mid-swing: arm coming round, pipe trailing level to the right
            new[] { 75f, 50f, -40f, 0f, -35f, 40f },      // contact: arm out in front, pipe level across to the left
            new[] { 45f, 50f, 0f, 95f, -35f, 80f } },     // follow-through: wrapped round to the left, pipe level behind
        [AtkKind.WeaponSmash] = new[] {
            new[] { 11f, 10f, 8f, 134f, 5f, -24f },
            new[] { 115f, -2f, 6f, 107f, -18f, -13f },
            new[] { 123f, 1f, 9f, 81f, -33f, -12f },
            new[] { 89f, -5f, 40f, 22f, -35f, -80f },
            new[] { 107f, 70f, 35f, 2f, -35f, 7f } },
    };

    static void ArmKeys(AtkKind kind, ref Pose g, ref Pose w, ref Pose o, ref Pose c, ref Pose f)
    {
        if (!StickArm.TryGetValue(kind, out var k)) return;
        static void Set(ref Pose p, float[] x) { p.RShP = x[0]; p.RShR = x[1]; p.RShY = x[2]; p.RElb = x[3]; p.RWrist = x[4]; p.RPron = x[5]; }
        Set(ref g, k[0]); Set(ref w, k[1]); Set(ref o, k[2]); Set(ref c, k[3]); Set(ref f, k[4]);
        if (kind is AtkKind.EStick or AtkKind.WeaponSmash)
        {   // follow-through: the arm carries on the way it was going through the target - down and on (pitch, elbow
            // and wrist continue their motion into the blow) - while the sweep across his own body to the left and
            // the forearm's turn come from the solved follow-through key, so the stick ends low by his left side,
            // clear of the man he hit. (The carry alone left the stick level, pointing on past the man's hip; the
            // solved key alone lifted the stick again just after contact.)
            // (the smash carries less far down: from overhead, further would drive the stick into the floor)
            float carry = kind == AtkKind.WeaponSmash ? 0.22f : 0.45f;
            f.RShP = c.RShP + (c.RShP - o.RShP) * carry; f.RElb = MathF.Max(0, c.RElb + (c.RElb - o.RElb) * 0.3f);
            f.RWrist = MathF.Max(-35, c.RWrist + (c.RWrist - o.RWrist) * 0.2f);
            f.RPron = c.RPron + (f.RPron - c.RPron) * 0.5f;     // half the turn: a fast turn just after contact lifted the stick
        }
    }

    static Pose Swing(AttackDef a, float t, Pose g0)
    {
        var (g, w, o, c, f) = SwingKeys(a, g0);
        float S = a.Startup, A = a.Active, R = a.Recovery;
        float hit = S + 0.4f * A, end = S + A + R, follow = S + A + 0.55f * R;
        // the keyed contact pose is reached a moment after the blow lands: the stick meets the target while it is
        // still at full speed (the collision stops it on the surface), not as it eases into the key
        float contact = hit + ContactLead;
        // every segment reaches the contact pose at the moment of contact. The inner ones start forward first and
        // arrive already slowing (their energy passed outward); the outer ones start later and arrive still speeding
        // up - the wrist fastest at contact: the kinetic chain. After contact everything carries on (decelerating)
        // into the follow-through, then back to guard.
        float Seg(float start, float arrive)
        {
            float d = start * S;
            if (t < d) return -1 + U.EaseInOut(U.Clamp01(t / MathF.Max(1e-3f, d)));          // winding up (later segments wind on)
            if (t < contact)
            {
                float u = (t - d) / (contact - d);
                float slow = 1 - (1 - u) * (1 - u), fast = u * u;                              // arrive slowing / arrive speeding
                return (1 - arrive) * U.EaseInOut(u) * 0 + (1 - arrive) * slow + arrive * fast;
            }
            // through the target: no braking at contact - the segment carries its arrival speed on into the
            // follow-through and only then slows (cubic Hermite from that speed to rest over ~0.16 s)
            float tf = MathF.Min(0.16f, follow - contact);
            if (t < contact + tf)
            {
                float tau = (t - contact) / tf;
                float v0 = arrive * 2 / MathF.Max(1e-3f, contact - d);     // its speed (keys per second) arriving
                float m0 = MathF.Min(2.9f, v0 * tf);
                float h = (tau * tau * tau - 2 * tau * tau + tau) * m0 + (-2 * tau * tau * tau + 3 * tau * tau);
                return 1 + h;
            }
            // then straight back to the ready position, eased - no dead hold at the bottom of the follow-through
            // (it used to freeze there, bent over, for ~0.16 s before starting back)
            float back0 = contact + tf;
            return 2 + U.EaseInOut(U.Clamp01((t - back0) / MathF.Max(1e-3f, end - back0)));
        }
        Pose At(float k) => k < 0 ? Pose.Lerp(g, w, k + 1) : k < 1 ? Strike(k) : k < 2 ? Pose.Lerp(c, f, k - 1) : Pose.Lerp(f, g, k - 2);
        // chamber -> over the top -> contact as one smooth curve (Catmull-Rom through the keys) for the arm
        Pose Strike(float k)
        {
            var r = Pose.Lerp(w, c, k);
            float u = k < 0.5f ? k * 2 : k * 2 - 1;
            float CR(float p0, float p1, float p2, float p3) => 0.5f * (2 * p1 + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u * u + (-p0 + 3 * p1 - 3 * p2 + p3) * u * u * u);
            float Arm(Func<Pose, float> fx) => k < 0.5f ? CR(fx(g), fx(w), fx(o), fx(c)) : CR(fx(w), fx(o), fx(c), fx(f));
            r.RShP = Arm(q => q.RShP); r.RShR = Arm(q => q.RShR); r.RShY = Arm(q => q.RShY); r.RElb = Arm(q => q.RElb);
            r.RWrist = Arm(q => q.RWrist); r.RPron = Arm(q => q.RPron);
            return r;
        }
        var body = At(Seg(SwingStart[0], 0.05f)); var sh = At(Seg(SwingStart[1], 0.35f)); var el = At(Seg(SwingStart[2], 0.7f)); var wr = At(Seg(SwingStart[3], 1f));
        var r = body;
        r.RShP = sh.RShP; r.RShR = sh.RShR; r.RShY = sh.RShY;
        r.RElb = el.RElb;
        r.RWrist = wr.RWrist; r.RPron = wr.RPron;
        return r;
    }

    static (Pose w, Pose s) Keys(AtkKind k, Pose g)
    {
        Pose w = g, s = g;
        switch (k)
        {
            case AtkKind.Jab:
            case AtkKind.EQuick:
                w.LShP = 55; w.LElb = 125; w.Twist = -8;
                s.LShP = 92; s.LShR = 4; s.LShY = 8; s.LElb = 4; s.Twist = -32; s.LeanF = 10;
                break;
            case AtkKind.Cross:
                w.Twist = -22; w.RShP = 40; w.RElb = 132;
                s.RShP = 92; s.RShR = 0; s.RShY = 8; s.RElb = 4; s.Twist = 36; s.LeanF = 12; s.RHipP = -18; s.RKnee = 25; s.LShP = 70; s.LElb = 125;
                break;
            case AtkKind.EPunch:
                w.Twist = -40; w.RShP = -20; w.RShR = 25; w.RElb = 95; w.LeanF = -4;
                s.RShP = 92; s.RShR = 0; s.RShY = 8; s.RElb = 4; s.Twist = 36; s.LeanF = 14; s.RHipP = -18; s.RKnee = 25;
                break;
            case AtkKind.Hook:
            case AtkKind.MasterHook:
                w.LShP = 72; w.LShR = 62; w.LShY = 0; w.LElb = 92; w.Twist = -46; w.LeanS = 6;
                s.LShP = 86; s.LShR = 24; s.LShY = 30; s.LElb = 82; s.Twist = 42; s.LeanS = -6; s.LeanF = 10;
                break;
            case AtkKind.Uppercut:
                w.Bob = -0.22f; w.RShP = 8; w.RElb = 105; w.Twist = -26; w.LeanF = 20; w.LKnee = 50; w.RKnee = 48; w.LHipP = 40;
                s.RShP = 168; s.RShR = 4; s.RElb = 35; s.Twist = 22; s.LeanF = -12; s.Bob = 0.06f; s.LKnee = 6; s.RKnee = 10; s.LHipP = 8; s.RHipP = -10;
                break;
            case AtkKind.FrontKick:
            case AtkKind.EKick:
            case AtkKind.JumpKick:
                w.RHipP = 82; w.RKnee = 115; w.LeanF = -8; w.LKnee = 16; w.LHipP = -4;
                s.RHipP = 98; s.RKnee = 0; s.LeanF = -20; s.LKnee = 8; s.LHipP = -10; s.Twist = 4;
                break;
            case AtkKind.SpinKick:
                w.Twist = -25; w.Bob = -0.12f; w.LKnee = 35;
                s.RHipR = 78; s.RHipP = 12; s.RKnee = 0; s.LeanS = 24; s.LShR = 65; s.RShR = 65; s.LElb = 40; s.RElb = 40; s.LShP = 30; s.RShP = 30; s.Twist = 0; s.LHipP = 0; s.LKnee = 10;
                break;
            case AtkKind.SideKick:      // (fallback, no clips) the lead leg out to the side of a side-on trunk
                w.LHipP = 70; w.LKnee = 110; w.Twist = 40; w.RKnee = 18;
                s.LHipP = 60; s.LHipR = 35; s.LKnee = 0; s.Twist = 70; s.LeanS = -18; s.RKnee = 10;
                break;
            case AtkKind.Stomp:
                w.RHipP = 72; w.RKnee = 95; w.Bob = 0.03f; w.LeanF = 14;
                s.RHipP = 32; s.RKnee = 22; s.Bob = -0.12f; s.LeanF = 26; s.HeadP = 32; s.LKnee = 35;
                break;
            case AtkKind.EStick:
                // overhand lathi blow: from the ready position the stick is lifted back over the shoulder, then brought
                // down and forward with the arm straightening and the trunk bending into it
                w.RShP = 90; w.RShR = 10; w.RShY = -10; w.RElb = 100; w.Twist = -18; w.LeanF = -4; w.LShP = 55; w.LElb = 95;
                s.RShP = 62; s.RShR = 4; s.RShY = 0; s.RElb = 8; s.Twist = 22; s.LeanF = 14; s.Bend = 10; s.LShP = 30; s.LElb = 80; s.RKnee = 25;
                break;
            case AtkKind.WeaponSwing:
                w.RShP = 82; w.RShR = 82; w.RShY = 0; w.RElb = 40; w.Twist = -52; w.LeanS = 4;
                s.RShP = 86; s.RShR = -18; s.RShY = 20; s.RElb = 10; s.Twist = 55; s.LeanF = 12; s.LeanS = -6;
                break;
            case AtkKind.WeaponSmash:
                w.RShP = 176; w.RShR = 6; w.RElb = 50; w.LShP = 150; w.LElb = 60; w.LShR = -12; w.LeanF = -12; w.Twist = 0;
                s.RShP = 58; s.RShR = 0; s.RElb = 5; s.LShP = 50; s.LElb = 25; s.LeanF = 26; s.Bob = -0.13f; s.Twist = 4; s.LKnee = 40;
                break;
            case AtkKind.Throw:
                w.RShP = 162; w.RShR = 30; w.RElb = 85; w.Twist = -36; w.LeanF = -8; w.LShP = 70; w.LElb = 20;
                s.RShP = 62; s.RShR = 6; s.RElb = 5; s.Twist = 32; s.LeanF = 16;
                break;
            case AtkKind.EHeavy:
            case AtkKind.VHaymaker:
                w.RShP = 150; w.RShR = 72; w.RElb = 95; w.Twist = -56; w.LeanF = -10; w.LShP = 60;
                s.RShP = 82; s.RShR = 8; s.RElb = 18; s.Twist = 52; s.LeanF = 16; s.RHipP = -18; s.RKnee = 25;
                break;
            case AtkKind.VRush:
                w.LeanF = 28; w.Bob = -0.16f; w.LShP = 72; w.LElb = 45; w.RShP = 25; w.RElb = 90; w.Twist = -30; w.LKnee = 45; w.RKnee = 40;
                s = w; s.LeanF = 30;
                break;
            case AtkKind.Shove:
                w.LShP = 60; w.LElb = 95; w.RShP = 60; w.RElb = 95; w.LShR = 5; w.RShR = 5; w.Twist = 0; w.LeanF = 0;
                s.LShP = 88; s.LElb = 0; s.RShP = 88; s.RElb = 0; s.LShR = 8; s.RShR = 8; s.LeanF = 18; s.Twist = 0; s.LOpen = 1; s.ROpen = 1; w.LOpen = 1; w.ROpen = 1;
                break;
            case AtkKind.MasterBody:
                w.RShP = 10; w.RShR = 20; w.RElb = 100; w.Twist = -40; w.LeanF = 5;
                s.RShP = 70; s.RShR = 0; s.RElb = 28; s.Twist = 40; s.LeanF = 22; s.Bob = -0.12f;
                break;
            case AtkKind.MasterGrab:
                w.LShP = 80; w.LElb = 25; w.LShY = 20; w.RShP = 80; w.RElb = 25; w.RShY = 20; w.LOpen = 1; w.ROpen = 1; w.LeanF = 18; w.Twist = 0;
                s.LShP = 150; s.LElb = 40; s.RShP = 160; s.RElb = 30; s.LOpen = 0.3f; s.ROpen = 0.3f; s.Twist = 70; s.LeanF = -8; s.LeanS = -10;
                break;
            case AtkKind.MasterSmash:
                w.LShP = 176; w.LShR = -18; w.LElb = 30; w.RShP = 176; w.RShR = -18; w.RElb = 30; w.LeanF = -15;
                s.LShP = 55; s.LShR = -12; s.LElb = 8; s.RShP = 55; s.RShR = -12; s.RElb = 8; s.LeanF = 32; s.Bob = -0.15f;
                break;
        }
        return (w, s);
    }
}
