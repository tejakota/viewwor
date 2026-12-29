using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>The five battlegrounds.</summary>
public static class Arenas
{
    public static Func<Arena>[] All = { Warehouse, School, Market, Construction, Rooftop };
    public static readonly string[] Names = { "GODOWN NO. 7", "BEHIND BLOCK C", "CHOR BAZAAR LANE", "SITE 14 CONSTRUCTION", "9TH FLOOR TERRACE" };

    static Color C(int r, int g, int b, int a = 255) => U.C(r, g, b, a);
    static Vector3 V(float x, float y, float z) => new(x, y, z);

    // ================================================================== WAREHOUSE
    public static Arena Warehouse()
    {
        var a = new Arena
        {
            Id = "warehouse", Name = "GODOWN NO. 7", Place = "Abandoned warehouse, dock road",
            Blurb = "Vicky's hideout. Shelving racks, a forklift and oil drums everywhere.",
            Features = new[] { "Kick oil drums to bowl over gang members", "Smash crates for planks and snacks", "Steel pipes lying around", "Slam enemies into racks and walls" },
            Accent = C(240, 170, 60),
            MinX = -14, MaxX = 14, MinZ = -10, MaxZ = 10,
            FloorSurf = Gfx.Concrete, FloorCol = C(128, 124, 116),
            HeroStart = V(0, 0, -4), VickySpot = V(-3.5f, 0, 6.6f), MasterFrom = V(-17, 0, 0), MasterTo = V(-11, 0, 0),
            Roster = EnemyDef.Of(EKind.Thug, EKind.Thug, EKind.Runner, EKind.Stick, EKind.Thug, EKind.Brawler, EKind.Runner, EKind.Stick, EKind.Thug, EKind.Brawler, EKind.Thug),
        };
        var e = a.Env;
        e.SkyTop = C(10, 10, 14); e.SkyBottom = C(28, 26, 30);
        e.SunDir = V(0.25f, -1f, 0.15f); e.SunCol = C(150, 150, 165); e.SunPower = 0.32f;
        e.AmbSky = C(92, 92, 104); e.AmbGround = C(56, 50, 44); e.Fog = C(20, 20, 24); e.FogDensity = 0.02f;
        foreach (var x in new[] { -8f, 0f, 8f }) foreach (var z in new[] { -4f, 4f })
                e.Lights.Add(new PLight(V(x, 4.4f, z), 11.5f, C(255, 205, 145), 1.35f));

        var wall = C(88, 104, 120);
        a.Wall(V(0, 0, 10.6f), V(29.6f, 8, 0.4f), PropArt.MetalWall, Vector3.UnitZ, wall);
        a.Wall(V(0, 0, -10.6f), V(29.6f, 8, 0.4f), PropArt.MetalWall, -Vector3.UnitZ, wall);
        a.Wall(V(-14.6f, 0, 0), V(21.6f, 8, 0.4f), PropArt.MetalWall, -Vector3.UnitX, wall, 90);
        a.Wall(V(14.6f, 0, 0), V(21.6f, 8, 0.4f), PropArt.MetalWall, Vector3.UnitX, wall, 90);
        a.Wall(V(-14.36f, 0, 0), V(4, 4.2f, 0.3f), PropArt.RollerDoor, -Vector3.UnitX, wall, 90);
        a.Wall(V(14.36f, 0, 4), V(4, 4.2f, 0.3f), PropArt.RollerDoor, Vector3.UnitX, wall, -90);
        a.Wall(V(3.5f, 0, 10.36f), V(3.6f, 4.2f, 0.3f), PropArt.RollerDoor, Vector3.UnitZ, wall, 180);
        a.Entrances.Add((V(-17, 0, 0), V(-11, 0, 0)));
        a.Entrances.Add((V(17, 0, 4), V(11, 0, 4)));
        a.Entrances.Add((V(3.5f, 0, 13), V(3.5f, 0, 6.5f)));
        a.Decor(19.5f, 4, V(2.5f, 3, 8), PropArt.Truck, -90);

        a.Solid(-9, 8.65f, V(4.6f, 4.2f, 1.3f), PropArt.Rack, 0, null, 1);
        a.Solid(-3.5f, 8.65f, V(4.6f, 4.2f, 1.3f), PropArt.Rack, 0, null, 2);
        a.Solid(10, 8.65f, V(4.6f, 4.2f, 1.3f), PropArt.Rack, 0, null, 3);
        a.Solid(-13.2f, -6, V(4.6f, 4.2f, 1.3f), PropArt.Rack, 90, null, 4);
        a.Solid(-9, -6.6f, V(1.4f, 1.8f, 1.2f), PropArt.PalletStack, 0, null, 1);
        a.Solid(-7.3f, -6.8f, V(1.4f, 1.25f, 1.2f), PropArt.PalletStack, 0, null, 2);
        a.Solid(11.6f, -7.6f, V(1.4f, 2.35f, 1.2f), PropArt.PalletStack, 0, null, 3);
        a.Solid(12.6f, -5.7f, V(1.4f, 1.25f, 1.2f), PropArt.PalletStack, 90, null, 4);
        a.Solid(8, -2.5f, V(1.3f, 2.2f, 2.6f), PropArt.Forklift, 90);

        var crate = C(0, 0, 0, 0);
        a.Breakable(-5, -3, V(0.9f, 0.9f, 0.9f), PropArt.Crate, 2, C(160, 118, 70), ItemKind.VadaPav, 0.7f, tint: crate);
        a.Breakable(-3.9f, -3.3f, V(0.9f, 0.9f, 0.9f), PropArt.Crate, 2, C(160, 118, 70), ItemKind.Plank, 1f, tint: crate);
        a.Breakable(5.5f, 2.6f, V(0.9f, 0.9f, 0.9f), PropArt.Crate, 2, C(160, 118, 70), ItemKind.Plank, 1f, tint: crate);
        a.Breakable(6.5f, 2.2f, V(0.8f, 0.8f, 0.8f), PropArt.Crate, 2, C(160, 118, 70), ItemKind.Chai, 0.6f, tint: crate);
        a.Breakable(2, -7.6f, V(0.9f, 0.9f, 0.9f), PropArt.Crate, 2, C(160, 118, 70), ItemKind.VadaPav, 0.8f, tint: crate);
        a.Breakable(-11.2f, 2.8f, V(0.9f, 0.9f, 0.9f), PropArt.Crate, 2, C(160, 118, 70), null, tint: crate);
        a.Breakable(-1.5f, 6.6f, V(0.8f, 0.6f, 0.7f), PropArt.Cardboard, 1, C(185, 145, 95), ItemKind.Bottle, 0.7f, "thud", variant: 1);
        a.Breakable(0.2f, 6.8f, V(0.7f, 0.5f, 0.6f), PropArt.Cardboard, 1, C(185, 145, 95), null, 1f, "thud", variant: 2);

        a.Barrel(-11.5f, 5.5f, C(40, 80, 170));
        a.Barrel(-10.8f, 6.2f, C(180, 40, 35), 1);
        a.Barrel(-11.9f, 6.6f, C(40, 80, 170));
        a.Barrel(2.3f, 4.4f, C(230, 170, 30));
        a.Barrel(3.1f, 4.9f, C(40, 80, 170), 1);
        a.Barrel(12.2f, -2.2f, C(180, 40, 35));

        a.ItemSpawns.Add((ItemKind.Pipe, V(-2, 0, 3.5f)));
        a.ItemSpawns.Add((ItemKind.Pipe, V(8.5f, 0, 5.8f)));
        a.ItemSpawns.Add((ItemKind.Plank, V(-7, 0, -2)));

        a.Backdrop = t =>
        {
            foreach (var x in new[] { -8f, 0f, 8f }) foreach (var z in new[] { -4f, 4f }) PropArt.HangingLamp(V(x, 4.7f, z), 7.8f);
            for (float x = -14; x <= 14; x += 4.66f) Gfx.Box(V(x, 7.9f, 0), V(0.3f, 0.5f, 21), C(60, 62, 66));
        };
        return a;
    }

