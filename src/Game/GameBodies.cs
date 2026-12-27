using System.Numerics;

namespace Viewwor;

/// <summary>
/// Bodies are masses: no two may occupy the same space, standing, falling, lying or getting up.
/// Each body is its mesh-fitted ellipsoids (head, neck, chest, belly, hips, arms, hands, thighs, shins, feet - see
/// Rig.BodyShapes), each ellipsoid filled with a row of spheres along its long axis. Where two bodies overlap they are
/// pushed apart horizontally along the contact normals. Who moves follows the masses and the friction holding them: a
/// body lying on the floor is held by friction along its whole length and moves least; one getting up a little more;
/// a standing man is moved by the rest. A fist or foot meeting a body in a blow only reaches the surface
/// (SolidLimbs), so blows still land.
/// </summary>
public partial class Game
{
    struct Ball { public Vector3 C; public float R; public int Bone; }
    static readonly Dictionary<Fighter, List<Ball>> balls = new();
    static readonly List<Rig.Shape> shapeTmp = new();
    static readonly List<(Vector3 c, float r, int bone)> tmpBalls = new();

    /// <summary>Deepest overlap between two bodies found in the last pass (metres) - for the tests.</summary>
    public static float WorstBodyOverlap, LastBodyOverlap;
    public static string WorstBodyPair = "";

    static List<Ball> BallsOf(Fighter f)
    {
        if (!balls.TryGetValue(f, out var list)) balls[f] = list = new List<Ball>();
        list.Clear();
        shapeTmp.Clear();
        Rig.BodyShapes(f.Bones, f.Scale, shapeTmp, false);
        foreach (var s in shapeTmp)
        {
            tmpBalls.Clear(); Rig.ToBalls(s, tmpBalls);
            foreach (var (c, r, bone) in tmpBalls) list.Add(new Ball { C = c, R = r, Bone = bone });
        }
        return list;
    }

    /// <summary>How easily a body is moved sideways: lying on the floor it is held along its whole length.</summary>
    static float Mobility(Fighter f) => f.State switch
    {
        // a body lying on the floor is held along its whole length: men standing over it are moved off it, the body
        // does not glide across the floor as they walk into it (0.08 let a body drift a metre in a crowded fight)
        FState.Down or FState.KO => 0.015f,
        FState.Fall => 0.3f,
        FState.GetUp => 0.5f,
        _ => f is MasterNpc ? 0.15f : 1f,
    } / MathF.Max(0.5f, f.Mass / 68f);

    /// <summary>For the measure: the body's balls, with the hands as the fists they are (the fitted shape is an open
    /// hand's: a fist touching a jaw read as six centimetres inside it).</summary>
    static List<Ball> MeasureBalls(Fighter f)
    {
        var l = BallsOf(f);
        for (int i = l.Count - 1; i >= 0; i--) if (l[i].Bone is Skin.LHand or Skin.RHand) l.RemoveAt(i);
        foreach (int h in new[] { Skin.LHand, Skin.RHand }) l.Add(new Ball { C = Vector3.Transform(new Vector3(0, -0.075f, 0), f.Bones[h]), R = 0.045f * f.Scale, Bone = h });
        return l;
    }

