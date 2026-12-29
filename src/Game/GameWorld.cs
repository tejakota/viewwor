using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>Combat resolution, world collision, props, items and projectiles.</summary>
public partial class Game
{
    static readonly AttackDef ThrownHit = new() { Kind = AtkKind.Throw, Damage = 0, Power = 48, Push = 3.2f, Zone = Zone.Body, Hitstop = 0.06f, Sfx = "thud" };
    static readonly AttackDef BarrelHit = new() { Kind = AtkKind.Throw, Damage = 10, Power = 80, Push = 4.5f, Zone = Zone.Legs, Hitstop = 0.05f, Sfx = "clang", Unblockable = true };

    // ---------------------------------------------------------------- attacks
    /// <summary>The most recent blow that connected (for the autotest's contact frames).</summary>
    public (Fighter attacker, Fighter target, AtkKind kind, HitResult res)? LastContact;
    /// <summary>Test (LB_IMPACT=1): for each blow, how far the old fixed effect spot was from where it really landed,
    /// and the striking surface's gap to the skin.</summary>
    public static List<(string kind, string res, float err, float gap)> ImpactLog = Environment.GetEnvironmentVariable("LB_IMPACT") == "1" ? new() : null;

    /// <summary>Is the target where this blow's fist / foot / elbow goes: at striking distance (plus the given slack,
    /// in metres at scale 1), at the height the limb travels at, in the line it travels along.</summary>
    public static string LandWhy = "";
    public bool LimbCanLand(Fighter attacker, AttackDef a, in Clips.Strike st, Fighter t, float extra)
    {
        float need = attacker.ZoneContact(st, a, t, out var zone);
        var toZone = U.Flat(zone - attacker.Pos);
        // (the player's blows get a little more room - a hand's width - and angle: a game's assist that a
        // player feels as 'it landed' where the strict test whiffed against a man circling)
        float slack = (attacker.IsPlayer ? 0.2f : 0.12f) + extra;
        float strikeY0 = attacker.Pos.Y + st.Pos.Y * attacker.Scale;
        LandWhy = $"short by {(toZone.Length() - need) * 100:0} cm (slack {slack * 100:0}), height off {(zone.Y - strikeY0) * 100:0} cm, angle {(toZone.Length() > 0.01f ? MathF.Acos(Math.Clamp(Vector3.Dot(toZone / toZone.Length(), U.Dir(attacker.Facing + Fighter.StrikeYaw(st))), -1, 1)) * 57.3f : 0):0} deg";
        if (toZone.Length() > need + slack * attacker.Scale) return false;
        // and at the height the limb is travelling: a ducked or fallen target is not hit
        float strikeY = attacker.Pos.Y + st.Pos.Y * attacker.Scale;
        if (MathF.Abs(zone.Y - strikeY) > (a.Zone == Zone.Head ? (attacker.IsPlayer ? 0.26f : 0.22f) : 0.38f) * t.Scale) return false;
        var limbDir = U.Dir(attacker.Facing + Fighter.StrikeYaw(st));
        if (toZone.Length() > 0.3f && Vector3.Dot(toZone / toZone.Length(), limbDir) < MathF.Cos((attacker.IsPlayer ? 35f : 25f) * MathF.PI / 180f)) return false;
        return true;
    }

