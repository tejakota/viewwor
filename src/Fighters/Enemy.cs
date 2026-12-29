using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>
/// A kind of enemy: how strong, how fast, which blows he throws. The five built-in kinds are in <see cref="All"/>;
/// a game adds its own (game.json "enemies", or code: <see cref="Register"/>), each built on one of the built-in
/// kinds, whose way of fighting and of standing it keeps.
/// </summary>
public class EnemyDef
{
    /// <summary>The name it is known by in game.json and in code ("Thug", "Ninja"); the built-in kinds' are their EKind names.</summary>
    public string Id = "";
    /// <summary>The built-in kind this one fights as.</summary>
    public EKind Kind;
    public string Title = "";
    public float HP, Speed, Scale = 1, Balance = 100, Resist, Armor, CdMin, CdMax, Block, RingMin = 2.4f, RingMax = 3.6f;
    public (AttackDef atk, int w)[] Attacks = Array.Empty<(AttackDef, int)>();
    public ItemKind[] Weapons;
    /// <summary>How readily he closes in to hit (0..1), drawn per man between the two; null: his kind's own.</summary>
    public (float min, float max)? Nerve;
    /// <summary>Character files (.glb) his men are drawn with, shared out among them; empty: the engine's own.</summary>
    public string[] Models = Array.Empty<string>();
    /// <summary>What he shouts across the yard, and over the hero when he is down; null: the engine's lines.</summary>
    public string[] Taunts, DownLines;
    /// <summary>Changes to his look (the built-in body's colours and clothes), applied after his kind's own.</summary>
    public Action<Look> Dress;
    /// <summary>Code that thinks for him in place of the engine's fighting AI, once he is in the arena and free to
    /// act (not while he is being hit, falling or getting up). Return true when it has decided what he does this
    /// step (set <see cref="Fighter.MoveVel"/>, <see cref="Fighter.Facing"/>, call <see cref="Fighter.StartAttack"/>);
    /// false to let the engine's AI decide.</summary>
    public Func<Enemy, float, bool> Brain;

    public EnemyDef Clone() => (EnemyDef)MemberwiseClone();

    public static readonly Dictionary<EKind, EnemyDef> All = new()
    {
        [EKind.Thug] = new() { Title = "Thug", HP = 70, Speed = 3.2f, Balance = 100, CdMin = 1.0f, CdMax = 2.2f, Block = 0.12f, Attacks = new[] { (AttackDef.EPunch, 3), (AttackDef.EKick, 1), (AttackDef.EQuick, 1) } },
        [EKind.Runner] = new() { Title = "Chain-snatcher", HP = 48, Speed = 4.3f, Scale = 0.96f, Balance = 80, CdMin = 0.6f, CdMax = 1.4f, Block = 0.06f, RingMin = 2.2f, RingMax = 3.0f, Attacks = new[] { (AttackDef.EQuick, 3), (AttackDef.EPunch, 1) } },
        [EKind.Brawler] = new() { Title = "Pehlwan", HP = 150, Speed = 2.5f, Scale = 1.08f, Balance = 190, Resist = 0.35f, Armor = 18, CdMin = 1.4f, CdMax = 2.6f, Block = 0.05f, RingMin = 2.6f, RingMax = 3.4f, Attacks = new[] { (AttackDef.EHeavy, 2), (AttackDef.EPunch, 1), (AttackDef.Shove, 1) } },
        [EKind.Stick] = new() { Title = "Lathi-wala", HP = 75, Speed = 3.0f, Balance = 100, CdMin = 1.2f, CdMax = 2.4f, Block = 0.15f, RingMin = 2.6f, RingMax = 3.8f, Attacks = new[] { (AttackDef.EStick, 3), (AttackDef.EKick, 1) }, Weapons = new[] { ItemKind.Lathi, ItemKind.Pipe } },
        [EKind.Vicky] = new() { Title = "Vicky", HP = 300, Speed = 3.7f, Balance = 160, Resist = 0.2f, Armor = 12, CdMin = 0.7f, CdMax = 1.5f, Block = 0.35f, RingMin = 2.2f, RingMax = 3.0f, Attacks = new[] { (AttackDef.EQuick, 2), (AttackDef.VRush, 1), (AttackDef.VHaymaker, 2), (AttackDef.EKick, 1), (AttackDef.VFlip, 1) } },
    };

