using System.Numerics;
using System.Text.Json;

namespace Viewwor.Trail;

/// <summary>Reading a chapter's data: a JSON object with defaults.</summary>
public readonly struct J
{
    readonly JsonElement e; readonly bool ok;
    public J(JsonElement el) { e = el; ok = true; }
    public bool IsObj => ok && e.ValueKind == JsonValueKind.Object;
    public bool Has(string k) => IsObj && e.TryGetProperty(k, out _);
    public float F(string k, float d = 0) => IsObj && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (float)v.GetDouble() : d;
    public int I(string k, int d = 0) => IsObj && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (int)Math.Round(v.GetDouble()) : d;
    public bool B(string k, bool d = false) => IsObj && e.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.GetDouble() != 0) || (v.ValueKind != JsonValueKind.False && v.ValueKind != JsonValueKind.Number && v.ValueKind != JsonValueKind.Null && d) : d;
    public string S(string k, string d = "") => IsObj && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : d;
    public J O(string k) => IsObj && e.TryGetProperty(k, out var v) ? new J(v) : default;
    public List<J> A(string k)
    {
        var r = new List<J>();
        if (IsObj && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array) foreach (var x in v.EnumerateArray()) r.Add(new J(x));
        return r;
    }
    public List<J> Items() { var r = new List<J>(); if (ok && e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) r.Add(new J(x)); return r; }
    public float[] FA(string k)
    {
        var r = new List<float>();
        if (IsObj && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array) foreach (var x in v.EnumerateArray()) r.Add(x.ValueKind == JsonValueKind.Number ? (float)x.GetDouble() : 0);
        return r.ToArray();
    }
    public string[] SA(string k)
    {
        var r = new List<string>();
        if (IsObj && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array) foreach (var x in v.EnumerateArray()) r.Add(x.ValueKind == JsonValueKind.String ? x.GetString() : x.ToString());
        return r.ToArray();
    }
    public JsonElement El => e;
    public float AsF(float d = 0) => ok && e.ValueKind == JsonValueKind.Number ? (float)e.GetDouble() : d;
    public string AsS(string d = "") => ok && e.ValueKind == JsonValueKind.String ? e.GetString() : d;
    public IEnumerable<string> Keys() { if (IsObj) foreach (var p in e.EnumerateObject()) yield return p.Name; }
}

public sealed class Solid
{
    public string Id = "", Kind = "solid";      // solid | crate | gate | lift | crusher | platform
    public int Lane; public float X0, X1, Y0, Y1;
    public bool Active = true;                    // gates open -> inactive
    public bool OneWay;                           // platforms: stand on, pass through from below / sides
    public float Top => Y1;
    public bool OverlapsX(float a, float b) => Active && b > X0 && a < X1;
    public object Tag;                            // what it is drawn from (TrailProps)
}

public sealed class Ladder { public float X, Y0, Y1; public int Lane; }
public sealed class Hide { public float X0, X1, Y0, Y1; public int Lane; }
public sealed class Water { public float X0, X1, Y; public int Lane; }
public sealed class Ledge { public float Top, Face, LandX; public bool Crouch; public Solid Solid; }

/// <summary>
/// The playable space of a chapter: axis-aligned rectangles in the x-y plane, each on a depth lane (0 = the street;
/// interiors and back alleys are other lanes). Everything that stands, blocks or carries - ground, walls, floors,
/// crates, gates, lifts, crushers - is a Solid. The queries are what the girl and the others move by: the ground
/// under a point, what blocks a step, the ceiling above (crawlspaces), ledges in reach, ladders, hiding places.
/// </summary>
public sealed class TrailWorld
{
    public const float Step = 0.32f;        // highest step walked up without climbing
    public const float StandH = 1.30f;      // the girl standing
    public const float CrouchH = 0.78f;     // crouched
    public const float HalfW = 0.17f;       // her half width

    public readonly List<Solid> Solids = new();
    public readonly List<Ladder> Ladders = new();
    public readonly List<Hide> Hides = new();
    public readonly List<Water> Waters = new();
    public float KillY = -6;

    public Solid AddSolid(float x0, float x1, float y0, float y1, int lane = 0, string kind = "solid", string id = "")
    {
        var s = new Solid { X0 = MathF.Min(x0, x1), X1 = MathF.Max(x0, x1), Y0 = MathF.Min(y0, y1), Y1 = MathF.Max(y0, y1), Lane = lane, Kind = kind, Id = id };
        Solids.Add(s); return s;
    }

    public Solid Find(string id) { foreach (var s in Solids) if (s.Id == id) return s; return null; }

