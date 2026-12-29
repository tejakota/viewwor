using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

public enum Screen { Title, Story, Select, Controls, Fight, Paused, Victory, Defeat, Settings }
public enum Diff { Easy, Normal, Hard }

/// <summary>Owns the whole game: screens, the current fight and its simulation.</summary>
public partial class Game
{
    public static Game I;

    // ---------------------------------------------------------------- settings
    public Diff Difficulty = Diff.Normal;
    public float TimeLimit => Rules.At(Rules.Clock, Difficulty);
    /// <summary>Whether this game has a clock at all (Rules.Clock 0 = none).</summary>
    public bool HasClock => TimeLimit > 0;
    // ---- balance (tuned with the autopilot: see README "Balance"). LB_BALANCE="enemyDamage,heroDamage,enemyHP"
    // overrides all three for tuning runs.
    static readonly float[] balanceOverride = Environment.GetEnvironmentVariable("LB_BALANCE")?.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    /// <summary>Scales the gang's blows on Arjun.</summary>
    public float EnemyDamage => balanceOverride?[0] ?? Rules.At(Rules.EnemyDamage, Difficulty);
    /// <summary>Scales Arjun's blows on the gang.</summary>
    public float HeroDamage => balanceOverride?[1] ?? Rules.At(Rules.HeroDamage, Difficulty);
    /// <summary>Scales the gang's health (Vicky and the Master included).</summary>
    public float EnemyHP => balanceOverride?[2] ?? Rules.At(Rules.EnemyHP, Difficulty);
    /// <summary>How many men may come at him at once. It rises as the fight goes on: when the gang is down to its
    /// last few, in the last 45 seconds, and when nobody has thrown anything for 3 seconds (the bot's fights had
    /// 3-6 lulls of over 4 s each, the longest 6-17 s, and the same 2 attackers at the end as at the start).</summary>
    static readonly float[] aggrOverride = Environment.GetEnvironmentVariable("LB_AGGR")?.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    public int MaxTokens => (aggrOverride != null ? (int)aggrOverride[0] : Rules.At(Rules.Attackers, Difficulty))
        + (Escalated ? 1 : 0) + (Lull ? 1 : 0);
    public float Aggression => (aggrOverride?[1] ?? Rules.At(Rules.Aggression, Difficulty))
        * (1 + 0.3f * Urgency) * (Lull ? 1.4f : 1f);
    /// <summary>0 at the start of the fight, 1 at the time limit (or with the last of the gang left).</summary>
    public float Urgency => MasterPhase || Arena == null ? 1 : MathF.Max(HasClock ? 1 - TimeLeft / TimeLimit : 0, GangTotal > 0 && !Rules.Endless ? (float)GangDown / GangTotal : 0);
    bool Escalated => !MasterPhase && (GangRemaining <= 3 && !Rules.Endless || HasClock && TimeLeft < 45);
    bool Lull => FightTime - LastEnemyAttack > 3f && IntroT > 4f;
    /// <summary>When any of the gang last started a blow (fight time).</summary>
    public float LastEnemyAttack;
    int ActiveMax => Rules.At(Rules.Active, Difficulty);

    // ---------------------------------------------------------------- state
    public Screen Screen = Screen.Title;
    public int ArenaIndex;
    public Arena Arena;
    public Player Hero;
    public readonly List<Enemy> Enemies = new();
    public MasterNpc Master;
    public Enemy Vicky;
    public readonly List<Item> Items = new();
    public readonly CameraRig Cam = new();
    public int Tokens;
    public bool MasterPhase;
    public float TimeLeft, FightTime, IntroT, MasterT, EndT;
    public int GangTotal, GangDown;
    public string DefeatReason = "";
    readonly Queue<EnemyDef> queue = new();
    /// <summary>What has been picked up in this fight, and how much there was to pick up (Arena.Pickups).</summary>
    public int Collected, PickupsTotal;
    /// <summary>Whether the arena's goal can be walked into yet (with things to collect: once they all are).</summary>
    public bool GoalOpen => Arena?.Goal != null && Collected >= PickupsTotal;
    string winTitle, winSub;
    float spawnT;
    int seed = 1;
    bool warned30, warned10, victoryPending, defeatPending;
    float heartT;
    public string Prompt = "";
    // focus strike (slow-motion close-up)
    public bool FocusActive; float focusT, focusOut; Fighter focusTarget; int focusSide;
    public Dictionary<string, float> Best = new();
    bool quit;

    // automated testing
    public AutoPilot Auto;
    public float FixedDt;
    /// <summary>Hit lab (tests): no spawning, a fixed side camera.</summary>
    public bool Lab; public Camera3D? LabCam;

    /// <summary>Hit lab: replace the gang with one fighter of a kind (Vicky is moved in for her own blows).</summary>
    public Enemy LabEnemy(EKind kind, ItemKind? item, Vector3 pos, float facing, bool keep = false)
    {
        queue.Clear();
        if (!keep) foreach (var e in Enemies) if (e != Vicky) e.Removed = true;
        Items.RemoveAll(i => i.Holder != null && i.Holder != Hero);
        Enemy n;
        if (kind == EKind.Vicky && Vicky != null) { n = Vicky; n.Engaged = true; }
        else { n = new Enemy(kind, seed++); Enemies.Add(n); if (Vicky != null) Vicky.Pos = Arena.VickySpot; }
        n.LabPuppet = true;
        n.Pos = pos; n.Facing = facing; n.Knock = Vector3.Zero; n.MoveVel = Vector3.Zero;
        n.SetState(FState.Idle);
        if (item is { } k) { var it = new Item(k, pos) { Holder = n }; n.Held = it; Items.Add(it); }
        return n;
    }

    public Game() { I = this; }

    public IEnumerable<Fighter> Fighters
    {
        get
        {
            if (Hero != null) yield return Hero;
            foreach (var e in Enemies) yield return e;
            if (Master != null) yield return Master;
        }
    }

    public int GangRemaining => queue.Count + Enemies.Count(e => !e.IsBoss && e.State != FState.KO && e.State != FState.Falling && !e.Removed);
    public int GangActive => Enemies.Count(e => !e.IsBoss && e.Alive);

    // ---------------------------------------------------------------- main loop
    public void Run(string[] args)
    {
        Sfx.Offline = args.Contains("--record");
        Sfx.Init();
        LoadSave();
        InitUI();
        int mi = Array.IndexOf(args, "--menus");
        if (mi >= 0) { RenderMenus(mi + 1 < args.Length ? args[mi + 1] : "menus"); return; }
        if (AutoPilot.TryParse(args, out var auto)) { Auto = auto; Difficulty = auto.Difficulty; FixedDt = 1 / 60f; StartFight(auto.Arena); }
        else Sfx.Music("menu");
        SetTargetFPS(Auto != null ? 60 : Settings.FpsCap);
        while (!WindowShouldClose() && !quit)
        {
            float dt = FixedDt > 0 ? FixedDt : MathF.Min(GetFrameTime(), 1 / 30f);
            if (Sfx.Offline) Sfx.Clock += dt;
            Update(dt);
            if (Auto == null || Auto.ShouldDraw(this)) Draw();
            if (Auto != null && Auto.Done) break;
        }
        Sfx.Shutdown();
    }

