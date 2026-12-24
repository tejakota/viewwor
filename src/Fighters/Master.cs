using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>
/// The Master. Arrives when the clock hits zero and fights Arjun for real: his own AI, real hits, real blocks.
/// He can be hit, but he barely flinches and cannot be put down - the fight ends only one way.
/// </summary>
public class MasterNpc : Fighter
{
    public Vector3 Target;
    public bool Arrived;
    float cooldown = 1.0f, sayCd;
    AttackDef next;
    Fighter grabbed; float grabT;

    public static readonly AttackDef Stomp = new() { Kind = AtkKind.Stomp, Startup = 0.4f, Active = 0.1f, Recovery = 0.5f, Damage = 16, Range = 1.7f, Arc = 100, Power = 0, Push = 0, OnlyDowned = true, Lunge = 1.5f, Zone = Zone.Body, Hitstop = 0.1f, Sfx = "heavy" };

    public MasterNpc()
    {
        Name = GameDef.NameOf("master", "THE MASTER");
        MaxHP = HP = 999; Scale = 1.3f; Radius = 0.55f;
        BalanceMax = Balance = 600; BalanceResist = 0.8f; ArmorPower = 70; BalanceRegen = 200;
        Look = Looks.Master();
        VoiceId = 2; VoicePitch = 0.9f;
    }

    void Say(string s, float cd = 4)
    {
        if (sayCd > 0) return;
        Fx.Say(this, s, 2.8f); sayCd = cd;
    }

    public override void Think(float dt)
    {
        var hero = Game.I.Hero;
        sayCd -= dt;
        cooldown -= dt;

        if (grabbed != null)
        {
            grabT += dt;
            MoveVel = Vector3.Zero;
            grabbed.Pos = Pos + Fwd * 0.85f * Scale + new Vector3(0, 0.25f * MathF.Min(1, grabT * 4), 0);
            grabbed.Facing = Facing + MathF.PI;
            if (grabT > 0.6f)
            {
                var victim = grabbed; grabbed = null;
                victim.Pos.Y = 0;
                var dir = U.Dir(Facing + 0.5f);
                Game.I.ApplyRawHit(this, victim, AttackDef.MasterGrab, AttackDef.MasterGrab.Damage, dir);
                victim.StartFall(dir, AttackDef.MasterGrab.Push);
                Fx.Shake(0.45f);
                Sfx.Play("boom", 0.9f);
            }
            return;
        }

        if (State == FState.Entering)
        {
            var to = U.Flat(Target - Pos);
            if (to.Length() < 0.4f) { SetState(FState.Idle); IgnoreBounds = false; Arrived = true; Say("Time's up, boy.", 5); }
            else { var d = U.Norm(to); MoveVel = d * 1.7f; Facing = U.DampAngle(Facing, MathF.Atan2(d.X, d.Z), 6, dt); if (StateT % 0.75f < dt) { Sfx.Play("boom", 0.7f, 1.3f); Fx.Shake(0.12f); } }
            return;
        }
        if (State == FState.Attack || Busy || State == FState.Victory) { if (State != FState.Attack) MoveVel = Vector3.Zero; return; }
        if (State == FState.Block) { MoveVel = Vector3.Zero; if (StateT > 0.45f) { SetState(FState.Idle); cooldown = 0; } return; }

        if (!hero.Alive)
        {
            MoveVel = Vector3.Zero;
            if (State != FState.Victory) { SetState(FState.Victory); }
            return;
        }

        float dist = U.FlatDist(Pos, hero.Pos);
        var toHero = U.Norm(U.Flat(hero.Pos - Pos));
        Facing = U.DampAngle(Facing, MathF.Atan2(toHero.X, toHero.Z), 6, dt);

        if (hero.State == FState.Down)
        {
            if (dist > 1.5f) MoveVel = toHero * 2.2f;
            else if (cooldown <= 0) { LockTarget = hero; StartAttack(Stomp); cooldown = 1.4f; Say(U.Pick(new[] { "Stay down.", "Nobody saves you now." }), 5); }
            else MoveVel = Vector3.Zero;
            return;
        }
        if (hero.IsDowned) { MoveVel = toHero * U.Clamp(dist - 2.2f, -1, 1) * 1.5f; return; }

        next ??= Choose(hero);
        float reach = next.Range * Scale * 0.8f + hero.Radius;
        if (dist > reach)
        {
            // walks with intent; charges if Arjun tries to keep distance
            float spd = dist > 4.5f ? 5.3f : 2.6f;
            MoveVel = toHero * spd;
            if (dist > 6 && U.Chance(dt * 0.3f)) Say(U.Pick(new[] { "Running won't save you.", "There is nowhere to go." }), 6);
        }
        else
        {
            MoveVel = Vector3.Zero;
            if (cooldown <= 0)
            {
                LockTarget = hero; AtkPower = 1; AtkSpeed = 1;
                if (next.Grab) Say("Come here.", 4);
                StartAttack(next);
                next = null;
            }
        }
    }

    AttackDef Choose(Player hero)
    {
        if (hero.State == FState.Block && U.Chance(0.6f)) return AttackDef.MasterGrab;
        if (hero.State == FState.Stagger) return AttackDef.MasterSmash;
        float r = U.F(0, 1);
        if (r < 0.18f) return AttackDef.MasterGrab;
        if (r < 0.32f) return AttackDef.MasterSmash;
        if (r < 0.66f) return AttackDef.MasterHook;
        return AttackDef.MasterBody;
    }

    protected override void OnAttackEnd() { cooldown = U.F(0.35f, 0.9f); }

    /// <summary>Called by the game when the grab connects.</summary>
    public void BeginGrab(Fighter victim)
    {
        grabbed = victim; grabT = 0;
        victim.SetState(FState.Grabbed);
        victim.Grabber = this;
        if (victim.Held != null) Game.I.DropHeld(victim);
    }

    public void SeeHeroAttack(Player hero)
    {
        if (State is not (FState.Idle or FState.Move)) return;
        if (U.FlatDist(Pos, hero.Pos) > 3f) return;
        if (U.Chance(0.5f)) { SetState(FState.Block); MoveVel = Vector3.Zero; }
    }

    public override HitResult ReceiveHit(Fighter attacker, AttackDef a, float dmg, Vector3 dir)
    {
        var r = base.ReceiveHit(attacker, a, dmg * 0.6f, dir);
        if (HP < MaxHP * 0.35f) { HP = MaxHP * 0.35f; Say("Is that all?", 5); }
        if (r == HitResult.Hit && U.Chance(0.5f)) cooldown = 0; // answers hits with hits
        return r;
    }

    protected override Pose Stance() => Anim.MasterIdle(Time);
    protected override float Accel => 6f;
    protected override float Decel => 9f;
    public override bool CombatStance => false;

    protected override bool CustomPose(out Pose p, out bool snap)
    {
        snap = false; p = default;
        if (State == FState.Victory) { p = Anim.MasterIdle(Time); p.HeadP = 22; return true; }
        if (State == FState.Block) { p = Anim.Block(Time); p.LShP += 6; p.LShR += 6; return true; }   // the lead arm a little higher and out
        return false;
    }
}
