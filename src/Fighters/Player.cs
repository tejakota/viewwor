using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>Arjun - the hero.</summary>
public class Player : Fighter
{
    public float Stamina = 100, Focus = 100;
    public bool FocusStrike;
    public const float FocusCost = 34;
    public int Combo, MaxCombo, TotalHits, Slams, RingOuts, Parries, KOs;
    public float ComboTimer, DamageTaken;
    public float CamYaw;
    public InputFrame In;
    int chain;
    float bufLight, bufHeavy, regenDelay;
    Vector3 dodgeDir;
    public const float WalkSpeed = 1.6f, RunSpeed = 4.0f, StrafeSpeed = 2.7f, SprintSpeed = 6.3f;
    public bool Sprinting;
    /// <summary>Heart rate and what it does to him (tunnel vision, auditory exclusion, breathing).</summary>
    public readonly Stress Stress = new();
    public float LastFightTime = -99;
    protected override float Accel => Sprinting ? (new Vector2(Vel.X, Vel.Z).Length() < 2.5f ? 14f : 9f) : 13f;
    protected override float Decel => 17f;

    public override bool CombatStance
    {
        get
        {
            if (Sprinting) return false;
            if (State is FState.Block or FState.Attack) return true;
            if (Time - LastFightTime < 2.5f) return true;
            return Game.I.NearestEnemy(Pos, 5.5f) != null;
        }
    }
    public bool Exhausted => Stamina < 12;

    public Player()
    {
        Name = GameDef.NameOf("hero", "ARJUN"); IsPlayer = true; MaxHP = HP = 100; DownTime = 0.9f;
        BalanceMax = Balance = 100; BalanceRegen = 34;
        Look = Looks.Hero();
        VoiceId = 0;
        // heard breathing once the heart is up: harder and louder as it climbs (mouth breathing past ~120 bpm)
        Stress.OnBreath = (st, inhale) =>
        {
            if (!Sfx.Voices) return;
            float k = U.Clamp01((st.HeartRate - 105) / 80);
            if (k <= 0 || Time - lastVocalT < 0.45f || State is FState.KO or FState.Attack) return;
            if (Sfx.HasRecorded("breath")) { if (inhale) Sfx.PlayAt("breath", HeadPos, 0.15f + 0.5f * k, U.F(0.96f, 1.04f)); }   // a recorded breath is in and out
            else Sfx.PlayAt(Voice.Name(0, inhale ? VoiceKind.BreathIn : VoiceKind.BreathOut, U.I(0, Voice.Variants)), HeadPos, 0.12f + 0.4f * k, U.F(0.96f, 1.04f));
        };
    }
    float calmFor, sighCd = 6, lastHR, windCd; bool windIn = true;