    public void ResolveAttack(Fighter attacker)
    {
        var a = attacker.Atk;
        float reach = a.UsesWeapon && attacker.Held != null ? attacker.Held.Def.Reach : 0;
        float range = a.Range * attacker.Scale + reach;
        float cosArc = MathF.Cos(a.Arc * 0.5f * MathF.PI / 180f);

        IEnumerable<Fighter> targets;
        if (attacker.IsPlayer) { targets = Enemies; if (Master != null) targets = targets.Append(Master); }
        else targets = new Fighter[] { Hero };

        // a fist, foot or elbow is one solid thing: it lands on one body - the one it was aimed at, tried first
        bool oneBody = !a.UsesWeapon && Clips.Contact(a, out _);
        var order = targets.ToList();
        if (attacker.LockTarget != null && order.Remove(attacker.LockTarget)) order.Insert(0, attacker.LockTarget);
        foreach (var t in order)
        {
            if (oneBody && attacker.HitSet.OfType<Fighter>().Any()) break;
            if (t == attacker || attacker.HitSet.Contains(t) || !t.Alive) continue;
            var to = U.Flat(t.Pos - attacker.Pos);
            float d = to.Length() - t.Radius;
            var dir = to.Length() > 0.01f ? to / to.Length() : attacker.Fwd;
            if (!a.UsesWeapon && Clips.Contact(a, out var st))
            {
                // the blow lands only where the striking fist / foot / elbow actually is: within a few centimetres of
                // the body's surface, along the line the limb travels
                bool last = attacker.AtkT >= a.Startup + a.Active - 1f / 50f;
                if (!LimbCanLand(attacker, a, st, t, 0)) { if (last && t == attacker.LockTarget) EngineLog.Miss(attacker, t, a, "not there: " + LandWhy); continue; }
                if (Phys.On && !a.OnlyDowned && attacker.HasBones && t.HasBones && t.Hittable)
                {   // and it is counted when the fist / foot, as drawn, has reached him - not at the first moment of the
                    // active window while it is still on its way (the last step of the window: within a hand's breadth)
                    attacker.ImpactPoint(a, t, out float sg);
                    // (stopped on him in the last step - on the arm he holds in its way too, which then gives - it has met him)
                    if (Phys.LimbGuard && attacker.Touched == t && attacker.TouchedT > attacker.Time - 0.04f) sg = MathF.Min(sg, 0);
                    // (not while the blow's clock is waiting for a limb that is at its speed: it is still on its way, and
                    // the window does not close before it is there)
                    bool lastChance = attacker.AtkT >= a.Startup + a.Active - 1f / 50f
                                      && !(Phys.LimbGuard && Phys.PaceLoop && attacker.StrikeLag > 0.01f * attacker.Scale && attacker.StrikeLagT > attacker.Time - 0.05f);
                    // (at the window's end a limb still a hand's breadth away counts only if it is arriving: closing, in
                    // this step, at least what is left. A fist that has stopped 7 cm short - the arm at its length -
                    // has missed; it used to be counted from there.)
                    bool same = attacker.GapOf == t && attacker.GapAtk == a && attacker.GapT > attacker.Time - 0.05f;
                    float closed = same ? attacker.GapWas - sg : float.MaxValue;
                    attacker.GapOf = t; attacker.GapAtk = a; attacker.GapT = attacker.Time; attacker.GapWas = sg;
                    bool arriving = !Phys.StrictContact || closed >= sg - 0.035f * t.Scale;
                    if (!float.IsNaN(sg) && sg > 0.035f * t.Scale && !(lastChance && sg < 0.12f * t.Scale && arriving)) { if (last && t == attacker.LockTarget) EngineLog.Miss(attacker, t, a, $"limb {sg * 100:0} cm from the skin; " + LandWhy); continue; }
                }
            }
            else
            {
                if (d > range) continue;
                if (a.Arc < 360 && d > 0.25f && Vector3.Dot(dir, attacker.Fwd) < cosArc) continue;
                // a swung stick lands when the stick, as drawn, actually reaches him - not at the first moment of the
                // blow's active window while it is still overhead (it then landed ~70 ms early, 1-2 m from his
                // body)
                if (a.UsesWeapon && attacker.Held != null && attacker.HasBones && t.HasBones)
                {
                    attacker.ImpactPoint(a, t, out float sg);
                    bool lastChance = attacker.AtkT >= a.Startup + a.Active - 1f / 50f;
                    // at the window's end a stick within a hand's breadth (one frame of the swing) still counts; one that
                    // never came near him is a miss, not a hit from 30-50 cm away
                    if (!(sg < 0.12f * t.Scale) && !(lastChance && sg < 0.22f * t.Scale)) continue;
                }
            }
            attacker.HitSet.Add(t);

            if (a.Grab && attacker is MasterNpc m)
            {
                if (t.Hittable && t.State != FState.Dodge) { m.BeginGrab(t); Sfx.Play("heavy", 0.8f, 0.8f); Fx.Shake(0.2f); }
                continue;
            }
            float dmg = a.UsesWeapon && attacker.Held != null ? attacker.Held.Def.Damage * (a.Kind == AtkKind.WeaponSmash ? 1.4f : 1f) : a.Damage;
            dmg *= attacker.AtkPower * (attacker.IsPlayer ? HeroDamage : 1) * (Phys.On ? attacker.IsPlayer ? Phys.HeroBlow : attacker is Enemy ? Phys.GangBlow : 1 : 1);
            EngineLog.PreHit(attacker, t, a);
            var res = t.ReceiveHit(attacker, a, dmg, dir);
            EngineLog.PostHit(attacker, t, a, res);
            if (res is not (HitResult.Miss or HitResult.Parried)) attacker.Connected = t;
            if (res is HitResult.Hit or HitResult.KO or HitResult.Down or HitResult.Blocked) LastContact = (attacker, t, a.Kind, res);
            AfterHit(attacker, t, a, res, dir, dmg);
        }

        if (attacker.IsPlayer)
        {
            foreach (var p in Arena.Props)
            {
                if (p.Broken || attacker.HitSet.Contains(p) || (p.Kind != PropKind.Breakable && p.Kind != PropKind.Barrel)) continue;
                var cp = new Vector3(U.Clamp(attacker.Pos.X, p.Pos.X - p.HX, p.Pos.X + p.HX), 0, U.Clamp(attacker.Pos.Z, p.Pos.Z - p.HZ, p.Pos.Z + p.HZ));
                var to = U.Flat(cp - attacker.Pos); float d = to.Length();
                if (d > range * 0.9f) continue;
                if (d > 0.2f && Vector3.Dot(to / d, attacker.Fwd) < cosArc) continue;
                attacker.HitSet.Add(p);
                if (p.Kind == PropKind.Barrel)
                {
                    bool kick = a.Kind is AtkKind.FrontKick or AtkKind.SpinKick or AtkKind.SideKick or AtkKind.JumpKick or AtkKind.WeaponSmash;
                    p.Vel = attacker.Fwd * (kick ? 8.5f : 4f);
                    Sfx.PlayVar("clang", 0.7f); Fx.Shake(0.05f);
                }
                else
                {
                    DamageProp(p, a.Power >= 40 || a.UsesWeapon ? 2 : 1, attacker.Fwd);
                    if (a.UsesWeapon) WearWeapon(attacker, 1, cp + new Vector3(0, 0.6f, 0));
                }
            }
        }
    }

