using System.Numerics;

namespace Viewwor;

/// <summary>
/// The arena's solid masses as boxes - crates, racks, carts, the forklift, walls and parapets - and everything
/// else kept out of them and out of each other: bodies (every part, standing or lying), limbs, held sticks, items
/// lying on the floor, rolling barrels.
/// </summary>
public partial class Game
{
    /// <summary>Solid boxes this frame (props that collide, and the arena's walls / parapets, open where it is open).</summary>
    public readonly List<(Vector3 min, Vector3 max)> SolidBoxes = new();
    /// <summary>Only the props (no walls): what someone walking in through a doorway / up the stairs can bump into.</summary>
    public readonly List<(Vector3 min, Vector3 max)> PropBoxes = new();

    void BuildSolids()
    {
        SolidBoxes.Clear(); PropBoxes.Clear();
        var a = Arena;
        foreach (var p in a.Props)
            if (p.Collides)
                SolidBoxes.Add((new Vector3(p.Pos.X - p.HX, p.Pos.Y, p.Pos.Z - p.HZ), new Vector3(p.Pos.X + p.HX, p.Pos.Y + p.Size.Y, p.Pos.Z + p.HZ)));
        PropBoxes.AddRange(SolidBoxes);
        Rig.PropBoxes = PropBoxes;
        // the edges: walls (3 m) where walled, nothing in the gaps
        for (int side = 0; side < 4; side++)
        {
            if (!a.Walled[side]) continue;      // an open edge (a street running on, a roof edge with its own parapet props)
            float h = a.WallHeight, t = 2f;
            bool alongZ = side < 2;
            float lo = alongZ ? a.MinZ - t : a.MinX - t, hi = alongZ ? a.MaxZ + t : a.MaxX + t;
            var cuts = a.Gaps.Where(g => g.side == side).OrderBy(g => g.a).ToList();
            float s0 = lo;
            foreach (var (_, ga, gb) in cuts.Append((side, hi, hi)))
            {
                if (ga > s0)
                {
                    if (alongZ)
                    {
                        float x0 = side == 0 ? a.MinX - t : a.MaxX, x1 = side == 0 ? a.MinX : a.MaxX + t;
                        SolidBoxes.Add((new Vector3(x0, 0, s0), new Vector3(x1, h, ga)));
                    }
                    else
                    {
                        float z0 = side == 2 ? a.MinZ - t : a.MaxZ, z1 = side == 2 ? a.MinZ : a.MaxZ + t;
                        SolidBoxes.Add((new Vector3(s0, 0, z0), new Vector3(ga, h, z1)));
                    }
                }
                s0 = MathF.Max(s0, gb);
            }
        }
        Rig.Boxes = SolidBoxes;
    }

    /// <summary>How far a sphere is inside a box, and the way out (3D; on top counts as out upward).</summary>
    public static float BoxPen(in (Vector3 min, Vector3 max) b, Vector3 c, float r, out Vector3 n)
    {
        var q = Vector3.Clamp(c, b.min, b.max);
        var d = c - q; float l = d.Length();
        if (l > 1e-6f) { n = d / l; return r - l; }
        // centre inside: out through the nearest face
        float[] f = { c.X - b.min.X, b.max.X - c.X, c.Y - b.min.Y, b.max.Y - c.Y, c.Z - b.min.Z, b.max.Z - c.Z };
        int k = Array.IndexOf(f, f.Min());
        n = k switch { 0 => -Vector3.UnitX, 1 => Vector3.UnitX, 2 => -Vector3.UnitY, 3 => Vector3.UnitY, 4 => -Vector3.UnitZ, _ => Vector3.UnitZ };
        return r + f[k];
    }