    /// <summary>Every kind by name, the built-in ones and the game's own (names are not case-sensitive).</summary>
    public static readonly Dictionary<string, EnemyDef> Named = new(StringComparer.OrdinalIgnoreCase);
    static EnemyDef() { foreach (var (k, d) in All) { d.Id = k.ToString(); d.Kind = k; Named[d.Id] = d; } }

    public static EnemyDef Get(string id) => id != null && Named.TryGetValue(id, out var d) ? d : null;
    public static EnemyDef[] Of(params EKind[] kinds) => kinds.Select(k => All[k]).ToArray();

    /// <summary>A new kind of enemy called <paramref name="id"/>, starting as a copy of <paramref name="basedOn"/>
    /// (a built-in kind's name or another registered kind's). Change what differs on the returned definition.</summary>
    public static EnemyDef Register(string id, string basedOn = "Thug")
    {
        var b = Get(basedOn) ?? throw new ArgumentException($"no kind of enemy called {basedOn} (kinds: {string.Join(", ", Named.Keys)})");
        var d = b.Clone(); d.Id = id; d.Title = id;
        d.Attacks = b.Attacks.ToArray();
        return Named[id] = d;
    }
}

/// <summary>A gang member (or Vicky himself).</summary>
public class Enemy : Fighter
{
    float lastEnterDist = float.MaxValue, enterStuck; int enterSide;
    /// <summary>Blocked on his way in: he passes through props until he is inside the yard.</summary>
    public bool EnterGhost;
    bool InsideArena() { var a = Game.I.Arena; return a != null && Pos.X > a.MinX + 0.4f && Pos.X < a.MaxX - 0.4f && Pos.Z > a.MinZ + 0.4f && Pos.Z < a.MaxZ - 0.4f; }
    public EKind Kind; public EnemyDef Def;
    public bool HasToken, Engaged, Reinforced;
    // ---- a guard on his rounds (GuardPost): walks his route and watches until he is sure he has seen the hero
    public GuardPost Post;
    /// <summary>A guard who knows the hero is there: he fights as his kind does.</summary>
    public bool Alerted;
    /// <summary>How sure a guard is that he has seen the hero (0..1).</summary>
    public float Suspicion;
    int routeI; float postPause;
    public bool OnGuard => Post != null && !Alerted;

    /// <summary>Whether a guard sees the hero now: inside his cone, in range, nothing solid between, not hidden.</summary>
    public bool SeesHero(Player h)
    {
        if (Post == null || h == null || !h.Alive) return false;
        var to = U.Flat(h.Pos - Pos); float d = to.Length();
        if (d > Post.Sight) return false;
        if (d > 0.8f && Vector3.Dot(to / d, Fwd) < MathF.Cos(Post.Cone * MathF.PI / 180f)) return false;   // (at arm's length he does not need to look)
        if (Game.I.HeroHidden && d > 0.8f) return false;
        return Game.I.Arena.SightClear(HeadPos, h.Chest);
    }

