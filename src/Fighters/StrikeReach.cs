using System.Numerics;

namespace Viewwor;

/// <summary>
/// Blows that touch. A strike lands (the hit test passes) when the fist / foot / elbow is within a few
/// centimetres of the target's body - but the clip itself does not know where the target is, so the drawn
/// striking surface stopped short of the skin (6-8 cm on punches, 9-18 cm on kicks and uppercuts, up to half a
/// metre in the worst cases) or sank into it. Once a blow has landed, the striking limb is bent onto the skin:
/// the knuckles on the face, the instep on the ribs, the elbow on the chest, held through the freeze-frame and
/// the slow motion, then let go back to the clip through the recovery.
///
/// The fix is made the way a limb would make it: the elbow / knee opens or closes about its own hinge axis to the
/// distance needed, then the whole limb swings at the shoulder / hip onto the target. The hand and foot keep the
/// clip's own orientation, and the elbow / knee keeps pointing the way it pointed (no flipped joints, no twisted
/// wrists). Only a landed blow is reached for: a missed one is never steered after a dodging target.
/// </summary>
public partial class Fighter
{
    /// <summary>How far the strike limb is bent onto the target (0 = the clip as captured, 1 = on the skin).</summary>
    public float ReachW;
    public float ReachOffLen => reachOff.Length();
    /// <summary>The striking limb's distance to the skin at the last test of a blow (whose, which blow, when).</summary>
    public Fighter GapOf; public AttackDef GapAtk; public float GapT = -9, GapWas;
    Fighter reachTarget;
    readonly Matrix4x4[] reachBones = new Matrix4x4[Skin.BoneCount];
    static readonly Matrix4x4[] leanBones = new Matrix4x4[Skin.BoneCount];

    /// <summary>Test log: the striking surface's distance to the skin while a landed blow is held on it (m).</summary>
    public static List<(string kind, float gap)> ReachLog = Environment.GetEnvironmentVariable("LB_IMPACT") == "1" ? new() : null;
    /// <summary>Test log: the same, at the moment of impact only (the first two frames a landed blow is held).</summary>
    public static List<(string kind, float gap)> ImpactFrameLog = Environment.GetEnvironmentVariable("LB_IMPACT") == "1" ? new() : null;
    int heldFrames;

    const float ReachHold = 0.06f, ReachFade = 0.12f;

    // Where the blow landed, fixed on the bone it struck (its frame), from the frame of impact: held there as he
    // reels, rather than re-found every frame as the skin nearest the limb - which, as the body moved under a held
    // foot, slid it down his face, chest and belly (a jump kick ended at his waist, the leg through him).
    int pinBone = -1; Vector3 pinLocal, pinNormal; float lastReachAtkT, pinAge;
    readonly List<Rig.Shape> pinShapes = new();

    /// <summary>The offset (world) the striking surface is carried at from where the clip alone would put it: it grows
    /// through the wind-up as the limb is aimed, is what holds a landed blow on the skin, and never changes faster than
    /// Phys.ReachRate - so a fist or foot is steered onto its target, not put there in one frame.</summary>
    Vector3 reachOff;

    static (int bone, Vector3 off) StrikeBone(Limb l) => l switch
    {
        Limb.LFist => (Skin.LHand, new Vector3(0, -0.085f, 0)), Limb.RFist => (Skin.RHand, new Vector3(0, -0.085f, 0)),
        Limb.LFoot => (Skin.LFoot, new Vector3(0, -0.05f, 0.075f)), Limb.RFoot => (Skin.RFoot, new Vector3(0, -0.05f, 0.075f)),
        Limb.LKnee => (Skin.LShin, new Vector3(0, 0, 0.045f)), Limb.RKnee => (Skin.RShin, new Vector3(0, 0, 0.045f)),
            Limb.LElbow => (Skin.LFore, new Vector3(0, 0, -0.035f)), _ => (Skin.RFore, new Vector3(0, 0, -0.035f))
    };

