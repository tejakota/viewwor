using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>
/// Joint angles (degrees) for the procedural humanoid rig.
/// Shoulder/hip pitch: 0 = hanging down, +90 = pointing forward. Roll: + = outward. Shoulder yaw: + = across the body.
/// LeanF: + = lean forward (+90 face down), -90 = lying on the back. Open: 0 = clenched fist, 1 = open hand.
/// </summary>
/// <summary>Solved leg rotations (local, per joint) for planted feet, and how much of each leg they drive.</summary>
public sealed class LegIK
{
    public Quaternion LThigh = Quaternion.Identity, LShin = Quaternion.Identity, LFoot = Quaternion.Identity;
    public Quaternion RThigh = Quaternion.Identity, RShin = Quaternion.Identity, RFoot = Quaternion.Identity;
    public float LW, RW;
    /// <summary>Arms (a landed blow held on the skin, see StrikeReach): upper arm and forearm, and their weights.</summary>
    public Quaternion LUp = Quaternion.Identity, LFore = Quaternion.Identity, RUp = Quaternion.Identity, RFore = Quaternion.Identity;
    public float LAW, RAW;
}

public struct Pose
{
    public float Bob, Lift, LeanF, LeanS, Yaw, Twist, Bend, HeadP, HeadY, HeadR;
    public float LShP, LShR, LShY, LElb, RShP, RShR, RShY, RElb;
    public float LHipP, LHipR, LKnee, RHipP, RHipR, RKnee;
    public float LOpen, ROpen;
    /// <summary>Wrist deviation (degrees): + = toward the thumb (radial - a held stick's tip cocked back / up),
    /// - = toward the little finger (ulnar - the stick snapped forward / down). Range about +20 / -35.</summary>
    public float LWrist, RWrist;
    /// <summary>Forearm rotation of a hand holding a stick (degrees, + = pronation: palm turned down / the thumb
    /// side turned in). Range about -80 (supinated) / +80 (pronated).</summary>
    public float RPron;
    /// <summary>Feet planted on the floor (null = none): leg rotations solved so a standing foot stays where it was
    /// put while the body moves over it, blended in by weight per leg.</summary>
    public LegIK IK;
    /// <summary>Motion-captured joint rotations (null = fully procedural) and the clip's horizontal hip offset.</summary>
    public ClipPose C;
    /// <summary>Floor contact: 0 = the body rests on the floor (its lowest point - a heel, a toe, a knee, the hips,
    /// a hand - is placed on it: no sinking, no floating), 1 = airborne (only kept from going through the floor),
    /// 2 = left alone.</summary>
    public byte Ground;
    public float RootX, RootZ;
    /// <summary>1 = a standing body: LeanF / LeanS bend the trunk at the hips (the legs keep their own angle under
    /// it, as in a real forward lean) instead of tipping the whole body, legs and all, like a plank. 0 = the lean
    /// turns the whole body (falls, lying down, getting up).</summary>
    public float Upright;
    /// <summary>Ankle-strategy balance: the whole body turned about the ankles (degrees, + forward / + toward its
    /// right) so the centre of mass stays over the feet; the feet stay flat. Pivot (SwayX, SwayZ) in body space.</summary>
    public float SwayP, SwayR, SwayX, SwayZ;

    // ---- pose arithmetic for inertialization (motion fields only)
    public static Pose Diff(in Pose a, in Pose b)
    {
        Pose r = default;
        r.Bob = a.Bob - b.Bob;
        r.Lift = a.Lift - b.Lift;
        r.LeanF = a.LeanF - b.LeanF;
        r.LeanS = a.LeanS - b.LeanS;
        r.Yaw = a.Yaw - b.Yaw;
        r.Twist = a.Twist - b.Twist;
        r.Bend = a.Bend - b.Bend;
        r.HeadP = a.HeadP - b.HeadP;
        r.HeadY = a.HeadY - b.HeadY;
        r.HeadR = a.HeadR - b.HeadR;
        r.LShP = a.LShP - b.LShP;
        r.LShR = a.LShR - b.LShR;
        r.LShY = a.LShY - b.LShY;
        r.LElb = a.LElb - b.LElb;
        r.RShP = a.RShP - b.RShP;
        r.RShR = a.RShR - b.RShR;
        r.RShY = a.RShY - b.RShY;
        r.RElb = a.RElb - b.RElb;
        r.LHipP = a.LHipP - b.LHipP;
        r.LHipR = a.LHipR - b.LHipR;
        r.LKnee = a.LKnee - b.LKnee;
        r.RHipP = a.RHipP - b.RHipP;
        r.RHipR = a.RHipR - b.RHipR;
        r.RKnee = a.RKnee - b.RKnee;
        r.LOpen = a.LOpen - b.LOpen;
        r.ROpen = a.ROpen - b.ROpen;
        r.LWrist = a.LWrist - b.LWrist;
        r.RWrist = a.RWrist - b.RWrist;
        r.RPron = a.RPron - b.RPron;
        r.RootX = a.RootX - b.RootX;
        r.RootZ = a.RootZ - b.RootZ;
        return r;
    }
    /// <summary>Only the fields whose magnitude is above t (the rest zero).</summary>
    public static Pose Over(Pose a, float t)
    {
        object o = a;
        foreach (var f in typeof(Pose).GetFields())
            if (f.FieldType == typeof(float)) { float v = (float)f.GetValue(o)!; if (MathF.Abs(v) <= t) f.SetValue(o, 0f); }
        return (Pose)o;
    }
    /// <summary>Every motion field limited to +-m (a velocity carried into a blend can never exceed what a body does).</summary>
    public static Pose ClampAbs(Pose a, float m)
    {
        object o = a;
        foreach (var f in typeof(Pose).GetFields())
            if (f.FieldType == typeof(float)) f.SetValue(o, Math.Clamp((float)f.GetValue(o)!, -m, m));
        return (Pose)o;
    }
    public static Pose Scaled(in Pose a, float k)
    {
        Pose r = default;
        r.Bob = a.Bob * k;
        r.Lift = a.Lift * k;
        r.LeanF = a.LeanF * k;
        r.LeanS = a.LeanS * k;
        r.Yaw = a.Yaw * k;
        r.Twist = a.Twist * k;
        r.Bend = a.Bend * k;
        r.HeadP = a.HeadP * k;
        r.HeadY = a.HeadY * k;
        r.HeadR = a.HeadR * k;
        r.LShP = a.LShP * k;
        r.LShR = a.LShR * k;
        r.LShY = a.LShY * k;
        r.LElb = a.LElb * k;
        r.RShP = a.RShP * k;
        r.RShR = a.RShR * k;
        r.RShY = a.RShY * k;
        r.RElb = a.RElb * k;
        r.LHipP = a.LHipP * k;
        r.LHipR = a.LHipR * k;
        r.LKnee = a.LKnee * k;
        r.RHipP = a.RHipP * k;
        r.RHipR = a.RHipR * k;
        r.RKnee = a.RKnee * k;
        r.LOpen = a.LOpen * k;
        r.ROpen = a.ROpen * k;
        r.LWrist = a.LWrist * k;
        r.RWrist = a.RWrist * k;
        r.RPron = a.RPron * k;
        r.RootX = a.RootX * k;
        r.RootZ = a.RootZ * k;
        return r;
    }
    public static Pose Plus(in Pose a, in Pose o)
    {
        var r = a;
        r.Bob += o.Bob;
        r.Lift += o.Lift;
        r.LeanF += o.LeanF;
        r.LeanS += o.LeanS;
        r.Yaw += o.Yaw;
        r.Twist += o.Twist;
        r.Bend += o.Bend;
        r.HeadP += o.HeadP;
        r.HeadY += o.HeadY;
        r.HeadR += o.HeadR;
        r.LShP += o.LShP;
        r.LShR += o.LShR;
        r.LShY += o.LShY;
        r.LElb += o.LElb;
        r.RShP += o.RShP;
        r.RShR += o.RShR;
        r.RShY += o.RShY;
        r.RElb += o.RElb;
        r.LHipP += o.LHipP;
        r.LHipR += o.LHipR;
        r.LKnee += o.LKnee;
        r.RHipP += o.RHipP;
        r.RHipR += o.RHipR;
        r.RKnee += o.RKnee;
        r.LOpen += o.LOpen;
        r.ROpen += o.ROpen;
        r.LWrist += o.LWrist;
        r.RWrist += o.RWrist;
        r.RPron += o.RPron;
        r.RootX += o.RootX;
        r.RootZ += o.RootZ;
        return r;
    }
    /// <summary>Critically damped decay of an offset pose (and its velocity) toward zero.</summary>
    public static void Decay(ref Pose x, ref Pose v, float w, float dt)
    {
        float k = w * w, c = 2 * w;
        v.Bob += (-k * x.Bob - c * v.Bob) * dt; x.Bob += v.Bob * dt;
        v.Lift += (-k * x.Lift - c * v.Lift) * dt; x.Lift += v.Lift * dt;
        v.LeanF += (-k * x.LeanF - c * v.LeanF) * dt; x.LeanF += v.LeanF * dt;
        v.LeanS += (-k * x.LeanS - c * v.LeanS) * dt; x.LeanS += v.LeanS * dt;
        v.Yaw += (-k * x.Yaw - c * v.Yaw) * dt; x.Yaw += v.Yaw * dt;
        v.Twist += (-k * x.Twist - c * v.Twist) * dt; x.Twist += v.Twist * dt;
        v.Bend += (-k * x.Bend - c * v.Bend) * dt; x.Bend += v.Bend * dt;
        v.HeadP += (-k * x.HeadP - c * v.HeadP) * dt; x.HeadP += v.HeadP * dt;
        v.HeadY += (-k * x.HeadY - c * v.HeadY) * dt; x.HeadY += v.HeadY * dt;
        v.HeadR += (-k * x.HeadR - c * v.HeadR) * dt; x.HeadR += v.HeadR * dt;
        v.LShP += (-k * x.LShP - c * v.LShP) * dt; x.LShP += v.LShP * dt;
        v.LShR += (-k * x.LShR - c * v.LShR) * dt; x.LShR += v.LShR * dt;
        v.LShY += (-k * x.LShY - c * v.LShY) * dt; x.LShY += v.LShY * dt;
        v.LElb += (-k * x.LElb - c * v.LElb) * dt; x.LElb += v.LElb * dt;
        v.RShP += (-k * x.RShP - c * v.RShP) * dt; x.RShP += v.RShP * dt;
        v.RShR += (-k * x.RShR - c * v.RShR) * dt; x.RShR += v.RShR * dt;
        v.RShY += (-k * x.RShY - c * v.RShY) * dt; x.RShY += v.RShY * dt;
        v.RElb += (-k * x.RElb - c * v.RElb) * dt; x.RElb += v.RElb * dt;
        v.LHipP += (-k * x.LHipP - c * v.LHipP) * dt; x.LHipP += v.LHipP * dt;
        v.LHipR += (-k * x.LHipR - c * v.LHipR) * dt; x.LHipR += v.LHipR * dt;
        v.LKnee += (-k * x.LKnee - c * v.LKnee) * dt; x.LKnee += v.LKnee * dt;
        v.RHipP += (-k * x.RHipP - c * v.RHipP) * dt; x.RHipP += v.RHipP * dt;
        v.RHipR += (-k * x.RHipR - c * v.RHipR) * dt; x.RHipR += v.RHipR * dt;
        v.RKnee += (-k * x.RKnee - c * v.RKnee) * dt; x.RKnee += v.RKnee * dt;
        v.LOpen += (-k * x.LOpen - c * v.LOpen) * dt; x.LOpen += v.LOpen * dt;
        v.ROpen += (-k * x.ROpen - c * v.ROpen) * dt; x.ROpen += v.ROpen * dt;
        v.LWrist += (-k * x.LWrist - c * v.LWrist) * dt; x.LWrist += v.LWrist * dt;
        v.RWrist += (-k * x.RWrist - c * v.RWrist) * dt; x.RWrist += v.RWrist * dt;
        v.RPron += (-k * x.RPron - c * v.RPron) * dt; x.RPron += v.RPron * dt;
        v.RootX += (-k * x.RootX - c * v.RootX) * dt; x.RootX += v.RootX * dt;
        v.RootZ += (-k * x.RootZ - c * v.RootZ) * dt; x.RootZ += v.RootZ * dt;
    }
    public static float MaxAbs(in Pose a) => new[] { MathF.Abs(a.Bob), MathF.Abs(a.Lift), MathF.Abs(a.LeanF), MathF.Abs(a.LeanS), MathF.Abs(a.Yaw), MathF.Abs(a.Twist), MathF.Abs(a.Bend), MathF.Abs(a.HeadP), MathF.Abs(a.HeadY), MathF.Abs(a.HeadR), MathF.Abs(a.LShP), MathF.Abs(a.LShR), MathF.Abs(a.LShY), MathF.Abs(a.LElb), MathF.Abs(a.RShP), MathF.Abs(a.RShR), MathF.Abs(a.RShY), MathF.Abs(a.RElb), MathF.Abs(a.LHipP), MathF.Abs(a.LHipR), MathF.Abs(a.LKnee), MathF.Abs(a.RHipP), MathF.Abs(a.RHipR), MathF.Abs(a.RKnee), MathF.Abs(a.LOpen), MathF.Abs(a.ROpen), MathF.Abs(a.LWrist), MathF.Abs(a.RWrist), MathF.Abs(a.RPron), MathF.Abs(a.RootX), MathF.Abs(a.RootZ) }.Max();