    void Update(float dt)
    {
        Sfx.Update();
        bool fightMode = Screen == Screen.Fight;
        var input = Inp.Read(fightMode && Auto == null);
        if (fightMode && Auto == null && !IsCursorHidden()) DisableCursor();
        if (!fightMode && IsCursorHidden()) EnableCursor();
        switch (Screen)
        {
            case Screen.Fight: UpdateFight(dt, input); break;
            default: UpdateMenus(dt, input); break;
        }
    }

    // ---------------------------------------------------------------- fight setup
    public void StartFight(int arenaIndex)
    {
        arenaIndex = Math.Clamp(arenaIndex, 0, Arenas.All.Length - 1);      // (a game of fewer arenas than the built-in one)
        ArenaIndex = arenaIndex;
        Arena = Arenas.All[arenaIndex]();
        Rules.Restore(); Arena.ArenaRules?.Invoke();
        FocusActive = false; focusOut = 0; Sfx.PitchScale = 1; Cam.CineSpeed = 1.5f;
        DodgeCineActive = false; dodgeOut = 0; focusReq = dodgeReq = 1; counterHitT = focusHitT = -1; lastBigCounter = -99;
        Fx.Clear();
        Items.Clear(); Enemies.Clear(); queue.Clear();
        Master = null; MasterPhase = false; Tokens = 0;
        foreach (var (k, p) in Arena.ItemSpawns) Items.Add(new Item(k, p));
        Hero = new Player { Pos = Arena.HeroStart };
        if (GameDef.HeroHP > 0) Hero.MaxHP = Hero.HP = GameDef.HeroHP;
        // the heartbeat is heard once it pounds (~115 bpm on), louder as it climbs
        Hero.Stress.OnBeat = st => { if (Screen == Screen.Fight && st.HeartRate > 115) Sfx.Play("heart", Math.Clamp((st.HeartRate - 115) / 70, 0.15f, 0.95f), 0.9f + (st.HeartRate - 115) / 400); };
        Hero.Facing = U.YawTo(Arena.HeroStart, Arena.VickySpot);
        Cam.Snap(Hero); Cam.Yaw = Hero.Facing; Cam.Pitch = 0.3f; Cam.MasterMode = false; Cam.Cinematic = false; Cam.CineBlend = 0;

        Vicky = null;
        if (Rules.Boss)
        {
            Vicky = new Enemy(Arena.Boss ?? EnemyDef.All[EKind.Vicky], 0) { Pos = Arena.VickySpot, IsBoss = true };
            Vicky.Facing = U.YawTo(Arena.VickySpot, Arena.HeroStart);
            Vicky.SetState(FState.Spectate);
            Enemies.Add(Vicky);
        }

        foreach (var k in Arena.Roster) queue.Enqueue(k);
        GangTotal = Arena.Roster.Length; GangDown = 0;
        Collected = 0; PickupsTotal = Arena.Pickups.Count; winTitle = winSub = null; goalSaid = alarmSaid = false;
        foreach (var post in Arena.Guards)
        {
            var e = new Enemy(post.Kind, seed++) { Post = post, Pos = post.Route.Length > 0 ? post.Route[0] : Arena.RandomFreePoint() };
            e.Facing = !float.IsNaN(post.Facing) ? post.Facing * MathF.PI / 180f : post.Route.Length > 1 ? U.YawTo(post.Route[0], post.Route[1]) : U.YawTo(e.Pos, Arena.HeroStart);
            e.SetState(FState.Idle);
            Arm(e); Enemies.Add(e); GangTotal++;
        }
        TimeLeft = TimeLimit; FightTime = 0; IntroT = 0; MasterT = 0; EndT = 0; LastEnemyAttack = 0;
        warned30 = warned10 = victoryPending = defeatPending = false;
        spawnT = 0.6f;
        for (int i = 0; i < 2 && queue.Count > 0; i++) Spawn(queue.Dequeue());
        Screen = Screen.Fight;
        Sfx.Music("fight");
        Sfx.Play("bell", 0.7f);
        Scripts.Each(sc => sc.FightStart(this));
    }

    void Spawn(EnemyDef kind)
    {
        if (Arena.Entrances.Count == 0) { SpawnEnemy(kind, Arena.RandomFreePoint()); return; }
        var ent = U.Pick(Arena.Entrances);
        var e = new Enemy(kind, seed++);
        var side = U.Right(U.YawTo(ent.from, ent.to));
        e.Pos = ent.from + side * U.F(-0.8f, 0.8f);
        e.EnterTarget = ent.to + new Vector3(U.F(-1.2f, 1.2f), 0, U.F(-1.2f, 1.2f));
        e.Facing = U.YawTo(ent.from, ent.to);
        e.SetState(FState.Entering);
        e.IgnoreBounds = true;
        Arm(e);
        Enemies.Add(e);
    }

    void Arm(Enemy e)
    {
        if (e.Def.Weapons == null || e.Def.Weapons.Length == 0) return;
        var it = new Item(U.Pick(e.Def.Weapons), e.Pos) { Holder = e };
        e.Held = it; Items.Add(it);
    }

    public void CallReinforcements(int n)
    {
        var who = Rules.Reinforcements;
        if (who.Length == 0) return;
        for (int i = 0; i < n; i++) queue.Enqueue(who[i % who.Length]);
        GangTotal += n;
        spawnT = 0.3f;
    }

    // ---------------------------------------------------------------- for a game's code (GameScript)
    /// <summary>Puts one more of a kind of enemy into the fight: through an entrance (the default), or standing at a spot.</summary>
    public Enemy SpawnEnemy(EnemyDef kind, Vector3? at = null)
    {
        if (at is not { } pos) { Spawn(kind); return Enemies[^1]; }
        var e = new Enemy(kind, seed++) { Pos = pos };
        if (Hero != null) e.Facing = U.YawTo(pos, Hero.Pos);
        e.SetState(FState.Idle);
        Arm(e);
        Enemies.Add(e);
        return e;
    }
    public Enemy SpawnEnemy(string kind, Vector3? at = null) => SpawnEnemy(EnemyDef.Get(kind) ?? throw new ArgumentException($"no kind of enemy called {kind}"), at);

    /// <summary>Adds men to the queue waiting to come in (counted in the gang's total).</summary>
    public void QueueEnemies(params EnemyDef[] kinds) { foreach (var k in kinds) queue.Enqueue(k); GangTotal += kinds.Length; }

    /// <summary>The fight is won (the victory screen follows after a breath). The texts replace "victory.title" / "victory.sub".</summary>
    public void Win(string title = null, string sub = null)
    {
        if (victoryPending || defeatPending || Screen != Screen.Fight) return;
        victoryPending = true; EndT = 0; winTitle = title; winSub = sub;
        Fx.Slow(0.25f, 1.5f);
        Sfx.Play("bell", 1f);
        Sfx.Music(null);
        Banner(title ?? Rules.T("victory.title"), sub ?? Rules.T("victory.sub"), U.C(255, 220, 90), 3f);
        foreach (var o in Enemies) if (o.Alive && !o.Busy) o.SetState(FState.Taunt);
    }

