using System.Numerics;
using Raylib_cs;

namespace Viewwor;

public enum FState { Idle, Move, Attack, Block, Dodge, Hitstun, Stagger, Fall, Down, GetUp, KO, Falling, Entering, Spectate, Taunt, Grabbed, Watch, Victory }
public enum HitResult { Miss, Blocked, Parried, Hit, Armored, Down, KO }

/// <summary>
/// Shared body, physics, damage and animation for every character. The model is grounded:
/// hits push the body and drain balance; when balance runs out the fighter topples over.
/// Damped springs on the head and torso make every impact read differently depending on where it lands.
/// </summary>
public abstract partial class Fighter
{
    public string Name = "";
    public Vector3 Pos, MoveVel, Knock;
    /// <summary>Actual locomotion velocity: MoveVel is the intent, Vel follows it with momentum.</summary>
    public Vector3 Vel;
    public float GaitPhase, TurnRate, AccelF;
    /// <summary>How fast the direction of travel is turning (rad/s, + like Facing): the curvature of the path, which is
    /// what a body leans into - not how fast the body itself is turning (TurnRate), which can spin on the spot.</summary>
    public float PathTurn;
    float prevFacing; Vector3 prevVel; int stepIndex;
    /// <summary>A number of his own, in the order men are made: what varies from man to man varies the same way in every
    /// run of a seeded fight (an object's hash code does not).</summary>
    public readonly int Id = ++made; static int made;
    bool turnKnown; Vector3 turnPos;
    protected virtual float Accel => 11f;
    protected virtual float Decel => 15f;
    /// <summary>Guard up and footwork (true) or relaxed free movement (false).</summary>
    public virtual bool CombatStance => true;
    public float VelY, Facing, Radius = 0.4f, Scale = 1f;
    public float MaxHP = 100, HP = 100;
    public float Balance = 100, BalanceMax = 100, BalanceResist, BalanceRegen = 30;
    public FState State = FState.Idle;
    public float StateT, Time, Flash, WalkPhase;
    public Pose Pose; public Look Look = new();
    public AttackDef Atk; public float AtkT, AtkPower = 1f, AtkSpeed = 1f;
    public readonly HashSet<object> HitSet = new();
    public Fighter LockTarget;
    public Item Held;
    public float DownTime = 1.3f, Invuln, StunTime, ArmorPower, SlamCooldown, LastHitTime = -99;
    public int FallSign = -1;
    Pose fallFrom;
    // motion capture: where the last blow landed, the pose an attack / getting up blends from, the clip-driven
    // knockout collapse, and the clip's previous hip position (root motion)
    public Zone LastHitZone;
    Pose atkFrom, riseFrom;
    Vector2 rootPrev;
    public bool IsPlayer, Removed, IgnoreBounds, NoHitResolve;
    public string GaitMode = "";
    /// <summary>How much of the pose is a captured running stride (set by the gait each frame).</summary>
    public float RunFlight; float runFloor, runFloorT = -9;
    readonly JointFilter legFilter = new();
    public float KOTimer;
    public Fighter Grabber;

    // reaction springs (degrees)
    float sHeadP, vHeadP, sHeadR, vHeadR, sHeadY, vHeadY, sLeanF, vLeanF, sLeanS, vLeanS, sBend, vBend, sTwist, vTwist;

    public Vector3 Fwd => U.Dir(Facing);
    public Vector3 Rt => U.Right(Facing);
    public Vector3 Chest => Pos + new Vector3(0, 1.25f * Scale, 0);
    public Vector3 HeadPos => Pos + new Vector3(0, 1.62f * Scale, 0);
    public bool Alive => State != FState.KO && State != FState.Falling && !Removed;
    public bool IsDowned => State is FState.Down or FState.GetUp or FState.Fall;
    public bool Busy => State is FState.Hitstun or FState.Stagger or FState.Fall or FState.Down or FState.GetUp or FState.Grabbed;
    public float Injury => U.Clamp01(1 - HP / MaxHP);
    public float SpeedMul => 0.62f + 0.38f * U.Clamp01(HP / MaxHP);

    public virtual bool Hittable =>
        Alive && State != FState.Entering && State != FState.Spectate && State != FState.Grabbed && Invuln <= 0 &&
        !(State == FState.Dodge && StateT > 0.04f && StateT < DodgeTime - 0.08f);

    public void SetState(FState s) { State = s; StateT = 0; }
    /// <summary>Evasion: a slip / step off the line, in the fighter's own frame (x = to his right, y = forward).</summary>
    public Vector2 DodgeLocal;
    public const float SlipTime = 0.36f;
    /// <summary>Which defence (slip, duck, pull back, step back, side-step) and how long it takes.</summary>
    public DodgeKind DodgeType = DodgeKind.PullBack;
    public float DodgeTime = SlipTime;
    /// <summary>Which of the gloating poses this fighter uses (varies across a gang).</summary>
    public int TauntVariant;

    public virtual void StartAttack(AttackDef a)
    {
        Atk = a; AtkT = 0; HitSet.Clear();
        AtkPace = 1; lastFreePace = 1; stepInHeld = 0; hasLimbVel = false; Connected = null;
        // (the pose the blow grows out of is the movement's own last pose - not the finished one, which has the feet's
        // placing, the limbs' solving and the blows' reactions already on it and would have them put on a second time)
        atkFrom = hasOut ? outPose : Pose;
        effortDone = false;
        if (Clips.Moves.TryGetValue(a.Kind, out var m) && m.RootMotion) RootStart(Clips.Get(m.Clip), Clips.AttackClipTime(a, m, 0));
        SetState(FState.Attack);
    }

    public abstract void Think(float dt);