    public static Pose Lerp(in Pose a, in Pose b, float t)
    {
        Pose r;
        r.C = ClipPose.Blend(a.C, b.C, t);
        r.Ground = b.Ground;
        r.RootX = a.RootX + (b.RootX - a.RootX) * t; r.RootZ = a.RootZ + (b.RootZ - a.RootZ) * t;
        r.Bob = a.Bob + (b.Bob - a.Bob) * t; r.Lift = a.Lift + (b.Lift - a.Lift) * t;
        r.LeanF = a.LeanF + (b.LeanF - a.LeanF) * t; r.LeanS = a.LeanS + (b.LeanS - a.LeanS) * t;
        r.Yaw = a.Yaw + (b.Yaw - a.Yaw) * t; r.Twist = a.Twist + (b.Twist - a.Twist) * t;
        r.Bend = a.Bend + (b.Bend - a.Bend) * t; r.HeadP = a.HeadP + (b.HeadP - a.HeadP) * t;
        r.HeadY = a.HeadY + (b.HeadY - a.HeadY) * t; r.HeadR = a.HeadR + (b.HeadR - a.HeadR) * t;
        r.LShP = a.LShP + (b.LShP - a.LShP) * t; r.LShR = a.LShR + (b.LShR - a.LShR) * t; r.LShY = a.LShY + (b.LShY - a.LShY) * t; r.LElb = a.LElb + (b.LElb - a.LElb) * t;
        r.RShP = a.RShP + (b.RShP - a.RShP) * t; r.RShR = a.RShR + (b.RShR - a.RShR) * t; r.RShY = a.RShY + (b.RShY - a.RShY) * t; r.RElb = a.RElb + (b.RElb - a.RElb) * t;
        r.LHipP = a.LHipP + (b.LHipP - a.LHipP) * t; r.LHipR = a.LHipR + (b.LHipR - a.LHipR) * t; r.LKnee = a.LKnee + (b.LKnee - a.LKnee) * t;
        r.RHipP = a.RHipP + (b.RHipP - a.RHipP) * t; r.RHipR = a.RHipR + (b.RHipR - a.RHipR) * t; r.RKnee = a.RKnee + (b.RKnee - a.RKnee) * t;
        r.LOpen = a.LOpen + (b.LOpen - a.LOpen) * t; r.ROpen = a.ROpen + (b.ROpen - a.ROpen) * t;
        r.LWrist = a.LWrist + (b.LWrist - a.LWrist) * t; r.RWrist = a.RWrist + (b.RWrist - a.RWrist) * t; r.RPron = a.RPron + (b.RPron - a.RPron) * t;
        r.Upright = a.Upright + (b.Upright - a.Upright) * t;
        r.SwayP = a.SwayP + (b.SwayP - a.SwayP) * t; r.SwayR = a.SwayR + (b.SwayR - a.SwayR) * t;
        r.SwayX = a.SwayX + (b.SwayX - a.SwayX) * t; r.SwayZ = a.SwayZ + (b.SwayZ - a.SwayZ) * t;
        r.IK = null;   // planted feet are solved on the final pose each frame
        return r;
    }
}

/// <summary>What a character looks like.</summary>
public class Look
{
    public Color Skin = U.C(176, 122, 86), Shirt = Color.White, Pants = U.C(40, 50, 80), Shoes = U.C(30, 28, 26), Hair = U.C(22, 18, 16);
    public Color Sleeve = Color.White, Accent = U.C(140, 20, 30), Beard = U.C(30, 26, 24), Eye = U.C(40, 26, 18);
    public bool LongSleeves, Tie, Sunglasses, Beardy, Mustache, Stubble, Chain, Bandana, Kurta, Vest, Cap, Glasses, Shawl, Collar = true, Watch, Kada;
    public int Feet; // 0 leather shoes, 1 sneakers, 2 chappals (bare feet), 3 juttis
    public Color Sole = U.C(30, 26, 24), Strap = U.C(120, 70, 40);
    public int HairStyle; // 0 short, 1 spiky, 2 long, 3 bald, 4 side-part, 5 grey long
    public int Pattern;   // shirt cloth: 0 plain cotton, 1 checked
    public float Width = 1f, Belly, Muscle = 1f;
    /// <summary>Kit character file to draw this Look with (assets/kit/NAME.glb), when kit characters are on.</summary>
    public string Kit;
}

/// <summary>Draws an anatomical low-poly humanoid from a Pose and a Look, using the rlgl matrix stack.</summary>
public static partial class Rig
{
    public const float HipH = 0.9686f;
    // skeleton proportions (metres), matched to the sculpted base body (tools/blender/build_character.py)
    public const float HipX = 0.1179f, HipDrop = 0.0182f, HipZ = 0.011f, Thigh = 0.4447f, Shin = 0.4034f;
    public const float AbdY = 0.07f, AbdZ = -0.03f, ChestPivot = 0.1156f;
    public const float ShX = 0.1864f, ShY = 0.4045f, ShZ = 0.0385f, UpperArm = 0.2713f, ForeArm = 0.2914f;
    public static readonly Vector3 NeckBase = new(0, 0.4806f, 0.0527f), HeadJoint = new(0, 0.1124f, 0.0229f);
    /// <summary>True when the body is the Blender-built mesh: then palm/finger and skull primitives are not drawn.</summary>
    public static bool MeshBody;
    /// <summary>Bind pose for capture: fingers straight.</summary>
    public static bool BindHands;
    static byte A;
    static Color Al(Color c) { c.A = A; return c; }
    static Vector3 V(float x, float y, float z) => new(x, y, z);

