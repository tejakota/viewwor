using System.Numerics;

namespace Viewwor;

/// <summary>
/// Dev tool (GRIP_FIT=1 with --gallery): fits the power grip on the game's own skeleton. For a handle of radius r it
/// solves the twelve finger joint angles (MCP, PIP, DIP of each finger, within their ranges) and the handle's axis
/// in the hand (position, tilt, yaw) so that
///   - along each finger, from the middle of its first phalanx to the tip, the finger's centre line stays at
///     r + half the finger's thickness from the axis (the flesh lies on the handle, all the way round),
///   - the handle rests on the palm (the palm's surface at the axis distance r), and
///   - nothing comes nearer than that (no finger or palm inside the handle).
/// Prints the fitted values for Rig.Grips.
/// </summary>
public static class GripFit
{
    static readonly Matrix4x4[] bones = new Matrix4x4[Skin.BoneCount];
    // finger half-thickness (m), index .. little (base body's fingers ~1.9 / 1.9 / 1.8 / 1.6 cm across)
    static readonly float[] half = { 0.0095f, 0.0095f, 0.009f, 0.008f };

    public static void Run(Look L, float r, string label)
    {
        Rig.gripFitting = true;
        var p = new Pose();
        var x = new float[17];
        // start: the current grip
        for (int f = 0; f < 4; f++) { x[f * 3] = 50; x[f * 3 + 1] = 80; x[f * 3 + 2] = 50; }
        x[12] = 0.02f + r; x[13] = -0.082f; x[14] = 0; x[15] = 30; x[16] = 0;
        float E(float[] v) => Error(L, p, v, r, out _);
        float best = E(x);
        float[] step = { 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 0.004f, 0.004f, 0.004f, 5, 5 };
        for (int round = 0; round < 60; round++)
        {
            bool any = false;
            for (int i = 0; i < x.Length; i++)
                foreach (float sgn in new[] { 1f, -1f })
                {
                    var y = (float[])x.Clone(); y[i] += sgn * step[i];
                    if (i < 12 && i % 3 == 1) y[i + 1] += sgn * step[i] * 0.65f;   // the DIP follows the PIP
                    Clamp(y);
                    float e = E(y);
                    if (e < best - 1e-9f) { best = e; x = y; any = true; }
                }
            if (!any) { for (int i = 0; i < step.Length; i++) step[i] *= 0.6f; if (step[0] < 0.2f) break; }
        }
        Clamp(x);
        Error(L, p, x, r, out string report);
        Console.WriteLine($"GRIP {label} r={r * 100:0.0} cm  error {best:0.000000}\n{report}");
        Console.WriteLine($"  new Grip({r}f, new[] {{ new[] {{ {x[0]:0.0}f, {x[1]:0.0}f, {x[2]:0.0}f }}, new[] {{ {x[3]:0.0}f, {x[4]:0.0}f, {x[5]:0.0}f }}, new[] {{ {x[6]:0.0}f, {x[7]:0.0}f, {x[8]:0.0}f }}, new[] {{ {x[9]:0.0}f, {x[10]:0.0}f, {x[11]:0.0}f }} }}, new Vector3({x[12]:0.0000}f, {x[13]:0.0000}f, {x[14]:0.0000}f), {x[15]:0.0}f, {x[16]:0.0}f),");
    }

    static void Clamp(float[] v)
    {
        // a power grip (CT-measured cylinder grips, Applied Bionics and Biomechanics 2019; J Hand Surg 2010): every joint
        // flexes, the PIP most; the DIP is coupled to the PIP (coupling ratio ~0.5-0.8, smaller on thin handles);
        // MCP 20..90, PIP 30..110
        for (int f = 0; f < 4; f++)
        {
            v[f * 3] = Math.Clamp(v[f * 3], 20, 90); v[f * 3 + 1] = Math.Clamp(v[f * 3 + 1], 30, 110);
            v[f * 3 + 2] = Math.Clamp(v[f * 3 + 2], 0.5f * v[f * 3 + 1], 0.8f * v[f * 3 + 1]);
        }
        // the handle lies across the palm, between the wrist crease and the knuckles
        v[13] = Math.Clamp(v[13], -0.095f, -0.06f);
        v[15] = Math.Clamp(v[15], -10, 70); v[16] = Math.Clamp(v[16], -40, 40);
    }

    /// <summary>The handle's axis in the right hand's frame for parameters v (as Rig draws it: s = -1).</summary>
    static (Vector3 a, Vector3 d) Axis(float[] v)
    {
        var a = new Vector3(v[12], v[13], v[14]);
        var m = Matrix4x4.CreateRotationY(v[16] * MathF.PI / 180) * Matrix4x4.CreateRotationX(v[15] * MathF.PI / 180);
        var d = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, m));
        return (a, d);
    }

    static float Dist(Vector3 p, Vector3 a, Vector3 d) { var w = p - a; return (w - d * Vector3.Dot(w, d)).Length(); }

    static List<(int v, int bone)> handVerts;

    /// <summary>The grip measured on the sculpted mesh: per finger the gap between its skin and the handle's surface
    /// for the pad of each phalanx, the palm's gap, and how deep any skin is inside the handle.</summary>
    static float Error(Look L, Pose p, float[] v, float r, out string report)
    {
        for (int f = 0; f < 4; f++) Rig.GripBend[f] = new[] { v[f * 3], v[f * 3 + 1], v[f * 3 + 2] };
        Rig.MeasureGripping(p, L, bones);
        Matrix4x4.Invert(bones[Skin.RHand], out var inv);
        var (a, d) = Axis(v);
        var skin = Skin.Get(L);
        handVerts ??= skin.VerticesOf(b => b >= Skin.RHand && b <= Skin.RHand + 15);
        var gap = new float[16]; for (int i = 0; i < 16; i++) gap[i] = 9;
        float pen = 0, deepest = 0;
        foreach (var (vi, b) in handVerts)
        {
            var w = Vector3.Transform(skin.Deformed(vi, bones), inv) - a;
            float along = Vector3.Dot(w, d);
            if (MathF.Abs(along) > 0.07f) continue;
            float dd = (w - d * along).Length() - r;
            int slot = b - Skin.RHand;
            gap[slot] = MathF.Min(gap[slot], dd);
            if (dd < 0) { pen += dd * dd; deepest = MathF.Min(deepest, dd); }
        }
        float e = 25 * pen * 100;
        var sb = new System.Text.StringBuilder();
        // each phalanx's pad on the surface (the thumb too); the palm resting on it
        for (int f = 0; f < 4; f++)
        {
            sb.Append($"   finger {f} gaps:");
            for (int j = 0; j < 3; j++)
            {
                float g = gap[1 + f * 3 + j];
                e += MathF.Max(0, g) * MathF.Max(0, g) * (j == 0 ? 0.5f : 1);
                sb.Append($" {g * 1000,4:0}");
            }
            sb.Append(" mm\n");
        }
        float gp = gap[0];
        e += MathF.Max(0, gp) * MathF.Max(0, gp) * 2;
        float gt = MathF.Min(gap[14], gap[15]);
        e += MathF.Max(0, gt) * MathF.Max(0, gt) * 0.5f;
        sb.Append($"   palm gap {gp * 1000:0} mm, thumb gap {gt * 1000:0} mm, deepest skin inside the handle {-deepest * 1000:0.0} mm");
        report = sb.ToString();
        return e;
    }
}