    /// <summary>Test: the deepest overlap between any two bodies as drawn now (after separation), and who.</summary>
    public (float depth, string who) MeasureBodyOverlap()
    {
        var list = Fighters.Where(f => !f.Removed && f.HasBones && f.State is not (FState.Grabbed or FState.Falling)).ToList();
        float worst = 0; string who = ""; ovSeen.Clear();
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
            {
                var a = list[i]; var b = list[j];
                if (U.FlatDist(a.Pos, b.Pos) > 2.2f * MathF.Max(a.Scale, b.Scale)) continue;
                var A = MeasureBalls(a).ToArray(); var B = MeasureBalls(b);
                foreach (var p in A) foreach (var q in B)
                {
                    float pen = p.R + q.R - (p.C - q.C).Length();
                    if (pen > worst) { worst = pen; who = $"{a.Name} {a.State} {Skin.BoneNames[p.Bone]} / {b.Name} {b.State} {Skin.BoneNames[q.Bone]}"; }
                    if (pen > 0.03f) { string k = Part(p.Bone) + "-" + Part(q.Bone); OverlapParts[k] = OverlapParts.GetValueOrDefault(k) + 1; }
                    if (OvPairs && pen > 0.06f) { string k = $"{(a.State == FState.Attack ? "Att" : Low(a) ? "Low" : "Std")}.{Skin.BoneNames[p.Bone].Split('.')[0]}|{(b.State == FState.Attack ? "Att" : Low(b) ? "Low" : "Std")}.{Skin.BoneNames[q.Bone].Split('.')[0]}"; if (ovSeen.Add((a, b, p.Bone, q.Bone))) PairCount[k] = PairCount.GetValueOrDefault(k) + 1; }
                }
            }
        if (OvPairs && worst > 0.06f)
        {
            foreach (var f in list) if (who.Contains(f.Name + " " + f.State) ) Console.WriteLine($"OVL t={FightTime:0.00} {worst * 100:0} {who} :: {f.Name} {f.State} atk={(f.State == FState.Attack && f.Atk != null ? f.Atk.Kind.ToString() : "-")} at={f.AtkT:0.00} st={f.StateT:0.00} pos={f.Pos.X:0.00},{f.Pos.Z:0.00} limp={f.Limp} over={(f.Over != null ? f.Over.Name : "-")} knee={f.Bones[Skin.LShin].Translation.Y:0.00}/{f.Bones[Skin.RShin].Translation.Y:0.00} hip={f.Bones[Skin.LThigh].Translation.Y:0.00} v={f.Vel.Length():0.0}");
        }
        return (worst, who);
    }

    /// <summary>How far under another man's skin an arm or leg is, measured with the shapes blows are aimed at and
    /// limbs are solved against (Rig.BodyShapes): the deepest limb point (fist, wrist, forearm, elbow, toe, ankle, shin,
    /// knee - each with the limb's own thickness) in any standing body within reach. (MeasureBodyOverlap's spheres are
    /// coarser: a fist resting on a cheek is 8 cm "inside" the sphere that stands for the head.)</summary>
    static readonly List<Rig.Shape> skinShapes = new();
    public (float depth, string who, bool striking) MeasureSkinDepth()
    {
        var list = Fighters.Where(f => !f.Removed && f.HasBones && f.State is not (FState.Grabbed or FState.Falling or FState.Down or FState.KO or FState.Fall or FState.GetUp)).ToList();
        float worst = 0; string who = ""; bool strike = false;
        foreach (var b in list)
        {
            skinShapes.Clear(); Rig.FightShapes(b.Bones, b.Scale, skinShapes);
            foreach (var a in list)
            {
                if (a == b || U.FlatDist(a.Pos, b.Pos) > 2.2f * MathF.Max(a.Scale, b.Scale)) continue;
                int sl = -1;
                if (a.State == FState.Attack && a.Atk != null && !a.Atk.UsesWeapon && Clips.Contact(a.Atk, out var st)) sl = st.Limb is Limb.LFist or Limb.LElbow ? 0 : st.Limb is Limb.RFist or Limb.RElbow ? 1 : st.Limb is Limb.LFoot or Limb.LKnee ? 2 : 3;
                for (int limb = 0; limb < 4; limb++)
                {
                    int mid = limb == 0 ? Skin.LFore : limb == 1 ? Skin.RFore : limb == 2 ? Skin.LShin : Skin.RShin, end = limb == 0 ? Skin.LHand : limb == 1 ? Skin.RHand : limb == 2 ? Skin.LFoot : Skin.RFoot;
                    var j = a.Bones[mid].Translation; var e = a.Bones[end].Translation;
                    var tip = Vector3.Transform(limb < 2 ? new Vector3(0, -0.085f, 0) : new Vector3(0, -0.05f, 0.075f), a.Bones[end]);
                    float r = (limb < 2 ? 0.04f : 0.05f) * a.Scale;
                    foreach (var (pt, name) in new[] { (tip, limb < 2 ? "fist" : "foot"), (e, limb < 2 ? "wrist" : "ankle"), ((j + e) * 0.5f, limb < 2 ? "forearm" : "shin"), (j, limb < 2 ? "elbow" : "knee") })
                        foreach (var sh in skinShapes)
                        {
                            float pen = Rig.Inside(sh, pt, r, out _);
                            if (pen > 0.03f) { string k = (limb == sl ? "striking " : "") + name + " in " + Part(sh.Bone); SkinParts[k] = SkinParts.GetValueOrDefault(k) + 1; }
                            if (pen > worst) { worst = pen; strike = limb == sl; who = $"{a.Name} {a.State}{(limb == sl ? " " + a.Atk.Kind : "")} {(limb % 2 == 0 ? "left" : "right")} {name} in {b.Name} {b.State} {Skin.BoneNames[sh.Bone]}"; }
                        }
                }
            }
        }
        return (worst, who, strike);
    }