    // ------------------------------------------------------------------ simulation
    public virtual void Tick(float dt)
    {
        NoticePlaced();
        tickFrom = Pos;
        Time += dt; StateT += dt;
        if (State != FState.Attack) ContactDist = 0;
        Flash = MathF.Max(0, Flash - dt * 7);
        Invuln = MathF.Max(0, Invuln - dt);
        SlamCooldown = MathF.Max(0, SlamCooldown - dt);
        if (Time - LastHitTime > 0.7f && !IsDowned && State != FState.KO) Balance = MathF.Min(BalanceMax, Balance + BalanceRegen * dt);

        switch (State)
        {
            case FState.Attack: TickAttack(dt); break;
            case FState.Hitstun: MoveVel = Vector3.Zero; if (StateT > StunTime) SetState(FState.Idle); break;
            case FState.Stagger: MoveVel = Vector3.Zero; if (StateT > StunTime) SetState(FState.Idle); break;
            case FState.Fall:
                MoveVel = Vector3.Zero;
                if (Phys.On && Phys.Ragdoll && fallKO ? RagStep(dt) : StepFall(dt)) Land();
                break;
            case FState.Down:
                MoveVel = Vector3.Zero;
                if (groanAt > 0 && StateT > groanAt) { groanAt = 0; if (U.Chance(0.75f)) Vocal(VoiceKind.Groan, 0.75f); }
                if (StateT > DownTime)
                {
                    riseFrom = Pose; SetState(FState.GetUp);
                    if (Anim.RiseClip(FallSign) is { } rc0) RootStart(rc0, 0); else RootStart(Clips.Get(Clips.Rise), Clips.RiseFrom);
                }
                break;
            case FState.GetUp:
                MoveVel = Vector3.Zero;
                // from the back: the hips travel forward over the drawn-in feet into the crouch
                if (Anim.RiseClip(FallSign) is { } rc1)
                {
                    RootMotion(rc1, StateT * Anim.RiseSpeed(FallSign), dt);
                    if (StateT > Anim.RiseTimeFor(FallSign))
                    {   // the capture ends turned a little from where it began: carry that turn into the facing
                        Facing += rc1.EndYaw; prevFacing += rc1.EndYaw; SetState(FState.Idle); Invuln = 0.3f; Balance = BalanceMax;
                    }
                }
                else
                {
                    if (FallSign < 0 && StateT > Anim.RiseSit && StateT < Anim.RiseToCrouch) MoveVel = Fwd * (0.42f * Scale / (Anim.RiseToCrouch - Anim.RiseSit));
                    if (StateT > Anim.RiseToCrouch) RootMotion(Clips.Get(Clips.Rise), Clips.RiseFrom + (StateT - Anim.RiseToCrouch) * Clips.RiseSpeed, dt);
                    if (StateT > Anim.RiseTime) { SetState(FState.Idle); Invuln = 0.3f; Balance = BalanceMax; }
                }
                if (StateT > 0.35f && StateT - dt <= 0.35f) Vocal(U.Chance(0.5f) ? VoiceKind.Groan : VoiceKind.EffortHeavy, 0.55f);
                break;
            case FState.KO:
                MoveVel = Vector3.Zero; KOTimer += dt;
                if (Limp) RagStep(dt);
                break;
            case FState.Grabbed: MoveVel = Vector3.Zero; Knock = Vector3.Zero; break;
        }
        Locomotion(dt);
        Physics(dt);
        Springs(dt);
        // The pose - feet, reach, bones - is solved when the body is where this step leaves it: after the other bodies,
        // the crates and the walls have had their say (Game: PoseStep). Solved here, a body that was then pushed 3 cm
        // took its planted feet 3 cm with it: every push was a slide.
        if (Phys.On && Phys.PoseLast) { if (hasBones) ShiftBones(Pos - tickFrom); poseDt = dt; posePending = true; }
        else UpdatePose(dt);
    }
    Vector3 tickFrom; float poseDt; bool posePending;
    /// <summary>The legs are a run's under another movement's upper body (see UpdatePose).</summary>
    public bool LegsRun; float legsRunW, legsRunT = -9;
    /// <summary>Solves this step's pose where the body has come to rest in it (see Tick).</summary>
    public void PoseStep() { if (!posePending) return; posePending = false; CarryHeld(); UpdatePose(poseDt); LegsWithInertia(poseDt); }

    void Locomotion(float dt)
    {
        bool free = State is FState.Idle or FState.Move or FState.Block or FState.Watch or FState.Taunt or FState.Spectate or FState.Entering or FState.Victory;
        if (free)
        {
            var target = MoveVel; target.Y = 0;
            if (Phys.On && Over == null) target = Game.I.TryStepOver(this, target);
            target = OverVelocity(target, dt);
            if (Over == null) target = Game.I.SteerOffFloorBodies(this, target);
            target = Game.I.BlockedByBodies(this, target);
            bool speeding = target.LengthSquared() > Vel.LengthSquared() && Vector3.Dot(target, Vel) >= 0;
            float a = (speeding ? Accel : Decel) * dt;
            if (Phys.On) a = MathF.Min(a, Phys.Grip * dt);      // the floor gives no more than the shoes grip
            var d = target - Vel; float l = d.Length();
            Vel = l <= a ? target : Vel + d / l * a;
        }
        else if (Phys.On && (State == FState.Dodge || (State == FState.Attack && !(Atk != null && Clips.Moves.TryGetValue(Atk.Kind, out var rm) && rm.RootMotion))))
        {   // a lunge or a dodge is also pushed off the floor: the body gathers speed, and loses it, at the grip's rate
            var target = MoveVel; target.Y = 0;
            target = Game.I.SteerOffFloorBodies(this, target);
            float a = Phys.Grip * dt;
            var d = target - Vel; float l = d.Length();
            Vel = l <= a ? target : Vel + d / l * a;
        }
        else if (Phys.On && State is FState.Hitstun or FState.Stagger && Vel.LengthSquared() > 1e-4f)
        {   // hit while moving: the body keeps the momentum it had (it used to stop dead), the floor's friction takes it
            Knock += Vel; Vel = Vector3.Zero;
            if (State == FState.Hitstun && Knock.Length() > 0.6f * Scale) { float st0 = StunTime; SetState(FState.Stagger); StunTime = st0; }
        }
        else Vel = MoveVel;
        if (Phys.On && Phys.TurnLimit && dt > 0 && turnKnown && (Pos - turnPos).LengthSquared() < 0.25f && State is not (FState.Grabbed or FState.Falling or FState.Entering))
        {   // a body turns at a body's rate (see Phys.TurnMax)
            float d = U.Wrap(Facing - prevFacing), max = Phys.TurnMax * dt;
            if (MathF.Abs(d) > max) Facing = prevFacing + MathF.Sign(d) * max;
        }
        turnKnown = true; turnPos = Pos;
        if (dt > 0)
        {
            var dv = (Vel - prevVel) / dt;
            AccelF = U.Damp(AccelF, Vector3.Dot(dv, Fwd), 8, dt);
            TurnRate = U.Damp(TurnRate, U.Wrap(Facing - prevFacing) / dt, 10, dt);
            float pathW = 0;
            if (new Vector2(Vel.X, Vel.Z).Length() > 0.3f && new Vector2(prevVel.X, prevVel.Z).Length() > 0.3f)
                pathW = U.Wrap(MathF.Atan2(Vel.X, Vel.Z) - MathF.Atan2(prevVel.X, prevVel.Z)) / dt;
            PathTurn = U.Damp(PathTurn, Math.Clamp(pathW, -6, 6), 6, dt);
        }
        prevVel = Vel; prevFacing = Facing;

        // stride phase follows the distance actually covered, so the feet plant instead of skating
        float spd = new Vector2(Vel.X, Vel.Z).Length();
        if (State is FState.Stagger) spd = new Vector2(Knock.X, Knock.Z).Length();
        // free walking / running: the stride as calibrated by the planted feet (FootPlant.FreeStride)
        float strideK = SteppedFootwork && CombatStance && State != FState.Stagger ? 1 : FreeStride[FreeKey(spd / MathF.Max(0.6f, Scale))];
        if (spd > 0.05f) GaitPhase += spd * dt / (Gait.Stride(spd / MathF.Max(0.6f, Scale), Scale, CombatStance && State != FState.Stagger) * strideK) * MathF.Tau;
        else if (MathF.Abs(TurnRate) > 0.8f) GaitPhase += MathF.Abs(TurnRate) * dt * 1.7f;
        int step = (int)MathF.Floor(GaitPhase / MathF.PI);
        if (step != stepIndex) { stepIndex = step; if (Pos.Y <= 0.01f && State != FState.Fall && State != FState.Down) OnStep(spd); }
    }

    protected virtual void OnStep(float speed) => Game.I.Footstep(this, speed);

    /// <summary>Root motion: the captured hips' horizontal travel moves the fighter (through collision).</summary>
    void RootStart(Clip c, float t) { if (c != null) { var r = c.RootAt(t); rootPrev = new Vector2(r.X, r.Z); } }
    void RootMotion(Clip c, float t, float dt)
    {
        if (c == null || dt <= 0) return;
        var r = c.RootAt(t);
        var d = new Vector2(r.X, r.Z) - rootPrev;
        rootPrev = new Vector2(r.X, r.Z);
        MoveVel = Vector3.Transform(new Vector3(d.X, 0, d.Y) * Scale, Matrix4x4.CreateRotationY(Facing)) / dt;
    }