    static Matrix4x4[] cap;
    static ClipPose clip;
    const float D2R = MathF.PI / 180f;
    static Quaternion QX(float deg) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, deg * D2R);
    static Quaternion QY(float deg) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, deg * D2R);
    static Quaternion QZ(float deg) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, deg * D2R);

    /// <summary>Rotates the current joint: the procedural rotation, or the motion-captured one with the procedural
    /// values layered on top as offsets (weighted per joint).</summary>
    static void Joint(int slot, Quaternion proc) => Apply(Filtered(slot, JointQ(slot, proc)));
    /// <summary>The leg stabiliser of the body being drawn (set for its final drawing pass only).</summary>
    public static JointFilter Filter;
    static Quaternion Filtered(int slot, Quaternion q) => Filter != null ? Filter.Step(slot, q) : q;
    /// <summary>A joint's rotation with a solved (IK) rotation blended over it.</summary>
    static void JointIK(int slot, Quaternion proc, Quaternion ik, float w)
    {
        var q = JointQ(slot, proc);
        if (w > 0.001f)
        {
            q = Quaternion.Normalize(Quaternion.Slerp(q, ik, Math.Clamp(w, 0, 1)));
            if (slot is Slot.LShin or Slot.RShin or Slot.LFore or Slot.RFore) q = Hinge(slot, q);
        }
        Apply(Filtered(slot, q));
    }
    static void Apply(Quaternion q)
    {
        if (q.W < 0) q = -q;
        float w = Math.Clamp(q.W, -1f, 1f), sn = MathF.Sqrt(1 - w * w);
        if (sn < 1e-5f) return;
        Rlgl.Rotatef(2 * MathF.Acos(w) / D2R, q.X / sn, q.Y / sn, q.Z / sn);
    }
    static LegIK ik;
    static Quaternion JointQ(int slot, Quaternion proc)
    {
        var q = proc;
        if (clip != null && clip.W[slot] > 0.001f)
        {
            var c = clip.Q[slot] * proc;
            q = clip.W[slot] >= 0.999f ? c : Quaternion.Slerp(proc, c, clip.W[slot]);
        }
        q = Quaternion.Normalize(q);
        if (slot is Slot.LFore or Slot.RFore or Slot.LShin or Slot.RShin) q = Hinge(slot, q);
        return q;
    }
    /// <summary>Elbows and knees are hinges that only bend one way. Whatever drives them - a captured clip, the
    /// procedural pose on top of it, a blend between two movements, the limb collision solver - the bend about the
    /// hinge axis is kept inside the anatomical range: elbow 0..150 degrees of flexion (no more than ~5 degrees past
    /// straight, the normal carrying range), knee 0..150 (no hyperextension).</summary>
    static Quaternion Hinge(int slot, Quaternion q)
    {
        if (q.W < 0) q = -q;
        // swing-twist split about the hinge axis (local X): twist = the bend, swing = what is left
        var tw = new Quaternion(q.X, 0, 0, q.W);
        float tl = tw.Length();
        if (tl < 1e-6f) return q;
        tw = Quaternion.Normalize(tw);
        float ang = 2 * MathF.Atan2(tw.X, tw.W) / D2R;                       // degrees about +X
        bool elbow = slot is Slot.LFore or Slot.RFore;
        // elbow: flexion is a negative turn about X (QX(-elb)); knee: positive (QX(knee))
        float lo = elbow ? -160 : -3, hi = elbow ? 5 : 162;   // full passive flexion: elbow ~160, knee ~160 (kneeling)
        // past one limit or the other: go to the nearer one round the circle (a bend stacked past 180 degrees of
        // flexion reads as a small backward angle - it must stop at full flexion, not snap straight)
        float c = ang, over = 0;
        if (ang < lo || ang > hi)
        {
            float dHi = ang > hi ? ang - hi : ang + 360 - hi;
            float dLo = ang < lo ? lo - ang : lo + 360 - ang;
            if (dHi <= dLo) { c = hi; over = dHi; } else { c = lo; over = dLo; }
        }
        if (over > 0)
        {
            HingeClamps++; if (over > WorstHinge) WorstHinge = over;
            bool back = elbow ? c == hi : c == lo;
            if (back) { BackBends++; if (over > WorstBack) { WorstBack = over; WorstBackWhat = $"{(elbow ? "elbow" : "knee")} {ang:0} deg (clip weight {(clip != null ? clip.W[slot] : 0):0.00}, procedural {HingeProc:0}) at {Sfx.Clock:0.0}s"; } }
            var swing = q * Quaternion.Inverse(tw);
            return Quaternion.Normalize(swing * Quaternion.CreateFromAxisAngle(Vector3.UnitX, c * D2R));
        }
        return q;
    }
    /// <summary>The bend of an elbow's or knee's local rotation about its hinge (degrees), as Hinge measures it.</summary>
    public static float HingeBend(Quaternion q)
    {
        if (q.W < 0) q = -q;
        var tw = new Quaternion(q.X, 0, 0, q.W);
        if (tw.Length() < 1e-6f) return 0;
        tw = Quaternion.Normalize(tw);
        return 2 * MathF.Atan2(tw.X, tw.W) / D2R;
    }
    /// <summary>The range Hinge keeps that bend in (degrees): an elbow flexes the negative way, a knee the positive.</summary>
    public static (float lo, float hi) HingeRange(bool elbow) => elbow ? (-160f, 5f) : (-3f, 162f);
    /// <summary>Test counters: how often (and how far, degrees) a hinge had to be held inside its range.</summary>
    public static int HingeClamps, BackBends; public static float WorstHinge, WorstBack, HingeProc; public static string WorstBackWhat = "";
    public static List<string> HingeTrace = Environment.GetEnvironmentVariable("LB_HINGE") != null ? new() : null;
    static void Grab(int bone) { if (cap != null) cap[bone] = Matrix4x4.Transpose(Rlgl.GetMatrixTransform()); }

    /// <summary>Rest-pose bone frames for building the skin (nothing is drawn).</summary>
    public static void Capture(Look L, Matrix4x4[] bones, bool aPose = false)
    {
        // may run in the middle of drawing a body (first use of the fitted shapes): keep that pass's state
        bool sup = Gfx.Suppress, os = outerSuppress; var c = cap; float ps = passScale, pf = passFloor; var cl = clip; var ikk = ik;
        Gfx.Suppress = true; BindHands = true;
        Pass(Vector3.Zero, 0, aPose ? BindPose : default, L, 1f, null, bones);
        Gfx.Suppress = sup; BindHands = false;
        outerSuppress = os; cap = c; passScale = ps; passFloor = pf; clip = cl; ik = ikk;
    }

    static readonly Matrix4x4[] gb = new Matrix4x4[Skin.BoneCount];
    // points that can touch the floor, in their bone's frame, with the flesh around them (m): soles (heel, ball, toe:
    // the ankle joint sits ~0.10 m above the floor when standing), knees, elbows, hands and fingertips, buttocks,
    // shoulder blades, back of the head
    static readonly (int bone, Vector3 at, float r)[] floorPoints =
    {
        (Skin.LFoot, new(0, -0.10f, -0.045f), 0), (Skin.LFoot, new(0, -0.10f, 0.15f), 0), (Skin.LFoot, new(0, -0.095f, 0.22f), 0),
        (Skin.RFoot, new(0, -0.10f, -0.045f), 0), (Skin.RFoot, new(0, -0.10f, 0.15f), 0), (Skin.RFoot, new(0, -0.095f, 0.22f), 0),
        (Skin.LFoot, new(0, -0.035f, 0.10f), 0.02f), (Skin.RFoot, new(0, -0.035f, 0.10f), 0.02f),   // tops of the feet
        (Skin.LShin, Vector3.Zero, 0.055f), (Skin.RShin, Vector3.Zero, 0.055f),
        (Skin.LFore, Vector3.Zero, 0.04f), (Skin.RFore, Vector3.Zero, 0.04f),
        (Skin.LHand, new(0, -0.05f, 0), 0.03f), (Skin.RHand, new(0, -0.05f, 0), 0.03f),
        (Skin.LHand, new(0, -0.17f, 0), 0.01f), (Skin.RHand, new(0, -0.17f, 0), 0.01f),
        (Skin.Pelvis, new(0, -0.02f, -0.02f), 0.11f), (Skin.Abd, new(0, 0.08f, 0), 0.12f), (Skin.Chest, new(0, 0.2f, 0), 0.13f),
        (Skin.Head, new(0, 0.18f, 0.04f), 0.1f),
    };

    /// <summary>For checking: height above the floor of each body surface point (m).</summary>
    public static string FloorReport(in Pose p, Look L)
    {
        Measure(p, L, gb);
        string[] names = { "heelL", "ballL", "toeL", "heelR", "ballR", "toeR", "footTopL", "footTopR", "kneeL", "kneeR", "elbowL", "elbowR", "palmL", "palmR", "fingersL", "fingersR", "hips", "belly", "chest", "head" };
        return string.Join(" ", floorPoints.Select((f, i) => $"{names[i]}={Vector3.Transform(f.at, gb[f.bone]).Y - f.r:0.00}"));
    }

    /// <summary>How far to raise (+) or lower (-) the body so it meets the floor as its <see cref="Pose.Ground"/> says.</summary>
    public static float GroundOffset(in Pose p, Look L)
    {
        if (p.Ground == 2) return 0;
        Measure(p, L, gb);
        float low = float.MaxValue;
        foreach (var (b, at, r) in floorPoints) low = MathF.Min(low, Vector3.Transform(at, gb[b]).Y - r);
        if (low == float.MaxValue) return 0;
        return p.Ground == 0 ? -low : MathF.Max(0, -low);
    }

    /// <summary>Bone frames of a pose at the origin, facing +Z, scale 1 (nothing is drawn).</summary>
    /// <summary>As Measure, with the right hand closed around a held shaft (nothing drawn).</summary>
    /// <summary>While the grip fitter runs, the hand uses GripBend as it is being fitted.</summary>
    public static bool gripFitting;
    public static void MeasureGripping(in Pose p, Look L, Matrix4x4[] bones)
    {
        bool sup = Gfx.Suppress, os = outerSuppress; var c = cap; float ps = passScale, pf = passFloor; var cl = clip; var ikk = ik; Gfx.Suppress = true;
        var hs = HeldShaft; HeldShaft = null;
        Rlgl.PushMatrix(); Rlgl.LoadIdentity();
        Pass(Vector3.Zero, 0, p, L, 1f, () => { }, bones);
        Rlgl.PopMatrix();
        HeldShaft = hs; Gfx.Suppress = sup; outerSuppress = os; cap = c; passScale = ps; passFloor = pf; clip = cl; ik = ikk;
    }

    public static void Measure(in Pose p, Look L, Matrix4x4[] bones)
    {
        bool sup = Gfx.Suppress, os = outerSuppress; var c = cap; float ps = passScale, pf = passFloor; var cl = clip; var ikk = ik; Gfx.Suppress = true;
        Rlgl.PushMatrix(); Rlgl.LoadIdentity();
        Pass(Vector3.Zero, 0, p, L, 1f, null, bones);
        Rlgl.PopMatrix();
        Gfx.Suppress = sup; outerSuppress = os; cap = c; passScale = ps; passFloor = pf; clip = cl; ik = ikk;
    }

    /// <summary>The sculpt's rest pose: the base body's A-pose (arms 57 degrees out, feet slightly apart) so arms and
    /// legs are modelled clear of the body and armpits/crotch can be shaped properly.</summary>
    public static Pose BindPose
    {
        get { var p = new Pose(); p.LShR = p.RShR = 57; p.LShP = p.RShP = 2.6f; p.LHipR = p.RHipR = 5.14f; p.LOpen = p.ROpen = 1; return p; }
    }
    /// <summary>Primitive suppression state outside the rig (held weapons are drawn with it).</summary>
    static bool outerSuppress;

    /// <summary>Set by a fighter just before Draw: his leg stabiliser, used for the final pass.</summary>
    public static JointFilter DrawFilter;
    /// <summary>Set by a fighter just before Draw: his pose's limbs are already clear of the other bodies.</summary>
    public static bool Solved;
    public static void Draw(Vector3 pos, float facing, in Pose p0, Look L, float scale, float flash, Action drawHeld = null, float alpha = 1f)
    {
        // on the floor first, then limbs kept out of other bodies (in the order they are drawn), then the floor again
        var p = p0; p.Bob += GroundOffset(p, L);
        // (a pose the step has already solved against the other bodies is drawn as it is: what is measured is what is seen)
        if (!Solved) { p = SolidLimbs(p, L, pos, facing, scale, null); p.Bob += GroundOffset(p, L); }
        LastPose = p;
        var skin = Skin.Get(L);
        A = (byte)(255 * U.Clamp01(alpha));
        Gfx.Flash(flash);
        Gfx.Surf(Gfx.Plain);
        Filter = DrawFilter; DrawFilter = null; Filter?.Begin();
        Pass(pos, facing, p, L, scale, drawHeld, skin.World);
        Filter = null;
        if (KitChar.For(L) is { } kit) { kit.Draw(skin.World, flash); Skin.DrawExtras(L, skin.World, flash); }   // a rigged, textured kit character on the same bones, wearing the sculpted kit's accessories
        else skin.Draw(flash);
        Gfx.Flash(0);
    }

    /// <summary>Walks the skeleton: records bone frames for the skin and draws hands, feet, head and clothing details.</summary>
    const float AnkleH = 0.08f;

    static void Pass(Vector3 pos, float facing, in Pose p0, Look L, float scale, Action drawHeld, Matrix4x4[] bones)
    {
        // standing: the lean is a bend at the hips - each thigh keeps its angle to the ground under the leaning trunk
        var p = p0;
        float u = U.Clamp01(p0.Upright) * (1 - U.Clamp01((MathF.Abs(p0.LeanF) - 50) / 25));
        if (u > 0)
        {
            p.LHipP += u * p0.LeanF; p.RHipP += u * p0.LeanF;
            p.LHipR -= u * p0.LeanS; p.RHipR += u * p0.LeanS;
        }
        cap = bones;
        passScale = scale; passFloor = pos.Y;
        if (Gfx.Suppress) A = 255;
        // with the sculpted mesh every body part, garment, hair and accessory is in the mesh: draw no primitives
        outerSuppress = Gfx.Suppress;
        if (MeshBody) Gfx.Suppress = true;
        float W = L.Width, sw = MathF.Sqrt(W) * L.Muscle;

        Rlgl.PushMatrix();
        Rlgl.Translatef(pos.X, pos.Y, pos.Z);
        Rlgl.Scalef(scale, scale, scale);
        Rlgl.Rotatef(facing * 57.29578f + p.Yaw, 0, 1, 0);
        if (p.SwayP != 0 || p.SwayR != 0)
        {   // ankle strategy: the body turns about the ankles
            Rlgl.Translatef(p.SwayX, AnkleH, p.SwayZ);
            Rlgl.Rotatef(p.SwayP, 1, 0, 0); Rlgl.Rotatef(p.SwayR, 0, 0, 1);
            Rlgl.Translatef(-p.SwayX, -AnkleH, -p.SwayZ);
        }
        Rlgl.Translatef(p.RootX, HipH + p.Bob + p.Lift, p.RootZ);
        clip = p.C; ik = p.IK;
        Joint(Slot.Pelvis, QX(p.LeanF) * QZ(p.LeanS));
        Grab(Skin.Pelvis);

        if (!L.Kurta)
        {
            Gfx.Ellipsoid(V(0, 0.072f, 0.0f), V(0.169f * W, 0.026f, 0.109f + L.Belly * 0.45f), Al(U.C(28, 22, 20)));   // belt
            Gfx.Box(V(0, 0.072f, 0.108f + L.Belly * 0.45f), V(0.05f, 0.034f, 0.012f), Al(U.C(190, 170, 110)));         // buckle
        }
        // ankles keep the soles flat on the ground (within the joint's real range)
        float lAnkP = U.Clamp(p.LHipP - p.LKnee - p.LeanF, -40, 50), rAnkP = U.Clamp(p.RHipP - p.RKnee - p.LeanF, -40, 50);
        // lying down the feet stop keeping level with the floor: face down they stretch (plantar flexion, ~50 deg at
        // most) so the tops of the feet rest on the floor; face up they fall into a relaxed ~25 deg point
        float lie = U.Clamp01((MathF.Abs(p.LeanF) - 45) / 30);
        if (lie > 0)
        {
            float rest = p.LeanF > 0 ? 50 : 25;
            lAnkP += (rest - lAnkP) * lie; rAnkP += (rest - rAnkP) * lie;
        }
        float lAnkR = U.Clamp(-(p.LHipR + p.LeanS), -25, 25), rAnkR = U.Clamp(p.RHipR - p.LeanS, -25, 25);
        if (clip != null)
        {   // under a clip the ankles follow the capture; only the procedural offsets are compensated
            lAnkP *= 1 - clip.W[Slot.LFoot]; lAnkR *= 1 - clip.W[Slot.LFoot];
            rAnkP *= 1 - clip.W[Slot.RFoot]; rAnkR *= 1 - clip.W[Slot.RFoot];
        }
        // the feet stay flat while the body sways over them
        lAnkP -= p.SwayP; rAnkP -= p.SwayP; lAnkR -= p.SwayR; rAnkR -= p.SwayR;
        Leg(+1, p.LHipP, p.LHipR, p.LKnee, lAnkP, lAnkR, L, W);
        Leg(-1, p.RHipP, p.RHipR, p.RKnee, rAnkP, rAnkR, L, W);
        if (L.Kurta)
            Gfx.Taper(V(0, -0.5f, 0), V(0, 0.08f, 0), 0.215f * W, 0.172f * W, Al(L.Shirt), false);

        // ---- torso: the spine bends and twists in two segments so the waist stays joined to the hips
        Rlgl.PushMatrix();
        Rlgl.Translatef(0, AbdY, AbdZ);
        Joint(Slot.Abd, QY(p.Twist * 0.4f) * QX(p.Bend * 0.45f));
        Grab(Skin.Abd);
        Rlgl.Translatef(0, ChestPivot, 0);
        Joint(Slot.Chest, QY(p.Twist * 0.6f) * QX(p.Bend * 0.55f));
        Rlgl.Translatef(0, -ChestPivot, 0);
        Grab(Skin.Chest);
        float belly = L.Belly;
        float chestFront = 0.124f + belly * 0.3f;
        if (L.Vest)
        {
            var vc = Al(L.Accent);
            Gfx.Ellipsoid(V(0.1f * W, 0.28f, 0.004f), V(0.085f * W, 0.21f, 0.118f + belly * 0.5f), vc);
            Gfx.Ellipsoid(V(-0.1f * W, 0.28f, 0.004f), V(0.085f * W, 0.21f, 0.118f + belly * 0.5f), vc);
        }
        if (L.Collar)
        {
            Gfx.BoxA(V(0.04f, 0.465f, 0.05f), V(0.07f, 0.016f, 0.055f), Vector3.UnitZ, -22, Al(U.Mul(L.Shirt, 0.95f)));
            Gfx.BoxA(V(-0.04f, 0.465f, 0.05f), V(0.07f, 0.016f, 0.055f), Vector3.UnitZ, 22, Al(U.Mul(L.Shirt, 0.95f)));
        }
        if (L.Tie)
        {
            var tc = Al(L.Accent);
            Gfx.Box(V(0, 0.448f, 0.098f), V(0.038f, 0.036f, 0.022f), tc);
            Gfx.BoxA(V(0, 0.31f, chestFront - 0.002f), V(0.048f, 0.25f, 0.01f), Vector3.UnitX, -6, tc);
            Gfx.BoxA(V(0, 0.33f, chestFront + 0.004f), V(0.05f, 0.016f, 0.008f), Vector3.UnitZ, 30, Al(U.C(200, 170, 60)));
            Gfx.BoxA(V(0, 0.25f, chestFront + 0.002f), V(0.05f, 0.016f, 0.008f), Vector3.UnitZ, 30, Al(U.C(200, 170, 60)));
            Gfx.Box(V(0.085f, 0.33f, chestFront - 0.012f), V(0.055f, 0.06f, 0.006f), Al(U.Mul(L.Shirt, 0.93f))); // pocket
        }
        else if (!L.Kurta)
        {
            for (int i = 0; i < 4; i++) Gfx.Ball(V(0, 0.1f + i * 0.1f, (i < 2 ? 0.105f + belly * 1.5f : chestFront) - 0.004f), 0.008f, Al(U.Mul(L.Shirt, 0.55f)));
        }
        if (L.Chain)
        {
            var gold = Al(U.C(235, 190, 60));
            for (int i = 0; i < 9; i++)
            {
                float a = (i / 8f - 0.5f) * 2.2f;
                Gfx.Ball(V(MathF.Sin(a) * 0.075f, 0.44f - MathF.Cos(a * 0.5f) * 0.11f + 0.05f, chestFront - 0.012f + MathF.Cos(a) * 0.012f), 0.011f, gold);
            }
            Gfx.Box(V(0, 0.345f, chestFront + 0.004f), V(0.03f, 0.04f, 0.01f), gold);
        }
        if (L.Shawl)
        {
            var sc = Al(L.Accent);
            Gfx.Ellipsoid(V(0, 0.43f, -0.01f), V(0.215f * W, 0.07f, 0.13f), sc);
            Gfx.BoxA(V(0.12f * W, 0.25f, chestFront + 0.01f), V(0.09f, 0.4f, 0.025f), Vector3.UnitZ, 10, sc);
            Gfx.BoxA(V(0, 0.22f, -0.125f), V(0.3f * W, 0.42f, 0.02f), Vector3.UnitX, 6, sc);
        }

        // ---- head
        // neck and head share the head's turn: the cervical spine bends from its base, the skull nods on top
        Rlgl.PushMatrix();
        Rlgl.Translatef(NeckBase.X, NeckBase.Y, NeckBase.Z);
        Joint(Slot.Neck, QY(p.HeadY * 0.45f) * QX(p.HeadP * 0.45f) * QZ(p.HeadR * 0.45f));
        Grab(Skin.Neck);
        Rlgl.Translatef(HeadJoint.X, HeadJoint.Y, HeadJoint.Z);
        Joint(Slot.Head, QY(p.HeadY * 0.55f) * QX(p.HeadP * 0.55f) * QZ(p.HeadR * 0.55f));
        Rlgl.Translatef(0, -0.08f, -0.04f); // old head-feature origin (primitive head only)
        Grab(Skin.Head);
        Head(L);
        Rlgl.PopMatrix();

        Arm(+1, p.LShP, p.LShR, p.LShY, p.LElb, p.LOpen, L, W, sw, null, p.LWrist);
        Arm(-1, p.RShP, p.RShR, p.RShY, p.RElb, p.ROpen, L, W, sw, drawHeld, p.RWrist, p.RPron);
        Rlgl.PopMatrix(); // torso
        Rlgl.PopMatrix(); // root
        cap = null; clip = null; ik = null;
        Gfx.Suppress = outerSuppress;
    }

    static void Head(Look L)
    {
        var skin = Al(L.Skin);
        var shade = Al(U.Mul(L.Skin, 0.86f));
        if (!MeshBody) HeadShape(L, skin, shade);
        HeadFeatures(L);
    }

    static void HeadShape(Look L, Color skin, Color shade)
    {
        Gfx.Ellipsoid(V(0, 0.13f, -0.005f), V(0.096f, 0.118f, 0.108f), skin);                // cranium
        Gfx.Ellipsoid(V(0, 0.07f, 0.03f), V(0.082f, 0.075f, 0.082f), skin);                  // jaw / cheeks
        Gfx.Ellipsoid(V(0, 0.035f, 0.072f), V(0.032f, 0.026f, 0.03f), skin);                 // chin
        Gfx.Ellipsoid(V(0.095f, 0.115f, -0.005f), V(0.014f, 0.03f, 0.022f), shade);         // ears
        Gfx.Ellipsoid(V(-0.095f, 0.115f, -0.005f), V(0.014f, 0.03f, 0.022f), shade);
        Gfx.BoxA(V(0, 0.112f, 0.108f), V(0.024f, 0.05f, 0.03f), Vector3.UnitX, -14, skin);   // nose bridge
        Gfx.Ellipsoid(V(0, 0.092f, 0.115f), V(0.019f, 0.014f, 0.016f), shade);              // nose tip
        Gfx.Box(V(0, 0.061f, 0.101f), V(0.042f, 0.009f, 0.012f), Al(U.Mix(L.Skin, U.C(120, 50, 50), 0.45f))); // lips (procedural head only)
        Gfx.Ellipsoid(V(0, 0.155f, 0.085f), V(0.075f, 0.022f, 0.03f), skin);                  // brow ridge
    }

    static void HeadFeatures(Look L)
    {
        var skin = Al(L.Skin);

        if (L.Sunglasses)
        {
            var g = Al(U.C(14, 14, 18));
            Gfx.Ellipsoid(V(0.036f, 0.132f, 0.1f), V(0.03f, 0.019f, 0.008f), g);
            Gfx.Ellipsoid(V(-0.036f, 0.132f, 0.1f), V(0.03f, 0.019f, 0.008f), g);
            Gfx.Box(V(0, 0.138f, 0.104f), V(0.13f, 0.006f, 0.006f), Al(U.C(200, 170, 70)));
            Gfx.Box(V(0.085f, 0.138f, 0.05f), V(0.004f, 0.006f, 0.1f), g);
            Gfx.Box(V(-0.085f, 0.138f, 0.05f), V(0.004f, 0.006f, 0.1f), g);
        }
        else
        {
            foreach (var s in new[] { -1f, 1f })
            {
                Gfx.Ellipsoid(V(s * 0.036f, 0.131f, 0.093f), V(0.017f, 0.01f, 0.006f), Al(U.C(235, 230, 222)));
                Gfx.Ellipsoid(V(s * 0.036f, 0.131f, 0.097f), V(0.008f, 0.009f, 0.004f), Al(L.Eye));
                Gfx.BoxA(V(s * 0.038f, 0.157f, 0.104f), V(0.04f, 0.009f, 0.01f), Vector3.UnitZ, s * -6, Al(U.Mix(L.Hair, U.C(30, 25, 22), 0.5f)));
            }
            if (L.Glasses)
            {
                var fr = Al(U.C(25, 25, 25));
                foreach (var s in new[] { -1f, 1f })
                {
                    Gfx.Box(V(s * 0.037f, 0.148f, 0.108f), V(0.042f, 0.005f, 0.005f), fr);
                    Gfx.Box(V(s * 0.037f, 0.114f, 0.108f), V(0.042f, 0.005f, 0.005f), fr);
                    Gfx.Box(V(s * 0.058f, 0.131f, 0.108f), V(0.005f, 0.038f, 0.005f), fr);
                    Gfx.Box(V(s * 0.016f, 0.131f, 0.108f), V(0.005f, 0.038f, 0.005f), fr);
                    Gfx.Box(V(s * 0.088f, 0.14f, 0.05f), V(0.004f, 0.005f, 0.11f), fr);
                }
                Gfx.Box(V(0, 0.135f, 0.11f), V(0.024f, 0.005f, 0.005f), fr);
            }
        }
        var beard = Al(L.Beard);
        if (L.Stubble) Gfx.Ellipsoid(V(0, 0.058f, 0.035f), V(0.083f, 0.062f, 0.079f), Al(U.Mix(L.Skin, L.Beard, 0.35f)));
        if (L.Beardy)
        {
            Gfx.Ellipsoid(V(0, 0.045f, 0.045f), V(0.088f, 0.07f, 0.075f), beard);
            Gfx.Ellipsoid(V(0, 0.005f, 0.07f), V(0.05f, 0.05f, 0.04f), beard);
        }
        if (L.Mustache || L.Beardy)
        {
            Gfx.BoxA(V(0.02f, 0.074f, 0.106f), V(0.04f, 0.013f, 0.014f), Vector3.UnitZ, -14, beard);
            Gfx.BoxA(V(-0.02f, 0.074f, 0.106f), V(0.04f, 0.013f, 0.014f), Vector3.UnitZ, 14, beard);
        }

        var hair = Al(L.Hair);
        switch (L.HairStyle)
        {
            case 0: // short crop
                Gfx.Ellipsoid(V(0, 0.165f, -0.018f), V(0.1f, 0.095f, 0.106f), hair);
                Gfx.Box(V(0.09f, 0.115f, 0.03f), V(0.012f, 0.045f, 0.025f), hair);
                Gfx.Box(V(-0.09f, 0.115f, 0.03f), V(0.012f, 0.045f, 0.025f), hair);
                break;
            case 1: // spiky / gelled
                Gfx.Ellipsoid(V(0, 0.165f, -0.018f), V(0.1f, 0.095f, 0.106f), hair);
                for (int i = 0; i < 5; i++)
                    Gfx.BoxA(V((i - 2) * 0.03f, 0.245f, 0.02f - MathF.Abs(i - 2) * 0.012f), V(0.03f, 0.07f, 0.06f), Vector3.UnitX, -25, hair);
                break;
            case 2: // long
            case 5: // long grey (Master)
                Gfx.Ellipsoid(V(0, 0.17f, -0.02f), V(0.106f, 0.1f, 0.112f), hair);
                Gfx.Ellipsoid(V(0, 0.07f, -0.075f), V(0.1f, 0.13f, 0.06f), hair);
                Gfx.Box(V(0.095f, 0.09f, -0.02f), V(0.02f, 0.11f, 0.06f), hair);
                Gfx.Box(V(-0.095f, 0.09f, -0.02f), V(0.02f, 0.11f, 0.06f), hair);
                break;
            case 4: // side parting with fringe (Arjun)
                Gfx.Ellipsoid(V(0, 0.168f, -0.016f), V(0.101f, 0.094f, 0.106f), hair);
                Gfx.BoxA(V(0.02f, 0.222f, 0.065f), V(0.14f, 0.035f, 0.07f), Vector3.UnitZ, -10, hair);
                Gfx.Box(V(0.09f, 0.115f, 0.028f), V(0.012f, 0.05f, 0.025f), hair);
                Gfx.Box(V(-0.09f, 0.115f, 0.028f), V(0.012f, 0.05f, 0.025f), hair);
                break;
        }
        if (L.Bandana)
        {
            Gfx.Ellipsoid(V(0, 0.18f, -0.01f), V(0.103f, 0.028f, 0.112f), Al(L.Accent));
            Gfx.BoxA(V(0.02f, 0.17f, -0.115f), V(0.025f, 0.09f, 0.012f), Vector3.UnitZ, 25, Al(L.Accent));
        }
        if (L.Cap)
        {
            Gfx.Ellipsoid(V(0, 0.19f, -0.012f), V(0.106f, 0.08f, 0.113f), Al(L.Accent));
            Gfx.BoxA(V(0, 0.19f, 0.12f), V(0.16f, 0.012f, 0.1f), Vector3.UnitX, -8, Al(L.Accent));
        }
    }

    static void Leg(int s, float hipP, float hipR, float knee, float ankP, float ankR, Look L, float W)
    {
        Rlgl.PushMatrix();
        Rlgl.Translatef(s * HipX * W, -HipDrop, HipZ);
        float iw = ik == null ? 0 : s > 0 ? ik.LW : ik.RW;
        JointIK(s > 0 ? Slot.LThigh : Slot.RThigh, QZ(s * hipR) * QX(-hipP), iw > 0 ? (s > 0 ? ik.LThigh : ik.RThigh) : default, iw);
        Grab(s > 0 ? Skin.LThigh : Skin.RThigh);
        Rlgl.Translatef(0, -Thigh, 0);
        HingeProc = knee; JointIK(s > 0 ? Slot.LShin : Slot.RShin, QX(knee), iw > 0 ? (s > 0 ? ik.LShin : ik.RShin) : default, iw);
        Grab(s > 0 ? Skin.LShin : Skin.RShin);
        Rlgl.Translatef(0, -Shin, 0);
        Foot(s, L, ankP, ankR);
        Rlgl.PopMatrix();
    }

    /// <summary>Foot and footwear. Origin at the ankle joint, +Z toward the toes, sole ~7.5 cm below the ankle.</summary>
    static void Foot(int s, Look L, float ankP, float ankR)
    {
        Rlgl.PushMatrix();
        float iw = ik == null ? 0 : s > 0 ? ik.LW : ik.RW;
        JointIK(s > 0 ? Slot.LFoot : Slot.RFoot, QZ(ankR) * QX(ankP), iw > 0 ? (s > 0 ? ik.LFoot : ik.RFoot) : default, iw);
        Grab(s > 0 ? Skin.LFoot : Skin.RFoot);
        var shoe = Al(L.Shoes); var sole = Al(L.Sole); var skin = Al(L.Skin);
        float inner = -s; // big toe / arch side
        switch (L.Feet)
        {
            case 2: // chappal: bare foot on a thin rubber sole with a thong strap
            {
                Gfx.Box(V(0, -0.068f, 0.072f), V(0.102f, 0.014f, 0.272f), sole);
                Gfx.Box(V(0, -0.06f, 0.072f), V(0.098f, 0.004f, 0.268f), Al(U.Mix(L.Sole, U.C(200, 190, 170), 0.3f)));
                Gfx.Ellipsoid(V(0, -0.035f, -0.03f), V(0.038f, 0.034f, 0.045f), skin);              // heel
                Gfx.Ellipsoid(V(inner * 0.006f, -0.032f, 0.055f), V(0.043f, 0.03f, 0.1f), skin);     // dorsum / arch
                Gfx.Ellipsoid(V(0, -0.045f, 0.12f), V(0.047f, 0.018f, 0.04f), skin);                 // ball of foot
                Gfx.Ball(V(-inner * 0.032f, -0.012f, -0.005f), 0.012f, Al(U.Mul(L.Skin, 0.95f)));    // ankle bones
                Gfx.Ball(V(inner * 0.03f, -0.008f, -0.002f), 0.012f, Al(U.Mul(L.Skin, 0.95f)));
                // five toes: big toe on the inside, the rest getting smaller and set further back
                float[] tx = { 0.026f, 0.006f, -0.01f, -0.024f, -0.036f };
                float[] tz = { 0.176f, 0.168f, 0.16f, 0.15f, 0.138f };
                float[] tr = { 0.015f, 0.0105f, 0.0098f, 0.009f, 0.0082f };
                for (int i = 0; i < 5; i++)
                {
                    var tp = V(inner * tx[i], -0.052f, tz[i]);
                    Gfx.Ellipsoid(tp, V(tr[i], tr[i] * 0.85f, tr[i] * 1.35f), skin);
                    Gfx.Ellipsoid(tp + V(0, 0.004f, tr[i] * 0.9f), V(tr[i] * 0.6f, tr[i] * 0.25f, tr[i] * 0.45f), Al(U.Mix(L.Skin, U.C(230, 210, 200), 0.4f))); // nail
                }
                var strap = Al(L.Strap);
                Gfx.Rod(V(inner * 0.016f, -0.058f, 0.155f), V(inner * 0.044f, -0.04f, 0.06f), 0.006f, strap);
                Gfx.Rod(V(inner * 0.016f, -0.058f, 0.155f), V(-inner * 0.046f, -0.042f, 0.06f), 0.006f, strap);
                break;
            }
            case 3: // jutti: embroidered leather slipper with a curled point
            {
                Gfx.Box(V(0, -0.068f, 0.075f), V(0.098f, 0.016f, 0.28f), sole);
                Gfx.Ellipsoid(V(0, -0.03f, -0.025f), V(0.046f, 0.04f, 0.05f), shoe);
                Gfx.Ellipsoid(V(0, -0.035f, 0.075f), V(0.05f, 0.036f, 0.115f), shoe);
                Gfx.Taper(V(0, -0.045f, 0.17f), V(0, -0.02f, 0.25f), 0.032f, 0.008f, shoe);
                var gold = Al(U.C(200, 160, 60));
                Gfx.Ellipsoid(V(0, -0.012f, 0.09f), V(0.035f, 0.012f, 0.05f), gold);
                Gfx.Ellipsoid(V(0, -0.05f, 0.07f), V(0.051f, 0.006f, 0.12f), Al(U.Mul(L.Shoes, 0.6f)));
                break;
            }
            default: // 0 leather lace-up shoes, 1 sneakers
            {
                bool sneaker = L.Feet == 1;
                var soleC = sneaker ? Al(U.C(235, 232, 225)) : sole;
                float sh = sneaker ? 0.026f : 0.018f;
                Gfx.Box(V(0, -0.075f + sh / 2, 0.072f), V(0.1f, sh, 0.275f), soleC);                                   // sole
                if (!sneaker) Gfx.Box(V(0, -0.052f, -0.035f), V(0.088f, 0.03f, 0.075f), sole);                          // heel block
                Gfx.Ellipsoid(V(0, -0.022f, -0.028f), V(0.046f, 0.046f, 0.05f), shoe);                               // heel counter
                Gfx.Ellipsoid(V(inner * 0.004f, -0.025f, 0.07f), V(0.05f, 0.04f, 0.118f), shoe);                     // vamp
                Gfx.Ellipsoid(V(inner * 0.006f, -0.04f, 0.15f), V(0.047f, 0.03f, 0.063f), sneaker ? shoe : Al(U.Mul(L.Shoes, 1.25f))); // toe cap
                Gfx.Ellipsoid(V(0, 0.004f, -0.006f), V(0.047f, 0.028f, 0.052f), shoe);                               // ankle collar
                Gfx.BoxA(V(0, 0.006f, 0.045f), V(0.034f, 0.008f, 0.07f), Vector3.UnitX, -32, Al(U.Mul(L.Shoes, 0.85f))); // tongue
                var lace = Al(sneaker ? U.C(240, 240, 240) : U.C(20, 18, 16));
                for (int i = 0; i < 4; i++) Gfx.Box(V(0, 0.0f - i * 0.0085f, 0.028f + i * 0.019f), V(0.036f, 0.004f, 0.005f), lace);
                if (sneaker)
                {
                    Gfx.BoxA(V(-inner * 0.049f, -0.03f, 0.06f), V(0.004f, 0.014f, 0.12f), Vector3.UnitX, 14, Al(L.Strap));
                    Gfx.BoxA(V(inner * 0.049f, -0.03f, 0.06f), V(0.004f, 0.014f, 0.12f), Vector3.UnitX, 14, Al(L.Strap));
                }
                else Gfx.Box(V(0, -0.058f, 0.075f), V(0.104f, 0.005f, 0.28f), Al(U.Mul(L.Shoes, 0.7f)));          // welt
                break;
            }
        }
        Rlgl.PopMatrix();
    }

    static void Arm(int s, float shP, float shR, float shY, float elb, float open, Look L, float W, float sw, Action held, float wrist = 0, float heldPron = 0)
    {
        Rlgl.PushMatrix();
        Rlgl.Translatef(s * ShX * W * L.Muscle, ShY, ShZ);
        float aw = ik == null ? 0 : s > 0 ? ik.LAW : ik.RAW;
        JointIK(s > 0 ? Slot.LUp : Slot.RUp, QZ(s * shR) * QY(-s * shY) * QX(-shP), aw > 0 ? (s > 0 ? ik.LUp : ik.RUp) : default, aw);
        Grab(s > 0 ? Skin.LUp : Skin.RUp);
        Rlgl.Translatef(0, -UpperArm, 0);
        HingeProc = elb; JointIK(s > 0 ? Slot.LFore : Slot.RFore, QX(-elb), aw > 0 ? (s > 0 ? ik.LFore : ik.RFore) : default, aw);
        Grab(s > 0 ? Skin.LFore : Skin.RFore);
        if (L.Watch && s > 0) { Gfx.Taper(V(0, -0.205f, 0), V(0, -0.225f, 0), 0.034f * sw, 0.034f * sw, Al(U.C(40, 40, 45)), false); Gfx.Box(V(0, -0.215f, 0.032f * sw), V(0.026f, 0.026f, 0.008f), Al(U.C(200, 200, 205))); }
        if (L.Kada && s < 0) Gfx.Taper(V(0, -0.2f, 0), V(0, -0.215f, 0), 0.035f * sw, 0.035f * sw, Al(U.C(200, 200, 205)), false);
        Rlgl.Translatef(0, -ForeArm, 0);
        // pronate the hand when the arm is extended forward (punching: knuckles up)
        float pron = held != null ? Math.Clamp(heldPron, -80, 80) : U.Clamp01((shP - 45) / 40) * U.Clamp01(1 - elb / 70f) * 75f;   // a hand on a stick keeps its thumb up
        // the wrist: radial (+) / ulnar (-) deviation, in the plane of the palm (fingers toward the index side)
        Joint(s > 0 ? Slot.LHand : Slot.RHand, QY(-s * pron) * QX(-Math.Clamp(wrist, -35, 22)));
        Hand(s, open, L, held != null);
        if (held != null)
        {
            Rlgl.PushMatrix();
            // the shaft's axis in the hand, solved with the finger angles (tools: grip solve): resting on the palm,
            // 3 cm to the palm side of the hand's centre line, across the palm at 34 degrees
            var gr = GripFor(HeldHandle);
            Rlgl.Translatef(-s * gr.Axis.X, gr.Axis.Y, gr.Axis.Z);
            Rlgl.Rotatef(gr.Tilt, 1, 0, 0);
            Rlgl.Rotatef(-s * gr.Yaw, 0, 1, 0);
            SolidHeld();   // a rigid shaft: never through the body holding it, other bodies or the floor
            bool sup = Gfx.Suppress; Gfx.Suppress = outerSuppress;
            held();
            Gfx.Suppress = sup;
            Rlgl.PopMatrix();
        }
        Rlgl.PopMatrix();
    }

    /// <summary>Palm + four three-jointed fingers + three-jointed thumb (metacarpal, proximal, distal).
    /// Origin at the wrist, fingers point -Y, palm faces the body (-s*X), index finger toward +Z.</summary>
    /// <summary>Power grip around a 2.8 cm shaft (a police lathi is specified at 2.5 cm across): joint angles of each
    /// finger (MCP, PIP, DIP; index..little) solved so every finger wraps the shaft with its flesh on the surface, and
    /// the shaft's axis in the hand frame (tools/blender/grip_solve.py).</summary>
    public static float[][] GripBend = { new[] { 30.5f, 68.9f, 55.1f }, new[] { 48.9f, 84.1f, 55.5f }, new[] { 59.7f, 80.6f, 50.1f }, new[] { 62.8f, 56.9f, 43.7f } };
    public static Vector3 GripAxis = new(0.0300f, -0.0822f, 0);
    public static float GripTilt = 33.9f, GripYaw = 0;

    /// <summary>A power grip fitted to the sculpted hand mesh for one handle thickness (Design/GripFit: every phalanx's
    /// skin on the handle's surface, the palm resting on it, no skin inside it; finger joints flexed in the measured
    /// power-grip pattern - PIP most, DIP coupled to it).</summary>
    public record Grip(float R, float[][] Bend, Vector3 Axis, float Tilt, float Yaw);
    public static readonly Grip[] Grips =
    {
        new Grip(0.014f, new[] { new[] { 20.0f, 52.8f, 42.2f }, new[] { 25.0f, 66.1f, 39.9f }, new[] { 20.5f, 62.2f, 49.8f }, new[] { 20.8f, 49.5f, 39.6f } }, new Vector3(0.0427f, -0.0950f, -0.0065f), 21.1f, 3.9f),
        new Grip(0.021f, new[] { new[] { 20.0f, 30.0f, 15.0f }, new[] { 20.0f, 37.2f, 28.1f }, new[] { 20.0f, 30.0f, 24.0f }, new[] { 20.0f, 30.0f, 15.0f } }, new Vector3(0.0502f, -0.0950f, -0.0352f), 25.0f, 7.4f),
        new Grip(0.022f, new[] { new[] { 20.8f, 32.9f, 16.4f }, new[] { 20.0f, 35.7f, 18.9f }, new[] { 20.0f, 31.8f, 25.4f }, new[] { 20.0f, 30.0f, 15.0f } }, new Vector3(0.0534f, -0.0950f, -0.0378f), 27.4f, 9.5f),
        new Grip(0.025f, new[] { new[] { 58.1f, 46.8f, 37.4f }, new[] { 22.0f, 30.8f, 18.0f }, new[] { 20.0f, 30.0f, 15.0f }, new[] { 20.0f, 107.8f, 68.0f } }, new Vector3(0.0530f, -0.0950f, -0.0477f), 27.0f, 18.6f),
    };
    /// <summary>Radius of the handle being held (set by the fighter while drawing; 0 = the lathi's).</summary>
    public static float HeldHandle;
    public static Grip GripFor(float r) => r <= 0 ? Grips[0] : Grips.OrderBy(g => MathF.Abs(g.R - r)).First();

    static void Hand(int s, float open, Look L, bool gripping)
    {
        int hb = s > 0 ? Skin.LHand : Skin.RHand;
        Grab(hb);
        bool prims = !MeshBody;
        var skin = Al(L.Skin);
        var knuckle = Al(U.Mul(L.Skin, 0.93f));
        float curl = BindHands ? 0 : gripping ? 0.92f : 1 - U.Clamp01(open);
        float rest = BindHands ? 0 : 1;
        if (prims)
        {
            Gfx.Box(V(0, -0.045f, -0.008f), V(0.032f, 0.085f, 0.074f), skin);                 // palm
            Gfx.Ellipsoid(V(-s * 0.006f, -0.04f, 0.014f), V(0.02f, 0.035f, 0.022f), skin);  // thenar pad
        }
        float[] bend = { 88, 100, 72 };
        bool grip = gripping && !BindHands;
        for (int f = 0; f < 4; f++)
        {
            Rlgl.PushMatrix();
            var fb = FingerBase[f];
            Rlgl.Translatef(-s * fb.X, fb.Y, fb.Z);
            Rlgl.Rotatef(grip ? 0 : Splay[f] * (1 - curl), 1, 0, 0);   // fingers lie in a relaxed fan when the hand opens
            if (prims) Gfx.Ball(V(0, 0, 0), 0.0105f, knuckle);
            for (int j = 0; j < 3; j++)
            {
                float a = grip ? (gripFitting ? GripBend[f][j] : GripFor(HeldHandle).Bend[f][j]) : bend[j] * curl + (j == 0 ? 8 : 10) * (1 - curl) * rest;
                Rlgl.Rotatef(-s * a, 0, 0, 1);
                Grab(hb + 1 + f * 3 + j);
                float l = FingerSeg[f][j];
                if (prims) Gfx.Box(V(0, -l / 2, 0), V(0.019f - j * 0.0015f, l + 0.004f, 0.0165f - j * 0.001f), j == 0 ? skin : knuckle);
                Rlgl.Translatef(0, -l, 0);
            }
            Rlgl.PopMatrix();
        }
        // thumb: angles solved so that in a fist the thumb's last two joints lie across the index and
        // middle fingers' middle phalanges (tools: thumb pose fit); open hand = the base body's rest thumb.
        // Gripping a shaft it closes the same way, over the shaft (measured: touching its surface)
        if (grip) curl = 1;
        Rlgl.PushMatrix();
        Rlgl.Translatef(-s * ThumbBase.X, ThumbBase.Y, ThumbBase.Z);
        Rlgl.Rotatef(-49 + 5.7f * curl, 1, 0, 0);
        Rlgl.Rotatef(-s * (25 + 2.8f * curl), 0, 0, 1);
        Grab(hb + 13);
        if (prims) Gfx.Box(V(0, -ThumbSeg[0] / 2, 0), V(0.021f, ThumbSeg[0], 0.021f), skin);
        Rlgl.Translatef(0, -ThumbSeg[0], 0);
        Rlgl.Rotatef(-s * 40.2f * curl, 0, 0, 1);
        Rlgl.Rotatef(60.6f * curl, 1, 0, 0);
        Grab(hb + 14);
        if (prims) Gfx.Box(V(0, -ThumbSeg[1] / 2, 0), V(0.019f, ThumbSeg[1], 0.019f), knuckle);
        Rlgl.Translatef(0, -ThumbSeg[1], 0);
        Rlgl.Rotatef(-s * (6 * rest * (1 - curl) + 40.8f * curl), 0, 0, 1);
        Grab(hb + 15);
        if (prims) Gfx.Box(V(0, -ThumbSeg[2] / 2, 0), V(0.017f, ThumbSeg[2], 0.017f), knuckle);
        Rlgl.PopMatrix();
    }

    // hand layout measured from the base body's hand (left hand; X is mirrored for the right)
    public static readonly Vector3[] FingerBase = { new(0, -0.0909f, 0.0202f), new(0, -0.0867f, 0), new(0, -0.0785f, -0.0205f), new(0, -0.0691f, -0.0401f) };
    static readonly float[] Splay = { 9.9f, 11.7f, 13.5f, 15.4f };
    public static readonly float[][] FingerSeg = { new[] { 0.0383f, 0.0249f, 0.0243f }, new[] { 0.0423f, 0.0299f, 0.0291f }, new[] { 0.0415f, 0.0284f, 0.0268f }, new[] { 0.0337f, 0.0205f, 0.0191f } };
    public static readonly Vector3 ThumbBase = new(0.0078f, -0.0189f, 0.0127f);
    public static readonly float[] ThumbSeg = { 0.0444f, 0.0382f, 0.0346f };
}