    public static readonly Dictionary<string, int> OverlapParts = new(), PairCount = new();
    static readonly HashSet<(Fighter, Fighter, int, int)> ovSeen = new();
    static readonly bool OvPairs = Environment.GetEnvironmentVariable("LB_OVPAIRS") == "1";
    /// <summary>Which limb point was more than 3 cm under which part's skin, counted over the run (point-frames).</summary>
    public static readonly Dictionary<string, int> SkinParts = new();
    static string Part(int b) => b == Skin.LHand || b == Skin.RHand || b == Skin.LFore || b == Skin.RFore || b == Skin.LUp || b == Skin.RUp ? "arm"
        : b == Skin.LFoot || b == Skin.RFoot || b == Skin.LShin || b == Skin.RShin ? "lowerleg" : b == Skin.LThigh || b == Skin.RThigh ? "thigh" : "trunk/head";

    /// <summary>All the bodies' limbs against all the other bodies, on this frame's poses, twice round so each
    /// adjustment is seen by the others (independent of the order they are drawn in).</summary>
    void SolveContacts()
    {
        var list = Fighters.Where(f => !f.Removed && f.State is not FState.Falling).ToList();
        // (a man throwing a blow first: his limb has the right of way, and the others' arms then give way to where it is)
        // (...then the other men on their feet, then the men on the floor, who give way to everyone)
        if (Phys.On && Phys.LimbGuard) list = list.OrderBy(f => f.State == FState.Attack ? 0 : Low(f) ? 2 : 1).ToList();
        foreach (var f in list) f.RefreshBones();
        Rig.EvalBudget = Rig.SolverOld ? int.MaxValue : Rig.EvalBudgetPerFrame;      // skeleton checks for the whole crowd this frame (~1.5 ms on a slow machine)
        // the second pass is for bodies whose neighbours moved their limbs in the first: a man with nobody within
        // reach has only walls and crates to clear, which the first pass already did
        var crowded = new bool[list.Count];
        for (int i = 0; i < list.Count; i++)
            for (int j = 0; j < list.Count; j++)
                if (i != j && U.FlatDist(list[i].Pos, list[j].Pos) < 2.2f * MathF.Max(list[i].Scale, list[j].Scale)) { crowded[i] = true; break; }
        for (int pass = 0; pass < 2; pass++)
            for (int fi = 0; fi < list.Count; fi++)
            {
                if (pass == 1 && !crowded[fi]) continue;
                var f = list[fi];
                Rig.Obstacles.Clear();
                Fighter.GuardOwners.Clear();
                for (int oi = 0; oi < list.Count; oi++)
                {
                    var o = list[oi];
                    if (oi == fi) continue;
                    if (U.FlatDist(o.Pos, f.Pos) < 2.2f * MathF.Max(o.Scale, f.Scale))
                    {
                        // a standing man is kept off a man on the floor by where he may stand and put his feet (GameReal):
                        // his legs are not also swung up out of him by the limb solver - only a stomp's leg is its business
                        // (the limb controller leads a free leg round him like round anything: it has a memory, and does)
                        if (Phys.On && !Phys.LimbGuard && o.State is FState.Down or FState.KO && !Low(f) && !(f.State == FState.Attack && f.Atk != null && f.Atk.OnlyDowned)) continue;
                        Fighter.GuardOwners.Add((Rig.Obstacles.Count, o));
                        Rig.FightShapes(o.Bones, o.Scale, Rig.Obstacles);
                    }
                }
                f.SolveLimbs();
            }
        Rig.Obstacles.Clear();
        Rig.EvalBudget = int.MaxValue;
    }

    static bool IsArm(int bone) => bone is Skin.LUp or Skin.LFore or Skin.LHand or Skin.RUp or Skin.RFore or Skin.RHand;
    static bool Low(Fighter f) => f.State is FState.Down or FState.KO or FState.Fall or FState.GetUp;