    /// <summary>Whole bodies out of the boxes: a man lying against a crate or a wall, leaning into a rack, falling
    /// onto a cart is moved out along the horizontal way out (sideways off a box, not lifted onto it).</summary>
    void BodiesOutOfSolids()
    {
        foreach (var f in Fighters)
        {
            if (f.Removed || !f.HasBones || f.State is FState.Falling or FState.Grabbed) continue;
            bool entering = f.State == FState.Entering;   // walking in from outside: the walls are behind him, the crates are not
            if (f.IgnoreBounds && !entering) continue;
            if (entering && f is Enemy { EnterGhost: true }) continue;
            var boxes = entering ? PropBoxes : SolidBoxes;
            var balls = BallsOf(f);
            var pos0 = f.Pos;
            for (int pass = 0; pass < 3; pass++)
            {
                Vector3 push = Vector3.Zero;
                foreach (var bx in boxes)
                {
                    if (f.Pos.X < bx.min.X - 2 || f.Pos.X > bx.max.X + 2 || f.Pos.Z < bx.min.Z - 2 || f.Pos.Z > bx.max.Z + 2) continue;
                    foreach (var b in balls)
                    {
                        float pen = BoxPen(bx, b.C, b.R, out var n);
                        if (pen <= 0.005f) continue;
                        var h = new Vector3(n.X, 0, n.Z);
                        if (h.LengthSquared() < 0.01f)
                        {   // straight down into the top: out sideways to the nearer side
                            var c = (bx.min + bx.max) * 0.5f; h = new Vector3(b.C.X - c.X, 0, b.C.Z - c.Z);
                            if (h.LengthSquared() < 1e-6f) h = Vector3.UnitX;
                            float dx = MathF.Min(b.C.X - bx.min.X, bx.max.X - b.C.X), dz = MathF.Min(b.C.Z - bx.min.Z, bx.max.Z - b.C.Z);
                            pen = MathF.Min(dx, dz) + b.R;
                            h = dx < dz ? new Vector3(MathF.Sign(h.X), 0, 0) : new Vector3(0, 0, MathF.Sign(h.Z));
                        }
                        h = Vector3.Normalize(h);
                        // keep the largest push along each axis direction
                        var want = h * pen;
                        if (MathF.Abs(want.X) > MathF.Abs(push.X)) push.X = want.X;
                        if (MathF.Abs(want.Z) > MathF.Abs(push.Z)) push.Z = want.Z;
                    }
                }
                if (push.LengthSquared() < 1e-6f) break;
                f.Pos += push; f.ShiftBones(push);
                balls = BallsOf(f);
                if (Vector3.Dot(f.Knock, push) < 0) f.Knock -= Vector3.Normalize(push) * Vector3.Dot(f.Knock, Vector3.Normalize(push));
            }
            if (Phys.On)
            {   // out of a crate at a speed a body can be pushed at (5 m/s), over the next steps if need be - not put
                // outside it in one (an arm swung into a crate used to move the whole man 24 cm in a sixtieth of a second)
                var moved = U.Flat(f.Pos - pos0); float ml = moved.Length(), max = 5f * stepDt;
                if (ml > max) { var back = moved * ((ml - max) / ml); f.Pos -= back; f.ShiftBones(-back); }
            }
        }
    }

    // ------------------------------------------------------------------ items on the floor
    /// <summary>Where a lying item is: points along it (a stick along its length) and their radius.</summary>
    public static IEnumerable<(Vector3 p, float r)> ItemFootprint(Item it)
    {
        if (Rig.ShaftOf(it.Kind) is { } sh)
        {
            var dir = new Vector3(MathF.Sin(it.Yaw * MathF.PI / 180), 0, MathF.Cos(it.Yaw * MathF.PI / 180));
            float r = MathF.Max(sh.r, 0.03f);
            for (float z = sh.z0 - 0.4f; z <= sh.z1 - 0.4f + 1e-3f; z += 0.08f)
                yield return (it.Pos + dir * z + new Vector3(0, r, 0), r);
        }
        else yield return (it.Pos + new Vector3(0, 0.08f, 0), it.Kind == ItemKind.Chair ? 0.3f : 0.09f);
    }