    public override void Think(float dt)
    {
        var g = Game.I;
        ComboTimer -= dt; if (ComboTimer <= 0) Combo = 0;
        bufLight = In.Light ? 0.3f : MathF.Max(0, bufLight - dt);
        bufHeavy = In.Heavy ? 0.3f : MathF.Max(0, bufHeavy - dt);
        regenDelay -= dt;
        Stress.Update(this, dt, CombatStance || Time - LastFightTime < 8 || g?.Screen == Screen.Fight);
        // a sigh when an exchange is over and nobody is on him: the heart high but coming down
        bool clear = State is FState.Idle or FState.Move && g != null && !g.Enemies.Any(e => e.Alive && !e.IsDowned && U.FlatDist(e.Pos, Pos) < 3.5f);
        calmFor = clear ? calmFor + dt : 0; sighCd -= dt;
        if (calmFor > 2.2f && sighCd <= 0 && Stress.HeartRate > 112 && Stress.HeartRate < lastHR) { Vocal(VoiceKind.Sigh, 0.55f); sighCd = U.F(12, 20); }
        lastHR = Stress.HeartRate;
        if (!Game.I.FocusActive) Focus = MathF.Min(100, Focus + 0.8f * dt);
        // Stamina: the punches are cheap (a jab 3, a cross 5), the heavy moves and dodges are what cost; it comes
        // back between combos too - in a blow's recovery, once its work is done - so a fighter who paces himself
        // stays fresh. (It sat below 20 for 44-73% of each autopilot fight: weak blows, guard down.)
        bool recovering = State == FState.Attack && Atk != null && AtkT > Atk.Startup + Atk.Active;
        if (regenDelay <= 0 && !Sprinting && (State is not (FState.Attack or FState.Dodge) || recovering))
            Stamina = MathF.Min(100, Stamina + (recovering ? 12 : State == FState.Block ? 9 : State == FState.Move ? 18 : 24) * dt);
        // winded, and he sounds it: a ragged breath every half second or so, so the player knows without looking
        windCd -= dt;
        if (Exhausted && Alive && !IsDowned && windCd <= 0) { Vocal(windIn ? VoiceKind.BreathIn : VoiceKind.BreathOut, 0.7f); windIn = !windIn; windCd = U.F(0.32f, 0.42f); }

        var camF = U.Dir(CamYaw); var camR = U.Right(CamYaw);
        var wish = camF * In.Move.Y + camR * In.Move.X;
        float wishLen = MathF.Min(1, wish.Length());

        // a sprint ends when he does anything else (it kept him out of his guard stance through a block or a dodge)
        if (State is not (FState.Idle or FState.Move)) Sprinting = false;
        switch (State)
        {
            case FState.Idle:
            case FState.Move:
            {
                if (In.BlockHeld) { SetState(FState.Block); MoveVel = Vector3.Zero; break; }
                if (In.Dodge && Stamina >= 14) { StartDodge(wish); break; }
                if (In.Interact && g.Interact(this)) break;
                if (CounterReady && (bufLight > 0 || bufHeavy > 0)) { DoCounter(); break; }
                if (bufLight > 0) { DoLight(wish); break; }
                if (bufHeavy > 0) { DoHeavy(wish); break; }

                // sprint whenever it is held with the stick pushed, in a fight too (getting away from the gang is what
                // it is for): it used to need 12 stamina, which a fight rarely leaves, so Shift often did nothing
                // near them. A winded sprint is slower, not refused.
                bool wasSprinting = Sprinting;
                Sprinting = In.Sprint && wishLen > 0.35f && Stamina > (wasSprinting ? 0.5f : 3f);
                if (Sprinting) { Stamina = MathF.Max(0, Stamina - 6 * dt); regenDelay = MathF.Max(regenDelay, 0.3f); }
                var near = g.NearestEnemy(Pos, 4.6f);
                bool fight = CombatStance;
                float speed = Sprinting ? SprintSpeed : In.Walk || wishLen < 0.45f ? WalkSpeed : fight ? StrafeSpeed : RunSpeed;
                speed *= SpeedMul * (Exhausted ? (Sprinting ? 0.85f : 0.8f) : 1f);
                if (Sprinting) wishLen = 1;   // a sprint is a sprint: not scaled down by a half-pushed stick
                if (wishLen > 0.1f)
                {
                    var wdir = wish / MathF.Max(0.001f, wish.Length());
                    if (fight && near != null)
                    {
                        // boxer footwork: keep facing the opponent and step in any direction
                        Facing = U.RotateTowards(Facing, U.YawTo(Pos, near.Pos), 9f * dt);
                        MoveVel = wdir * speed * wishLen;
                    }
                    else
                    {
                        // free running: the body turns toward the stick at a limited rate and the run follows the body,
                        // so changes of direction carve natural arcs instead of snapping
                        // From a standstill or a guard (facing a thug) a sprint starts with a pivot: the body turns at
                        // once toward where he wants to go and he drives off that way. Only at speed does the turn
                        // slow down and the run carve an arc. (Before, a sprint away from the man he faced turned at
                        // 4.8 rad/s while the run went mostly the way the body faced - straight into the gang - and then
                        // braked to 15% speed as a 'sharp reversal'.)
                        float v0 = new Vector2(Vel.X, Vel.Z).Length();
                        float fast = U.Clamp01((v0 - 1.5f) / 3f);
                        float turnRate = Sprinting ? U.Lerp(16f, 4.8f, fast) : speed > 3 ? U.Lerp(13f, 7.5f, fast) : 11f;
                        float want = MathF.Atan2(wdir.X, wdir.Z);
                        float diff = MathF.Abs(U.Wrap(want - Facing));
                        Facing = U.RotateTowards(Facing, want, turnRate * dt);
                        var bodyDir = U.Dir(Facing);
                        // a sharp reversal at speed plants the feet first
                        float follow = diff > 2.2f && v0 > 3.2f ? 0.3f : 1f;
                        MoveVel = U.Norm(Vector3.Lerp(bodyDir, wdir, U.Lerp(1f, 0.2f, fast))) * speed * wishLen * follow;
                    }
                    State = FState.Move;
                }
                else
                {
                    MoveVel = Vector3.Zero;
                    State = FState.Idle;
                    if (near != null) Facing = U.RotateTowards(Facing, U.YawTo(Pos, near.Pos), 6f * dt);
                }
                break;
            }

            case FState.Attack:
                bool cancel = AtkT > Atk.Startup + Atk.Active * 0.6f;
                // the jump kick is still in the air after contact: nothing starts until both feet are down
                // (the capture lands ~0.2 s after the kick, two-fifths into the recovery)
                if (Atk.Kind == AtkKind.JumpKick) cancel = AtkT > Atk.Startup + Atk.Active + Atk.Recovery * 0.45f;
                if (cancel && In.Dodge && Stamina >= 14) { StartDodge(wish); break; }
                if (cancel && Atk.Kind != AtkKind.Throw)
                {
                    if (bufLight > 0) DoLight(wish);
                    else if (bufHeavy > 0) DoHeavy(wish);
                }
                break;

            case FState.Block:
                if (CounterReady && (bufLight > 0 || bufHeavy > 0)) { DoCounter(); break; }   // after a parry
                MoveVel = wish * 1.3f;
                var t = g.NearestEnemy(Pos, 6f);
                if (t != null) Facing = U.DampAngle(Facing, U.YawTo(Pos, t.Pos), 12, dt);
                if (In.Dodge && Stamina >= 14) { StartDodge(wish); break; }
                if (!In.BlockHeld) SetState(FState.Idle);
                break;

            case FState.Dodge:
            {
                // the defence's footwork, still facing the threat; the counter can be thrown as he comes out of it
                float k = StateT / DodgeTime;
                var (_, dist) = Defence.Footwork(DodgeType);
                MoveVel = dodgeDir * (dist / DodgeTime * 1.67f * (1 - 0.8f * k)) * SpeedMul;
                if (counterFrom == null && StateT < DodgeTime * 0.6f)
                {   // dodged a moment before the blow was thrown (reading the man, not the punch): it still counts as
                    // getting out of its way once it comes - the counter and the slow-motion shot follow as usual
                    var late = FindThreat();
                    if (late != null) { counterFrom = late; counterUntil = Time + (DodgeTime - StateT) + 0.5f; Game.I.BeginDodgeCine(this, late, DodgeType); }
                }
                if (counterFrom != null && counterFrom.Alive) Facing = U.DampAngle(Facing, U.YawTo(Pos, counterFrom.Pos), 10, dt);
                if (StateT > DodgeTime * 0.55f && CounterReady && (bufLight > 0 || bufHeavy > 0)) { DoCounter(); break; }
                if (StateT > DodgeTime) SetState(FState.Idle);
                break;
            }

            default:
                MoveVel = Vector3.Zero;
                break;
        }
    }


