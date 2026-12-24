using System.Numerics;
using Raylib_cs;

namespace Viewwor;

public enum ItemKind { Pipe, Plank, Bat, Lathi, Chair, Shovel, Brick, Bottle, VadaPav, Chai }

public class ItemDef
{
    public ItemKind Kind; public string Name; public float Damage, Reach, Durability; public bool Throwable, Food; public float Heal;
    public string HitSfx = "clang"; public Color DebrisColor = U.C(120, 90, 60);
    /// <summary>Physics of a swung weapon: mass (kg), speed of the far end in a full swing (m/s) and how much it
    /// bounces off a body (coefficient of restitution). Men reach ~24 m/s with a stick, one- or two-handed
    /// (Muggenthaler et al. 2018, Int J Legal Med); heavier implements are swung more slowly. A police lathi is
    /// 0.2-0.45 kg at 0.9-1 m; the long bamboo one here (1.55 m) ~0.6 kg; 1-inch steel pipe ~2.5 kg/m.</summary>
    public float Mass = 1f, TipSpeed = 18f, Restitution = 0.2f;
    /// <summary>Radius of the part held in the hand (m).</summary>
    public float Handle = 0.014f;

    public static readonly Dictionary<ItemKind, ItemDef> All = new()
    {
        [ItemKind.Pipe] = new() { Kind = ItemKind.Pipe, Name = "Steel Pipe", Damage = 17, Reach = 0.6f, Durability = 9, HitSfx = "clang", DebrisColor = U.C(150, 150, 155), Mass = 2.0f, TipSpeed = 16, Restitution = 0.15f, Handle = 0.021f },
        [ItemKind.Plank] = new() { Kind = ItemKind.Plank, Name = "Wooden Plank", Damage = 14, Reach = 0.7f, Durability = 5, HitSfx = "wood", DebrisColor = U.C(160, 120, 70), Mass = 1.4f, TipSpeed = 19, Restitution = 0.2f, Handle = 0.022f },
        [ItemKind.Bat] = new() { Kind = ItemKind.Bat, Name = "Cricket Bat", Damage = 19, Reach = 0.55f, Durability = 10, HitSfx = "wood", DebrisColor = U.C(220, 190, 130), Mass = 1.2f, TipSpeed = 22, Restitution = 0.3f, Handle = 0.022f },
        [ItemKind.Lathi] = new() { Kind = ItemKind.Lathi, Name = "Bamboo Lathi", Damage = 15, Reach = 1.0f, Durability = 8, HitSfx = "wood", DebrisColor = U.C(190, 160, 90), Mass = 0.6f, TipSpeed = 22, Restitution = 0.3f },
        [ItemKind.Chair] = new() { Kind = ItemKind.Chair, Name = "Plastic Chair", Damage = 22, Reach = 0.5f, Durability = 3, HitSfx = "wood", DebrisColor = U.C(200, 40, 40), Mass = 2.8f, TipSpeed = 11, Restitution = 0.25f },
        [ItemKind.Shovel] = new() { Kind = ItemKind.Shovel, Name = "Shovel", Damage = 19, Reach = 0.75f, Durability = 8, HitSfx = "clang", DebrisColor = U.C(120, 120, 120), Mass = 2.2f, TipSpeed = 15, Restitution = 0.15f, Handle = 0.025f },
        [ItemKind.Brick] = new() { Kind = ItemKind.Brick, Name = "Brick", Damage = 24, Durability = 1, Throwable = true, HitSfx = "thud", DebrisColor = U.C(170, 75, 50) },
        [ItemKind.Bottle] = new() { Kind = ItemKind.Bottle, Name = "Glass Bottle", Damage = 16, Durability = 1, Throwable = true, HitSfx = "glass", DebrisColor = U.C(60, 140, 70, 220) },
        [ItemKind.VadaPav] = new() { Kind = ItemKind.VadaPav, Name = "Vada Pav", Food = true, Heal = 30 },
        [ItemKind.Chai] = new() { Kind = ItemKind.Chai, Name = "Cutting Chai", Food = true, Heal = 18 },
    };
}

