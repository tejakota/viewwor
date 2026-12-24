using System.Numerics;

namespace Viewwor;

/// <summary>
/// Balance of a posed body.
/// Centre of mass: the sum of the segments' centres weighted by their share of body mass. The shares are de Leva's
/// (1996) adult male values (head + neck 6.94 %, trunk 43.46 % split 15.96 / 16.33 / 11.17 upper / middle / lower,
/// upper arm 2.71, forearm 1.62, hand 0.61, thigh 14.16, shank 4.33, foot 1.37 %). Each segment's centre is the
/// centre of the ellipsoid fitted to that part of the sculpted mesh.
/// Base of support: the convex hull of the parts of the soles that touch the floor.
/// A standing body is statically balanced when the centre of mass is over the base of support; a moving one when
/// Hof's "extrapolated centre of mass" (position + velocity / sqrt(g / l), Hof et al. 2005) is - otherwise it
/// has to step or it falls.
/// </summary>
public static partial class Rig
{
    static readonly (int bone, float share)[] segMass =
    {
        (Skin.Head, 0.0580f), (Skin.Neck, 0.0114f),
        (Skin.Chest, 0.1596f), (Skin.Abd, 0.1633f), (Skin.Pelvis, 0.1117f),
        (Skin.LUp, 0.0271f), (Skin.RUp, 0.0271f), (Skin.LFore, 0.0162f), (Skin.RFore, 0.0162f), (Skin.LHand, 0.0061f), (Skin.RHand, 0.0061f),
        (Skin.LThigh, 0.1416f), (Skin.RThigh, 0.1416f), (Skin.LShin, 0.0433f), (Skin.RShin, 0.0433f), (Skin.LFoot, 0.0137f), (Skin.RFoot, 0.0137f),
    };

    /// <summary>Whole-body centre of mass from bone frames (in whatever space the frames are).</summary>
    public static Vector3 CentreOfMass(Matrix4x4[] m)
    {
        if (fit == null) Fit();
        Vector3 s = Vector3.Zero; float w = 0;
        foreach (var (b, share) in segMass)
        {
            var c = fit[b] is { } f ? Vector3.Transform(f.c, m[b]) : m[b].Translation;
            s += c * share; w += share;
        }
        return s / w;
    }

    /// <summary>Centre of one segment (the fitted ellipsoid's centre).</summary>
    public static Vector3 SegmentCentre(Matrix4x4[] m, int bone)
    {
        if (fit == null) Fit();
        return fit[bone] is { } f ? Vector3.Transform(f.c, m[bone]) : m[bone].Translation;
    }

