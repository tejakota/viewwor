using System.Numerics;
using Raylib_cs;

namespace Viewwor;

public enum PropKind { Solid, Breakable, Barrel, Decor, BrickPile }

/// <summary>
/// Anything placed in an arena. Collision is an axis-aligned box on the floor (Size = width, height, depth
/// before Yaw; yaw must be a multiple of 90 for collision). Art draws in local space, origin at the bottom centre.
/// </summary>
public class Prop
{
    public PropKind Kind;
    public Vector3 Pos, Size, Vel;
    public float Yaw, Spin, Tilt, Shake;
    public Action<Prop> Art;
    public int HP = 1, Variant;
    public bool Broken, IsWall;
    public Vector3 WallNormal;
    public Color Tint = U.C(200, 200, 200), DebrisColor = U.C(160, 120, 70);
    public ItemKind? Drop; public float DropChance = 1f;
    public string BreakSfx = "wood";
    public string Label;

    public bool Collides => Kind != PropKind.Decor && !Broken && Size.Y > 0.3f;
    bool Turned => ((int)MathF.Round(Yaw / 90f) & 1) == 1;
    public float HX => (Turned ? Size.Z : Size.X) * 0.5f;
    public float HZ => (Turned ? Size.X : Size.Z) * 0.5f;
    public Vector3 Center => Pos + new Vector3(0, Size.Y * 0.5f, 0);

    public void Draw(float time)
    {
        if (Broken || Art == null) return;
        var p = Pos;
        if (Shake > 0) p += new Vector3(MathF.Sin(time * 70) * Shake * 0.06f, 0, MathF.Cos(time * 63) * Shake * 0.06f);
        Rlgl.PushMatrix();
        Rlgl.Translatef(p.X, p.Y, p.Z);
        Rlgl.Rotatef(Yaw + Spin, 0, 1, 0);
        if (Tilt != 0) Rlgl.Rotatef(Tilt, 1, 0, 0);
        Art(this);
        Rlgl.PopMatrix();
    }

    /// <summary>Push a circle (XZ) out of this prop. Returns true and the push normal if they overlapped.</summary>
    public bool Push(ref Vector3 pos, float r, out Vector3 normal)
    {
        normal = Vector3.Zero;
        float minX = Pos.X - HX, maxX = Pos.X + HX, minZ = Pos.Z - HZ, maxZ = Pos.Z + HZ;
        float cx = U.Clamp(pos.X, minX, maxX), cz = U.Clamp(pos.Z, minZ, maxZ);
        float dx = pos.X - cx, dz = pos.Z - cz;
        float d2 = dx * dx + dz * dz;
        if (d2 > r * r) return false;
        if (d2 > 1e-8f)
        {
            float d = MathF.Sqrt(d2);
            normal = new Vector3(dx / d, 0, dz / d);
            pos.X = cx + normal.X * r; pos.Z = cz + normal.Z * r;
        }
        else
        {
            // centre inside the box: push out along the shallowest axis
            float l = pos.X - minX, rr = maxX - pos.X, b = pos.Z - minZ, f = maxZ - pos.Z;
            float m = MathF.Min(MathF.Min(l, rr), MathF.Min(b, f));
            if (m == l) { normal = -Vector3.UnitX; pos.X = minX - r; }
            else if (m == rr) { normal = Vector3.UnitX; pos.X = maxX + r; }
            else if (m == b) { normal = -Vector3.UnitZ; pos.Z = minZ - r; }
            else { normal = Vector3.UnitZ; pos.Z = maxZ + r; }
        }
        return true;
    }

    public bool Contains(Vector3 p, float margin = 0) =>
        p.X > Pos.X - HX - margin && p.X < Pos.X + HX + margin && p.Z > Pos.Z - HZ - margin && p.Z < Pos.Z + HZ + margin;
}