    /// <summary>What is coming at him: the nearest blow already on its way (wind-up or landing).</summary>
    protected override Fighter GazeTarget() => base.GazeTarget() ?? Game.I.NearestEnemy(Pos, 4.5f);

    Fighter FindThreat()
    {
        // (every attacker: the gang, Vicky and the Master; a rush or a flying kick starts from further away, so the
        // distance allowed is the blow's own reach plus how far it carries him during the wind-up)
        Fighter threat = null; float soonest = float.MaxValue;
        foreach (var e in Game.I.Fighters)
        {
            if (e == this || !e.Alive || e.IsDowned || e.State != FState.Attack || e.Atk == null || e.LockTarget != this) continue;
            float reach = MathF.Max(3.6f, e.Atk.Range + e.Atk.Approach + e.Atk.Lunge * e.Atk.Startup + 0.6f) * e.Scale;
            if (e.AtkT > e.Atk.Startup + e.Atk.Active + 0.05f || U.FlatDist(e.Pos, Pos) > reach) continue;
            float eta = (e.Atk.Startup - e.AtkT) / MathF.Max(0.2f, e.AtkSpeed);
            if (eta < soonest) { soonest = eta; threat = e; }
        }
        return threat;
    }

    void Spend(float s) { Stamina = MathF.Max(0, Stamina - s); regenDelay = 0.3f; }