    void GuardThink(float dt)
    {
        var g = Game.I; var hero = g.Hero;
        float d = U.FlatDist(Pos, hero.Pos);
        if (g.IntroT > 2.6f && SeesHero(hero)) Suspicion += dt / MathF.Max(0.05f, Post.Notice) * (d < Post.Sight * 0.4f ? 2f : 1f) * (hero.Sprinting ? 1.5f : 1f);
        else Suspicion = MathF.Max(0, Suspicion - dt * 0.3f);
        if (Suspicion >= 1) { Suspicion = 1; g.OnCaught(this); if (Alerted) return; }
        if (Suspicion > 0.3f)
        {   // something is there: he stops and looks
            MoveVel = Vector3.Zero; Facing = U.DampAngle(Facing, U.YawTo(Pos, hero.Pos), 3.5f, dt);
            if (State == FState.Move) SetState(FState.Idle);
            return;
        }
        var r = Post.Route;
        if (r.Length == 0) { MoveVel = Vector3.Zero; if (State == FState.Move) SetState(FState.Idle); return; }
        var to = U.Flat(r[routeI % r.Length] - Pos);
        if (to.Length() < 0.4f)
        {
            MoveVel = Vector3.Zero; postPause += dt;
            if (State == FState.Move) SetState(FState.Idle);
            if (r.Length == 1) { if (!float.IsNaN(Post.Facing)) Facing = U.DampAngle(Facing, Post.Facing * MathF.PI / 180f, 4, dt); }
            else if (postPause >= Post.Pause) { routeI = (routeI + 1) % r.Length; postPause = 0; }
            else Facing += MathF.Sin(postPause * 1.6f) * 0.6f * dt;          // looks about while he waits
        }
        else
        {
            var dir = U.Norm(to);
            MoveVel = dir * Post.Speed; Facing = U.DampAngle(Facing, MathF.Atan2(dir.X, dir.Z), 6, dt);
            if (State != FState.Move) SetState(FState.Move);
        }
    }

    /// <summary>Hit lab: no AI; the lab starts its attacks.</summary>
    public bool LabPuppet;
    /// <summary>Gait lab: the puppet walks at this velocity (world), in its fighting footwork or freely.</summary>
    public Vector3? LabVel; public bool LabFree;
    /// <summary>Lab: a scripted manoeuvre - the velocity asked for and the way to face, by the time since it began
    /// (starts, stops, turns, circles: what a man does in a fight, the same every run).</summary>
    public Func<float, (Vector3 vel, float facing)> LabScript; float labT;
    public float Cooldown, ThinkT, TokenTime, StrafeDir = 1, Ring = 3, SayCd;
    public Vector3 EnterTarget, WatchSpot;
    AttackDef next;
    int comboLeft;
    /// <summary>How readily he closes in to hit (0..1): most men in a fight hang back and wait for an opening;
    /// a few - the big man, the boss - press. Drawn once per man.</summary>
    public float Nerve;
    float holdT, paceK = 1, probeT, setT = -1, retreatT;
    bool holding;
    /// <summary>The one who stands watching and steps in when the gang is down (Game.Vicky); set by the game.</summary>
    public bool IsBoss;
    protected override float Accel => Kind == EKind.Brawler ? 7f : Kind == EKind.Runner ? 13f : 10f;
    protected override float Decel => Kind == EKind.Brawler ? 10f : 14f;
    public override bool CombatStance
    {
        get
        {
            if (LabPuppet && (LabVel != null || LabScript != null)) return !LabFree;
            if (OnGuard) return false;
            if (State is FState.Entering || Game.I.MasterPhase) return false;
            if (IsBoss && !Engaged) return false;
            var h = Game.I.Hero;
            return h != null && h.Alive && U.FlatDist(Pos, h.Pos) < 5.5f;
        }
    }

    static readonly string[] Taunts = { "Ae hero!", "Go home, school boy!", "Nice tie.", "Come on then!", "Teacher's pet!", "Look at him shaking!" };
    static readonly string[] DownLines = { "Stay down!", "Ha! Finished!", "That's it?" };

    public Enemy(EKind kind, int seed) : this(EnemyDef.All[kind], seed) { }

