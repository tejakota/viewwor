using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>Small math / random / color helpers used everywhere.</summary>
public static class U
{
    /// <summary>LB_SEED=n fixes the random sequence, so that a test fight is the same fight every run.</summary>
    public static Random R = int.TryParse(Environment.GetEnvironmentVariable("LB_SEED"), out int seed0) ? new Random(seed0) : new();

    public static float F(float a, float b) => a + (float)R.NextDouble() * (b - a);
    public static int I(int a, int bExclusive) => R.Next(a, bExclusive);
    public static bool Chance(float p) => R.NextDouble() < p;
    public static T Pick<T>(IList<T> list) => list[R.Next(list.Count)];

    public static float Clamp(float x, float a, float b) => x < a ? a : (x > b ? b : x);
    public static float Clamp01(float x) => Clamp(x, 0, 1);
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;
    public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * t;

    /// <summary>Frame-rate independent exponential smoothing.</summary>
    public static float Damp(float a, float b, float lambda, float dt) => Lerp(a, b, 1 - MathF.Exp(-lambda * dt));
    public static Vector3 Damp(Vector3 a, Vector3 b, float lambda, float dt) => Lerp(a, b, 1 - MathF.Exp(-lambda * dt));

    public static float Wrap(float a)
    {
        while (a > MathF.PI) a -= MathF.Tau;
        while (a < -MathF.PI) a += MathF.Tau;
        return a;
    }

    public static float DampAngle(float a, float b, float lambda, float dt) => a + Wrap(b - a) * (1 - MathF.Exp(-lambda * dt));

    public static float RotateTowards(float a, float b, float maxStep)
    {
        float d = Wrap(b - a);
        return a + Math.Clamp(d, -maxStep, maxStep);
    }

    public static float YawTo(Vector3 from, Vector3 to) => MathF.Atan2(to.X - from.X, to.Z - from.Z);
    public static Vector3 Dir(float yaw) => new(MathF.Sin(yaw), 0, MathF.Cos(yaw));
    /// <summary>Right-hand side vector for a given facing yaw (character's right).</summary>
    public static Vector3 Right(float yaw) => new(-MathF.Cos(yaw), 0, MathF.Sin(yaw));
    public static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);
    public static float FlatDist(Vector3 a, Vector3 b) { float dx = a.X - b.X, dz = a.Z - b.Z; return MathF.Sqrt(dx * dx + dz * dz); }
    public static Vector3 Norm(Vector3 v) { float l = v.Length(); return l > 1e-5f ? v / l : Vector3.Zero; }

    public static float EaseOut(float t) { t = Clamp01(t); return 1 - (1 - t) * (1 - t); }
    public static float EaseIn(float t) { t = Clamp01(t); return t * t; }
    public static float EaseInOut(float t) { t = Clamp01(t); return t * t * (3 - 2 * t); }

    public static Color C(int r, int g, int b, int a = 255) => new((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255), (byte)Math.Clamp(a, 0, 255));
    public static Color Mul(Color c, float f) => C((int)(c.R * f), (int)(c.G * f), (int)(c.B * f), c.A);
    public static Color Alpha(Color c, float a) => C(c.R, c.G, c.B, (int)(255 * Clamp01(a)));
    public static Color Mix(Color a, Color b, float t) => C((int)Lerp(a.R, b.R, t), (int)Lerp(a.G, b.G, t), (int)Lerp(a.B, b.B, t), (int)Lerp(a.A, b.A, t));
    public static Color Jitter(Color c, int amt) => C(c.R + I(-amt, amt + 1), c.G + I(-amt, amt + 1), c.B + I(-amt, amt + 1), c.A);

    public static string Clock(float seconds)
    {
        if (seconds < 0) seconds = 0;
        int s = (int)MathF.Ceiling(seconds);
        return $"{s / 60}:{s % 60:00}";
    }
}