/// <summary>
/// Leg stabiliser, applied to the joint rotations actually drawn. Many things steer a leg in the same frame - the
/// animation, blends between movements, the reaction springs, the planted-foot IK, the limb collision solver, the
/// floor - and where two of them disagree from one frame to the next a joint can flick one way and straight back
/// (a shudder). Real joints cannot: a limb's direction of turn reverses only through slowing down. So a hip, knee or
/// ankle that turns round fast (over 20 deg/s both ways) for the second time within ~80 ms - back, forth, back -
/// is let move only slowly (12 deg/s) in the new direction until the old turn has died away (~40 ms). One fast
/// turn-round (a knee at heel strike, a kick's leg coming back) is movement and passes untouched.
/// </summary>
public sealed class JointFilter
{
    public float Now;
    /// <summary>Off while running freely on a captured stride: the capture's own fast knee turn-rounds (heel strike,
    /// toe-off) are its contact with the floor, and nothing else steers a running leg.</summary>
    public bool Off;
    float last = -9; bool has, advance, reset;
    readonly Quaternion[] q1 = new Quaternion[Slot.Count];
    readonly Vector3[] v1 = new Vector3[Slot.Count];
    float dt;
    public static int Reversals, Steps;
    public static List<string> Debug = Environment.GetEnvironmentVariable("LB_FILTERLOG") != null ? new() : null;
    readonly Vector3[] vout1 = new Vector3[Slot.Count], vout2 = new Vector3[Slot.Count], vlast = new Vector3[Slot.Count];
    readonly float[] lastRev = Enumerable.Repeat(-9f, Slot.Count).ToArray();
    const float Fast = 20f, Slow = 12f;     // deg/s
    static bool Leg(int s) => s is Slot.LThigh or Slot.LShin or Slot.LFoot or Slot.RThigh or Slot.RShin or Slot.RFoot;