    void TickAttack(float dt)
    {
        var a = Atk;
        float prev = AtkT;
        AtkT += AttackStep(dt);
        bool inStart = AtkT < a.Startup, inActive = !inStart && AtkT < a.Startup + a.Active;
        if (Clips.Moves.TryGetValue(a.Kind, out var cm) && cm.RootMotion && Clips.Get(cm.Clip) is { } rc)
        {
            if (LockTarget != null && inStart && LockTarget.Alive)
            {
                float off = Clips.Contact(a, out var fst) ? StrikeYaw(fst) : 0;
                Facing = U.DampAngle(Facing, U.YawTo(Pos, LockTarget.Pos) - off, 6, dt);
                if (Clips.Contact(a, out fst)) ContactDist = ContactDistance(fst, a, LockTarget);
            }
            RootMotion(rc, Clips.AttackClipTime(a, cm, AtkT), dt);
            // the captured run-up covers a fixed distance: stretch or shorten it so the foot arrives at the target
            if (inStart && LockTarget != null && LockTarget.Alive && !LockTarget.IsDowned && Clips.Contact(a, out var rst) && cm.HitTime > 0)
            {
                float need = ZoneContact(rst, a, LockTarget, out var zone);
                float gapNow = U.FlatDist(Pos, zone) - need;
                float clipLeft = (rc.RootAt(cm.HitTime).Z - rc.RootAt(Clips.AttackClipTime(a, cm, AtkT)).Z) * Scale;
                if (clipLeft > 0.05f) MoveVel *= Math.Clamp(gapNow / clipLeft, 0.2f, 1.8f);
            }
            // stop short of going through the target
            if (LockTarget != null && U.FlatDist(Pos, LockTarget.Pos) - Radius - LockTarget.Radius < 0.15f && Vector3.Dot(MoveVel, LockTarget.Pos - Pos) > 0) MoveVel = Vector3.Zero;
            if (prev < a.Startup && AtkT >= a.Startup) OnActiveStart();
            if (inActive && !NoHitResolve) Game.I.ResolveAttack(this);
            if (AtkT >= a.Total) { SetState(FState.Idle); OnAttackEnd(); }
            return;
        }

        if (SpaceStrike(a, inStart, dt))
        {
            if (prev < a.Startup && AtkT >= a.Startup) OnActiveStart();
            if (inActive && !NoHitResolve) Game.I.ResolveAttack(this);
            if (AtkT >= a.Total) { SetState(FState.Idle); OnAttackEnd(); }
            return;
        }
        float lunge = 0;
        if (a.Kind == AtkKind.VRush) lunge = inActive ? a.Lunge : 0;
        else if ((inStart && AtkT > a.Startup * 0.4f) || inActive) lunge = a.Lunge;
        if (WeaponSpacing(a, inStart, dt, out float wv)) { MoveVel = Fwd * wv * SpeedMul; }
        else if (LockTarget != null && a.Kind != AtkKind.VRush)
        {
            float d = U.FlatDist(Pos, LockTarget.Pos) - Radius - LockTarget.Radius;
            lunge = d < 0.3f ? 0 : MathF.Min(lunge, d * 8);
            if (inStart && LockTarget.Alive) Facing = U.DampAngle(Facing, U.YawTo(Pos, LockTarget.Pos), 22, dt);
        }
        if (!(a.UsesWeapon && Held != null && LockTarget != null && LockTarget.Alive && !LockTarget.IsDowned)) MoveVel = Fwd * lunge * SpeedMul;

        if (prev < a.Startup && AtkT >= a.Startup) OnActiveStart();
        if (inActive && !NoHitResolve) Game.I.ResolveAttack(this);
        if (AtkT >= a.Total) { SetState(FState.Idle); OnAttackEnd(); }
    }

    protected virtual void OnActiveStart()
    {
        if (Atk.Kind == AtkKind.Throw) Game.I.ThrowHeld(this);
        else if (Atk.Kind != AtkKind.VRush) Sfx.PlayVar("whoosh", 0.45f);
        if (IsPlayer) Game.I.Cam.OnSwing(Atk);
    }
    protected virtual void OnAttackEnd() { }
    protected virtual void OnKO() { }

    void Land()
    {
        Fx.Dust(Pos, 6 + (int)(LandSpeed * 3));
        Sfx.PlayVar("thud", MathF.Min(1, 0.45f + LandSpeed * 0.12f));
        if (IsPlayer) Game.I.Cam.OnLand();
        else Fx.Shake(MathF.Min(0.14f, 0.02f + LandSpeed * 0.02f));
        // the impact rebounds through the trunk and head
        vLeanF += -FallSign * LandSpeed * 22; vHeadP += -FallSign * LandSpeed * 40;
        if (HP <= 0) { SetState(FState.KO); OnKO(); }
        else { SetState(FState.Down); Vocal(VoiceKind.Land, 0.9f); groanAt = U.F(0.4f, 0.9f); }
        Balance = BalanceMax;
    }

    /// <summary>Loses balance and goes down: dir / speed (m/s) is the horizontal motion the body falls with.</summary>
    public void StartFall(Vector3 dir, float speed)
    {
        fallFrom = Pose;
        Over = null;
        BeginFall(dir, speed);
        SetState(FState.Fall);
        if (Held != null) Game.I.DropHeld(this);
    }

    void Physics(float dt)
    {
        var v = Vel + Knock;
        Pos.X += v.X * dt; Pos.Z += v.Z * dt;

        if (State == FState.Falling)
        {
            VelY -= (Phys.On ? Phys.G : 22) * dt; Pos.Y += VelY * dt;
            Knock *= MathF.Exp(-1.2f * dt);
            if (Pos.Y < -12) Removed = true;
            return;
        }
        if (Pos.Y > 0 || VelY > 0)
        {
            VelY -= (Phys.On ? Phys.G : 22) * dt; Pos.Y += VelY * dt;
            if (Pos.Y <= 0) { Pos.Y = 0; VelY = 0; }
        }
        Friction(dt);
        if (State != FState.Grabbed) Game.I.CollideWorld(this, v);
    }

