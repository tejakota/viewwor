using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>
/// Solid held weapons. A stick, pipe or bat is a rigid body gripped in the hand: it cannot pass through the head and
/// body of the man holding it, through other fighters, or through the floor. Every frame the shaft is tested against
/// capsules fitted to the skeleton (head, neck, shoulders, chest, hips, arms, legs) and the floor; where it would
/// enter one it is turned about the grip until it rests on the surface instead - the way a real stick slides along a
/// shoulder or glances off a body it strikes.
/// </summary>
public static partial class Rig
{
    /// <summary>The held item's shaft along its own +Z axis (from the grip): butt end, tip, radius (m). Set by the
    /// caller before <see cref="Draw"/>; null for items that are not long rigid shafts.</summary>
    public static (float z0, float z1, float r)? HeldShaft;

    /// <summary>A solid body part: an ellipsoid fitted to the sculpted mesh's own vertices for that bone, placed in the
    /// world (centre, three unit axes, semi-axes in metres).</summary>
    public struct Shape { public Vector3 C, X, Y, Z, Semi; public int Bone; }

    /// <summary>Other bodies the held item and the fists / feet must not pass through, set by the caller.</summary>
    public static readonly List<Shape> Obstacles = new();
    /// <summary>The arena's solid boxes (crates, racks, walls...) - limbs and held items rest against them too.</summary>
    public static List<(Vector3 min, Vector3 max)> Boxes = new(), PropBoxes = new();

    static float BoxesPen(Vector3 p, float r, out Vector3 n)
    {
        float worst = 0; n = Vector3.UnitY;
        foreach (var b in Boxes)
        {
            if (p.X < b.min.X - r || p.X > b.max.X + r || p.Z < b.min.Z - r || p.Z > b.max.Z + r || p.Y > b.max.Y + r) continue;
            float pen = Game.BoxPen(b, p, r, out var bn);
            if (pen > worst) { worst = pen; n = bn; }
        }
        return worst;
    }

    // per bone: ellipsoid in the bone's own frame (centre, axes as rows of a rotation, semi-axes), fitted to the mesh
    static (Vector3 c, Matrix4x4 axes, Vector3 semi)?[] fit;

