using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>A posed, non-simulated character used for menus and story scenes.</summary>
public class Actor
{
    public Vector3 Pos; public float Yaw; public Look Look; public float Scale = 1; public ItemKind? Held;
    public Func<float, Pose> PoseAt = Anim.Guard;
    public Actor(Vector3 pos, float yaw, Look look, Func<float, Pose> pose, float scale = 1, ItemKind? held = null)
    { Pos = pos; Yaw = yaw; Look = look; PoseAt = pose; Scale = scale; Held = held; }
    public Actor Facing(Vector3 target) { Yaw = U.YawTo(Pos, target); return this; }

    public void Draw(float t)
    {
        Action held = Held.HasValue ? () => Item.DrawArt(Held.Value, U.C(200, 40, 40)) : null;
        Rig.HeldShaft = Held.HasValue ? Rig.ShaftOf(Held.Value) : null;
        Rig.HeldHandle = Held.HasValue ? ItemDef.All[Held.Value].Handle : 0;
        Rig.Draw(Pos, Yaw, PoseAt(t), Look, Scale, 0, held);
        Rig.HeldShaft = null;
    }
}

/// <summary>Renders an arena with posed actors (title screen, arena select, story).</summary>
public static class Showcase
{
    public static void Render(Arena a, Camera3D cam, List<Actor> cast, float t, List<Item> items = null, Env envOverride = null)
    {
        var env = envOverride ?? a.Env;
        void Scene(bool shadow)
        {
            if (!shadow) { a.Backdrop?.Invoke(t); a.DrawFloor(); }
            a.DrawProps(t, cam.Position, !shadow);
            if (items != null) foreach (var it in items) it.DrawWorld(t);
            foreach (var c in cast) c.Draw(t);
        }
        var center = new Vector3((a.MinX + a.MaxX) / 2, 0, (a.MinZ + a.MaxZ) / 2);
        float extent = MathF.Max(a.MaxX - a.MinX, a.MaxZ - a.MinZ) + 10;
        if (Gfx.BeginShadowPass(env, center, extent)) { Scene(true); Gfx.EndShadowPass(); }
        ClearBackground(env.SkyBottom);
        DrawRectangleGradientV(0, 0, GetScreenWidth(), GetScreenHeight(), env.SkyTop, env.SkyBottom);
        BeginMode3D(cam);
        Gfx.Apply(env, cam.Position);
        Gfx.BindShadows(true);
        Scene(false);
        EndMode3D();
    }
}