    // ================================================================== SCHOOL
    public static Arena School()
    {
        var a = new Arena
        {
            Id = "school", Name = "BEHIND BLOCK C", Place = "School backyard, after the last bell",
            Blurb = "Where it all started. Old desks, benches, bins and a cricket bat someone forgot.",
            Features = new[] { "Break the old desk pile for plastic chairs", "Cricket bat by the pitch", "Knock thugs into the compound wall", "Bins hide glass bottles" },
            Accent = C(255, 170, 90),
            MinX = -13, MaxX = 13, MinZ = -9, MaxZ = 9,
            FloorSurf = Gfx.Dirt, FloorCol = C(178, 142, 102),
            HeroStart = V(0, 0, -3), VickySpot = V(0, 0, 5.6f), MasterFrom = V(0, 0, -13), MasterTo = V(0, 0, -7.5f),
            Roster = EnemyDef.Of(EKind.Thug, EKind.Runner, EKind.Thug, EKind.Stick, EKind.Runner, EKind.Brawler, EKind.Thug, EKind.Stick, EKind.Runner, EKind.Brawler, EKind.Thug),
        };
        var e = a.Env;
        e.SkyTop = C(55, 75, 140); e.SkyBottom = C(250, 168, 105);
        e.SunDir = V(0.78f, -0.36f, 0.32f); e.SunCol = C(255, 185, 125); e.SunPower = 1.15f;
        e.AmbSky = C(105, 105, 150); e.AmbGround = C(95, 72, 52); e.Fog = C(232, 165, 122); e.FogDensity = 0.012f;

        a.Wall(V(0, 0, 10.4f), V(30, 9, 2), PropArt.SchoolBuilding, Vector3.UnitZ, C(232, 205, 150), 180);
        var wc = C(222, 196, 170);
        a.Wall(V(-8.25f, 0, -9.6f), V(12, 2.2f, 0.3f), PropArt.CompoundWall, -Vector3.UnitZ, wc);
        a.Wall(V(8.25f, 0, -9.6f), V(12, 2.2f, 0.3f), PropArt.CompoundWall, -Vector3.UnitZ, wc);
        a.Wall(V(-13.6f, 0, 0), V(19.4f, 2.2f, 0.3f), PropArt.CompoundWall, -Vector3.UnitX, wc, 90);
        a.Wall(V(13.6f, 0, 0), V(19.4f, 2.2f, 0.3f), PropArt.CompoundWall, Vector3.UnitX, wc, 90);
        a.Decor(0, -9.6f, V(4.5f, 2.7f, 0.3f), PropArt.Gate);
        a.Entrances.Add((V(0, 0, -13), V(0, 0, -6.5f)));
        // out of the school door to the side of the tap stand (0, 8.55): straight through it, men walked into the stand
        // and stood behind it outside the yard for the rest of the fight
        a.Entrances.Add((V(2.45f, 0, 9.6f), V(2.45f, 0, 6.2f)));
        a.Entrances.Add((V(-16, 0, -4), V(-11, 0, -4)));

        a.Solid(-9.5f, -5.5f, V(0.5f, 3, 0.5f), PropArt.Tree, 0, null, 0);
        a.Solid(10, 3.5f, V(0.5f, 3, 0.5f), PropArt.Tree, 0, null, 1);
        foreach (var (x, z, v) in new[] { (-17f, -13f, 0), (12f, -14f, 1), (-5f, -15f, 1), (18f, 6f, 0), (-18f, 5f, 1), (4f, -16f, 0), (19f, -6f, 1) })
            a.Decor(x, z, V(1, 4, 1), PropArt.Tree, 0, null, v);

        a.Solid(-5, 7.6f, V(2.0f, 0.6f, 0.6f), PropArt.Bench, 180, C(50, 110, 60), 1);
        a.Solid(5, 7.6f, V(2.0f, 0.6f, 0.6f), PropArt.Bench, 180, C(50, 110, 60), 1);
        a.Solid(-3, -7.8f, V(2.0f, 0.6f, 0.6f), PropArt.Bench, 0, C(150, 60, 40));
        a.Solid(10.5f, -6.6f, V(3.2f, 1.0f, 1.1f), PropArt.BikeStand, 90);
        a.Solid(12.3f, -1, V(0.3f, 3, 0.3f), PropArt.HoopPole, -90);
        a.Solid(0, 8.55f, V(1.8f, 0.9f, 0.5f), PropArt.TapStand, 180);

        a.Breakable(-11.8f, 7.9f, V(0.7f, 1, 0.7f), PropArt.TrashBin, 2, C(40, 110, 60), ItemKind.Bottle, 1f, "clang", tint: C(40, 110, 60));
        a.Breakable(12.2f, 8.0f, V(0.7f, 1, 0.7f), PropArt.TrashBin, 2, C(40, 70, 150), ItemKind.Bottle, 0.7f, "clang", tint: C(40, 70, 150));
        a.Breakable(-7, -8.3f, V(0.7f, 1, 0.7f), PropArt.TrashBin, 2, C(40, 110, 60), ItemKind.Chai, 0.7f, "clang", tint: C(40, 110, 60));
        a.Breakable(-11, 0.5f, V(1.4f, 1.6f, 0.8f), PropArt.DeskStack, 2, C(150, 105, 60), ItemKind.Chair, 1f, "wood", 0);
        a.Breakable(8.3f, -1.8f, V(1.4f, 1.6f, 0.8f), PropArt.DeskStack, 2, C(150, 105, 60), ItemKind.Chair, 1f, "wood", 90);
        a.Breakable(-6.5f, 3.5f, V(0.8f, 0.6f, 0.7f), PropArt.Cardboard, 1, C(185, 145, 95), ItemKind.VadaPav, 1f, "thud", variant: 1);

        a.ItemSpawns.Add((ItemKind.Bat, V(-3, 0, -2)));
        a.ItemSpawns.Add((ItemKind.Chair, V(4, 0, -4)));
        a.ItemSpawns.Add((ItemKind.Chair, V(-8, 0, 3.5f)));
        a.ItemSpawns.Add((ItemKind.Bottle, V(2, 0, 5)));

        a.Backdrop = t =>
        {
            Gfx.Surf(Gfx.Unlit);
            Gfx.Ball(-Vector3.Normalize(a.Env.SunDir) * 150 + V(0, -10, 0), 9, C(255, 215, 160));
            Gfx.Surf(Gfx.Plain);
            for (int i = 0; i < 9; i++)
            {
                float ang = i / 9f * MathF.Tau + 0.3f; float r = 55 + (i % 3) * 12;
                Gfx.Surf(Gfx.DayWindows);
                Gfx.BoxB(MathF.Cos(ang) * r, 0, MathF.Sin(ang) * r, 10 + i % 4 * 3, 8 + (i * 7) % 14, 9, C(200 - i * 6, 180 - i * 4, 160));
                Gfx.Surf(Gfx.Plain);
            }
        };
        return a;
    }