/// <summary>A pick-up lying in the arena, held by a fighter, or flying through the air.</summary>
public class Item
{
    public ItemKind Kind; public ItemDef Def => ItemDef.All[Kind];
    public Vector3 Pos, Vel; public float Yaw, Spin, SpinV, Durability, Age;
    public Fighter Holder, Thrower; public bool Flying, Dead;
    public Color Tint = U.C(200, 40, 40);

    public Item(ItemKind k, Vector3 p)
    {
        Kind = k; Pos = p; Durability = Def.Durability; Yaw = U.F(0, 360);
        if (k == ItemKind.Chair) Tint = U.Pick(new[] { U.C(200, 40, 40), U.C(40, 90, 190), U.C(240, 240, 235), U.C(40, 140, 70) });
    }

    public bool OnGround => Holder == null && !Flying && !Dead;

    public void DrawWorld(float time)
    {
        if (Dead || Holder != null) return;
        if (Def.Food)
        {
            float bob = 0.45f + MathF.Sin(time * 3 + Yaw) * 0.08f;
            Gfx.Push(new Vector3(Pos.X, bob, Pos.Z), time * 90 + Yaw);
            DrawArt(Kind, Tint);
            Gfx.Pop();
            Gfx.Surf(Gfx.Unlit);
            Gfx.Cylinder(new Vector3(Pos.X, 0.02f, Pos.Z), 0.35f + MathF.Sin(time * 4) * 0.04f, 0.01f, U.C(255, 210, 90, 110));
            Gfx.Surf(Gfx.Plain);
            return;
        }
        Rlgl.PushMatrix();
        Rlgl.Translatef(Pos.X, Pos.Y, Pos.Z);
        Rlgl.Rotatef(Yaw, 0, 1, 0);
        if (Flying) Rlgl.Rotatef(Spin, 1, 0, 0);
        else if (Kind == ItemKind.Chair) { /* chairs stand upright on the floor */ }
        else if (Kind != ItemKind.Brick && Kind != ItemKind.Bottle) Rlgl.Translatef(0, Rig.ShaftOf(Kind) is { } sh ? MathF.Max(sh.r, 0.016f) : 0.05f, -0.4f);   // resting on the floor
        if (Kind == ItemKind.Bottle && !Flying) Rlgl.Rotatef(90, 1, 0, 0);
        DrawArt(Kind, Tint, !Flying && Kind == ItemKind.Chair);
        Rlgl.PopMatrix();
    }