    /// <summary>The fight is lost, whatever state the hero is in. reason: "gang", "master", "clock" or a text of the game's own.</summary>
    public void Lose(string reason = "gang")
    {
        if (victoryPending || defeatPending || Screen != Screen.Fight) return;
        BeginDefeat(reason);
    }

    /// <summary>Whether the fight is still being fought (not yet won or lost).</summary>
    public bool Fighting => Screen == Screen.Fight && !victoryPending && !defeatPending;

    /// <summary>Whether the hero is where guards cannot see him: in a hiding place and not running.</summary>
    public bool HeroHidden => Hero != null && !Hero.Sprinting && Arena != null && Arena.Hides.Exists(h => h.Contains(Hero.Pos));
    /// <summary>The surest any guard is that he has seen the hero (0..1); 0 with no guards on their rounds.</summary>
    public float Suspicion { get { float m = 0; foreach (var e in Enemies) if (e.OnGuard && e.Alive) m = MathF.Max(m, e.Suspicion); return m; } }

    /// <summary>A guard is sure he has seen the hero.</summary>
    public void OnCaught(Enemy by)
    {
        if (!Fighting) return;
        Scripts.Each(sc => sc.Caught(this, by));
        if (!Fighting) return;
        if (Rules.OnCaught == Caught.Lose)
        {
            Fx.Text(by.HeadPos + new Vector3(0, 0.4f, 0), Rules.T("guard.seen"), U.C(255, 80, 60), 26, 1.2f);
            Lose("caught");
            return;
        }
        // the alarm: he and every guard within earshot give up their rounds and fight
        foreach (var e in Enemies) if (e.Post != null && !e.Alerted && (e == by || U.FlatDist(e.Pos, by.Pos) < 14f)) { e.Alerted = true; e.Suspicion = 1; e.Cooldown = U.F(0.3f, 0.9f); }
        if (!alarmSaid) { alarmSaid = true; Banner(Rules.T("guard.seen"), Rules.T("guard.alarm"), U.C(255, 80, 60), 2.2f); Sfx.Play("bell", 0.7f, 1.2f); Sfx.Music("tense"); }
    }

    bool goalSaid, alarmSaid;
    void UpdateObjectives()
    {
        if (!Fighting || Hero == null || !Hero.Alive) return;
        foreach (var tr in Arena.Triggers)
        {
            if (tr.Fired && tr.Once || tr.NeedsAll && Collected < PickupsTotal) continue;
            bool inside = U.FlatDist(tr.Pos, Hero.Pos) < tr.Radius;
            if (inside && !tr.Fired) { tr.Fired = true; tr.Do?.Invoke(this); Scripts.Each(sc => sc.Trigger(this, tr)); if (!Fighting) return; }
            else if (!inside && !tr.Once) tr.Fired = false;
        }
        foreach (var p in Arena.Pickups)
        {
            if (p.Taken || U.FlatDist(p.Pos, Hero.Pos) > p.Radius + Hero.Radius) continue;
            p.Taken = true; Collected++;
            if (p.Heal > 0) Hero.HP = MathF.Min(Hero.MaxHP, Hero.HP + p.Heal);
            Sfx.Play("ding", 0.6f, 1.1f + 0.04f * Collected);
            Fx.Spark(p.Pos + new Vector3(0, 0.9f, 0), p.Color, 14, 3.5f);
            Fx.Text(p.Pos + new Vector3(0, 1.6f, 0), p.Label ?? $"{Collected} / {PickupsTotal}", p.Color, 20, 0.9f);
            if (p.Title != null || p.Text != null) Banner(p.Title ?? "", p.Text ?? "", p.Color, 3.6f);
            Scripts.Each(sc => sc.Pickup(this, p));
        }
        if (Rules.Win == WinBy.Collect && PickupsTotal > 0 && Collected >= PickupsTotal) { Win(); return; }
        if (Arena.Goal is { } goal)
        {
            if (GoalOpen && !goalSaid && PickupsTotal > 0) { goalSaid = true; Banner(Rules.T("goal.open"), "", goal.Color, 2f); Sfx.Play("ding", 0.8f, 0.8f); }
            if (GoalOpen && U.FlatDist(goal.Pos, Hero.Pos) < goal.Radius)
            {
                Scripts.Each(sc => sc.Goal(this));
                if (Rules.Win == WinBy.Reach) Win();
            }
        }
    }