    // ================================================================== MARKET
    public static Arena Market()
    {
        var a = new Arena
        {
            Id = "market", Name = "CHOR BAZAAR LANE", Place = "Night market, old city",
            Blurb = "A crowded lane of shuttered shops, string lights, fruit carts and parked scooters.",
            Features = new[] { "Fruit carts spill vada pav when smashed", "Bamboo lathis for reach", "Bottle crates = ammo to throw", "Tight lane - use the stalls as walls" },
            Accent = C(255, 90, 200),
            MinX = -12, MaxX = 12, MinZ = -7, MaxZ = 7,
            FloorSurf = Gfx.Asphalt, FloorCol = C(72, 70, 76),
            HeroStart = V(0, 0, -2), VickySpot = V(2.5f, 0, 4.0f), MasterFrom = V(16, 0, 0), MasterTo = V(10, 0, 0),
            Roster = EnemyDef.Of(EKind.Thug, EKind.Stick, EKind.Runner, EKind.Thug, EKind.Stick, EKind.Brawler, EKind.Runner, EKind.Thug, EKind.Stick, EKind.Brawler, EKind.Runner, EKind.Thug),
        };
        var e = a.Env;
        e.SkyTop = C(6, 6, 18); e.SkyBottom = C(48, 26, 58);
        e.SunDir = V(0.2f, -1f, 0.4f); e.SunCol = C(95, 105, 160); e.SunPower = 0.45f;
        e.AmbSky = C(58, 56, 92); e.AmbGround = C(34, 24, 32); e.Fog = C(22, 15, 32); e.FogDensity = 0.03f;
        e.Lights.Add(new PLight(V(-8, 3.6f, -1.5f), 9, C(255, 150, 80), 1.4f));
        e.Lights.Add(new PLight(V(-2, 3.6f, 2f), 9, C(255, 90, 200), 1.2f));
        e.Lights.Add(new PLight(V(4, 3.6f, -1.5f), 9, C(90, 200, 255), 1.2f));
        e.Lights.Add(new PLight(V(9.5f, 3.6f, 2f), 9, C(255, 220, 120), 1.3f));
        e.Lights.Add(new PLight(V(-8, 2.1f, 5.4f), 5, C(255, 230, 160), 1.0f));
        e.Lights.Add(new PLight(V(7, 2.1f, 5.4f), 5, C(255, 230, 160), 1.0f));
        e.Lights.Add(new PLight(V(-4.5f, 2.1f, -5.4f), 5, C(255, 230, 160), 1.0f));

        a.Wall(V(0, 0, 8.6f), V(60, 6.6f, 1.6f), PropArt.Facade, Vector3.UnitZ, C(165, 135, 118), 180, 1);
        a.Wall(V(0, 0, -8.6f), V(60, 6.6f, 1.6f), PropArt.Facade, -Vector3.UnitZ, C(140, 155, 145), 0, 2);
        a.Walled[0] = false; a.Walled[1] = false; // the lane continues at both ends
        a.Entrances.Add((V(-16, 0, -1), V(-10, 0, -1)));
        a.Entrances.Add((V(16, 0, 1), V(10, 0, 1)));
        a.Entrances.Add((V(-16, 0, 2.5f), V(-10, 0, 2.5f)));

        a.Solid(-8, 5.4f, V(2.6f, 2.5f, 1.6f), PropArt.Stall, 180, C(230, 60, 50), 0);
        a.Solid(-1.5f, 5.4f, V(2.6f, 2.5f, 1.6f), PropArt.Stall, 180, C(40, 140, 200), 1);
        a.Solid(7, 5.4f, V(2.6f, 2.5f, 1.6f), PropArt.Stall, 180, C(240, 180, 30), 2);
        a.Solid(-4.5f, -5.4f, V(2.6f, 2.5f, 1.6f), PropArt.Stall, 0, C(120, 60, 170), 1);
        a.Solid(4, -5.4f, V(2.6f, 2.5f, 1.6f), PropArt.Stall, 0, C(230, 60, 50), 0);

        a.Breakable(-4, 1.2f, V(2.2f, 1.1f, 1.2f), PropArt.Cart, 3, C(240, 140, 30), ItemKind.VadaPav, 1f, "wood", 0, null, 0);
        a.Breakable(6, -0.8f, V(2.2f, 1.1f, 1.2f), PropArt.Cart, 3, C(200, 30, 40), ItemKind.VadaPav, 1f, "wood", 180, null, 1);
        a.Solid(-10.6f, -3.6f, V(0.7f, 1.1f, 1.8f), PropArt.Scooter, 0, C(200, 40, 40));
        a.Solid(-9.6f, -3.8f, V(0.7f, 1.1f, 1.8f), PropArt.Scooter, 0, C(240, 240, 235));
        a.Solid(10.6f, 3.4f, V(0.7f, 1.1f, 1.8f), PropArt.Scooter, 180, C(40, 90, 170));
        a.Breakable(10, -5.6f, V(1.2f, 1.1f, 0.8f), PropArt.ChaiStall, 2, C(70, 90, 120), ItemKind.Chai, 1f, "clang");
        a.Breakable(1.5f, -6f, V(0.7f, 0.4f, 0.5f), PropArt.BottleCrate, 1, C(230, 190, 40), ItemKind.Bottle, 1f, "glass");
        a.Breakable(-6, 6.3f, V(0.7f, 0.4f, 0.5f), PropArt.BottleCrate, 1, C(230, 190, 40), ItemKind.Bottle, 1f, "glass");

        a.ItemSpawns.Add((ItemKind.Lathi, V(-6.5f, 0, -1.5f)));
        a.ItemSpawns.Add((ItemKind.Lathi, V(3, 0, 2.5f)));
        a.ItemSpawns.Add((ItemKind.Bottle, V(8.5f, 0, -4.3f)));
        a.ItemSpawns.Add((ItemKind.Bottle, V(-1, 0, 3.3f)));

        a.Backdrop = t =>
        {
            var anchors = new[] { (-14f, -7.7f, -10f, 7.7f), (-10f, 7.7f, -5f, -7.7f), (-5f, -7.7f, 0f, 7.7f), (0f, 7.7f, 5f, -7.7f), (5f, -7.7f, 10f, 7.7f), (10f, 7.7f, 14f, -7.7f) };
            foreach (var (x0, z0, x1, z1) in anchors) PropArt.StringLights(V(x0, 4.7f, z0), V(x1, 4.7f, z1), 0.8f, 14, t);
            foreach (var x in new[] { -13f, 0f, 13f })
            {
                Gfx.Cylinder(V(x, 0, -7.4f), 0.12f, 7.5f, C(120, 120, 115));
                Gfx.Box(V(x, 7.0f, -7.4f), V(1.6f, 0.1f, 0.1f), C(90, 90, 90));
            }
            for (int w = 0; w < 4; w++) Gfx.Rod(V(-13, 6.9f - w * 0.12f, -7.4f), V(0, 6.6f - w * 0.1f, -7.4f), 0.012f, C(15, 15, 15));
            for (int w = 0; w < 4; w++) Gfx.Rod(V(0, 6.6f - w * 0.1f, -7.4f), V(13, 6.9f - w * 0.12f, -7.4f), 0.012f, C(15, 15, 15));
            Gfx.Surf(Gfx.Unlit);
            Gfx.Ball(V(-40, 55, 90), 5, C(230, 230, 210));
            Gfx.Surf(Gfx.NightWindows);
            Gfx.BoxB(-38, 0, 0, 14, 16, 30, C(60, 55, 70));
            Gfx.BoxB(38, 0, 0, 14, 14, 30, C(60, 55, 70));
            Gfx.Surf(Gfx.Plain);
        };
        return a;
    }