    public Enemy(EnemyDef def, int seed)
    {
        var kind = def.Kind;
        Kind = kind; Def = def;
        MaxHP = HP = Def.HP * (Game.I?.EnemyHP ?? 1); Scale = Def.Scale; BalanceMax = Balance = Def.Balance; BalanceResist = Def.Resist; ArmorPower = Def.Armor;
        Radius = 0.4f * Scale;
        Look = kind == EKind.Vicky ? Looks.Vicky() : Looks.Gang(kind, seed);
        if (Def.Models.Length > 0) Look.Kit = Def.Models[Math.Abs(seed) % Def.Models.Length];
        Def.Dress?.Invoke(Look);
        TauntVariant = kind == EKind.Vicky ? 0 : seed * 7 + (int)kind;
        Name = kind == EKind.Vicky && def == EnemyDef.All[EKind.Vicky] ? GameDef.NameOf("boss", "VICKY") : Def.Title;
        VoiceId = kind == EKind.Vicky ? 3 : kind == EKind.Brawler ? 2 : 1;
        VoicePitch = 0.92f + (seed * 37 % 13) / 12f * 0.16f;
        if (kind == EKind.Brawler) VoicePitch *= 0.86f;     // a big man's deeper voice
        if (kind == EKind.Vicky) VoicePitch = 1f;
        StrafeDir = U.Chance(0.5f) ? 1 : -1;
        Ring = U.F(Def.RingMin, Def.RingMax);
        Cooldown = U.F(0.3f, 1.5f);
        Nerve = Def.Nerve is (float n0, float n1) ? U.F(n0, n1) : kind switch { EKind.Vicky => 0.9f, EKind.Brawler => U.F(0.7f, 0.9f), EKind.Runner => U.F(0.4f, 0.75f), _ => U.F(0.3f, 0.8f) };
        DownTime = kind == EKind.Brawler ? 1.6f : 1.3f;
        if (kind == EKind.Vicky) DownTime = 1.0f;
    }

    public void Say(string s, float cd = 3f)
    {
        if (SayCd > 0) return;
        Fx.Say(this, s);
        SayCd = cd;
    }

    void ReleaseToken() { if (HasToken) { HasToken = false; Game.I.Tokens--; } }