    void StartDodge(Vector3 wish)
    {
        Spend(14);
        var threat = FindThreat();
        if (threat != null) Facing = U.YawTo(Pos, threat.Pos);
        var stick = wish.LengthSquared() > 0.01f ? new Vector2(Vector3.Dot(U.Norm(wish), Rt), Vector3.Dot(U.Norm(wish), Fwd)) : Vector2.Zero;
        DodgeType = Defence.Choose(threat?.Atk, stick);
        DodgeTime = Defence.Duration(DodgeType);
        var (fd, _) = Defence.Footwork(DodgeType);
        dodgeDir = fd.LengthSquared() > 0.01f ? U.Norm(Rt * fd.X + Fwd * fd.Y) : Vector3.Zero;
        DodgeLocal = fd;
        counterFrom = threat; counterUntil = Time + DodgeTime + 0.5f; counterAtk = null;
        SetState(FState.Dodge);
        Sfx.Play("step", 0.7f, 1.1f);
        Dodges++;
        if (threat != null) Game.I.BeginDodgeCine(this, threat, DodgeType);
    }

    // ---- the counter that follows from the defence
    Fighter counterFrom; float counterUntil;
    public bool IsCounter;
    public int Dodges, Counters;
    bool CounterReady => counterFrom != null && Time < counterUntil && counterFrom.Alive && !counterFrom.IsDowned && Held == null;
    /// <summary>A counter can be thrown now (or as soon as the defence allows it).</summary>
    public bool CounterOpen => CounterReady;
    AttackDef counterAtk;

    /// <summary>He parried a blow: the man is off balance, a counter is on (the straight right, or the push kick).</summary>
    public void OnParried(Fighter attacker)
    {
        counterFrom = attacker; counterUntil = Time + 1.1f; counterAtk = null; DodgeType = DodgeKind.PullBack;   // cross or push kick
    }

    void DoCounter()
    {
        // the button decides: kick (the more recent press, if both are buffered) or punch
        bool kick = bufHeavy > 0 && bufHeavy >= bufLight;
        var a = counterAtk ?? Defence.Counter(DodgeType, kick);
        counterAtk = null;
        var t = counterFrom;
        bufLight = bufHeavy = 0; counterFrom = null;
        LockTarget = t; Facing = U.YawTo(Pos, t.Pos);
        chain = 0;
        Begin(a);
        IsCounter = true;
        // he hits a man who has just thrown everything into a miss: still moving in, guard open
        bool open = t.State == FState.Attack && t.AtkT > t.Atk.Startup;
        AtkPower *= open ? 1.35f : 1.15f;
        Counters++;
        Fx.Text(Pos + new Vector3(0, 2.2f, 0), kick ? "COUNTER KICK" : "COUNTER", U.C(255, 230, 140), 22, 0.8f);
        Game.I.OnCounter(this, t);
    }

    void DoLight(Vector3 wish)
    {
        bufLight = 0;
        bool chaining = State == FState.Attack;
        var dir = wish.LengthSquared() > 0.01f ? U.Norm(wish) : Fwd;
        if (Held != null && Held.Def.Throwable) { Lock(dir, 12f); Begin(AttackDef.Throw); return; }
        if (Held != null) { Lock(dir, 3.2f); Begin(AttackDef.WeaponSwing); return; }

        var standing = Game.I.BestTarget(Pos, dir, 2.4f, false);
        var downed = Game.I.BestTarget(Pos, dir, 2.0f, true);
        if (downed != null && (standing == null || U.FlatDist(Pos, downed.Pos) + 0.6f < U.FlatDist(Pos, standing.Pos)))
        {
            LockTarget = downed; Facing = U.YawTo(Pos, downed.Pos);
            chain = 0; Begin(AttackDef.Stomp); return;
        }
        chain = chaining ? chain + 1 : 0;
        if (chain > 3) chain = 0;
        var seq = new[] { AttackDef.Jab, AttackDef.Cross, AttackDef.Hook, AttackDef.Uppercut };
        Lock(dir, 3.2f);
        Begin(seq[chain]);
    }

    void DoHeavy(Vector3 wish)
    {
        bufHeavy = 0;
        var dir = wish.LengthSquared() > 0.01f ? U.Norm(wish) : Fwd;
        bool attacking = State == FState.Attack;
        if (Held != null && Held.Def.Throwable) { Lock(dir, 12f); Begin(AttackDef.Throw); return; }
        if (Held != null) { Lock(dir, 3.2f); Begin(AttackDef.WeaponSmash); return; }
        // kicks chain like punches: kick, kick, kick = push kick -> side kick -> jump kick (then round again);
        // a kick straight after a punch is the roundhouse
        var next = !attacking ? AttackDef.FrontKick : Atk.Kind switch
        {
            AtkKind.FrontKick => AttackDef.SideKick,
            AtkKind.SideKick => AttackDef.JumpKick,
            AtkKind.Jab or AtkKind.Cross or AtkKind.Hook => AttackDef.SpinKick,
            _ => AttackDef.FrontKick
        };
        Lock(dir, next == AttackDef.JumpKick ? 4.2f : 3.4f);
        Begin(next);
        chain = 0;
    }