    /// <summary>Items lying on the floor are masses too: a foot or a falling body pushes a stick aside instead of
    /// passing through it; they never rest inside a crate or inside each other.</summary>
    void ItemsSolid()
    {
        var ground = Items.Where(i => i.OnGround).ToList();
        foreach (var it in ground)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                Vector3 push = Vector3.Zero;
                void Want(Vector3 n, float pen)
                {
                    var h = new Vector3(n.X, 0, n.Z);
                    if (h.LengthSquared() < 1e-4f) return;
                    var w = Vector3.Normalize(h) * pen;
                    if (MathF.Abs(w.X) > MathF.Abs(push.X)) push.X = w.X;
                    if (MathF.Abs(w.Z) > MathF.Abs(push.Z)) push.Z = w.Z;
                }
                foreach (var (p, r) in ItemFootprint(it))
                {
                    foreach (var bx in SolidBoxes)
                    {
                        float pen = BoxPen(bx, p, r, out var n);
                        if (pen > 0.003f) Want(n.Y > 0.7f ? p - (bx.min + bx.max) * 0.5f : n, pen);
                    }
                    foreach (var f in Fighters)
                    {
                        if (f.Removed || !f.HasBones || U.FlatDist(f.Pos, p) > 1.4f * f.Scale) continue;
                        foreach (var b in BallsOf(f))
                        {
                            float pen = b.R + r - Vector3.Distance(b.C, p);
                            if (pen > 0.003f) Want(p - b.C, pen);
                        }
                    }
                    foreach (var o in ground)
                    {
                        if (o == it) continue;
                        foreach (var (q, rq) in ItemFootprint(o))
                        {
                            float pen = r + rq - Vector3.Distance(p, q);
                            if (pen > 0.003f) Want(p - q, pen * 0.5f);
                        }
                    }
                }
                if (push.LengthSquared() < 1e-7f) break;
                it.Pos += push;
            }
        }
    }

    /// <summary>Rolling barrels and people: neither passes through the other (a man stops a slow barrel, a fast one
    /// still knocks him - see UpdateProps).</summary>
    void BarrelsAndBodies()
    {
        foreach (var p in Arena.Props)
        {
            if (p.Kind != PropKind.Barrel || p.Broken) continue;
            foreach (var f in Fighters)
            {
                if (f.Removed || f.IgnoreBounds || f.State == FState.Falling) continue;
                var d = U.Flat(p.Pos - f.Pos); float l = d.Length(), min = 0.3f + f.Radius * 0.75f;
                if (l >= min || l < 1e-4f) continue;
                var n = d / l;
                p.Pos += n * (min - l);                                  // a drum is much lighter than a man
                float into = Vector3.Dot(p.Vel, -n);
                if (into > 0) p.Vel += n * into;
            }
        }
    }

    /// <summary>Test: deepest any body part is inside a solid box / any lying item inside a body, box or other item.</summary>
    public (float body, string bodyWho, float item, string itemWho) MeasureSolids()
    {
        float wb = 0, wi = 0; string bw = "", iw = "";
        foreach (var f in Fighters)
        {
            if (f.Removed || !f.HasBones || f.IgnoreBounds || f.State is FState.Entering or FState.Falling or FState.Grabbed) continue;
            foreach (var b in BallsOf(f))
                foreach (var bx in SolidBoxes)
                {
                    float pen = BoxPen(bx, b.C, b.R, out _);
                    if (pen > wb) { wb = pen; bw = $"{f.Name} {f.State} {Skin.BoneNames[b.Bone]}"; }
                }
        }
        var ground = Items.Where(i => i.OnGround).ToList();
        foreach (var it in ground)
            foreach (var (p, r) in ItemFootprint(it))
            {
                foreach (var bx in SolidBoxes) { float pen = BoxPen(bx, p, r, out _); if (pen > wi) { wi = pen; iw = $"{it.Kind} in a box"; } }
                foreach (var f in Fighters)
                {
                    if (f.Removed || !f.HasBones || U.FlatDist(f.Pos, p) > 1.4f * f.Scale) continue;
                    foreach (var b in BallsOf(f)) { float pen = b.R + r - Vector3.Distance(b.C, p); if (pen > wi) { wi = pen; iw = $"{it.Kind} in {f.Name} ({f.State})"; } }
                }
            }
        return (wb, bw, wi, iw);
    }
}
