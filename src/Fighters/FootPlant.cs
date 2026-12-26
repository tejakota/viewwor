using System.Numerics;

namespace Viewwor;

/// <summary>
/// Planted feet and real steps. A foot on the floor stays where it was put - it does not slide while the body moves
/// over it, turns on it or is pushed - and it moves only by stepping: lifted, carried through the air and put down.
///
/// Each frame, for each foot, the animated pose (captured clips or procedural) says where the foot would be ("home").
///  - Planted: the foot's contact point (heel, ball or toe) is held where it touched; the leg is solved (two-bone IK
///    about the hip, the knee bending in its own plane) so it stays there; the foot keeps its animated pitch and roll
///    (a heel can still lift, rolling over the ball) but does not turn about the vertical.
///  - Stepping: when home has moved too far from the planted foot (the body moved on, turned, or was pushed), the
///    foot is lifted and carried in an arc to where home will be when it lands, a little ahead in the direction the
///    body travels - one foot at a time, the other keeping the body up. Guarded footwork steps this way entirely (the
///    boxer's step-and-drag: the foot on the side the body moves to goes first, the other follows to restore the
///    stance); so does a stumble from a blow.
///  - Free: when the animation itself lifts the foot (a kick, a captured step, a walk cycle's swing) the foot follows
///    the animation, and is planted again where the animation puts it down.
/// </summary>
public abstract partial class Fighter
{
    enum FootMode { Free, Planted, Swing }
    float heldOff, heldOffT = -9;
    sealed class Plant
    {
        public FootMode Mode; public float W; public Vector3 Anchor; public int Pivot = 1; public float Yaw;
        public Vector3 Shown; public bool HasShown;
        public Vector3 S0; public float Y0, U, T, Arc; public float OffT, H0;
        public Vector3 PrevFk; public bool HasPrev;
        /// <summary>A foot planted while still coming down (a run's foot is caught a few cm up) goes on down to the floor
        /// from the height it had, over the next steps, rather than being put there in one.</summary>
        public float Up;
        /// <summary>A foot let go by its plant (or whose place the animation has just changed) goes to where the
        /// animation has it on a small step of its own - from where it was shown (R0, at height R0y, turned RYaw) over
        /// RT seconds, lifted on the way - not along the floor. ShownY / BallW: where it was drawn last.</summary>
        /// <summary>Where a step comes down: fixed on the floor once the foot has got there (the last tenth of the step
        /// is the foot being set down on that spot, not still following the body).</summary>
        public Vector3 Land, PrevRel; public bool HasLand, HasRel;
        public Vector3 R0, BallW; public float R0y, RT = 0.10f, RYaw, ShownY, ShownYaw, Up0, PrevYaw; public bool HasBall;
        /// <summary>How high each point of the sole (heel, ball, toe) was drawn last.</summary>
        public readonly float[] ShownPt = new float[3];
        /// <summary>The planted foot's height a step ago; held up this step because the leg cannot follow it down.</summary>
        public float UpWas; public bool UpHeld;
        /// <summary>The last step was taken because the leg was at full stretch, and it landed stretched again: a
        /// stance the leg cannot reach without straining (the foot stays put, the heel may lift) - no more steps for
        /// it until the body moves or the stance changes.</summary>
        public bool StretchSettled, StepForStretch; public float StretchFk;
        public Quaternion PT, PS, PF; public bool HasQ; public float PlantedFor;
        /// <summary>Free gait: the foot has been lifted clear of the floor since it was last let go (it is not planted again on its way up).</summary>
        public bool CanPlant = true;
        /// <summary>This standing foot is as far from the hip as the leg reaches (the other foot must come down at once).</summary>
        public bool AtReach, Dragged;
        /// <summary>The sole's three points as last drawn (world), for the rule that a foot on the floor does not travel.</summary>
        public readonly Vector3[] SoleW = new Vector3[3]; public bool HasSole; public bool MustStep, IsOver; public float LiftW;
        /// <summary>How far the heel of this standing foot is raised (radians about the ball or toes), and what it was when the foot left the floor.</summary>
        public float Heel, Heel0;
    }
    readonly Plant[] plants = { new(), new() };
    float hipDrop, hipDropWant;
    /// <summary>Test: what the foot (0 left, 1 right) is doing - Free (the animation has it), Planted or Swing (a step).</summary>
    public string FootModeOf(int s) => plants[s].Mode.ToString() + (plants[s].Mode == FootMode.Planted ? $" w{plants[s].W:0.0}" : "");
    int lastStepFoot = -1; float lastStepT = -9;
    /// <summary>Free walking / running: how much longer the animated stride is than the ground covered per cycle
    /// (shared by everyone - same skeleton, same gait), per 0.5 m/s of speed. Learned while playing from the animated
    /// feet that should be standing still: one drifting back under the body means the leg cycle runs faster than the
    /// ground goes by, so the cycle is slowed (and the other way round) until the standing foot stays put.</summary>
    public static readonly float[] FreeStride = { 1f, 1.47f, 0.97f, 0.96f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };   // measured (LB_CALIBRATE=1, long gait lab)
    static readonly bool Calibrate = Environment.GetEnvironmentVariable("LB_CALIBRATE") == "1";
    /// <summary>The same table for the engine with the physical limits on (Phys.cs): there a man walks up to 1.9 m/s and
    /// runs from 2.3, the standing foot is planted in a run too, and the stride was measured again for every band
    /// (LB_CALIBRATE=1 LB_ENGINELOG=1 Viewwor --autotest 0 80 out/ --lab --gait prints it).</summary>
    static readonly float[] PhysStride = { 1.24f, 1.07f, 0.90f, 1.09f, 0.86f, 0.88f, 0.88f, 0.83f, 0.92f, 0.93f, 0.90f, 0.92f, 0.98f, 1f, 1f, 1f };
    /// <summary>Call once the command line is read: picks the stride table for the engine that is running.</summary>
    public static void UseGaitTables() { if (Phys.On) Array.Copy(PhysStride, FreeStride, FreeStride.Length); }
    public static readonly float[] FreeAmp = Enumerable.Repeat(1f, 16).ToArray();
    public static int FreeKey(float v) => Math.Clamp((int)(v / 0.5f), 0, 15);
    static readonly Matrix4x4[] ikBones = new Matrix4x4[Skin.BoneCount];
    /// <summary>Sole points in the foot bone's frame: heel, ball, toe (as for floor contact).</summary>
    static readonly Vector3[] SolePts = { new(0, -0.10f, -0.045f), new(0, -0.10f, 0.15f), new(0, -0.095f, 0.22f) };
    public static bool FootPlanting = Environment.GetEnvironmentVariable("LB_NOPLANT") != "1";
    /// <summary>Test counters.</summary>
    public static int Plants, Lifts, Steps, StepsStretch, StepsTurn, StepsTidy;
    public static bool IKCheck = Environment.GetEnvironmentVariable("LB_IKCHECK") == "1"; public static float IKErr;
    /// <summary>True while guarded footwork is stepped by the feet themselves (the leg cycle is left out of the pose).</summary>
    public bool SteppedFootwork => FootPlanting && GuardFootwork && State is FState.Move or FState.Stagger or FState.Block or FState.Idle && Pos.Y <= 0.01f;
    /// <summary>Set by the gait each frame: standing or moving in a guard (footwork), not walking or running freely.</summary>
    public bool GuardFootwork = true;
    /// <summary>Running with the guard up (the gait's last choice between that and footwork).</summary>
    public bool GuardRuns;