    // ---------------------------------------------------------------- fight update
    void UpdateFight(float realDt, InputFrame input)
    {
        if (Auto != null) input = Auto.Make(this, realDt);
        if (input.Pause && !victoryPending && !defeatPending) { Screen = Screen.Paused; PauseIndex = 0; Sfx.Play("ui"); return; }

        if (Auto == null && Settings.Tune(realDt, FightTime) is { } tuned) Banner("GRAPHICS", tuned, U.C(170, 210, 255), 3.5f);
        if (Auto == null) Settings.Adapt(realDt, FightTime);
        UpdateFocus(realDt);
        UpdateDodgeCine(realDt);
        UpdateTime(realDt);
        float dt = realDt;
        if (Fx.Hitstop > 0) { Fx.Hitstop -= realDt; dt = 0; }
        else dt *= Fx.TimeScale;

        IntroT += realDt;
        bool controls = IntroT > 2.6f && !victoryPending && !defeatPending;
        FightTime += dt;

        // ---- intro camera
        if (IntroT < 2.6f)
        {
            Cam.Cinematic = true;
            Fighter v = Vicky ?? (Fighter)Hero;
            Cam.CinePos = v.Pos + v.Fwd * 2.6f + U.Right(v.Facing) * 0.9f + new Vector3(0, 1.75f, 0);
            Cam.CineTarget = v.HeadPos - new Vector3(0, 0.15f, 0);
            Cam.CineFov = 45;
            if (IntroT > 0.25f && IntroT - realDt <= 0.25f && Rules.T("boss.intro") is { Length: > 0 } line) Vicky?.Say(line, 3);
        }
        else if ((!MasterPhase || MasterT > 3.2f) && !defeatPending && !FocusActive && !DodgeCineActive) Cam.Cinematic = false;
        if (IntroT > 2.6f && IntroT - realDt <= 2.6f) Banner(Rules.T("fight.title"), Rules.T("fight.sub." + Rules.Win.ToString().ToLowerInvariant()), U.C(255, 210, 80), 1.6f);

        // ---- clock
        if (controls && !MasterPhase && HasClock)
        {
            TimeLeft -= dt;
            if (!warned30 && TimeLeft <= 30) { warned30 = true; Banner(Rules.T("clock.30"), Rules.OnTimeUp == TimeUp.Master ? Rules.T("clock.30.sub") : "", U.C(255, 80, 60), 2f); Sfx.Music("tense"); }
            if (!warned10 && TimeLeft <= 10) { warned10 = true; Banner("10", "", U.C(255, 60, 50), 0.8f); }
            if (TimeLeft <= 0)
            {
                TimeLeft = 0;
                if (Rules.OnTimeUp == TimeUp.Master) StartMasterPhase();
                else if (Rules.OnTimeUp == TimeUp.Victory) Win();
                else Lose("clock");
            }
        }
        if (MasterPhase) MasterT += realDt;

        // ---- spawning
        if (!MasterPhase && !victoryPending && !Lab)
        {
            spawnT -= dt;
            if (queue.Count == 0 && Rules.Endless && Arena.Roster.Length > 0 && !defeatPending) foreach (var k in Arena.Roster) { queue.Enqueue(k); GangTotal++; }
            if (queue.Count > 0 && GangActive < ActiveMax && spawnT <= 0) { Spawn(queue.Dequeue()); spawnT = 1.1f; }
            if (Vicky != null && Vicky.State == FState.Spectate && GangRemaining == 0) EngageVicky();
        }

        // ---- fighters
        Hero.In = controls && Hero.State != FState.KO ? input : default;
        if (!Rules.HeroAttacks) { Hero.In.Light = Hero.In.Heavy = Hero.In.Focus = false; }
        Hero.CamYaw = Cam.Yaw;
        if (dt > 0)
        {
            EngineLog.Stage(this, "start");
            BeginBodies(dt);
            foreach (var f in Fighters.ToList()) f.Think(dt);
            EngineLog.Stage(this, "think");
            foreach (var f in Fighters.ToList()) f.Tick(dt);
            EngineLog.Stage(this, "own motion");
            MarkPositions();
            Separate();
            BuildSolids();
            SeparateBodies();
            bool poseLast = Phys.On && Phys.PoseLast;
            if (!poseLast)
            {
                SolveContacts();
                SeparateBodies();   // what the limbs could not clear by moving, the bodies give way to
            }
            LimitPushes();
            EngineLog.Stage(this, "contact pushes");
            BodiesOutOfSolids();
            EngineLog.Stage(this, "out of solids");
            BarrelsAndBodies();
            if (poseLast)
            {   // every body is where this step leaves it: now the poses, then the limbs against each other
                foreach (var f in Fighters.ToList()) f.PoseStep();
                SolveContacts();
            }
            foreach (var f in Fighters) f.RecordFeet();
            UpdateItems(dt);
            ItemsSolid();
            UpdateProps(dt);
            EngineLog.Stage(this, "barrels and items");
            EngineLog.Step(this, dt);
        }
        Enemies.RemoveAll(e => e.Removed);
        UpdatePrompt();
        if (dt > 0) { UpdateObjectives(); if (Fighting) Scripts.Each(sc => sc.Tick(this, dt)); }

        // ---- results
        if (!Hero.Alive && !defeatPending && !victoryPending && Hero.State == FState.KO) BeginDefeat(MasterPhase ? "master" : "gang");
        if (victoryPending || defeatPending)
        {
            EndT += realDt;
            if (victoryPending && EndT > 1.6f && Hero.Alive && Hero.State != FState.Victory && !Hero.Busy) { Hero.SetState(FState.Victory); Hero.MoveVel = Vector3.Zero; }
            if (victoryPending && EndT > 4.2f) FinishVictory();
            if (defeatPending && EndT > 5.0f) { Screen = Screen.Defeat; MenuIndex = 0; Sfx.Music(null); Scripts.Each(sc => sc.FightEnd(this, false)); }
        }

        // ---- camera
        Fighter focus = null;
        if (MasterPhase && Master != null && Master.Arrived) focus = Master;
        else
        {
            float best = 6.5f;
            foreach (var e in Enemies)
                if (e.Alive && e.State is not (FState.Entering or FState.Spectate or FState.Watch))
                {
                    float d = U.FlatDist(e.Pos, Hero.Pos);
                    if (d < best) { best = d; focus = e; }
                }
        }
        Cam.Update(realDt, Hero, focus, input, controls || defeatPending);
        { var lc = LabCam ?? Cam.Cam; Sfx.Listener = lc.Position; Sfx.ListenerRight = Vector3.Normalize(Vector3.Cross(lc.Target - lc.Position, Vector3.UnitY)); }
        // his heart: heard once it pounds, and past ~170 bpm everything else fades (auditory exclusion)
        Sfx.Duck = Screen == Screen.Fight ? 1 - 0.65f * Hero.Stress.Exclusion : 1;
        Fx.Update(dt, realDt);
        UpdateBanners(realDt);
    }

    // ---------------------------------------------------------------- defence cinematic
    /// <summary>Slow motion and a cinematic camera whenever Arjun gets out of the way of a blow (on by default).</summary>
    public static bool DodgeSlowMo = true;
    public bool DodgeCineActive; public int DodgeCineCount;
    float dodgeCineT, dodgeOut, dodgeSide;
    Fighter dodgeThreat; DodgeKind dodgeKind;

    /// <summary>Real seconds that must pass after a slow-motion shot ends before the next one: inside that, a
    /// defence or a counter gets a quick dip (and an impact freeze) instead. With every defence filmed, a long fight
    /// with a dodge every ~7 s ran in slow motion half the time (autopilot, measured) - which makes it ordinary.</summary>
    public const float CineCooldown = 5f;
    float lastCineEnd = -99;
    public bool CineCooling => realClock - lastCineEnd < CineCooldown;

    public void BeginDodgeCine(Player p, Fighter threat, DodgeKind kind, bool label = true)
    {
        if (!DodgeSlowMo || FocusActive) return;
        if (CineCooling && !DodgeCineActive) { Fx.Slow(0.5f, 0.22f); return; }   // a dip, not a shot
        DodgeCineCount++;
        dodgeThreat = threat; dodgeKind = kind; dodgeCineT = 0; dodgeOut = 0; counterBlend = 0; counterHitT = -1; promptShown = false;
        parryCine = false;
        // the side of the line the camera stands on: away from where he moves, so he moves into clear space and the
        // blow is seen going past him - unless the gang standing around would block that side
        // (+1 = his right). Slips and side-steps: the camera stands on the side he moves to, a quarter round from
        // behind the attacker - his head / body moves out from behind the attacker into clear view as the blow passes
        float pref = kind is DodgeKind.SlipLeft or DodgeKind.SideStepLeft ? -1 : kind is DodgeKind.SlipRight or DodgeKind.SideStepRight ? 1 : 0;
        // the shot is composed once, where the two of them stand now, and held: a still camera lets the eye follow
        // the bodies (a camera moving during the dodge reads as the camera moving). ShotDirector picks it.
        var shot = ComposeShot(p, threat, ShotStyle.Defence, pref);
        dodgeSide = shot.Side; shotCam = shot.Cam; shotLook = shot.Look; shotFov = shot.Fov; shotMid = threat != null ? (p.Pos + threat.Pos) * 0.5f : p.Pos;
        counterShotSet = false;
        if (!DodgeCineActive) { Sfx.Play("whoosh", 0.8f, 0.5f); }
        DodgeCineActive = true;
        Cam.Cinematic = true; Cam.CineSpeed = 8f; Cam.CineBlend = 1;          // a cut, not a swoop
        Cam.CinePos = shotCam; Cam.CineTarget = shotLook; Cam.CineFov = shotFov;
        if (label) Fx.Text(p.Pos + new Vector3(0, 2.25f, 0), Defence.Name(kind), U.C(200, 230, 255), 18, 0.7f);
    }
    Vector3 shotCam, shotLook, shotMid, counterCam, counterLook, counterMid; float counterBlend, lastRecompose = -9, shotFov = 42, counterFov = 40; bool counterShotSet;