    /// <summary>Item art drawn along +Z from the grip at the origin.</summary>
    public static void DrawArt(ItemKind k, Color tint, bool chairUpright = false)
    {
        switch (k)
        {
            case ItemKind.Pipe:
                // 1.25-inch steel pipe (4.2 cm across) with a coupling on the end
                Gfx.Rod(new Vector3(0, 0, -0.12f), new Vector3(0, 0, 0.95f), 0.021f, U.C(140, 145, 150));
                Gfx.Rod(new Vector3(0, 0, 0.88f), new Vector3(0, 0, 0.97f), 0.027f, U.C(100, 100, 105));
                break;
            case ItemKind.Plank:
                Gfx.Box(new Vector3(0, 0, 0.38f), new Vector3(0.11f, 0.035f, 1.0f), U.C(165, 120, 72));
                Gfx.Box(new Vector3(0.02f, 0.02f, 0.6f), new Vector3(0.015f, 0.01f, 0.015f), U.C(80, 80, 80));
                break;
            case ItemKind.Bat:
                Gfx.Rod(new Vector3(0, 0, -0.1f), new Vector3(0, 0, 0.25f), 0.022f, U.C(30, 30, 30));
                Gfx.Box(new Vector3(0, 0, 0.55f), new Vector3(0.11f, 0.05f, 0.6f), U.C(225, 195, 135));
                Gfx.Box(new Vector3(0, -0.02f, 0.55f), new Vector3(0.05f, 0.035f, 0.58f), U.C(205, 170, 110));
                break;
            case ItemKind.Lathi:
                // 2.8 cm bamboo (police lathis are specified at 2.5 cm), with darker nodes
                Gfx.Rod(new Vector3(0, 0, -0.25f), new Vector3(0, 0, 1.3f), 0.014f, U.C(190, 160, 85));
                for (int i = 0; i < 4; i++) Gfx.Rod(new Vector3(0, 0, 0.1f + i * 0.35f), new Vector3(0, 0, 0.12f + i * 0.35f), 0.0158f, U.C(120, 95, 50));
                break;
            case ItemKind.Shovel:
                Gfx.Rod(new Vector3(0, 0, -0.15f), new Vector3(0, 0, 0.85f), 0.025f, U.C(150, 110, 60));   // handle
                Gfx.Box(new Vector3(0, 0, 1.0f), new Vector3(0.24f, 0.03f, 0.3f), U.C(110, 115, 120));
                break;
            case ItemKind.Chair:
                if (chairUpright)
                {
                    Gfx.Box(new Vector3(0, 0.45f, 0), new Vector3(0.45f, 0.05f, 0.45f), tint);
                    Gfx.Box(new Vector3(0, 0.72f, -0.2f), new Vector3(0.45f, 0.5f, 0.05f), tint);
                    foreach (var (x, z) in new[] { (-0.19f, -0.19f), (0.19f, -0.19f), (-0.19f, 0.19f), (0.19f, 0.19f) })
                        Gfx.Box(new Vector3(x, 0.22f, z), new Vector3(0.04f, 0.45f, 0.04f), U.Mul(tint, 0.85f));
                }
                else
                {
                    // held by the back-rest, legs pointing forward
                    Gfx.Box(new Vector3(0, 0, 0.25f), new Vector3(0.45f, 0.5f, 0.05f), tint);
                    Gfx.Box(new Vector3(0, -0.22f, 0.48f), new Vector3(0.45f, 0.05f, 0.45f), tint);
                    foreach (var (x, y) in new[] { (-0.19f, -0.43f), (0.19f, -0.43f), (-0.19f, -0.05f), (0.19f, -0.05f) })
                        Gfx.Box(new Vector3(x, y * 0.6f - 0.1f, 0.75f), new Vector3(0.04f, 0.04f, 0.45f), U.Mul(tint, 0.85f));
                }
                break;
            case ItemKind.Brick:
                Gfx.Box(new Vector3(0, 0.045f, 0), new Vector3(0.22f, 0.09f, 0.11f), U.C(170, 78, 52));
                break;
            case ItemKind.Bottle:
                Gfx.Cylinder(new Vector3(0, -0.1f, 0), 0.04f, 0.2f, U.C(50, 130, 60, 230));
                Gfx.Cylinder(new Vector3(0, 0.1f, 0), 0.016f, 0.08f, U.C(50, 130, 60, 230));
                break;
            case ItemKind.VadaPav:
                Gfx.Ellipsoid(new Vector3(0, -0.04f, 0), new Vector3(0.13f, 0.05f, 0.13f), U.C(215, 160, 80));
                Gfx.Ellipsoid(new Vector3(0, 0.01f, 0), new Vector3(0.12f, 0.035f, 0.12f), U.C(190, 120, 40));
                Gfx.Box(new Vector3(0.03f, 0.035f, 0.06f), new Vector3(0.06f, 0.02f, 0.03f), U.C(60, 140, 40));
                Gfx.Ellipsoid(new Vector3(0, 0.07f, 0), new Vector3(0.13f, 0.055f, 0.13f), U.C(225, 170, 90));
                break;
            case ItemKind.Chai:
                Gfx.Cylinder(new Vector3(0, -0.08f, 0), 0.06f, 0.15f, U.C(230, 235, 240, 200));
                Gfx.Cylinder(new Vector3(0, -0.07f, 0), 0.055f, 0.12f, U.C(170, 110, 60));
                Gfx.Surf(Gfx.Unlit);
                Gfx.Ball(new Vector3(0.0f, 0.15f, 0), 0.04f, U.C(255, 255, 255, 60));
                Gfx.Surf(Gfx.Plain);
                break;
        }
    }
}