    // ================================================================== CONSTRUCTION
    public static Arena Construction()
    {
        var a = new Arena
        {
            Id = "site", Name = "SITE 14 CONSTRUCTION", Place = "Half-built tower, harsh noon sun",
            Blurb = "Scaffolding, brick piles, cement bags and a concrete mixer. Bricks never run out.",
            Features = new[] { "Grab bricks from the piles and throw them", "Cement bags burst into dust clouds", "Shovels and rebar to swing", "Water drums roll when kicked" },
            Accent = C(255, 190, 40),
            MinX = -14, MaxX = 14, MinZ = -10, MaxZ = 10,
            FloorSurf = Gfx.Dirt, FloorCol = C(162, 132, 96),
            HeroStart = V(0, 0, -3), VickySpot = V(0, 0, 7.4f), MasterFrom = V(0, 0, -14), MasterTo = V(0, 0, -8.5f),
            Roster = EnemyDef.Of(EKind.Thug, EKind.Brawler, EKind.Thug, EKind.Stick, EKind.Runner, EKind.Thug, EKind.Brawler, EKind.Stick, EKind.Runner, EKind.Thug, EKind.Brawler, EKind.Thug),
        };
        var e = a.Env;
        e.SkyTop = C(95, 145, 215); e.SkyBottom = C(215, 225, 235);
        e.SunDir = V(-0.45f, -0.8f, -0.35f); e.SunCol = C(255, 245, 225); e.SunPower = 1.05f;
        e.AmbSky = C(140, 158, 190); e.AmbGround = C(122, 100, 80); e.Fog = C(205, 212, 222); e.FogDensity = 0.009f;

        var fence = C(40, 90, 170);
        a.Wall(V(-8.8f, 0, -10.6f), V(11.6f, 2.5f, 0.1f), PropArt.Fence, -Vector3.UnitZ, fence);
        a.Wall(V(8.8f, 0, -10.6f), V(11.6f, 2.5f, 0.1f), PropArt.Fence, -Vector3.UnitZ, fence);
        a.Wall(V(-14.6f, 0, 0), V(21.2f, 2.5f, 0.1f), PropArt.Fence, -Vector3.UnitX, fence, 90);
        a.Wall(V(14.6f, 0, 0), V(21.2f, 2.5f, 0.1f), PropArt.Fence, Vector3.UnitX, fence, 90);
        a.Wall(V(0, 0, 11.9f), V(28, 7, 4), PropArt.ColumnGrid, Vector3.UnitZ, C(160, 158, 150));
        a.Entrances.Add((V(0, 0, -14), V(0, 0, -7.5f)));
        a.Entrances.Add((V(-6, 0, 12), V(-6, 0, 7.5f)));
        a.Entrances.Add((V(6, 0, 12), V(6, 0, 7.5f)));

        a.Solid(-11, -6.5f, V(3, 4, 1.2f), PropArt.Scaffold, 90);
        var bp1 = a.Solid(-6, 4.5f, V(1.4f, 1.1f, 1.1f), PropArt.BrickPile); bp1.Kind = PropKind.BrickPile;
        var bp2 = a.Solid(7, -6.5f, V(1.4f, 1.1f, 1.1f), PropArt.BrickPile); bp2.Kind = PropKind.BrickPile;
        var bp3 = a.Solid(11, 6, V(1.4f, 1.1f, 1.1f), PropArt.BrickPile, 90); bp3.Kind = PropKind.BrickPile;
        a.Breakable(3, 7, V(1.3f, 0.9f, 0.9f), PropArt.CementBags, 1, C(220, 220, 215), null, 1, "thud");
        a.Breakable(-9.5f, 1.5f, V(1.3f, 0.9f, 0.9f), PropArt.CementBags, 1, C(220, 220, 215), ItemKind.VadaPav, 0.8f, "thud", 90);
        a.Breakable(4, -8.3f, V(1.3f, 0.7f, 0.9f), PropArt.CementBags, 1, C(220, 220, 215), ItemKind.Chai, 0.8f, "thud");
        a.Solid(9, 0.5f, V(1.2f, 1.9f, 2.4f), PropArt.Mixer);
        a.Solid(-3, -6.5f, V(3.2f, 1.0f, 3.2f), PropArt.SandPile);   // a heap of sand is a mass too
        a.Solid(-11, 7, V(3.2f, 2.7f, 2.2f), PropArt.Cabin, 90);
        a.Barrel(5, 4, C(40, 90, 170));
        a.Barrel(5.7f, 4.6f, C(40, 90, 170));
        a.Barrel(-2, 8.4f, C(40, 90, 170));

        a.ItemSpawns.Add((ItemKind.Shovel, V(-2, 0, 2)));
        a.ItemSpawns.Add((ItemKind.Pipe, V(5, 0, 2)));
        a.ItemSpawns.Add((ItemKind.Plank, V(-8, 0, -3)));
        a.ItemSpawns.Add((ItemKind.Brick, V(1, 0, -5)));

        a.Backdrop = t =>
        {
            PropArt.Crane(V(-24, 0, 22), 26);
            for (int i = 0; i < 10; i++)
            {
                float ang = i / 10f * MathF.Tau + 0.4f; float r = 60 + (i % 3) * 14;
                Gfx.Surf(Gfx.DayWindows);
                Gfx.BoxB(MathF.Cos(ang) * r, 0, MathF.Sin(ang) * r, 12 + i % 3 * 4, 14 + (i * 11) % 26, 12, C(205 - i * 5, 200 - i * 4, 190 - i * 3));
                Gfx.Surf(Gfx.Plain);
            }
        };
        return a;
    }

