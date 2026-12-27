using System.Numerics;

namespace Viewwor;

// Arms and legs against the world. Where the end of a limb is drawn follows from where it was drawn a step ago: it
// goes from there toward where the movement wants it, no faster than a limb moves, and what is in the way - another
// man's body, a crate, a wall, the floor under a man who is down - stops it or turns it aside. The wrist, forearm
// and elbow (ankle, shin and knee) are kept out the same way, and the limb is then solved as the skeleton will
// draw it (hinges inside their range), so what is checked is what is seen.
//
// Before this the limbs were cleared by a search over joint angles (Rig.SolveLimbs) that had no memory: a hand that
// passed the middle of a body came out on its far side in the next frame, an arm let go by a blow was back in its
// animation in one frame - single steps of 30 to 600 m/s - and an arm that could not be cleared by turning it at the
// shoulder stayed inside the other man (5 % of frames).
//
// Who gives way: bodies are taken in order - men throwing a blow, then the others on their feet, then men on the
// floor; each is led clear of the bodies as they then stand. A blow's limb is stopped by whatever any part of it
// meets - a trunk, a head, an arm held in its way - and that is where the blow lands.
public abstract partial class Fighter
{
    static readonly Matrix4x4[] guardBones = new Matrix4x4[Skin.BoneCount];
    readonly Vector3[] guardLast = new Vector3[4], guardWant = new Vector3[4], guardMid = new Vector3[4];
    readonly bool[] guardMidHas = new bool[4];
    readonly Vector3[] startLast = new Vector3[4], startMid = new Vector3[4]; readonly bool[] startHas = new bool[4], startMidHas = new bool[4]; int guardPass;
    static readonly bool GuardTwice = Environment.GetEnvironmentVariable("LB_GUARDONCE") != "1";
    readonly bool[] guardHas = new bool[4], guardMoved = new bool[4];
    float guardT = -9;

    /// <summary>Whose shapes Rig.Obstacles holds, from which index on.</summary>
    public static readonly List<(int from, Fighter f)> GuardOwners = new();
    /// <summary>The man this one's striking limb was last stopped by, and when.</summary>
    public Fighter Touched; public float TouchedT = -9;

    /// <summary>How far the striking limb, as drawn, was behind the blow's movement after the last step because it was
    /// at a limb's speed (m), how far the movement took its end in that step at the blow's full pace (m), and when.
    /// The blow's clock waits for the limb (AttackStep).</summary>
    public float StrikeLag, StrikeAnim, StrikeLagT = -9;
    public bool StrikeFoot;

    /// <summary>True while this leg is being held away from where the movement alone has it.</summary>
    public bool LegGuarded(int s) => guardMoved[2 + s] && guardT > Time - 0.05f;
    /// <summary>How far (world) the end of this leg is drawn from where the movement alone has it.</summary>
    public Vector3 LegHeldOff(int s) => LegGuarded(s) ? guardLast[2 + s] - guardWant[2 + s] : Vector3.Zero;

    static readonly List<Rig.Shape> near = new();
    static readonly List<int> nearIdx = new(); static int lastIdx, whyIdx;
    static readonly Vector3[] shaftM = new Vector3[12];
    static bool floorOn; static float floorY;
    static int lastBone, whyBone, whyK;

    static readonly string LimbTrace = Environment.GetEnvironmentVariable("LB_LIMBTRACE");
    static readonly bool LimbAll = Environment.GetEnvironmentVariable("LB_LIMBALL") == "1";
    static readonly float LimbT0 = float.TryParse(Environment.GetEnvironmentVariable("LB_LIMBT0"), out var t0) ? t0 : 0, LimbT1 = float.TryParse(Environment.GetEnvironmentVariable("LB_LIMBT1"), out var t1) ? t1 : 1e9f;
    /// <summary>Test: the largest difference between where the controller solved a limb's end and where the skeleton
    /// then had it (m), over the run.</summary>
    public static float GuardWorstError;

