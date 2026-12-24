using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>Procedural art for every prop. Each draws in local space, origin at the bottom centre, +Z = front.</summary>
public static class PropArt
{
    static void B(float x, float y, float z, float sx, float sy, float sz, Color c) => Gfx.BoxB(x, y, z, sx, sy, sz, c);
    static Color C(int r, int g, int b, int a = 255) => U.C(r, g, b, a);
    static int H(int a, int b) => (int)(((uint)(a * 73856093) ^ (uint)(b * 19349663)) & 0x7fffffff);
    static void Wheel(Vector3 c, Vector3 axis, float r, float w)
    {
        Gfx.Rod(c - axis * w / 2, c + axis * w / 2, r, C(25, 25, 25));
        Gfx.Rod(c - axis * (w / 2 + 0.005f), c + axis * (w / 2 + 0.005f), r * 0.45f, C(150, 150, 155));
    }
    static readonly Color Wood = U.C(160, 118, 70), WoodDark = U.C(110, 78, 45), CardboardCol = U.C(185, 145, 95);
    // Real materials and models (assets/env, CC0 - see assets/env/CREDITS.txt). Gfx.Prop draws a Poly Haven model
    // and returns false when its files are missing, in which case the box-built version below it is drawn.
    static void WoodOn() => Gfx.Surf(Gfx.Wood);
    static void PlainOn() => Gfx.Surf(Gfx.Plain);

    // =============================================================== WAREHOUSE
    public static void Rack(Prop p)
    {
        var blue = C(40, 70, 140); var orange = C(225, 120, 30);
        float hx = p.Size.X / 2 - 0.05f, hz = p.Size.Z / 2 - 0.06f;
        foreach (var x in new[] { -hx, 0, hx }) foreach (var z in new[] { -hz, hz }) B(x, 0, z, 0.1f, p.Size.Y, 0.1f, blue);
        float[] levels = { 0.12f, 1.42f, 2.72f, 4.02f };
        for (int li = 0; li < levels.Length; li++)
        {
            float y = levels[li];
            B(0, y, -hz, p.Size.X, 0.12f, 0.08f, orange);
            B(0, y, hz, p.Size.X, 0.12f, 0.08f, orange);
            B(0, y + 0.12f, 0, p.Size.X - 0.1f, 0.03f, p.Size.Z - 0.1f, C(80, 82, 88));
            if (li == levels.Length - 1) break;
            for (int s = 0; s < 4; s++)
            {
                int h = H(p.Variant * 13 + li, s);
                float sx = -p.Size.X / 2 + 0.6f + s * (p.Size.X - 1.2f) / 3f;
                int type = h % 5;
                float by = y + 0.15f;
                if (type == 0) continue;
                if (type == 1 || type == 2)
                {
                    B(sx, by, 0, 0.95f, 0.12f, 1.0f, Wood);
                    float bh = 0.6f + (h % 7) * 0.08f;
                    B(sx, by + 0.12f, 0, 0.9f, bh, 0.95f, U.Mul(CardboardCol, 0.85f + (h % 5) * 0.05f));
                    B(sx, by + 0.12f + bh - 0.1f, 0.48f, 0.9f, 0.05f, 0.02f, C(200, 190, 160));
                }
                else if (type == 3)
                {
                    for (int k = 0; k < 2; k++) Gfx.Cylinder(new Vector3(sx - 0.22f + k * 0.44f, by, 0), 0.22f, 0.75f, k == 0 ? C(30, 80, 160) : C(160, 40, 35));
                }
                else
                {
                    B(sx, by, 0, 0.95f, 0.12f, 1.0f, Wood);
                    B(sx, by + 0.12f, 0, 0.92f, 0.9f, 0.96f, C(215, 220, 225, 255));
                }
            }
        }
    }

