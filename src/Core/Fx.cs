using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

public class Particle
{
    public Vector3 P, V; public float Life, Max, Size, Grav, Rot, RotV, Drag = 1.5f;
    public Color C; public bool Glow; public bool Ground; // Ground: stops on floor
}

public class Popup
{
    public Vector3 P; public string Text; public Color C; public float Size, Life, Max, Rise = 1.2f;
    public Fighter Follow; public bool Bubble;
}

/// <summary>Particles, floating text, speech bubbles, screen shake, hit-stop and slow-motion.</summary>
public static class Fx
{
    public static readonly List<Particle> Parts = new();
    public static readonly List<Popup> Popups = new();
    public static float Trauma, Hitstop, TimeScale = 1, SlowTimer, ScreenFlash;
    /// <summary>A timed slow-motion request (Slow): the game eases into it and back out of it (Game.UpdateTime).</summary>
    public static float SlowScale = 1;
    public static Color ScreenFlashColor = Color.White;

    public static void Clear() { Parts.Clear(); Popups.Clear(); Trauma = 0; Hitstop = 0; TimeScale = 1; SlowTimer = 0; SlowScale = 1; ScreenFlash = 0; }

    public static void Shake(float amt) => Trauma = MathF.Min(1f, Trauma + amt);
    public static void Stop(float t) => Hitstop = MathF.Max(Hitstop, t);
    public static void Slow(float scale, float time)
    {   // the deeper / longer request wins while both last
        if (SlowTimer > 0 && SlowScale < scale) { SlowTimer = MathF.Max(SlowTimer, time * 0.5f); return; }
        SlowScale = scale; SlowTimer = MathF.Max(SlowTimer, time);
    }
    public static void FlashScreen(Color c, float a) { ScreenFlashColor = c; ScreenFlash = MathF.Max(ScreenFlash, a); }

    public static void Spark(Vector3 p, Color c, int n, float speed, float size = 0.07f)
    {
        for (int i = 0; i < n; i++)
        {
            var d = U.Norm(new Vector3(U.F(-1, 1), U.F(-0.5f, 1), U.F(-1, 1)));
            Parts.Add(new Particle { P = p, V = d * speed * U.F(0.4f, 1f), Life = 0, Max = U.F(0.15f, 0.35f), Size = size * U.F(0.6f, 1.3f), C = c, Glow = true, Grav = 4, Drag = 6 });
        }
    }

    public static void Burst(Vector3 p, Color c, float scale = 1f)
    {
        // star-like impact flash
        Parts.Add(new Particle { P = p, V = Vector3.Zero, Max = 0.09f, Size = 0.45f * scale, C = c, Glow = true, Drag = 0, Rot = U.F(0, 90) });
        Spark(p, c, (int)(8 * scale), 6 * scale);
    }

    /// <summary>Grounded impact: a spray of sweat droplets along the blow plus a faint puff, scaled by power.</summary>
    /// <summary>The splash of a blow: sweat and spray atomised off the skin, and a brief ripple flash on it.
    /// The pressure impulse of a blunt impact drives the surface liquid outwards, away from the struck surface,
    /// where it breaks up into drops (Comiskey, Yarin & Attinger 2017, back spatter of blunt impacts): so the
    /// drops leave along the skin's outward normal, fanned round it, carrying some of the blow's sideways sweep
    /// along the surface (a hook throws spray across the face) - not into the body along the blow, where the
    /// skin hid them. <paramref name="n"/> is the skin's outward normal at <paramref name="p"/>; without one the
    /// spray comes back against the blow.</summary>
    public static void Impact(Vector3 p, Vector3 dir, float power, Vector3? n = null)
    {
        var nn = n is { } v0 && v0.LengthSquared() > 1e-6f ? Vector3.Normalize(v0) : -dir;
        var along = dir - nn * Vector3.Dot(dir, nn);                                     // the blow's sweep along the skin
        var t1 = Vector3.Normalize(MathF.Abs(nn.Y) < 0.9f ? Vector3.Cross(nn, Vector3.UnitY) : Vector3.Cross(nn, Vector3.UnitX));
        var t2 = Vector3.Cross(nn, t1);
        int cnt = 3 + (int)(power / 8);
        float sp = 0.6f + power / 120f;
        for (int i = 0; i < cnt; i++)
        {
            float a = U.F(0, MathF.Tau), cone = U.F(0.25f, 1.1f);                          // a fan about the normal
            var d = nn + (t1 * MathF.Cos(a) + t2 * MathF.Sin(a)) * cone + along * U.F(0.6f, 1.6f);
            var vel = Vector3.Normalize(d) * U.F(1.6f, 3.4f) * sp + new Vector3(0, U.F(0, 0.5f), 0);
            Parts.Add(new Particle { P = p + nn * 0.01f, V = vel, Max = U.F(0.25f, 0.5f), Size = U.F(0.012f, 0.025f), C = U.C(225, 235, 245, 220), Grav = 9, Drag = 1.2f });
        }
        // the ripple: on the surface, drifting off it a little, not into it
        Parts.Add(new Particle { P = p, V = nn * 0.25f + along * 0.3f, Max = 0.18f, Size = 0.09f + power / 900f, C = U.C(255, 250, 240, 90), Grav = 0, Drag = 4 });
    }