    /// <summary>Deepest that a ball at p is inside a body near this limb, a solid box, or the floor, and the way out.
    /// </summary>
    static float Deepest(Vector3 p, float r, out Vector3 n)
    {
        float deep = 0; n = default;
        for (int i = 0; i < near.Count; i++)
        {
            var sh = near[i];
            float pen = Rig.Inside(sh, p, r, out var o);
            if (pen > deep) { deep = pen; n = o; lastBone = sh.Bone; lastIdx = i < nearIdx.Count ? nearIdx[i] : -1; }
        }
        foreach (var (mn, mx) in Rig.Boxes)
        {
            if (p.X < mn.X - r || p.X > mx.X + r || p.Y < mn.Y - r || p.Y > mx.Y + r || p.Z < mn.Z - r || p.Z > mx.Z + r) continue;
            // the nearest face (a limb is thin against a crate or a wall: out through the face it is least far behind)
            float best = float.MaxValue; Vector3 bn = default;
            void Face(float d, Vector3 dir) { if (d < best) { best = d; bn = dir; } }
            Face(p.X - (mn.X - r), -Vector3.UnitX); Face(mx.X + r - p.X, Vector3.UnitX);
            Face(mx.Y + r - p.Y, Vector3.UnitY);
            Face(p.Z - (mn.Z - r), -Vector3.UnitZ); Face(mx.Z + r - p.Z, Vector3.UnitZ);
            if (best > deep && best < 0.6f) { deep = best; n = bn; lastBone = -1; }
        }
        if (floorOn && p.Y - floorY < 0.015f && 0.015f - (p.Y - floorY) > deep) { deep = 0.015f - (p.Y - floorY); n = Vector3.UnitY; lastBone = -1; }
        return deep;
    }