    // ================================================================== ROOFTOP
    public static Arena Rooftop()
    {
        var a = new Arena
        {
            Id = "roof", Name = "9TH FLOOR TERRACE", Place = "Apartment rooftop, city at night",
            Blurb = "Water tanks, AC units and a crumbling parapet. Three gaps lead straight down.",
            Features = new[] { "RING OUT: knock thugs through the broken parapet", "Water tanks and AC units to slam into", "Flower pots and boxes to smash", "Only one stair door - they queue up" },
            Accent = C(120, 170, 255),
            MinX = -11, MaxX = 11, MinZ = -9, MaxZ = 9, Slab = true,
            FloorSurf = Gfx.Tiles, FloorCol = C(152, 146, 138),
            HeroStart = V(0, 0, -1), VickySpot = V(6.6f, 0, 3.9f), MasterFrom = V(-7.6f, 0, 6.6f), MasterTo = V(-7.6f, 0, 2.5f),
            Roster = EnemyDef.Of(EKind.Thug, EKind.Runner, EKind.Stick, EKind.Thug, EKind.Brawler, EKind.Runner, EKind.Thug, EKind.Stick, EKind.Brawler, EKind.Runner, EKind.Thug),
        };
        var e = a.Env;
        e.SkyTop = C(8, 10, 30); e.SkyBottom = C(44, 48, 86);
        e.SunDir = V(0.4f, -0.7f, 0.5f); e.SunCol = C(125, 145, 205); e.SunPower = 0.6f;
        e.AmbSky = C(62, 70, 112); e.AmbGround = C(32, 32, 42); e.Fog = C(26, 30, 54); e.FogDensity = 0.011f;
        e.Lights.Add(new PLight(V(-7.6f, 2.6f, 4.4f), 8, C(255, 220, 160), 1.3f));
        e.Lights.Add(new PLight(V(6, 3.2f, -1), 10, C(160, 190, 255), 0.6f));
        e.Lights.Add(new PLight(V(-3, 3, -6), 8, C(255, 200, 140), 0.7f));

        a.WallHeight = 1.0f;   // the edge is a parapet
        a.Gaps.Add((2, -2.5f, 1.5f));
        a.Gaps.Add((0, -5f, -1.5f));
        a.Gaps.Add((1, 1f, 5f));
        void Para(float x0, float z0, float x1, float z1)
        {
            bool alongX = MathF.Abs(z1 - z0) < 0.01f;
            float len = alongX ? MathF.Abs(x1 - x0) : MathF.Abs(z1 - z0);
            var c = V((x0 + x1) / 2, 0, (z0 + z1) / 2);
            a.Solid(c.X, c.Z, V(len, 1.0f, 0.25f), PropArt.Parapet, alongX ? 0 : 90);   // a parapet is a mass
        }
        float ex = 11.25f, ez = 9.25f;
        Para(-ex, -ez, -2.5f, -ez); Para(1.5f, -ez, ex, -ez);
        Para(-ex, ez, ex, ez);
        Para(-ex, -ez, -ex, -5f); Para(-ex, -1.5f, -ex, ez);
        Para(ex, -ez, ex, 1f); Para(ex, 5f, ex, ez);

        a.Solid(-7, 6.8f, V(4, 3, 3.6f), PropArt.StairRoom, 180);
        a.Entrances.Add((V(-7.6f, 0, 6.6f), V(-7.6f, 0, 3.2f)));
        a.Entrances.Add((V(-7.6f, 0, 6.6f), V(-6.0f, 0, 2.6f)));
        a.Solid(5, 6.6f, V(2.4f, 2.5f, 2.4f), PropArt.WaterTank);
        a.Solid(8.2f, 6.6f, V(2.4f, 2.5f, 2.4f), PropArt.WaterTank);
        a.Solid(-9.8f, -7.8f, V(0.9f, 0.75f, 0.45f), PropArt.ACUnit, 90);
        a.Solid(3, -8.5f, V(0.9f, 0.75f, 0.45f), PropArt.ACUnit, 0);
        a.Solid(-3, 8.5f, V(0.9f, 0.75f, 0.45f), PropArt.ACUnit, 180);
        a.Solid(9.6f, -7, V(0.5f, 1.8f, 0.5f), PropArt.Dish, 180);
        a.Decor(1.5f, 8.7f, V(5, 2.2f, 0.1f), PropArt.Clothesline);
        a.Breakable(-10.3f, 8.4f, V(0.5f, 0.9f, 0.5f), PropArt.Pot, 1, C(170, 80, 50), null, 1, "thud", variant: 0);
        a.Breakable(10.4f, -8.4f, V(0.5f, 0.9f, 0.5f), PropArt.Pot, 1, C(170, 80, 50), ItemKind.Chai, 0.6f, "thud", variant: 1);
        a.Breakable(-4.5f, -8.5f, V(0.5f, 0.9f, 0.5f), PropArt.Pot, 1, C(170, 80, 50), null, 1, "thud", variant: 3);
        a.Breakable(-4, -2.5f, V(0.8f, 0.7f, 0.8f), PropArt.Cardboard, 1, C(185, 145, 95), ItemKind.Pipe, 1f, "thud", variant: 0);
        a.Breakable(4.5f, 1.5f, V(0.8f, 0.6f, 0.7f), PropArt.Cardboard, 1, C(185, 145, 95), ItemKind.VadaPav, 1f, "thud", variant: 1);
        a.Breakable(-1, 5.6f, V(0.7f, 0.5f, 0.6f), PropArt.Cardboard, 1, C(185, 145, 95), ItemKind.Bottle, 1f, "thud", variant: 2);

        a.ItemSpawns.Add((ItemKind.Pipe, V(2, 0, -3)));
        a.ItemSpawns.Add((ItemKind.Lathi, V(-5, 0, 2)));
        a.ItemSpawns.Add((ItemKind.Bottle, V(7, 0, -2)));
        a.ItemSpawns.Add((ItemKind.Brick, V(-1, 0, -6)));

        var rnd = new Random(99);
        var towers = new List<(float x, float z, float w, float d, float top, int tint)>();
        for (int i = 0; i < 46; i++)
        {
            float ang = (float)rnd.NextDouble() * MathF.Tau, r = 22 + (float)rnd.NextDouble() * 70;
            towers.Add((MathF.Cos(ang) * r, MathF.Sin(ang) * r, 6 + (float)rnd.NextDouble() * 10, 6 + (float)rnd.NextDouble() * 10, -6 + (float)rnd.NextDouble() * (r * 0.5f), rnd.Next(3)));
        }
        a.Backdrop = t =>
        {
            Gfx.Surf(Gfx.NightWindows);
            Gfx.Box(V(0, -15.3f, 0), V(22.7f, 30, 18.7f), C(110, 100, 95));
            Color[] tints = { C(90, 95, 120), C(120, 105, 95), C(80, 90, 90) };
            foreach (var tw in towers) Gfx.BoxB(tw.x, -32, tw.z, tw.w, tw.top + 32, tw.d, tints[tw.tint]);
            Gfx.Surf(Gfx.Asphalt);
            Gfx.Box(V(0, -31, 0), V(300, 1, 300), C(30, 30, 36));
            Gfx.Surf(Gfx.Unlit);
            Gfx.Ball(V(60, 70, 110), 7, C(235, 235, 215));
            for (int i = 0; i < 40; i++)
            {
                float ang = i / 40f * MathF.Tau;
                Gfx.Ball(V(MathF.Cos(ang) * 40, -30.2f, MathF.Sin(ang) * 40), 0.4f, C(255, 200, 120));
            }
            Gfx.Surf(Gfx.Plain);
            // broken bricks at the gaps
            foreach (var (x, z) in new[] { (-2.6f, -9.3f), (1.6f, -9.2f), (-11.3f, -1.4f), (-11.2f, -5.1f), (11.3f, 0.9f), (11.2f, 5.1f) })
                Gfx.BoxR(V(x, 0.06f, z), V(0.24f, 0.12f, 0.12f), x * 40, C(180, 90, 60));
        };
        return a;
    }
}