    // ------------------------------------------------------------------ damage
    public virtual HitResult ReceiveHit(Fighter attacker, AttackDef a, float dmg, Vector3 dir)
    {
        if (!Hittable) return HitResult.Miss;
        if (a.OnlyDowned != (State == FState.Down)) return HitResult.Miss;
        if (!a.OnlyDowned && (IsDowned || State == FState.KO)) return HitResult.Miss;

        var toAtk = U.Norm(U.Flat(attacker.Pos - Pos));
        float power = a.Power * attacker.AtkPower;
        LastHitTime = Time;

        if (State == FState.Block && Vector3.Dot(Fwd, toAtk) > 0.15f && !a.Unblockable)
        {
            if (IsPlayer && StateT < 0.18f) return HitResult.Parried;
            HP -= dmg * 0.1f;
            if (U.Chance(0.5f)) Vocal(VoiceKind.Effort, 0.5f);
            Balance -= power * 0.35f * (1 - BalanceResist);
            if (!TakeMomentum(attacker, a, 0.6f)) { Knock = dir * a.Push * 0.45f; Impulse(a, dir, 0.35f); }
            else { vHeadP *= 0.3f; vHeadR *= 0.3f; vHeadY *= 0.3f; }   // the guard takes the blow, not the head
            if (Balance <= 0) { Balance = BalanceMax * 0.4f; StunTime = 0.8f; SetState(FState.Stagger); }
            return HitResult.Blocked;
        }

        HP -= dmg;
        Flash = 0.45f;
        LastHitZone = a.Zone;
        var knock0 = Knock;
        bool physical = TakeMomentum(attacker, a);
        float push = a.Push;
        if (Phys.On) push = MathF.Min(push, Phys.Grip * 0.25f * attacker.Mass / Mass);   // a shove: at most what his feet can brace for a quarter of a second
        if (!physical) { Impulse(a, dir, 1f); LastImpulse = dir * push * Mass; }
        var gained = Knock - knock0;
        Balance -= power * (1 - BalanceResist) * (a.Zone == Zone.Legs ? 1.3f : 1f);
        BeginReaction(a, dmg);

        if (physical)
        {
            var kd = gained.LengthSquared() > 1e-4f ? gained : dir;
            if (HP <= 0) { HP = 0; StartFall(kd, Knock.Length()); return HitResult.KO; }
            if (Balance <= 0) { StartFall(kd, Knock.Length()); return HitResult.Down; }
            if (power < ArmorPower) { Knock = knock0 + gained * 0.25f; return HitResult.Armored; }
        }
        else
        {
            if (HP <= 0) { HP = 0; StartFall(dir, MathF.Max(push, Phys.On ? push : 3f) * 0.6f); return HitResult.KO; }
            if (Balance <= 0) { StartFall(dir, push * 0.5f); return HitResult.Down; }
            if (power < ArmorPower) { Knock = dir * push * 0.25f; return HitResult.Armored; }
            Knock = dir * push;
        }
        StunTime = power >= 28 ? 0.42f + power / 260f : 0.2f + power / 160f;
        // a push that carries the extrapolated centre of mass (Hof) past the feet has to be caught with steps:
        // with ~0.2 m from the centre of mass to the edge of the stance and w0 = sqrt(g / 1 m) ~ 3.1 /s that is
        // a body speed above ~0.6 m/s. Below it the feet stay put and only the body rocks.
        SetState(Knock.Length() > 0.6f * Scale ? FState.Stagger : FState.Hitstun);
        return HitResult.Hit;
    }

    /// <summary>Knocked hard into a wall or solid prop.</summary>
    public virtual float WallImpact(float speed, Vector3 normal)
    {
        if (SlamCooldown > 0 || speed < 3f || !(State is FState.Hitstun or FState.Stagger or FState.Fall)) return 0;
        SlamCooldown = 0.6f;
        float dmg = 3 + speed * 1.6f;
        HP -= dmg;
        Balance -= speed * 9;
        Knock = Vector3.Reflect(Knock, normal) * 0.25f;
        vLeanF += Vector3.Dot(normal, Fwd) * 260; vHeadP += Vector3.Dot(normal, Fwd) * 400;
        LastHitTime = Time;
        if (HP <= 0) { HP = 0; if (State != FState.Fall) StartFall(normal, 1.2f); }
        else if (Balance <= 0 && State != FState.Fall) StartFall(normal, 1.2f);
        return dmg;
    }

    /// <summary>Kick the reaction springs according to where and from which side the blow landed.</summary>
    public void Impulse(AttackDef a, Vector3 dir, float k)
    {
        float fwd = Vector3.Dot(dir, Fwd);      // + pushed forward (hit from behind)
        float side = Vector3.Dot(dir, Rt);      // + pushed toward own right
        float p = (6 + a.Power) * k;
        switch (a.Zone)
        {
            case Zone.Head:
                vHeadP += fwd * p * 22; vHeadR += -side * p * 16; vHeadY += side * p * 14;
                vLeanF += fwd * p * 6; vLeanS += -side * p * 4; vTwist += side * p * 6;
                if (a.Kind is AtkKind.Uppercut) vHeadP -= p * 18;
                break;
            case Zone.Body:
                vBend += p * 14; vLeanF += (fwd * 8 + 6) * p; vHeadP += p * 8; vTwist += side * p * 5;
                break;
            case Zone.Legs:
                vLeanS += -side * p * 9; vLeanF += p * 4;
                break;
        }
    }

    void Springs(float dt)
    {
        static void S(ref float x, ref float v, float dt, float k = 170, float c = 13) { v += (-k * x - c * v) * dt; x += v * dt; x = U.Clamp(x, -70, 70); }
        // neck: natural frequency ~18 rad/s, damping ratio 0.5 - a punched head peaks ~60-90 ms after impact;
        // trunk: ~8 rad/s, 0.6 - the trunk peaks ~0.2 s after a push, as in perturbation studies
        S(ref sHeadP, ref vHeadP, dt, 324, 18); S(ref sHeadR, ref vHeadR, dt, 324, 18); S(ref sHeadY, ref vHeadY, dt, 324, 18);
        S(ref sLeanF, ref vLeanF, dt, 64, 9.6f); S(ref sLeanS, ref vLeanS, dt, 64, 9.6f); S(ref sBend, ref vBend, dt, 64, 9.6f); S(ref sTwist, ref vTwist, dt, 81, 11);
    }

    // ------------------------------------------------------------------ animation
    protected virtual Pose Stance() => Anim.ClipGuard(Time);

    /// <summary>Whom he keeps his eyes on in a fight (null: no one).</summary>
    protected virtual Fighter GazeTarget() => LockTarget is { Alive: true } lt ? lt : null;
    float gazeYaw;
    /// <summary>Eyes on the opponent: a fighter's trunk is turned side-on in his stance, and turns further as he
    /// circles and throws, but his head keeps facing the man he is fighting (the neck turns up to ~60 degrees). Measured
    /// on the head as last drawn, and turned toward him with a short lag (~0.15 s), as a head follows its target.</summary>
    void Gaze(float dt)
    {
        var tg = GazeTarget();
        float want = 0;
        if (tg != null && HasBones && Pose.Upright > 0.5f && State is FState.Idle or FState.Move or FState.Block or FState.Attack or FState.Stagger)
        {
            var hf = Vector3.TransformNormal(Vector3.UnitZ, Bones[Skin.Head]); hf.Y = 0;
            var to = U.Flat(tg.Pos - Pos);
            if (hf.LengthSquared() > 1e-6f && to.LengthSquared() > 0.01f && to.Length() < 6)
            {
                hf = Vector3.Normalize(hf); to = Vector3.Normalize(to);
                float err = MathF.Atan2(hf.Z * to.X - hf.X * to.Z, hf.X * to.X + hf.Z * to.Z) * 180 / MathF.PI;
                want = Math.Clamp(gazeYaw + err, -60, 60) * (State == FState.Attack ? 0.5f : 1);
            }
        }
        gazeYaw += (want - gazeYaw) * (1 - MathF.Exp(-dt / 0.15f));
        Pose.HeadY += gazeYaw;
    }
    protected virtual bool CustomPose(out Pose p, out bool snap) { p = default; snap = false; return false; }
    float blockBody, blockOver;

    /// <summary>Centre-to-centre distance at which a swung stick lands with its outer third: the arm out at shoulder
    /// height (~0.8 m from his centre), then ~70% of the shaft (a lathi ~1.8 m, a pipe ~1.6 m).</summary>
    public float WeaponContactDist(AttackDef a)
    {
        float len = Held != null && Rig.ShaftOf(Held.Kind) is { } sh ? sh.z1 : 1.0f;
        return (a.Kind == AtkKind.WeaponSwing ? 0.72f + 0.6f * len : 0.89f + 0.7f * len) * Scale;
    }