    void AfterHit(Fighter attacker, Fighter t, AttackDef a, HitResult res, Vector3 dir, float dmg)
    {
        Scripts.Each(sc => sc.Hit(this, attacker, t, a, res));
        // the impact effects go where the blow really lands: the skin (or blocking forearm) the knuckles, instep,
        // elbow or stick touch, as drawn - not a fixed spot in front of the head or chest
        var fixedSpot = (a.Zone == Zone.Head ? t.HeadPos : a.Zone == Zone.Legs ? t.Pos + new Vector3(0, 0.5f, 0) : t.Chest) - dir * 0.18f * t.Scale;
        var real = attacker.ImpactPoint(a, t, out float gapNow, out var skinN);
        // a blow that is still short (a shove from its full reach) puts the splash on the nearest skin all the same,
        // as long as there is a surface within reach of it; the fixed spot is the last resort
        bool onSkin = real.HasValue && gapNow < 1f;
        var contact = onSkin ? real!.Value : fixedSpot;
        // lift it a couple of centimetres off the surface, so the ripple is not half buried in the skin
        if (onSkin) contact += skinN * 0.02f * t.Scale; else skinN = -dir;
        if (ImpactLog != null && real is { } rp2) ImpactLog.Add((a.Kind.ToString(), res.ToString(), (fixedSpot - rp2).Length(), gapNow));
        switch (res)
        {
            case HitResult.Miss: return;
            case HitResult.Parried:
                attacker.StunTime = 0.9f; attacker.SetState(FState.Stagger);
                // (thrown back by his own blow turned aside: a push of ~70 N.s, 1 m/s - not 2.2 m/s from a forearm)
                attacker.Knock = dir * (Phys.On ? 1.0f : 2.2f);
                Sfx.Play("block", 1f, 1.4f);
                Fx.Spark(contact, U.C(255, 240, 200), 6, 3);
                Hero.Parries++;
                Cam.OnParry();
                Fx.Stop(0.06f);
                Fx.Text(contact + new Vector3(0, 0.3f, 0), "PARRY", U.C(255, 230, 140), 22, 0.8f);
                // the parry opens the counter: slow motion, and a strike now is a counter (as after a defence)
                if (t is Player hp) { hp.OnParried(attacker); BeginParryCine(hp, attacker); }
                return;
            case HitResult.Blocked:
                Sfx.PlayVar("block", 0.8f);
                Fx.Impact(contact, dir, 8, skinN);
                Fx.Stop(0.03f);
                if (attacker.IsPlayer) Cam.OnLanded(a, res);
                if (a.UsesWeapon) WearWeapon(attacker, 1, contact);
                return;
        }
        float sv = res == HitResult.Armored ? 0.6f : 1f;
        if (!Sfx.Recorded) Sfx.PlayVar(a.UsesWeapon && attacker.Held != null ? attacker.Held.Def.HitSfx : a.Sfx, sv);
        else if (a.UsesWeapon && attacker.Held != null)
        {   // a stick or pipe on a body: the dull blow on flesh, with a little of the stick's own ring
            Sfx.PlayAt("heavy", t.Chest, sv, U.F(0.9f, 1.05f));
            Sfx.PlayAt(attacker.Held.Def.HitSfx, t.Chest, 0.35f * sv, U.F(0.95f, 1.08f));
        }
        else Sfx.PlayAt(a.Sfx, t.Chest, sv, U.F(0.9f, 1.1f));
        if (res is HitResult.Down or HitResult.KO) Sfx.PlayVar("heavy", 0.7f);
        Fx.Impact(contact, dir, a.Power * attacker.AtkPower, skinN);
        // the freeze on impact and the shake grow with the blow's momentum (a jab ~17 N·s, a kick ~150 N·s)
        float J = t.LastImpulse.Length();
        if (!a.UsesWeapon && Clips.Contact(a, out _))
        {
            Fx.Stop(Math.Clamp(0.028f + J * 0.00055f, 0.028f, 0.11f) * (res == HitResult.KO ? 1.6f : 1f));
            if (t.IsPlayer || attacker.IsPlayer) Fx.Shake(MathF.Min(0.3f, J * 0.0016f));
        }
        else Fx.Stop(a.Hitstop * (res == HitResult.KO ? 1.8f : 1f));
        if (attacker.IsPlayer && Hero.IsCounter) OnCounterLanded(t, res, contact, dir);
        if (attacker.IsPlayer && Hero.FocusStrike) OnFocusLanded();
        if (attacker.IsPlayer && Hero.FocusStrike)
        {
            Fx.Stop(0.06f);
            Fx.Impact(contact, dir, 120, skinN);
            Fx.Shake(0.25f);
            Sfx.Play("heavy", 1f, 0.7f);
        }
        if (attacker.IsPlayer)
        {
            Hero.OnDealtHit(dmg);
            Cam.OnLanded(a, res);
            if (a.UsesWeapon) WearWeapon(attacker, a.Kind == AtkKind.WeaponSmash ? 2 : 1, contact);
            if (res == HitResult.KO && t is Enemy en && en.IsBoss) Fx.Slow(0.2f, 1.2f);
            else if (res == HitResult.KO && !DodgeCineActive && !FocusActive) { if (!CineCooling) Fx.Slow(0.45f, 0.35f); else Fx.Stop(0.06f); Cam.OnKnockout(); }   // a beat on the knockout (a freeze only, right after another slow-motion shot)
        }
    }

