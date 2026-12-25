using System.Numerics;

namespace Viewwor;

// A foot in the air has inertia. Every source of a leg's movement - the walk and run cycles, blends between
// movements, a step planned by the footwork, a kick being drawn back - may change its mind from one step to the
// next; a foot cannot. After the pose of a step is complete, the end of each leg that is not standing is led from
// where it was drawn a step ago with the velocity it had, toward where the pose wants it, with no more acceleration
// than a leg produces. A pose that moves the way a leg can is reproduced exactly; one that jumps is caught up with.
// A standing foot is not touched: it is where it stands.
public abstract partial class Fighter
{
    readonly Vector3[] inP = new Vector3[2], inV = new Vector3[2], inWant = new Vector3[2], inD1 = new Vector3[2], inD2 = new Vector3[2], inLag = new Vector3[2];
    readonly bool[] inHas = new bool[2];
    float inT = -9; Vector3 inPos;
    static readonly Matrix4x4[] inBones = new Matrix4x4[Skin.BoneCount];

    /// <summary>How far this foot, as drawn, is from where the pose wanted it (world).</summary>
    public Vector3 LegLag(int s) => inT > Time - 0.05f ? inLag[s] : Vector3.Zero;

    void LegsWithInertia(float dt)
    {
        if (!Phys.On || !Phys.LegInertia || dt <= 0) return;
        bool ok = Pose.Upright > 0.5f && State is not (FState.Fall or FState.Down or FState.KO or FState.GetUp or FState.Falling or FState.Grabbed or FState.Entering);
        if (!ok) { inHas[0] = inHas[1] = false; inLag[0] = inLag[1] = default; return; }
        bool fresh = inT > Time - 0.05f - dt && (Pos - inPos).LengthSquared() < 0.25f;
        var p = Pose; p.Bob += Rig.GroundOffset(p, Look);
        Rig.Measure(p, Look, inBones);
        var toWorld = Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateRotationY(Facing) * Matrix4x4.CreateTranslation(Pos);
        Matrix4x4.Invert(toWorld, out var toBody);
        float speed = U.Flat(Vel + Knock).Length() / Scale;
        int strike = -1;
        if (State == FState.Attack && Atk != null && !Atk.UsesWeapon && Clips.Contact(Atk, out var st)) strike = st.Limb == Limb.LFoot ? 0 : st.Limb == Limb.RFoot ? 1 : -1;
        var ik = Pose.IK; bool changed = false;
        for (int s = 0; s < 2; s++)
        {
            int up = s == 0 ? Skin.LThigh : Skin.RThigh, mid = s == 0 ? Skin.LShin : Skin.RShin, end = s == 0 ? Skin.LFoot : Skin.RFoot;
            var W = Vector3.Transform(inBones[end].Translation, toWorld);
            var P = W; inLag[s] = default;
            // (what was drawn last, the limb controller's work included)
            var last = hasBones && inHas[s] && fresh ? inP[s] : W;
            bool planted = plants[s].Mode == FootMode.Planted;
            if (inHas[s] && fresh && !planted)
            {
                // a kick's leg as fast as a kick; a stride's the faster the faster he goes
                float A = s == strike ? (AtkT < Atk.Startup + Atk.Active ? 1500f : 500f) : 110f + 60f * speed;
                A *= Scale;
                var Vd = (W - last) / dt;
                float room = A * dt;
                if ((Vd - inV[s]).Length() > room)
                {
                    var vw = (W - inWant[s]) / dt; float vm = EngineLog.FootMax * Scale; if (vw.Length() > vm) vw *= vm / vw.Length();
                    var r = inWant[s] - last; float rl = r.Length();
                    // (far behind, it hurries: a leg is never left hanging)
                    float A2 = A * (1 + rl / (0.15f * Scale));
                    var vr = vw + (rl > 1e-4f ? r / rl * MathF.Min(rl / dt, 0.7f * MathF.Sqrt(2 * A2 * rl)) : Vector3.Zero);
                    var dv = vr - inV[s]; float dl = dv.Length();
                    if (dl > A2 * dt) dv *= A2 * dt / dl;
                    P = last + (inV[s] + dv) * dt;
                }
                // there-back-there on three steps running is a shudder, not a movement: it waits a step
                var d = P - last - (Pos - inPos);
                if (s != strike && Vector3.Dot(d, inD1[s]) < 0 && Vector3.Dot(inD1[s], inD2[s]) < 0 && d.Length() > 0.004f * Scale) P = last + (Pos - inPos) + d * 0.15f;
                if (s != strike && Phys.SoftKnee > 0)
                {   // The last degrees of a straightening knee come slowly: near full length a millimetre at the foot is a
                    // degree and a half at the knee, and every small change of the foot's way made the knee flutter.
                    var hipW = Vector3.Transform(inBones[up].Translation, toWorld);
                    float L = (inBones[mid].Translation - inBones[up].Translation).Length() + (inBones[end].Translation - inBones[mid].Translation).Length(); L *= Scale;
                    var dl = P - hipW; float len = dl.Length(), a0 = 0.95f * L, m0 = Phys.SoftKnee * L;
                    if (len > a0) P = hipW + dl * ((a0 + (m0 - a0) * (1 - MathF.Exp(-(len - a0) / (m0 - a0)))) / len);
                }
                if ((P - W).LengthSquared() > 1e-6f * Scale * Scale)
                {
                    var qS0 = Rot(inBones[mid]); var qF = Rot(inBones[end]);
                    for (int it = 0; it < 2; it++)
                    {
                        var (qU, qM) = SolveReach(inBones, up, mid, end, Vector3.Zero, Vector3.Transform(P, toBody));
                        var hip = inBones[up].Translation;
                        var knee = hip + Vector3.Transform(Vector3.Transform(inBones[mid].Translation - hip, Quaternion.Inverse(Rot(inBones[up]))), qU);
                        var ank = knee + Vector3.Transform(Vector3.Transform(inBones[end].Translation - inBones[mid].Translation, Quaternion.Inverse(qS0)), qM);
                        P = Vector3.Transform(ank, toWorld);
                        // clear of the floor if it travels
                        float ly = float.MaxValue; for (int i = 0; i < 3; i++) ly = MathF.Min(ly, (ank + Vector3.Transform(SolePts[i], qF)).Y);
                        float floor = U.Flat(P - last).Length() > 0.25f * dt ? 0.008f : 0;
                        if (it == 0 && ly < floor) { P.Y += (floor - ly) * Scale; continue; }
                        ik ??= new LegIK();
                        var qPel = Rot(inBones[Skin.Pelvis]);
                        var a = Quaternion.Normalize(Quaternion.Inverse(qPel) * qU); var b = Quaternion.Normalize(Quaternion.Inverse(qU) * qM);
                        var c = Quaternion.Normalize(Quaternion.Inverse(qM) * qF);
                        float fa = 2 * MathF.Acos(Math.Clamp(MathF.Abs(c.W), 0, 1));
                        if (fa > 0.87f) c = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, c.W < 0 ? -c : c, 0.87f / fa));
                        if (s == 0) { ik.LThigh = a; ik.LShin = b; ik.LFoot = c; ik.LW = 1; } else { ik.RThigh = a; ik.RShin = b; ik.RFoot = c; ik.RW = 1; }
                        changed = true; break;
                    }
                    inLag[s] = P - W;
                }
            }
            inWant[s] = W; inTmp[s] = P;
        }
        if (changed) { Pose.IK = ik; RefreshBones(); }
    }
    readonly Vector3[] inTmp = new Vector3[2];

    /// <summary>The feet as this step leaves them drawn (called with RecordFeet): where they start from next.</summary>
    void RecordInertia(float dt)
    {
        if (!Phys.On || !Phys.LegInertia || dt <= 0) return;
        bool fresh = inT > Time - 0.05f - dt;
        for (int s = 0; s < 2; s++)
        {
            var now = Bones[s == 0 ? Skin.LFoot : Skin.RFoot].Translation;
            if (inHas[s] && fresh) { inV[s] = (now - inP[s]) / dt; inD2[s] = inD1[s]; inD1[s] = now - inP[s] - (Pos - inPos); }
            else { inV[s] = default; inD1[s] = inD2[s] = default; }
            inP[s] = now; inHas[s] = true;
        }
        inPos = Pos; inT = Time;
    }
}