    /// <summary>A swung stick is spaced like a punch: through the wind-up he steps in (or back) so the stick will
    /// land at its striking distance when it comes down, then stays planted through the blow. (It used to lunge
    /// forward at a fixed 1.8 m/s whatever the distance, so the stick landed at whatever range he happened to be -
    /// from a hand at belly height with the stick angled up, or past the man with the fist.)</summary>
    bool WeaponSpacing(AttackDef a, bool inStart, float dt, out float v)
    {
        v = 0;
        if (!a.UsesWeapon || Held == null || LockTarget == null || !LockTarget.Alive || LockTarget.IsDowned) return false;
        float hitT = a.Startup + 0.4f * a.Active;
        float d = U.FlatDist(Pos, LockTarget.Pos), want = WeaponContactDist(a);
        if (inStart) Facing = U.DampAngle(Facing, U.YawTo(Pos, LockTarget.Pos), 22, dt);
        if (AtkT < a.Startup * 0.25f || AtkT >= hitT) return true;            // set, then planted through the blow
        float left = (hitT - AtkT) / MathF.Max(0.2f, AtkSpeed);
        v = d - want > 1.6f * Scale ? a.Lunge : Math.Clamp((d - want) / MathF.Max(left, 0.05f), -2.2f, 4.5f);
        return true;
    }
    /// <summary>The blow on its way at him (a man winding up or landing a strike aimed at him, within its reach).</summary>
    public Fighter IncomingBlow()
    {
        if (Game.I == null) return null;
        Fighter best = null; float soonest = float.MaxValue;
        foreach (var e in Game.I.Fighters)
        {
            if (e == this || !e.Alive || e.IsDowned || e.State != FState.Attack || e.Atk == null || e.LockTarget != this) continue;
            if (e.AtkT > e.Atk.Startup + e.Atk.Active + 0.05f) continue;
            float reach = MathF.Max(3.6f, e.Atk.Range + e.Atk.Approach + e.Atk.Lunge * e.Atk.Startup + 0.6f) * e.Scale;
            if (U.FlatDist(e.Pos, Pos) > reach) continue;
            float eta = (e.Atk.Startup - e.AtkT) / MathF.Max(0.2f, e.AtkSpeed);
            if (eta < soonest) { soonest = eta; best = e; }
        }
        return best;
    }
    protected virtual void Modify(ref Pose p) { }