    /// <summary>Aiming: a man throwing a blow steers it at his target from the start. Where the clip, from where the
    /// body will stand at contact, would put the fist / foot, against where the target's head or chest then is: the
    /// difference (world) is what the limb must make up, taken up gradually over the wind-up. False when there is
    /// nothing to aim at (no target in the blow's line, a man ducking away, a difference more than a limb can bend).</summary>
    /// <summary>Test note: what the last aim did.</summary>
    public string AimNote = "";
    static readonly List<Rig.Shape> stopShapes = new();
    Vector3 lastWant; bool hasLastWant; float lastWantT = -9;
    // where the striking fist / foot comes to rest on him (world), and whether the blow is in its active window: from
    // then on it goes there and stays - he stops it - instead of sweeping on past with the animation
    Vector3 aimRest, lastXw; bool aimHold; float lastXwT = -9;
    static readonly bool NoLimbStop = Environment.GetEnvironmentVariable("LB_NOLIMBSTOP") == "1";
    static readonly bool NoSkinStop = Environment.GetEnvironmentVariable("LB_NOSKINSTOP") == "1";
    bool AimAt(out Vector3 aim)
    {
        aim = default; var tgt = LockTarget; AimNote = "";
        if (State != FState.Attack || Atk == null || Atk.UsesWeapon || Atk.OnlyDowned || !Clips.Contact(Atk, out var st)) return false;
        if (tgt == null || !tgt.Alive || tgt.IsDowned || !tgt.HasBones || !hasBones || !tgt.Hittable || tgt.State == FState.Dodge) return false;
        if (HitSet.OfType<Fighter>().Any()) return false;
        float k = AtkT / Atk.Startup;
        if (k < 0.4f || AtkT >= Atk.Startup + Atk.Active) return false;
        bool winding = AtkT < Atk.Startup;
        if (!Game.I.LimbCanLand(this, Atk, st, tgt, winding ? 1.5f : 0.1f)) { AimNote = "not in line: " + Game.LandWhy; return false; }
        float wA = Smooth(U.Clamp01((k - 0.4f) / 0.6f));
        // (the pose the blow will have at contact, on the body as it stands now: with the hips as low as the feet have them)
        var pc = AttackPoseAt(Atk.Startup); pc.Bob += Rig.GroundOffset(pc, Look) - (Phys.On && bodyPlaced ? hipDrop : 0); Rig.Measure(pc, Look, leanBones);
        var (bone, off) = StrikeBone(st.Limb);
        var Xc = Vector3.Transform(off, leanBones[bone]);
        float Dz = ZoneContact(st, Atk, tgt, out var zone);
        var pos = Pos; float facing = Facing;
        if (winding && ContactDist > 0 && !(Clips.Moves.TryGetValue(Atk.Kind, out var cm) && cm.RootMotion))
        {   // the step-in still to come brings the body to striking distance, square to the blow
            var dir = U.Norm(U.Flat(zone - Pos));
            pos += dir * Math.Clamp(U.FlatDist(Pos, zone) - Dz, -0.3f, 1.5f);
            facing = U.YawTo(Pos, zone) - StrikeYaw(st);
        }
        var Cw = pos + Vector3.Transform(Xc * Scale, Matrix4x4.CreateRotationY(facing));
        // the skin it will meet there: the nearest surface of him to that point (his guard, if that is in the way)
        bool foot = st.Limb is Limb.LFoot or Limb.RFoot;
        float limbR = (foot ? 0.05f : 0.045f) * Scale;
        pinShapes.Clear(); Rig.FightShapes(tgt.Bones, tgt.Scale, pinShapes);
        float bestG = float.MaxValue; Vector3 surf = Cw, sn = -Fwd;
        foreach (var sh in pinShapes)
        {
            float pen = Rig.Inside(sh, Cw, limbR, out var n);
            if (pen > 0) { if (-pen < bestG) { bestG = -pen; surf = Cw + n * (pen - limbR); sn = n; } continue; }
            float lo = 0, hi = 0.4f * Scale;
            if (Rig.Inside(sh, Cw, limbR + hi, out _) <= 0) continue;
            for (int i = 0; i < 14; i++) { float mid = (lo + hi) / 2; if (Rig.Inside(sh, Cw, limbR + mid, out _) > 0) hi = mid; else lo = mid; }
            if (hi < bestG) { Rig.Inside(sh, Cw, limbR + hi + 0.002f, out var n2); bestG = hi; surf = Cw - n2 * (hi + limbR); sn = n2; }
        }
        if (bestG == float.MaxValue) { AimNote = "no skin within 40 cm of where the blow goes"; return false; }
        var d = surf + sn * (limbR + 0.008f) - Cw;       // resting on it, not in it
        if (d.Length() > 0.4f * Scale) { AimNote = $"{d.Length() * 100:0} cm off"; return false; }
        AimNote = $"aimed {d.Length() * 100:0} cm x {wA:0.00}";
        aim = d * wA;
        aimRest = Cw + d; aimHold = !winding;
        return true;
    }

    // What the reach did to the striking arm last step. When the next step no longer drives that arm (a new blow with
    // the other hand, a hit taken mid-punch - poses are blended without their limb solves), the arm is let go over a
    // tenth of a second instead of jumping back to where the clip alone has it.
    Quaternion heldUp, heldFore; int heldSide; float heldW, carryW; Quaternion carryUp, carryFore; int carrySide;