    public override void Think(float dt)
    {
        var g = Game.I; var hero = g.Hero;
        SayCd -= dt;
        if (LabPuppet && LabScript != null)
        {
            var (sv, sf) = LabScript(labT); labT += dt;
            if (State is FState.Idle or FState.Move)
            {
                if (State != FState.Move && sv.LengthSquared() > 0.0001f) SetState(FState.Move);
                else if (State == FState.Move && sv.LengthSquared() <= 0.0001f && U.Flat(Vel).Length() < 0.12f) SetState(FState.Idle);
                MoveVel = sv; Facing = U.DampAngle(Facing, sf, 10, dt);
            }
            return;
        }
        if (LabPuppet && LabVel is { } lv) { if (State is FState.Idle or FState.Move) { if (State != FState.Move && lv.LengthSquared() > 0) SetState(FState.Move); MoveVel = lv; } return; }
        if (LabPuppet) { if (State == FState.Move) SetState(FState.Idle); MoveVel = Vector3.Zero; return; }
        if (Busy || State == FState.KO) { ReleaseToken(); return; }
        if (IsBoss && !Engaged && !g.MasterPhase && State is FState.Idle or FState.Move) SetState(FState.Spectate);

        if (State == FState.Entering)
        {
            if (StateT < dt * 1.5f) { lastEnterDist = float.MaxValue; enterStuck = 0; }
            var to = EnterTarget - Pos; to.Y = 0;
            // a crate in the way: he stops where it holds him and joins the fight from there
            float ed = to.Length();
            if (ed < lastEnterDist - Def.Speed * 0.3f * dt) enterStuck = 0; else enterStuck += dt;
            lastEnterDist = MathF.Min(lastEnterDist, ed);
            // (held outside for three seconds - by a prop standing in the way in, in an arena of a game's own - he is
            // in the fight from where he stands: the arena's edge takes him in. He used to stand there for good.)
            if (ed < 0.35f || (enterStuck > 0.6f && InsideArena()) || enterStuck > 3f) { SetState(FState.Idle); IgnoreBounds = false; EnterGhost = false; lastEnterDist = float.MaxValue; enterStuck = 0; }
            else
            {
                var d = U.Norm(to);
                // held by something outside the yard (a stand, a cart, a man in the doorway): he steps round it; if
                // that does not free him he comes on through it, as he does through the walls, until he is in -
                // otherwise he stood outside the arena for the rest of the fight
                if (enterStuck > 0.4f)
                {
                    if (enterSide == 0) enterSide = U.Chance(0.5f) ? 1 : -1;
                    d = U.Norm(d + U.Right(MathF.Atan2(d.X, d.Z)) * enterSide * 1.3f);
                    if (enterStuck > 1.5f) EnterGhost = true;
                }
                else enterSide = 0;
                MoveVel = d * Def.Speed * 0.9f; Facing = U.DampAngle(Facing, MathF.Atan2(d.X, d.Z), 10, dt);
            }
            return;
        }

        if (State == FState.Spectate)
        {
            var home = U.Flat(g.Arena.VickySpot - Pos);
            MoveVel = home.Length() > 0.6f ? U.Norm(home) * 2f : Vector3.Zero;
            Facing = U.DampAngle(Facing, U.YawTo(Pos, hero.Pos), 5, dt);
            Cooldown -= dt;
            if (hero.Alive && U.FlatDist(Pos, hero.Pos) < 2.0f && Cooldown <= 0)
            {
                Say(U.Pick(new[] { "Not yet, school boy.", "Beat my boys first.", "You don't get me that easy." }));
                LockTarget = hero; StartAttack(AttackDef.Shove); Cooldown = 1.5f;
            }
            return;
        }

        if (g.MasterPhase)
        {
            ReleaseToken();
            if (State == FState.Attack) return;
            // the gang forms a ring and keeps Arjun inside it
            var to = WatchSpot - Pos; to.Y = 0;
            if (to.Length() > 0.5f) { var d = U.Norm(to); MoveVel = d * Def.Speed * 0.8f; Facing = U.DampAngle(Facing, MathF.Atan2(d.X, d.Z), 8, dt); if (State == FState.Watch) SetState(FState.Move); }
            else
            {
                MoveVel = Vector3.Zero;
                Facing = U.DampAngle(Facing, U.YawTo(Pos, hero.Pos), 6, dt);
                if (State != FState.Watch && State != FState.Taunt) SetState(FState.Watch);
                if (State == FState.Taunt && StateT > 1.2f) SetState(FState.Watch);
                if (hero.Alive && !hero.IsDowned && U.FlatDist(Pos, hero.Pos) < 1.5f)
                {
                    LockTarget = hero; StartAttack(AttackDef.Shove);
                    if (U.Chance(0.4f)) Say(U.Pick(new[] { "Where you going?", "Back in there!", "No running!" }), 2);
                }
                else if (U.Chance(dt * 0.08f)) { SetState(FState.Taunt); }
            }
            return;
        }

        if (State == FState.Block) { MoveVel = Vector3.Zero; if (StateT > 0.5f) SetState(FState.Idle); return; }
        if (State == FState.Taunt) { MoveVel = Vector3.Zero; Facing = U.DampAngle(Facing, U.YawTo(Pos, hero.Pos), 6, dt); if (StateT > 1.3f) SetState(FState.Idle); return; }
        if (State == FState.Attack) return;

        if (OnGuard) { GuardThink(dt); if (OnGuard) return; }
        // a kind of enemy with a mind of its own (EnemyDef.Brain: a game's code)
        if (Def.Brain != null && Def.Brain(this, dt)) { ReleaseToken(); return; }

        // ---------------------------------------------------------- normal fighting
        float dist = U.FlatDist(Pos, hero.Pos);
        var toHero = U.Norm(U.Flat(hero.Pos - Pos));
        Facing = U.DampAngle(Facing, MathF.Atan2(toHero.X, toHero.Z), 8, dt);
        Cooldown -= dt; ThinkT -= dt;
        float speed = Def.Speed * SpeedMul;

        if (!hero.Alive || hero.IsDowned)
        {
            ReleaseToken();
            float want = 3.2f;
            MoveVel = toHero * U.Clamp(dist - want, -1, 1) * speed * 0.5f;
            if (hero.State == FState.Down && U.Chance(dt * 0.6f)) { Say(U.Pick(Def.DownLines ?? DownLines), 4); }
            return;
        }

        // what he sees of Arjun: busy (in a blow of his own, hurt, staggering, down on a knee), turned away from
        // him, or coming at him. Men in a fight attack the one who is weak or not looking far more readily than one
        // squared up to them (Collins 2008: confrontational tension; attacking the weak), and give ground to one
        // advancing on them.
        var toMe = U.Norm(U.Flat(Pos - hero.Pos));
        float heroLooks = Vector3.Dot(hero.Fwd, toMe);
        bool busy = hero.State is FState.Attack or FState.Hitstun or FState.Stagger or FState.GetUp || hero.Balance < hero.BalanceMax * 0.4f;
        bool behind = heroLooks < -0.15f;
        bool opening = busy || behind;
        float heroIn = Vector3.Dot(U.Flat(hero.Vel), -toMe);       // his speed toward me (m/s)
        bool pressed = heroLooks > 0.8f && heroIn > 1.0f && dist < 2.8f;

        if (retreatT > 0)
        {   // after his blow: step back out of reach before anything else
            retreatT -= dt;
            MoveVel = -toHero * speed * 0.55f;
            State = FState.Move;
            return;
        }

        if (!HasToken && dist < 7f && g.Tokens < g.MaxTokens)
        {
            // an opening shortens the wait; a man with little nerve waits for one (or a long while)
            float ready = opening ? Cooldown - 0.7f : Cooldown - (Nerve - 0.5f) * 0.6f;
            bool dares = opening || Nerve > 0.55f || U.Chance(dt * 0.5f);
            if (ready <= 0 && dares && !(pressed && Nerve < 0.6f))
            {
                HasToken = true; g.Tokens++; TokenTime = 0;
                next = comboLeft > 0 ? next : PickAttack();
                // squared up to him, he sets himself at the edge of reach before he commits; into an opening he goes
                setT = opening || IsBoss ? 0 : U.F(0.15f, 0.35f) + (1 - Nerve) * U.F(0.2f, 0.6f);
            }
        }

        if (HasToken)
        {
            TokenTime += dt;
            next ??= PickAttack();
            float reach = (next.Approach > 0 ? next.Approach : next.Range) * Scale + hero.Radius + (next.UsesWeapon && Held != null ? Held.Def.Reach * 0.5f : 0);
            // losing his nerve: Arjun turns on him and comes at him before he has closed
            if (pressed && Nerve < 0.5f && dist > reach && U.Chance(dt * 2.5f)) { ReleaseToken(); Cooldown = U.F(0.6f, 1.2f); setT = -1; return; }
            if (dist > reach * 0.85f + 0.45f || (setT <= 0 && dist > reach * 0.85f))
            {
                MoveVel = toHero * speed * (dist > 4 ? 1.1f : opening ? 1.0f : 0.85f);
                if (TokenTime > 4.5f) { ReleaseToken(); Cooldown = 0.8f; }
            }
            else if (setT > 0)
            {   // at the edge of reach: stops and picks his moment
                setT -= dt;
                if (opening) setT = 0;
                MoveVel = Vector3.Zero;
                State = FState.Idle;
            }
            else
            {
                LockTarget = hero;
                AtkPower = Game.I.EnemyDamage;
                AtkSpeed = 1f;
                StartAttack(next);
                Game.I.LastEnemyAttack = Game.I.FightTime;
                // the stick blow is the most dangerous thing in the fight: he tells it - a grunt and the stick's
                // whoosh as he lifts it - so it can be read and answered
                if (next.UsesWeapon && Held != null) { Vocal(VoiceKind.EffortHeavy, 0.85f); Sfx.Play("whoosh", 0.55f, 0.55f); }
                setT = -1;
                if (IsBoss && next.Kind == AtkKind.VRush) Say("Come here!", 2);
            }
            return;
        }

        // around him: not a merry-go-round. Each man keeps his own distance (the nervous further off), moves in
        // fits - a few steps round, a pause, shifting his weight - probes in toward reach and back out, and backs
        // off from Arjun when he comes at him.
        if (ThinkT <= 0)
        {
            ThinkT = U.F(0.8f, 2.2f);
            if (U.Chance(0.35f)) StrafeDir = -StrafeDir;
            Ring = U.F(Def.RingMin, Def.RingMax) + (1 - Nerve) * 0.7f;
            holding = U.Chance(0.35f);
            paceK = U.F(0.45f, 1.1f);
            if (!holding && U.Chance(0.3f * Nerve)) probeT = U.F(0.5f, 0.9f);
            if (U.Chance(0.12f) && dist > 2.8f && !IsBoss) { SetState(FState.Taunt); if (U.Chance(0.5f)) Say(U.Pick(Def.Taunts ?? Taunts), 5); return; }
        }
        float ring = Ring;
        if (probeT > 0) { probeT -= dt; ring = MathF.Min(Ring, 2.0f * Scale + hero.Radius); }
        if (pressed) ring = MathF.Max(ring, dist + 1.0f);                    // gives ground
        var tangent = U.Right(MathF.Atan2(toHero.X, toHero.Z)) * StrafeDir;
        var sep = Vector3.Zero;
        foreach (var o in g.Enemies)
        {
            if (o == this || !o.Alive) continue;
            var d = U.Flat(Pos - o.Pos); float l = d.Length();
            if (l < 1.8f && l > 0.01f) sep += d / l * (1.8f - l);
        }
        float radial = U.Clamp(dist - ring, -1, 1) * (pressed ? 1.2f : 0.8f);
        var vel = toHero * radial + (holding && !pressed ? Vector3.Zero : tangent * 0.38f * paceK) + sep * 0.9f;
        if (vel.Length() > 1) vel = U.Norm(vel);
        MoveVel = vel * speed * 0.7f;
        // standing his ground: small weight shifts, not frozen
        if (MoveVel.Length() < 0.25f) MoveVel = Vector3.Zero;
        State = MoveVel.Length() > 0.3f ? FState.Move : FState.Idle;
    }