    void UpdatePose(float dt)
    {
        Pose target; bool snap = false;
        float speed = new Vector2(Vel.X + Knock.X * 0.4f, Vel.Z + Knock.Z * 0.4f).Length();
        WalkPhase = GaitPhase;
        // (the run's flight phase belongs to the gait that sets it this step. Left standing from the last running
        // step, it had every blow, dodge and hit that began at a run treated as airborne: no foot was planted at all,
        // and both slid under the body for as long as the movement lasted.)
        if (Phys.On) RunFlight = 0;

        if (!CustomPose(out target, out snap))
        {
            switch (State)
            {
                case FState.Attack:
                    target = Anim.Attack(Atk, AtkT, Time, WalkPhase, Held != null); snap = true;
                    {
                        // ease out of the stance; a counter grows out of the defence it follows (the uppercut drives up
                        // out of the duck, the cross comes off the back foot) over most of its wind-up
                        float from = this is Player pl && pl.IsCounter ? Atk.Startup * 0.6f : 0.08f;
                        // (a blow that is not a capture eased from nothing: its first frame was its whole stance, feet
                        // and all, wherever the legs had been in their stride)
                        if ((target.C != null || Phys.On) && AtkT < from) target = Pose.Lerp(atkFrom, target, U.EaseInOut(AtkT / from));
                    }
                    break;
                case FState.Block:
                {   // the arms go to where the blow is going, as a reflex (~70 ms)
                    var inc = IncomingBlow();
                    bool over = inc != null && inc.Atk.UsesWeapon && inc.Atk.Kind is AtkKind.EStick or AtkKind.WeaponSmash;
                    bool low = inc != null && !over && inc.Atk.Zone != Zone.Head;
                    float kk = 1 - MathF.Exp(-dt / 0.07f);
                    blockBody += ((low ? 1 : 0) - blockBody) * kk; blockOver += ((over ? 1 : 0) - blockOver) * kk;
                    target = Gait.Compute(this, Anim.Block(Time, blockBody, blockOver), true, Time);
                    break;
                }
                case FState.Dodge: target = Anim.Defend(Stance(), U.Clamp01(StateT / DodgeTime), DodgeType, this is Player); break;
                case FState.Hitstun: target = Reacting(Stance()); break;
                // knocked off balance: catching it with steps in the direction of the push, reacting all the while
                case FState.Stagger: target = Gait.Compute(this, Reacting(Stance()), true, Time); break;
                case FState.Fall:
                    target = Anim.Fall(fallFrom, fallTh, FallSign, fallKO, fallBuckle, StateT, Scale);
                    snap = true;
                    break;
                case FState.Down: target = FallSign < 0 ? Anim.Down(Time, false) : Anim.DownFront(Time, false); break;
                case FState.KO: target = FallSign < 0 ? Anim.Down(Time, true) : Anim.DownFront(Time, true); break;
                case FState.GetUp: target = Anim.Rise(riseFrom, StateT, FallSign, Time); snap = true; break;
                case FState.Falling: target = Anim.Falling(Time); break;
                case FState.Taunt: target = Anim.Taunt(Time, TauntVariant); break;
                case FState.Victory: target = Anim.Victory(Time); break;
                case FState.Spectate: target = Gait.Compute(this, Anim.ArmsCrossed(Time), false, Time); break;
                case FState.Grabbed: target = Anim.Airborne(0.2f); target.Lift = 0.35f; target.LeanF = -20; break;
                case FState.Watch: target = Gait.Compute(this, Anim.ArmsCrossed(Time + Facing), false, Time); break;
                default:
                    target = Gait.Compute(this, Stance(), CombatStance, Time);
                    break;
            }
        }
        // the reaction to a hit fades on into whatever comes next (the cover is not dropped the instant the stun ends)
        if (State is FState.Idle or FState.Move && Time - reactT < 3) target = Reacting(target);
        if (Phys.On && Phys.RunningBlows)
        {   // A blow thrown at a run, a hit taken at one: the legs go on running under it. The blow's own legs stand
            // on the spot - with the body going 3 m/s they were left behind, stretched, let go and set again several
            // times a second, and the hips sank to reach them.
            bool kick = State == FState.Attack && Atk != null && Clips.Contact(Atk, out var cst) && cst.Limb is Limb.LFoot or Limb.RFoot;
            var gv = U.Flat(GaitVel); float fv = Vector3.Dot(gv, Fwd);
            bool want = State is FState.Attack or FState.Hitstun && !kick && Pos.Y <= 0.01f
                        && fv > (legsRunW > 0.5f ? 1.4f : GuardRunFrom) * Scale && fv > 0.8f * gv.Length();
            legsRunW = Time - legsRunT > 0.3f ? (want ? 1 : 0) : legsRunW + Math.Clamp((want ? 1 : 0) - legsRunW, -dt / 0.15f, dt / 0.15f);
            legsRunT = Time;
            LegsRun = legsRunW > 0.5f;
            if (legsRunW > 0.01f && State is FState.Attack or FState.Hitstun)
            {
                bool gf = GuardFootwork;
                var run = Gait.RunUnder(this, target);
                target = legsRunW >= 0.99f ? run : Pose.Lerp(target, run, U.EaseInOut(legsRunW));
                if (LegsRun) GuardFootwork = false; else { GuardFootwork = gf; RunFlight = 0; }
            }
            else LegsRun = false;
        }
        if (State != FState.Down && State != FState.KO && State != FState.Fall) Modify(ref target);
        target.Upright = State is FState.Fall or FState.Down or FState.KO or FState.GetUp or FState.Falling or FState.Grabbed ? 0 : 1;

        // Hand-over between movements: when one movement gives way to another (a new state), or the pose source
        // switches inside a movement (a captured clip taking over joints the procedural pose held, footwork giving
        // way to a run), the body eases from the pose it actually had into the new one over ~0.2 s (smoothstep).
        // The blend is between two whole poses - the joint angles and the captured-clip rotations with the same
        // weight - so it can never leave the range between them: no joint is ever flung past where either movement
        // puts it (an elbow or knee bent backwards). Outside a hand-over the movement plays exactly as made, so a walk
        // or a run is never filtered (no foot left hanging). Attacks, falls and getting up blend in their own way.
        if (dt > 0)
        {
            bool newMove = State != blendState;
            var delta = Pose.Diff(target, lastTarget);
            bool sourceJump = hasOut && hasDelta && !newMove && Pose.MaxAbs(Pose.Diff(delta, lastDelta)) > 25f;
            if (hasOut && !snap && (newMove || sourceJump))
            {
                snapPose = outPose; blendT = 0;
                // the guard goes up as a reflex (~0.1 s): it used to ease up over 0.22 s, like any change of movement
                blendLen = State is FState.Block ? 0.1f : State is FState.Hitstun or FState.Stagger or FState.Dodge ? 0.15f : 0.22f;
            }
            if (newMove || sourceJump) hasDelta = false; else { lastDelta = delta; hasDelta = true; }
            lastTarget = target; blendState = State;
            Pose o;
            if (snap || !hasOut || blendT >= blendLen) o = target;
            else
            {
                blendT += dt;
                float w = U.EaseInOut(Math.Clamp(blendT / blendLen, 0, 1));
                o = Pose.Lerp(snapPose, target, w);
                o.Ground = target.Ground; o.Upright = target.Upright;
            }
            outPrev = hasOut ? outPose : o; outPose = o; hasOut = true;
        }
        Pose = outPose;
        if (Limp && State is FState.Fall or FState.KO) { Pose = RagPose(); Pose.Bob += Rig.GroundOffset(Pose, Look); Pose.Ground = 2; RefreshBones(); RagAudit(); return; }
        Limp = false;
        if (Rig.HingeTrace != null && Rig.HingeTrace.Count < 3000)
            foreach (var (nm, tv, ov) in new[] { ("LElb", target.LElb, outPose.LElb), ("RElb", target.RElb, outPose.RElb), ("LKnee", target.LKnee, outPose.LKnee), ("RKnee", target.RKnee, outPose.RKnee) })
                if (tv < -3 || ov < -3) Rig.HingeTrace.Add($"{Name} {State} {(State == FState.Attack && Atk != null ? Atk.Kind.ToString() : "")} {nm}: target {tv:0} out {ov:0} t={Sfx.Clock:0.00} clip={(target.C != null)}");
        // the blows' physical reactions ride on top, instantly
        Pose.HeadP += sHeadP; Pose.HeadR += sHeadR; Pose.HeadY += sHeadY;
        Gaze(dt);
        Pose.LeanF += sLeanF; Pose.LeanS += sLeanS; Pose.Bend += sBend; Pose.Twist += sTwist;
        // feet on the floor: everything that stands, kneels, sits or lies rests on it; jumps only stay above it
        Pose.Ground = State == FState.Falling ? (byte)2
            : Pos.Y > 0.01f || (State == FState.Attack && Atk?.Kind is AtkKind.VFlip or AtkKind.JumpKick) ? (byte)1 : (byte)0;
        if (RunFlight > 0.5f && Pose.Ground == 0)
        {   // a running stride leaves the floor between steps: the body is set on the floor as it is at the stance
            // (where the lowest foot is lowest - the most the body is raised over the last stride), not pulled
            // down onto whichever foot is lower in the flight phase, which kept one foot on the floor all the time
            float raw = Rig.GroundOffset(Pose, Look);
            runFloor = Time - runFloorT > 0.3f ? raw : MathF.Max(raw, runFloor - 0.05f * dt);
            runFloorT = Time;
            Pose.Bob += runFloor; Pose.Ground = 1;
        }
        KeepBalance(dt);
        if (Phys.On)
        {   // the blow's reach first (it leans the trunk and shifts the hips), then the feet on the body as it then is:
            // the other way round, feet already placed were carried along by the hips (planted feet sliding 10-15 cm)
            Pose.IK = null;
            PlaceBody(dt);
            ReachStrike(dt);
            PlantFeet(dt);
        }
        else
        {
            PlantFeet(dt);
            ReachStrike(dt);
        }
        if (State == FState.Attack && !effortDone && Atk != null && AtkT > Atk.Startup * 0.55f)
        {   // breath out (or a grunt on a big one) as the blow goes in
            effortDone = true;
            bool big = Atk.Power >= 30 || Atk.UsesWeapon;
            if (big || U.Chance(0.8f)) Vocal(big && U.Chance(0.6f) ? VoiceKind.EffortHeavy : VoiceKind.Effort, big ? 0.75f : 0.55f);
        }
    }

    // ------------------------------------------------------------------ voice
    /// <summary>0 Arjun, 1 gang, 2 heavy, 3 Vicky (see <see cref="Voice.Voices"/>); a personal pitch factor.</summary>
    public int VoiceId = 1; public float VoicePitch = 1;
    float lastVocal = -9, groanAt; bool effortDone;
    protected float lastVocalT = -9;
    VoiceKind lastKind;
    /// <summary>Says something without words; a new sound cuts in only when it matters more or the last is done.</summary>
    public void Vocal(VoiceKind k, float vol)
    {
        if (!Sfx.Voices) return;
        bool pain = k is VoiceKind.Hurt or VoiceKind.HurtBody or VoiceKind.HurtBig or VoiceKind.Land;
        bool lastPain = lastKind is VoiceKind.Hurt or VoiceKind.HurtBody or VoiceKind.HurtBig or VoiceKind.Land or VoiceKind.Groan;
        if (Time - lastVocal < 0.25f && !(pain && !lastPain)) return;
        if (State == FState.KO && k != VoiceKind.Groan) return;      // an unconscious man makes no sound
        lastVocal = Time; lastKind = k;
        if (k is not (VoiceKind.BreathIn or VoiceKind.BreathOut)) lastVocalT = Time;
        // pitch rises with exhaustion and hurt (Raine et al. 2017; pain studies)
        float strain = 1 + 0.12f * (1 - HP / MathF.Max(1, MaxHP));
        // recorded voices (each man keeps one voice; a recorded sigh is a long breath out)
        string rec = $"v{VoiceId}_{k}";
        float pitch = VoicePitch * strain * U.F(0.97f, 1.03f);
        if (k == VoiceKind.Sigh && Sfx.HasRecorded("breath")) Sfx.PlayAt("breath", HeadPos, vol * 0.8f, pitch * 0.85f);
        else if (Sfx.HasRecorded(rec)) Sfx.PlayAt(rec, HeadPos, vol, pitch);
        else Sfx.PlayAt(Voice.Name(VoiceId, k, U.I(0, Voice.Variants)), HeadPos, vol, pitch);
    }