    public void OnCounter(Player p, Fighter t)
    {
        if (!DodgeCineActive && DodgeSlowMo && !FocusActive)
        {   // a counter thrown after the shot had already ended (a late press): it still gets its moment
            BeginDodgeCine(p, t, p.DodgeType, false);
        }
        if (DodgeCineActive) { dodgeCineT = MathF.Min(dodgeCineT, 1.2f); counterHitT = -1; counterWhiff = false; }
    }

    /// <summary>A parried blow (block pressed just before it landed): the attacker is thrown off balance and the
    /// same slow-motion counter window opens as after a defence.</summary>
    public void BeginParryCine(Player p, Fighter attacker)
    {
        if (!DodgeSlowMo || FocusActive) { Fx.Slow(0.35f, 0.35f); return; }
        BeginDodgeCine(p, attacker, DodgeKind.PullBack, false);
        parryCine = true;
    }

    /// <summary>The counter has landed (called from AfterHit): the impact is the shot.</summary>
    public void OnCounterLanded(Fighter t, HitResult res, Vector3 contact, Vector3 dir)
    {
        if (!DodgeCineActive)
        {   // a counter between shots: still felt - a freeze on contact and a short dip
            Fx.Stop(0.08f); Fx.Slow(res is HitResult.KO or HitResult.Down ? 0.25f : 0.35f, 0.25f); Fx.Shake(0.15f);
            return;
        }
        counterHitT = 0; counterRes = res;
        // the full treatment is kept for the counters that earn it: one that drops him, or the first in a while.
        // Every counter at full length had the fight in slow motion half the time (measured with the autopilot:
        // 38-62% of a fight), which stops it feeling special. The rest get a short, punchy version.
        counterBig = res is HitResult.KO or HitResult.Down || realClock - lastBigCounter > 12f;   // real seconds: game time crawls in slow motion
        if (counterBig) lastBigCounter = realClock;
        Fx.Stop(res is HitResult.KO or HitResult.Down ? 0.16f : 0.11f);      // a beat of stillness on contact
        Fx.Shake(0.22f);
        Fx.Impact(contact, dir, 110);
        Sfx.Play("heavy", 0.9f, 0.75f);
        Cam.OnParry();                                                        // the lens punches in
    }

    // ---- time: every slow-motion request (defence, counter, focus strike, knockout beats) resolves here, so
    // they never fight over the clock; it eases down fast (a beat) and back up slowly (a breath), never snaps
    float focusReq = 1, dodgeReq = 1, counterHitT = -1, focusHitT = -1, lastBigCounter = -99; HitResult counterRes; bool counterWhiff, parryCine, promptShown, counterBig = true;
    float realClock;
    void UpdateTime(float realDt)
    {
        realClock += realDt;
        float want = MathF.Min(MathF.Min(focusReq, dodgeReq), Fx.SlowTimer > 0 ? Fx.SlowScale : 1);
        float tau = want < Fx.TimeScale ? 0.045f : 0.14f;
        Fx.TimeScale += (want - Fx.TimeScale) * (1 - MathF.Exp(-realDt / tau));
        if (MathF.Abs(Fx.TimeScale - want) < 0.003f) Fx.TimeScale = want;
        // sound drops in pitch with the clock (but not to a drone)
        Sfx.PitchScale = U.Lerp(1f, 0.6f, U.Clamp01((1 - Fx.TimeScale) / 0.85f));
        if (!DodgeCineActive && !FocusActive && Fx.TimeScale > 0.97f && (dodgeOut > 0 || focusOut > 0)) { dodgeOut = focusOut = 0; Cam.CineSpeed = 1.5f; }
    }