    static readonly AttackDef forced = Environment.GetEnvironmentVariable("LB_FORCE_ATK") is string fa
        ? typeof(AttackDef).GetField(fa)?.GetValue(null) as AttackDef : null;   // test hook: the boss only uses this move

    AttackDef PickAttack()
    {
        if (forced != null && IsBoss) return forced;
        if (IsBoss && comboLeft > 0)
        {
            comboLeft--;
            return comboLeft == 0 ? AttackDef.VHaymaker : AttackDef.EPunch;
        }
        int total = Def.Attacks.Sum(x => x.w);
        int r = U.I(0, total);
        foreach (var (atk, w) in Def.Attacks)
        {
            if (r < w)
            {
                if (IsBoss && atk.Kind == AtkKind.EQuick) comboLeft = 2; // jab -> punch -> haymaker string
                return atk;
            }
            r -= w;
        }
        return Def.Attacks[0].atk;
    }

    protected override void OnAttackEnd()
    {
        ReleaseToken();
        if (IsBoss && !Engaged && !Game.I.MasterPhase) { SetState(FState.Spectate); return; }
        if (comboLeft > 0 && IsBoss) { Cooldown = 0.05f; next = PickAttack(); }
        else
        {
            Cooldown = U.F(Def.CdMin, Def.CdMax) / Game.I.Aggression; next = null;
            // having thrown, he steps back out of reach (unless he is the one pressing)
            if (!IsBoss && U.Chance(1.1f - Nerve)) retreatT = U.F(0.35f, 0.8f);
        }
    }