    // ------------------------------------------------------------------ hit reactions
    Pose outPose, outPrev, snapPose, lastTarget, lastDelta; bool hasOut, hasDelta; float blendT = 9, blendLen = 0.22f; FState blendState = (FState)(-1);
    float reactT = -99, reactSev, reactHold; Zone reactZone; Vector3 reactFrom; bool reactOverhead, reactPain;
    void BeginReaction(AttackDef a, float dmg)
    {
        var J = LastImpulse;
        var left = -Rt;
        var Jl = new Vector3(Vector3.Dot(J, left), J.Y, Vector3.Dot(J, Fwd));
        reactFrom = Jl.LengthSquared() > 1e-6f ? -Vector3.Normalize(Jl) : Vector3.UnitZ;
        reactT = Time; reactZone = a.Zone;
        reactOverhead = a.UsesWeapon && a.Kind is AtkKind.EStick or AtkKind.WeaponSmash;
        reactPain = a.UsesWeapon || J.Length() > 45 || dmg >= 14;
        reactSev = U.Clamp01((J.Length() - 8) / 40 + (a.UsesWeapon ? 0.45f : 0) + dmg / 60);
        reactHold = 0.25f + 0.8f * reactSev;
        // the voice: struck on the head "uh!", in the body "oof", real pain "aagh"
        var k = a.UsesWeapon && reactSev > 0.5f ? VoiceKind.HurtBig
            : a.Zone == Zone.Body ? VoiceKind.HurtBody
            : reactSev > 0.8f ? VoiceKind.HurtBig : VoiceKind.Hurt;
        Vocal(k, 0.65f + 0.35f * reactSev);
    }
    Pose Reacting(Pose b) => Anim.React(b, reactZone, reactFrom, reactSev, reactOverhead, reactPain, Time - reactT, reactHold);

    // ------------------------------------------------------------------ balance
    static readonly Matrix4x4[] balBones = new Matrix4x4[Skin.BoneCount];
    static readonly List<Vector2> balHull = new();
    float swayP, swayR, swayX, swayZ;
    /// <summary>
    /// Keeps a standing body's weight over its feet the way people do when the lean of the trunk or a reaching limb
    /// carries it out: the whole body turns a few degrees about the ankles (the "ankle strategy"). Allowed: the
    /// centre of mass may lead the feet in the direction the body is moving, by up to 0.6 v / w0 (Hof's extrapolated
    /// centre of mass, w0 = sqrt(g / l)) - a moving body that leans into its motion is caught by its next step.
    /// </summary>
    void KeepBalance(float dt)
    {
        float tp = 0, tr = 0;
        if (Pose.Upright > 0.5f && Pose.Ground == 0 && Pos.Y <= 0.01f)
        {
            var q = Pose; q.SwayP = q.SwayR = 0;
            Rig.Measure(q, Look, balBones);
            // in a walking / running step the body is meant to be over one foot or between feet: the next step
            // catches it; only a planted stance (both feet down, or one while not travelling) is kept over its feet
            bool travelling = new Vector2(GaitVel.X, GaitVel.Z).Length() > 0.5f * Scale;
            // walking or running the body is carried from step to step: it is not held over its feet by turning about
            // the ankles. (Checked only on the frames both feet were down, that rocked the whole body a few degrees
            // back and forth at every step - a walking man visibly tipping.)
            if (travelling && State is not FState.Stagger) goto settle;
            // a man standing still has both feet on the floor even when one carries less weight (its sole a few cm
            // light at the heel): both count as his base
            if (Rig.SupportPolygon(balBones, float.NaN, balHull, travelling ? 0.03f : 0.07f) >= 3 && (Rig.LastFeetDown == 2 || !travelling))
            {
                var com = Rig.CentreOfMass(balBones);
                float floor = Rig.LastFloor;
                float h = MathF.Max(0.3f, com.Y - floor);
                float w0 = MathF.Sqrt(9.81f / (h * Scale));
                var v = MoveVel + Knock;
                var vl = new Vector2(Vector3.Dot(v, -Rt), Vector3.Dot(v, Fwd)) / MathF.Max(0.5f, Scale);
                var lead = vl * (0.6f / w0);
                if (lead.Length() > 0.25f) lead = lead / lead.Length() * 0.25f;
                var r = new Vector2(com.X, com.Z) - lead;
                const float inset = 0.03f;
                float m = Rig.Margin(r, balHull);
                if (m < inset)
                {
                    Vector2 c = Vector2.Zero; foreach (var hp in balHull) c += hp; c /= balHull.Count;
                    var edge = Rig.Nearest(r, balHull);
                    var inward = c - edge; float il = inward.Length();
                    var target = il > 1e-4f ? edge + inward / il * MathF.Min(inset, il) : c;
                    var dlt = target - r;
                    float hh = MathF.Max(0.3f, com.Y - floor - 0.08f);
                    // the ankle strategy is small: quiet standing sways about a degree, and the ankles can correct only a
                    // few degrees (more forward-back than sideways) before a person must step or bend at the hips.
                    // Tipping the whole body further would lift a foot off the floor - standing on one leg.
                    tp = Math.Clamp(MathF.Atan2(dlt.Y, hh) * 57.2958f, -5, 5);
                    tr = Math.Clamp(-MathF.Atan2(dlt.X, hh) * 57.2958f, -3, 3);
                }
                var la = balBones[Skin.LFoot].Translation; var ra = balBones[Skin.RFoot].Translation;
                swayX = (la.X + ra.X) * 0.5f; swayZ = (la.Z + ra.Z) * 0.5f;
            }
        }
        settle:
        float k = 1 - MathF.Exp(-dt / 0.06f);
        swayP += (tp - swayP) * k; swayR += (tr - swayR) * k;
        Pose.SwayP = swayP; Pose.SwayR = swayR; Pose.SwayX = swayX; Pose.SwayZ = swayZ;
    }

    /// <summary>Velocity the legs step with: the push itself while knocked off balance.</summary>
    public Vector3 GaitVel => State == FState.Stagger ? Vel + Knock : Vel;