    /// <summary>Damage applied outside a normal swing (e.g. the Master's throw).</summary>
    public void ApplyRawHit(Fighter attacker, Fighter victim, AttackDef a, float dmg, Vector3 dir)
    {
        float before = victim.HP;
        victim.HP = MathF.Max(0, victim.HP - dmg);
        victim.Impulse(a, dir, 1.4f);
        victim.LastHitTime = victim.Time;
        victim.Flash = 0.5f;
        if (victim is Player p) { p.DamageTaken += before - victim.HP; Cam.OnHeroHit(dir, 90, Zone.Body); }
        Fx.Impact(victim.Chest - dir * 0.16f * victim.Scale, dir, 90);
        Sfx.Play("heavy", 1f, 0.8f);
        Fx.Stop(0.12f);
    }

    void WearWeapon(Fighter f, int amount, Vector3 at)
    {
        var w = f.Held;
        if (w == null || w.Def.Throwable) return;
        w.Durability -= amount;
        if (w.Durability <= 0)
        {
            Fx.Debris(at, w.Def.DebrisColor, 10, 0.07f, 3f);
            Sfx.Play(w.Def.HitSfx == "clang" ? "clang" : "wood", 0.9f, 0.8f);
            if (f.IsPlayer) Fx.Text(at + new Vector3(0, 0.4f, 0), w.Def.Name + " broke", U.C(230, 230, 230), 20, 1f);
            w.Dead = true; w.Holder = null; f.Held = null;
        }
    }