    void ReachStrike(float dt)
    {
        ReachStrikeCore(dt);
        if (!Phys.On) return;
        var ik = Pose.IK;
        bool nowL = ik != null && ik.LAW > 0.001f, nowR = ik != null && ik.RAW > 0.001f;
        // the arm driven last step is not driven now: carry its solve on, fading
        if (heldW > 0.05f && !(heldSide > 0 ? nowL : nowR) && carryW <= 0) { carryW = heldW; carryUp = heldUp; carryFore = heldFore; carrySide = heldSide; }
        if (carryW > 0)
        {
            carryW -= dt / 0.11f;
            if ((carrySide > 0 ? nowL : nowR) || carryW <= 0) carryW = 0;
            else
            {
                ik ??= new LegIK();
                if (carrySide > 0) { ik.LUp = carryUp; ik.LFore = carryFore; ik.LAW = Smooth(U.Clamp01(carryW)); }
                else { ik.RUp = carryUp; ik.RFore = carryFore; ik.RAW = Smooth(U.Clamp01(carryW)); }
                Pose.IK = ik; nowL = nowL || carrySide > 0; nowR = nowR || carrySide < 0;
            }
        }
        heldW = 0;
        if (ik != null && carryW <= 0)
        {
            if (ik.LAW > 0.001f) { heldSide = 1; heldUp = ik.LUp; heldFore = ik.LFore; heldW = ik.LAW; }
            else if (ik.RAW > 0.001f) { heldSide = -1; heldUp = ik.RUp; heldFore = ik.RFore; heldW = ik.RAW; }
        }
        // The same for the leg a kick was driving. A kick cut short - he is hit, its target falls, it is called off -
        // had its foot wherever the reach had put it, 80 cm up, in one frame and under the body in the next (65 m/s):
        // the leg is let go over 0.15 s, and the foot is not set down (FootPlant) until it has been.
        ik = Pose.IK;
        bool legL = ik != null && ik.LW > 0.001f, legR = ik != null && ik.RW > 0.001f;
        if (heldLegW > 0.05f && !(heldLegSide > 0 ? legL : legR) && carryLegW <= 0) { carryLegW = heldLegW; carryThigh = heldThigh; carryShin = heldShin; carryFoot = heldFoot; carryLegSide = heldLegSide; }
        if (carryLegW > 0)
        {
            carryLegW -= dt / 0.15f;
            if ((carryLegSide > 0 ? legL : legR) || carryLegW <= 0) carryLegW = 0;
            else
            {
                ik ??= new LegIK();
                float w = Smooth(U.Clamp01(carryLegW));
                if (carryLegSide > 0) { ik.LThigh = carryThigh; ik.LShin = carryShin; ik.LFoot = carryFoot; ik.LW = w; }
                else { ik.RThigh = carryThigh; ik.RShin = carryShin; ik.RFoot = carryFoot; ik.RW = w; }
                Pose.IK = ik;
            }
        }
        heldLegW = 0;
        if (ik != null && carryLegW <= 0)
        {
            if (ik.LW > 0.001f) { heldLegSide = 1; heldThigh = ik.LThigh; heldShin = ik.LShin; heldFoot = ik.LFoot; heldLegW = ik.LW; }
            else if (ik.RW > 0.001f) { heldLegSide = -1; heldThigh = ik.RThigh; heldShin = ik.RShin; heldFoot = ik.RFoot; heldLegW = ik.RW; }
        }
        ReachLegs = (ik != null && ik.LW > 0.02f ? 1 : 0) | (ik != null && ik.RW > 0.02f ? 2 : 0);
    }
    Quaternion heldThigh, heldShin, heldFoot, carryThigh, carryShin, carryFoot; int heldLegSide, carryLegSide; float heldLegW, carryLegW;
    /// <summary>The legs a blow's reach is driving, or still letting go of, this step (bit 0 left, bit 1 right).</summary>
    public int ReachLegs;

