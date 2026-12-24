using System.Globalization;
using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>Test (LB_MOTION=file.csv with --record): every recorded frame, for every fighter, the state and the world
/// pose of the 17 main bones (position + rotation) - for an offline audit of the movement: planted feet sliding,
/// joints whipping faster than a body can move them, where the head and chest point relative to the opponent,
/// strike sequencing (hips before shoulders before fist), and how a blow's reaction unfolds.</summary>
public static class MotionLog
{
    public static readonly string Path = Environment.GetEnvironmentVariable("LB_MOTION");
    public static bool On => !string.IsNullOrEmpty(Path);
    static StreamWriter w;
    static readonly int[] B = { Skin.Pelvis, Skin.Abd, Skin.Chest, Skin.Neck, Skin.Head, Skin.LUp, Skin.LFore, Skin.LHand, Skin.RUp, Skin.RFore, Skin.RHand,
                                Skin.LThigh, Skin.LShin, Skin.LFoot, Skin.RThigh, Skin.RShin, Skin.RFoot };
    static readonly Dictionary<Fighter, int> ids = new();

    public static void Sample(Game g, float t)
    {
        if (w == null)
        {
            w = new StreamWriter(Path);
            var hdr = "t,id,role,state,stateT,atk,atkT,hp,px,py,pz,facing,tx,tz,hit,ftime";
            foreach (var b in B) { var n = Skin.BoneNames[b]; hdr += $",{n}_x,{n}_y,{n}_z,{n}_qx,{n}_qy,{n}_qz,{n}_qw"; }
            w.WriteLine(hdr);
        }
        var ci = CultureInfo.InvariantCulture;
        foreach (var f in g.Fighters)
        {
            if (f.Removed || !f.HasBones) continue;
            if (!ids.TryGetValue(f, out int id)) ids[f] = id = ids.Count;
            string role = f is Player ? "Arjun" : f is Enemy e ? (e.IsBoss ? "Vicky" : e.Kind.ToString()) : "Master";
            var tgt = f.LockTarget ?? (f is Player ? null : g.Fighters.FirstOrDefault(x => x is Player));
            var tp = tgt != null ? tgt.Pos : new Vector3(float.NaN);
            var s = new System.Text.StringBuilder();
            s.Append(string.Format(ci, "{0:0.000},{1},{2},{3},{4:0.000},{5},{6:0.000},{7:0.0},{8:0.0000},{9:0.0000},{10:0.0000},{11:0.0000},{12:0.000},{13:0.000},{14:0.000},{15:0.000}",
                t, id, role, f.State, f.StateT, f.State == FState.Attack && f.Atk != null ? f.Atk.Kind.ToString() : "", f.AtkT, f.HP,
                f.Pos.X, f.Pos.Y, f.Pos.Z, f.Facing, tp.X, tp.Z, f.LastHitTime, f.Time));
            foreach (var b in B)
            {
                var m = f.DrawnBones[b]; var q = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Matrix4x4.Multiply(m with { M41 = 0, M42 = 0, M43 = 0 }, 1f / f.Scale)));   // the bodies are drawn scaled: take the scale out of the rotation
                s.Append(string.Format(ci, ",{0:0.0000},{1:0.0000},{2:0.0000},{3:0.00000},{4:0.00000},{5:0.00000},{6:0.00000}",
                    m.Translation.X, m.Translation.Y, m.Translation.Z, q.X, q.Y, q.Z, q.W));
            }
            w.WriteLine(s.ToString());
        }
    }
    static StreamWriter cw;
    public static void SampleCam(Camera3D c, float t, bool cine)
    {
        cw ??= new StreamWriter(System.IO.Path.ChangeExtension(Path, ".cam.csv"));
        var ci = CultureInfo.InvariantCulture;
        cw.WriteLine(string.Format(ci, "{0:0.000},{1:0.0000},{2:0.0000},{3:0.0000},{4:0.0000},{5:0.0000},{6:0.0000},{7:0.00},{8}", t, c.Position.X, c.Position.Y, c.Position.Z, c.Target.X, c.Target.Y, c.Target.Z, c.FovY, cine ? 1 : 0));
    }
    public static void Close() { w?.Flush(); w?.Close(); w = null; cw?.Flush(); cw?.Close(); cw = null; }
}