    // ------------------------------------------------------------------ drawing
    public virtual void Draw()
    {
        if (Removed) return;
        Action held = Held != null ? () => Item.DrawArt(Held.Kind, Held.Tint) : null;
        Rig.HeldShaft = Held != null ? Rig.ShaftOf(Held.Kind) : null;
        Rig.HeldHandle = Held != null ? Held.Def.Handle : 0;
        // other bodies nearby are solid: a held stick, a fist or a foot stops on them instead of passing in
        Rig.Obstacles.Clear();
        if (Game.I != null)
            foreach (var f in Game.I.Fighters)
                if (f != this && !f.Removed && f.hasBones && U.FlatDist(f.Pos, Pos) < (Held != null ? 3.5f : 2.2f) * MathF.Max(Scale, f.Scale))
                    Rig.BodyShapes(f.Bones, f.Scale, Rig.Obstacles, false);
        // a man still coming in through a doorway is inside the wall's box on purpose
        var boxes = Rig.Boxes; if (State == FState.Entering) Rig.Boxes = Rig.PropBoxes; else if (IgnoreBounds) Rig.Boxes = noBoxes;
        // (with the step's own limb and foot solving, the picture is the step's pose exactly - nothing is solved or
        // smoothed again while drawing)
        Rig.Solved = Phys.On && Phys.LimbGuard && Phys.DrawSolved;
        if (Rig.Solved) Rig.DrawFilter = null; else { legFilter.Now = Time; Rig.DrawFilter = legFilter; }
        if (KitChar.For(Look) is { } kc)
        {   // his face follows what he is doing (eased; the shadow pass and the main pass share one update)
            if (Time != faceT) { KitFace.Update(this, kc.Model, faceCur, faceW, Math.Clamp(Time - faceT, 0f, 0.1f)); faceT = Time; }
            KitChar.Face = faceW;
        }
        Rig.Draw(Pos, Facing, Pose, Look, Scale, Flash * 0.5f, held);
        Rig.Solved = false;
        KitChar.Face = null;
        Rig.Boxes = boxes;
        DrawnPose = Rig.LastPose;
        Rig.HeldShaft = null; Rig.Obstacles.Clear();
        Array.Copy(Skin.Get(Look).World, Bones, Skin.BoneCount); hasBones = true;
        Array.Copy(Bones, DrawnBones, Skin.BoneCount);
        if (BalanceLog.On) SampleBalance();
        if (EngineLog.On && !Gfx.InShadowPass) EngineLog.Sample(this);
    }

    // ------------------------------------------------------------------ balance measurement (tests)
    Vector3 lastCom; float lastComT = -1;
    public float StaticMargin = float.NaN, DynamicMargin = float.NaN;
    static readonly List<Vector2> hullTmp = new();
    void SampleBalance()
    {
        var com = Rig.CentreOfMass(Bones);
        float dt = Time - lastComT;
        var v = lastComT >= 0 && dt > 1e-3f && dt < 0.2f ? (com - lastCom) / dt : Vector3.Zero;
        lastCom = com; lastComT = Time;
        if (Rig.SupportPolygon(Bones, Pos.Y, hullTmp) == 0) { StaticMargin = DynamicMargin = float.NaN; return; }
        // Hof's extrapolated centre of mass: l = height of the centre of mass above the floor
        float w0 = MathF.Sqrt(9.81f / MathF.Max(0.3f, com.Y - Pos.Y));
        var q = new Vector2(com.X, com.Z);
        StaticMargin = Rig.Margin(q, hullTmp);
        DynamicMargin = Rig.Margin(q + new Vector2(v.X, v.Z) / w0, hullTmp);
        BalanceLog.Add(this, StaticMargin, DynamicMargin, MoveVel.Length() + Knock.Length(), Rig.LastFeetDown);
    }

    /// <summary>This fighter's bone frames as last drawn (world), for other bodies' collisions.</summary>
    public readonly Matrix4x4[] Bones = new Matrix4x4[Skin.BoneCount];
    /// <summary>The bone frames exactly as last drawn on screen (Bones can be refreshed between draws).</summary>
    public readonly Matrix4x4[] DrawnBones = new Matrix4x4[Skin.BoneCount];
    /// <summary>The pose as last drawn (floor contact and collisions applied).</summary>
    public Pose DrawnPose;
    bool hasBones;
    readonly float[] faceCur = new float[32], faceW = new float[32]; float faceT = -1;
    public bool HasBones => hasBones;
    static readonly Matrix4x4[] fresh = new Matrix4x4[Skin.BoneCount];
    /// <summary>Bone frames (world) of the current pose as it will be drawn (placed on the floor).</summary>
    public void RefreshBones()
    {
        var p = Pose; p.Bob += Rig.GroundOffset(p, Look);
        Rig.Measure(p, Look, fresh);
        var w = Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateRotationY(Facing) * Matrix4x4.CreateTranslation(Pos);
        for (int i = 0; i < Skin.BoneCount; i++) Bones[i] = fresh[i] * w;
        hasBones = true;
    }
    /// <summary>Moves this body's arms and legs out of the bodies in Rig.Obstacles (kept in the pose).</summary>
    static readonly List<(Vector3, Vector3)> noBoxes = new();
    readonly float[] limbWarm = new float[14], limbGive = new float[14];
    static readonly float[] giveA = new float[14], giveB = new float[14];
    public void SolveLimbs()
    {
        if (!(Phys.On && Phys.LimbGuard)) { SolveLimbsBySearch(); return; }
        if (IgnoreBounds && State != FState.Entering) return;
        var bx = Rig.Boxes; if (State == FState.Entering) Rig.Boxes = Rig.PropBoxes;
        GuardLimbs();
        Rig.Boxes = bx;
    }
    void SolveLimbsBySearch()
    {
        if (IgnoreBounds && State != FState.Entering) return;
        float go = Rig.GroundOffset(Pose, Look);
        var boxes = Rig.Boxes; if (State == FState.Entering) Rig.Boxes = Rig.PropBoxes;
        var p = Pose; p.Bob += go;
        Rig.LimbWho = Name;
        Rig.LimbsMoved = false;
        Rig.HoldLimb = -1;
        if (Phys.On && Phys.HoldKickLeg && State == FState.Attack && Atk != null && (ReachW > 0 || reachOff.LengthSquared() > 1e-6f) && Clips.Contact(Atk, out var hs))
            Rig.HoldLimb = hs.Limb == Limb.LFoot ? 2 : hs.Limb == Limb.RFoot ? 3 : -1;
        var r = Rig.SolveLimbs(p, Look, Pos, Facing, Scale, limbWarm);
        Rig.Boxes = boxes; Rig.HoldLimb = -1;
        if (Phys.On)
        {   // the limbs give way to what they meet, and come back, at a limb's pace - not from one frame to the next
            Rig.GetLimbs(p, giveA);
            if (Rig.LimbsMoved) Rig.GetLimbs(r, giveB); else Array.Copy(giveA, giveB, 14);
            // (Giving way is not held back: a limb that has met a body is out of it in that step - it is the other
            // body that moves it, at whatever speed the two close at. Held to 240 degrees a second it lagged behind
            // and was inside the other body in a quarter of all frames. Coming back is what happens at a limb's pace.)
            float max = Phys.LimbGiveRate * Game.I.StepDt, maxGive = Phys.LimbGiveFast * Game.I.StepDt; bool any = false;
            for (int i = 0; i < 14; i++)
            {
                float want = giveB[i] - giveA[i], d = want - limbGive[i];
                bool more = MathF.Abs(want) > MathF.Abs(limbGive[i]) || want * limbGive[i] < 0;
                // (arms at once; a leg - which carries him - within a tenth of a second)
                float m = more ? (i < 8 ? maxGive : Phys.LegGiveRate * Game.I.StepDt) : max;
                limbGive[i] += Math.Clamp(d, -m, m);
                if (MathF.Abs(limbGive[i]) > 0.02f) any = true;
            }
            if (!any) return;
            var q = Rig.AddLimbs(p, limbGive, 1);
            if (Rig.LimbsMoved) q.IK = r.IK;
            q.Bob -= go;
            Pose = q;
            RefreshBones();
            return;
        }
        if (!Rig.LimbsMoved) return;          // nothing was in the way: the pose and its bones stand as they are
        r.Bob -= go;
        Pose = r;
        RefreshBones();
    }
    /// <summary>Moves the cached bone frames with the body (after it is pushed, before it is drawn again).</summary>
    public void ShiftBones(Vector3 d) { for (int i = 0; i < Bones.Length; i++) Bones[i].Translation += d; }
}
