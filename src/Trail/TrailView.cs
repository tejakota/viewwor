using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor.Trail;

/// <summary>What a chapter looks like: everything is built from the engine's lit boxes, cylinders and balls in the
/// chapter's own colours (its "theme"), kept as a list per depth band so that what is nearer than the girl is not
/// drawn when she goes inside; the people are the game's own model files playing their own animations.</summary>
public sealed partial class TrailChapter : IDisposable
{
    struct Shp { public Vector3 P, S; public Color C; public byte Kind; public float Yaw, Tilt; public string Model; }     // kind: 0 box, 1 cylinder (P = base), 2 ball, 3 glow box, 4 a model file (P = the middle of its base, S = the box it fits in)
    sealed class Vis { public int Band; public float X0 = float.MaxValue, X1 = float.MinValue; public readonly List<Shp> Shapes = new(); public Func<Vector3> Offset; public Func<bool> Shown; public float Spin; }
    readonly List<Vis> vis = new();
    readonly List<(int band, PLight l, bool flicker)> lights = new();
    readonly Env env = new();
    readonly Random rng;
    Camera3D cam; bool camSet; int shownLane = 99;
    GirlAnim girlAnim; FootPlanter planter; public FootAudit Audit;
    readonly Dictionary<TrailNpc, ModelActor> actors = new();
    Vis cur;       // the visual being built

    // ---- colours ---------------------------------------------------------------------------------------------
    static Color Hex(string s)
    {
        s = s.TrimStart('#'); if (s.Length < 6) return Color.Gray;
        return new Color(Convert.ToInt32(s[..2], 16), Convert.ToInt32(s.Substring(2, 2), 16), Convert.ToInt32(s.Substring(4, 2), 16), 255);
    }
    static Color Rgb(float r, float g, float b) => new((byte)(255 * Math.Clamp(MathF.Pow(r, 1 / 2.2f), 0, 1)), (byte)(255 * Math.Clamp(MathF.Pow(g, 1 / 2.2f), 0, 1)), (byte)(255 * Math.Clamp(MathF.Pow(b, 1 / 2.2f), 0, 1)), (byte)255);
    Color Col(string key, Color fallback)
    {
        var th = Data.O("theme");
        if (!th.Has(key)) return fallback;
        var a = th.FA(key);
        return a.Length >= 3 ? Rgb(a[0], a[1], a[2]) : Hex(th.S(key, "#808080"));
    }
    static Color Mul(Color c, float k) => new((byte)Math.Clamp(c.R * k, 0, 255), (byte)Math.Clamp(c.G * k, 0, 255), (byte)Math.Clamp(c.B * k, 0, 255), c.A);
    Color Wood => Col("wood", Rgb(0.26f, 0.19f, 0.13f)); Color DarkWood => Col("dark_wood", Rgb(0.14f, 0.1f, 0.07f));
    Color Plaster => Col("plaster", Rgb(0.42f, 0.41f, 0.38f)); Color Stone => Col("stone", Rgb(0.30f, 0.30f, 0.29f));
    Color Metal => Col("metal", Rgb(0.2f, 0.21f, 0.22f)); Color Rust => Col("rust", Rgb(0.25f, 0.13f, 0.08f)); Color RoofC => Col("roof", Rgb(0.12f, 0.1f, 0.1f));
    static readonly Color Black = new(10, 10, 12, 255), Lit = new(255, 214, 150, 255), Glass = new(40, 52, 60, 255);
    Color Look(string look) => look switch
    {
        "wood" or "plank" or "floor" => Wood, "dark" => DarkWood, "roof" => RoofC, "metal" => Metal, "rust" => Rust, "plaster" => Plaster, "black" => Black,
        "dirt" => Col("dirt", Rgb(0.15f, 0.14f, 0.12f)), "cobble" => Col("cobble", Rgb(0.2f, 0.2f, 0.2f)), "grass" => Col("turf", Rgb(0.12f, 0.14f, 0.09f)),
        "concrete" => Col("concrete", Rgb(0.36f, 0.37f, 0.37f)), "tile" => Col("tile", Rgb(0.6f, 0.62f, 0.6f)), _ => Stone
    };

    // ---- building the display list ---------------------------------------------------------------------------
    Vis NewVis(int band) { cur = new Vis { Band = band }; vis.Add(cur); return cur; }
    void Add(Vector3 p, Vector3 s, Color c, byte kind = 0, float yaw = 0, float tilt = 0)
    {
        cur.Shapes.Add(new Shp { P = p, S = s, C = c, Kind = kind, Yaw = yaw, Tilt = tilt });
        float r = MathF.Max(s.X, s.Z); cur.X0 = MathF.Min(cur.X0, p.X - r); cur.X1 = MathF.Max(cur.X1, p.X + r);
    }
    void Light(int band, Vector3 p, Color c, float energy, float range, bool flicker = false) => lights.Add((band, new PLight(p, range, c, energy), flicker));

    void SolidVis(Solid s, string look, float depth, float zOff)
    {
        if (look is "invisible" or "none") return;
        NewVis(s.Lane);
        Add(new Vector3((s.X0 + s.X1) * 0.5f, (s.Y0 + s.Y1) * 0.5f, Lz(s.Lane) + zOff), new Vector3(s.X1 - s.X0, s.Y1 - s.Y0, depth), Look(look));
    }

    void LadderVis(Ladder l)
    {
        NewVis(l.Lane); float h = l.Y1 - l.Y0 + 0.9f, z = Lz(l.Lane) - 0.45f;
        foreach (float dx in new[] { -0.2f, 0.2f }) Add(new Vector3(l.X + dx, l.Y0 + h / 2, z), new Vector3(0.05f, h, 0.05f), Wood);
        for (float y = 0.25f; y < h; y += 0.3f) Add(new Vector3(l.X, l.Y0 + y, z), new Vector3(0.44f, 0.035f, 0.04f), Wood);
    }

    void HideVis(Hide h, string look)
    {
        float w = h.X1 - h.X0, mid = (h.X0 + h.X1) * 0.5f, z = Lz(h.Lane);
        switch (look)
        {
            case "grass": Place("grass", new Vector3(mid, h.Y0, z + 0.55f), h.Lane, default, 0, 1, w); break;
            case "fern": for (float k = 0; k < w; k += 0.6f) Place("bush", new Vector3(h.X0 + k + 0.3f, h.Y0, z + 0.5f), h.Lane, default, 0, 0.8f); break;
            case "woodpile": Place("woodpile", new Vector3(mid, h.Y0, z + 0.6f), h.Lane, default, 0, w / 1.5f); break;
            case "sacks": Place("sacks", new Vector3(mid, h.Y0, z + 0.6f), h.Lane, default, 0, w / 1.4f); break;
            case "crates": for (float k = 0; k < w; k += 0.75f) Place("crate", new Vector3(h.X0 + k + 0.35f, h.Y0, z + 0.65f), h.Lane); break;
            case "barrels": for (float k = 0; k < w; k += 0.6f) Place("barrel", new Vector3(h.X0 + k + 0.3f, h.Y0, z + 0.6f), h.Lane); break;
        }
    }