    /// <summary>Footfall: quiet steps, louder when running, attenuated with distance from the camera.</summary>
    public void Footstep(Fighter f, float speed)
    {
        if (Screen != Screen.Fight || speed < 0.4f) return;
        float dist = Vector3.Distance(Cam.Cam.Position, f.Pos);
        float vol = (0.12f + speed * 0.05f) * U.Clamp01(1 - dist / 16f) * (f.IsPlayer ? 1.3f : 0.8f) * MathF.Max(1, f.Scale * 1.2f);
        if (vol > 0.02f) Sfx.Play("step", MathF.Min(0.6f, vol), U.F(0.85f, 1.1f) / MathF.Max(1, f.Scale * 0.9f));
        if (speed > 5f && Arena.FloorSurf is Gfx.Dirt or Gfx.Concrete && U.Chance(0.5f)) Fx.Dust(f.Pos, 1, null, 0.5f);
    }

    // ---------------------------------------------------------------- world collision
    public void CollideWorld(Fighter f, Vector3 vel)
    {
        if (Arena == null || f.IgnoreBounds || f.State == FState.Entering) return;
        float r = f.Radius;
        float knockSpeed = new Vector2(f.Knock.X, f.Knock.Z).Length();

        foreach (var p in Arena.Props)
        {
            if (!p.Collides) continue;
            if (p.Push(ref f.Pos, r, out var n))
            {
                float into = -Vector3.Dot(f.Knock, n);
                // (the part of his speed that goes into the prop is taken away, 80 % of it. It used to be added: the
                // sign was wrong, so a knocked body touching a crate gained 80 % more speed into it at every step - 10
                // m/s became 96 m/s in four steps and the man crossed the yard in a tenth of a second.)
                if (into > 0) f.Knock += n * into * (Phys.On ? 0.8f : -0.8f);
                if (into > 3f) Impact(f, into, n, p);
                if (p.Kind == PropKind.Barrel && knockSpeed > 2f) p.Vel += -n * knockSpeed * 0.5f;
            }
        }

        // arena boundary (walls, fences, parapets - with gaps on the rooftop)
        void Edge(int side, ref float coord, float limit, bool min, float along, float knockAxis)
        {
            bool outside = min ? coord < limit + r : coord > limit - r;
            if (!outside) return;
            bool knocked = f.State is FState.Stagger or FState.Fall or FState.Hitstun;
            float outward = min ? -knockAxis : knockAxis;
            if (!f.IsPlayer && knocked && outward > 1.5f && Arena.InGap(side, along)) { RingOut(f); return; }
            coord = min ? limit + r : limit - r;
            if (Arena.Walled[side] && outward > 3f)
            {
                var n = side switch { 0 => Vector3.UnitX, 1 => -Vector3.UnitX, 2 => Vector3.UnitZ, _ => -Vector3.UnitZ };
                Impact(f, outward, n, null);
            }
            if (side < 2) f.Knock.X = 0; else f.Knock.Z = 0;
        }
        Edge(0, ref f.Pos.X, Arena.MinX, true, f.Pos.Z, f.Knock.X);
        if (f.State == FState.Falling) return;
        Edge(1, ref f.Pos.X, Arena.MaxX, false, f.Pos.Z, f.Knock.X);
        if (f.State == FState.Falling) return;
        Edge(2, ref f.Pos.Z, Arena.MinZ, true, f.Pos.X, f.Knock.Z);
        if (f.State == FState.Falling) return;
        Edge(3, ref f.Pos.Z, Arena.MaxZ, false, f.Pos.X, f.Knock.Z);
    }