    void UpdateDodgeCine(float realDt)
    {
        if (!DodgeCineActive) { dodgeReq = 1; return; }
        dodgeCineT += realDt;
        var h = Hero; var t = dodgeThreat;
        bool countering = h.State == FState.Attack && h.IsCounter;
        if (countering && counterHitT >= 0) counterHitT += realDt;
        // the counter is filmed on the man it is thrown at (in a crowd he need not be the one who swung)
        if (countering && h.LockTarget != null && h.LockTarget.Alive && h.LockTarget != t) { t = dodgeThreat = h.LockTarget; counterShotSet = false; }

        // The clock, as a director would cut it:
        //  - the defence: slow (0.26x), slowest (0.16x) while the blow is actually passing him - the near miss;
        //  - the counter's wind-up 0.55x, the last 0.06 s into contact 0.15x, so the blow is seen arriving;
        //  - contact: a freeze (hitstop), then 0.1x for a third of a second to watch the head snap or the body fold,
        //    easing out to 0.45x by ~1.2 s; a knockdown is held longer to see him go down;
        //  - the window to press the counter stays slow (0.3x) so it can be read and taken.
        float req;
        if (counterHitT >= 0)
        {   // landed: held, then breathing back out (through the end of the blow and the man's reaction)
            float hold = !counterBig ? 0.12f : counterRes is HitResult.KO or HitResult.Down ? 0.5f : 0.32f;
            float outT = counterBig ? 0.9f : 0.3f;
            req = counterHitT < hold ? 0.1f : U.Lerp(0.1f, counterBig ? 0.45f : 0.7f, U.EaseInOut(U.Clamp01((counterHitT - hold) / outT)));
        }
        else if (countering)
        {
            var a = h.Atk;
            // the wind-up at 0.55x, only the last 0.06 s of the blow into contact deep (0.15x, ~0.4 s real): the
            // captured punches and kicks wind up for 0.26-0.5 s, and slowing a fixed share of that (45% at 0.12x)
            // made a counter take 1.3-2.6 s of real time from the press to the hit (autopilot, measured)
            req = h.AtkT < a.Startup - 0.06f ? 0.55f : 0.15f;
            // past the moment it should have landed and it has not: a miss is not held - it releases at once
            // (held at 0.12x through the rest of the blow, a whiffed counter was ~1.25 s of real time)
            if (h.AtkT > a.Startup + a.Active * 0.5f) { req = 0.6f; counterWhiff = true; }
        }
        else if (h.State == FState.Dodge)
        {
            bool passing = t != null && t.State == FState.Attack && t.Atk != null && t.AtkT > t.Atk.Startup - 0.06f && t.AtkT < t.Atk.Startup + t.Atk.Active + 0.04f;
            req = passing ? 0.16f : 0.26f;
        }
        else req = 0.3f;
        dodgeReq = req;
        Fx.SlowTimer = MathF.Min(Fx.SlowTimer, 0.01f);   // a knockout beat inside the shot is the shot's to time

        // the counter's window: say so, once
        if (!countering && !promptShown && t != null && t.Alive && h.CounterOpen && (h.State != FState.Dodge || h.StateT > h.DodgeTime * 0.5f))
        {
            promptShown = true;
            Fx.Text(h.Pos + new Vector3(0, 2.0f, 0), "PUNCH or KICK  -  COUNTER", U.C(255, 225, 140), 17, 0.9f);
        }

        // held shot through the defence; on the counter the camera eases round to side-on to show it land - and is
        // there before the blow lands (0.45 s), then drifts slowly round the moment of impact
        if (countering) counterBlend = MathF.Min(1, counterBlend + realDt / 0.45f);
        if (countering && !counterShotSet)
        {   // the counter's shot: side-on, low, close, on the same side of the line as the defence's
            var cs = ComposeShot(h, t, ShotStyle.Counter, dodgeSide);
            counterCam = cs.Cam; counterLook = cs.Look; counterFov = cs.Fov; counterShotSet = true;
            counterMid = t != null ? (h.Pos + t.Pos) * 0.5f : h.Pos;
        }
        // the shots follow the pair as they move (a held framing, carried with them)
        var midNow = t != null ? (h.Pos + t.Pos) * 0.5f : h.Pos;
        var follow0 = U.Flat(midNow - shotMid) * 0.6f;
        var follow1 = counterShotSet ? U.Flat(midNow - counterMid) * 0.8f : Vector3.Zero;
        float cb = U.EaseInOut(counterBlend);
        var camPos = counterShotSet ? Vector3.Lerp(shotCam + follow0, counterCam + follow1, cb) : shotCam + follow0;
        var mid = counterShotSet ? Vector3.Lerp(shotLook + follow0, counterLook + follow1, cb) : shotLook + follow0;
        if (counterHitT > 0)
        {   // after the impact: a slow drift round the two of them and a little lower, the moment held from a moving eye
            var axis0 = t != null ? U.Norm(U.Flat(t.Pos - h.Pos)) : h.Fwd;
            float orbit = MathF.Min(0.6f, counterHitT * 0.45f);
            camPos += axis0 * orbit * 0.9f - new Vector3(0, 0.12f * MathF.Min(1, counterHitT), 0);
        }
        // someone stepping into the shot: come in closer rather than look through him
        float clear = 1;
        foreach (var f in Fighters)
        {
            if (f == h || f == t || f.Removed || f.IsDowned || f.State == FState.KO) continue;
            // what must be seen is Arjun: his head and his body
            foreach (float y in new[] { 1.6f, 1.0f })
            {
                var subj = h.Pos + new Vector3(0, y * h.Scale, 0);
                for (int i = 3; i <= 20; i++)
                {
                    float k = i / 20f; var q = Vector3.Lerp(subj, camPos, k);
                    if (q.Y > f.Pos.Y - 0.1f && q.Y < f.Pos.Y + 1.95f * f.Scale && U.FlatDist(q, f.Pos) < 0.62f * f.Scale) { clear = MathF.Min(clear, k - 0.08f); break; }
                }
            }
        }
        // the shot was composed clear of them: a man who walks in later gets a new shot composed round him (the rig
        // carries the camera there), and until it arrives the camera comes in front of him
        if (clear < 1 && realClock - lastRecompose > 0.3f)
        {
            lastRecompose = realClock;
            var ns = ComposeShot(h, t, counterShotSet ? ShotStyle.Counter : ShotStyle.Defence, dodgeSide);
            var nm = t != null ? (h.Pos + t.Pos) * 0.5f : h.Pos;
            if (counterShotSet) { counterCam = ns.Cam; counterLook = ns.Look; counterFov = ns.Fov; counterMid = nm; }
            else { shotCam = ns.Cam; shotLook = ns.Look; shotFov = ns.Fov; shotMid = nm; }
        }
        if (clear < 1) camPos = Vector3.Lerp(mid, camPos, MathF.Max(0.6f, clear));
        // a crate between camera and fighters: the camera comes in front of it (never films the crate's side)
        float pc = PropsClear(mid, camPos);
        if (pc < 1) camPos = Vector3.Lerp(mid, camPos, MathF.Max(0.55f, pc - 0.06f));
        KeepCamInside(ref camPos);
        float punch = counterHitT >= 0 ? 5 * U.EaseInOut(U.Clamp01(counterHitT / 0.35f)) : 0;      // push in on the hit
        Cam.CinePos = camPos; Cam.CineTarget = mid; Cam.CineFov = U.Lerp(shotFov, counterShotSet ? counterFov : shotFov, cb) + (clear < 1 ? 6 : 0) - punch;

        bool inDefence = h.State == FState.Dodge || (parryCine && h.State == FState.Block && dodgeCineT < 1.4f);
        // the counter is shown through to its impact and the reaction (or a knockdown) - not cut off at the end of
        // the blow's active frames, which ended the shot ~0.9 s after it began
        float after = !counterBig ? 0.5f : counterRes is HitResult.KO or HitResult.Down ? 1.9f : 1.25f;
        bool counterShown = countering ? (counterHitT >= 0 ? counterHitT < after : !counterWhiff)
            : counterHitT >= 0 && counterHitT < after;
        if (counterHitT >= 0 && !countering) counterHitT += realDt;                      // the blow ended: the reaction plays on
        bool waitingForCounter = h.State is FState.Idle or FState.Move or FState.Block && counterHitT < 0 && dodgeCineT < 1.4f && t != null && t.Alive && h.CounterOpen;
        if (!(inDefence || counterShown || waitingForCounter) || dodgeCineT > 5f || !h.Alive || h.IsDowned) EndDodgeCine();
    }

    /// <summary>Keeps a camera out of the walls and out of crates and machines it would otherwise sit inside.</summary>
    void KeepCamInside(ref Vector3 c)
    {
        var a = Arena;
        c.X = U.Clamp(c.X, a.MinX + 0.4f, a.MaxX - 0.4f); c.Z = U.Clamp(c.Z, a.MinZ + 0.4f, a.MaxZ - 0.4f);
        foreach (var p in a.Props)
            if (p.Collides && c.Y < p.Pos.Y + p.Size.Y + 0.2f) p.Push(ref c, 0.3f, out _);
    }

    /// <summary>How far from the subject toward the camera the line of sight stays clear of the crates and other
    /// solid props (0..1; 1 = the camera sees the subject).</summary>
    public static float PropsClear(Vector3 subject, Vector3 cam)
    {
        for (int i = 1; i <= 30; i++)
        {
            float k = i / 30f; var q = Vector3.Lerp(subject, cam, k);
            foreach (var (mn, mx) in Rig.PropBoxes)
                if (q.X > mn.X && q.X < mx.X && q.Y > mn.Y && q.Y < mx.Y && q.Z > mn.Z && q.Z < mx.Z) return k - 1 / 30f;
        }
        return 1;
    }

    void EndDodgeCine()
    {
        DodgeCineActive = false; dodgeOut = 1; dodgeReq = 1; parryCine = false; counterHitT = -1; lastCineEnd = realClock;
        Cam.Cinematic = false; Cam.CineFov = 50;
    }