    void ReachStrikeCore(float dt)
    {
        // a new blow starts clean: no reach carried over from the last one (it pulled the first tenth of a second of
        // a kick towards wherever the previous blow had landed - a man on the floor)
        float atkT = State == FState.Attack ? AtkT : -1;
        if (atkT < lastReachAtkT) { ReachW = 0; reachTarget = null; pinBone = -1; reachOff = Vector3.Zero; }
        lastReachAtkT = atkT;
        Fighter tgt = null;
        bool landed = State == FState.Attack && Atk != null && !Atk.UsesWeapon && Clips.Contact(Atk, out _)
                      && (tgt = HitSet.OfType<Fighter>().FirstOrDefault()) != null && tgt.HasBones && hasBones;
        // (a blow he slipped is in the hit set too - it has had its chance - but it met nobody: it is not bent after him)
        if (landed && Phys.On && Connected != tgt) landed = false;
        float want = 0;
        if (landed)
        {
            float after = AtkT - (Atk.Startup + Atk.Active);
            want = after < ReachHold ? 1 : U.Clamp01(1 - (after - ReachHold) / ReachFade);
            reachTarget = tgt;
        }
        // on at once (the frame the blow lands is the frame it touches), off smoothly
        ReachW = want >= ReachW ? want : MathF.Max(want, ReachW - dt / ReachFade);
        bool reaching = ReachW > 0.001f && reachTarget != null && reachTarget.HasBones;
        if (!reaching) { ReachW = 0; reachTarget = null; heldFrames = 0; pinBone = -1; }
        Vector3 aim = default;
        bool aiming = Phys.On && !reaching && AimAt(out aim);
        // (with the limits on the striking fist or foot is also kept out of any body it would pass into - see "the skin
        // stops it" below - so the reach is solved whenever a blow is under way with a body within arm's length)
        bool bodyNear = false;
        if (Phys.On && State == FState.Attack && Atk != null && !Atk.UsesWeapon && hasBones && AtkT > Atk.Startup * 0.3f)
            foreach (var o in Game.I.Fighters) if (o != this && !o.Removed && o.HasBones && o.State is not (FState.Down or FState.KO or FState.Falling) && U.FlatDist(o.Pos, Pos) < 1.7f * MathF.Max(Scale, o.Scale)) { bodyNear = true; break; }
        if (!reaching && !(Phys.On && State == FState.Attack && (aiming || bodyNear || reachOff.LengthSquared() > 1e-6f))) { reachOff = Vector3.Zero; return; }
        if (Atk == null || !Clips.Contact(Atk, out var st)) { ReachW = 0; reachOff = Vector3.Zero; return; }

        bool foot = st.Limb is Limb.LFoot or Limb.RFoot;
        float limbR = (foot ? 0.05f : 0.045f) * Scale;
        // the animated pose in body space (as PlantFeet measures it: floor at y = 0, unit scale)
        var fk = Pose; fk.Bob += Rig.GroundOffset(fk, Look);
        Rig.Measure(fk, Look, reachBones);
        var toWorld = Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateRotationY(Facing) * Matrix4x4.CreateTranslation(Pos);
        Matrix4x4.Invert(toWorld, out var toBody);
        int up, mid, end, parent; Vector3 off;
        switch (st.Limb)
        {
            case Limb.LFist: up = Skin.LUp; mid = Skin.LFore; end = Skin.LHand; parent = Skin.Chest; off = new Vector3(0, -0.085f, 0); break;
            case Limb.RFist: up = Skin.RUp; mid = Skin.RFore; end = Skin.RHand; parent = Skin.Chest; off = new Vector3(0, -0.085f, 0); break;
            case Limb.LFoot: up = Skin.LThigh; mid = Skin.LShin; end = Skin.LFoot; parent = Skin.Pelvis; off = new Vector3(0, -0.05f, 0.075f); break;
            case Limb.RFoot: up = Skin.RThigh; mid = Skin.RShin; end = Skin.RFoot; parent = Skin.Pelvis; off = new Vector3(0, -0.05f, 0.075f); break;
            // an elbow strike: the elbow point is on the forearm's own frame - swing the upper arm only
            case Limb.LElbow: up = Skin.LUp; mid = Skin.LFore; end = -1; parent = Skin.Chest; off = new Vector3(0, 0, -0.035f); break;
            // a knee strike: the kneecap is on the shin's own frame - swing the thigh only
            case Limb.LKnee: up = Skin.LThigh; mid = Skin.LShin; end = -1; parent = Skin.Pelvis; off = new Vector3(0, 0, 0.045f); break;
            case Limb.RKnee: up = Skin.RThigh; mid = Skin.RShin; end = -1; parent = Skin.Pelvis; off = new Vector3(0, 0, 0.045f); break;
            default: up = Skin.RUp; mid = Skin.RFore; end = -1; parent = Skin.Chest; off = new Vector3(0, 0, -0.035f); break;
        }
        // the striking surface where the clip alone puts it now (world)
        var Xw = Vector3.Transform(Vector3.Transform(off, end >= 0 ? reachBones[end] : reachBones[mid]), toWorld);

        // where it belongs
        Vector3 goal; float w;
        if (reaching)
        {
            // on the skin it is touching (or the forearm that blocked it)
            Vector3 skin, normal;
            if (pinBone < 0)
            {   // the frame of impact: the skin the limb meets, fixed on his nearest bone
                var surf = ImpactPoint(Atk, reachTarget, out float gap, out normal);
                if (surf is not { } s0 || float.IsNaN(gap)) return;
                skin = s0;
                // the bone of the body part that point is on (the part whose surface it is - not merely the nearest bone, which
                // for a blow to the chest could be a raised forearm, and carried the point off with the arm)
                pinShapes.Clear(); Rig.FightShapes(reachTarget.Bones, reachTarget.Scale, pinShapes);
                float bd = float.MinValue;
                foreach (var sh in pinShapes) { float d = Rig.Inside(sh, skin, 0.015f * reachTarget.Scale, out _); if (d > bd) { bd = d; pinBone = sh.Bone; } }
                if (pinBone < 0) return;
                Matrix4x4.Invert(reachTarget.Bones[pinBone], out var inv); pinAge = 0;
                pinLocal = Vector3.Transform(skin, inv); pinNormal = Vector3.TransformNormal(normal, inv);
            }
            else
            {   // held: the skin nearest the limb as before (it keeps a fist on a turning cheek), as long as it is on the part
                // that was struck - never another one it has slid onto; otherwise the struck point itself, moved with it
                pinAge += dt;
                var near = ImpactPoint(Atk, reachTarget, out float g2, out var n2);
                bool same = false;
                if (near is { } np && !float.IsNaN(g2))
                {
                    pinShapes.Clear(); Rig.FightShapes(reachTarget.Bones, reachTarget.Scale, pinShapes);
                    float bd = float.MinValue; int nb = -1;
                    foreach (var sh in pinShapes) { float d = Rig.Inside(sh, np, 0.015f * reachTarget.Scale, out _); if (d > bd) { bd = d; nb = sh.Bone; } }
                    same = nb == pinBone;
                }
                if (same) { skin = near!.Value; normal = n2; }
                else
                {
                    skin = Vector3.Transform(pinLocal, reachTarget.Bones[pinBone]);
                    normal = Vector3.TransformNormal(pinNormal, reachTarget.Bones[pinBone]);
                    float nl = normal.Length(); normal = nl > 1e-6f ? normal / nl : Vector3.UnitY;
                }
            }
            goal = skin + normal * limbR - Xw;                  // the fist / foot centre, touching
            w = Smooth(ReachW);
            if (Phys.On) { goal *= w; w = 1; }                  // let go by bringing the offset back, not by fading the solve out
        }
        else { goal = aiming ? aim : Vector3.Zero; w = 1; }
        // In the blow's active window the fist or foot is brought to the skin it was aimed at and held there: a body
        // stops it. With a fixed offset on the animation it was on the skin only at the one instant the animation
        // has for contact - a hook's fist travels 12 cm a step there: drawn 15 cm before him in one frame and 13 cm
        // past in the next, it had "missed" a man it went straight through the place of.
        bool holding = Phys.On && Phys.HoldOnSkin && !reaching && aiming && aimHold;
        if (holding) goal = aimRest - Xw;
        if (Phys.On)
        {   // steered there, at a limb's pace (held on him: as fast as the animation moves on underneath)
            var dd = goal - reachOff; float dl = dd.Length(), m = Phys.ReachRate * dt;
            if (holding && Time - lastXwT < 0.05f) m += (Xw - lastXw).Length();
            reachOff = dl <= m ? goal : reachOff + dd / dl * m;
            if (!reaching && !bodyNear && reachOff.LengthSquared() < 1e-6f) { reachOff = Vector3.Zero; return; }
        }
        else reachOff = goal;
        lastXw = Xw; lastXwT = Time;
        var want3 = Xw + reachOff;
        if (Phys.On && bodyNear && !NoSkinStop)
        {   // The skin stops it. A fist or foot does not go into a body: where the blow's path would take it inside one
            // (an uppercut rising through the chest to the chin, the follow-through of a punch that has landed, a kick
            // past a man who has stepped in) it is held on the surface and slides along it. What it would have gone
            // through is what it hits - the momentum is given at the touch, the body moves away, the limb follows.
            bool stopped = false;
            foreach (var o in Game.I.Fighters)
            {
                if (o == this || o.Removed || !o.HasBones || o.State is FState.Down or FState.KO or FState.Falling || U.FlatDist(o.Pos, Pos) > 1.7f * MathF.Max(Scale, o.Scale)) continue;
                pinShapes.Clear(); Rig.FightShapes(o.Bones, o.Scale, pinShapes);
                // (against the body where it will be at the end of this step: his shapes are as he was drawn, and he
                // moves on - a man dodging or lunging into the blow went 10 cm onto the fist before it was stopped)
                var lead = U.Flat(o.Vel + o.Knock) * dt;
                for (int it = 0; it < 2; it++)
                    foreach (var sh in pinShapes)
                    {
                        float pen = Rig.Inside(sh, want3 - lead, limbR, out var n);
                        if (pen <= 0.001f) continue;
                        want3 += n * pen;
                        stopped = true;
                    }
            }
            // (what the skin held back is kept as the limb's offset from the clip: when the body has gone, or the clip's
            // path has left it, the limb goes back to the clip at its own pace, not in one step)
            if (stopped) reachOff = want3 - Xw;
            if (!stopped && !reaching && !aiming && reachOff.LengthSquared() < 1e-6f) { reachOff = Vector3.Zero; return; }
        }
        var P = Vector3.Transform(want3, toBody);

        // out of the limb's reach (the hit test allows a little more than a straight arm - a game's assist): a puncher
        // leans and turns his trunk into the blow, and both punchers and kickers drive the hips in (a half-step) - by
        // the least that brings the target in reach
        float Reach(Matrix4x4[] b) => (b[mid].Translation - b[up].Translation).Length() + (Vector3.Transform(off, end >= 0 ? b[end] : b[mid]) - b[mid].Translation).Length();
        float Short(in Pose q) { Rig.Measure(q, Look, leanBones); return (P - leanBones[up].Translation).Length() - Reach(leanBones) * 0.985f; }
        float lw = w;
        void Close(int a, int b, float probe, float lim)
        {
            float s0 = (P - reachBones[up].Translation).Length() - Reach(reachBones) * 0.985f;
            if (s0 <= 0.003f) return;
            var pa = fk; Nudge(ref pa, a, probe); var pb = fk; Nudge(ref pb, b, probe);
            float ga = (Short(pa) - s0) / probe, gb = (Short(pb) - s0) / probe;
            float g2 = ga * ga + gb * gb;
            if (g2 < 1e-10f) return;
            float da = Math.Clamp(-s0 * ga / g2, -lim, lim) * lw, db = Math.Clamp(-s0 * gb / g2, -lim, lim) * lw;
            Nudge(ref Pose, a, da); Nudge(ref Pose, b, db); Nudge(ref fk, a, da); Nudge(ref fk, b, db);
            Rig.Measure(fk, Look, reachBones);
        }
        if (parent == Skin.Chest) Close(0, 1, 4f, 18f);                 // trunk bend and turn, degrees
        Close(2, 3, 0.03f, parent == Skin.Chest ? 0.10f : 0.15f);         // the hips in, metres
        // he has been knocked out of reach (the head flies off the foot): let go of him, quickly, rather than swing
        // the straight limb after him
        // (not at the impact itself, where the hit test's small assist may leave the target a little out of reach)
        if (reaching && pinAge > ReachHold && (P - reachBones[up].Translation).Length() > Reach(reachBones) * 1.03f)
        {
            ReachW = MathF.Max(0, ReachW - dt / 0.08f);
            if (ReachW <= 0.001f) { ReachW = 0; reachTarget = null; pinBone = -1; if (!Phys.On) return; }
        }
        var (qUp, qMid) = SolveReach(reachBones, up, mid, end, off, P);
        if (Phys.On && bodyNear && !NoSkinStop && !NoLimbStop && end >= 0)
        {   // ...and the rest of the limb stays out too. With the fist on a man's far cheek the straight way there from
            // the shoulder is through his chest: the forearm (or a kicking leg's shin) lay inside him. Where the limb,
            // solved for the point it is asked to reach, has its forearm / shin under someone's skin, that point is moved
            // out by as much, and the limb solved again.
            var qu0 = Rot(reachBones[up]); var qm0 = Rot(reachBones[mid]);
            var axU = Vector3.Transform(reachBones[mid].Translation - reachBones[up].Translation, Quaternion.Inverse(qu0));
            var axM = Vector3.Transform(reachBones[end].Translation - reachBones[mid].Translation, Quaternion.Inverse(qm0));
            float rr = (foot ? 0.05f : 0.04f) * Scale;
            stopShapes.Clear();
            foreach (var o in Game.I.Fighters)
            {
                if (o == this || o.Removed || !o.HasBones || o.State is FState.Down or FState.KO or FState.Falling || U.FlatDist(o.Pos, Pos) > 1.7f * MathF.Max(Scale, o.Scale)) continue;
                int n0 = stopShapes.Count; Rig.FightShapes(o.Bones, o.Scale, stopShapes);
                var lead = U.Flat(o.Vel + o.Knock) * dt;
                for (int i = n0; i < stopShapes.Count; i++) { var sh = stopShapes[i]; sh.C += lead; stopShapes[i] = sh; }
            }
            // (moved out by what it is under the skin by, 6 cm a step at most: the rest over the next steps. Moved all
            // the way at once it threw a fist 30 cm sideways in a sixtieth of a second.)
            float moved = 0;
            for (int it = 0; it < 3 && moved < 0.06f * Scale; it++)
            {
                var j = reachBones[up].Translation + Vector3.Transform(axU, qUp); var e = j + Vector3.Transform(axM, qMid);
                Vector3 shift = Vector3.Zero; float deep = 0;
                foreach (var (pt, lever) in new[] { (e, 1f), ((j + e) * 0.5f, 1.3f), (j, 1.6f) })
                {
                    var pw = Vector3.Transform(pt, toWorld);
                    foreach (var sh in stopShapes)
                    {
                        float pen = Rig.Inside(sh, pw, rr, out var n);
                        if (pen > 0.004f && pen * lever > deep) { deep = pen * lever; shift = n * (pen * lever); }
                    }
                }
                if (deep <= 0) break;
                float room = 0.06f * Scale - moved;
                if (shift.Length() > room) shift *= room / shift.Length();
                moved += shift.Length();
                want3 += shift; reachOff = want3 - Xw;
                P = Vector3.Transform(want3, toBody);
                (qUp, qMid) = SolveReach(reachBones, up, mid, end, off, P);
            }
        }
        lastWant = want3; hasLastWant = true; lastWantT = Time;
        var qPar = Rot(reachBones[parent]);
        var lUp = Quaternion.Normalize(Quaternion.Inverse(qPar) * qUp);
        var lMid = Quaternion.Normalize(Quaternion.Inverse(qUp) * qMid);

        var ik = Pose.IK ?? new LegIK();
        switch (st.Limb)
        {
            case Limb.LFist: case Limb.LElbow: ik.LUp = lUp; ik.LFore = lMid; ik.LAW = w; break;
            case Limb.RFist: case Limb.RElbow: ik.RUp = lUp; ik.RFore = lMid; ik.RAW = w; break;
            case Limb.LKnee: ik.LThigh = lUp; ik.LShin = lMid; ik.LFoot = Quaternion.Normalize(Quaternion.Inverse(Rot(reachBones[Skin.LShin])) * Rot(reachBones[Skin.LFoot])); ik.LW = w; break;
            case Limb.RKnee: ik.RThigh = lUp; ik.RShin = lMid; ik.RFoot = Quaternion.Normalize(Quaternion.Inverse(Rot(reachBones[Skin.RShin])) * Rot(reachBones[Skin.RFoot])); ik.RW = w; break;
            case Limb.LFoot: ik.LThigh = lUp; ik.LShin = lMid; ik.LFoot = Quaternion.Normalize(Quaternion.Inverse(Rot(reachBones[mid])) * Rot(reachBones[end])); ik.LW = w; break;
            case Limb.RFoot: ik.RThigh = lUp; ik.RShin = lMid; ik.RFoot = Quaternion.Normalize(Quaternion.Inverse(Rot(reachBones[mid])) * Rot(reachBones[end])); ik.RW = w; break;
        }
        Pose.IK = ik;
        if (ReachLog != null && reaching && w > 0.99f)
        {   // test: where the striking surface is now, with the reach applied
            RefreshBones();
            ImpactPoint(Atk, reachTarget, out float held, out _);
            if (!float.IsNaN(held)) { ReachLog.Add((Atk.Kind.ToString(), held)); if (++heldFrames <= 2) ImpactFrameLog?.Add((Atk.Kind.ToString(), held)); }
        }
    }