    /// <summary>React to the hero starting an attack nearby.</summary>
    public void SeeHeroAttack(Player hero)
    {
        if (State is not (FState.Idle or FState.Move)) return;
        if (U.FlatDist(Pos, hero.Pos) > 2.6f) return;
        if (Vector3.Dot(Fwd, U.Norm(U.Flat(hero.Pos - Pos))) < 0.5f) return;
        if (U.Chance(Def.Block * Game.I.Aggression)) { SetState(FState.Block); MoveVel = Vector3.Zero; }
        // (a runner sometimes skips back out of the way: on his own legs, as fast as they take him - it used to be a
        // velocity of 4 m/s given to him in one step, 240 m/s^2, with his feet sliding after it)
        else if (Kind == EKind.Runner && U.Chance(0.15f)) { if (Phys.On) retreatT = MathF.Max(retreatT, 0.45f); else Knock = -Fwd * 4f; }
    }

    public override HitResult ReceiveHit(Fighter attacker, AttackDef a, float dmg, Vector3 dir)
    {
        var r = base.ReceiveHit(attacker, a, dmg, dir);
        if (r is HitResult.Hit or HitResult.Down or HitResult.KO) { ReleaseToken(); comboLeft = 0; next = null; }
        if (OnGuard && r != HitResult.Miss) { Alerted = true; Suspicion = 1; }      // struck: he knows
        if (IsBoss && r != HitResult.Miss && HP > 0)
        {
            if (!Reinforced && HP < MaxHP * 0.5f) { Reinforced = true; Say("BOYS! GET IN HERE!", 3); Game.I.CallReinforcements(2); }
            else if (HP < MaxHP * 0.25f) Say("You don't know who you're messing with!", 6);
        }
        return r;
    }