    /// <summary>The outline of the soles touching the floor (y = floorY) as a convex polygon in x/z; returns its
    /// vertex count (0 = no foot on the floor). touch: how close to the floor a sole point counts as contact.</summary>
    public static int SupportPolygon(Matrix4x4[] m, float floorY, List<Vector2> hull, float touch = 0.03f)
    {
        if (fit == null) Fit();
        pts.Clear();
        bool auto = float.IsNaN(floorY);
        if (auto) floorY = float.MaxValue;
        var lows = new float[2]; int fi = 0;
        foreach (int b in new[] { Skin.LFoot, Skin.RFoot })
        {
            if (fit[b] is not { } f) continue;
            var bm = m[b];
            var C = Vector3.Transform(f.c, bm);
            Vector3 Ax(int row)
            {
                var a = row == 0 ? new Vector3(f.axes.M11, f.axes.M12, f.axes.M13) : row == 1 ? new Vector3(f.axes.M21, f.axes.M22, f.axes.M23) : new Vector3(f.axes.M31, f.axes.M32, f.axes.M33);
                return Vector3.TransformNormal(a, bm);
            }
            Vector3 X = Ax(0) * f.semi.X, Y = Ax(1) * f.semi.Y, Z = Ax(2) * f.semi.Z;
            footPts.Clear();
            float low = float.MaxValue;
            for (int i = 0; i < 20; i++)
                for (int j = 1; j < 10; j++)
                {
                    float u = i * MathF.Tau / 20, v = j * MathF.PI / 10;
                    var p = C + X * (MathF.Sin(v) * MathF.Cos(u)) + Y * (MathF.Sin(v) * MathF.Sin(u)) + Z * MathF.Cos(v);
                    footPts.Add(p); low = MathF.Min(low, p.Y);
                }
            lows[fi] = low;
            feetPts[fi].Clear(); feetPts[fi].AddRange(footPts); fi++;
        }
        if (auto) floorY = MathF.Min(fi > 0 ? lows[0] : 0, fi > 1 ? lows[1] : float.MaxValue);
        LastFloor = floorY;
        LastFeetDown = 0;
        for (int i = 0; i < fi; i++)
        {
            if (lows[i] > floorY + touch) continue;          // this foot is in the air
            LastFeetDown++;
            foreach (var p in feetPts[i]) if (p.Y < lows[i] + 0.02f) pts.Add(new Vector2(p.X, p.Z));
        }
        Hull(pts, hull);
        return hull.Count;
    }
    static readonly List<Vector2> pts = new();
    static readonly List<Vector3> footPts = new();
    static readonly List<Vector3>[] feetPts = { new(), new() };
    /// <summary>The floor height the last support polygon was taken at.</summary>
    public static float LastFloor;
    /// <summary>How many feet were on the floor for the last support polygon.</summary>
    public static int LastFeetDown;

    static void Hull(List<Vector2> p, List<Vector2> h)
    {
        h.Clear();
        if (p.Count < 3) { h.AddRange(p); return; }
        p.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var lo = new List<Vector2>(); var up = new List<Vector2>();
        foreach (var q in p) { while (lo.Count >= 2 && Cross(lo[^2], lo[^1], q) <= 0) lo.RemoveAt(lo.Count - 1); lo.Add(q); }
        for (int i = p.Count - 1; i >= 0; i--) { var q = p[i]; while (up.Count >= 2 && Cross(up[^2], up[^1], q) <= 0) up.RemoveAt(up.Count - 1); up.Add(q); }
        lo.RemoveAt(lo.Count - 1); up.RemoveAt(up.Count - 1);
        h.AddRange(lo); h.AddRange(up);
    }

    /// <summary>Signed distance from a point to a convex polygon (counter-clockwise): + inside, - outside.</summary>
    public static float Margin(Vector2 q, List<Vector2> h)
    {
        if (h.Count == 0) return float.NaN;
        if (h.Count == 1) return -Vector2.Distance(q, h[0]);
        bool inside = h.Count >= 3;
        float best = float.MaxValue;
        for (int i = 0; i < h.Count; i++)
        {
            var a = h[i]; var b = h[(i + 1) % h.Count];
            var e = b - a; float len2 = e.LengthSquared();
            float t = len2 > 1e-9f ? Math.Clamp(Vector2.Dot(q - a, e) / len2, 0, 1) : 0;
            best = MathF.Min(best, Vector2.Distance(q, a + e * t));
            if (h.Count >= 3 && e.X * (q.Y - a.Y) - e.Y * (q.X - a.X) < 0) inside = false;
        }
        return inside ? best : -best;
    }

    /// <summary>Nearest point of a convex polygon to q (q itself when inside).</summary>
    public static Vector2 Nearest(Vector2 q, List<Vector2> h)
    {
        if (Margin(q, h) >= 0) return q;
        Vector2 bestP = h[0]; float best = float.MaxValue;
        for (int i = 0; i < h.Count; i++)
        {
            var a = h[i]; var b = h[(i + 1) % h.Count];
            var e = b - a; float len2 = e.LengthSquared();
            float t = len2 > 1e-9f ? Math.Clamp(Vector2.Dot(q - a, e) / len2, 0, 1) : 0;
            var p = a + e * t; float d = Vector2.Distance(q, p);
            if (d < best) { best = d; bestP = p; }
        }
        return bestP;
    }
}