    void SeparateBodies()
    {
        var list = Fighters.Where(f => !f.Removed && f.HasBones && f.State is not (FState.Grabbed or FState.Falling)).ToList();
        LastBodyOverlap = 0;
        for (int pass = 0; pass < 6; pass++)
        {
            bool any = false;
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    var a = list[i]; var b = list[j];
                    if (U.FlatDist(a.Pos, b.Pos) > 2.2f * MathF.Max(a.Scale, b.Scale)) continue;
                    Vector3 dir = Vector3.Zero; float deepest = 0;
                    bool la = a.State is FState.Down or FState.KO, lb = b.State is FState.Down or FState.KO;
                    if (Phys.On && (la && !Low(b) || lb && !Low(a)))
                    {   // a standing man and a man on the floor: his legs and feet stay out of him, in plan (the push that
                        // clears a sphere overlap sideways does not clear a foot standing on a chest)
                        var u = la ? b : a; var d = la ? a : b;
                        deepest = StandingInFloorBody(u, d, out var n);
                        if (deepest <= 0.005f) continue;
                        any = true;
                        if (pass == 0) { LastBodyOverlap = MathF.Max(LastBodyOverlap, deepest); HitFloorBody(u, d, n); }
                        var pu = n * (deepest + 0.005f);
                        float mu = Mobility(u), md = Mobility(d), su = mu + md;
                        // (never off the man and into a crate or a wall: between the two he stays where he is)
                        if (InSolid(u.Pos + pu * (mu / su), 0.28f * u.Scale)) continue;
                        u.Pos += pu * (mu / su); d.Pos -= pu * (md / su);
                        u.ShiftBones(pu * (mu / su)); d.ShiftBones(-pu * (md / su));
                        continue;
                    }
                    var A = BallsOf(a); var B = BallsOf(b);
                    // (a fist or foot on its way to him, or on him, is a blow - its momentum is his - not a body to
                    // be pushed back from: pushing the pair apart by it moved the target out of the blow's reach)
                    int[] sa = Phys.On ? a.StrikingAt(b) : null, sb = Phys.On ? b.StrikingAt(a) : null;
                    foreach (var p in A)
                        foreach (var q in B)
                        {
                            if (sa != null && Array.IndexOf(sa, p.Bone) >= 0 || sb != null && Array.IndexOf(sb, q.Bone) >= 0) continue;
                            // (an arm does not move a body: two guards touching pushed the men 5 cm sideways each in a
                            // few steps - enough to carry a hook past its target - and the feet slid with every push.
                            // An arm in another body gives way itself: that is the limb solver's work.)
                            if (Phys.On && !Phys.ArmsShove && (IsArm(p.Bone) || IsArm(q.Bone))) continue;
                            var d = p.C - q.C; float l = d.Length(), pen = p.R + q.R - l;
                            if (pen <= 0) continue;
                            var h = new Vector3(d.X, 0, d.Z);
                            if (h.LengthSquared() < 1e-6f) h = U.Flat(a.Pos - b.Pos);
                            if (h.LengthSquared() < 1e-6f) h = Vector3.UnitX;
                            dir += Vector3.Normalize(h) * pen;
                            deepest = MathF.Max(deepest, pen);
                        }
                    if (deepest <= 0.005f) continue;
                    any = true;
                    if (pass == 0)
                    {
                        LastBodyOverlap = MathF.Max(LastBodyOverlap, deepest);
                        if (deepest > WorstBodyOverlap) { WorstBodyOverlap = deepest; WorstBodyPair = $"{a.Name} ({a.State}) / {b.Name} ({b.State})"; }
                    }
                    if (dir.LengthSquared() < 1e-8f) dir = U.Flat(a.Pos - b.Pos);
                    dir = Vector3.Normalize(dir);
                    // the horizontal distance that removes the deepest overlap along this direction
                    var push = dir * (deepest + 0.005f);
                    float ma = Mobility(a), mb = Mobility(b), s = ma + mb;
                    a.Pos += push * (ma / s); b.Pos -= push * (mb / s);
                    // the bones move with them (until they are drawn again)
                    a.ShiftBones(push * (ma / s)); b.ShiftBones(-push * (mb / s));
                }
            if (!any) break;   // every pair apart: a crowd of three or four pushing on each other settles in a few rounds
        }
    }
}