    public static void PalletStack(Prop p)
    {
        WoodOn(); B(0, 0, 0, p.Size.X, 0.14f, p.Size.Z, Wood); PlainOn();
        int layers = Math.Max(1, (int)((p.Size.Y - 0.14f) / 0.55f));
        for (int l = 0; l < layers; l++)
            for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++)
                {
                    int h = H(p.Variant + l, i * 2 + j);
                    float bx = (i - 0.5f) * p.Size.X * 0.5f, bz = (j - 0.5f) * p.Size.Z * 0.5f;
                    B(bx, 0.14f + l * 0.55f, bz, p.Size.X * 0.48f, 0.53f, p.Size.Z * 0.48f, U.Mul(CardboardCol, 0.82f + (h % 6) * 0.05f));
                }
        B(0, 0.14f + layers * 0.55f - 0.3f, 0, p.Size.X + 0.02f, 0.04f, p.Size.Z + 0.02f, C(40, 40, 40));
    }

    public static void Crate(Prop p)
    {
        float s = p.Size.X, h = p.Size.Y, d = p.Size.Z;
        WoodOn();
        B(0, 0, 0, s, h, d, p.Tint.A == 0 ? Wood : p.Tint);
        var dk = WoodDark;
        foreach (var x in new[] { -1, 1 }) foreach (var z in new[] { -1, 1 }) B(x * (s / 2 - 0.04f), 0, z * (d / 2 - 0.04f), 0.1f, h, 0.1f, dk);
        B(0, 0, 0, s + 0.02f, 0.08f, d + 0.02f, dk);
        B(0, h - 0.08f, 0, s + 0.02f, 0.08f, d + 0.02f, dk);
        Gfx.BoxA(new Vector3(0, h / 2, d / 2 + 0.01f), new Vector3(0.08f, h * 1.25f, 0.03f), Vector3.UnitZ, 42, dk);
        Gfx.BoxA(new Vector3(s / 2 + 0.01f, h / 2, 0), new Vector3(0.03f, h * 1.25f, 0.08f), Vector3.UnitX, 42, dk);
        PlainOn();
    }

    public static void Cardboard(Prop p)
    {
        if (Gfx.Prop("cardboard_box_01", p.Size, (p.Variant % 2) * 180, stretch: true))
        {
            if (p.Variant % 2 == 0) Gfx.Prop("cardboard_box_01", new Vector3(p.Size.X * 0.7f, p.Size.Y * 0.5f, p.Size.Z * 0.7f), 90, true, new Vector3(0.1f, p.Size.Y, 0.05f));
            return;
        }
        B(0, 0, 0, p.Size.X, p.Size.Y, p.Size.Z, U.Mul(CardboardCol, 0.9f + (p.Variant % 3) * 0.05f));
        B(0, p.Size.Y, 0, 0.12f, 0.005f, p.Size.Z + 0.01f, C(200, 185, 150));
        if (p.Variant % 2 == 0) B(0.1f, p.Size.Y, 0.05f, p.Size.X * 0.7f, p.Size.Y * 0.5f, p.Size.Z * 0.7f, U.Mul(CardboardCol, 0.8f));
    }

    public static void Forklift(Prop p)
    {
        var yel = C(235, 180, 30); var blk = C(28, 28, 30); var gry = C(60, 60, 64);
        B(0, 0.25f, -0.2f, 1.2f, 0.75f, 1.6f, yel);
        B(0, 0.2f, -1.05f, 1.22f, 0.95f, 0.35f, gry);
        B(0, 1.0f, -0.35f, 0.5f, 0.12f, 0.5f, blk);
        B(0, 1.0f, -0.6f, 0.5f, 0.55f, 0.1f, blk);
        foreach (var x in new[] { -0.55f, 0.55f })
        {
            Gfx.Rod(new Vector3(x, 1.0f, -0.85f), new Vector3(x, 2.15f, -0.85f), 0.04f, blk);
            Gfx.Rod(new Vector3(x, 1.0f, 0.45f), new Vector3(x, 2.15f, 0.45f), 0.04f, blk);
            B(x * 0.72f, 0.1f, 0.75f, 0.1f, 2.15f, 0.12f, gry);
            B(x * 0.55f, 0.06f, 1.35f, 0.12f, 0.05f, 1.1f, gry);
        }
        B(0, 2.12f, -0.2f, 1.2f, 0.06f, 1.4f, blk);
        B(0, 0.25f, 0.8f, 0.9f, 0.6f, 0.06f, gry);
        Gfx.Rod(new Vector3(0, 1.2f, 0.15f), new Vector3(0, 1.32f, 0.05f), 0.16f, blk);
        foreach (var z in new[] { 0.45f, -0.75f })
        {
            Wheel(new Vector3(-0.6f, 0.3f, z), Vector3.UnitX, 0.3f, 0.22f);
            Wheel(new Vector3(0.6f, 0.3f, z), Vector3.UnitX, 0.3f, 0.22f);
        }
        B(0.45f, 0.65f, -1.06f, 0.3f, 0.18f, 0.36f, C(20, 20, 20));
    }

    public static void Barrel(Prop p)
    {
        if (Gfx.Prop("barrel_03", new Vector3(0.62f, 0.92f, 0.62f), p.Variant * 70)) return;
        Gfx.Cylinder(Vector3.Zero, 0.3f, 0.9f, p.Tint);
        var dk = U.Mul(p.Tint, 0.6f);
        Gfx.Cylinder(new Vector3(0, 0.24f, 0), 0.31f, 0.05f, dk);
        Gfx.Cylinder(new Vector3(0, 0.62f, 0), 0.31f, 0.05f, dk);
        Gfx.Cylinder(new Vector3(0, 0.9f, 0), 0.28f, 0.015f, U.Mul(p.Tint, 0.8f));
        Gfx.Cylinder(new Vector3(0.12f, 0.9f, 0.05f), 0.04f, 0.03f, dk);
        if (p.Variant == 1) { Gfx.Cylinder(new Vector3(0, 0.38f, 0), 0.305f, 0.18f, C(240, 200, 40)); }
    }

    public static void MetalWall(Prop p)
    {
        Gfx.Surf(Gfx.Metal);
        B(0, 0, 0, p.Size.X, p.Size.Y, p.Size.Z, p.Tint);
        Gfx.Surf(Gfx.Plain);
        B(0, p.Size.Y - 0.25f, 0, p.Size.X + 0.05f, 0.25f, p.Size.Z + 0.1f, U.Mul(p.Tint, 0.6f));
        B(0, 0, 0, p.Size.X + 0.05f, 0.6f, p.Size.Z + 0.1f, C(95, 95, 98));
    }

    public static void RollerDoor(Prop p)
    {
        // open roller shutter: a dark doorway with hazard frame
        float w = p.Size.X;
        Gfx.Surf(Gfx.Unlit);
        B(0, 0, 0, w, 4.2f, p.Size.Z, C(6, 6, 8));
        Gfx.Surf(Gfx.Plain);
        for (int i = 0; i < 8; i++)
        {
            float y = i * 0.55f;
            B(-w / 2 - 0.12f, y, 0.05f, 0.22f, 0.55f, p.Size.Z + 0.1f, i % 2 == 0 ? C(230, 180, 30) : C(25, 25, 25));
            B(w / 2 + 0.12f, y, 0.05f, 0.22f, 0.55f, p.Size.Z + 0.1f, i % 2 == 0 ? C(230, 180, 30) : C(25, 25, 25));
        }
        Gfx.Rod(new Vector3(-w / 2, 4.45f, 0.2f), new Vector3(w / 2, 4.45f, 0.2f), 0.28f, C(120, 125, 130));
    }

    public static void HangingLamp(Vector3 at, float ceiling)
    {
        // the modelled lamp hangs on its own short chain; the cable carries on to the roof
        if (Gfx.Prop("hanging_industrial_lamp", new Vector3(0.62f, 1.1f, 0.62f), 0, false, at - new Vector3(0, 0.12f, 0)))
        {
            Gfx.Rod(at + new Vector3(0, 0.95f, 0), new Vector3(at.X, ceiling, at.Z), 0.012f, C(30, 30, 30));
            Gfx.Surf(Gfx.Unlit);
            Gfx.Ball(at - new Vector3(0, 0.06f, 0), 0.07f, C(255, 235, 180));
            Gfx.Surf(Gfx.Plain);
            return;
        }
        Gfx.Rod(at + new Vector3(0, 0.4f, 0), new Vector3(at.X, ceiling, at.Z), 0.015f, C(30, 30, 30));
        Gfx.ConeUp(at, 0.42f, 0.38f, C(50, 70, 60));
        Gfx.Surf(Gfx.Unlit);
        Gfx.Ball(at + new Vector3(0, 0.02f, 0), 0.13f, C(255, 235, 180));
        Gfx.Surf(Gfx.Plain);
    }

    public static void Truck(Prop p)
    {
        B(0, 0.5f, -1.2f, 2.4f, 2.6f, 5.5f, C(200, 200, 205));
        B(0, 0.5f, 2.4f, 2.3f, 2.0f, 1.8f, C(30, 90, 160));
        Gfx.Surf(Gfx.Unlit);
        B(0, 1.7f, 3.31f, 2.0f, 0.7f, 0.02f, C(40, 60, 80));
        Gfx.Surf(Gfx.Plain);
        B(0, 0.2f, 0, 2.2f, 0.35f, 8.0f, C(40, 40, 40));
        foreach (var z in new[] { 2.5f, -1.5f, -3.0f })
        {
            Wheel(new Vector3(-1.15f, 0.5f, z), Vector3.UnitX, 0.5f, 0.35f);
            Wheel(new Vector3(1.15f, 0.5f, z), Vector3.UnitX, 0.5f, 0.35f);
        }
    }

    // =============================================================== SCHOOL
    public static void SchoolBuilding(Prop p)
    {
        float w = p.Size.X, h = p.Size.Y, d = p.Size.Z;
        var cream = C(232, 205, 150); var maroon = C(140, 45, 40);
        B(0, 0, 0, w, h, d, cream);
        float front = d / 2;
        for (int f = 0; f < 3; f++)
        {
            float y0 = f * 3.0f;
            B(0, y0, front + 0.02f, w, 0.25f, 0.06f, maroon);
            for (float x = -w / 2 + 2f; x < w / 2 - 1f; x += 3f)
            {
                if (f == 0 && MathF.Abs(x) < 2) continue;
                B(x, y0 + 0.95f, front + 0.02f, 1.9f, 1.5f, 0.08f, C(60, 90, 75));
                B(x, y0 + 1.03f, front + 0.05f, 1.7f, 1.34f, 0.05f, C(45, 60, 75));
                B(x, y0 + 1.03f, front + 0.08f, 0.06f, 1.34f, 0.05f, C(60, 90, 75));
                for (int g = 0; g < 4; g++) B(x - 0.6f + g * 0.4f, y0 + 1.03f, front + 0.1f, 0.03f, 1.34f, 0.03f, C(40, 45, 45));
            }
        }
        B(0, 0, front + 0.02f, 2.2f, 2.5f, 0.1f, C(90, 60, 40));
        B(0, 2.6f, front + 0.05f, 3.4f, 0.6f, 0.08f, C(30, 70, 140));
        for (int i = 0; i < 7; i++) B(-1.2f + i * 0.4f, 2.75f, front + 0.1f, 0.22f, 0.28f, 0.03f, C(240, 240, 240));
        B(0, h, 0, w + 0.3f, 0.35f, d + 0.4f, U.Mul(cream, 0.8f));
    }

    public static void CompoundWall(Prop p)
    {
        Gfx.Surf(Gfx.Brick);
        B(0, 0, 0, p.Size.X, p.Size.Y, p.Size.Z, p.Tint);
        Gfx.Surf(Gfx.Plain);
        B(0, p.Size.Y, 0, p.Size.X + 0.04f, 0.12f, p.Size.Z + 0.12f, C(200, 195, 185));
        int n = Math.Max(1, (int)(p.Size.X / 3.5f));
        for (int i = 0; i <= n; i++)
        {
            float x = -p.Size.X / 2 + i * p.Size.X / n;
            B(x, 0, 0, 0.45f, p.Size.Y + 0.25f, p.Size.Z + 0.15f, C(210, 200, 185));
        }
    }

    public static void Gate(Prop p)
    {
        var grn = C(40, 85, 60);
        foreach (var s in new[] { -1, 1 })
        {
            float hx = s * p.Size.X / 2;
            B(hx, 0, 0, 0.5f, 2.7f, 0.5f, C(210, 200, 185));
            var hinge = new Vector3(hx - s * 0.25f, 0, 0);
            float ang = s * 70f * MathF.PI / 180f;
            var dir = new Vector3(-s * MathF.Cos(ang), 0, -MathF.Sin(MathF.Abs(ang)));
            float len = p.Size.X / 2 - 0.3f;
            for (int i = 0; i <= 8; i++)
            {
                var b = hinge + dir * (len * i / 8f);
                Gfx.Rod(b + new Vector3(0, 0.1f, 0), b + new Vector3(0, 2.0f, 0), 0.025f, grn);
            }
            foreach (var y in new[] { 0.15f, 1.0f, 1.95f }) Gfx.Rod(hinge + new Vector3(0, y, 0), hinge + dir * len + new Vector3(0, y, 0), 0.03f, grn);
        }
    }

    public static void Tree(Prop p)
    {
        Gfx.Surf(Gfx.Bark);
        Gfx.Cylinder(Vector3.Zero, 0.24f, 2.6f, C(95, 70, 50));
        Gfx.Rod(new Vector3(0, 1.8f, 0), new Vector3(0.7f, 2.8f, 0.2f), 0.1f, C(95, 70, 50));
        PlainOn();
        var g = p.Variant % 2 == 0 ? C(60, 110, 50) : C(80, 120, 45);
        Gfx.Ellipsoid(new Vector3(0, 3.6f, 0), new Vector3(1.6f, 1.2f, 1.6f), g);
        Gfx.Ellipsoid(new Vector3(0.9f, 3.1f, 0.4f), new Vector3(1.0f, 0.8f, 1.0f), U.Mul(g, 0.9f));
        Gfx.Ellipsoid(new Vector3(-0.8f, 3.3f, -0.5f), new Vector3(1.1f, 0.85f, 1.0f), U.Mul(g, 1.1f));
        Gfx.Ellipsoid(new Vector3(0.2f, 4.4f, -0.2f), new Vector3(1.0f, 0.75f, 1.0f), U.Mul(g, 1.05f));
        Gfx.Cylinder(new Vector3(0, 0, 0), 0.7f, 0.25f, C(200, 190, 170));
    }

    public static void Bench(Prop p)
    {
        var grey = C(150, 148, 140); var slat = p.Tint;
        B(-0.8f, 0, 0, 0.12f, 0.45f, 0.5f, grey); B(0.8f, 0, 0, 0.12f, 0.45f, 0.5f, grey);
        WoodOn();
        for (int i = 0; i < 3; i++) B(0, 0.45f, -0.17f + i * 0.17f, 2.0f, 0.05f, 0.14f, slat);
        if (p.Variant == 1) for (int i = 0; i < 2; i++) B(0, 0.62f + i * 0.17f, -0.27f, 2.0f, 0.12f, 0.04f, slat);
        PlainOn();
    }

    public static void BikeStand(Prop p)
    {
        Gfx.Rod(new Vector3(-p.Size.X / 2, 0.45f, 0), new Vector3(p.Size.X / 2, 0.45f, 0), 0.03f, C(130, 130, 135));
        Color[] cols = { C(30, 30, 30), C(170, 30, 30), C(30, 70, 150), C(40, 40, 40) };
        int n = (int)(p.Size.X / 0.8f);
        for (int i = 0; i < n; i++)
        {
            float x = -p.Size.X / 2 + 0.4f + i * 0.8f;
            var c = cols[(i + p.Variant) % cols.Length];
            Wheel(new Vector3(x, 0.34f, 0.5f), Vector3.UnitX, 0.33f, 0.04f);
            Wheel(new Vector3(x, 0.34f, -0.5f), Vector3.UnitX, 0.33f, 0.04f);
            Gfx.Rod(new Vector3(x, 0.34f, -0.5f), new Vector3(x, 0.75f, -0.1f), 0.025f, c);
            Gfx.Rod(new Vector3(x, 0.34f, 0.0f), new Vector3(x, 0.8f, 0.4f), 0.025f, c);
            Gfx.Rod(new Vector3(x, 0.75f, -0.1f), new Vector3(x, 0.8f, 0.4f), 0.025f, c);
            Gfx.Rod(new Vector3(x, 0.34f, 0.0f), new Vector3(x, 0.75f, -0.1f), 0.025f, c);
            Gfx.Rod(new Vector3(x, 0.8f, 0.4f), new Vector3(x, 0.34f, 0.5f), 0.022f, c);
            Gfx.Rod(new Vector3(x - 0.22f, 0.95f, 0.38f), new Vector3(x + 0.22f, 0.95f, 0.38f), 0.02f, C(20, 20, 20));
            B(x, 0.8f, -0.12f, 0.1f, 0.05f, 0.22f, C(20, 20, 20));
        }
    }

    public static void TrashBin(Prop p)
    {
        Gfx.Cylinder(Vector3.Zero, 0.33f, 0.92f, p.Tint);
        Gfx.Cylinder(new Vector3(0, 0.92f, 0), 0.36f, 0.08f, U.Mul(p.Tint, 0.7f));
        Gfx.Cylinder(new Vector3(0, 0.45f, 0), 0.335f, 0.08f, U.Mul(p.Tint, 0.85f));
    }

    public static void DeskStack(Prop p)
    {
        var metal = C(60, 70, 80);
        if (Gfx.Prop("SchoolDesk_01", new Vector3(0.75f, 0.78f, 0.6f), 0))
        {
            Gfx.Prop("SchoolDesk_01", new Vector3(0.75f, 0.78f, 0.6f), 188, false, new Vector3(0.08f, 0.78f, 0.04f));
            Gfx.Prop("SchoolChair_01", new Vector3(0.45f, 0.8f, 0.5f), 200, false, new Vector3(-0.05f, 1.56f, 0.02f));
            return;
        }
        void Desk(float x, float y, float z, float yaw)
        {
            Gfx.Push(new Vector3(x, y, z), yaw);
            B(0, 0.7f, 0, 1.2f, 0.05f, 0.55f, C(150, 105, 60));
            B(0, 0.5f, 0, 1.15f, 0.02f, 0.5f, C(120, 85, 50));
            foreach (var (lx, lz) in new[] { (-0.55f, -0.22f), (0.55f, -0.22f), (-0.55f, 0.22f), (0.55f, 0.22f) }) B(lx, 0, lz, 0.04f, 0.7f, 0.04f, metal);
            Gfx.Pop();
        }
        Desk(0, 0, 0, 0);
        Desk(0.1f, 0.75f, 0.05f, 180 + 8);
        B(-0.3f, 0.75f + 0.75f, 0, 0.42f, 0.05f, 0.4f, C(130, 90, 50));
    }

    public static void HoopPole(Prop p)
    {
        Gfx.Cylinder(Vector3.Zero, 0.08f, 3.2f, C(80, 85, 95));
        Gfx.Rod(new Vector3(0, 3.0f, 0), new Vector3(0, 3.0f, 0.4f), 0.05f, C(80, 85, 95));
        B(0, 2.7f, 0.45f, 1.3f, 0.85f, 0.05f, C(240, 240, 240));
        B(0, 2.9f, 0.48f, 0.5f, 0.35f, 0.02f, C(200, 60, 40));
        for (int i = 0; i < 10; i++)
        {
            float a = i / 10f * MathF.Tau;
            B(MathF.Cos(a) * 0.23f, 2.82f, 0.75f + MathF.Sin(a) * 0.23f, 0.08f, 0.03f, 0.08f, C(230, 100, 30));
        }
    }

    public static void TapStand(Prop p)
    {
        B(0, 0, 0, p.Size.X, p.Size.Y, p.Size.Z, C(160, 160, 155));
        B(0, p.Size.Y, 0, p.Size.X + 0.1f, 0.06f, p.Size.Z + 0.1f, C(130, 130, 125));
        for (int i = 0; i < 4; i++) Gfx.Rod(new Vector3(-0.6f + i * 0.4f, 0.75f, p.Size.Z / 2), new Vector3(-0.6f + i * 0.4f, 0.7f, p.Size.Z / 2 + 0.12f), 0.025f, C(190, 190, 195));
        B(0, 0.2f, p.Size.Z / 2 + 0.15f, p.Size.X, 0.08f, 0.3f, C(140, 140, 135));
    }

    // =============================================================== MARKET
    public static void Facade(Prop p)
    {
        float w = p.Size.X, h = p.Size.Y, d = p.Size.Z, front = d / 2;
        var plaster = p.Tint;
        B(0, 0, 0, w, h, d, plaster);
        int shops = Math.Max(1, (int)(w / 3.4f));
        float sw = w / shops;
        Color[] shutter = { C(150, 155, 160), C(90, 120, 150), C(160, 90, 60), C(110, 130, 90), C(170, 150, 80) };
        Color[] sign = { C(255, 70, 70), C(60, 220, 255), C(255, 220, 60), C(120, 255, 120), C(255, 90, 220), C(255, 150, 40) };
        for (int i = 0; i < shops; i++)
        {
            float x = -w / 2 + sw * (i + 0.5f);
            int hh = H(p.Variant, i);
            Gfx.Surf(Gfx.Metal);
            B(x, 0, front + 0.02f, sw - 0.5f, 2.5f, 0.08f, shutter[hh % shutter.Length]);
            Gfx.Surf(Gfx.Plain);
            B(x, 2.45f, front + 0.08f, sw - 0.4f, 0.2f, 0.25f, C(70, 70, 72));
            var sc = sign[hh % sign.Length];
            Gfx.Surf(Gfx.Unlit);
            B(x, 2.75f, front + 0.06f, sw - 0.6f, 0.75f, 0.1f, U.Mul(sc, 0.85f));
            int letters = 4 + hh % 4;
            for (int k = 0; k < letters; k++) B(x - (letters - 1) * 0.17f + k * 0.34f, 2.92f, front + 0.12f, 0.22f, 0.4f, 0.02f, C(25, 20, 30));
            float wy = 4.4f;
            bool lit = hh % 3 != 0;
            B(x, wy, front + 0.02f, 1.3f, 1.3f, 0.05f, lit ? C(255, 205, 130) : C(30, 35, 50));
            Gfx.Surf(Gfx.Plain);
            B(x, wy - 0.15f, front + 0.25f, 1.8f, 0.1f, 0.5f, C(80, 80, 85));
            for (int k = 0; k < 6; k++) B(x - 0.75f + k * 0.3f, wy - 0.05f, front + 0.48f, 0.03f, 0.6f, 0.03f, C(50, 50, 55));
            if (hh % 2 == 0) B(x + 1.05f, wy + 0.2f, front + 0.2f, 0.7f, 0.5f, 0.35f, C(200, 200, 200));
        }
        B(0, h, 0, w + 0.1f, 0.3f, d + 0.3f, U.Mul(plaster, 0.75f));
    }

    public static void Stall(Prop p)
    {
        B(0, 0, 0, 2.4f, 0.85f, 1.4f, WoodDark);
        B(0, 0.85f, 0, 2.5f, 0.04f, 1.5f, p.Tint.R > 200 ? C(200, 60, 50) : C(40, 110, 150));
        int kind = p.Variant % 3;
        for (int i = 0; i < 5; i++) for (int j = 0; j < 3; j++)
            {
                float x = -0.95f + i * 0.47f, z = -0.45f + j * 0.45f;
                if (kind == 0) { var cs = new[] { C(220, 40, 30), C(140, 50, 120), C(70, 150, 40), C(240, 170, 30) }; for (int k = 0; k < 3; k++) Gfx.Ball(new Vector3(x + (k - 1) * 0.11f, 0.95f, z), 0.08f, cs[(i + j) % 4]); }
                else if (kind == 1) { B(x, 0.89f, z, 0.38f, 0.18f + ((i * j) % 3) * 0.08f, 0.36f, new[] { C(200, 50, 120), C(40, 120, 200), C(240, 200, 40), C(50, 170, 90) }[(i + j * 2) % 4]); }
                else { Gfx.Cylinder(new Vector3(x, 0.89f, z), 0.12f, 0.12f, C(190, 190, 195)); Gfx.Ball(new Vector3(x, 1.01f, z), 0.1f, new[] { C(240, 150, 40), C(200, 60, 30), C(240, 220, 120) }[(i + j) % 3]); }
            }
        var pole = C(60, 55, 50);
        foreach (var (x, z) in new[] { (-1.2f, -0.7f), (1.2f, -0.7f), (-1.2f, 0.7f), (1.2f, 0.7f) })
            Gfx.Rod(new Vector3(x, 0, z), new Vector3(x, z > 0 ? 2.5f : 2.25f, z), 0.035f, pole);
        for (int s = 0; s < 8; s++)
        {
            float x = -1.31f + s * 0.375f;
            Gfx.BoxA(new Vector3(x, 2.4f, 0.05f), new Vector3(0.375f, 0.04f, 1.75f), Vector3.UnitX, 12, s % 2 == 0 ? p.Tint : C(240, 235, 220));
        }
        Gfx.Surf(Gfx.Unlit);
        Gfx.Ball(new Vector3(0, 2.15f, 0.2f), 0.08f, C(255, 230, 160));
        Gfx.Surf(Gfx.Plain);
    }

    public static void Cart(Prop p)
    {
        B(0, 0.55f, 0, 2.0f, 0.12f, 1.1f, Wood);
        B(0, 0.67f, -0.52f, 2.0f, 0.15f, 0.06f, WoodDark); B(0, 0.67f, 0.52f, 2.0f, 0.15f, 0.06f, WoodDark);
        Wheel(new Vector3(0.3f, 0.45f, 0.62f), Vector3.UnitZ, 0.45f, 0.06f);
        Wheel(new Vector3(0.3f, 0.45f, -0.62f), Vector3.UnitZ, 0.45f, 0.06f);
        Gfx.Rod(new Vector3(-1.0f, 0.6f, 0.4f), new Vector3(-1.6f, 0.75f, 0.4f), 0.03f, WoodDark);
        Gfx.Rod(new Vector3(-1.0f, 0.6f, -0.4f), new Vector3(-1.6f, 0.75f, -0.4f), 0.03f, WoodDark);
        B(-0.95f, 0, 0, 0.06f, 0.55f, 0.06f, WoodDark);
        var fruit = p.Variant % 2 == 0 ? new[] { C(240, 140, 30), C(230, 120, 20) } : new[] { C(200, 30, 40), C(90, 160, 40) };
        for (int l = 0; l < 3; l++)
            for (int i = 0; i < 7 - l * 2; i++) for (int j = 0; j < 4 - l; j++)
                    Gfx.Ball(new Vector3(-0.75f + l * 0.12f + i * 0.24f, 0.78f + l * 0.16f, -0.36f + l * 0.12f + j * 0.24f), 0.11f, fruit[(i + j + l) % 2]);
    }

    public static void Scooter(Prop p)
    {
        var c = p.Tint;
        B(0, 0.22f, 0, 0.36f, 0.1f, 0.8f, C(40, 40, 40));
        B(0, 0.25f, 0.55f, 0.52f, 0.8f, 0.12f, c);
        Gfx.Ellipsoid(new Vector3(0, 0.55f, -0.45f), new Vector3(0.3f, 0.28f, 0.52f), c);
        B(0, 0.78f, -0.35f, 0.3f, 0.1f, 0.6f, C(25, 25, 25));
        Gfx.Rod(new Vector3(0, 1.0f, 0.62f), new Vector3(0, 1.12f, 0.64f), 0.05f, c);
        Gfx.Rod(new Vector3(-0.35f, 1.12f, 0.62f), new Vector3(0.35f, 1.12f, 0.62f), 0.025f, C(30, 30, 30));
        Gfx.Surf(Gfx.Unlit); B(0, 1.02f, 0.7f, 0.14f, 0.09f, 0.04f, C(255, 250, 220)); Gfx.Surf(Gfx.Plain);
        Wheel(new Vector3(0, 0.22f, 0.68f), Vector3.UnitX, 0.22f, 0.11f);
        Wheel(new Vector3(0, 0.22f, -0.62f), Vector3.UnitX, 0.22f, 0.11f);
    }

    public static void BottleCrate(Prop p)
    {
        if (!Gfx.Prop("plastic_crate_02", p.Size, 0, stretch: true)) B(0, 0, 0, p.Size.X, p.Size.Y, p.Size.Z, C(230, 190, 40));
        for (int i = 0; i < 4; i++) for (int j = 0; j < 3; j++)
            {
                Gfx.Cylinder(new Vector3(-0.27f + i * 0.18f, p.Size.Y - 0.1f, -0.18f + j * 0.18f), 0.05f, 0.22f, C(50, 130, 60));
                Gfx.Cylinder(new Vector3(-0.27f + i * 0.18f, p.Size.Y + 0.12f, -0.18f + j * 0.18f), 0.018f, 0.08f, C(50, 130, 60));
            }
    }

    public static void ChaiStall(Prop p)
    {
        B(0, 0, 0, 1.2f, 0.85f, 0.7f, C(70, 90, 120));
        B(-0.25f, 0.85f, 0, 0.4f, 0.12f, 0.4f, C(40, 40, 40));
        Gfx.Surf(Gfx.Unlit); Gfx.Cylinder(new Vector3(-0.25f, 0.97f, 0), 0.12f, 0.02f, C(80, 160, 255)); Gfx.Surf(Gfx.Plain);
        if (!Gfx.Prop("brass_pot_01", new Vector3(0.3f, 0.28f, 0.3f), 0, false, new Vector3(-0.25f, 0.99f, 0)))
            Gfx.Ellipsoid(new Vector3(-0.25f, 1.12f, 0), new Vector3(0.16f, 0.13f, 0.16f), C(180, 180, 185));
        Gfx.Prop("propane_tank", new Vector3(0.3f, 0.5f, 0.3f), 30, false, new Vector3(-0.42f, 0, 0.12f));
        for (int i = 0; i < 4; i++) Gfx.Cylinder(new Vector3(0.15f + i * 0.1f, 0.85f, 0.15f), 0.035f, 0.09f, C(200, 140, 80, 220));
        B(0, 0.85f, -0.3f, 1.2f, 0.9f, 0.05f, C(200, 60, 40));
    }

    public static void StringLights(Vector3 a, Vector3 b, float sag, int bulbs, float time)
    {
        Vector3 prev = a;
        Color[] cols = { C(255, 80, 80), C(255, 220, 80), C(80, 220, 255), C(120, 255, 120), C(255, 120, 230) };
        for (int i = 1; i <= 16; i++)
        {
            float t = i / 16f;
            var q = Vector3.Lerp(a, b, t) - new Vector3(0, sag * 4 * t * (1 - t), 0);
            Gfx.Rod(prev, q, 0.008f, C(20, 20, 20));
            prev = q;
        }
        Gfx.Surf(Gfx.Unlit);
        for (int i = 1; i < bulbs; i++)
        {
            float t = i / (float)bulbs;
            var q = Vector3.Lerp(a, b, t) - new Vector3(0, sag * 4 * t * (1 - t) + 0.06f, 0);
            float tw = 0.75f + 0.25f * MathF.Sin(time * 3 + i * 1.7f);
            Gfx.Ball(q, 0.06f, U.Mul(cols[i % cols.Length], tw));
        }
        Gfx.Surf(Gfx.Plain);
    }

    // =============================================================== CONSTRUCTION
    public static void Fence(Prop p)
    {
        Gfx.Surf(Gfx.Metal);
        B(0, 0, 0, p.Size.X, p.Size.Y, p.Size.Z, p.Tint);
        Gfx.Surf(Gfx.Plain);
        B(0, p.Size.Y * 0.5f, 0, p.Size.X + 0.01f, 0.35f, p.Size.Z + 0.03f, C(235, 235, 235));
        int n = (int)(p.Size.X / 2.4f);
        for (int i = 0; i <= n; i++) B(-p.Size.X / 2 + i * p.Size.X / n, 0, 0, 0.08f, p.Size.Y + 0.1f, p.Size.Z + 0.12f, C(70, 70, 75));
    }

    public static void ColumnGrid(Prop p)
    {
        var con = C(160, 158, 150);
        float w = p.Size.X;
        for (float x = -w / 2; x <= w / 2 + 0.01f; x += w / 5f)
        {
            B(x, 0, -1.5f, 0.45f, 3.6f, 0.45f, con);
            B(x, 0, 1.5f, 0.45f, 3.6f, 0.45f, con);
            B(x, 3.9f, -1.5f, 0.45f, 2.2f, 0.45f, con);
            for (int r = 0; r < 4; r++) Gfx.Rod(new Vector3(x - 0.15f + (r % 2) * 0.3f, 6.1f, -1.5f - 0.15f + (r / 2) * 0.3f), new Vector3(x - 0.15f + (r % 2) * 0.3f, 7.0f, -1.5f - 0.15f + (r / 2) * 0.3f), 0.018f, C(110, 70, 50));
        }
        B(0, 3.6f, 0, w + 0.6f, 0.3f, 3.8f, U.Mul(con, 0.95f));
        Gfx.Surf(Gfx.Brick);
        B(-w / 4, 3.9f, -1.5f, w / 2.5f, 1.4f, 0.25f, C(175, 85, 60));
        Gfx.Surf(Gfx.Plain);
    }

    public static void Scaffold(Prop p)
    {
        var pipe = C(220, 150, 40);
        float hx = p.Size.X / 2, hz = p.Size.Z / 2, h = p.Size.Y;
        foreach (var x in new[] { -hx, 0, hx }) foreach (var z in new[] { -hz, hz }) Gfx.Rod(new Vector3(x, 0, z), new Vector3(x, h, z), 0.035f, pipe);
        for (float y = 1.3f; y <= h; y += 1.3f)
        {
            Gfx.Rod(new Vector3(-hx, y, -hz), new Vector3(hx, y, -hz), 0.03f, pipe);
            Gfx.Rod(new Vector3(-hx, y, hz), new Vector3(hx, y, hz), 0.03f, pipe);
            foreach (var x in new[] { -hx, 0, hx }) Gfx.Rod(new Vector3(x, y, -hz), new Vector3(x, y, hz), 0.03f, pipe);
            B(0, y + 0.03f, 0, p.Size.X, 0.05f, p.Size.Z * 0.9f, Wood);
        }
        Gfx.Rod(new Vector3(-hx, 0.1f, -hz), new Vector3(0, 2.6f, -hz), 0.025f, pipe);
        Gfx.Rod(new Vector3(0, 0.1f, hz), new Vector3(hx, 2.6f, hz), 0.025f, pipe);
    }

    public static void BrickPile(Prop p)
    {
        B(0, 0, 0, p.Size.X, 0.14f, p.Size.Z, Wood);
        Gfx.Surf(Gfx.Brick);
        B(0, 0.14f, 0, p.Size.X - 0.1f, p.Size.Y - 0.14f, p.Size.Z - 0.1f, C(180, 85, 58));
        Gfx.Surf(Gfx.Plain);
        for (int i = 0; i < 3; i++) Gfx.BoxR(new Vector3(-0.3f + i * 0.3f, p.Size.Y + 0.045f, 0.1f * (i - 1)), new Vector3(0.22f, 0.09f, 0.11f), i * 30, C(170, 78, 52));
    }

    public static void CementBags(Prop p)
    {
        int layers = Math.Max(1, (int)(p.Size.Y / 0.22f));
        for (int l = 0; l < layers; l++)
            for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++)
                {
                    bool rot = (l % 2) == 1;
                    float x = rot ? (j - 0.5f) * 0.6f : (i - 0.5f) * 0.65f, z = rot ? (i - 0.5f) * 0.45f : (j - 0.5f) * 0.45f;
                    var c = (l + i + j) % 3 == 0 ? C(205, 205, 200) : C(190, 192, 188);
                    if (Gfx.Prop("cement_bag", rot ? new Vector3(0.43f, 0.2f, 0.62f) : new Vector3(0.62f, 0.2f, 0.43f), rot ? 0 : 90, true, new Vector3(x, l * 0.21f, z))) continue;
                    Gfx.Ellipsoid(new Vector3(x, 0.11f + l * 0.21f, z), rot ? new Vector3(0.22f, 0.11f, 0.32f) : new Vector3(0.32f, 0.11f, 0.22f), c);
                    if (j == 1 && !rot) B(x, 0.1f + l * 0.21f, z + 0.2f, 0.3f, 0.06f, 0.02f, C(50, 80, 160));
                }
    }

    public static void Mixer(Prop p)
    {
        var frame = C(70, 70, 75);
        B(0, 0.3f, 0, 0.9f, 0.12f, 1.8f, frame);
        foreach (var x in new[] { -0.55f, 0.55f })
            if (!Gfx.Prop("old_tyre", new Vector3(0.18f, 0.7f, 0.7f), 90, false, new Vector3(x, 0, -0.4f)))
                Wheel(new Vector3(x, 0.35f, -0.4f), Vector3.UnitX, 0.35f, 0.15f);
        Gfx.Rod(new Vector3(0, 0.4f, 0.9f), new Vector3(0, 0.4f, 1.5f), 0.04f, frame);
        Gfx.Rod(new Vector3(0, 0.75f, -0.45f), new Vector3(0, 1.35f, 0.5f), 0.58f, C(235, 110, 30));
        Gfx.Rod(new Vector3(0, 1.35f, 0.5f), new Vector3(0, 1.6f, 0.9f), 0.38f, C(220, 100, 25));
        Gfx.Rod(new Vector3(0, 0.95f, -0.15f), new Vector3(0, 1.15f, 0.2f), 0.6f, C(60, 60, 60));
        B(0, 0.42f, -0.75f, 0.7f, 0.55f, 0.4f, C(40, 90, 50));
    }

    public static void SandPile(Prop p)
    {
        Gfx.Surf(Gfx.Dirt);
        Gfx.ConeUp(Vector3.Zero, p.Size.X / 2, p.Size.Y, C(200, 170, 110));
        Gfx.Ellipsoid(new Vector3(0, 0.05f, 0), new Vector3(p.Size.X / 2 + 0.3f, 0.12f, p.Size.Z / 2 + 0.3f), C(195, 165, 105));
        Gfx.Surf(Gfx.Plain);
    }

    public static void Cabin(Prop p)
    {
        Gfx.Surf(Gfx.Metal);
        B(0, 0.15f, 0, p.Size.X, p.Size.Y - 0.15f, p.Size.Z, C(230, 230, 225));
        Gfx.Surf(Gfx.Plain);
        B(0, 0, 0, p.Size.X - 0.2f, 0.15f, p.Size.Z - 0.2f, C(60, 60, 60));
        B(0.6f, 0.15f, p.Size.Z / 2 + 0.01f, 0.9f, 2.0f, 0.04f, C(40, 70, 130));
        B(-0.8f, 1.2f, p.Size.Z / 2 + 0.01f, 1.0f, 0.7f, 0.04f, C(60, 80, 100));
        B(0, p.Size.Y, 0, p.Size.X + 0.1f, 0.08f, p.Size.Z + 0.1f, C(40, 70, 130));
    }

    public static void Crane(Vector3 at, float height)
    {
        var y = C(240, 190, 30);
        for (int i = 0; i < 4; i++)
        {
            float x = (i % 2) - 0.5f, z = (i / 2) - 0.5f;
            Gfx.Rod(at + new Vector3(x, 0, z), at + new Vector3(x, height, z), 0.06f, y);
        }
        for (float h = 0; h < height; h += 1.5f)
        {
            Gfx.Rod(at + new Vector3(-0.5f, h, -0.5f), at + new Vector3(0.5f, h + 1.5f, -0.5f), 0.03f, y);
            Gfx.Rod(at + new Vector3(0.5f, h, 0.5f), at + new Vector3(-0.5f, h + 1.5f, 0.5f), 0.03f, y);
        }
        Gfx.Rod(at + new Vector3(-6, height, 0), at + new Vector3(22, height, 0), 0.3f, y);
        B(at.X - 5, at.Y + height - 1.6f, at.Z, 2, 1.4f, 1.2f, C(90, 90, 90));
        B(at.X, at.Y + height - 0.2f, at.Z + 0.9f, 1.4f, 1.3f, 1.2f, C(240, 240, 240));
        Gfx.Rod(at + new Vector3(14, height, 0), at + new Vector3(14, height - 8, 0), 0.02f, C(30, 30, 30));
        B(at.X + 14, at.Y + height - 8.6f, at.Z, 0.5f, 0.6f, 0.5f, C(220, 60, 30));
    }

    // =============================================================== ROOFTOP
    public static void StairRoom(Prop p)
    {
        var wall = C(205, 195, 175);
        B(0, 0, 0, p.Size.X, p.Size.Y, p.Size.Z, wall);
        B(0, p.Size.Y, 0.2f, p.Size.X + 0.5f, 0.18f, p.Size.Z + 0.9f, C(170, 165, 155));
        Gfx.Surf(Gfx.Unlit);
        B(0.6f, 0, p.Size.Z / 2 + 0.01f, 1.1f, 2.2f, 0.04f, C(8, 8, 10));
        Gfx.Ball(new Vector3(0.6f, 2.55f, p.Size.Z / 2 + 0.15f), 0.08f, C(255, 240, 200));
        Gfx.Surf(Gfx.Plain);
        B(0.6f, 2.2f, p.Size.Z / 2 + 0.03f, 1.3f, 0.1f, 0.08f, C(150, 140, 125));
        B(-1.0f, 1.3f, p.Size.Z / 2 + 0.01f, 0.7f, 0.6f, 0.04f, C(40, 50, 70));
        for (int i = 0; i < 4; i++) B(-1.0f, 1.3f + i * 0.15f, p.Size.Z / 2 + 0.04f, 0.72f, 0.02f, 0.02f, C(70, 70, 70));
        Gfx.Rod(new Vector3(-1.6f, p.Size.Y + 0.2f, -1f), new Vector3(-1.6f, p.Size.Y + 2.2f, -1f), 0.03f, C(120, 120, 120));
    }

    public static void WaterTank(Prop p)
    {
        Gfx.Surf(Gfx.Brick);
        B(0, 0, 0, p.Size.X, 0.55f, p.Size.Z, C(150, 140, 130));
        Gfx.Surf(Gfx.Plain);
        float r = p.Size.X / 2 - 0.15f;
        Gfx.Cylinder(new Vector3(0, 0.55f, 0), r, 1.7f, C(32, 32, 35));
        for (int i = 0; i < 4; i++) Gfx.Cylinder(new Vector3(0, 0.75f + i * 0.38f, 0), r + 0.02f, 0.06f, C(45, 45, 48));
        Gfx.Ellipsoid(new Vector3(0, 2.25f, 0), new Vector3(r, 0.18f, r), C(32, 32, 35));
        Gfx.Cylinder(new Vector3(0, 2.35f, 0), 0.25f, 0.12f, C(40, 40, 45));
        Gfx.Rod(new Vector3(r - 0.1f, 0.4f, 0.3f), new Vector3(r + 0.5f, 0.4f, 0.3f), 0.04f, C(220, 220, 220));
        Gfx.Rod(new Vector3(r + 0.5f, 0.4f, 0.3f), new Vector3(r + 0.5f, 0.0f, 0.3f), 0.04f, C(220, 220, 220));
    }

    public static void ACUnit(Prop p)
    {
        B(0, 0, 0, p.Size.X, p.Size.Y, p.Size.Z, C(210, 210, 205));
        Gfx.Rod(new Vector3(0.12f, p.Size.Y / 2, p.Size.Z / 2), new Vector3(0.12f, p.Size.Y / 2, p.Size.Z / 2 + 0.02f), 0.26f, C(50, 50, 55));
        for (int i = 0; i < 4; i++) B(0.12f, p.Size.Y / 2 - 0.2f + i * 0.13f, p.Size.Z / 2 + 0.03f, 0.55f, 0.015f, 0.015f, C(170, 170, 170));
        B(-p.Size.X / 2 + 0.12f, 0.05f, 0, 0.1f, p.Size.Y - 0.1f, p.Size.Z + 0.01f, C(180, 180, 175));
    }

    public static void Dish(Prop p)
    {
        Gfx.Cylinder(Vector3.Zero, 0.04f, 1.3f, C(150, 150, 150));
        Gfx.BoxA(new Vector3(0, 1.4f, 0.1f), new Vector3(0.9f, 0.9f, 0.12f), Vector3.UnitX, -30, C(225, 225, 225));
        Gfx.Rod(new Vector3(0, 1.4f, 0.15f), new Vector3(0, 1.6f, 0.6f), 0.02f, C(90, 90, 90));
        B(0, 0, 0, 0.5f, 0.05f, 0.5f, C(90, 90, 90));
    }

    public static void Pot(Prop p)
    {
        Gfx.Cylinder(Vector3.Zero, 0.18f, 0.45f, C(175, 85, 52));
        Gfx.Cylinder(new Vector3(0, 0.42f, 0), 0.24f, 0.06f, C(160, 75, 45));
        var g = p.Variant % 2 == 0 ? C(50, 130, 50) : C(70, 140, 40);
        Gfx.Ellipsoid(new Vector3(0, 0.7f, 0), new Vector3(0.3f, 0.3f, 0.3f), g);
        if (p.Variant % 3 == 0) { Gfx.Ball(new Vector3(0.12f, 0.85f, 0.1f), 0.06f, C(230, 60, 80)); Gfx.Ball(new Vector3(-0.1f, 0.9f, -0.05f), 0.05f, C(240, 200, 50)); }
    }

    public static void Parapet(Prop p)
    {
        B(0, 0, 0, p.Size.X, p.Size.Y, p.Size.Z, C(190, 180, 165));
        B(0, p.Size.Y, 0, p.Size.X + 0.04f, 0.08f, p.Size.Z + 0.1f, C(160, 155, 145));
    }

    public static void Clothesline(Prop p)
    {
        float hx = p.Size.X / 2;
        Gfx.Rod(new Vector3(-hx, 0, 0), new Vector3(-hx, 2.2f, 0), 0.03f, C(100, 100, 100));
        Gfx.Rod(new Vector3(hx, 0, 0), new Vector3(hx, 2.2f, 0), 0.03f, C(100, 100, 100));
        Gfx.Rod(new Vector3(-hx, 2.15f, 0), new Vector3(hx, 2.15f, 0), 0.008f, C(220, 220, 220));
        Color[] cols = { C(220, 60, 60), C(250, 200, 60), C(60, 120, 200), C(240, 240, 240), C(120, 60, 140) };
        int n = (int)(p.Size.X / 0.7f);
        for (int i = 1; i < n; i++) B(-hx + i * 0.7f, 1.55f + (i % 2) * 0.15f, 0, 0.5f, 0.6f - (i % 2) * 0.15f, 0.02f, cols[i % cols.Length]);
    }
}