    /// <summary>The whole-body adjustments a reach may use: 0 trunk bend, 1 trunk turn (degrees), 2-3 the root's
    /// sideways and forward shift (metres, body space).</summary>
    static void Nudge(ref Pose p, int which, float v)
    {
        switch (which) { case 0: p.Bend += v; break; case 1: p.Twist += v; break; case 2: p.RootX += v; break; default: p.RootZ += v; break; }
    }

    static float Smooth(float x) => x * x * (3 - 2 * x);
    static Quaternion Rot(in Matrix4x4 m) { Matrix4x4.Decompose(m, out _, out var q, out _); return Quaternion.Normalize(q); }

    /// <summary>World (body-space) rotations of the upper and middle bones of a limb that put the striking point
    /// (off, in the end bone's frame; or in the middle bone's frame when end is -1) on P: the hinge opened or closed
    /// about its own axis to the needed reach, then the limb swung at its root.</summary>
    public static (Quaternion up, Quaternion mid) SolveReach(Matrix4x4[] b, int up, int mid, int end, Vector3 off, Vector3 P)
    {
        var S = b[up].Translation; var E = b[mid].Translation;
        var qU = Rot(b[up]); var qM = Rot(b[mid]);
        var X = Vector3.Transform(off, end >= 0 ? b[end] : b[mid]);      // the striking point now
        // 1) the hinge: turn the lower limb (and with it the hand / foot) about the hinge axis through E, by the angle
        //    that makes |X' - S| = |P - S|. f(d) = (E-S).R(d)v = c0 + c1 cos d + c2 sin d
        var a = Vector3.Normalize(Vector3.Transform(Vector3.UnitX, qU)); // elbow / knee axis (the parent's local X)
        var v = X - E; var es = E - S;
        var vpar = a * Vector3.Dot(v, a); var vperp = v - vpar; var avp = Vector3.Cross(a, vperp);
        float c0 = Vector3.Dot(es, vpar), c1 = Vector3.Dot(es, vperp), c2 = Vector3.Dot(es, avp);
        float lo = MathF.Abs(es.Length() - v.Length()) + 0.01f, hi = es.Length() + v.Length() - 0.002f;
        // (a leg led by its foot folds to some 135 degrees, no further: at the end of the knee's range the two ways to
        // fold it meet, and a kick jammed against a man flickered between them)
        if (Phys.On && Phys.LimbGuard && mid is Skin.LShin or Skin.RShin) lo = MathF.Max(lo, MathF.Min(0.32f, v.Length() + es.Length() - 0.1f));
        float dist = Math.Clamp((P - S).Length(), lo, hi);
        float K = (dist * dist - es.LengthSquared() - v.LengthSquared()) / 2 - c0;
        float amp = MathF.Sqrt(c1 * c1 + c2 * c2), d = 0;
        if (amp > 1e-6f)
        {
            float phi = MathF.Atan2(c2, c1), acs = MathF.Acos(Math.Clamp(K / amp, -1f, 1f));
            float d1 = Wrap(phi + acs), d2 = Wrap(phi - acs);
            d = MathF.Abs(d1) < MathF.Abs(d2) ? d1 : d2;                     // the smaller change of the joint
            if (Phys.On && Phys.LimbGuard && (mid is Skin.LFore or Skin.RFore or Skin.LShin or Skin.RShin))
            {   // ...that the joint can make: an elbow or a knee only bends one way, and the skeleton holds it to
                // that (Rig.Hinge) - a solution past its range would be drawn somewhere else than it was solved for
                var qL = Quaternion.Normalize(Quaternion.Inverse(qU) * qM);
                var (bLo, bHi) = Rig.HingeRange(mid is Skin.LFore or Skin.RFore);
                float Bend(float dd) => Rig.HingeBend(Quaternion.CreateFromAxisAngle(Vector3.UnitX, dd) * qL);
                float Over(float dd) { float bd = Bend(dd); return bd < bLo ? bLo - bd : bd > bHi ? bd - bHi : 0; }
                float o1 = Over(d1), o2 = Over(d2);
                if (o1 <= 0.05f && o2 <= 0.05f) { }
                else if (o1 <= 0.05f) d = d1;
                else if (o2 <= 0.05f) d = d2;
                else
                {   // out of reach either way: as far as the joint goes toward the nearer one
                    d = o1 < o2 ? d1 : d2;
                    for (int i = 0; i < 4; i++)
                    {
                        float bd = Bend(d), t = Math.Clamp(bd, bLo + 0.02f, bHi - 0.02f);
                        if (MathF.Abs(bd - t) < 0.01f) break;
                        d += (t - bd) * MathF.PI / 180;
                    }
                }
            }
        }
        var qHinge = Quaternion.CreateFromAxisAngle(a, d);
        var qM2 = Quaternion.Normalize(qHinge * qM);
        var X2 = E + Vector3.Transform(v, qHinge);
        // 2) the root: swing the whole limb so the striking point lands on P
        var from = X2 - S; var to = P - S;
        var qSw = FromTo(from, to);
        return (Quaternion.Normalize(qSw * qU), Quaternion.Normalize(qSw * qM2));
    }

    static float Wrap(float x) { while (x > MathF.PI) x -= 2 * MathF.PI; while (x < -MathF.PI) x += 2 * MathF.PI; return x; }

    static Quaternion FromTo(Vector3 from, Vector3 to)
    {
        float lf = from.Length(), lt = to.Length();
        if (lf < 1e-6f || lt < 1e-6f) return Quaternion.Identity;
        from /= lf; to /= lt;
        float c = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        var ax = Vector3.Cross(from, to); float s = ax.Length();
        if (s < 1e-6f) return c > 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(from, MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ)), MathF.PI);
        return Quaternion.CreateFromAxisAngle(ax / s, MathF.Atan2(s, c));
    }
}
