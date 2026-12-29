using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>A fighting location: bounds, lighting, props, items, entrances and special rules.</summary>
public class Arena
{
    public string Id = "", Name = "", Place = "", Blurb = "";
    public string[] Features = Array.Empty<string>();
    public Color Accent = U.C(255, 200, 80);
    public float MinX = -12, MaxX = 12, MinZ = -9, MaxZ = 9;
    public int FloorSurf = Gfx.Concrete; public Color FloorCol = U.C(130, 128, 122);
    public bool Slab; // rooftop: floor only covers the roof, void below
    public Env Env = new();
    public List<Prop> Props = new();
    public List<(ItemKind kind, Vector3 pos)> ItemSpawns = new();
    public List<(Vector3 from, Vector3 to)> Entrances = new();
    public Vector3 HeroStart, VickySpot, MasterFrom, MasterTo;
    /// <summary>Openings in the boundary where knocked-back enemies can fall: side 0=minX 1=maxX 2=minZ 3=maxZ, range along the edge.</summary>
    public List<(int side, float a, float b)> Gaps = new();
    public Action<float> Backdrop;
    public EnemyDef[] Roster = Array.Empty<EnemyDef>();
    /// <summary>Who stands watching and steps in when the gang is down (null: the built-in boss), when Rules.Boss.</summary>
    public EnemyDef Boss;
    /// <summary>Things to pick up, the place to get to, guards on their rounds, places to hide, spots that set
    /// something off - what a game that is not (only) a fight is made of. All empty in the built-in arenas.</summary>
    public List<Pickup> Pickups = new();
    public GoalZone Goal;
    public List<GuardPost> Guards = new();
    public List<HideSpot> Hides = new();
    public List<Trigger> Triggers = new();
    /// <summary>What the player is told to do here (shown under the clock); null: the rules' own line.</summary>
    public string Objective;
    /// <summary>Changes to the game's rules that hold in this arena only (applied when its fight starts).</summary>
    public Action ArenaRules;
    /// <summary>Story slides shown before this arena's fight (a chapter's opening); null: none.</summary>
    public List<Story.Slide> Intro;
    public bool HasWalls = true;
    /// <summary>Which boundary sides are solid walls you can be slammed into: minX, maxX, minZ, maxZ.</summary>
    public bool[] Walled = { true, true, true, true };
    /// <summary>How high the edge is where it is walled (3 m walls; a rooftop's parapet is 1 m).</summary>
    public float WallHeight = 3f;

    // ---------------------------------------------------------------- building helpers
    public Prop Add(PropKind kind, Vector3 pos, Vector3 size, Action<Prop> art, float yaw = 0, Color? tint = null, int variant = 0)
    {
        var p = new Prop { Kind = kind, Pos = pos, Size = size, Art = art, Yaw = yaw, Variant = variant };
        if (tint.HasValue) p.Tint = tint.Value;
        Props.Add(p);
        return p;
    }

    public Prop Solid(float x, float z, Vector3 size, Action<Prop> art, float yaw = 0, Color? tint = null, int variant = 0) => Add(PropKind.Solid, new Vector3(x, 0, z), size, art, yaw, tint, variant);
    public Prop Decor(float x, float z, Vector3 size, Action<Prop> art, float yaw = 0, Color? tint = null, int variant = 0) => Add(PropKind.Decor, new Vector3(x, 0, z), size, art, yaw, tint, variant);

    public Prop Breakable(float x, float z, Vector3 size, Action<Prop> art, int hp, Color debris, ItemKind? drop = null, float dropChance = 1f, string sfx = "wood", float yaw = 0, Color? tint = null, int variant = 0)
    {
        var p = Add(PropKind.Breakable, new Vector3(x, 0, z), size, art, yaw, tint, variant);
        p.HP = hp; p.DebrisColor = debris; p.Drop = drop; p.DropChance = dropChance; p.BreakSfx = sfx;
        return p;
    }

    public Prop Barrel(float x, float z, Color tint, int variant = 0)
    {
        var p = Add(PropKind.Barrel, new Vector3(x, 0, z), new Vector3(0.6f, 0.9f, 0.6f), PropArt.Barrel, U.F(0, 360), tint, variant);
        p.DebrisColor = tint;
        return p;
    }

    /// <summary>Boundary wall (visual). outward = direction pointing out of the arena, used for camera cut-away.</summary>
    public Prop Wall(Vector3 center, Vector3 size, Action<Prop> art, Vector3 outward, Color tint, float yaw = 0, int variant = 0)
    {
        var p = Add(PropKind.Decor, center, size, art, yaw, tint, variant);
        p.IsWall = true; p.WallNormal = outward;
        return p;
    }

    // ---------------------------------------------------------------- queries
    public bool InGap(int side, float along)
    {
        foreach (var g in Gaps) if (g.side == side && along > g.a && along < g.b) return true;
        return false;
    }

    /// <summary>Whether nothing solid (a crate, a rack, a wall-high prop) stands on the line between two points.</summary>
    public bool SightClear(Vector3 from, Vector3 to)
    {
        for (int i = 1; i < 24; i++)
        {
            var q = Vector3.Lerp(from, to, i / 24f);
            foreach (var p in Props)
                if (p.Collides && !p.IsWall && q.Y < p.Pos.Y + p.Size.Y && MathF.Abs(q.X - p.Pos.X) < p.HX && MathF.Abs(q.Z - p.Pos.Z) < p.HZ) return false;
        }
        return true;
    }

    public Vector3 RandomFreePoint(float margin = 1.2f)
    {
        for (int i = 0; i < 40; i++)
        {
            var p = new Vector3(U.F(MinX + margin, MaxX - margin), 0, U.F(MinZ + margin, MaxZ - margin));
            bool ok = true;
            foreach (var pr in Props) if (pr.Collides && pr.Contains(p, 0.8f)) { ok = false; break; }
            if (ok) return p;
        }
        return Vector3.Zero;
    }

    // ---------------------------------------------------------------- drawing
    public void DrawFloor()
    {
        Gfx.Surf(FloorSurf);
        if (Slab)
        {
            Gfx.Box(new Vector3((MinX + MaxX) / 2, -0.3f, (MinZ + MaxZ) / 2), new Vector3(MaxX - MinX + 0.7f, 0.6f, MaxZ - MinZ + 0.7f), FloorCol);
        }
        else
        {
            Gfx.Box(new Vector3(0, -0.5f, 0), new Vector3(260, 1, 260), FloorCol);
        }
        Gfx.Surf(Gfx.Plain);
    }

    public void DrawProps(float time, Vector3 cam, bool cutaway = true)
    {
        foreach (var p in Props)
        {
            if (p.Broken) continue;
            if (cutaway && p.IsWall)
            {
                var toCam = cam - p.Center;
                if (Vector3.Dot(U.Flat(toCam), p.WallNormal) > 0.3f && p.Size.Y > 1.4f) continue;
            }
            p.Draw(time);
        }
    }
}