    void WaterVis(WaterBody w)
    {
        var v = NewVis(w.D.Lane);
        Add(new Vector3((w.D.X0 + w.D.X1) * 0.5f, 0, Lz(w.D.Lane)), new Vector3(w.D.X1 - w.D.X0, 0.04f, 3), Col("water", Rgb(0.08f, 0.1f, 0.1f)));
        v.Offset = () => new Vector3(0, w.D.Y, 0);
    }

    void RoomVis(J r, int lane, float x0, float x1, float y0, float y1, List<(float, float)> floors, List<(float, float)> ceil, List<(float, float, float)> walls)
    {
        float z = Lz(lane), back = z - 1.7f, front = z + 1.6f; var wm = Look(r.S("wall", "plaster"));
        NewVis(lane);
        foreach (var sg in floors) Add(new Vector3((sg.Item1 + sg.Item2) * 0.5f, y0 - 0.12f, z), new Vector3(sg.Item2 - sg.Item1, 0.25f, 3.4f), Look(r.S("floor", "wood")));
        Add(new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, back), new Vector3(x1 - x0, y1 - y0, 0.2f), wm);
        foreach (var sg in ceil) Add(new Vector3((sg.Item1 + sg.Item2) * 0.5f, y1 - 0.11f, z), new Vector3(sg.Item2 - sg.Item1, 0.22f, 3.4f), DarkWood);
        foreach (var (a, b, yb) in walls) Add(new Vector3((a + b) * 0.5f, (yb + y1) * 0.5f, z - 0.1f), new Vector3(0.2f, y1 - yb, 3.4f), wm);
        foreach (float wx in r.FA("windows")) Window(new Vector3(wx, y0 + 1.5f, back + 0.11f), 0.9f, 1.1f, false);
        if (r.B("lamp", true)) Light(lane, new Vector3((x0 + x1) * 0.5f, y1 - 0.4f, z + 0.4f), Col("lamp", Rgb(1, 0.72f, 0.42f)), r.F("lamp_energy", 1.3f), MathF.Max(x1 - x0, 5));
        foreach (var f in r.A("furniture"))
            Place(f.S("t"), new Vector3(f.F("x"), y0 + f.F("y"), back + f.F("dz", 0.6f)), lane, f, f.F("rot"), 1, f.F("w"), f.F("h"));
        if (r.Has("facade") ? r.B("facade") : lane < 0)
        {   // the front seen from the street (not drawn while she is inside)
            NewVis(lane + 1); float fw = x1 - x0 + 0.4f;
            Add(new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f + 0.2f, front), new Vector3(fw, y1 - y0 + 0.6f, 0.25f), Mul(Plaster, 0.9f));
            if (r.B("roof", true)) Roof(new Vector3((x0 + x1) * 0.5f, y1 + 0.3f, z - 0.05f), fw + 0.6f, 2.2f, 3.8f);
            int nw = (int)((x1 - x0) / 1.7f);
            for (int i = 0; i < nw; i++) Window(new Vector3(x0 + (i + 0.5f) * (x1 - x0) / nw, y0 + 1.5f, front + 0.14f), 0.7f, 0.95f, rng.NextDouble() < 0.5);
        }
    }

    void Window(Vector3 p, float w, float h, bool lit)
    {
        Add(p, new Vector3(w + 0.12f, h + 0.12f, 0.06f), DarkWood);
        Add(p + new Vector3(0, 0, 0.02f), new Vector3(w, h, 0.05f), lit ? Lit : Glass, lit ? (byte)3 : (byte)0);
    }

    /// <summary>A gable roof: two slabs leaning together.</summary>
    void Roof(Vector3 baseMid, float w, float h, float d)
    {
        float slope = MathF.Atan2(h, w / 2), len = MathF.Sqrt(h * h + w * w / 4);
        Add(baseMid + new Vector3(-w / 4, h / 2, 0), new Vector3(len, 0.14f, d), RoofC, 0, 0, slope * 180 / MathF.PI);
        Add(baseMid + new Vector3(w / 4, h / 2, 0), new Vector3(len, 0.14f, d), RoofC, 0, 0, -slope * 180 / MathF.PI);
    }

    float Rnd(float a, float b) => a + (float)rng.NextDouble() * (b - a);

    /// <summary>A prop of the kit, standing at pos: built from boxes, cylinders and balls.</summary>
    void Place(string t, Vector3 pos, int band, J o = default, float rotY = 0, float s = 1, float w = 0, float h = 0)
    {
        var v = cur != null && cur.Band == band && cur.Offset == null && cur.Shown == null && cur.Spin == 0 ? cur : NewVis(band);
        float cs = MathF.Cos(rotY), sn = MathF.Sin(rotY), deg = rotY * 180 / MathF.PI;
        Vector3 L(float x, float y, float z) => pos + new Vector3((x * cs + z * sn) * s, y * s, (-x * sn + z * cs) * s);
        void B(float x, float y, float z, float sx, float sy, float sz, Color c, byte kind = 0) => Add(L(x, y, z), new Vector3(sx, sy, sz) * s, c, kind, deg);
        void Cy(float x, float y, float z, float r, float hh, Color c) => Add(L(x, y, z), new Vector3(r, hh, r) * s, c, 1);
        void Ba(float x, float y, float z, float rx, float ry, float rz, Color c, byte kind = 2) => Add(L(x, y, z), new Vector3(rx, ry, rz) * s, c, kind);
        if (w <= 0) w = o.F("w"); if (h <= 0) h = o.F("h");
        var leaf = Col("leaf", Rgb(0.07f, 0.1f, 0.06f));
        switch (t)
        {
            case "model":
            {   // a prop with a model of its own: "file" (a .glb in the game's folder), fitted into w x h x d metres
                var sz = new Vector3(w > 0 ? w : 1, h > 0 ? h : 1, o.F("d", w > 0 ? w : 1)) * s;
                cur.Shapes.Add(new Shp { P = pos, S = sz, C = Color.White, Kind = 4, Yaw = deg, Model = o.S("file") });
                float r = MathF.Max(sz.X, sz.Z); cur.X0 = MathF.Min(cur.X0, pos.X - r); cur.X1 = MathF.Max(cur.X1, pos.X + r);
                break;
            }
            case "crate": { var sz = new Vector3(0.7f, 0.75f, 0.6f); B(0, sz.Y / 2, 0, sz.X, sz.Y, sz.Z, Wood); B(0, sz.Y - 0.03f, 0, sz.X + 0.03f, 0.05f, sz.Z + 0.03f, DarkWood); break; }
            case "barrel": Cy(0, 0, 0, 0.28f, 0.8f, Wood); Cy(0, 0.25f, 0, 0.295f, 0.05f, Metal); Cy(0, 0.55f, 0, 0.295f, 0.05f, Metal); break;
            case "lamp_post": Cy(0, 0, 0, 0.05f, 3.2f, Metal); B(0.25f, 3.15f, 0, 0.6f, 0.05f, 0.05f, Metal); Ba(0.5f, 3.0f, 0, 0.12f, 0.16f, 0.12f, Lit, 3); Light(band, L(0.5f, 2.9f, 0.3f), Col("lamp", Rgb(1, 0.72f, 0.42f)), 2.2f, 9); break;
            case "post": Cy(0, 0, 0, 0.07f, h > 0 ? h : 1.6f, DarkWood); break;
            case "tree": { float th = h > 0 ? h : 7; Cy(0, 0, 0, 0.22f, th * 0.55f, DarkWood); Ba(0, th * 0.62f, 0, th * 0.22f, th * 0.3f, th * 0.22f, leaf); Ba(th * 0.1f, th * 0.82f, 0.2f, th * 0.16f, th * 0.2f, th * 0.16f, Mul(leaf, 0.85f)); break; }
            case "bush": Ba(0, 0.4f, 0, 0.55f, 0.45f, 0.4f, leaf); Ba(0.4f, 0.3f, 0.1f, 0.4f, 0.32f, 0.3f, Mul(leaf, 0.85f)); break;
            case "grass": { float gw = w > 0 ? w : 2; for (float x = -gw / 2 + 0.1f; x < gw / 2; x += 0.16f) B(x, 0.45f + 0.2f * MathF.Sin(x * 7), 0.15f * MathF.Sin(x * 13), 0.05f, 0.9f + 0.4f * MathF.Sin(x * 7), 0.05f, Mul(leaf, 1.3f)); break; }
            case "house": case "shed":
            {
                float hw = w > 0 ? w : 5, hh = h > 0 ? h : 3.8f, hd = o.F("d", t == "shed" ? 3 : 5);
                B(0, hh / 2, 0, hw, hh, hd, Plaster); Roof(L(0, hh, 0), hw + 0.6f, MathF.Min(2.4f, hw * 0.3f), hd + 0.5f);
                int n = Math.Max(1, (int)(hw / 2.2f)); float lit = o.F("lit", 0.3f);
                for (int i = 0; i < n; i++) { float x = -hw / 2 + (i + 0.5f) * hw / n; bool on = rng.NextDouble() < lit; B(x, 1.5f, hd / 2 + 0.02f, 0.7f, 0.95f, 0.05f, on ? Lit : Glass, on ? (byte)3 : (byte)0); if (hh > 4.6f) B(x, 3.9f, hd / 2 + 0.02f, 0.7f, 0.95f, 0.05f, Glass); }
                break;
            }
            case "tenement": case "factory":
            {
                float hw = w > 0 ? w : 9, hh = h > 0 ? h : 14, hd = t == "factory" ? 10 : 6; var wall = t == "factory" ? Mul(Rust, 0.8f) : Mul(Stone, 0.8f);
                B(0, hh / 2, 0, hw, hh, hd, wall); float lit = o.F("lit", 0.25f);
                for (float y = 2; y < hh - 1; y += 2.8f) for (float x = -hw / 2 + 1; x < hw / 2 - 0.5f; x += 1.9f) { bool on = rng.NextDouble() < lit; B(x, y, hd / 2 + 0.02f, 0.8f, 1.2f, 0.05f, on ? Lit : Glass, on ? (byte)3 : (byte)0); }
                if (t == "factory") Cy(hw * 0.3f, hh, 0, 0.8f, hh * 0.6f, Mul(Stone, 0.7f));
                break;
            }
            case "chimney": Cy(0, 0, 0, 0.9f, h > 0 ? h : 14, Mul(Stone, 0.7f)); break;
            case "crane": Cy(0, 0, 0, 0.3f, 16, Metal); B(4, 15.5f, 0, 12, 0.4f, 0.4f, Metal); B(8, 12, 0, 0.06f, 7, 0.06f, Black); break;
            case "water_tower": { float th = h > 0 ? h : 8; foreach (var (x, z) in new[] { (-0.9f, -0.9f), (0.9f, -0.9f), (-0.9f, 0.9f), (0.9f, 0.9f) }) Cy(x, 0, z, 0.08f, th, Metal); Cy(0, th, 0, 1.5f, 2.2f, Rust); break; }
            case "fence": { float fw = w > 0 ? w : 3; for (float x = -fw / 2; x <= fw / 2 + 0.01f; x += 0.75f) B(x, 0.5f, 0, 0.07f, 1.0f, 0.07f, DarkWood); B(0, 0.75f, 0, fw, 0.06f, 0.04f, DarkWood); B(0, 0.4f, 0, fw, 0.06f, 0.04f, DarkWood); break; }
            case "stone_wall": { float fw = w > 0 ? w : 4; B(0, (h > 0 ? h : 1) / 2, 0, fw, h > 0 ? h : 1, 0.45f, Stone); break; }
            case "wagon": { float ww = w > 0 ? w : 7.2f; B(0, 1.9f, 0, ww, 2.4f, 2.5f, Mul(Rust, 0.9f)); B(0, 0.62f, 0, ww, 0.18f, 2.2f, Black); foreach (float x in new[] { -ww * 0.33f, ww * 0.33f }) foreach (float z in new[] { -1.0f, 1.0f }) Cy(x, 0, z, 0.45f, 0.9f, Black); break; }
            case "rails": { float rw = w > 0 ? w : 40; foreach (float z in new[] { -0.72f, 0.72f }) B(0, 0.08f, z, rw, 0.12f, 0.07f, Metal); for (float x = -rw / 2; x < rw / 2; x += 0.7f) B(x, 0.03f, 0, 0.22f, 0.06f, 2.2f, DarkWood); break; }
            case "signal": Cy(0, 0, 0, 0.06f, 3.6f, Metal); B(0, 3.5f, 0.05f, 0.3f, 0.7f, 0.2f, Black); Ba(0, 3.65f, 0.16f, 0.08f, 0.08f, 0.08f, new Color(230, 40, 30, 255), 3); break;
            case "cart": B(0, 0.75f, 0, 1.9f, 0.5f, 1.0f, Wood); B(-1.3f, 0.7f, 0, 0.9f, 0.06f, 0.06f, DarkWood); foreach (float z in new[] { -0.55f, 0.55f }) { B(0.3f, 0.45f, z, 0.9f, 0.9f, 0.07f, DarkWood); } break;
            case "car": B(0, 0.7f, 0, 3.6f, 0.8f, 1.6f, Black); B(-0.2f, 1.35f, 0, 1.9f, 0.6f, 1.45f, Mul(Black, 2.2f)); foreach (float x in new[] { -1.2f, 1.2f }) foreach (float z in new[] { -0.8f, 0.8f }) Cy(x, 0.02f, z, 0.34f, 0.68f, Black); break;
            case "clock": B(0, 0.95f, 0, 0.5f, 1.9f, 0.3f, DarkWood); Cy(0, 1.45f, 0.16f, 0.17f, 0.04f, new Color(220, 214, 196, 255)); break;
            case "chair": B(0, 0.45f, 0, 0.42f, 0.05f, 0.42f, Wood); B(-0.19f, 0.72f, 0, 0.04f, 0.6f, 0.42f, Wood); foreach (var (x, z) in new[] { (-0.18f, -0.18f), (0.18f, -0.18f), (-0.18f, 0.18f), (0.18f, 0.18f) }) B(x, 0.22f, z, 0.04f, 0.45f, 0.04f, Wood); break;
            case "table": case "desk": case "lab_bench":
            {
                float tw = w > 0 ? w : t == "lab_bench" ? 2.2f : 1.4f; var c = t == "lab_bench" ? Metal : Wood;
                B(0, 0.76f, 0, tw, 0.06f, 0.75f, c); foreach (float x in new[] { -tw / 2 + 0.08f, tw / 2 - 0.08f }) foreach (float z in new[] { -0.3f, 0.3f }) B(x, 0.37f, z, 0.06f, 0.74f, 0.06f, c);
                if (t == "lab_bench") { Cy(-0.4f, 0.79f, 0, 0.06f, 0.3f, Glass); Cy(0.3f, 0.79f, 0.1f, 0.09f, 0.22f, Glass); }
                if (t == "desk") B(0.2f, 0.82f, 0, 0.4f, 0.03f, 0.3f, new Color(205, 198, 176, 255));
                break;
            }
            case "bed": B(0, 0.3f, 0, 1.9f, 0.3f, 0.95f, Wood); B(0, 0.5f, 0, 1.85f, 0.14f, 0.9f, new Color(150, 146, 136, 255)); B(-0.95f, 0.6f, 0, 0.06f, 0.9f, 0.95f, DarkWood); B(-0.6f, 0.62f, 0, 0.45f, 0.1f, 0.6f, new Color(196, 192, 180, 255)); break;
            case "wardrobe": B(0, 1.0f, 0, 1.2f, 2.0f, 0.55f, DarkWood); B(0, 1.0f, 0.28f, 0.02f, 1.8f, 0.02f, Black); break;
            case "shelf": { float sw = w > 0 ? w : 1.2f, sh = h > 0 ? h : 1.8f; B(0, sh / 2, 0, sw, sh, 0.32f, DarkWood); for (float y = 0.35f; y < sh; y += 0.42f) { B(0, y, 0.1f, sw - 0.08f, 0.03f, 0.3f, Wood); for (float x = -sw / 2 + 0.12f; x < sw / 2 - 0.1f; x += 0.11f) if (((int)(x * 31 + y * 17) & 3) != 0) B(x, y + 0.13f, 0.12f, 0.07f, 0.22f + 0.05f * MathF.Sin(x * 40), 0.18f, new Color((byte)(70 + 60 * MathF.Abs(MathF.Sin(x * 9))), (byte)48, (byte)40, (byte)255)); } break; }
            case "stove": B(0, 0.45f, 0, 0.8f, 0.9f, 0.6f, Black); Cy(0.2f, 0.9f, 0, 0.07f, 1.8f, Black); B(0, 0.4f, 0.31f, 0.3f, 0.2f, 0.02f, new Color(255, 120, 40, 255), 3); Light(band, L(0, 0.5f, 0.6f), Rgb(1, 0.45f, 0.15f), 1.2f, 4, true); break;
            case "rug": B(0, 0.012f, 0, w > 0 ? w : 1.8f, 0.02f, 1.1f, new Color(110, 44, 38, 255)); break;
            case "lamp_table": B(0, 0.3f, 0, 0.45f, 0.6f, 0.45f, Wood); Cy(0, 0.6f, 0, 0.03f, 0.22f, Metal); Ba(0, 0.9f, 0, 0.13f, 0.1f, 0.13f, Lit, 3); Light(band, L(0, 1.0f, 0.3f), Col("lamp", Rgb(1, 0.72f, 0.42f)), 1.4f, 5); break;
            case "painting": B(0, 0, 0, 0.7f, 0.5f, 0.04f, DarkWood); B(0, 0, 0.02f, 0.6f, 0.4f, 0.02f, new Color(96, 104, 92, 255)); break;
            case "gurney": B(0, 0.75f, 0, 1.9f, 0.08f, 0.7f, new Color(190, 194, 190, 255)); foreach (float x in new[] { -0.8f, 0.8f }) foreach (float z in new[] { -0.28f, 0.28f }) B(x, 0.37f, z, 0.04f, 0.72f, 0.04f, Metal); break;
            case "cage": { float cw = w > 0 ? w : 1.4f; B(0, 1.75f, 0, cw, 0.06f, 1.0f, Metal); B(0, 0.03f, 0, cw, 0.06f, 1.0f, Metal); for (float x = -cw / 2; x <= cw / 2 + 0.01f; x += 0.14f) B(x, 0.9f, 0.5f, 0.025f, 1.7f, 0.025f, Metal); break; }
            case "tank": Cy(0, 0, 0, 0.55f, h > 0 ? h : 2.0f, new Color(70, 110, 100, 200)); Cy(0, 0, 0, 0.6f, 0.12f, Metal); Cy(0, (h > 0 ? h : 2.0f), 0, 0.6f, 0.12f, Metal); break;
            case "machine": B(0, 0.8f, 0, w > 0 ? w : 1.6f, 1.6f, 0.9f, Mul(Metal, 1.2f)); Cy(0.3f, 1.6f, 0, 0.12f, 0.9f, Rust); Ba(-0.4f, 1.2f, 0.46f, 0.05f, 0.05f, 0.05f, new Color(230, 60, 40, 255), 3); break;
            case "vent": B(0, 0.25f, 0, w > 0 ? w : 1, 0.5f, 0.6f, Metal); break;
            case "pipe": B(0, 0, 0, w > 0 ? w : 6, 0.22f, 0.22f, Rust); break;
            case "glass_wall": B(0, (h > 0 ? h : 2.4f) / 2, 0, w > 0 ? w : 3, h > 0 ? h : 2.4f, 0.04f, new Color(120, 150, 150, 70)); break;
            case "kiosk": B(0, 1.1f, 0, 1.8f, 2.2f, 1.4f, DarkWood); B(0, 2.3f, 0.2f, 2.2f, 0.1f, 1.9f, RoofC); break;
            case "laundry": B(0, 2.1f, 0, w > 0 ? w : 4, 0.02f, 0.02f, Black); for (float x = -1.5f; x < 1.6f; x += 0.75f) B(x, 1.75f, 0, 0.55f, 0.7f, 0.02f, new Color((byte)(150 + 40 * MathF.Sin(x * 3)), (byte)150, (byte)146, (byte)255)); break;
            case "well": Cy(0, 0, 0, 0.7f, 0.8f, Stone); foreach (float x in new[] { -0.6f, 0.6f }) B(x, 1.3f, 0, 0.08f, 1.2f, 0.08f, DarkWood); Roof(L(0, 1.9f, 0), 1.8f, 0.5f, 1.2f); break;
            case "hay": B(0, 0.4f, 0, w > 0 ? w : 1.4f, 0.8f, 0.9f, new Color(150, 124, 60, 255)); break;
            case "sacks": Ba(-0.3f, 0.22f, 0, 0.36f, 0.24f, 0.3f, new Color(120, 104, 78, 255)); Ba(0.3f, 0.22f, 0.05f, 0.36f, 0.24f, 0.3f, new Color(110, 96, 72, 255)); Ba(0, 0.6f, 0, 0.36f, 0.22f, 0.3f, new Color(126, 110, 82, 255)); break;
            case "woodpile": for (int r = 0; r < 3; r++) for (float x = -0.6f + r * 0.1f; x < 0.6f - r * 0.1f; x += 0.22f) Cy(x, r * 0.2f, 0, 0.1f, 0.2f, Wood); break;
            case "rock": Ba(0, 0.3f, 0, 0.6f, 0.4f, 0.5f, Stone); break;
            case "log": B(0, 0.2f, 0, w > 0 ? w : 2.2f, 0.4f, 0.4f, DarkWood); break;
            case "wheel": { v = NewVis(band); v.Spin = o.F("spin", 0.25f); float r = o.F("r", 2.2f); for (int i = 0; i < 8; i++) { float a = i * MathF.PI / 4; Add(pos + new Vector3(MathF.Cos(a) * r * 0.5f, MathF.Sin(a) * r * 0.5f + r, 0), new Vector3(r, 0.12f, 0.6f), DarkWood, 0, 0, a * 180 / MathF.PI); } break; }
            case "door_vis": B(0, 1.05f, 0, 0.95f, 2.1f, 0.08f, DarkWood); Ba(0.35f, 1.0f, 0.06f, 0.035f, 0.035f, 0.035f, Metal); break;
            case "lever": case "valve": case "switch": B(0, 0.5f, 0, 0.16f, 1.0f, 0.12f, Metal); B(0, 0.95f, 0.1f, 0.2f, 0.26f, 0.06f, Rust); break;
            case "window": Window(pos, w > 0 ? w : 0.9f, h > 0 ? h : 1.1f, o.B("lit")); break;
            default: B(0, 0.4f, 0, 0.6f, 0.8f, 0.6f, Stone); break;
        }
    }

    void NpcVis(TrailNpc n)
    {
        var m = KitModel.Get(Path.Combine(Game.Dir, "assets", "models", "cast", n.Model + ".glb"));
        if (m != null) actors[n] = new ModelActor(m);
    }

    void BuildView()
    {
        // light and air
        var sky = Col("sky", Rgb(0.5f, 0.55f, 0.58f)); float expo = Data.F("exposure", 1.35f);
        env.SkyTop = Mul(sky, 0.75f); env.SkyBottom = sky;
        var sd = Data.Has("sun_dir") ? Data.FA("sun_dir") : new[] { 0.42f, -0.62f, -0.42f };
        env.SunDir = Vector3.Normalize(new Vector3(sd[0], sd[1], sd[2]));
        env.SunCol = Col("sun", Rgb(0.82f, 0.88f, 0.94f)); env.SunPower = Data.F("sun_energy", 1) * expo;
        var amb = Col("ambient", Rgb(0.6f, 0.66f, 0.72f)); float ae = Data.F("ambient_energy", 0.5f) * 1.5f * expo;
        ambBase = amb; ambE = ae;
        env.AmbSky = Mul(amb, ae * 0.7f); env.AmbGround = Mul(amb, ae * 0.4f);
        env.Fog = Col("fog", Rgb(0.5f, 0.55f, 0.58f)); env.FogDensity = Data.F("fog", 0.03f) * 0.6f;

        foreach (var d in Data.A("dressing"))
        {
            int lane = d.I("lane"); int band = d.Has("band") ? d.I("band") : d.F("dz") <= 1 ? lane : 1;
            float z = d.Has("z") ? d.F("z") : Lz(lane) + d.F("dz");
            Place(d.S("t"), new Vector3(d.F("x"), d.F("y"), z), band, d, d.F("rot"), d.F("s", 1));
        }
        foreach (var l in Data.A("lights"))
        {
            var lc = l.Has("color") ? l.FA("color") : new[] { 1f, 0.72f, 0.42f };
            Light(l.Has("band") ? l.I("band") : l.I("lane"), new Vector3(l.F("x"), l.F("y"), l.Has("z") ? l.F("z") : Lz(l.I("lane"))), Rgb(lc[0], lc[1], lc[2]), l.F("energy", 2), l.F("range", 8), l.B("flicker"));
        }
        // background: a far ground, the town or the forest behind, silhouettes in front
        var bg = Data.O("background"); float Lgt = Data.F("length", 200); string kind = bg.S("kind", "village");
        NewVis(-9);
        Add(new Vector3(Lgt * 0.5f, bg.F("ground_y", -0.06f), -40), new Vector3(Lgt + 120, 0.1f, 80), Look(bg.S("ground", "dirt")));
        for (float x = -30; x < Lgt + 30;)
        {
            switch (kind)
            {
                case "village":
                    Place("house", new Vector3(x, 0, -13 - Rnd(0, 6)), -9, default, Rnd(-0.15f, 0.15f), 1, Rnd(4, 7), Rnd(3.2f, 5.5f));
                    if (rng.NextDouble() < 0.6) Place("tree", new Vector3(x + 3, 0, -20 - Rnd(0, 25)), -9);
                    x += Rnd(6, 10); break;
                case "forest": for (int i = 0; i < 3; i++) Place("tree", new Vector3(x + Rnd(0, 3), 0, -6 - Rnd(0, 40)), -9, default, 0, 1, 0, Rnd(9, 16)); x += Rnd(2, 4); break;
                case "city": Place("tenement", new Vector3(x, 0, -16 - Rnd(0, 10)), -9, default, 0, 1, Rnd(7, 11), Rnd(10, 22)); x += Rnd(9, 13); break;
                case "industrial": Place("factory", new Vector3(x, 0, -30 - Rnd(0, 15)), -9, default, 0, 1, Rnd(16, 26), Rnd(8, 14)); if (rng.NextDouble() < 0.5) Place("crane", new Vector3(x + 8, 0, -22), -9); x += Rnd(20, 30); break;
                case "clinic": Place("tenement", new Vector3(x, 0, -20 - Rnd(0, 8)), -9, default, 0, 1, 14, Rnd(12, 16)); x += Rnd(15, 18); break;
                default: x += 10; break;
            }
        }
        foreach (var lm in bg.A("landmarks"))
        {
            Place(lm.S("t"), new Vector3(lm.F("x"), lm.F("y"), lm.F("z")), -9, lm, lm.F("rot"), lm.F("s", 1));
            if (lm.B("red_lamps")) for (int i = 0; i < 3; i++) Add(new Vector3(lm.F("x") - 6 + i * 6, lm.F("h", 18) * (0.7f + 0.12f * i), lm.F("z") + 5.2f), new Vector3(0.5f), new Color(255, 30, 16, 255), 3);
        }
        var fg = bg.Has("foreground") ? bg.SA("foreground") : new[] { "post" };
        for (float fx = -10; fx < Lgt + 10 && fg.Length > 0; fx += Rnd(5, 11))
            Place(fg[rng.Next(fg.Length)], new Vector3(fx, 0, 2.3f + Rnd(0, 1.2f)), 1, default, 0, 1, Rnd(2, 4), Rnd(1, 2.6f));

        // things that move
        foreach (var c in Crates.Values)
        {
            var s = c.Solid; var v = NewVis(s.Lane); float w = s.X1 - s.X0, h = s.Y1 - s.Y0;
            Add(new Vector3(0, h / 2, 0), new Vector3(w, h, c.D), Wood); Add(new Vector3(0, h - 0.03f, 0), new Vector3(w + 0.03f, 0.05f, c.D + 0.03f), DarkWood);
            Add(new Vector3(0, h / 2, c.D / 2 + 0.005f), new Vector3(w * 0.9f, 0.06f, 0.02f), DarkWood, 0, 0, 40);
            v.Offset = () => new Vector3((s.X0 + s.X1) * 0.5f, s.Y0, Lz(s.Lane));
        }
        foreach (var g in Gates.Values)
        {
            var s = g.Solid; var v = NewVis(s.Lane);
            Add(new Vector3((s.X0 + s.X1) * 0.5f, (s.Y0 + s.Y1) * 0.5f, Lz(s.Lane)), new Vector3(s.X1 - s.X0, s.Y1 - s.Y0, 2.6f), Look(g.Look));
            v.Offset = () => new Vector3(0, g.Lift * g.K, 0);
        }
        foreach (var l in Lifts.Values)
        {
            var s = l.Solid; var v = NewVis(s.Lane);
            Add(new Vector3((s.X0 + s.X1) * 0.5f, -0.1f, Lz(s.Lane)), new Vector3(s.X1 - s.X0, 0.2f, 2.2f), Wood);
            foreach (float xx in new[] { s.X0, s.X1 }) Add(new Vector3(xx, 3, Lz(s.Lane) - 0.9f), new Vector3(0.04f, 6, 0.04f), Metal);
            v.Offset = () => new Vector3(0, s.Y1, 0);
        }
        foreach (var lv in Levers)
        {
            Place(lv.Cfg.S("look", "lever"), new Vector3(lv.X, lv.Y, Lz(lv.Lane) - 0.7f), lv.Lane);
            var v = NewVis(lv.Lane); Add(new Vector3(0, 0.22f, 0), new Vector3(0.05f, 0.5f, 0.05f), Wood);
            v.Offset = () => new Vector3(lv.X + (lv.On ? 0.12f : -0.12f), lv.Y + 0.95f, Lz(lv.Lane) - 0.6f);
        }
        foreach (var d in Doors) if (d.Draw) Place("door_vis", new Vector3(d.X, d.Y, d.ToLane < d.Lane ? Lz(d.Lane) - 1.25f : Lz(d.Lane) + 1.45f), d.Lane);
        foreach (var e in Evid)
        {
            var v = NewVis(e.Lane); var ev = e;
            Add(new Vector3(e.X, e.Y + 0.02f, Lz(e.Lane) + 0.15f), new Vector3(0.2f, 0.02f, 0.14f), new Color(240, 228, 190, 255), 3);
            v.Shown = () => !ev.Taken || (ev.HideT >= 0 && ev.HideT < 1);
        }
        foreach (var hz in Hazards)
        {
            var h = hz.Cfg; var z0 = Lz(hz.Lane); var hzz = hz;
            switch (hz.Type)
            {
                case "searchlight": Place(h.S("tower", "post") == "water_tower" ? "water_tower" : "post", new Vector3(h.F("x"), 0, z0 - 3), hz.Lane, default, 0, 1, 0, h.F("y")); break;
                case "train":
                {
                    Place("rails", new Vector3((h.F("x0") + h.F("x1")) * 0.5f, h.F("y"), -10), hz.Lane, default, MathF.PI * 0.5f, 1, 60);
                    var v = NewVis(hz.Lane); float cx = (h.F("x0") + h.F("x1")) * 0.5f;
                    for (int i = 0; i < 6; i++) { Add(new Vector3(0, 1.9f, -i * 7.5f), new Vector3(2.5f, 2.4f, 7.2f), Mul(Rust, 0.9f)); Add(new Vector3(0, 0.5f, -i * 7.5f), new Vector3(2.2f, 0.7f, 6.6f), Black); }
                    Add(new Vector3(0, 2.0f, 3.7f), new Vector3(0.4f), Lit, 3);
                    v.Offset = () => new Vector3(cx, h.F("y"), hzz.CarsZ);
                    break;
                }
                case "crusher":
                {
                    var s = hz.Solid; var v = NewVis(hz.Lane);
                    Add(new Vector3((s.X0 + s.X1) * 0.5f, 0.7f, z0), new Vector3(s.X1 - s.X0, 1.4f, 2), Metal); Add(new Vector3((s.X0 + s.X1) * 0.5f, 4, z0), new Vector3(0.3f, 6, 0.3f), Rust);
                    v.Offset = () => new Vector3(0, s.Y0, 0);
                    break;
                }
                case "fire":
                {
                    var v = NewVis(-9);
                    for (int i = 0; i < 10; i++) Add(new Vector3(-0.4f * i, 1.0f + 0.3f * MathF.Sin(i * 1.7f), (i % 3 - 1) * 0.8f), new Vector3(0.8f, 2.6f, 0.7f), new Color(255, 110 + 12 * (i % 4), 30, 255), 3);
                    v.Offset = () => new Vector3(hzz.X, hzz.Y + 0.25f * MathF.Sin(T * 9), Lz(Girl.Lane)); v.Shown = () => hzz.On;
                    break;
                }
            }
        }
        // the girl
        var gm = KitModel.Get(Path.Combine(Game.Dir, "assets", "models", "girl_v2.glb"));
        if (gm != null)
        {
            girlAnim = new GirlAnim(gm, Girl);
            if (!Game.Args.ContainsKey("no-plant")) planter = new FootPlanter(gm, Girl);
            if (Game.Args.ContainsKey("audit") && Solver != null) Audit = new FootAudit(gm, Girl, girlAnim);
        }
        cam = new Camera3D(Girl.Pos + new Vector3(-1, 0.9f, 3.2f), Girl.Pos, Vector3.UnitY, Data.F("fov", 52), CameraProjection.Perspective);
    }

    // ---- input -----------------------------------------------------------------------------------------------
    void PlayerInput()
    {
        if (Hud.Blocking) { Girl.InX = 0; return; }
        float ax = (IsKeyDown(KeyboardKey.D) || IsKeyDown(KeyboardKey.Right) ? 1 : 0) - (IsKeyDown(KeyboardKey.A) || IsKeyDown(KeyboardKey.Left) ? 1 : 0);
        bool pad = IsGamepadAvailable(0);
        if (pad) { float sx = GetGamepadAxisMovement(0, GamepadAxis.LeftX); if (MathF.Abs(sx) > 0.25f) ax = sx; if (IsGamepadButtonDown(0, GamepadButton.LeftFaceRight)) ax = 1; if (IsGamepadButtonDown(0, GamepadButton.LeftFaceLeft)) ax = -1; }
        float sy = pad ? GetGamepadAxisMovement(0, GamepadAxis.LeftY) : 0;
        Girl.InX = Math.Clamp(ax, -1, 1);
        Girl.InUp = IsKeyDown(KeyboardKey.W) || IsKeyDown(KeyboardKey.Up) || sy < -0.5f || (pad && IsGamepadButtonDown(0, GamepadButton.LeftFaceUp));
        Girl.InDown = IsKeyDown(KeyboardKey.S) || IsKeyDown(KeyboardKey.Down) || sy > 0.5f || (pad && IsGamepadButtonDown(0, GamepadButton.LeftFaceDown));
        Girl.InRun = IsKeyDown(KeyboardKey.LeftShift) || IsKeyDown(KeyboardKey.RightShift) || (pad && GetGamepadAxisMovement(0, GamepadAxis.RightTrigger) > 0.3f);
        Girl.InCrouch = IsKeyDown(KeyboardKey.C) || IsKeyDown(KeyboardKey.LeftControl) || (pad && IsGamepadButtonDown(0, GamepadButton.RightFaceRight));
        Girl.InGrab = IsKeyDown(KeyboardKey.E) || (pad && IsGamepadButtonDown(0, GamepadButton.RightFaceLeft));
        if (TrailTouch.On)
        {   // the touch stick and buttons, on top of whatever else is plugged in
            if (TrailTouch.X != 0) Girl.InX = Math.Clamp(TrailTouch.X * 1.25f, -1, 1);
            Girl.InUp |= TrailTouch.Y > 0.55f; Girl.InDown |= TrailTouch.Y < -0.55f;
            Girl.InRun |= TrailTouch.Run; Girl.InCrouch |= TrailTouch.Crouch; Girl.InGrab |= TrailTouch.UseHeld;
        }
        if (jumpPressed) { Girl.InJump = true; jumpPressed = false; }
        if (usePressed) { wantInteract = true; usePressed = false; }
    }
    bool jumpPressed, usePressed;

    /// <summary>Key presses are read once a frame (a frame can hold no step, or two).</summary>
    void ReadPresses()
    {
        bool pad = IsGamepadAvailable(0);
        TrailTouch.Frame(Solver == null && !Hud.Blocking);
        if (TrailTouch.JumpPressed) jumpPressed = true;
        if (TrailTouch.UsePressed) usePressed = true;
        if (IsKeyPressed(KeyboardKey.Space) || (pad && IsGamepadButtonPressed(0, GamepadButton.RightFaceDown))) jumpPressed = true;
        if (IsKeyPressed(KeyboardKey.E) || (pad && IsGamepadButtonPressed(0, GamepadButton.RightFaceLeft))) usePressed = true;
        if (Hud.Paused) { int c = Hud.PauseChoice(); if (c == 2) Restart = true; else if (c == 3) ToTitle = true; }
        else if (IsKeyPressed(KeyboardKey.Escape) || TrailTouch.PausePressed || (pad && IsGamepadButtonPressed(0, GamepadButton.MiddleRight))) { if (Solver == null) Hud.PauseMenu(); else ToTitle = true; }
    }

    // ---- a frame ---------------------------------------------------------------------------------------------
    /// <summary>The pose she is drawn in for this step (the animation, then the foot planter); also what the audit reads.</summary>
    public void PoseStep(float dt)
    {
        if (girlAnim == null) return;
        girlAnim.Update(dt);
        planter?.Apply(girlAnim, dt);
        girlAnim.Solve();
        Audit?.Measure(dt);
    }

    void DrawShape(in Shp s, Vector3 off)
    {
        var p = s.P + off;
        if (s.Kind == 3 && !Gfx.InShadowPass) Gfx.Flash(0.85f);
        switch (s.Kind)
        {
            case 4:
                // (a model that is missing or will not load is a box of its size, so the level still reads)
                if (!Gfx.Prop(s.Model, s.S, s.Yaw, false, p)) Gfx.BoxR(p + new Vector3(0, s.S.Y / 2, 0), s.S, s.Yaw, new Color(120, 110, 100, 255));
                Gfx.RebindMaterial();
                break;
            case 1: Gfx.Cylinder(p, s.S.X, s.S.Y, s.C); break;
            case 2: Gfx.Ellipsoid(p, s.S, s.C); break;
            default:
                if (s.Tilt != 0) Gfx.BoxA(p, s.S, Vector3.UnitZ, s.Tilt, s.C);
                else if (s.Yaw != 0) Gfx.BoxR(p, s.S, s.Yaw, s.C);
                else Gfx.Box(p, s.S, s.C);
                break;
        }
        if (s.Kind == 3 && !Gfx.InShadowPass) Gfx.Flash(0);
    }

    void Scene(bool shadow)
    {
        int l = Girl.State != "door" ? Girl.Lane : Math.Min(Girl.Lane, Girl.StLane);
        float cx = cam.Position.X;
        foreach (var v in vis)
        {
            if (!(v.Band <= l || v.Band <= -3)) continue;
            if (v.Shown != null && !v.Shown()) continue;
            var off = v.Offset?.Invoke() ?? Vector3.Zero;
            float reach = v.Band <= -3 ? 90 : 34;
            if (v.Offset == null && (v.X1 < cx - reach || v.X0 > cx + reach)) continue;
            if (shadow && v.Band <= -3) continue;
            if (v.Spin != 0)
            {   // a mill wheel: its spokes turn about the hub
                foreach (var s in v.Shapes) { var q = s; q.Tilt += -v.Spin * T * 180 / MathF.PI; float a = q.Tilt * MathF.PI / 180, r = s.S.X * 0.5f; var hub = s.P - new Vector3(MathF.Cos(s.Tilt * MathF.PI / 180) * r, MathF.Sin(s.Tilt * MathF.PI / 180) * r, 0); q.P = hub + new Vector3(MathF.Cos(a) * r, MathF.Sin(a) * r, 0); DrawShape(q, off); }
                continue;
            }
            foreach (var s in v.Shapes) DrawShape(s, off);
        }
        foreach (var hz in Hazards)
            if (hz.Type == "searchlight" && hz.On && !shadow)
            {
                var src = new Vector3(hz.Cfg.F("x"), hz.Cfg.F("y"), Lz(hz.Lane) - 3); var dst = new Vector3(hz.SpotX, hz.SpotY + 0.03f, Lz(hz.Lane));
                Gfx.Flash(0.9f); Gfx.Cylinder(dst, hz.Cfg.F("width", 1.4f) * 0.5f, 0.02f, new Color(255, 255, 240, 255)); Gfx.Rod(src, dst, 0.03f, new Color(230, 240, 255, 255)); Gfx.Flash(0);
            }
        if (girlAnim != null)
        {
            int hd = ModelAnim.Node(girlAnim.Model, "Head");
            KitChar.DrawPose(girlAnim.Model, girlAnim.SkinM, hd >= 0 ? girlAnim.World[hd].Translation : Girl.Pos + new Vector3(0, 1.1f, 0));
        }
        foreach (var n in NpcOrder)
        {
            if (!actors.TryGetValue(n, out var a)) continue;
            int band = n.Cfg.Has("band") ? n.Cfg.I("band") : n.Lane;
            if (!(band <= l || band <= -3) || MathF.Abs(n.Pos.X - cx) > 30) continue;
            KitChar.DrawPose(a.Model, a.SkinM, a.NodePos("Head"));
            if (n.LanternR > 0 && !shadow) { Gfx.Flash(0.9f); Gfx.Ball(a.NodePos("RightHand") + new Vector3(0, -0.12f, 0), 0.06f, Lit); Gfx.Flash(0); }
        }
        Gfx.RebindMaterial();
    }

    public void Draw(float dt)
    {
        ReadPresses();
        Audio.Update();
        // people's poses for this frame
        float fdt = Hud.Paused ? 0 : MathF.Min(GetFrameTime(), 0.05f);
        if (Audit == null) PoseStep(fdt);
        foreach (var n in NpcOrder)
            if (actors.TryGetValue(n, out var a))
                a.Update(n.Anim, n.AnimScale, fdt, Matrix4x4.CreateScale(n.Scale) * Matrix4x4.CreateRotationY(n.Yaw) * Matrix4x4.CreateTranslation(n.Pos));
        // camera
        float z = Girl.State != "door" ? Lz(Girl.Lane) : Girl.Pos.Z;
        bool chase = NpcOrder.Any(n => n.State == "chase"), inside = Girl.Lane < 0;
        float back = Data.F("cam_dist", 5.4f) * (inside ? 0.8f : 1) * (chase ? 1.22f : 1);
        var want = new Vector3(Girl.Pos.X - 1 + Girl.Speed * 0.25f, Girl.Pos.Y + 0.9f + (chase ? 0.25f : 0), z + back);
        cam.Position = camSet ? Vector3.Lerp(cam.Position, want, 1 - MathF.Exp(-fdt * 2.6f)) : want; camSet = true;
        var sway = new Vector3(MathF.Sin(T * 0.7f) * 0.012f, MathF.Cos(T * 0.9f) * 0.008f, 0);
        if (Shake > 0) { Shake = MathF.Max(0, Shake - fdt); sway += new Vector3(Rnd(-1, 1), Rnd(-1, 1), 0) * Shake * 0.08f; }
        cam.Target = new Vector3(cam.Position.X + 2.75f, Girl.Pos.Y + 0.76f, z - 0.3f) + sway;
        Audio.Ear = cam.Position;
        Tension(fdt);
        // the eight lights nearest her that are in view
        int l = Girl.State != "door" ? Girl.Lane : Math.Min(Girl.Lane, Girl.StLane);
        // with the roofs casting their shadow nothing but the lamps lights a room: they carry more, the air a little
        // more, and she is always read against the dark by a faint light of the sky's colour from the camera's side
        bool shade = Gfx.ShadowsReady && Gfx.ShadowsEnabled;
        float lampGain = shade ? 1.35f : 1f;
        env.AmbSky = Mul(ambBase, ambE * 0.7f * (shade ? 1.3f : 1f)); env.AmbGround = Mul(ambBase, ambE * 0.4f * (shade ? 1.3f : 1f));
        env.Lights.Clear();
        var cand = new List<(float d, PLight p)>();
        foreach (var (band, pl, flicker) in lights)
        {
            if (!(band <= l || band <= -3)) continue;
            float d = MathF.Abs(pl.Pos.X - Girl.Pos.X) + MathF.Abs(pl.Pos.Z - z) * 0.5f; if (d > 26) continue;
            var q = pl; if (flicker) q.Intensity *= 0.85f + 0.15f * MathF.Sin(T * 17 + pl.Pos.X);
            q.Intensity *= lampGain;
            cand.Add((d, q));
        }
        foreach (var n in NpcOrder) if (n.LanternR > 0 && actors.TryGetValue(n, out var a)) cand.Add((MathF.Abs(n.Pos.X - Girl.Pos.X) - 4, new PLight(a.NodePos("RightHand") + new Vector3(0, 0, 0.3f), n.LanternR * 2.2f, new Color(255, 184, 102, 255), 2.2f)));
        foreach (var hz in Hazards)
        {
            if (hz.Type == "searchlight" && hz.On) cand.Add((MathF.Abs(hz.SpotX - Girl.Pos.X) - 6, new PLight(new Vector3(hz.SpotX, hz.SpotY + 1.2f, Lz(hz.Lane) + 0.4f), 3.2f, new Color(240, 246, 255, 255), 6)));
            if (hz.Type == "fire" && hz.On) cand.Add((-9, new PLight(new Vector3(hz.X + 0.5f, hz.Y + 1.5f, Lz(Girl.Lane) + 1), 12, new Color(255, 128, 50, 255), 5 + 1.5f * MathF.Sin(T * 13))));
        }
        if (shade) cand.Add((-99, new PLight(Girl.Pos + new Vector3(-0.5f, 1.5f, 2.2f), 3.2f, Mul(ambBase, 1.5f), 0.4f)));
        foreach (var (_, p) in cand.OrderBy(c => c.d).Take(8)) env.Lights.Add(p);

        if (Gfx.BeginShadowPass(env, new Vector3(Girl.Pos.X + 2, Girl.Pos.Y, z - 2), 44)) { Scene(true); Gfx.EndShadowPass(); }
        BeginDrawing();
        post ??= new TrailPost();
        bool glow = post.On && post.Begin();
        ClearBackground(env.SkyBottom);
        DrawRectangleGradientV(0, 0, GetScreenWidth(), GetScreenHeight(), env.SkyTop, env.SkyBottom);
        BeginMode3D(cam);
        Gfx.Apply(env, cam.Position);
        Gfx.BindShadows(true);
        Scene(false);
        if (glow) post.Haloes(cam, env.Lights, Data.F("vfog", 0.03f));
        EndMode3D();
        if (glow) post.End(Data.F("saturation", 1f), Data.F("glow", 0.85f));
        if (Data.B("rain")) Rain();
        // the marks over those who have noticed her
        foreach (var n in NpcOrder)
        {
            if (!n.Hostile || MathF.Abs(n.Pos.X - Girl.Pos.X) > 20) continue;
            string mk = n.State is "chase" or "alarm" ? "!" : n.Meter > 0.02f || n.State == "search" ? "?" : null;
            if (mk == null) continue;
            var sp = GetWorldToScreen(n.Pos + new Vector3(0, 2.15f * n.Scale, 0), cam);
            float a = mk == "!" ? 1 : Math.Clamp(MathF.Max(n.Meter, n.State == "search" ? 0.35f : 0), 0, 1);
            DrawText(mk, (int)sp.X - 6, (int)sp.Y - 20, 40, mk == "!" ? new Color(242, 51, 38, (int)(255 * a)) : new Color(255, 217, 128, (int)(255 * a)));
        }
        if (Solver == null && !Hud.Blocking) TrailTouch.Draw("USE");
        Hud.Draw();
        EndDrawing();
        if (Game.Args.TryGetValue("shots", out var sd) && Solver != null && !Solver.Finished)
        {
            int f = (int)(Solver.Total * 60f);
            float until = Game.Args.TryGetValue("shots-until", out var su) && float.TryParse(su, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float uu) ? uu : 30;
            if (f % 45 == 0 && Solver.Total < until) { System.IO.Directory.CreateDirectory(sd); var img = LoadImageFromScreen(); ExportImage(img, Path.Combine(sd, $"ch{Idx + 1}_{f:0000}.png")); UnloadImage(img); }
            if (Solver.Total >= until) Solver.Done(true, "pictures taken");
        }
    }

    void Rain()
    {
        float roof = World.Ceiling(Girl.Pos.X, Girl.Pos.Y + 0.1f, Girl.Lane) - Girl.Pos.Y;
        if (roof <= 6) return;
        int W = GetScreenWidth(), H = GetScreenHeight(); var c = new Color(180, 200, 216, 70);
        for (int i = 0; i < 220; i++)
        {
            float x = (i * 97.3f + T * 220) % W, y = (i * 53.7f + T * (900 + (i % 7) * 60)) % H;
            DrawLine((int)x, (int)y, (int)(x - 3), (int)(y + 16 + i % 9), c);
        }
    }

    TrailPost post; Color ambBase; float ambE;
    public void Dispose() { Audio.Dispose(); post?.Dispose(); post = null; }
}