    public override bool Hittable => base.Hittable;
    protected override Fighter GazeTarget() => CombatStance && Game.I.Hero is { Alive: true } h && !Game.I.MasterPhase ? h : base.GazeTarget();

    protected override void OnKO()
    {
        ReleaseToken();
        Game.I.OnEnemyKO(this);
    }

    /// <summary>Lathi ready position: gripped near the butt end in the right hand, held beside his head on the right
    /// (~23 cm out from the centre of the head, at head height) with the stick rising back behind the head, ready for
    /// the overhand blow (the main strike with a long lathi); the left hand stays up in guard. Angles found by search
    /// (Gallery STICK_SEARCH) so that neither the stick nor the fist enters his head or body.</summary>
    public static readonly (float shp, float shr, float shy, float elb) StickReady = (11f, 10f, 8f, 134f);
    public const float StickReadyWrist = 5f, StickReadyPron = -24f;

    protected override Pose Stance()
    {
        if (Kind == EKind.Brawler)
        {
            var p = Anim.Guard(Time); p.LShP = 40; p.RShP = 35; p.LShR = 18; p.RShR = 18; p.LeanF = 10;
            // his legs stand in the same captured fighting stance as everyone's (knees soft): his own procedural
            // stance had them nearly straight (98% of their length), so the slightest shift of his weight overstretched
            // a leg and it stepped - he stepped on the spot every 0.3 s, which read as a shuddering leg
            if (Anim.GuardLegPose() is var (gp, gr)) p = Anim.WithClipPose(p, gp, gr, new Vector2(p.LOpen, p.ROpen), 1, Part.Pelvis | Part.Legs, false);
            return p;
        }
        if (Kind == EKind.Stick && Held != null)
        {
            var p = Anim.ClipGuard(Time);
            Anim.FadeClip(ref p, Part.RArm, 0);
            (p.RShP, p.RShR, p.RShY, p.RElb) = StickReady; p.RWrist = StickReadyWrist; p.RPron = StickReadyPron; p.ROpen = 0;
            return p;
        }
        if (IsBoss && !Engaged) return Anim.ArmsCrossed(Time);
        return Anim.ClipGuard(Time);
    }

    protected override void Modify(ref Pose p)
    {
        p.LeanF += Injury * 8; p.HeadP += Injury * 6;
    }
}