    void Impact(Fighter f, float speed, Vector3 normal, Prop prop)
    {
        float dmg = f.WallImpact(speed, normal);
        if (dmg <= 0) return;
        var at = f.Chest - normal * f.Radius;
        Fx.Dust(at - new Vector3(0, 0.8f, 0), 6);
        Sfx.PlayVar(prop == null ? "thud" : prop.BreakSfx == "glass" ? "glass" : prop.BreakSfx, 0.9f);
        Sfx.PlayVar("heavy", 0.6f);
        Fx.Stop(0.05f);
        if (prop != null)
        {
            prop.Shake = 1;
            if (prop.Kind == PropKind.Breakable) DamageProp(prop, 2, -normal);
        }
        if (f.IsPlayer) Cam.OnImpact(speed);
        else { Hero.Slams++; Fx.Shake(0.1f + speed * 0.01f); }
        if (f.HP <= 0 && f is Enemy && f.State != FState.Fall && f.State != FState.KO) f.StartFall(-normal, 1f);
    }

    void RingOut(Fighter f)
    {
        f.SetState(FState.Falling);
        f.IgnoreBounds = true;
        f.VelY = 1.2f;
        f.HP = 0;
        Hero.RingOuts++;
        if (Sfx.Voices) f.Vocal(VoiceKind.HurtBig, 1f);   // a man going over the edge cries out
        else Sfx.Play("fall", 0.9f);
        Fx.Text(f.Chest, "OVER THE EDGE", U.C(255, 200, 120), 22, 1.2f);
        if (f.Held != null) DropHeld(f);
        if (f is Enemy e) { e.HasToken = false; OnEnemyKO(e); }
    }

    void Separate()
    {
        var list = Fighters.Where(f => f.Alive && f.State is not (FState.Entering or FState.Grabbed or FState.Fall or FState.Down or FState.GetUp)).ToList();
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
            {
                var a = list[i]; var b = list[j];
                var d = U.Flat(b.Pos - a.Pos); float l = d.Length(), min = a.Radius + b.Radius;
                // a strike on its way may bring the bodies closer than they would stand, so the blow reaches
                if (a.ContactDist > 0 && a.LockTarget == b) min = MathF.Min(min, a.ContactDist * 0.95f);
                if (b.ContactDist > 0 && b.LockTarget == a) min = MathF.Min(min, b.ContactDist * 0.95f);
                if (l >= min || l < 1e-4f) continue;
                var push = d / l * (min - l);
                float wa = b is MasterNpc ? 1f : a is MasterNpc ? 0f : 0.5f;
                a.Pos -= push * wa; b.Pos += push * (1 - wa);
                if (Phys.On) Collide(a, b, d / l);
            }
    }

    // ---------------------------------------------------------------- props
    void UpdateProps(float dt)
    {
        foreach (var p in Arena.Props)
        {
            p.Shake = MathF.Max(0, p.Shake - dt * 4);
            if (p.Kind != PropKind.Barrel || p.Broken) continue;
            float sp = new Vector2(p.Vel.X, p.Vel.Z).Length();
            if (sp < 0.05f) { p.Vel = Vector3.Zero; continue; }
            p.Pos += p.Vel * dt;
            p.Vel *= MathF.Exp(-1.3f * dt);
            p.Spin += sp * 120 * dt;
            // bounce off other props and the arena edge
            foreach (var o in Arena.Props)
            {
                if (o == p || !o.Collides) continue;
                var c = p.Pos;
                if (o.Push(ref c, 0.3f, out var n)) { p.Pos = c; p.Vel = Vector3.Reflect(p.Vel, n) * 0.5f; o.Shake = 0.6f; Sfx.PlayVar("clang", 0.5f); if (o.Kind == PropKind.Breakable && sp > 4) DamageProp(o, 1, p.Vel); }
            }
            if (p.Pos.X < Arena.MinX + 0.3f || p.Pos.X > Arena.MaxX - 0.3f) { p.Vel.X = -p.Vel.X * 0.5f; p.Pos.X = U.Clamp(p.Pos.X, Arena.MinX + 0.3f, Arena.MaxX - 0.3f); }
            if (p.Pos.Z < Arena.MinZ + 0.3f || p.Pos.Z > Arena.MaxZ - 0.3f) { p.Vel.Z = -p.Vel.Z * 0.5f; p.Pos.Z = U.Clamp(p.Pos.Z, Arena.MinZ + 0.3f, Arena.MaxZ - 0.3f); }
            if (sp > 2.5f)
                foreach (var f in Fighters.ToList())
                {
                    if (f.IsPlayer || !f.Alive || f.IsDowned || !f.Hittable) continue;
                    if (U.FlatDist(f.Pos, p.Pos) > f.Radius + 0.35f) continue;
                    var dir = U.Norm(U.Flat(p.Vel));
                    var res = f.ReceiveHit(Hero, BarrelHit, BarrelHit.Damage, dir);
                    if (res != HitResult.Miss) { Sfx.PlayVar("clang", 1f); Fx.Impact(f.Pos + new Vector3(0, 0.5f, 0) - dir * 0.14f * f.Scale, dir, 60); p.Vel *= 0.45f; Hero.OnDealtHit(10); }
                }
        }
    }