    // ---------------------------------------------------------------- focus strike
    public void BeginFocus(Player p)
    {
        if (DodgeCineActive) EndDodgeCine();   // one director at a time: the focus strike takes the shot
        focusTarget = p.LockTarget;
        focusSide = p.Atk.Side == 0 ? 1 : p.Atk.Side;
        if (!FocusActive) { Sfx.Play("whoosh", 0.9f, 0.45f); Sfx.Play("heart", 0.6f); }
        FocusActive = true; focusT = 0; focusOut = 0; focusHitT = -1; focusShotSet = false;
        Cam.CineSpeed = 7f;
        Cam.CineFov = 36;
        Cam.Cinematic = true;
    }

    /// <summary>The focus strike has landed (called from AfterHit).</summary>
    public void OnFocusLanded() { if (FocusActive) focusHitT = 0; }

    Vector3 focusCam, focusMid; float focusFov = 38; bool focusShotSet;

    /// <summary>Whether a standing man other than his opponent is between the camera and Arjun.</summary>
    bool ArjunHidden(Fighter h, Fighter t, Vector3 cam)
    {
        foreach (var f in Fighters)
        {
            if (f == h || f == t || f.Removed || f.IsDowned || f.State == FState.KO) continue;
            foreach (float y in new[] { 1.6f, 1.0f })
            {
                var subj = h.Pos + new Vector3(0, y * h.Scale, 0);
                for (int i = 3; i <= 20; i++)
                {
                    var q = Vector3.Lerp(subj, cam, i / 20f);
                    if (q.Y > f.Pos.Y - 0.1f && q.Y < f.Pos.Y + 1.95f * f.Scale && U.FlatDist(q, f.Pos) < 0.62f * f.Scale) return true;
                }
            }
        }
        return false;
    }

    void UpdateFocus(float realDt)
    {
        if (!FocusActive) { focusReq = 1; return; }
        focusT += realDt;
        if (focusHitT >= 0) focusHitT += realDt;
        // 0.2x through the strike, 0.08x for a beat as it lands, then it breathes back out
        focusReq = focusHitT < 0 ? 0.2f : focusHitT < 0.3f ? 0.08f : U.Lerp(0.08f, 0.5f, U.EaseInOut(U.Clamp01((focusHitT - 0.3f) / 0.7f)));
        Fx.SlowTimer = MathF.Min(Fx.SlowTimer, 0.01f);

        // close-up from the striking side: both fighters framed side-on, aimed where the blow lands
        var h = Hero;
        var t = focusTarget != null && focusTarget.Alive ? focusTarget : null;
        bool kick = h.Atk != null && h.Atk.Zone != Zone.Head;
        var tgtPoint = t != null ? (kick ? t.Chest - new Vector3(0, 0.25f, 0) : t.HeadPos - new Vector3(0, 0.08f, 0)) : h.Chest + h.Fwd * 1.1f;
        var aim = Vector3.Lerp(h.Chest + new Vector3(0, kick ? -0.25f : 0.1f, 0), tgtPoint, 0.58f);
        // the shot is composed (ShotDirector: clear of bystanders and crates, Arjun's face to the lens, side-on to
        // the blow), and carried with the pair; recomposed if someone walks into it
        var midNow = t != null ? (h.Pos + t.Pos) * 0.5f : h.Pos;
        if (!focusShotSet || realClock - lastRecompose > 0.3f && ArjunHidden(h, t, focusCam + U.Flat(midNow - focusMid)))
        {
            if (focusShotSet) lastRecompose = realClock;
            var fs = ComposeShot(h, t, ShotStyle.Counter, focusSide);
            focusCam = fs.Cam; focusFov = fs.Fov; focusMid = midNow; focusShotSet = true; focusSide = (int)fs.Side;
        }
        var axis = t != null ? U.Norm(U.Flat(t.Pos - h.Pos)) : h.Fwd;
        float orbit = MathF.Min(0.35f, focusT * 0.25f);   // the camera drifts slowly around the moment
        var camPos = focusCam + U.Flat(midNow - focusMid) + axis * orbit;
        KeepCamInside(ref camPos);
        Cam.CinePos = camPos; Cam.CineTarget = aim; Cam.CineFov = focusFov - (focusHitT >= 0 ? 4 * U.EaseInOut(U.Clamp01(focusHitT / 0.3f)) : 0);

        bool attacking = h.State == FState.Attack && h.FocusStrike;
        bool aftermath = focusHitT >= 0 && focusHitT < 1.0f;
        // a chain is capped at 2.5 s of real time: held on, it could keep the fight in slow motion for 4 s a time
        if (!attacking && !aftermath && focusT > 0.25f || focusT > 2.5f || !h.Alive || h.IsDowned) EndFocus();
    }

    void EndFocus()
    {
        FocusActive = false; focusOut = 1; focusReq = 1; focusHitT = -1;
        Cam.Cinematic = false; Cam.CineFov = 50;
        Hero.FocusStrike = false;
    }

    public void EngageVicky()
    {
        Vicky.Engaged = true;
        Vicky.SetState(FState.Idle);
        Vicky.Cooldown = 1.2f;
        if (Rules.T("boss.stepsin") is { Length: > 0 } line) Vicky.Say(line, 3);
        Banner(Rules.T("boss.stepsin.title"), Rules.T("boss.stepsin.sub"), U.C(255, 90, 70), 2.2f);
        Sfx.Play("ding", 0.8f, 0.8f);
    }

    void StartMasterPhase()
    {
        MasterPhase = true; MasterT = 0; Tokens = 0;
        foreach (var e in Enemies) { if (e.HasToken) e.HasToken = false; }
        Banner(Rules.T("timeup.title"), Rules.T("timeup.sub"), U.C(255, 60, 50), 3.2f);
        Sfx.Play("bell", 0.9f, 0.85f);
        Sfx.Music("master");

        // the gang steps back and forms a ring
        var c = new Vector3(U.Clamp(Hero.Pos.X, Arena.MinX + 4, Arena.MaxX - 4), 0, U.Clamp(Hero.Pos.Z, Arena.MinZ + 4, Arena.MaxZ - 4));
        var alive = Enemies.Where(e => e.Alive && e.State != FState.Entering).ToList();
        for (int i = 0; i < alive.Count; i++)
        {
            var e = alive[i];
            float ang = i / (float)Math.Max(1, alive.Count) * MathF.Tau + 0.4f;
            var spot = c + U.Dir(ang) * 5.6f;
            spot.X = U.Clamp(spot.X, Arena.MinX + 0.8f, Arena.MaxX - 0.8f);
            spot.Z = U.Clamp(spot.Z, Arena.MinZ + 0.8f, Arena.MaxZ - 0.8f);
            e.WatchSpot = spot;
            if (e.State == FState.Spectate) { e.SetState(FState.Idle); e.Engaged = false; }
            if (e.State == FState.Block || e.State == FState.Taunt) e.SetState(FState.Idle);
        }

        Master = new MasterNpc { Pos = Arena.MasterFrom, Target = Arena.MasterTo, IgnoreBounds = true };
        Master.Facing = U.YawTo(Arena.MasterFrom, Arena.MasterTo);
        Master.SetState(FState.Entering);
        Cam.MasterMode = true;
        Cam.Cinematic = true;
        Cam.CinePos = Hero.Pos + U.Norm(U.Flat(Hero.Pos - Arena.MasterFrom)) * 2.5f + new Vector3(0, 1.4f, 0) + U.Right(U.YawTo(Hero.Pos, Arena.MasterFrom)) * 1.2f;
        Cam.CineTarget = Arena.MasterTo + new Vector3(0, 1.8f, 0);
        Cam.CineFov = 52;
        Fx.Slow(0.4f, 0.8f);
    }

