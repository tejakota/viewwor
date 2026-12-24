using System.Numerics;

namespace Viewwor;

/// <summary>Parts of one body passing through each other in a pose, measured on the real skinned mesh (clothes and
/// all): every vertex wholly of an arm that lies under the surface of the trunk, the head or the other arm (behind
/// the nearest surface vertex's normal, within 4.5 cm of it). Soft tissue and cloth give where an arm presses on the
/// body: against the clothed trunk or the other (sleeved) arm two layers of cloth (the kit's top stands 6.5 mm off
/// the skin) and the flesh under them squash, so 2 cm is allowed there; against the bare head, 1 cm. Past that is a
/// limb through a mass. The trunk and head do not move when
/// only the arms change, so their surfaces are hashed once.</summary>
public sealed class PenCheck
{
    public const float Allow = 0.010f, AllowClothed = 0.020f;
    const float Cell = 0.03f;
    readonly Skin sk; readonly Look lk;
    readonly Matrix4x4[] bb = new Matrix4x4[Skin.BoneCount];
    readonly List<int> armPure = new(), armSurf = new();   // vertex indices
    readonly int[] grp, dom;                                     // group of each listed vertex: 2 = L arm, 3 = R arm
    readonly Dictionary<(int, int, int, int), List<int>> fixedGrid = new();
    readonly Vector3[] fixP, fixN;
    public static int Group(int bone) => bone is Skin.Chest or Skin.Abd or Skin.Pelvis or Skin.Neck ? 0 : bone == Skin.Head ? 1
        : bone is Skin.LUp or Skin.LFore || (bone >= Skin.LHand && bone < Skin.RHand) ? 2
        : bone is Skin.RUp or Skin.RFore || (bone >= Skin.RHand && bone < Skin.LFoot) ? 3
        : bone is Skin.LThigh or Skin.LShin or Skin.LFoot ? 4 : 5;
    static (int, int, int) C(Vector3 v) => ((int)MathF.Floor(v.X / Cell), (int)MathF.Floor(v.Y / Cell), (int)MathF.Floor(v.Z / Cell));

    public PenCheck(Look look, Pose basePose)
    {
        lk = look; sk = Skin.Get(look);
        var bp = basePose; bp.Upright = 1;
        Rig.Measure(bp, lk, bb);
        var (P, N, B, W) = sk.SkinnedAll(bb);
        fixP = P; fixN = N;
        grp = new int[P.Length]; dom = new int[P.Length];
        for (int i = 0; i < P.Length; i++)
        {
            var gw = new float[6];
            for (int k = 0; k < 4; k++) if (W[i * 4 + k] > 0) gw[Group(B[i * 4 + k])] += W[i * 4 + k];
            int g = Array.IndexOf(gw, gw.Max()); grp[i] = g;
            float dw = 0; for (int k = 0; k < 4; k++) if (W[i * 4 + k] > dw) { dw = W[i * 4 + k]; dom[i] = B[i * 4 + k]; }
            if ((g == 0 || g == 1) && gw[g] >= 0.5f)
            {
                var c = C(P[i]); var key = (g, c.Item1, c.Item2, c.Item3);
                if (!fixedGrid.TryGetValue(key, out var l)) fixedGrid[key] = l = new List<int>(); l.Add(i);
            }
            if ((g == 2 || g == 3) && gw[g] >= 0.5f) { armSurf.Add(i); if (gw[g] >= 0.98f) armPure.Add(i); }
        }
    }

    /// <summary>Total depth past the allowance (m, summed over vertices), the deepest (m) and where.</summary>
    public (float sum, float worst, string where) Eval(in Pose p0, bool withTrunk = true)
    {
        var p = p0; p.Upright = 1;
        Rig.Measure(p, lk, bb);
        var ap = new Dictionary<int, (Vector3 p, Vector3 n)>(armSurf.Count);
        var grid = new Dictionary<(int, int, int, int), List<int>>();
        foreach (int i in armSurf)
        {
            var pn = sk.DeformedPN(i, bb); ap[i] = pn;
            var c = C(pn.p); var key = (grp[i], c.Item1, c.Item2, c.Item3);
            if (!grid.TryGetValue(key, out var l)) grid[key] = l = new List<int>(); l.Add(i);
        }
        float sum = 0, worst = 0; string where = "";
        foreach (int i in armPure)
        {
            var (pi, _) = ap[i]; int g = grp[i]; var c = C(pi);
            foreach (int gb in new[] { 0, 1, g == 2 ? 3 : 2 })
            {
                if (gb <= 1 && !withTrunk) continue;
                float bd = 9; Vector3 sp = default, sn = default;
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                {
                    var key = (gb, c.Item1 + dx, c.Item2 + dy, c.Item3 + dz);
                    if (gb <= 1) { if (fixedGrid.TryGetValue(key, out var l)) foreach (int j in l) { float d = (fixP[j] - pi).LengthSquared(); if (d < bd) { bd = d; sp = fixP[j]; sn = fixN[j]; } } }
                    else if (grid.TryGetValue(key, out var l2)) foreach (int j in l2) { var q = ap[j]; float d = (q.p - pi).LengthSquared(); if (d < bd) { bd = d; sp = q.p; sn = q.n; } }
                }
                if (bd > 0.045f * 0.045f) continue;
                float depth = -Vector3.Dot(pi - sp, sn);
                float allow = gb == 1 ? Allow : AllowClothed;
                if (depth > allow)
                {
                    sum += depth - allow;
                    if (depth > worst) { worst = depth; where = $"{Skin.BoneNames[dom[i]]} ({pi.X:0.00},{pi.Y:0.00},{pi.Z:0.00}) into {(gb == 0 ? "trunk" : gb == 1 ? "head" : gb == 2 ? "L arm" : "R arm")}"; }
                }
            }
        }
        return (sum, worst, where);
    }
}
