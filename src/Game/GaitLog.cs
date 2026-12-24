using System.Numerics;

namespace Viewwor;

/// <summary>Test (LB_GAIT=1 with --record): how the feet move while a man travels - each foot's height (ankle above
/// its lowest) and speed, every recorded frame. Walking alternates the feet with a short double support; hopping or
/// gliding on one leg shows as one foot up for long stretches, or a planted foot sliding.</summary>
public static class GaitLog
{
    public static bool On = Environment.GetEnvironmentVariable("LB_GAIT") == "1";
    class Acc { public int N, LUp, RUp, BothUp, BothDown, Slide, LongestL, LongestR, RunL, RunR; public string LongAt = ""; }
    class Track { public Vector3 Pos, LA, RA; public bool Has; public float Base = 9; }
    static readonly SortedDictionary<string, Acc> acc = new();
    static readonly Dictionary<Fighter, Track> tr = new();
    static readonly List<string> trace = new();
    static readonly Dictionary<string, int> standN = new(), standUp = new();
    static float standWorst; static string standWho = "";

    public static void Sample(Game g, float t)
    {
        foreach (var f in g.Fighters)
        {
            if (f.Removed || !f.HasBones) continue;
            if (!tr.TryGetValue(f, out var k)) tr[f] = k = new Track();
            var la = f.Bones[Skin.LFoot].Translation; var ra = f.Bones[Skin.RFoot].Translation;
            if (!k.Has) { k.Pos = f.Pos; k.LA = la; k.RA = ra; k.Has = true; continue; }
            if (f.Pos.Y > 0.01f) { k.Pos = f.Pos; k.LA = la; k.RA = ra; continue; }
            float dt = 1 / 30f;
            float speed = U.Flat(f.Pos - k.Pos).Length() / dt;
            float lv = U.Flat(la - k.LA).Length() / dt, rv = U.Flat(ra - k.RA).Length() / dt;
            k.Pos = f.Pos; k.LA = la; k.RA = ra;
            string role0 = f is Player ? "Arjun" : f is Enemy e0 ? (e0.IsBoss ? "Vicky" : e0.Kind.ToString()) : "Master";
            if (Environment.GetEnvironmentVariable("LB_GAIT_WHO") == role0 && trace.Count < 4000)
                trace.Add($"   t={t:0.00} {f.State} v={speed:0.0} ankleL={la.Y:0.000} ankleR={ra.Y:0.000} footspeed L={lv:0.0} R={rv:0.0} {f.GaitMode} turn={f.TurnRate:0.0} | hipL {f.Pose.LHipP:0}/{f.Pose.LHipR:0} hipR {f.Pose.RHipP:0}/{f.Pose.RHipR:0} kneeL {f.Pose.LKnee:0} kneeR {f.Pose.RKnee:0} leanF {f.Pose.LeanF:0} leanS {f.Pose.LeanS:0} yaw {f.Pose.Yaw:0} sway {f.Pose.SwayP:0}/{f.Pose.SwayR:0} clip={(f.Pose.C != null)}");
            if (f.State is FState.Idle or FState.Block or FState.Spectate or FState.Watch or FState.Taunt && speed < 0.2f && f.Pos.Y <= 0.01f)
            {   // standing still: both feet belong on the floor
                k.Base = MathF.Min(k.Base, MathF.Min(la.Y, ra.Y));
                bool up = MathF.Abs(la.Y - ra.Y) > 0.04f;
                standN[role0] = standN.GetValueOrDefault(role0) + 1;
                if (up) { standUp[role0] = standUp.GetValueOrDefault(role0) + 1; if (MathF.Abs(la.Y - ra.Y) > standWorst) { standWorst = MathF.Abs(la.Y - ra.Y); standWho = $"{role0} {f.State} at {t:0.0}s"; } }
            }
            if (f.State is not (FState.Move or FState.Idle or FState.Block) || speed < 0.4f) continue;
            string role = f is Player ? "Arjun" : f is Enemy e ? (e.IsBoss ? "Vicky" : e.Kind.ToString()) : "Master";
            string key = $"{role,-8} {f.State,-6} {(speed > 2.5f ? "run " : "walk")}";
            if (!acc.TryGetValue(key, out var a)) acc[key] = a = new Acc();
            // a foot is down when its ankle is at this man's planted height (the lowest it has been)
            k.Base = MathF.Min(k.Base, MathF.Min(la.Y, ra.Y));
            bool lUp = la.Y - k.Base > 0.035f, rUp = ra.Y - k.Base > 0.035f;
            a.N++;
            if (lUp && rUp) a.BothUp++; else if (lUp) a.LUp++; else if (rUp) a.RUp++; else a.BothDown++;
            if ((!lUp && lv > 0.6f && rv < lv) || (!rUp && rv > 0.6f && lv < rv)) a.Slide++;
            a.RunL = lUp ? a.RunL + 1 : 0; a.RunR = rUp ? a.RunR + 1 : 0;
            if (a.RunL > a.LongestL) { a.LongestL = a.RunL; a.LongAt = $"L at {t:0.0}s"; }
            if (a.RunR > a.LongestR) { a.LongestR = a.RunR; a.LongAt = $"R at {t:0.0}s"; }
            if (Environment.GetEnvironmentVariable("LB_GAIT_WHO") == null && f is Player && trace.Count < 4000)
                trace.Add($"   t={t:0.00} {f.State} v={speed:0.0} base={k.Base:0.000} ankleL={la.Y:0.000} ankleR={ra.Y:0.000} footspeed L={lv:0.0} R={rv:0.0} {f.GaitMode} ph={f.GaitPhase:0.00} | hipL {f.Pose.LHipP:0} hipR {f.Pose.RHipP:0} kneeL {f.Pose.LKnee:0} kneeR {f.Pose.RKnee:0} leanF {f.Pose.LeanF:0} bob {f.Pose.Bob:0.00} sway {f.Pose.SwayP:0} clip={(f.Pose.C != null)}");
        }
    }

    public static void Dump(List<string> log)
    {
        log.Add("gait while travelling (frames at 30 fps): left foot up only / right foot up only / both down / both up (airborne), planted foot sliding, longest one foot stays up");
        foreach (var (k, a) in acc)
            log.Add($"  {k} n={a.N,4} L-up {100f * a.LUp / a.N,3:0}%  R-up {100f * a.RUp / a.N,3:0}%  both down {100f * a.BothDown / a.N,3:0}%  both up {100f * a.BothUp / a.N,3:0}%  sliding {100f * a.Slide / a.N,3:0}%  longest up L {a.LongestL / 30f:0.00}s R {a.LongestR / 30f:0.00}s ({a.LongAt})");
        log.Add("standing still, one foot more than 4 cm higher than the other: " + string.Join(", ", standN.Select(kv => $"{kv.Key} {100f * standUp.GetValueOrDefault(kv.Key) / kv.Value:0.0}% of {kv.Value}")) + $"; worst {standWorst * 100:0} cm ({standWho})");
        log.Add("Arjun's feet, frame by frame:"); log.AddRange(trace);
    }
}