    public void DamageProp(Prop p, int amount, Vector3 dir)
    {
        if (p.Broken) return;
        p.HP -= amount; p.Shake = 1;
        Sfx.PlayVar(p.BreakSfx, 0.5f);
        if (p.HP > 0) { Fx.Dust(p.Center, 3, U.Alpha(p.DebrisColor, 0.6f), 0.6f); return; }
        p.Broken = true;
        Fx.Debris(p.Center, p.DebrisColor, 14, MathF.Min(0.18f, p.Size.X * 0.15f), 4.5f);
        Fx.Dust(p.Pos, p.BreakSfx == "thud" ? 18 : 8, p.BreakSfx == "thud" ? U.C(225, 225, 220, 220) : null, p.BreakSfx == "thud" ? 2f : 1f);
        Sfx.PlayVar(p.BreakSfx, 1f);
        Fx.Shake(0.08f);
        if (p.Drop.HasValue && U.Chance(p.DropChance))
            Items.Add(new Item(p.Drop.Value, p.Pos + new Vector3(0, 0.6f, 0)) { Vel = new Vector3(U.F(-1, 1), 3, U.F(-1, 1)) + dir * 1.5f });
    }

    // ---------------------------------------------------------------- items
    void UpdateItems(float dt)
    {
        foreach (var it in Items)
        {
            if (it.Dead) continue;
            it.Age += dt;
            if (it.Holder != null) { it.Pos = it.Holder.Pos; continue; }
            if (it.Flying)
            {
                it.Vel.Y -= 11 * dt;
                it.Pos += it.Vel * dt;
                it.Spin += 900 * dt;
                foreach (var f in Fighters.ToList())
                {
                    if (f == it.Thrower || !f.Alive || !f.Hittable || f.IsDowned) continue;
                    if (U.FlatDist(f.Pos, it.Pos) > f.Radius + 0.22f || it.Pos.Y > 1.9f * f.Scale || it.Pos.Y < 0.15f) continue;
                    var dir = U.Norm(U.Flat(it.Vel));
                    float dmg = it.Def.Damage * (it.Def.Throwable ? 1f : 0.9f);
                    var res = f.ReceiveHit(it.Thrower ?? Hero, ThrownHit, dmg, dir);
                    if (res != HitResult.Miss)
                    {
                        AfterHit(it.Thrower ?? Hero, f, ThrownHit, res, dir, dmg);
                        Sfx.PlayVar(it.Def.HitSfx, 1f);
                    }
                    Land(it, true);
                    break;
                }
                if (!it.Flying) continue;
                foreach (var p in Arena.Props)
                    if (p.Collides && p.Contains(it.Pos, 0.05f) && it.Pos.Y < p.Size.Y) { if (p.Kind == PropKind.Breakable) DamageProp(p, 1, it.Vel); Land(it, true); break; }
                if (it.Flying && (it.Pos.Y <= 0.06f || it.Pos.X < Arena.MinX - 1 || it.Pos.X > Arena.MaxX + 1 || it.Pos.Z < Arena.MinZ - 1 || it.Pos.Z > Arena.MaxZ + 1)) Land(it, false);
                continue;
            }
            // resting / dropped
            if (it.Pos.Y > 0 || it.Vel.LengthSquared() > 0.001f)
            {
                it.Vel.Y -= 11 * dt;
                it.Pos += it.Vel * dt;
                if (it.Pos.Y <= 0) { it.Pos.Y = 0; it.Vel = Vector3.Zero; }
                it.Pos.X = U.Clamp(it.Pos.X, Arena.MinX + 0.3f, Arena.MaxX - 0.3f);
                it.Pos.Z = U.Clamp(it.Pos.Z, Arena.MinZ + 0.3f, Arena.MaxZ - 0.3f);
            }
            if (it.Def.Food && Hero.Alive && !Hero.IsDowned && U.FlatDist(Hero.Pos, it.Pos) < 0.75f && Hero.HP < Hero.MaxHP)
            {
                Hero.HP = MathF.Min(Hero.MaxHP, Hero.HP + it.Def.Heal);
                Hero.Stamina = MathF.Min(100, Hero.Stamina + 35);
                it.Dead = true;
                Sfx.Play("eat");
                Fx.Text(Hero.HeadPos + new Vector3(0, 0.3f, 0), it.Def.Name, U.C(140, 255, 140), 22, 1f);
            }
        }
        Items.RemoveAll(i => i.Dead);
    }