    /// <summary>Keeps this body's limbs out of the bodies in Rig.Obstacles and the boxes in Rig.Boxes, and their speed
    /// within a limb's (kept in the pose as limb rotations). Called once a step, after every pose of the step is
    /// solved: hands always, a kicking or freely swinging leg, and every limb of a man who is down.</summary>
    static Quaternion MidTurn(Vector3 a, Vector3 b)
    {
        var ax = Vector3.Cross(a, b); float sn = ax.Length(), cs = Vector3.Dot(a, b);
        return sn < 1e-6f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(ax / sn, MathF.Atan2(sn, cs));
    }
    public void GuardLimbs()
    {
        float dt = Game.I.StepDt;
        if (Limp) return;                                             // (a limp body's limbs are its own weight's)
        // a second call in the same step is for the bodies whose neighbours moved after they were solved: the limbs
        // are solved again against where everyone now is, from where they are - still held to a limb's speed from
        // where the step began
        bool again = guardT >= Time;
        if (again && (guardPass >= 2 || !GuardTwice)) return;
        guardPass = again ? guardPass + 1 : 1;
        bool low = State is FState.Fall or FState.Down or FState.KO;
        bool standing = !low && Pose.Upright > 0.5f && State is not (FState.GetUp or FState.Falling or FState.Grabbed);
        bool fresh = again || guardT > Time - 0.06f - dt;
        if (!again) for (int i = 0; i < 4; i++) { startLast[i] = guardLast[i]; startHas[i] = guardHas[i] && fresh; startMid[i] = guardMid[i]; startMidHas[i] = guardMidHas[i] && fresh; }
        var p = Pose; float go0 = Rig.GroundOffset(p, Look); p.Bob += go0;
        Rig.Measure(p, Look, guardBones);
        var toWorld = Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateRotationY(Facing) * Matrix4x4.CreateTranslation(Pos);
        Matrix4x4.Invert(toWorld, out var toBody);
        int strike = -1; bool midStrike = false;
        if (State == FState.Attack && Atk != null && !Atk.UsesWeapon && Clips.Contact(Atk, out var st))
        {
            midStrike = st.Limb is Limb.LElbow or Limb.RElbow or Limb.LKnee or Limb.RKnee;
            strike = st.Limb is Limb.LFist or Limb.LElbow ? 0 : st.Limb is Limb.RFist or Limb.RElbow ? 1 : st.Limb is Limb.LFoot or Limb.LKnee ? 2 : st.Limb is Limb.RFoot or Limb.RKnee ? 3 : -1;
        }
        else if (State == FState.Attack && Atk != null && Atk.UsesWeapon && Held != null) strike = 1;      // a swung stick: the arm that swings it
        bool changed = false;
        var ik = Pose.IK;
        const float tol = 0.006f;
        floorOn = low; floorY = Pos.Y;
        for (int limb = 0; limb < 4; limb++)
        {
            bool arm = limb < 2; int s = limb & 1;
            if (again && !arm) continue;          // (the legs keep the first answer: solved twice, a leg between two men is sent back and forth)
            int up = arm ? (s == 0 ? Skin.LUp : Skin.RUp) : (s == 0 ? Skin.LThigh : Skin.RThigh);
            int mid = arm ? (s == 0 ? Skin.LFore : Skin.RFore) : (s == 0 ? Skin.LShin : Skin.RShin);
            int end = arm ? (s == 0 ? Skin.LHand : Skin.RHand) : (s == 0 ? Skin.LFoot : Skin.RFoot);
            var off = arm ? new Vector3(0, -0.085f, 0) : new Vector3(0, -0.05f, 0.075f);   // the middle of the fist / the ball of the foot
            float r = (arm ? 0.05f : 0.06f) * Scale;
            float rTip = limb == strike ? (arm ? 0.045f : 0.05f) * Scale : r;
            var qu0 = Rot(guardBones[up]); var qm0 = Rot(guardBones[mid]);
            var S = guardBones[up].Translation;
            var axU = Vector3.Transform(guardBones[mid].Translation - S, Quaternion.Inverse(qu0));
            var axM = Vector3.Transform(guardBones[end].Translation - guardBones[mid].Translation, Quaternion.Inverse(qm0));
            var tipB = Vector3.Transform(off, guardBones[end]);
            var tipM = Vector3.Transform(tipB - guardBones[mid].Translation, Quaternion.Inverse(qm0));
            var X = Vector3.Transform(tipB, toWorld);
            var wantAnim = X;
            // (a foot that stands or steps is the feet's own - FootPlant: only a kicking leg, or one the movement is
            // swinging freely, is led here)
            bool mine = dt > 0 && (low || standing && (arm || plants[s].Mode == FootMode.Free && (plants[s].W < 0.02f || limb == strike) || (ReachLegs & (1 << s)) != 0));
            // what the hand holds goes with it: the stick's length is kept out of things like the arm
            int nShaft = 0; float rShaft = 0;
            if (mine && arm && s == 1 && Held != null && Rig.ShaftOf(Held.Kind) is { } shf)
            {
                var gr = Rig.GripFor(Held.Def.Handle);
                var G = Matrix4x4.CreateRotationY(gr.Yaw * MathF.PI / 180) * Matrix4x4.CreateRotationX(gr.Tilt * MathF.PI / 180)
                      * Matrix4x4.CreateTranslation(gr.Axis.X, gr.Axis.Y, gr.Axis.Z) * guardBones[Skin.RHand];
                float len = shf.z1 - shf.z0;
                nShaft = Math.Clamp((int)MathF.Ceiling(len / 0.15f) + 1, 2, shaftM.Length);
                for (int i = 0; i < nShaft; i++)
                    shaftM[i] = Vector3.Transform(Vector3.Transform(new Vector3(0, 0, shf.z0 + len * i / (nShaft - 1)), G) - guardBones[mid].Translation, Quaternion.Inverse(qm0));
                rShaft = MathF.Max(shf.r, 0.012f) * Scale;
            }
            if (!again) guardMoved[limb] = false;
            Quaternion curUp = qu0, curMid = qm0; float midLag = 0;
            bool capped = false, blocked = false; int touchIdx = -1;
            if (mine)
            {
                // the bodies within this limb's reach
                near.Clear(); nearIdx.Clear();
                var Sw = Vector3.Transform(S, toWorld);
                float reach = (axU.Length() + axM.Length() + (tipB - guardBones[end].Translation).Length()) * Scale + r + 0.25f;
                for (int i = 0; i < Rig.Obstacles.Count; i++)
                {
                    var sh = Rig.Obstacles[i];
                    float big = MathF.Max(sh.Semi.X, MathF.Max(sh.Semi.Y, sh.Semi.Z));
                    if ((sh.C - Sw).LengthSquared() > (reach + big) * (reach + big)) continue;
                    near.Add(sh); nearIdx.Add(i);
                }
                Quaternion qUp = qu0, qMid = qm0; Vector3 nOut = default, tipAt = X; whyBone = -2; whyK = -1;
                var qFootL = Quaternion.Normalize(Quaternion.Inverse(qm0) * Rot(guardBones[end]));
                // the limb solved for where its end should be: how deep any part of it is in something, and the way out
                float Try(Vector3 tipW)
                {
                    (qUp, qMid) = SolveReach(guardBones, up, mid, end, off, Vector3.Transform(tipW, toBody));
                    var j = S + Vector3.Transform(axU, qUp); var e = j + Vector3.Transform(axM, qMid); var tp = j + Vector3.Transform(tipM, qMid);
                    tipAt = Vector3.Transform(tp, toWorld);
                    float deep = 0; nOut = default;
                    if (!arm)
                    {   // (the toes go ahead of the ball of the foot)
                        float pen = Deepest(Vector3.Transform(e + Vector3.Transform(SolePts[2] + new Vector3(0, 0.03f, -0.01f), Quaternion.Normalize(qMid * qFootL)), toWorld), 0.03f * Scale, out var o);
                        if (pen > deep) { deep = pen; nOut = o; whyBone = lastBone; whyIdx = lastIdx; whyK = 9; }
                    }
                    for (int k = 0; k < 5; k++)
                    {
                        // (the end of the limb meets whatever is there; what is behind it is given 6 mm more)
                        var pt = k == 0 ? tp : k == 1 ? e : k == 2 ? (j + e) * 0.5f : k == 3 ? j : (S + j) * 0.5f;
                        float pen = Deepest(Vector3.Transform(pt, toWorld), k == 0 ? rTip : r, out var o) - (k == 0 ? 0 : 0.006f);
                        if (pen > deep) { deep = pen; nOut = o; whyBone = lastBone; whyIdx = lastIdx; whyK = k; }
                    }
                    if (nShaft > 0)
                    {   // (the stick against bodies, crates and the floor)
                        bool fo = floorOn; floorOn = true;
                        for (int i = 0; i < nShaft; i++)
                        {
                            float pen = Deepest(Vector3.Transform(j + Vector3.Transform(shaftM[i], qMid), toWorld), rShaft, out var o) - 0.006f;
                            if (pen > deep) { deep = pen; nOut = o; whyBone = lastBone; whyIdx = lastIdx; whyK = 5 + i; }
                        }
                        floorOn = fo;
                    }
                    return deep;
                }
                var want = X;
                bool led = false;
                float max = (limb == strike ? (arm ? EngineLog.FistMax : EngineLog.FootMax) * 0.93f : arm ? Phys.HandMax : Phys.FootMax) * Scale * dt;
                bool has = startHas[limb];
                var prev = startLast[limb];
                if (has)
                {
                    var d = want - prev; float l = d.Length();
                    if (l > max) { want = prev + d * (max / l); led = true; capped = true; }
                }
                if (Try(want) > tol)
                {
                    led = true; blocked = true; touchIdx = whyBone >= 0 ? whyIdx : -1;
                    if (has && Try(prev) <= tol + 0.004f)
                    {   // it was clear where it stood: it goes as far as it can, then along what stopped it
                        Vector3 a = prev, b = want, nHit; Try(b); nHit = nOut;
                        for (int pass = 0; pass < 2; pass++)
                        {
                            float lo = 0, hi = 1;
                            for (int it = 0; it < 7; it++) { float m = (lo + hi) * 0.5f; if (Try(a + (b - a) * m) <= tol) lo = m; else { hi = m; nHit = nOut; } }
                            var stop = a + (b - a) * lo;
                            want = stop;
                            if (pass == 1) break;
                            var rest = b - stop; float into = Vector3.Dot(rest, nHit);
                            if (into < 0) rest -= nHit * into;
                            if (rest.Length() < 0.003f * Scale) break;
                            a = stop; b = stop + rest;
                            if (Try(b) <= tol) { want = b; break; }
                        }
                    }
                    else
                    {   // something has come onto it (or it is new here): out the shortest way, 4 cm at a time
                        for (int it = 0; it < 6; it++)
                        {
                            float deep = Try(want);
                            if (deep <= tol) break;
                            want += nOut * MathF.Min(deep * 1.2f, 0.04f * Scale);
                        }
                        if (has)
                        {   // (pushed by what came onto it, it goes as fast as that can have come: no faster than the
                            // fastest limb; the rest of the way in the next step)
                            float push = limb == strike ? max : MathF.Max(max, EngineLog.FootMax * 0.93f * Scale * dt);
                            var d = want - prev; float l = d.Length();
                            if (l > push) want = prev + d * (push / l);
                        }
                    }
                }
                if (!arm && !low && Phys.NoSlip && has)
                {   // a foot that travels does so clear of the floor, and comes down where it stops (see FootPlant)
                    Try(want);
                    var jB = S + Vector3.Transform(axU, qUp); var eB = jB + Vector3.Transform(axM, qMid);
                    var qFootB = Quaternion.Normalize(qMid * Quaternion.Normalize(Quaternion.Inverse(qm0) * Rot(guardBones[end])));
                    float ly = float.MaxValue;
                    for (int i = 0; i < 3; i++) ly = MathF.Min(ly, (eB + Vector3.Transform(SolePts[i], qFootB)).Y);
                    if (ly < 0.0065f && U.Flat(tipAt - prev).Length() > 0.25f * dt) { want.Y += (0.012f - ly) * Scale; led = true; }
                }
                int wb = whyBone, wk = whyK;
                if (led)
                {
                    Try(want); whyBone = wb; whyK = wk;
                    var qPar = Rot(guardBones[arm ? Skin.Chest : Skin.Pelvis]);
                    var lUp = Quaternion.Normalize(Quaternion.Inverse(qPar) * qUp);
                    var lMid = Quaternion.Normalize(Quaternion.Inverse(qUp) * qMid);
                    ik ??= new LegIK();
                    if (arm) { if (s == 0) { ik.LUp = lUp; ik.LFore = lMid; ik.LAW = 1; } else { ik.RUp = lUp; ik.RFore = lMid; ik.RAW = 1; } }
                    else
                    {
                        var lFoot = Quaternion.Normalize(Quaternion.Inverse(qm0) * Rot(guardBones[end]));
                        if (s == 0) { ik.LThigh = lUp; ik.LShin = lMid; ik.LFoot = lFoot; ik.LW = 1; } else { ik.RThigh = lUp; ik.RShin = lMid; ik.RFoot = lFoot; ik.RW = 1; }
                    }
                    changed = true; guardMoved[limb] = true;
                    X = tipAt; curUp = qUp; curMid = qMid;
                }
            }
            if (dt > 0 && !low)
            {   // an elbow or a knee is the middle of the limb: with only the limb's end held to a limb's speed the
                // joint that does the striking was free to be thrown faster than any arm or leg moves. It is held
                // the same way - the upper bone is turned back so the joint goes no further in a step than it can
                // (the surface that strikes: just behind the point of the elbow, the front of the knee)
                var offM = arm ? new Vector3(0, 0, -0.035f) : new Vector3(0, 0, 0.045f);
                var Jb = S + Vector3.Transform(axU, curUp) + Vector3.Transform(offM, curMid); var J = Vector3.Transform(Jb, toWorld);
                if (limb == strike && midStrike && startMidHas[limb])
                {
                    float maxJ = EngineLog.FistMax * 0.93f * Scale * dt; var dJ = J - startMid[limb]; float lJ = dJ.Length();
                    if (lJ > maxJ)
                    {
                        var Jc = Vector3.Transform(startMid[limb] + dJ * (maxJ / lJ), toBody);
                        var turn = MidTurn(Vector3.Normalize(Jb - S), Vector3.Normalize(Jc - S));
                        var nUp = Quaternion.Normalize(turn * curUp); var nMid = Quaternion.Normalize(turn * curMid);
                        var qPar = Rot(guardBones[arm ? Skin.Chest : Skin.Pelvis]);
                        var lUp = Quaternion.Normalize(Quaternion.Inverse(qPar) * nUp);
                        var lMid = Quaternion.Normalize(Quaternion.Inverse(nUp) * nMid);
                        ik ??= new LegIK();
                        if (arm) { if (s == 0) { ik.LUp = lUp; ik.LFore = lMid; ik.LAW = 1; } else { ik.RUp = lUp; ik.RFore = lMid; ik.RAW = 1; } }
                        else
                        {
                            var lFoot = Quaternion.Normalize(Quaternion.Inverse(qm0) * Rot(guardBones[end]));
                            if (s == 0) { ik.LThigh = lUp; ik.LShin = lMid; ik.LFoot = lFoot; ik.LW = 1; } else { ik.RThigh = lUp; ik.RShin = lMid; ik.RFoot = lFoot; ik.RW = 1; }
                        }
                        var jb = S + Vector3.Transform(axU, nUp);
                        var Jn = Vector3.Transform(jb + Vector3.Transform(offM, nMid), toWorld);
                        midLag = (J - Jn).Length(); J = Jn; capped = true;
                        X = Vector3.Transform(jb + Vector3.Transform(tipM, nMid), toWorld);
                        changed = true; guardMoved[limb] = true;
                    }
                }
                guardMid[limb] = J; guardMidHas[limb] = true;
            }
            else guardMidHas[limb] = false;
            if (limb == strike && blocked && touchIdx >= 0)
                foreach (var (from, o) in GuardOwners) if (from <= touchIdx) { Touched = o; TouchedT = Time; }
            if (limb == strike && !again)
            {   // (stopped on something is contact - the blow's clock runs on; only a limb at its speed is waited for)
                StrikeLag = mine && capped && !blocked ? (wantAnim - X).Length() : 0;
                if (midLag > StrikeLag && !blocked) StrikeLag = midLag;
                StrikeAnim = guardHas[limb] && fresh ? (wantAnim - guardWant[limb]).Length() / MathF.Max(AtkPace, 0.1f) : 0;
                StrikeLagT = Time; StrikeFoot = !arm;
            }
            if (LimbTrace != null && Name.Contains(LimbTrace) && Time >= LimbT0 && Time <= LimbT1 && (limb == strike || LimbAll))
                Console.WriteLine($"LIMB t={Time:0.000} {State} {(Atk != null ? Atk.Kind.ToString() : "-")} at={AtkT:0.000} pace={AtkPace:0.00} limb={limb} mine={(mine ? 1 : 0)} led={(guardMoved[limb] ? 1 : 0)} anim={(guardHas[limb] ? (wantAnim - guardLast[limb]).Length() / MathF.Max(dt, 1e-5f) : 0):0.0} drawn={(guardHas[limb] ? (X - guardLast[limb]).Length() / MathF.Max(dt, 1e-5f) : 0):0.0} lag={(X - wantAnim).Length() * 100:0.0}cm y={X.Y:0.00} foot={(arm ? "-" : plants[s].Mode + "/" + plants[s].W.ToString("0.00"))} vb={new Vector2(Vel.X + Knock.X, Vel.Z + Knock.Z).Length():0.0} dt={dt * 1000:0.0} why={(guardMoved[limb] ? (capped ? "speed " : "") + (blocked ? whyK + ":" + (whyBone >= 0 ? Skin.BoneNames[whyBone] : "box/floor") : "") : "")}");
            guardLast[limb] = X; if (!again) guardWant[limb] = wantAnim; guardHas[limb] = true;
        }
        guardT = Time;
        near.Clear(); floorOn = false;
        if (changed)
        {
            Pose.IK = ik;
            if (standing)
            {   // the limbs were solved with the body at the height its movement puts it: legs that were led away from
                // the movement's must not stand the whole body on a different height for the step (every limb, and
                // the head, would be carried centimetres from where it was solved in one step, at no speed a body has)
                float go1 = Rig.GroundOffset(Pose, Look);
                if (MathF.Abs(go1 - go0) > 0.001f) Pose.Bob -= go1 - go0;
            }
            RefreshBones();
            if (EngineLog.On || LimbTrace != null)
                for (int limb = 0; limb < 4; limb++)
                {   // test: the limb's end as the skeleton has it against where it was solved
                    if (!guardMoved[limb]) continue;
                    bool arm = limb < 2; int s = limb & 1;
                    int end = arm ? (s == 0 ? Skin.LHand : Skin.RHand) : (s == 0 ? Skin.LFoot : Skin.RFoot);
                    float err = (Vector3.Transform(arm ? new Vector3(0, -0.085f, 0) : new Vector3(0, -0.05f, 0.075f), Bones[end]) - guardLast[limb]).Length();
                    if (err > GuardWorstError) GuardWorstError = err;
                    if (err > 0.01f && LimbTrace != null && Name.Contains(LimbTrace)) Console.WriteLine($"LIMBERR t={Time:0.000} {Name} {State} limb{limb}: {err * 100:0.0} cm");
                }
        }
    }
}