    void BeginDefeat(string reason)
    {
        if (FocusActive) EndFocus();
        defeatPending = true; EndT = 0;
        DefeatReason = reason;
        if (Hero.Alive && Hero.State != FState.KO) { Hero.MoveVel = Vector3.Zero; Hero.In = default; }
        Fx.Slow(0.3f, 1.4f);
        Sfx.Play("boom", 1f, 0.7f);
        if (MasterPhase && Master != null) Master.SetState(FState.Victory);
        // frame the end: a low side shot of Arjun on the ground and whoever put him there
        Fighter over = MasterPhase && Master != null ? Master : (Fighter)Enemies.Where(e => e.Alive).OrderBy(e => U.FlatDist(e.Pos, Hero.Pos)).FirstOrDefault();
        var mid = over != null ? (Hero.Pos + over.Pos) * 0.5f : Hero.Pos;
        var side = over != null ? U.Right(U.YawTo(Hero.Pos, over.Pos)) : U.Right(Hero.Facing);
        var camPos = mid + side * 3.4f + new Vector3(0, 1.3f, 0);
        camPos.X = U.Clamp(camPos.X, Arena.MinX + 0.5f, Arena.MaxX - 0.5f);
        camPos.Z = U.Clamp(camPos.Z, Arena.MinZ + 0.5f, Arena.MaxZ - 0.5f);
        Cam.CinePos = camPos; Cam.CineTarget = mid + new Vector3(0, over != null ? 1.0f : 0.4f, 0); Cam.CineFov = 50;
        Cam.Cinematic = true;
        foreach (var e in Enemies) if (e.Alive && !e.Busy && e.State != FState.Spectate) { e.SetState(FState.Taunt); }
    }

    void FinishVictory()
    {
        Screen = Screen.Victory; MenuIndex = 0;
        Scripts.Each(sc => sc.FightEnd(this, true));
        float prev = Best.TryGetValue(Arena.Id, out var b) ? b : -1;
        if (TimeLeft > prev) { Best[Arena.Id] = TimeLeft; SaveBest(); NewRecord = true; } else NewRecord = false;
        Sfx.Music("menu");
    }

    public void OnEnemyKO(Enemy e)
    {
        Hero.KOs++;
        Scripts.Each(sc => sc.KO(this, e));
        if (e == Vicky)
        {
            if (!victoryPending && Rules.Win == WinBy.Boss)
            {
                Win();
                if (Rules.T("boss.down") is { Length: > 0 } line) Fx.Say(e, line, 3.5f);
            }
        }
        else
        {
            GangDown++;
            Sfx.Play("ding", 0.35f, U.F(0.95f, 1.1f));
            // the last of the gang goes down: the fight stops for a breath before Vicky steps in
            if (GangRemaining == 0 && !MasterPhase && !DodgeCineActive && !FocusActive) { Fx.Slow(0.22f, 1.1f); Cam.OnKnockout(); }
            if (Rules.Win == WinBy.Gang && GangRemaining == 0 && !Rules.Endless) Win();
        }
    }

    // ---------------------------------------------------------------- queries used by fighters
    public Fighter NearestEnemy(Vector3 p, float r)
    {
        Fighter best = null; float bd = r;
        foreach (var e in Enemies)
        {
            if (!e.Alive || e.State is FState.Entering or FState.Spectate || e.IsDowned) continue;
            float d = U.FlatDist(p, e.Pos);
            if (d < bd) { bd = d; best = e; }
        }
        if (Master != null && Master.Alive && Master.Arrived)
        {
            float d = U.FlatDist(p, Master.Pos);
            if (d < bd) best = Master;
        }
        return best;
    }

    public Fighter BestTarget(Vector3 p, Vector3 dir, float range, bool downed)
    {
        Fighter best = null; float bs = -9;
        IEnumerable<Fighter> cands = Enemies;
        if (Master != null && Master.Arrived) cands = cands.Append(Master);
        foreach (var e in cands)
        {
            if (!e.Alive || e.State is FState.Entering or FState.Spectate or FState.Grabbed) continue;
            // standing targets only for a blow: a man falling or getting up is not one (punches went to men
            // already on the way down, landing on nothing); a stomp takes a man lying down
            if (downed ? e.State != FState.Down : e.IsDowned) continue;
            var to = U.Flat(e.Pos - p); float d = to.Length();
            if (d > range + e.Radius) continue;
            float dot = d > 0.01f ? Vector3.Dot(to / d, dir) : 1;
            if (dot < -0.1f) continue;
            float score = dot * 2 - d * 0.6f;
            if (score > bs) { bs = score; best = e; }
        }
        return best;
    }

    public void OnHeroAttack(Player hero)
    {
        foreach (var e in Enemies) e.SeeHeroAttack(hero);
        Master?.SeeHeroAttack(hero);
    }

    /// <summary>Renders one frame of every menu screen to PNG files (for checking the UI without playing).</summary>
    void RenderMenus(string dir)
    {
        Directory.CreateDirectory(dir);
        void Shot(string name)
        {
            BeginDrawing();
            float t = 3.0f;
            switch (Screen)
            {
                case Screen.Title: DrawTitle(t); break;
                case Screen.Story: DrawStory(t); break;
                case Screen.Select: DrawSelect(t); break;
                case Screen.Controls: DrawTitle(t, false); DrawControls(); break;
            }
            Rlgl.DrawRenderBatchActive();
            var img = LoadImageFromScreen(); ExportImage(img, Path.Combine(dir, name)); UnloadImage(img);
            EndDrawing();
        }
        Screen = Screen.Title; Shot("m00_title.png");
        Screen = Screen.Controls; Shot("m01_controls.png");
        Screen = Screen.Story;
        for (int i = 0; i < Story.Slides.Count; i++) { StoryIndex = i; storyType = 999; Shot($"m1{i}_story.png"); }
        Screen = Screen.Select;
        for (int i = 0; i < Arenas.All.Length; i++) { ArenaIndex = i; Shot($"m2{i}_select.png"); }
    }

    // ---------------------------------------------------------------- save
    // (a game from a folder keeps its records in a file of its own, named after its folder)
    string SavePath => Path.Combine(GamePaths.Root, GameDef.Active ? "save_" + new string(Path.GetFileName(GameDef.Dir).Where(char.IsLetterOrDigit).ToArray()) + ".txt" : "lastbell_save.txt");
    void LoadSave()
    {
        try
        {
            if (!File.Exists(SavePath)) return;
            foreach (var line in File.ReadAllLines(SavePath))
            {
                var parts = line.Split('=');
                if (parts.Length == 2 && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) Best[parts[0]] = v;
            }
        }
        catch { }
    }
    void SaveBest()
    {
        try { File.WriteAllLines(SavePath, Best.Select(kv => kv.Key + "=" + kv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))); }
        catch { }
    }
}