    void Land(Item it, bool hitSomething)
    {
        if (it.Def.Throwable)
        {
            it.Dead = true;
            Fx.Debris(it.Pos, it.Def.DebrisColor, 9, 0.06f, 3f);
            if (it.Kind == ItemKind.Bottle) Sfx.PlayVar("glass", 0.9f);
            else Sfx.PlayVar("thud", 0.6f);
            return;
        }
        it.Flying = false; it.Thrower = null;
        it.Vel = hitSomething ? -it.Vel * 0.15f + new Vector3(0, 2, 0) : Vector3.Zero;
        if (it.Pos.Y < 0) it.Pos.Y = 0;
        it.Durability -= 1;
        if (it.Durability <= 0) { it.Dead = true; Fx.Debris(it.Pos, it.Def.DebrisColor, 8, 0.06f, 2.5f); }
        Sfx.PlayVar(it.Def.HitSfx == "clang" ? "clang" : "wood", 0.5f);
    }

    public void ThrowHeld(Fighter f)
    {
        var it = f.Held;
        if (it == null) return;
        f.Held = null; it.Holder = null;
        it.Flying = true; it.Thrower = f;
        it.Pos = f.Pos + new Vector3(0, 1.45f * f.Scale, 0) + f.Fwd * 0.45f;
        var dir = f.LockTarget != null && f.LockTarget.Alive ? U.Norm(f.LockTarget.Chest - it.Pos) : U.Norm(f.Fwd + new Vector3(0, 0.03f, 0));
        it.Vel = dir * 17f + new Vector3(0, 1.6f, 0);
        it.Yaw = f.Facing * 57.3f;
        Sfx.Play("throw", 0.8f);
    }

    public void DropHeld(Fighter f)
    {
        var it = f.Held;
        if (it == null) return;
        f.Held = null; it.Holder = null; it.Flying = false;
        it.Pos = f.Pos + new Vector3(0, 0.9f, 0);
        it.Vel = new Vector3(U.F(-1.5f, 1.5f), 2.2f, U.F(-1.5f, 1.5f));
    }

    public bool Interact(Player p)
    {
        if (p.Held != null) { p.LockTarget = BestTarget(p.Pos, p.Fwd, 12f, false); p.StartAttack(AttackDef.Throw); return true; }
        Item best = null; float bd = 1.4f;
        foreach (var it in Items)
        {
            if (!it.OnGround || it.Def.Food || it.Pos.Y > 0.5f) continue;
            float d = U.FlatDist(p.Pos, it.Pos);
            if (d < bd) { bd = d; best = it; }
        }
        if (best != null) { best.Holder = p; p.Held = best; Sfx.Play("pickup", 0.8f); return true; }
        var pile = NearBrickPile(p.Pos);
        if (pile != null)
        {
            var brick = new Item(ItemKind.Brick, p.Pos) { Holder = p };
            Items.Add(brick); p.Held = brick; pile.Shake = 0.5f; Sfx.Play("pickup", 0.8f);
            return true;
        }
        return false;
    }

    Prop NearBrickPile(Vector3 pos)
    {
        foreach (var pr in Arena.Props) if (pr.Kind == PropKind.BrickPile && pr.Contains(pos, 0.9f)) return pr;
        return null;
    }

    void UpdatePrompt()
    {
        Prompt = "";
        if (Hero == null || !Hero.Alive) return;
        if (Hero.Held != null) { Prompt = $"[E] Throw the {Hero.Held.Def.Name.ToLower()}"; return; }
        foreach (var it in Items)
            if (it.OnGround && !it.Def.Food && it.Pos.Y < 0.5f && U.FlatDist(Hero.Pos, it.Pos) < 1.4f) { Prompt = $"[E] Pick up {it.Def.Name}"; return; }
        if (NearBrickPile(Hero.Pos) != null) Prompt = "[E] Grab a brick";
    }
}