    public void Begin()
    {
        dt = Now - last;
        reset = !has || dt > 1f || dt < 0;
        advance = dt > 1e-4f;
        last = Now; has = true;
    }

    static Vector3 Log(Quaternion d)
    {
        if (d.W < 0) d = -d;
        var ax = new Vector3(d.X, d.Y, d.Z); float s = ax.Length();
        if (s < 1e-7f) return Vector3.Zero;
        return ax / s * (2 * MathF.Atan2(s, d.W) * 180 / MathF.PI);
    }
    static Quaternion Exp(Vector3 v)
    {
        float a = v.Length(); if (a < 1e-7f) return Quaternion.Identity;
        return Quaternion.CreateFromAxisAngle(v / a, a * MathF.PI / 180);
    }

    public Quaternion Step(int slot, Quaternion q)
    {
        if (!Leg(slot)) return q;
        if (reset || Off) { q1[slot] = q; v1[slot] = Vector3.Zero; vlast[slot] = Vector3.Zero; return q; }
        if (!advance) return q1[slot];
        Steps++;
        var v = Log(Quaternion.Normalize(q * Quaternion.Inverse(q1[slot])));
        var vp = v1[slot];
        float a = v.Length() / dt, b = vp.Length() / dt;
        var vl = vlast[slot]; float c = vl.Length() / dt;
        bool reverses = a > Fast && ((b > Fast && Vector3.Dot(v, vp) < -0.3f * v.Length() * vp.Length())
                                     || (c > Fast && Vector3.Dot(v, vl) < -0.3f * v.Length() * vl.Length()));
        // one turn-round is movement (a knee straightening at heel strike, a kick's leg coming back); turning round
        // again within ~80 ms - back, forth, back - is a shudder (a running knee holds each way for 100 ms or more): that is what is held back
        bool clamp = reverses && Now - lastRev[slot] < 0.08f;
        if (reverses && !clamp) lastRev[slot] = Now;
        if (clamp)
        {
            v = v / v.Length() * (Slow * dt);
            Reversals++;
        }
        var o = Quaternion.Normalize(Exp(v) * q1[slot]);
        if (Debug != null)
        {
            var vo = Log(Quaternion.Normalize(o * Quaternion.Inverse(q1[slot])));
            bool R(Vector3 x, Vector3 y) => x.Length() > 1e-6f && y.Length() > 1e-6f && Vector3.Dot(x, y) < -0.3f * x.Length() * y.Length();
            if (R(vo, vout1[slot]) && R(vout1[slot], vout2[slot]) && vo.Length() / dt > 30 && vout1[slot].Length() / dt > 30)
                Debug.Add($"{Now:0.000} slot {slot} dt={dt:0.0000} out {vout2[slot].Length():0.00}/{vout1[slot].Length():0.00}/{vo.Length():0.00} raw {a * dt:0.00} prevmem {b * dt:0.00} clamp={clamp}");
            vout2[slot] = vout1[slot]; vout1[slot] = vo;
        }
        vlast[slot] = Log(Quaternion.Normalize(o * Quaternion.Inverse(q1[slot])));
        q1[slot] = o;
        // the turn it was making is remembered for a moment (decaying over ~40 ms, whatever the frame rate), so a
        // flick is held back over the next frames too, not just the first
        v1[slot] = clamp ? vp * MathF.Exp(-dt / 0.04f) : v;
        return o;
    }
}