    Vector3 feetPos; float feetPosT = -9;
    readonly Vector3[,] drawnSole = new Vector3[2, 3]; readonly float[] drawnYaw = new float[2]; float drawnT = -9;
    /// <summary>Height of the lowest point of this foot's sole over the floor, as last drawn.</summary>
    float SoleHeight(int s) => Time - drawnT > 0.1f ? 0 : MathF.Min(drawnSole[s, 0].Y, MathF.Min(drawnSole[s, 1].Y, drawnSole[s, 2].Y)) - Pos.Y;
    /// <summary>The feet as this step leaves them drawn, after every solver has had them: what the next step's
    /// footwork starts from (a foot is set down, held or let go from where it is - not from where the footwork alone
    /// last had it).</summary>
    public void RecordFeet()
    {
        RecordStepEnd();
        if (!hasBones) return;
        for (int s = 0; s < 2; s++)
        {
            var m = Bones[s == 0 ? Skin.LFoot : Skin.RFoot];
            for (int i = 0; i < 3; i++) drawnSole[s, i] = Vector3.Transform(SolePts[i], m);
            var f = Vector3.TransformNormal(Vector3.UnitZ, m); drawnYaw[s] = MathF.Atan2(f.X, f.Z);
        }
        drawnT = Time;
        RecordInertia(poseDt);
        RagRecord();
    }
    /// <summary>The foot goes from where it was last drawn to where the animation has it, over t seconds.</summary>
    static void BeginRelease(Plant pl, float t)
    {
        pl.R0 = pl.Shown; pl.R0y = pl.HasShown ? pl.ShownY : 0; pl.RYaw = pl.ShownYaw; pl.RT = t; pl.W = 1; pl.Mode = FootMode.Free;
    }
    static float YawOf(Quaternion q) { var f = Vector3.Transform(Vector3.UnitZ, q); return MathF.Atan2(f.X, f.Z); }
    static float Smooth01(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>
    /// Sets the body's height for this step, before the blow's reach and the feet are solved, so that all of them work
    /// on the body where it will be drawn. (With the physical limits on.)
    ///
    /// A standing pose used to be set on the floor by its lowest point, whatever that was, afterwards and every time it
    /// was measured. That is right while a foot stands, and wrong in two ways:
    ///  - no flight: with both feet off the floor (a fast walk's or slow run's change of feet, a hop back from a blow)
    ///    the body was pulled down onto the lower swinging foot, which then went along the floor at speed;
    ///  - no reach: hips lowered so that a leg could reach a foot left far out were raised again by the same rule -
    ///    the leg stayed too short and its foot was dragged.
    /// Here the height is decided once: the pose's own height over the floor; held (sinking 0.3 m/s at most) while no
    /// foot is planted and the body travels; less what the planted feet need the hips to come down. The pose is then
    /// marked as placed (Ground = 2: nothing moves it again) and the feet are kept off and on the floor by their legs.
    /// </summary>
    void PlaceBody(float dt)
    {
        placedRun = Pose.Ground == 1 && RunFlight > 0.5f && (LegsRun || State is FState.Move or FState.Idle);
        bodyPlaced = FootPlanting && (Pose.Ground == 0 || placedRun) && Pose.Upright > 0.5f && Pos.Y <= 0.01f && MathF.Abs(Pose.LeanF) < 45
                     && State is not (FState.Fall or FState.Down or FState.GetUp or FState.KO or FState.Falling or FState.Grabbed);
        if (!bodyPlaced) { hipDrop = hipDropWant = hipVel = 0; heldOffT = -9; return; }
        float off = Rig.GroundOffset(Pose, Look);
        if (Pose.Ground == 0)
        {
            bool support = false;
            foreach (var pl in plants) if (pl.Mode == FootMode.Planted && pl.W > 0.5f) support = true;
            if (support || U.Flat(Vel + Knock).Length() < 1.0f * Scale || Time - heldOffT > 0.4f) { if (support || Time - heldOffT > 0.4f) heldOffT = support ? Time : -9; heldOff = off; }
            else { heldOff = MathF.Max(off, heldOff - 0.3f * dt); off = heldOff; }
        }
        // the hips: towards what the feet asked for on the last step, without a jolt (a critically damped spring,
        // settling in about a fifth of a second). Not in a run: its pose is only ever raised onto the floor, and its
        // standing leg is the animation's own.
        if (placedRun) hipDropWant = 0;
        float x = hipDrop - hipDropWant, w0 = 14f;
        hipVel += (-2 * w0 * hipVel - w0 * w0 * x) * dt; hipDrop = Math.Clamp(hipDrop + hipVel * dt, 0, 0.25f);
        if (hipDrop <= 0 && hipVel < 0) hipVel = 0;
        hipDropWant = 0;
        Pose.Bob += off - hipDrop; Pose.Ground = 2;
    }
    bool bodyPlaced, placedRun; float hipVel;

    void PlantFeet(float dt)
    {
        var reachIK = Phys.On ? Pose.IK : null;       // what the blow's reach has set (arms, or the kicking leg)
        Pose.IK = null;
        PlantFeetCore(dt);
        if (reachIK == null) return;
        var ik = Pose.IK ?? new LegIK();
        ik.LUp = reachIK.LUp; ik.LFore = reachIK.LFore; ik.LAW = reachIK.LAW; ik.RUp = reachIK.RUp; ik.RFore = reachIK.RFore; ik.RAW = reachIK.RAW;
        // (a kicking leg still coming off its plant: the two solves are blended by what is left of the plant, so the
        // foot is handed over, not jumped, from where it stood to where the kick has it)
        if (reachIK.LW > 0)
        {
            float wp = ik.LW;
            ik.LThigh = Quaternion.Normalize(Quaternion.Slerp(reachIK.LThigh, ik.LThigh, wp)); ik.LShin = Quaternion.Normalize(Quaternion.Slerp(reachIK.LShin, ik.LShin, wp));
            ik.LFoot = Quaternion.Normalize(Quaternion.Slerp(reachIK.LFoot, ik.LFoot, wp)); ik.LW = MathF.Max(reachIK.LW, wp);
        }
        if (reachIK.RW > 0)
        {
            float wp = ik.RW;
            ik.RThigh = Quaternion.Normalize(Quaternion.Slerp(reachIK.RThigh, ik.RThigh, wp)); ik.RShin = Quaternion.Normalize(Quaternion.Slerp(reachIK.RShin, ik.RShin, wp));
            ik.RFoot = Quaternion.Normalize(Quaternion.Slerp(reachIK.RFoot, ik.RFoot, wp)); ik.RW = MathF.Max(reachIK.RW, wp);
        }
        Pose.IK = ik;
    }

    void PlantFeetCore(float dt)
    {
        // (a running stride's flight phase marks the pose as off the floor - the body is not pulled down onto the lower
        // foot - and so the feet were never planted in a run at all: the standing foot hung 1-3 cm above the floor and
        // drifted. With the limits on, a run's standing foot is planted like any other.)
        bool runStride = Phys.On && placedRun;
        bool ok = Phys.On ? bodyPlaced : FootPlanting && Pose.Ground == 0 && Pose.Upright > 0.5f && Pos.Y <= 0.01f && MathF.Abs(Pose.LeanF) < 45
                  && State is not (FState.Fall or FState.Down or FState.GetUp or FState.KO or FState.Falling or FState.Grabbed);
        if (!ok) { foreach (var pl in plants) { pl.Mode = FootMode.Free; pl.W = 0; pl.HasShown = false; pl.HasSole = false; pl.MustStep = false; } hipDrop = 0; hipVel = 0; return; }
        // a captured blow brings its own footwork (the step-in, the pivot on the ball of the foot): the feet follow
        // it rather than being pinned and re-stepped against it, which shook the legs through every punch and kick
        bool capturedBlow = State == FState.Attack && Atk != null && Clips.Moves.ContainsKey(Atk.Kind) && Pose.C != null;
        // With the physical limits: a foot the blow's capture leaves on the floor stays where it stands (the capture
        // was made on the spot - here the body also travels, and free feet slid along under it, 87 % of the time);
        // only the leg the capture lifts (a kick, a step) follows it. No new steps are taken against the capture
        // (that shook the legs) - except while the blow waits, cocked, for the body to step into range.
        bool blow = capturedBlow, blowSteps = blow && (AtkPace <= 0 || new Vector2(Vel.X, Vel.Z).Length() > 0.5f * Scale);
        if (Phys.On) capturedBlow = false;
        if (Phys.On && LegsRun) { blow = false; blowSteps = false; }      // the legs are a run's: the run's rules
        bool freeGait = Phys.On && !OverClose && !SteppedFootwork && !blow && (LegsRun || State is FState.Move or FState.Idle or FState.Watch or FState.Spectate or FState.Taunt or FState.Victory);

        // the animated pose, placed on the floor as it will be drawn (body space: feet's floor at y = 0, unit scale)
        // The hips come down to let the legs reach where the feet stand: a long stride, feet left apart by a turn or
        // a push. (The pose's own height is for its own feet; with the feet planted elsewhere the legs were too
        // short - the standing foot hung in the air at the end of a straight leg and the body rode on the stepping one.)
        // (PlaceBody does it, before the blow's reach is solved; here the body is already where it will be drawn.)
        if (!Phys.On) { hipDrop = 0; hipDropWant = 0; }
        var fk = Pose; fk.Bob += Rig.GroundOffset(fk, Look);
        Rig.Measure(fk, Look, ikBones);
        var toWorld = Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateRotationY(Facing) * Matrix4x4.CreateTranslation(Pos);
        Matrix4x4.Invert(toWorld, out var toBody);
        var qPelvis = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(ikBones[Skin.Pelvis]));
        var vel = new Vector3(Vel.X, 0, Vel.Z);
        bool feetPosOk = Time - feetPosT < 0.05f;
        if (State == FState.Stagger || Knock.LengthSquared() > 0.04f) vel += new Vector3(Knock.X, 0, Knock.Z);
        float speed = vel.Length();
        LegIK res = null;

        // which foot leads a step: the one on the side the body travels to (forward: the front foot; back: the rear)
        int lead = -1;
        if (speed > 0.15f)
        {
            float best = float.MinValue;
            for (int s = 0; s < 2; s++)
            {
                var piv = Vector3.Transform(Vector3.Transform(SolePts[1], ikBones[s == 0 ? Skin.LFoot : Skin.RFoot]), toWorld);
                float along = Vector3.Dot(piv - Pos, vel / speed);
                if (along > best) { best = along; lead = s; }
            }
        }

        // how far the leading foot is from where it belongs (the trailing foot follows once the lead has stepped)
        float leadFar = 0;
        if (lead >= 0 && plants[lead].Mode == FootMode.Planted)
        {
            var lm = ikBones[lead == 0 ? Skin.LFoot : Skin.RFoot];
            var lh = Vector3.Transform(Vector3.Transform(SolePts[plants[lead].Pivot], lm), toWorld);
            leadFar = U.FlatDist(lh, plants[lead].Anchor);
        }
        var farOf = new float[2];
        for (int s = 0; s < 2; s++)
            if (plants[s].Mode == FootMode.Planted)
            {
                var fm = ikBones[s == 0 ? Skin.LFoot : Skin.RFoot];
                farOf[s] = U.FlatDist(Vector3.Transform(Vector3.Transform(SolePts[plants[s].Pivot], fm), toWorld), plants[s].Anchor);
            }
        for (int s = 0; s < 2; s++)
        {
            var pl = plants[s]; var other = plants[1 - s]; float farOther = farOf[1 - s];
            if (pl.Mode != FootMode.Planted) pl.Heel = 0;
            if (pl.Mode != FootMode.Swing) pl.IsOver = false;
            if (Phys.On && Phys.NoSlip)
            {
                pl.HasSole = feetPosOk && Time - drawnT < 0.05f + dt && U.FlatDist(drawnSole[s, 1], Pos) < 2.5f * Scale;
                if (pl.HasSole) for (int i = 0; i < 3; i++) pl.SoleW[i] = drawnSole[s, i];
                if (pl.HasSole && pl.HasBall && LegLag(s) != Vector3.Zero) pl.BallW = pl.SoleW[1];
            }
            int fb = s == 0 ? Skin.LFoot : Skin.RFoot, tb = s == 0 ? Skin.LThigh : Skin.RThigh;
            var mF = ikBones[fb];
            var qF = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(mF));
            float fkYaw = Facing + YawOf(qF);
            int low = 0; float lowY = float.MaxValue;
            for (int i = 0; i < 3; i++) { float y = Vector3.Transform(SolePts[i], mF).Y; if (y < lowY) { lowY = y; low = i; } }
            float h = lowY + hipDrop;                         // the animated sole's height above the floor (body units; the pose's own, before the hips came down)
            var H = ikBones[tb].Translation;
            Vector3 HomeW(int pivot) { var w = Vector3.Transform(Vector3.Transform(SolePts[pivot], mF), toWorld); w.Y = Pos.Y; return w; }
            // how the animated foot moves (world): a foot sweeping or rising is in the air, a still one is standing
            var fkNow = Vector3.Transform(Vector3.Transform(SolePts[1], mF), toWorld); fkNow.Y += hipDrop * Scale;
            var fkV = pl.HasPrev && dt > 0 ? (fkNow - pl.PrevFk) / dt : Vector3.Zero;
            var modeBefore = pl.Mode;
            // The animation can put a foot somewhere else from one step to the next (a walk's pose gives way to a
            // standing guard when he stops; a blow's capture begins). A foot the animation has would be there at once -
            // half a metre in one step. It goes there on a small step of its own instead (see BeginRelease).
            bool jumped = false;
            if (Phys.On && pl.HasPrev && dt > 0 && feetPosOk)
            {   // (a jump is a change of 8 cm in what the foot moves per step - 290 m/s^2 - not just a fast foot: a
                // roundhouse's foot goes 20 cm in a step and is no jump. Never the leg that is kicking.)
                var rel = fkNow - pl.PrevFk - (Pos - feetPos); rel.Y = 0;
                bool kickLeg = blow && Clips.Contact(Atk, out var kst0) && (kst0.Limb == Limb.LFoot && s == 0 || kst0.Limb == Limb.RFoot && s == 1);
                jumped = !kickLeg && pl.HasRel && rel.Length() > 0.10f * Scale && (rel - pl.PrevRel).Length() > 0.08f * Scale;
                pl.PrevRel = rel; pl.HasRel = true;
            }
            else pl.HasRel = false;
            if (jumped)
            {
                if (pl.Mode == FootMode.Free)
                {
                    if (!(pl.W > 0.001f && pl.HasShown)) { pl.Pivot = 1; pl.Shown = pl.PrevFk; pl.Shown.Y = Pos.Y; pl.ShownY = MathF.Max(0, (pl.PrevFk.Y - Pos.Y) / Scale); for (int i = 0; i < 3; i++) pl.ShownPt[i] = pl.ShownY; pl.ShownYaw = pl.PrevYaw; pl.HasShown = true; }
                    BeginRelease(pl, Math.Clamp(U.FlatDist(pl.Shown, fkNow) / (5f * Scale), 0.10f, 0.22f));
                }
                fkV = Vector3.Zero;
            }
            var prevFk = pl.PrevFk; bool hadPrev = pl.HasPrev;
            pl.PrevFk = fkNow; pl.HasPrev = true; pl.PrevYaw = fkYaw;
            // calibrate free walking / running: an animated foot standing on the floor should not move
            if (Calibrate && !SteppedFootwork && State == FState.Move && h < 0.01f && speed > 0.3f && fkV.Y < 0.1f && pl.Mode == FootMode.Planted)
            {
                float back = -Vector3.Dot(new Vector3(fkV.X, 0, fkV.Z), vel / speed);
                float ratio = Math.Clamp((speed + back) / speed, 0.5f, 2.5f);
                int key = FreeKey(speed / MathF.Max(0.6f, Scale));
                float k = 1 - MathF.Exp(-dt / 0.5f);
                // a cycle too slow (the standing foot dragged forward) first quickens up to a natural cadence, then
                // the legs swing further instead (longer strides, as running faster does)
                if (ratio < 1 && FreeStride[key] <= (Phys.On ? 0.51f : 0.86f)) FreeAmp[key] = Math.Clamp(FreeAmp[key] / MathF.Pow(ratio, k), 1f, 1.9f);
                else if (ratio > 1 && FreeAmp[key] > 1.001f) FreeAmp[key] = Math.Clamp(FreeAmp[key] / MathF.Pow(ratio, k), 1f, 1.9f);
                else FreeStride[key] = Math.Clamp(FreeStride[key] * MathF.Pow(ratio, k), Phys.On ? 0.5f : 0.85f, 1.9f);
            }
            float fkFlat = new Vector2(fkV.X - vel.X, fkV.Z - vel.Z).Length();   // relative to the body
            float fkWorld = new Vector2(fkV.X, fkV.Z).Length();                  // over the ground
            // a stance can leave a foot hovering a few cm (the other foot is the lowest point): it stands on the floor
            bool settles = h < 0.065f && fkV.Y < 0.15f && fkFlat < 0.6f;
            // running freely: a stride has a flight phase - a foot is down only from the animation's touchdown to its
            // toe-off (~0.2-0.3 s), never caught early while it comes down, nor held after it leaves
            bool running = !SteppedFootwork && speed > 2.2f * Scale;
            if (running) settles = false;

            // (the leg that delivers a kick goes with the capture from the start, as it always did)
            bool kicking = blow && Phys.On && Clips.Contact(Atk, out var kst) && (kst.Limb == Limb.LFoot && s == 0 || kst.Limb == Limb.RFoot && s == 1)
                           || Phys.On && (ReachLegs & (1 << s)) != 0;   // ...and until the reach has let go of it
            if (capturedBlow || kicking) { if (pl.Mode != FootMode.Free) { pl.Mode = FootMode.Free; Lifts++; } }
            else if (Phys.On && StepOverFoot(s, pl, other, qF, HomeW(1), fkYaw, pl.HasSole ? pl.SoleW[1] : fkNow)) { pl.UpWas = pl.Up; if (pl.Mode == FootMode.Planted) pl.Up = MathF.Max(0, pl.Up - dt); }
            else
            switch (pl.Mode)
            {
                case FootMode.Free:
                    // walking / running freely the cycle's foot is standing only when it is down AND still on the
                    // ground (in the world): a swinging foot passes within 1.5 cm of the floor too, and was being
                    // planted in mid-swing, then stepped again from there
                    if ((!Phys.On || pl.W <= 0.001f) && (freeGait && speed > 0.15f ? pl.CanPlant && h < (running ? 0.05f : 0.02f) && fkV.Y < 0.3f && fkWorld < 1.3f * speed + 0.5f : h < 0.015f || settles))
                    {   // the animated foot touches down: plant it where it is shown now (no jump while easing back)
                        var fkP = HomeW(low);
                        var at = pl.HasShown && pl.W > 0.01f ? Vector3.Lerp(fkP, pl.Shown, pl.W) : fkP;
                        // (a foot that is being held off another man's leg is set down where it is, not inside him)
                        if (Phys.On && Phys.LimbGuard) at += LegHeldOff(s);
                        if (Phys.On) at += LegLag(s);      // (...and one still on its way, where it has got to)
                        at.Y = Pos.Y;
                        if (Phys.On && Phys.NoSlip && pl.HasSole)
                        {   // The foot is put down where it is. If it is not there - a kick's leg still coming down as the
                            // next movement begins, a foot that some other part of the step has elsewhere - it goes
                            // there first, through the air (it used to be on the floor at its new place in one step).
                            // (against where the movement itself had this foot a step ago - a stride's foot coming in is
                            // where the stride has it, and is simply set down)
                            var was = pl.SoleW[low]; float upWas = (was.Y - Pos.Y) / Scale;
                            var gone = pl.SoleW[1] - prevFk; float offWas = U.Flat(gone).Length();
                            if (hadPrev && !jumped && (offWas > 0.04f * Scale || gone.Y > 0.05f * Scale))
                            {
                                offWas = U.FlatDist(was, at);
                                pl.Pivot = low; pl.Shown = was; pl.Shown.Y = Pos.Y; pl.ShownY = MathF.Max(0, upWas); pl.ShownYaw = drawnYaw[s]; pl.HasShown = true;
                                for (int i = 0; i < 3; i++) pl.ShownPt[i] = MathF.Max(0, (pl.SoleW[i].Y - Pos.Y) / Scale);
                                BeginRelease(pl, Math.Clamp(MathF.Max(offWas, upWas * Scale) / (9f * Scale), 0.06f, 0.22f));
                                break;
                            }
                        }
                        // (a running stride's foot comes in ahead of the body, a few cm up, at the end of a straight
                        // leg: put on the floor there it is further than the leg reaches - it was planted, let go and
                        // planted again in three steps, shaking the leg at every stride. It is planted when the leg
                        // can hold it.)
                        if (freeGait && running && speed > 0.15f
                            && (Vector3.Transform(at, toBody) - Vector3.Transform(SolePts[low], qF) - H).Length() > (Rig.Thigh + Rig.Shin) * 0.985f) break;
                        pl.Anchor = at;
                        pl.Anchor = Game.I.OffFloorBodies(this, pl.Anchor);      // never put down in a man lying there
                        pl.Pivot = low; pl.Yaw = fkYaw; pl.Mode = FootMode.Planted; pl.OffT = 0; pl.H0 = h; Plants++;
                        // (the height the point it now stands on was drawn at - not the one it turned on before: a
                        // running foot comes down heel first with the toes up, and taking the ball's height for
                        // the heel's lifted the foot 5 cm for one step at every touchdown - the knee jerk of a run)
                        // (...and no higher than the movement has it now: a foot that was coming down goes on coming down in
                        // the step it is caught - held for that step at the height it had, the leg was 1-2 cm short and the
                        // knee jerked 15 degrees at every touchdown of a run)
                        pl.Up = Phys.On ? (Phys.NoSlip && pl.HasSole ? MathF.Max(0, MathF.Min((pl.SoleW[low].Y - Pos.Y) / Scale, h)) : pl.HasShown ? MathF.Max(0, pl.ShownPt[low]) : MathF.Max(0, h)) : 0;
                        pl.UpWas = pl.Up;
                    }
                    break;
                case FootMode.Planted:
                {
                    pl.UpWas = pl.Up;
                    pl.Up = MathF.Max(0, MathF.Min(pl.Up - 1.0f * dt, h));
                    // (the stride has lifted its foot: let it go. Measured from the floor, not from the height it was caught
                    // at - a running foot is caught 4-5 cm up, and was then held until the stride's foot was 6 cm up and
                    // half a metre ahead)
                    if (h > (Phys.On && freeGait ? MathF.Min(pl.H0, 0.01f) : pl.H0) + (running ? 0.015f : 0.035f) && fkV.Y > 0.05f
                        // (...not while the other foot is still up: the lift waits until that one is down)
                        && !(Phys.On && Phys.OneFootDown && !freeGait && speed < 2.5f * Scale && (other.Mode == FootMode.Swing || other.Mode == FootMode.Free && SoleHeight(1 - s) > 0.012f * Scale)))
                    { pl.Mode = FootMode.Free; Lifts++; break; }
                    var home = HomeW(pl.Pivot);
                    float far = U.FlatDist(home, pl.Anchor);
                    if (freeGait && speed > 0.15f)
                    {   // the cycle has begun this foot's swing: it has gone ahead of where it stood, or is moving over
                        // the ground again. Let it go with the cycle (it is never stepped a second time by the planner)
                        float ahead = Vector3.Dot(home - pl.Anchor, vel / speed);
                        // (not in the first steps after it has come down: at heel strike the cycle's foot is still
                        // slowing, and a foot planted, let go and planted again in three steps shook the leg at every stride)
                        if (fkWorld > 1.6f * speed + 0.8f && pl.PlantedFor > 0.07f) { pl.Mode = FootMode.Free; pl.CanPlant = false; Lifts++; break; }
                        // or the body has gone on over it as far as the leg reaches: let go just before the knee locks
                        var reachNow = Vector3.Transform(pl.Anchor, toBody) - Vector3.Transform(SolePts[pl.Pivot], Quaternion.CreateFromAxisAngle(Vector3.UnitY, Phys.On ? U.Wrap(pl.Yaw - fkYaw) : 0) * qF) - H;
                        if (running && reachNow.Length() > (Rig.Thigh + Rig.Shin) * 0.992f) { pl.Mode = FootMode.Free; pl.CanPlant = false; Lifts++; break; }
                    }
                    if (Phys.On)
                    {   // a leg twists about 45 degrees at the hip, no more: a body that turns further over a standing foot
                        // turns that foot with it, about the point it stands on (ball, toe or heel), until it steps
                        float tw = U.Wrap(pl.Yaw - fkYaw);
                        if (MathF.Abs(tw) > 0.85f)
                        {
                            pl.Yaw = fkYaw + MathF.Sign(tw) * 0.85f;
                        }
                    }
                    float turn = MathF.Abs(U.Wrap(pl.Yaw - fkYaw));
                    // (the foot as it stands: turned by its own yaw, which under a turning body is far from the animation's)
                    var qStand = Phys.On ? Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, U.Wrap(pl.Yaw - fkYaw)) * qF) : qF;
                    var ankNeed = Vector3.Transform(pl.Anchor, toBody) - Vector3.Transform(SolePts[pl.Pivot], qStand);
                    // (a straight standing leg is already at full length: only reaching further than the animation counts)
                    float needD = (ankNeed - H).Length();
                    bool stretch = needD > (Rig.Thigh + Rig.Shin) * 0.999f && needD > (mF.Translation - H).Length() + 0.015f;
                    pl.AtReach = needD > (Rig.Thigh + Rig.Shin) * 0.985f;
                    if (Phys.On && pl.Dragged) { stretch = true; pl.StretchSettled = false; }      // it is being dragged: it has to step
                    float fkLen = (mF.Translation - H).Length();
                    if (pl.StretchSettled && (speed > 0.15f || MathF.Abs(fkLen - pl.StretchFk) > 0.03f)) pl.StretchSettled = false;
                    if (stretch && pl.StretchSettled) stretch = false;        // a step would land it just the same: it was stepping on the spot forever
                    // how far a foot may be left behind before it is stepped: short steps in a guard, longer otherwise
                    // standing in a guard, a foot is re-set only when the stance has really drifted (a turn to face
                    // someone, a push): people let the body twist and sway over planted feet by 10-15 cm before they
                    // move a foot; re-setting at 9 cm had the feet shuffling every 0.3-0.5 s - the legs looked shaky
                    bool standing = speed < 0.15f && State is FState.Idle or FState.Block;
                    float thr = (SteppedFootwork ? (standing ? 0.16f : 0.09f + 0.05f * speed) : running ? 0.35f : 0.22f) * Scale;
                    pl.OffT = far > 0.05f * Scale ? pl.OffT + dt : 0;
                    bool tidy = speed < 0.15f && pl.OffT > 1.2f && far > 0.11f * Scale;   // standing: put the stance back (not for a few cm)
                    // a man has come down on the foot's place (or the body was pushed over him): step off him
                    bool onBody = Game.I.FloorBodyDepth(this, pl.Anchor) > 0.02f;
                    bool need = far > thr || turn > (standing ? 0.75f : 0.6f) || stretch || tidy || onBody;
                    if (freeGait && speed > 0.15f)
                    {   // the cycle does the stepping; a foot it has left further behind than the leg reaches is let go
                        if (stretch && pl.PlantedFor > 0.07f) { pl.Mode = FootMode.Free; Lifts++; break; }
                        need = onBody;
                    }
                    if (Phys.On && blow)
                    {   // through a blow: stand, pivot on the ball of the foot with the hips; step only while stepping in
                        pl.Yaw = fkYaw;
                        // (...or when the body has gone on so far that the leg cannot hold the foot: then it steps, to
                        // where the body is going. It used to be let go to follow the capture - sliding under the body
                        // until it was set down again - while the hips sank as much as 22 cm to keep hold of it: blows
                        // thrown on the move came in a hand's breadth low.)
                        if (!blowSteps) need = stretch && far > 0.2f * Scale;
                    }
                    if (standing && Time - lastStepT < 0.6f && !stretch && far < thr * 1.6f && !onBody) need = false;   // not one step on another's heels
                    // one foot at a time (unless the body is falling off it); moving, the leading foot first
                    // (steps alternate - lead, then the trailing foot restoring the stance, then lead again; from a
                    // standstill the foot on the side of travel goes first)
                    bool fresh = Time - lastStepT > 0.45f;
                    bool mayGo = other.Mode != FootMode.Swing && (fresh ? (lead < 0 || lead == s || leadFar < thr) : lastStepFoot != s || farOther < thr * 0.7f);
                    // (a foot its leg can no longer hold goes at once, whatever the other foot is doing: both in the air for
                    // a moment is a hop; the other way it was dragged)
                    bool mustGo = Phys.On && Phys.NoSlip && pl.MustStep;
                    pl.MustStep = false;
                    // (walking or running freely the cycle does the stepping: the foot is let go to it)
                    if (mustGo && freeGait && speed > 0.15f) { pl.Mode = FootMode.Free; Lifts++; break; }
                    if (mustGo) need = true;
                    // (one foot carries him: this one does not leave the floor while the other is off it - stepping, on
                    // its way down, or kicking - unless its leg can no longer hold it, heel up and all)
                    bool otherUp = other.Mode == FootMode.Swing || Phys.OneFootDown && other.Mode == FootMode.Free && SoleHeight(1 - s) > 0.012f * Scale;
                    if (Phys.On && Phys.OneFootDown && otherUp && !mustGo && speed < 2.5f * Scale) need = false;
                    if (need && (Phys.On ? (mustGo || !otherUp || (stretch && State == FState.Stagger && speed > 2.2f * Scale) || (pl.Dragged || pl.AtReach && stretch) && other.U > other.T * 0.55f) && (mayGo || stretch || mustGo || far > thr * 1.3f || onBody) : mayGo || stretch || far > thr * 2.5f))
                    {
                        pl.Mode = FootMode.Swing; pl.S0 = pl.Anchor + (HomeW(1) - HomeW(pl.Pivot)); pl.Pivot = 1; pl.Y0 = pl.Yaw; pl.U = 0; pl.Up0 = 0; pl.HasLand = false;
                        // (from the ball of the foot as it is drawn, not as the animation would have the foot lie: the
                        // two differ by the foot's pitch, and the step began with a 10 cm jump)
                        if (Phys.On && pl.HasBall) { pl.S0 = pl.BallW; pl.Up0 = MathF.Max(0, (pl.BallW.Y - Pos.Y) / Scale); pl.S0.Y = Pos.Y; }
                        // (with the limits: quicker steps the faster he goes - at 1.8 m/s a step every 0.22 s left the
                        // standing leg at full stretch, its foot dragged for a tenth of a second before its turn came)
                        pl.T = Phys.On ? Math.Clamp(0.27f - 0.055f * speed, 0.13f, 0.27f) : Math.Clamp(0.28f - 0.035f * speed, 0.16f, 0.28f);
                        pl.Arc = MathF.Min(0.09f, 0.035f + 0.012f * speed) * Scale;
                        if (Phys.On && Phys.StepOver)
                        {   // (over what lies in its way - an arm, a leg of a man on the floor)
                            float over = Game.I.FloorTopBetween(this, pl.S0, SwingTarget(pl, HomeW(1), vel));
                            if (over > 0 && over < 0.45f * Scale) { pl.Arc = over + 0.05f * Scale; pl.IsOver = true; pl.T = MathF.Max(pl.T, 0.24f); }
                        }
                        lastStepFoot = s; lastStepT = Time;
                        if (PlantLog != null && Name == PlantLog) PlantTrace.Add($"{EngineLog.SimT:0.000} STEP {(s == 0 ? 'L' : 'R')} far={far:0.000} thr={thr:0.000} turn={turn:0.00} stretch={stretch} tidy={tidy} speed={speed:0.00} knock={Knock.Length():0.00} vel={Vel.Length():0.00}");
                        Steps++; if (stretch) StepsStretch++; else if (turn > 0.6f) StepsTurn++; else if (tidy) StepsTidy++;
                        pl.StepForStretch = stretch;
                    }
                    break;
                }
                case FootMode.Swing:
                    // (with the limits on the step is carried right to its end - the frame it reaches the floor - before the
                    // foot counts as standing: it used to be cut a frame short, 1 cm up and still moving, and crept home)
                    // (the foot he is standing on is at the end of the leg's reach: this one comes down at once - a short
                    // quick step - so that the other can follow, rather than the standing leg being dragged or left hanging)
                    float du = Phys.On && other.Mode == FootMode.Planted && other.AtReach ? dt * 1.6f : dt;
                    bool lastFrame = Phys.On && pl.U < pl.T && pl.U + du >= pl.T;
                    pl.U = lastFrame ? pl.T : pl.U + du;
                    if (h > 0.08f && fkV.Y > 0.05f && !SteppedFootwork && !pl.IsOver) { pl.Mode = FootMode.Free; break; }
                    if (pl.U >= pl.T && !lastFrame)
                    {
                        pl.Anchor = Phys.On && pl.HasLand ? pl.Land : SwingTarget(pl, HomeW(pl.Pivot), vel); if (Phys.On) pl.Anchor += LegLag(s); pl.Anchor.Y = Pos.Y;
                        if (!(Phys.On && pl.HasLand)) pl.Anchor = Game.I.OffFloorBodies(this, pl.Anchor);
                        pl.Yaw = Phys.On && pl.HasLand ? pl.ShownYaw : fkYaw; pl.Mode = FootMode.Planted; pl.OffT = 0; pl.H0 = h; pl.Up = 0; Plants++;
                        if (pl.StepForStretch && speed < 0.15f) { pl.StretchSettled = true; pl.StretchFk = (mF.Translation - H).Length(); }
                        pl.StepForStretch = false;
                    }
                    break;
            }
            // (with the limits on a foot is planted where it is shown, so it is held there from that step on: eased in
            // over 4 steps it went on moving with the animation, on the floor, for those steps)
            // (...over the time a foot needs to get there: a foot let go a metre behind where its stride now is used to
            // cover that in three steps, at 20 m/s)
            if (Phys.On && pl.Mode == FootMode.Free && modeBefore != FootMode.Free)
                BeginRelease(pl, Math.Clamp((pl.HasShown ? U.FlatDist(pl.Shown, fkNow) : 0) / (9f * Scale), running ? 0.05f : 0.10f, 0.22f));
            pl.W = pl.Mode == FootMode.Free ? MathF.Max(0, pl.W - dt / (Phys.On ? pl.RT : running ? 0.04f : 0.10f)) : Phys.On ? 1 : MathF.Min(1, pl.W + dt / (running ? 0.03f : 0.07f));
            // (lifted clear, or seen swinging over the ground: it may be planted again when it comes down. A slow walk's
            // swing never lifts the sole 3 cm - there the foot was let go once and never planted again: the standing
            // foot of a 0.7 m/s walk drifted along the floor at 0.35 m/s for the whole of every stance)
            if (h > 0.03f || !freeGait || speed < 0.15f || pl.Mode == FootMode.Free && fkWorld > 1.3f * speed + 0.5f) pl.CanPlant = true;
            // (a foot the animation has is left to it - unless the hips have come down: then its leg keeps it at the
            // height the animation meant, not that much lower, in the floor)
            // No foot travels over the floor while it is on it. A foot the movement leaves on the floor and carries along
            // (a stance the cycle did not catch, a blow's capture travelling with the body, a body turned or pushed over
            // a foot that was never set down) is held where it stood if its leg can hold it there - it is standing on
            // it - and lifted clear if not: a foot that travels is in the air.
            bool slipLift = false;
            // (a foot that was in the air a step ago is landing: it is left to land)
            bool wasDown = pl.HasSole && MathF.Min(pl.SoleW[0].Y, MathF.Min(pl.SoleW[1].Y, pl.SoleW[2].Y)) - Pos.Y < 0.0065f * Scale;
            if (Phys.On && Phys.NoSlip && pl.Mode == FootMode.Free && pl.W <= 0.001f && !kicking && wasDown && feetPosOk && dt > 0 && h < 0.0065f)
            {
                float dmin = float.MaxValue; int kmin = -1;
                for (int i = 0; i < 3; i++)
                {
                    var pi = Vector3.Transform(SolePts[i], mF);
                    if (pi.Y - lowY > 0.015f) continue;
                    float d = U.Flat(Vector3.Transform(pi, toWorld) - pl.SoleW[i]).Length();
                    if (d < dmin) { dmin = d; kmin = i; }
                }
                if (kmin >= 0 && dmin > 0.25f * dt)
                {
                    var at = pl.SoleW[kmin]; at.Y = Pos.Y;
                    var need = Vector3.Transform(at, toBody) - Vector3.Transform(SolePts[kmin], qF) - H;
                    // (not a foot the walking or running cycle has just let go: that one is leaving the floor)
                    bool canHold = fkV.Y < 0.08f && need.Length() < (Rig.Thigh + Rig.Shin) * 0.985f && Game.I.FloorBodyDepth(this, at) <= 0.02f
                                   // (...nor one that is still coming in or swinging through low: the cycle sets its own feet
                                   // down - only a foot it has left standing, drifting, is caught here)
                                   && !(freeGait && speed > 0.15f && (!pl.CanPlant || fkWorld >= 0.35f * speed + 0.3f));
                    if (canHold)
                    {
                        pl.Anchor = at; pl.Pivot = kmin; pl.Yaw = fkYaw; pl.Mode = FootMode.Planted; pl.W = 1; pl.OffT = 0; pl.H0 = h; Plants++;
                        pl.Up = MathF.Max(0, (pl.SoleW[kmin].Y - Pos.Y) / Scale); pl.UpWas = pl.Up; pl.PlantedFor = 0; pl.StretchSettled = false;
                    }
                    else slipLift = true;
                }
            }
            bool bare = pl.W <= 0.001f;
            // (how much of the swing's clearance it has: come to over 40 ms, not from step to step - in slow motion the
            // foot's speed over a 3 ms step wavers, and the lift went on and off with it, twisting the knee each time)
            float liftTo = freeGait && pl.Mode == FootMode.Free ? U.Clamp01((fkWorld - 1f) / 1f) : 0;
            pl.LiftW = pl.Mode == FootMode.Planted ? 0 : pl.LiftW + Math.Clamp(liftTo - pl.LiftW, -dt / 0.04f, dt / 0.04f);
            bool swinging = freeGait && pl.Mode == FootMode.Free && speed > 0.15f && fkWorld > 1f;
            // (the leg that delivers a kick belongs to the blow's reach, solved on this same body: nothing is added here)
            if (bare)
            {
                pl.HasShown = false; pl.HasQ = false;
                if (kicking || hipDrop <= 0.001f && !(swinging && h < 0.014f) && !slipLift)
                {
                    pl.BallW = fkNow; pl.HasBall = true;
                    for (int i = 0; i < 3; i++) pl.SoleW[i] = Vector3.Transform(Vector3.Transform(SolePts[i], mF), toWorld);
                    continue;
                }
            }

            // where the foot is shown: planted at its anchor, or on its way through the air
            Vector3 pivotW; float yaw;
            if (pl.Mode == FootMode.Swing)
            {
                float u = Math.Clamp(pl.U / pl.T, 0, 1), e = Smooth01(u);
                // a foot is lifted before it travels and has stopped travelling when it is put down
                if (Phys.On) e = Smooth01((u - 0.1f) / 0.8f);
                var tgt = SwingTarget(pl, HomeW(pl.Pivot), vel);
                if (Phys.On)
                {
                    if (!pl.HasLand && e >= 0.999f) { pl.Land = Game.I.OffFloorBodies(this, tgt); pl.Land.Y = Pos.Y; pl.HasLand = true; }
                    if (pl.HasLand) tgt = pl.Land;
                }
                pivotW = Vector3.Lerp(pl.S0, tgt, e); pivotW.Y = Pos.Y + pl.Arc * (pl.IsOver ? OverArc(u) : MathF.Sin(MathF.PI * u)) + pl.Up0 * (1 - Smooth01(u / 0.4f)) * Scale;
                yaw = pl.Y0 + U.Wrap(fkYaw - pl.Y0) * e;
            }
            else if (pl.Mode == FootMode.Planted)
            {
                if (Phys.On)
                {   // further away than the leg is long: the foot is dragged over the floor to where the leg still holds it
                    // (it used to be left hanging in the air at the end of a straight leg, the body sinking onto the
                    // other, stepping foot)
                    var a0 = Vector3.Transform(pl.Anchor, toBody); var off0 = Vector3.Transform(SolePts[pl.Pivot], Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, U.Wrap(pl.Yaw - fkYaw)) * qF));
                    float L0 = (Rig.Thigh + Rig.Shin) * Phys.StandReach;
                    // A foot put down where it was shown - a centimetre or two up, at the end of a straight leg, as a
                    // walk's heel comes in - finishes coming down only as fast as its leg can follow: the hips come
                    // down for it (below). It used to be put on the floor regardless, the leg came out too short, and
                    // the foot was pulled 5 cm back toward the hip in one step - the knee jerked at every touchdown.
                    pl.UpHeld = false;
                    {
                        var dd = a0 - off0 - H; dd.Y += pl.Up;
                        float hz2 = dd.X * dd.X + dd.Z * dd.Z;
                        if (pl.Up < pl.UpWas && dd.LengthSquared() > L0 * L0 && hz2 < L0 * L0)
                        {
                            float raise = MathF.Min(-MathF.Sqrt(L0 * L0 - hz2) - dd.Y, pl.UpWas - pl.Up);
                            if (raise > 0) { pl.Up += raise; pl.UpHeld = pl.Up > 0.001f; }
                        }
                    }
                    var d0 = a0 - off0 - H; d0.Y += pl.Up;
                    pl.Dragged = false;
                    {   // The heel comes off the floor before the foot does. A standing leg at full stretch - the body gone on
                        // over it, the other foot still in the air - rolls its foot up onto the ball and the toes, which
                        // brings the ankle a hand's breadth nearer the hip. Without it the foot was dragged over the floor,
                        // or the man hopped off it, at every start from a guard.
                        float heel = 0;
                        if (Phys.NoSlip && !(freeGait && speed > 0.15f) && d0.LengthSquared() > L0 * L0 && d0.Length() > (mF.Translation - H).Length() + 0.015f)
                        {
                            var qSt = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, U.Wrap(pl.Yaw - fkYaw)) * qF);
                            if (pl.Pivot == 0)
                            {   // (from the heel onto the ball: flat on the floor, the ball is where it is)
                                var shift = Vector3.Transform(SolePts[1] - SolePts[0], qSt); shift.Y = 0;
                                a0 += shift; pl.Pivot = 1; pl.Anchor = Vector3.Transform(a0, toWorld); pl.Anchor.Y = Pos.Y;
                            }
                            var side = Vector3.Transform(Vector3.UnitX, qSt);
                            float Dist(float th)
                            {
                                var dd = a0 - Vector3.Transform(SolePts[pl.Pivot], Quaternion.Normalize(Quaternion.CreateFromAxisAngle(side, th) * qSt)) - H; dd.Y += pl.Up;
                                return dd.Length();
                            }
                            float lo = 0, hi = 0.9f;
                            if (Dist(hi) <= L0) { for (int it = 0; it < 8; it++) { float mid = (lo + hi) * 0.5f; if (Dist(mid) <= L0) hi = mid; else lo = mid; } }
                            heel = hi;
                        }
                        // (it comes up as the leg needs it, and goes down again at a foot's pace)
                        pl.Heel = heel > pl.Heel ? heel : MathF.Max(heel, pl.Heel - 5f * dt);
                        if (pl.Heel > 0.001f)
                        {
                            var qSt = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, U.Wrap(pl.Yaw - fkYaw)) * qF);
                            off0 = Vector3.Transform(SolePts[pl.Pivot], Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitX, qSt), pl.Heel) * qSt));
                            d0 = a0 - off0 - H; d0.Y += pl.Up;
                        }
                    }
                    // (only when it is further than the animation itself holds the foot: a guard that stands on a straight
                    // leg is at full length where it stands, and "dragging" that foot had it stepping on the spot five
                    // times a second)
                    if (d0.LengthSquared() > L0 * L0 && MathF.Abs(d0.Y) < L0 && d0.Length() > (mF.Translation - H).Length() + 0.015f)
                    {
                        pl.Dragged = true;
                        // (pulled along by its leg, it comes off the floor - the heel, then the toes of a trailing foot -
                        // and is stepped from there at once: it used to be dragged over the floor, sliding)
                        if (Phys.NoSlip) { pl.MustStep = true; pl.Up = MathF.Max(pl.Up, 0.012f); pl.UpWas = pl.Up; d0.Y = (a0 - off0 - H).Y + pl.Up; }
                        float hz = MathF.Sqrt(d0.X * d0.X + d0.Z * d0.Z), want = MathF.Sqrt(MathF.Max(0, L0 * L0 - d0.Y * d0.Y));
                        if (hz > 1e-4f) { var d1 = new Vector3(d0.X * want / hz, d0.Y, d0.Z * want / hz); pl.Anchor = Vector3.Transform(H + d1 + off0, toWorld); pl.Anchor.Y = Pos.Y; }
                    }
                }
                pivotW = pl.Anchor; yaw = pl.Yaw;
                if (pl.Mode == FootMode.Planted && pl.Up > 0) pivotW.Y += pl.Up * Scale;
            }
            else { pivotW = pl.HasShown ? pl.Shown : HomeW(low); yaw = fkYaw; }
            bool going = Phys.On && pl.Mode == FootMode.Free && pl.W > 0.001f;
            pl.PlantedFor = pl.Mode == FootMode.Planted ? pl.PlantedFor + dt : 0;
            if (pl.Mode != FootMode.Planted) { pl.AtReach = false; pl.Dragged = false; }
            var fkPiv = Vector3.Transform(SolePts[pl.Pivot], mF);
            var pivot = Vector3.Lerp(fkPiv + new Vector3(0, hipDrop, 0), Vector3.Transform(pivotW, toBody), pl.W);
            var qFoot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, U.Wrap(yaw - fkYaw) * pl.W) * qF);
            if (pl.Mode == FootMode.Planted) pl.Heel0 = pl.Heel; else pl.Heel = 0;
            if (Phys.On && pl.Mode == FootMode.Planted && pl.Heel > 0.001f)
                qFoot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitX, qFoot), pl.Heel) * qFoot);
            if (going)
            {   // let go: from where it stood to where the animation has it, eased, and lifted on the way by how far it
                // has to go (it is a small step, not a slide)
                float e = Smooth01(1 - pl.W);
                var r0 = Vector3.Transform(pl.R0, toBody); r0.Y = pl.R0y;
                var to = fkPiv + new Vector3(0, hipDrop, 0);
                float travel = new Vector2(r0.X - to.X, r0.Z - to.Z).Length();
                pivot = Vector3.Lerp(r0, to, e);
                pivot.Y += MathF.Min(0.035f, 0.35f * travel) * MathF.Sin(MathF.PI * e);
                qFoot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, U.Wrap(pl.RYaw - fkYaw) * (1 - e)) * qF);
                if (pl.Heel0 > 0.001f) qFoot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitX, qFoot), pl.Heel0 * (1 - e)) * qFoot);
                yaw = fkYaw + U.Wrap(pl.RYaw - fkYaw) * (1 - e);
            }
            if (pl.Mode == FootMode.Swing)
            {   // the foot rolls off the toes and lands heel first
                float u = Math.Clamp(pl.U / pl.T, 0, 1);
                float pitch = (u < 0.5f ? 18 * MathF.Sin(MathF.PI * u * 2) : -10 * MathF.Sin(MathF.PI * (u - 0.5f) * 2)) * MathF.PI / 180;
                pitch += pl.Heel0 * (1 - Smooth01(u / 0.35f));       // (the heel was already up when it left the floor)
                var side = Vector3.Transform(Vector3.UnitX, qFoot);
                qFoot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(side, pitch) * qFoot);
            }
            var ankle = pivot - Vector3.Transform(SolePts[pl.Pivot], qFoot);
            if (Phys.On && pl.Mode == FootMode.Swing)
            {   // the step's height is the clearance of the lowest part of the sole, not of the ball of the foot: with
                // the heel-first landing the heel met the floor two thirds of the way through and was dragged along it
                // (at 3-4 m/s) for the rest of the step
                float u = Math.Clamp(pl.U / pl.T, 0, 1), clear = pl.Arc * (pl.IsOver ? OverArc(u) : MathF.Sin(MathF.PI * u)) / Scale * pl.W, ly = float.MaxValue;
                for (int i = 0; i < 3; i++) ly = MathF.Min(ly, (ankle + Vector3.Transform(SolePts[i], qFoot)).Y);
                if (ly < clear) ankle.Y += clear - ly;
            }
            float clearW = 0;
            if (swinging)
            {   // the cycle's swinging foot keeps a centimetre off the floor (the captured walk, on this skeleton, skims
                // it at 2-4 mm in mid-swing - at 6 m/s that reads as a foot scuffing along the ground)
                float ly = float.MaxValue;
                for (int i = 0; i < 3; i++) ly = MathF.Min(ly, (ankle + Vector3.Transform(SolePts[i], qFoot)).Y);
                float lift = Math.Clamp(0.012f - ly, 0, 0.15f) * (Phys.On ? pl.LiftW * pl.LiftW * (3 - 2 * pl.LiftW) : U.Clamp01((fkWorld - 1f) / 1f));
                if (lift > 0) { ankle.Y += lift; clearW = Phys.On ? pl.LiftW : U.Clamp01(lift / 0.004f); }
            }
            if (Phys.On && Phys.NoSlip && pl.Mode != FootMode.Planted && !kicking && wasDown && feetPosOk && dt > 0)
            {   // (...and so does any other foot that is not standing: it does not travel within half a centimetre of the floor)
                float ly = float.MaxValue;
                for (int i = 0; i < 3; i++) ly = MathF.Min(ly, (ankle + Vector3.Transform(SolePts[i], qFoot)).Y);
                if (ly < 0.0065f)
                {
                    float dmin = float.MaxValue;
                    for (int i = 0; i < 3; i++)
                    {
                        var pi = ankle + Vector3.Transform(SolePts[i], qFoot);
                        if (pi.Y - ly > 0.015f) continue;
                        dmin = MathF.Min(dmin, U.Flat(Vector3.Transform(pi, toWorld) - pl.SoleW[i]).Length());
                    }
                    if (slipLift || dmin > 0.25f * dt) { ankle.Y += 0.012f - ly; clearW = 1; }
                }
            }
            // no part of the sole below the floor: a lower point becomes the contact the foot rolls on
            {
                int lo = pl.Pivot; float ly = float.MaxValue;
                for (int i = 0; i < 3; i++) { float y = (ankle + Vector3.Transform(SolePts[i], qFoot)).Y; if (y < ly) { ly = y; lo = i; } }
                if (ly < -0.0005f)
                {
                    ankle.Y -= ly;
                    if (pl.Mode == FootMode.Planted && lo != pl.Pivot)
                    {
                        pl.Pivot = lo;
                        var np = ankle + Vector3.Transform(SolePts[lo], qFoot);
                        pl.Anchor = Vector3.Transform(np, toWorld); pl.Anchor.Y = Pos.Y;
                    }
                }
            }
            if (Phys.On && pl.Mode != FootMode.Free && pl.W > 0.5f)
            {   // how much lower the hip would have to be for this leg (at 98 % of its length) to reach its foot
                // (a leg the animation itself holds straighter than that is left as the animation has it)
                float hz2 = (ankle.X - H.X) * (ankle.X - H.X) + (ankle.Z - H.Z) * (ankle.Z - H.Z), L1 = MathF.Max((Rig.Thigh + Rig.Shin) * 0.98f, MathF.Min((mF.Translation - H).Length(), Rig.Thigh + Rig.Shin) - 0.002f);
                float canY = hz2 < L1 * L1 ? MathF.Sqrt(L1 * L1 - hz2) : 0.35f;
                hipDropWant = Math.Clamp(MathF.Max(hipDropWant, hipDrop + (H.Y - ankle.Y) - canY), 0, blow ? 0.08f : 0.22f);
                if (pl.Mode == FootMode.Planted && pl.UpHeld) hipDropWant = Math.Clamp(MathF.Max(hipDropWant, hipDrop + pl.Up), 0, blow ? 0.08f : 0.22f);
            }
            var qT = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(ikBones[tb]));
            var (qT2, qS2) = SolveLeg(H, ankle, qT, Rig.Thigh, Rig.Shin);
            if (Phys.On)
            {   // The ankle has a range: past it the foot follows the shin (below). The foot then lies differently from
                // what the ankle was placed for - a sole point went into the floor (6 cm, under a body turning on the
                // spot) and the contact point left its place. The ankle is put where the foot, as it will lie, has its
                // sole on the floor and its contact point on its spot, and the leg solved again (twice is enough).
                for (int it = 0; it < 2; it++)
                {
                    var f0 = Quaternion.Normalize(Quaternion.Inverse(qS2) * qFoot);
                    float a0 = 2 * MathF.Acos(Math.Clamp(MathF.Abs(f0.W), 0, 1));
                    if (a0 <= 0.87f) break;
                    f0 = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, f0.W < 0 ? -f0 : f0, 0.87f / a0));
                    var qAct = Quaternion.Normalize(qS2 * f0);
                    var pv = ankle + Vector3.Transform(SolePts[pl.Pivot], qAct);
                    var dp = pivot - pv; dp.Y = 0; ankle += dp;
                    float ly2 = float.MaxValue;
                    for (int i = 0; i < 3; i++) ly2 = MathF.Min(ly2, (ankle + Vector3.Transform(SolePts[i], qAct)).Y);
                    float wantY = pl.Mode == FootMode.Planted ? pl.Up : MathF.Max(0, pivot.Y - 0.02f);
                    if (ly2 < wantY) ankle.Y += wantY - ly2; else if (pl.Mode == FootMode.Planted && ly2 > wantY + 0.0005f) ankle.Y -= ly2 - wantY;
                    (qT2, qS2) = SolveLeg(H, ankle, qT, Rig.Thigh, Rig.Shin);
                }
            }
            if (PlantLog != null && Name == PlantLog && PlantTrace.Count < 20000)
                PlantTrace.Add($"{EngineLog.SimT:0.000} {State} {(s == 0 ? 'L' : 'R')} {pl.Mode} piv={pl.Pivot} W={pl.W:0.00} reach={(ankle - H).Length() / (Rig.Thigh + Rig.Shin):0.0000} fkReach={(mF.Translation - H).Length() / (Rig.Thigh + Rig.Shin):0.0000} anchor={pl.Anchor.X:0.000},{pl.Anchor.Z:0.000} ankleY={ankle.Y:0.000} pos={Pos.X:0.0000},{Pos.Z:0.0000} face={Facing:0.0000} H={H.X:0.000},{H.Y:0.000},{H.Z:0.000} sway={Pose.SwayP:0.00}/{Pose.SwayR:0.00} bob={Pose.Bob:0.000} lean={Pose.LeanF:0.0}");
            if (IKCheck)
            {
                var got = H + Vector3.Transform(new Vector3(0, -Rig.Thigh, 0), qT2) + Vector3.Transform(new Vector3(0, -Rig.Shin, 0), qS2);
                IKErr = MathF.Max(IKErr, (got - ankle).Length() - MathF.Max(0, (ankle - H).Length() - (Rig.Thigh + Rig.Shin) * 0.9995f));
            }
            res ??= new LegIK();
            var tl = Quaternion.Normalize(Quaternion.Inverse(qPelvis) * qT2);
            var sl = Quaternion.Normalize(Quaternion.Inverse(qT2) * qS2);
            var fl = Quaternion.Normalize(Quaternion.Inverse(qS2) * qFoot);
            // the ankle has a range (dorsiflexion ~20, plantar flexion ~50, inversion / eversion ~25 degrees): past it
            // the foot follows the shin rather than the floor
            float fa = 2 * MathF.Acos(Math.Clamp(MathF.Abs(fl.W), 0, 1));
            if (fa > 0.87f) fl = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, fl.W < 0 ? -fl : fl, 0.87f / fa));
            // no joint of a planted or stepping leg turns faster than a leg can (~2000 deg/s): a sudden change of
            // plan (a re-planted pivot, a foot raised off the floor) is followed quickly, not in one frame
            if (pl.HasQ && dt > 0 && !bare)
            {
                float maxA = 2000f * MathF.PI / 180 * dt;
                tl = TurnToward(pl.PT, tl, maxA); sl = TurnToward(pl.PS, sl, maxA); fl = TurnToward(pl.PF, fl, maxA);
                // and no one-frame flick: where the plan changes (a step starting or landing, a new pivot), the leg's
                // joints follow over ~25 ms instead of in a single frame (the legs shuddered at every step)
                float k = 1 - MathF.Exp(-dt / 0.025f);
                // (a foot standing on the floor is held exactly: smoothing its leg let it trail after the body and
                // creep to its place for a tenth of a second after every step)
                if (Phys.On) k = 1;     // (every change of plan is continuous now: a plant is made where the foot is shown, a step starts where it stood and ends where it lands)
                tl = Quaternion.Normalize(Quaternion.Slerp(pl.PT, tl, k)); sl = Quaternion.Normalize(Quaternion.Slerp(pl.PS, sl, k)); fl = Quaternion.Normalize(Quaternion.Slerp(pl.PF, fl, k));
            }
            pl.PT = tl; pl.PS = sl; pl.PF = fl; pl.HasQ = !bare;
            float wv = kicking ? Smooth01(pl.W) : MathF.Max(Smooth01(pl.W), MathF.Max(clearW, U.Clamp01(hipDrop / 0.003f)));
            // (a foot being let go is where this step put it, on its way to the animation's place - not that again
            // blended with the animation's leg, which took it under the floor)
            if (Phys.On && !kicking && going) wv = 1;
            if (s == 0) { res.LThigh = tl; res.LShin = sl; res.LFoot = fl; res.LW = wv; }
            else { res.RThigh = tl; res.RShin = sl; res.RFoot = fl; res.RW = wv; }
            {
                var pv = ankle + Vector3.Transform(SolePts[pl.Pivot], qFoot);
                pl.Shown = Vector3.Transform(pv, toWorld); pl.Shown.Y = Pos.Y; pl.ShownY = MathF.Max(0, pv.Y); pl.ShownYaw = yaw; pl.HasShown = true;
                for (int i = 0; i < 3; i++) pl.ShownPt[i] = (ankle + Vector3.Transform(SolePts[i], qFoot)).Y;
                pl.BallW = Vector3.Transform(ankle + Vector3.Transform(SolePts[1], qFoot), toWorld); pl.HasBall = true;
                for (int i = 0; i < 3; i++) pl.SoleW[i] = Vector3.Transform(ankle + Vector3.Transform(SolePts[i], qFoot), toWorld);
            }
        }
        Pose.IK = res;
        feetPos = Pos; feetPosT = Time;
        if (IKCheck && State == FState.Move && Time > 0) Console.WriteLine($"FEET {Name} t={Sfx.Clock:0.00} v={speed:0.00} lead={lead} last={lastStepFoot} L {plants[0].Mode} far={farOf[0]:0.00} R {plants[1].Mode} far={farOf[1]:0.00}");
    }

    public static string PlantLog = Environment.GetEnvironmentVariable("LB_PLANTLOG");
    public static readonly List<string> PlantTrace = new();
    static Quaternion TurnToward(Quaternion from, Quaternion to, float maxAngle)
    {
        if (Quaternion.Dot(from, to) < 0) to = -to;
        float ang = 2 * MathF.Acos(Math.Clamp(Quaternion.Dot(from, to), -1, 1));
        return ang <= maxAngle || ang < 1e-5f ? to : Quaternion.Normalize(Quaternion.Slerp(from, to, maxAngle / ang));
    }

    /// <summary>Where a step lands: where the foot's home will be when it lands, plus a little further along the
    /// body's travel, so the body then moves over it.</summary>
    /// <summary>Where a stepping foot comes down: where its place under the body will be when it lands, plus as far
    /// ahead of that as it will be left behind before it is lifted again (half the next stance: with the old quarter
    /// each step landed short, the feet fell further behind every stride and then both stepped at once - a glide).</summary>
    static Vector3 SwingTarget(Plant pl, Vector3 home, Vector3 vel) => home + vel * (MathF.Max(0, pl.T - pl.U) + pl.T * (Phys.On ? 0.5f : 0.25f));

    /// <summary>Two-bone leg: thigh and shin world rotations (body space) that put the ankle at the target, the knee
    /// bending about the thigh's current hinge axis (the knee keeps pointing the way it pointed).</summary>
    static (Quaternion thigh, Quaternion shin) SolveLeg(Vector3 hip, Vector3 target, Quaternion qThigh, float lt, float ls)
    {
        var d = target - hip; float dist = d.Length();
        var D = dist > 1e-5f ? d / dist : -Vector3.UnitY;
        dist = Math.Clamp(dist, MathF.Abs(lt - ls) + 0.02f, (lt + ls) * 0.9995f);
        float cosK = Math.Clamp((lt * lt + ls * ls - dist * dist) / (2 * lt * ls), -1, 1);
        float flex = MathF.PI - MathF.Acos(cosK);                             // knee flexion
        float cosH = Math.Clamp((lt * lt + dist * dist - ls * ls) / (2 * lt * dist), -1, 1);
        float alpha = MathF.Acos(cosH);
        var X = Vector3.Transform(Vector3.UnitX, qThigh);                    // knee hinge axis
        X -= D * Vector3.Dot(X, D);
        if (X.LengthSquared() < 1e-8f) X = Vector3.Cross(D, Vector3.UnitZ);
        X = Vector3.Normalize(X);
        var u = Vector3.Transform(D, Quaternion.CreateFromAxisAngle(X, -alpha));   // hip -> knee
        var Y = -u; var Z = Vector3.Cross(X, Y);
        var m = new Matrix4x4(X.X, X.Y, X.Z, 0, Y.X, Y.Y, Y.Z, 0, Z.X, Z.Y, Z.Z, 0, 0, 0, 0, 1);
        var qT = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
        var qS = Quaternion.Normalize(qT * Quaternion.CreateFromAxisAngle(Vector3.UnitX, flex));
        return (qT, qS);
    }
}