    /// <summary>Highest walkable top under [x-hw, x+hw] that is at most y + step (a body at y can stand on it), or -inf.</summary>
    public float Ground(float x, float y, int lane, float hw = HalfW, float step = Step, Solid ignore = null)
    {
        float best = float.NegativeInfinity;
        foreach (var s in Solids)
        {
            if (s == ignore || s.Lane != lane || !s.OverlapsX(x - hw, x + hw)) continue;
            if (s.Y1 <= y + step && s.Y1 > best) best = s.Y1;
        }
        return best;
    }

    /// <summary>The solid that blocks a body of height h at x (feet at y), if any.</summary>
    public Solid Blocker(float x, float y, float h, int lane, float hw = HalfW, Solid ignore = null)
    {
        foreach (var s in Solids)
        {
            if (s == ignore || s.Lane != lane || s.OneWay || !s.OverlapsX(x - hw, x + hw)) continue;
            if (s.Y1 > y + Step && s.Y0 < y + h) return s;
        }
        return null;
    }

    /// <summary>Lowest ceiling over x above y.</summary>
    public float Ceiling(float x, float y, int lane, float hw = HalfW)
    {
        float best = float.PositiveInfinity;
        foreach (var s in Solids)
        {
            if (s.Lane != lane || s.OneWay || !s.OverlapsX(x - hw, x + hw)) continue;
            if (s.Y0 >= y + Step && s.Y0 < best) best = s.Y0;
        }
        return best;
    }

    /// <summary>A ledge she can climb: the solid face just ahead whose top is between Step and maxH above her feet,
    /// with room above it.</summary>
    public Ledge LedgeAt(float x, float y, float facing, int lane, float reach = 0.38f, float maxH = 1.75f)
    {
        Ledge best = null;
        foreach (var s in Solids)
        {
            if (s.Lane != lane || !s.Active) continue;
            float face = facing > 0 ? s.X0 : s.X1;
            float gap = (face - x) * facing;
            if (gap < -0.05f || gap > reach) continue;
            float h = s.Y1 - y;
            if (h <= Step || h > maxH) continue;
            float landX = face + facing * 0.32f;
            float head = Ceiling(landX, s.Y1, lane);
            if (head - s.Y1 < CrouchH) continue;
            if (Blocker(landX, s.Y1, CrouchH, lane) != null) continue;
            if (best == null || s.Y1 < best.Top) best = new Ledge { Top = s.Y1, Face = face, LandX = landX, Crouch = head - s.Y1 < StandH, Solid = s };
        }
        return best;
    }

    public Ladder LadderAt(float x, float y, int lane)
    {
        foreach (var l in Ladders) if (l.Lane == lane && MathF.Abs(l.X - x) < 0.5f && y >= l.Y0 - 0.05f && y <= l.Y1 + 0.05f) return l;
        return null;
    }

    public bool HiddenAt(float x, float y, int lane)
    {
        foreach (var h in Hides) if (h.Lane == lane && x > h.X0 && x < h.X1 && y >= h.Y0 - 0.1f && y < h.Y1) return true;
        return false;
    }

    public bool InWater(float x, float y, int lane)
    {
        foreach (var w in Waters) if (w.Lane == lane && x > w.X0 && x < w.X1 && y < w.Y - 0.2f) return true;
        return false;
    }

    /// <summary>Clear sight between two points on a lane.</summary>
    public bool LineOfSight(Vector2 a, Vector2 b, int lane)
    {
        foreach (var s in Solids)
        {
            if (s.Lane != lane || !s.Active || s.OneWay || s.Kind == "crate") continue;
            if (SegRect(a, b, s)) return false;
        }
        return true;
    }

    static bool SegRect(Vector2 a, Vector2 b, Solid s)
    {   // Liang-Barsky
        float t0 = 0, t1 = 1; var d = b - a;
        for (int i = 0; i < 4; i++)
        {
            float p, q;
            switch (i) { case 0: p = -d.X; q = a.X - s.X0; break; case 1: p = d.X; q = s.X1 - a.X; break; case 2: p = -d.Y; q = a.Y - s.Y0; break; default: p = d.Y; q = s.Y1 - a.Y; break; }
            if (MathF.Abs(p) < 1e-9f) { if (q < 0) return false; }
            else
            {
                float r = q / p;
                if (p < 0) t0 = MathF.Max(t0, r); else t1 = MathF.Min(t1, r);
                if (t0 > t1) return false;
            }
        }
        return t1 > 0.02f && t0 < 0.98f;
    }
}