    public static void Dust(Vector3 p, int n, Color? c = null, float spread = 1f)
    {
        var col = c ?? U.C(170, 160, 140, 200);
        for (int i = 0; i < n; i++)
        {
            var v = new Vector3(U.F(-1, 1), U.F(0.2f, 1f), U.F(-1, 1)) * 1.6f * spread;
            Parts.Add(new Particle { P = p + new Vector3(U.F(-0.3f, 0.3f), 0.05f, U.F(-0.3f, 0.3f)), V = v, Max = U.F(0.5f, 0.9f), Size = U.F(0.15f, 0.3f) * spread, C = col, Grav = -0.4f, Drag = 3 });
        }
    }

    public static void Debris(Vector3 p, Color c, int n, float size = 0.12f, float force = 4f)
    {
        for (int i = 0; i < n; i++)
        {
            var v = new Vector3(U.F(-1, 1), U.F(0.5f, 1.6f), U.F(-1, 1)) * force * U.F(0.5f, 1f);
            Parts.Add(new Particle { P = p + new Vector3(U.F(-0.3f, 0.3f), U.F(0, 0.5f), U.F(-0.3f, 0.3f)), V = v, Max = U.F(1.2f, 2.2f), Size = size * U.F(0.5f, 1.4f), C = U.Jitter(c, 18), Grav = 14, Rot = U.F(0, 360), RotV = U.F(-600, 600), Drag = 0.4f, Ground = true });
        }
    }

    public static void Text(Vector3 p, string text, Color c, float size = 28, float life = 1.0f)
        => Popups.Add(new Popup { P = p, Text = text, C = c, Size = size, Life = 0, Max = life });

    public static void Say(Fighter f, string text, float life = 2.4f)
    {
        Popups.RemoveAll(x => x.Bubble && x.Follow == f);
        Popups.Add(new Popup { Follow = f, Text = text, C = Color.Black, Size = 20, Max = life, Bubble = true, Rise = 0 });
    }

    public static void Update(float dt, float realDt)
    {
        Trauma = MathF.Max(0, Trauma - realDt * 1.6f);
        ScreenFlash = MathF.Max(0, ScreenFlash - realDt * 3f);
        if (SlowTimer > 0) { SlowTimer -= realDt; if (SlowTimer <= 0) SlowScale = 1; }

        for (int i = Parts.Count - 1; i >= 0; i--)
        {
            var p = Parts[i];
            p.Life += dt;
            if (p.Life >= p.Max) { Parts.RemoveAt(i); continue; }
            p.V.Y -= p.Grav * dt;
            p.V *= MathF.Exp(-p.Drag * dt);
            p.P += p.V * dt;
            p.Rot += p.RotV * dt;
            if (p.Ground && p.P.Y < p.Size * 0.5f && p.P.Y > -1f)
            {
                p.P.Y = p.Size * 0.5f; p.V.Y = MathF.Abs(p.V.Y) * 0.25f; p.V.X *= 0.6f; p.V.Z *= 0.6f; p.RotV *= 0.5f;
            }
        }
        for (int i = Popups.Count - 1; i >= 0; i--)
        {
            var p = Popups[i];
            p.Life += realDt;
            if (p.Life >= p.Max || (p.Follow != null && p.Follow.Removed)) Popups.RemoveAt(i);
        }
    }

