using Raylib_cs;

namespace Viewwor;

public enum EKind { Thug, Runner, Brawler, Stick, Vicky }

/// <summary>Character designs.</summary>
public static class Looks
{
    public static Look Hero() => new Look
    {
        Skin = U.C(170, 115, 80), Shirt = U.C(242, 244, 246), Sleeve = U.C(242, 244, 246), Pants = U.C(38, 52, 92),
        Shoes = U.C(25, 22, 22), Hair = U.C(18, 14, 12), HairStyle = 4, Tie = true, Accent = U.C(120, 20, 35), Watch = true, Feet = 0, Sole = U.C(22, 20, 18),
        Kit = "arjun"
    }.Role("hero");

    public static Look Kabir() => new Look
    {
        Skin = U.C(190, 140, 100), Shirt = U.C(236, 238, 240), Sleeve = U.C(236, 238, 240), Pants = U.C(38, 52, 92),
        Hair = U.C(30, 22, 16), HairStyle = 0, Tie = true, Accent = U.C(120, 20, 35), Glasses = true, Width = 0.92f, Feet = 1, Strap = U.C(40, 90, 170), Shoes = U.C(60, 60, 70),
        Kit = "kabir"
    }.Role("friend");

    static readonly Color[] Skins = { U.C(150, 100, 70), U.C(120, 80, 55), U.C(175, 120, 85), U.C(105, 70, 50), U.C(160, 110, 75) };
    static readonly Color[] Shirts = { U.C(60, 110, 60), U.C(170, 110, 40), U.C(60, 80, 140), U.C(110, 50, 110), U.C(150, 140, 120), U.C(40, 120, 130), U.C(140, 60, 40) };
    static readonly Color[] Pantses = { U.C(50, 45, 40), U.C(70, 80, 95), U.C(40, 40, 55), U.C(95, 80, 60) };

    public static Look Gang(EKind k, int seed)
    {
        var r = new Random(seed * 7919 + (int)k * 131);
        T P<T>(T[] a) => a[r.Next(a.Length)];
        var l = new Look
        {
            Skin = P(Skins), Shirt = P(Shirts), Pants = P(Pantses), Shoes = U.C(45, 35, 30), Hair = U.C(20, 16, 14),
            HairStyle = r.Next(3), Collar = r.Next(2) == 0,
            Kit = "thug" + (1 + Math.Abs(seed + (int)k) % 3)
        };
        l.Sleeve = l.Shirt;
        l.Feet = r.Next(3) == 0 ? 1 : 2;
        l.Shoes = P(new[] { U.C(50, 50, 55), U.C(120, 40, 40), U.C(40, 70, 120) });
        l.Strap = P(new[] { U.C(60, 40, 30), U.C(30, 80, 150), U.C(140, 30, 30) });
        l.Sole = l.Feet == 2 ? P(new[] { U.C(40, 60, 120), U.C(30, 30, 30), U.C(110, 70, 40) }) : U.C(35, 30, 28);
        switch (k)
        {
            case EKind.Thug:
                l.Mustache = r.Next(2) == 0; l.Stubble = !l.Mustache; l.Kada = r.Next(2) == 0; l.Vest = r.Next(3) == 0; l.Accent = U.C(30, 30, 35);
                l.LongSleeves = r.Next(2) == 0;
                l.Pattern = r.Next(5) < 2 ? 1 : 0;   // a checked shirt on some of them (the street's commonest)
                break;
            case EKind.Runner:
                l.Stubble = true; l.Width = 0.9f; l.Cap = r.Next(2) == 0; l.Bandana = !l.Cap; l.Accent = P(new[] { U.C(200, 40, 40), U.C(230, 150, 30), U.C(30, 30, 30) });
                l.Shirt = P(new[] { U.C(230, 200, 40), U.C(200, 60, 60), U.C(40, 160, 160) }); l.Sleeve = l.Skin; l.Collar = false;
                l.Pants = U.C(60, 70, 120); l.Feet = 1; l.Shoes = U.C(30, 30, 35); l.Strap = U.C(230, 60, 40);
                break;
            case EKind.Brawler:
                l.Width = 1.22f; l.Muscle = 1.12f; l.Belly = 0.08f; l.HairStyle = 3; l.Beardy = r.Next(2) == 0; l.Mustache = true; l.Beard = U.C(25, 20, 18);
                l.Shirt = U.C(235, 235, 225); l.Sleeve = l.Skin; l.Vest = true; l.Accent = U.C(60, 40, 30); l.Collar = false;
                l.Pants = U.C(90, 75, 55);
                break;
            case EKind.Stick:
                l.LongSleeves = true; l.Stubble = true; l.Bandana = true; l.Accent = U.C(150, 30, 30); l.Mustache = true;
                l.Pattern = r.Next(3) == 0 ? 1 : 0;
                l.Shirt = P(new[] { U.C(30, 30, 35), U.C(80, 30, 30), U.C(40, 60, 40) }); l.Sleeve = l.Shirt;
                break;
        }
        GameDef.Gang(l, k, seed);
        return l;
    }

    public static Look Vicky() => new Look
    {
        Skin = U.C(160, 108, 74), Shirt = U.C(185, 25, 35), Sleeve = U.C(185, 25, 35), LongSleeves = true, Pants = U.C(22, 22, 26),
        Shoes = U.C(110, 70, 40), Sole = U.C(40, 25, 15), Feet = 0, Hair = U.C(15, 12, 10), HairStyle = 1, Sunglasses = true, Chain = true, Mustache = true,
        Beard = U.C(20, 16, 14), Width = 1.06f, Muscle = 1.05f, Stubble = true, Kada = true,
        Kit = "vicky"
    }.Role("boss");

    public static Look Master() => new Look
    {
        Skin = U.C(125, 85, 60), Shirt = U.C(22, 20, 24), Sleeve = U.C(22, 20, 24), LongSleeves = true, Pants = U.C(30, 28, 30),
        Shoes = U.C(70, 20, 25), Hair = U.C(150, 150, 150), HairStyle = 5, Beardy = true, Beard = U.C(175, 175, 172), Mustache = true,
        Kurta = true, Shawl = true, Feet = 3, Sole = U.C(50, 30, 20), Accent = U.C(120, 15, 20), Width = 1.25f, Muscle = 1.15f, Belly = 0.05f, Collar = false, Eye = U.C(20, 14, 10),
        Kit = "master"
    }.Role("master");
}