    /// <summary>Fits one ellipsoid per bone to the body mesh in its bind pose: the vertices each bone mainly moves, in
    /// that bone's frame, principal axes from their covariance, extent from the 1st-99th percentile along each axis.
    /// The head's covers the skull, face, nose and jaw; the hands' (all finger bones together) the whole hand.</summary>
    static void Fit()
    {
        fit = new (Vector3, Matrix4x4, Vector3)?[Skin.BoneCount];
        if (Skin.Parts == null || !Skin.Parts.TryGetValue("body", out var body)) { Raylib.TraceLog(TraceLogLevel.Warning, "LASTBELL: no body mesh for solid shapes"); return; }
        var bind = new Matrix4x4[Skin.BoneCount];
        // from a clean transform: this can run in the middle of drawing, with a camera loaded
        Rlgl.PushMatrix(); Rlgl.LoadIdentity();
        Capture(new Look(), bind, aPose: true);
        Rlgl.PopMatrix();
        var inv = new Matrix4x4[Skin.BoneCount];
        for (int b = 0; b < Skin.BoneCount; b++) Matrix4x4.Invert(bind[b], out inv[b]);
        int Group(int b) => b >= Skin.LHand && b < Skin.LHand + 16 ? Skin.LHand : b >= Skin.RHand && b < Skin.RHand + 16 ? Skin.RHand : b;
        var pts = new List<Vector3>[Skin.BoneCount];
        for (int v = 0; v < body.Pos.Length; v++)
        {
            int bi = 0; float bw = -1;
            for (int k = 0; k < 4; k++) if (body.W[v * 4 + k] > bw) { bw = body.W[v * 4 + k]; bi = body.Bone[v * 4 + k]; }
            int g = Group(bi);
            (pts[g] ??= new()).Add(Vector3.Transform(body.Pos[v], inv[g]));
        }
        for (int b = 0; b < Skin.BoneCount; b++)
        {
            var P = pts[b];
            if (P == null || P.Count < 20) continue;
            var mean = Vector3.Zero; foreach (var q in P) mean += q; mean /= P.Count;
            // covariance and its eigenvectors (Jacobi)
            var A = new double[3, 3];
            foreach (var q in P) { var d = q - mean; double[] x = { d.X, d.Y, d.Z }; for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) A[i, j] += x[i] * x[j]; }
            var V = Jacobi(A);
            var ax = new[] { new Vector3((float)V[0, 0], (float)V[1, 0], (float)V[2, 0]), new Vector3((float)V[0, 1], (float)V[1, 1], (float)V[2, 1]), new Vector3((float)V[0, 2], (float)V[1, 2], (float)V[2, 2]) };
            var lo = new float[3]; var hi = new float[3];
            for (int k = 0; k < 3; k++)
            {
                var proj = P.Select(q => Vector3.Dot(q - mean, ax[k])).OrderBy(x => x).ToArray();
                lo[k] = proj[(int)(proj.Length * 0.005f)]; hi[k] = proj[(int)(proj.Length * 0.995f) - 1];
            }
            var c = mean + ax[0] * (lo[0] + hi[0]) / 2 + ax[1] * (lo[1] + hi[1]) / 2 + ax[2] * (lo[2] + hi[2]) / 2;
            var semi = new Vector3((hi[0] - lo[0]) / 2, (hi[1] - lo[1]) / 2, (hi[2] - lo[2]) / 2);
            // grow it until it encloses 99 % of the part's vertices (the flesh, face and nose included)
            var us = P.Select(q => { var d = q - c; return new Vector3(Vector3.Dot(d, ax[0]) / semi.X, Vector3.Dot(d, ax[1]) / semi.Y, Vector3.Dot(d, ax[2]) / semi.Z).Length(); }).OrderBy(x => x).ToArray();
            semi *= us[(int)(us.Length * 0.99f) - 1];
            var R = new Matrix4x4(ax[0].X, ax[0].Y, ax[0].Z, 0, ax[1].X, ax[1].Y, ax[1].Z, 0, ax[2].X, ax[2].Y, ax[2].Z, 0, 0, 0, 0, 1);
            fit[b] = (c, R, semi);
            int outside = P.Count(q => { var d = q - c; var u = new Vector3(Vector3.Dot(d, ax[0]) / semi.X, Vector3.Dot(d, ax[1]) / semi.Y, Vector3.Dot(d, ax[2]) / semi.Z); return u.Length() > 1.02f; });
            Raylib.TraceLog(TraceLogLevel.Info, $"LASTBELL: shape bone {b}: {P.Count} verts, semi {semi.X:0.000} {semi.Y:0.000} {semi.Z:0.000}, {100f * outside / P.Count:0.0}% outside");
        }
    }

    static double[,] Jacobi(double[,] a)
    {
        var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        for (int sweep = 0; sweep < 30; sweep++)
            for (int p = 0; p < 2; p++)
                for (int q = p + 1; q < 3; q++)
                {
                    if (Math.Abs(a[p, q]) < 1e-12) continue;
                    double th = 0.5 * Math.Atan2(2 * a[p, q], a[q, q] - a[p, p]), c = Math.Cos(th), s = Math.Sin(th);
                    for (int k = 0; k < 3; k++) { double akp = a[k, p], akq = a[k, q]; a[k, p] = c * akp - s * akq; a[k, q] = s * akp + c * akq; }
                    for (int k = 0; k < 3; k++) { double apk = a[p, k], aqk = a[q, k]; a[p, k] = c * apk - s * aqk; a[q, k] = s * apk + c * aqk; }
                    for (int k = 0; k < 3; k++) { double vkp = v[k, p], vkq = v[k, q]; v[k, p] = c * vkp - s * vkq; v[k, q] = s * vkp + c * vkq; }
                }
        return v;
    }

    /// <summary>How far a point (with a radius) is inside a shape, and the way out (world). 0 if outside.</summary>
    public static float Inside(in Shape sh, Vector3 p, float r, out Vector3 outDir)
    {
        var d = p - sh.C;
        var l = new Vector3(Vector3.Dot(d, sh.X), Vector3.Dot(d, sh.Y), Vector3.Dot(d, sh.Z));
        var semi = sh.Semi + new Vector3(r);
        var u = l / semi; float s = u.Length();
        outDir = default;
        if (s >= 1) return 0;
        var g = l / (semi * semi);                                   // gradient: the outward normal
        var n = sh.X * g.X + sh.Y * g.Y + sh.Z * g.Z;
        outDir = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : sh.Y;
        float depth = s < 1e-4f ? MathF.Min(semi.X, MathF.Min(semi.Y, semi.Z)) : l.Length() * (1 / s - 1);
        return depth;
    }

    public static (float z0, float z1, float r)? ShaftOf(ItemKind k) => k switch
    {
        ItemKind.Lathi => (-0.25f, 1.3f, 0.016f),
        ItemKind.Pipe => (-0.12f, 0.97f, 0.022f),
        ItemKind.Plank => (-0.12f, 0.88f, 0.05f),
        ItemKind.Bat => (-0.1f, 0.85f, 0.05f),
        ItemKind.Shovel => (-0.15f, 1.15f, 0.04f),
        _ => null
    };

    static float passScale = 1, passFloor;
    static readonly bool traceShaft = Environment.GetEnvironmentVariable("LB_TRACE_SHAFT") != null;
    /// <summary>For checking: how deep the shaft went into a body before / after it was cleared (m), last draw and
    /// the worst seen since <see cref="ResetHeldStats"/>.</summary>
    public static float HeldPenBefore, HeldPenAfter, WorstHeldPenBefore, WorstHeldPenAfter;
    public static int HeldChecks;
    public static string HeldWhat = "", WorstHeldWhat = "";
    public static void ResetHeldStats() { WorstHeldPenBefore = WorstHeldPenAfter = 0; HeldChecks = 0; }
    static readonly List<Shape> self = new();

    static readonly int[] solidBones = { Skin.Head, Skin.Neck, Skin.Chest, Skin.Abd, Skin.Pelvis, Skin.LUp, Skin.RUp, Skin.LFore, Skin.RFore,
        Skin.LHand, Skin.RHand, Skin.LThigh, Skin.RThigh, Skin.LShin, Skin.RShin, Skin.LFoot, Skin.RFoot };

    /// <summary>A body's solid parts placed in the world from its bone frames. holdingRight leaves out the gripping
    /// forearm and hand.</summary>
    public static void BodyShapes(Matrix4x4[] m, float scale, List<Shape> list, bool holdingRight)
    {
        if (fit == null) Fit();
        foreach (int b in solidBones)
        {
            if (holdingRight && (b == Skin.RFore || b == Skin.RHand)) continue;
            if (fit[b] is not { } f) continue;
            var bm = m[b];
            var C = Vector3.Transform(f.c, bm);
            Vector3 Ax(int row)
            {
                var a = row == 0 ? new Vector3(f.axes.M11, f.axes.M12, f.axes.M13) : row == 1 ? new Vector3(f.axes.M21, f.axes.M22, f.axes.M23) : new Vector3(f.axes.M31, f.axes.M32, f.axes.M33);
                return Vector3.Normalize(Vector3.TransformNormal(a, bm));
            }
            list.Add(new Shape { C = C, X = Ax(0), Y = Ax(1), Z = Ax(2), Semi = f.semi * scale, Bone = b });
        }
    }

    /// <summary>As above, with the hands as the fists they are in a fight. (The fitted shape is an open hand's: it goes
    /// 5 cm past the knuckles, and a guard was held off, or a blow stopped, that far from anything.)</summary>
    public static void FightShapes(Matrix4x4[] m, float scale, List<Shape> list)
    {
        int from = list.Count; BodyShapes(m, scale, list, false);
        if (!Phys.On || !Phys.LimbGuard) return;
        for (int i = from; i < list.Count; i++)
            if (list[i].Bone is Skin.LHand or Skin.RHand)
            {
                var s = list[i]; s.C = Vector3.Transform(new Vector3(0, -0.075f, 0), m[s.Bone]); s.Semi = new Vector3(0.048f * scale); list[i] = s;
            }
    }

    /// <summary>Only some bones' shapes (bone frames in world).</summary>
    public static void BodyShapes(Matrix4x4[] m, float scale, List<Shape> list, int[] bones)
    {
        if (fit == null) Fit();
        foreach (int b in bones)
        {
            if (fit[b] is not { } f) continue;
            var bm = m[b];
            Vector3 Ax(int row)
            {
                var a = row == 0 ? new Vector3(f.axes.M11, f.axes.M12, f.axes.M13) : row == 1 ? new Vector3(f.axes.M21, f.axes.M22, f.axes.M23) : new Vector3(f.axes.M31, f.axes.M32, f.axes.M33);
                return Vector3.Normalize(Vector3.TransformNormal(a, bm));
            }
            list.Add(new Shape { C = Vector3.Transform(f.c, bm), X = Ax(0), Y = Ax(1), Z = Ax(2), Semi = f.semi * scale, Bone = b });
        }
    }

    /// <summary>A body part as a row of spheres along its long axis (radius: the mean of the two short semi-axes,
    /// trimmed 10 % - the fit encloses 99 % of the skin).</summary>
    public static void ToBalls(in Shape s, List<(Vector3 c, float r, int bone)> outList)
    {
        Vector3 ax; float sl, r; var e = s.Semi;
        if (e.X >= e.Y && e.X >= e.Z) { ax = s.X; sl = e.X; r = (e.Y + e.Z) * 0.5f; }
        else if (e.Y >= e.Z) { ax = s.Y; sl = e.Y; r = (e.X + e.Z) * 0.5f; }
        else { ax = s.Z; sl = e.Z; r = (e.X + e.Y) * 0.5f; }
        r *= 0.9f; sl *= 0.95f;
        float half = MathF.Max(0, sl - r);
        int n = Math.Max(1, (int)MathF.Ceiling(2 * half / MathF.Max(0.03f, r)) + 1);
        for (int i = 0; i < n; i++)
        {
            float t = n == 1 ? 0 : -half + 2 * half * i / (n - 1);
            outList.Add((s.C + ax * t, r, s.Bone));
        }
    }

    static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a; float l2 = ab.LengthSquared();
        if (l2 < 1e-8f) return a;
        return a + ab * Math.Clamp(Vector3.Dot(p - a, ab) / l2, 0, 1);
    }

    /// <summary>The rotation (in the item's own frame) that keeps the shaft out of every body and the floor.</summary>
    static Quaternion ClearShaft(Matrix4x4 item, (float z0, float z1, float r) sh)
    {
        // rigid frame of the item (the matrix also carries the fighter's scale)
        var ax = new Vector3(item.M31, item.M32, item.M33);
        float sc = ax.Length();
        if (sc < 1e-5f) return Quaternion.Identity;
        var rot = item; rot.M41 = rot.M42 = rot.M43 = 0;
        var rx = new Vector3(rot.M11, rot.M12, rot.M13); var ry = new Vector3(rot.M21, rot.M22, rot.M23);
        rot.M11 /= rx.Length(); rot.M12 /= rx.Length(); rot.M13 /= rx.Length();
        float ly = ry.Length(); rot.M21 /= ly; rot.M22 /= ly; rot.M23 /= ly;
        rot.M31 /= sc; rot.M32 /= sc; rot.M33 /= sc;
        var qItem = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rot));
        var grip = new Vector3(item.M41, item.M42, item.M43);
        var dir0 = Vector3.Normalize(ax);
        float rad = sh.r * sc;

        // deepest point of the shaft inside anything (own body, other bodies, crates and walls, the floor) for a turn q
        float Worst(Quaternion q, out Vector3 wp, out Vector3 wn, out string what)
        {
            var dir = Vector3.Transform(dir0, q);
            float worst = 0; Vector3 p0 = default, n0 = default; string w0 = "";
            for (float z = sh.z0; z <= sh.z1 + 1e-4f; z += 0.025f)
            {
                if (MathF.Abs(z) < 0.06f) continue;             // inside the fist
                var p = grip + dir * (z * sc);
                foreach (var body in self) { float pen = Inside(body, p, rad, out var n); if (pen > worst) { worst = pen; p0 = p; n0 = n; w0 = "own " + Skin.BoneNames[body.Bone]; } }
                foreach (var body in Obstacles) { float pen = Inside(body, p, rad, out var n); if (pen > worst) { worst = pen; p0 = p; n0 = n; w0 = "other " + Skin.BoneNames[body.Bone]; } }
                float bp = BoxesPen(p, rad, out var bn);                // crates, walls
                if (bp > worst) { worst = bp; p0 = p; n0 = bn; w0 = "box"; }
                float fp = passFloor + rad - p.Y;                  // the floor
                if (fp > worst) { worst = fp; p0 = p; n0 = Vector3.UnitY; w0 = "floor"; }
            }
            wp = p0; wn = n0; what = w0; return worst;
        }
        var q = Quaternion.Identity;   // extra world rotation about the grip
        var bestQ = q; float bestWorst = float.MaxValue; string bestWhat = "";
        for (int it = 0; it <= 30; it++)
        {
            float worst = Worst(q, out var wp, out var wn, out var what);
            if (it == 0) HeldPenBefore = MathF.Max(0, worst);
            if (worst < bestWorst) { bestWorst = worst; bestQ = q; bestWhat = what; }   // never keep a turn that made it worse
            if (worst < 0.003f) break;
            var arm = wp - grip; float al = arm.Length();
            var axis = Vector3.Cross(arm, wn);
            if (al < 1e-4f || axis.LengthSquared() < 1e-8f) break;
            float ang = MathF.Atan2(worst + 0.004f, al);
            q = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), ang) * q);
        }
        if (bestWorst > 0.005f)
        {
            // pinned (e.g. between the thigh and the floor): the wrist turns the stick the least way that frees it
            var u = Vector3.Normalize(Vector3.Cross(dir0, MathF.Abs(dir0.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            var v = Vector3.Cross(dir0, u);
            bool done = false;
            for (int deg = 8; deg <= 120 && !done; deg += 8)
                for (int k = 0; k < 16; k++)
                {
                    float a = k * MathF.PI / 8;
                    var axis = u * MathF.Cos(a) + v * MathF.Sin(a);
                    var qc = Quaternion.CreateFromAxisAngle(axis, deg * MathF.PI / 180);
                    float w = Worst(qc, out _, out _, out var what);
                    if (w < bestWorst - 1e-4f) { bestWorst = w; bestQ = qc; bestWhat = what; }
                    if (w < 0.003f) { done = true; break; }
                }
        }
        q = bestQ; HeldPenAfter = MathF.Max(0, bestWorst); HeldWhat = bestWhat;
        if (traceShaft)
            Raylib.TraceLog(TraceLogLevel.Info, $"LASTBELL: shaft t={Sfx.Clock:0.000} before={HeldPenBefore:0.000} after={HeldPenAfter:0.000} turn={2 * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0, 1)) * 57.3f:0} what={bestWhat}");
        if (q.W > 0.99999f) return Quaternion.Identity;
        // the same rotation expressed in the item's frame
        return Quaternion.Normalize(Quaternion.Conjugate(qItem) * q * qItem);
    }

    static readonly Matrix4x4[] lb = new Matrix4x4[Skin.BoneCount], wb = new Matrix4x4[Skin.BoneCount];
    static readonly int[][] limbBones = { new[] { Skin.LUp, Skin.LFore, Skin.LHand }, new[] { Skin.RUp, Skin.RFore, Skin.RHand },
        new[] { Skin.LThigh, Skin.LShin, Skin.LFoot }, new[] { Skin.RThigh, Skin.RShin, Skin.RFoot } };
    static readonly List<Shape> limbShapes = new();
    static readonly List<(Vector3 c, float r, int bone)> limbBalls = new();
    /// <summary>The pose as last drawn (after floor contact and limb collisions).</summary>
    public static Pose LastPose;
    public static float LimbPenBefore, WorstLimbPenBefore, WorstLimbPenAfter;
    /// <summary>Test counters: limb solves run (a limb was in another body), and how many still left one more than 3 cm in.</summary>
    public static int LimbSolves, LimbLeft3;
    public static readonly Dictionary<string, int> LimbLeftWhat = new();
    public static string WorstLimbNote = "", LimbWho = "", LimbWhat = "";

    /// <summary>Arms and legs are solid too, along their whole length: where a fist, forearm, elbow, foot or shin would
    /// end inside another body (a punch or kick landing, guards meeting, feet stepping in close), the shoulder / elbow
    /// or hip / knee moves just enough for it to rest on the surface.</summary>
    /// <summary>Limb collision against <see cref="Obstacles"/> for a pose already placed on the floor.</summary>
    public static Pose SolveLimbs(Pose p, Look L, Vector3 pos, float facing, float scale) => SolidLimbs(p, L, pos, facing, scale, null);
    /// <summary>As SolveLimbs, warm-started: <paramref name="warm"/> holds the correction this body's limbs needed
    /// last frame (14 angles) and is updated with this frame's. Bodies move little in 1/60 s, so last frame's answer
    /// usually clears the limb at once instead of being searched for again from scratch (the solver was 85% of the
    /// game logic's time in the autopilot fights).</summary>
    public static Pose SolveLimbs(Pose p, Look L, Vector3 pos, float facing, float scale, float[] warm) => SolidLimbs(p, L, pos, facing, scale, warm);
    /// <summary>Set when the last SolveLimbs changed the pose (a limb was in something).</summary>
    public static bool LimbsMoved;
    /// <summary>A leg (2 left, 3 right) whose IK the solver must leave on: it is being steered onto a target (a kick
    /// landing), and letting go of it would throw the foot back to where the clip alone has it.</summary>
    public static int HoldLimb = -1;
    public static void GetLimbs(in Pose q, float[] o)
    {
        o[0] = q.LShP; o[1] = q.LShR; o[2] = q.LShY; o[3] = q.LElb; o[4] = q.RShP; o[5] = q.RShR; o[6] = q.RShY; o[7] = q.RElb;
        o[8] = q.LHipP; o[9] = q.LHipR; o[10] = q.LKnee; o[11] = q.RHipP; o[12] = q.RHipR; o[13] = q.RKnee;
    }
    public static Pose AddLimbs(Pose q, float[] d, float k)
    {
        q.LShP += d[0] * k; q.LShR += d[1] * k; q.LShY += d[2] * k; q.LElb = MathF.Max(0, q.LElb + d[3] * k);
        q.RShP += d[4] * k; q.RShR += d[5] * k; q.RShY += d[6] * k; q.RElb = MathF.Max(0, q.RElb + d[7] * k);
        q.LHipP += d[8] * k; q.LHipR += d[9] * k; q.LKnee = MathF.Max(0, q.LKnee + d[10] * k);
        q.RHipP += d[11] * k; q.RHipR += d[12] * k; q.RKnee = MathF.Max(0, q.RKnee + d[13] * k);
        return q;
    }
    static readonly float[] limbA = new float[14], limbB = new float[14];
    /// <summary>Skeleton checks the limb solver may still make this frame (reset by Game.SolveContacts). When a
    /// crowd presses together the search could take ~170 checks per man per frame - a hitch; past the budget a body
    /// keeps last frame's correction and the search goes on next frame.</summary>
    public static int EvalBudget = int.MaxValue;
    public static readonly int EvalBudgetPerFrame = int.TryParse(Environment.GetEnvironmentVariable("LB_EVAL_BUDGET"), out var eb) ? eb : 160;
    /// <summary>For before/after timing only (LB_SOLVER_OLD=1): no warm start, no budget.</summary>
    public static readonly bool SolverOld = Environment.GetEnvironmentVariable("LB_SOLVER_OLD") != null;
    static readonly Pose[] candBuf = new Pose[8];

    static Pose SolidLimbs(Pose p, Look L, Vector3 pos, float facing, float scale, float[] warm)
    {
        var orig = p;
        bool nearBox = false;
        foreach (var b in Boxes) if (pos.X > b.min.X - 1.6f && pos.X < b.max.X + 1.6f && pos.Z > b.min.Z - 1.6f && pos.Z < b.max.Z + 1.6f) { nearBox = true; break; }
        if (Obstacles.Count == 0 && !nearBox) { if (warm != null) Array.Clear(warm); return p; }
        var world = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(facing) * Matrix4x4.CreateTranslation(pos);
        var fist = new Vector3(0, -0.085f, 0); var foot = new Vector3(0, -0.05f, 0.075f);
        float Pen(Vector3 pt, float r)
        {
            float worst = 0;
            foreach (var sh in Obstacles) { float d = Inside(sh, pt, r * scale, out _); if (d > worst) { worst = d; LimbWhat = Skin.BoneNames[sh.Bone]; } }
            float bx = BoxesPen(pt, r * scale, out _); if (bx > worst) { worst = bx; LimbWhat = "box"; }
            return worst;
        }
        // penetration of each whole limb for a pose: 0 left arm, 1 right arm, 2 left leg, 3 right leg - every part of
        // it (upper arm, forearm, hand / thigh, shin, foot) as the same spheres the bodies are kept apart with
        float[] Eval(in Pose q)
        {
            EvalBudget--;
            Measure(q, L, lb);
            for (int i = 0; i < limbBones.Length; i++) for (int j = 0; j < 3; j++) { int b = limbBones[i][j]; wb[b] = lb[b] * world; }
            var res = new float[4];
            for (int i = 0; i < 4; i++)
            {
                limbShapes.Clear(); limbBalls.Clear();
                BodyShapes(wb, scale, limbShapes, limbBones[i]);
                foreach (var sh in limbShapes) ToBalls(sh, limbBalls);
                float w = 0;
                foreach (var (c, r, _) in limbBalls) w = MathF.Max(w, Pen(c, r / scale));
                res[i] = w;
            }
            return res;
        }
        var pen = Eval(p);
        float first = pen.Max();
        LimbPenBefore = first; WorstLimbPenBefore = MathF.Max(WorstLimbPenBefore, first);
        if (first < 0.004f) { if (warm != null) for (int i = 0; i < warm.Length; i++) warm[i] *= 0.5f; return p; }
        LimbsMoved = true;
        // warm start: last frame's correction (it fades when it is no longer needed)
        bool hasWarm = false;
        if (warm != null && !SolverOld) foreach (var w0 in warm) if (MathF.Abs(w0) > 0.05f) { hasWarm = true; break; }
        if (hasWarm)
        {
            var pw = AddLimbs(p, warm, 1);
            var ew = Eval(pw);
            if (ew.Max() < first) { p = pw; pen = ew; }
        }
        // each step tries every natural way of moving the limb and keeps the one that clears it most (joint ranges:
        // shoulder pitch -20..170, abduction -10..100, rotation -60..60, elbow 0..150; hip pitch -25..110,
        // abduction -10..45, knee 0..140)
        for (int it = 0; it < 24; it++)
        {
            if (EvalBudget <= 0) break;     // out of this frame's budget: what was found so far stands
            int limb = Array.IndexOf(pen, pen.Max());
            if (pen[limb] < 0.004f) break;
            float step = Math.Clamp(pen[limb] / (0.4f * scale) * 57.3f * 1.3f, 3, 30);
            // a planted leg that is in another body: the leg is let go of its plant so it can move out
            if (limb >= 2 && limb != HoldLimb && p.IK != null && (limb == 2 ? p.IK.LW : p.IK.RW) > 0)
            {
                var k = new LegIK { LThigh = p.IK.LThigh, LShin = p.IK.LShin, LFoot = p.IK.LFoot, RThigh = p.IK.RThigh, RShin = p.IK.RShin, RFoot = p.IK.RFoot, LW = p.IK.LW, RW = p.IK.RW };
                if (limb == 2) k.LW = 0; else k.RW = 0;
                p.IK = k; pen = Eval(p);
            }
            int nc = 0;
            Pose c0;
            if (limb == 0)
            {
                c0 = p; c0.LElb = MathF.Min(150, p.LElb + step); candBuf[nc++] = c0;
                c0 = p; c0.LShP = MathF.Max(-20, p.LShP - step); candBuf[nc++] = c0; c0 = p; c0.LShP = MathF.Min(170, p.LShP + step); candBuf[nc++] = c0;
                c0 = p; c0.LShR = MathF.Min(100, p.LShR + step); candBuf[nc++] = c0; c0 = p; c0.LShR = MathF.Max(-10, p.LShR - step); candBuf[nc++] = c0;
                c0 = p; c0.LShY = MathF.Min(60, p.LShY + step); candBuf[nc++] = c0; c0 = p; c0.LShY = MathF.Max(-60, p.LShY - step); candBuf[nc++] = c0;
            }
            else if (limb == 1)
            {
                c0 = p; c0.RElb = MathF.Min(150, p.RElb + step); candBuf[nc++] = c0;
                c0 = p; c0.RShP = MathF.Max(-20, p.RShP - step); candBuf[nc++] = c0; c0 = p; c0.RShP = MathF.Min(170, p.RShP + step); candBuf[nc++] = c0;
                c0 = p; c0.RShR = MathF.Min(100, p.RShR + step); candBuf[nc++] = c0; c0 = p; c0.RShR = MathF.Max(-10, p.RShR - step); candBuf[nc++] = c0;
                c0 = p; c0.RShY = MathF.Min(60, p.RShY + step); candBuf[nc++] = c0; c0 = p; c0.RShY = MathF.Max(-60, p.RShY - step); candBuf[nc++] = c0;
            }
            else if (limb == 2)
            {
                c0 = p; c0.LKnee = MathF.Min(140, p.LKnee + step); candBuf[nc++] = c0;
                c0 = p; c0.LHipP = MathF.Max(-25, p.LHipP - step); candBuf[nc++] = c0; c0 = p; c0.LHipP = MathF.Min(110, p.LHipP + step); candBuf[nc++] = c0;
                c0 = p; c0.LHipR = MathF.Min(45, p.LHipR + step); candBuf[nc++] = c0; c0 = p; c0.LHipR = MathF.Max(-10, p.LHipR - step); candBuf[nc++] = c0;
            }
            else
            {
                c0 = p; c0.RKnee = MathF.Min(140, p.RKnee + step); candBuf[nc++] = c0;
                c0 = p; c0.RHipP = MathF.Max(-25, p.RHipP - step); candBuf[nc++] = c0; c0 = p; c0.RHipP = MathF.Min(110, p.RHipP + step); candBuf[nc++] = c0;
                c0 = p; c0.RHipR = MathF.Min(45, p.RHipR + step); candBuf[nc++] = c0; c0 = p; c0.RHipR = MathF.Max(-10, p.RHipR - step); candBuf[nc++] = c0;
            }
            Pose bestP = p; float[] bestPen = pen; float bestScore = pen.Max(); bool improved = false;
            for (int ci = 0; ci < nc; ci++)
            {
                var c = candBuf[ci];
                var e = Eval(c);
                float sc = e.Max();
                if (sc < bestScore - 1e-4f) { bestScore = sc; bestP = c; bestPen = e; improved = true; }
            }
            if (!improved) break;   // nothing helps any more
            p = bestP; pen = bestPen;
        }
        if (warm != null)
        {   // remember this frame's correction for the next
            GetLimbs(orig, limbA); GetLimbs(p, limbB);
            for (int i2 = 0; i2 < 14; i2++) warm[i2] = limbB[i2] - limbA[i2];
        }
        float left = pen.Max();
        LimbSolves++;
        if (left > 0.03f)
        {
            LimbLeft3++;
            int wl0 = Array.IndexOf(pen, left);
            string k = new[] { "L arm", "R arm", "L leg", "R leg" }[wl0] + " of a " + LimbWho + " into " + LimbWhat;
            LimbLeftWhat[k] = LimbLeftWhat.GetValueOrDefault(k) + 1;
        }
        if (left > WorstLimbPenAfter && left > 0.004f)
        {
            int wl = Array.IndexOf(pen, left); LimbWhat = "";
            Measure(p, L, lb);
            for (int j = 0; j < 3; j++) { int b = limbBones[wl][j]; wb[b] = lb[b] * world; }
            limbShapes.Clear(); limbBalls.Clear(); BodyShapes(wb, scale, limbShapes, limbBones[wl]);
            foreach (var sh in limbShapes) ToBalls(sh, limbBalls);
            float ww = 0; string wwhat = "";
            foreach (var (c, r, bone) in limbBalls) { float d = Pen(c, r / scale); if (d > ww) { ww = d; wwhat = Skin.BoneNames[bone] + " into " + LimbWhat; } }
            LimbWhat = wwhat;
        }
        if (left > WorstLimbPenAfter)
            WorstLimbNote = $"{LimbWho}, {LimbWhat}: L fist {pen[0]:0.00} R fist {pen[1]:0.00} L foot {pen[2]:0.00} R foot {pen[3]:0.00}; elb {p.LElb:0}/{p.RElb:0} sh {p.LShP:0}/{p.RShP:0} at {Sfx.Clock:0.0}s";
        WorstLimbPenAfter = MathF.Max(WorstLimbPenAfter, left);
        return p;
    }

    /// <summary>For before/after comparisons only (LB_NO_SOLID=1): held items pass through bodies as they used to.</summary>
    static readonly bool solidOff = Environment.GetEnvironmentVariable("LB_NO_SOLID") != null;

    static void SolidHeld()
    {
        if (solidOff || HeldShaft is not { } sh || cap == null) return;
        self.Clear();
        BodyShapes(cap, passScale, self, true);
        var m = Matrix4x4.Transpose(Rlgl.GetMatrixTransform());
        if (Environment.GetEnvironmentVariable("DEBUG_HELD") != null)
        {
            var g = new Vector3(m.M41, m.M42, m.M43); var hd = self.First(x => x.Bone == Skin.Head);
            var butt = Vector3.Transform(new Vector3(0, 0, -0.2f), m);
            Raylib.TraceLog(TraceLogLevel.Info, $"LASTBELL: held dbg shapes={self.Count} grip=({g.X:0.00},{g.Y:0.00},{g.Z:0.00}) butt=({butt.X:0.00},{butt.Y:0.00},{butt.Z:0.00}) head=({hd.C.X:0.00},{hd.C.Y:0.00},{hd.C.Z:0.00}) semi={hd.Semi} pen={Inside(hd, butt, 0.028f, out _):0.000}");
        }
        var q = ClearShaft(m, sh);
        HeldChecks++;
        WorstHeldPenBefore = MathF.Max(WorstHeldPenBefore, HeldPenBefore);
        if (HeldPenAfter > WorstHeldPenAfter) { WorstHeldPenAfter = HeldPenAfter; WorstHeldWhat = $"{HeldWhat} at {Sfx.Clock:0.0}s"; }
        if (q == Quaternion.Identity) return;
        if (q.W < 0) q = -q;
        float w = Math.Clamp(q.W, -1f, 1f), sn = MathF.Sqrt(1 - w * w);
        if (sn < 1e-5f) return;
        Rlgl.Rotatef(2 * MathF.Acos(w) * 57.29578f, q.X / sn, q.Y / sn, q.Z / sn);
    }
}