    public static Vector3 ShakeOffset(float time)
    {
        // a heavy blow rocks the camera like a hand-held one being bumped - a few centimetres at 2-3 Hz, settling
        // over half a second - not a 7 Hz rattle
        float s = Trauma * Trauma * 0.16f;
        return new Vector3(MathF.Sin(time * 17.3f) + 0.4f * MathF.Sin(time * 29.1f + 0.7f), MathF.Sin(time * 13.9f + 1.3f), MathF.Sin(time * 15.7f + 2.1f)) * s;
    }

    public static void Draw3D()
    {
        foreach (var p in Parts)
        {
            float k = 1 - p.Life / p.Max;
            float s = p.Ground ? p.Size * MathF.Min(1, k * 4) : p.Size * (p.Glow ? k : (0.6f + (1 - k) * 0.8f));
            var c = p.C;
            if (!p.Glow && !p.Ground) c = U.Alpha(c, k * (c.A / 255f));
            Gfx.Surf(p.Glow ? Gfx.Unlit : Gfx.Plain);
            if (p.Glow && p.Drag == 0)
            {
                // impact star: two crossed flat boxes
                Gfx.BoxA(p.P, new Vector3(s * 2.2f, s * 0.35f, s * 0.35f), Vector3.UnitZ, p.Rot, c);
                Gfx.BoxA(p.P, new Vector3(s * 0.35f, s * 2.2f, s * 0.35f), Vector3.UnitZ, p.Rot, c);
                Gfx.Ball(p.P, s * 0.55f, Color.White);
            }
            else if (p.Ground) Gfx.BoxA(p.P, new Vector3(s, s * 0.6f, s), U.Norm(new Vector3(1, 0.3f, 0.5f)), p.Rot, c);
            else Gfx.Ball(p.P, s, c);
        }
        Gfx.Surf(Gfx.Plain);
    }

    public static void Draw2D(Camera3D cam)
    {
        var fwd = Vector3.Normalize(cam.Target - cam.Position);
        foreach (var p in Popups)
        {
            var wp = p.Follow != null ? p.Follow.Pos + new Vector3(0, 2.25f * p.Follow.Scale + 0.2f, 0) : p.P + new Vector3(0, p.Rise * p.Life, 0);
            if (Vector3.Dot(wp - cam.Position, fwd) < 0.2f) continue;
            var sp = Gfx.WorldToScreen(wp, cam);
            float k = p.Life / p.Max;
            if (p.Bubble)
            {
                int fs = 20;
                int w = MeasureText(p.Text, fs);
                float a = MathF.Min(1, MathF.Min(p.Life * 8, (p.Max - p.Life) * 4));
                var rect = new Rectangle(sp.X - w / 2f - 10, sp.Y - 40, w + 20, 32);
                DrawRectangleRounded(rect, 0.4f, 6, U.Alpha(Color.White, a * 0.95f));
                DrawTriangle(new Vector2(sp.X - 6, sp.Y - 8.5f), new Vector2(sp.X, sp.Y), new Vector2(sp.X + 6, sp.Y - 8.5f), U.Alpha(Color.White, a * 0.95f));
                DrawText(p.Text, (int)(sp.X - w / 2f), (int)sp.Y - 34, fs, U.Alpha(U.C(20, 20, 20), a));
            }
            else
            {
                float pop = k < 0.12f ? 1.0f + (0.12f - k) * 4f : 1f;
                int fs = (int)(p.Size * pop);
                float a = k > 0.7f ? (1 - k) / 0.3f : 1f;
                int w = MeasureText(p.Text, fs);
                int x = (int)(sp.X - w / 2f), y = (int)(sp.Y - fs / 2f);
                DrawText(p.Text, x + 3, y + 3, fs, U.Alpha(Color.Black, a * 0.8f));
                DrawText(p.Text, x, y, fs, U.Alpha(p.C, a));
            }
        }
    }
}