    void Begin(AttackDef a)
    {
        IsCounter = false;
        bool tired = Stamina < a.Stamina;
        AtkPower = tired ? 0.6f : 1f;
        AtkSpeed = tired ? 0.72f : (Injury > 0.6f ? 0.85f : 1f);
        // focus strike: hold Q with an attack - slow motion, close-up, a cleaner and heavier blow
        FocusStrike = false;
        if (In.Focus && a.Kind != AtkKind.Throw && (Focus >= FocusCost || Game.I.FocusActive))
        {
            if (!Game.I.FocusActive) Focus -= FocusCost;
            FocusStrike = true;
            AtkPower = 1.35f; AtkSpeed = 1f;
        }
        Spend(a.Stamina);
        LastFightTime = Time;
        StartAttack(a);
        Game.I.OnHeroAttack(this);
        if (FocusStrike) Game.I.BeginFocus(this);
    }

    void Lock(Vector3 dir, float range)
    {
        LockTarget = Game.I.BestTarget(Pos, dir, range, false);
        if (LockTarget != null) Facing = U.YawTo(Pos, LockTarget.Pos);
        else Facing = MathF.Atan2(dir.X, dir.Z);
    }

    public void OnDealtHit(float dmg)
    {
        // (from the blow's own damage, before the difficulty's scaling: scaled, it refilled 1.7x as fast on Normal
        // and the focus strike's slow motion ran up to a third of the fight)
        Focus = MathF.Min(100, Focus + 4 + dmg / MathF.Max(0.5f, Game.I?.HeroDamage ?? 1) * 0.12f);
        Combo++; ComboTimer = 1.8f; TotalHits++;
        MaxCombo = Math.Max(MaxCombo, Combo);
    }

    public override HitResult ReceiveHit(Fighter attacker, AttackDef a, float dmg, Vector3 dir)
    {
        float before = HP;
        LastFightTime = Time;
        // a counter is his moment: through its wind-up and landing, blows from the others still hurt but do not
        // stop it (it was cut off before it landed in 6 of 17 counters the autopilot threw) - a knockdown or a
        // knockout still does
        bool committed = State == FState.Attack && IsCounter && Atk != null && AtkT < Atk.Startup + Atk.Active;
        float armor = ArmorPower;
        if (committed) ArmorPower = 999;
        var r = base.ReceiveHit(attacker, a, dmg, dir);
        ArmorPower = armor;
        if (r == HitResult.Blocked)
        {
            Spend(dmg * 2.2f);
            if (Stamina <= 0) { StunTime = 0.9f; SetState(FState.Stagger); Sfx.Play("heavy", 0.6f, 1.3f); }
        }
        if (r is HitResult.Hit or HitResult.KO or HitResult.Down or HitResult.Armored)
        {
            DamageTaken += before - HP;
            Combo = 0;
            Game.I.Cam.OnHeroHit(dir, a.Power, a.Zone);
        }
        return r;
    }

    public override float WallImpact(float speed, Vector3 normal)
    {
        float d = base.WallImpact(speed, normal);
        if (d > 0) { DamageTaken += d; Game.I.Cam.OnHeroHit(-normal, 40, Zone.Body); }
        return d;
    }

    // he breathes at the rate his heart drives: deeper and faster as the fight goes on
    protected override Pose Stance() => CombatStance
        ? Anim.HeroGuard(Stress.BreathPhase / 3.2f, Math.Clamp(1 + (Stress.HeartRate - 95) / 45, 0.8f, 2.6f))
        : Anim.Relaxed(Time);

    protected override void Modify(ref Pose p)
    {
        float tired = U.Clamp01(1 - Stamina / 45f);
        if (State is FState.Idle or FState.Move or FState.Block && CombatStance)
        {
            // fatigue: hands drop, shoulders heave
            p.LShP -= tired * 18; p.RShP -= tired * 14; p.LElb -= tired * 12;
            p.Bob += MathF.Sin(Time * 7) * 0.012f * tired;
            p.HeadP += tired * 8;
        }
        // injury: hunch and favour one side
        p.LeanF += Injury * 8; p.LeanS += Injury * 1.5f; p.HeadP += Injury * 5;   // (a hurt man stoops; a steady sideways list read as a tilt)
    }
}
