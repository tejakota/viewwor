using System.Numerics;

namespace Viewwor.Trail;

/// <summary>
/// Every adult: watchmen and guards, the Grey Men, scientists, informants at windows, villagers and workers going
/// about their lives, and the father.
///
/// Hostile adults see in a cone (blocked by walls), see through crouching in their lantern's light, hear running and
/// hard landings, fill a detection meter, then chase and catch. They cannot climb ladders or ledges, cross gaps or
/// enter crawlspaces: those are her escapes.
/// </summary>
public sealed class TrailNpc
{
    public static string ModelOf(string kind) => kind switch
    {
        "guard" or "watchman" => "watchman", "assassin" => "assassin", "scientist" => "scientist", "father" => "father",
        "villager_a" => "villager_a", "villager_b" or "informant" => "villager_b", "worker" => "worker", _ => "villager_a"
    };
    public const float WalkNominal = 1.0f, RunNominal = 2.8f, H = 1.8f;

    TrailChapter level; TrailWorld world; TrailGirl girl;
    public J Cfg; public string Id = "", Kind = "guard"; public int Lane; public bool Hostile = true, Removed;
    public Vector3 Pos; float dz;
    public string State = "patrol";   // patrol | pause | notice | chase | search | return | alarm | catch | idle | walk | chained | follow | window | done
    public float Facing = 1, Yaw, Speed, Meter, TState;
    float[] route = Array.Empty<float>(); int routeI;
    Vector2 lastSeen; float lostT, targetX;
    float rangeM = 7, fov = 100f * MathF.PI / 180f, noticeMin = 0.35f, noticeMax = 1.2f, chaseSpeed = 2.35f, walkSpeed = 1, catchDist = 0.7f, giveUp = 6, hear = 1;
    public float LanternR, Scale = 1;
    public string Anim = "idle"; public float AnimScale = 1;
    readonly Queue<Vector3> history = new();     // father: where she has been
    float tt, cooldown; int watchLane; float vrange, pause; bool hasTurn; float turn;
    public string Model;

    public void Setup(TrailChapter lv, J c)
    {
        level = lv; world = lv.World; girl = lv.Girl; Cfg = c;
        Kind = c.S("kind", "guard"); Lane = c.I("lane"); Id = c.S("id");
        Hostile = Kind is "guard" or "watchman" or "assassin" or "scientist" or "informant" && !c.B("crowd");
        dz = c.F("dz"); Pos = new Vector3(c.F("x"), c.F("y"), lv.Lz(Lane) + dz);
        Facing = c.F("facing", 1); route = c.FA("route");
        switch (Kind)
        {
            case "assassin": rangeM = 9; fov = 110f * MathF.PI / 180f; noticeMin = 0.25f; noticeMax = 0.9f; chaseSpeed = 2.55f; walkSpeed = 1.15f; catchDist = 0.8f; giveUp = 8; hear = 1.35f; break;
            case "scientist": rangeM = 6; noticeMin = 0.5f; noticeMax = 1.4f; walkSpeed = 0.85f; hear = 0.85f; break;
            case "informant": rangeM = 6; noticeMin = 0.8f; noticeMax = 0.8f; break;
        }
        rangeM = c.F("range", rangeM); noticeMin = c.F("notice", noticeMin); chaseSpeed = c.F("chase_speed", chaseSpeed); walkSpeed = c.F("speed", walkSpeed);
        // "lantern": a radius, or false for none
        bool lanternOff = c.Has("lantern") && c.El.GetProperty("lantern").ValueKind == System.Text.Json.JsonValueKind.False;
        bool lanternNum = c.Has("lantern") && c.El.GetProperty("lantern").ValueKind == System.Text.Json.JsonValueKind.Number;
        LanternR = lanternNum ? c.F("lantern") : Kind is "guard" or "watchman" && !lanternOff ? 2.2f : 0;
        State = c.S("state", Hostile ? "patrol" : c.S("mode", "idle"));
        if (!Hostile && Kind != "father") LanternR = lanternNum ? c.F("lantern") : 0;
        if (Kind == "informant") State = "window";
        if (Kind == "father") State = c.S("mode", "chained");
        Scale = c.F("scale", 1); Model = c.S("model", ModelOf(Kind));
        watchLane = c.I("watch_lane", Lane); vrange = c.F("vrange", 1.8f); pause = c.F("pause", Hostile ? 2 : 3);
        hasTurn = c.Has("turn"); turn = c.F("turn");
        Play(State == "chained" ? "chained" : State == "window" ? "search" : "idle");
        Yaw = Facing > 0 ? MathF.PI * 0.5f : -MathF.PI * 0.5f;
    }

    void Play(string n, float scale = 1) { Anim = n; AnimScale = scale; }

    Vector2 Eye => new(Pos.X, Pos.Y + 1.65f);

    float SeesGirl()
    {
        if (girl.State is "dead" or "door") return 0;
        if (girl.Lane != watchLane) return 0;
        var g = new Vector2(girl.Pos.X, girl.Pos.Y + (girl.CrouchAmt > 0.5f ? 0.45f : 0.95f));
        var e = Eye; var d = g - e; float dist = d.Length();
        bool lit = LanternR > 0 && MathF.Abs(girl.Pos.X - Pos.X) < LanternR && MathF.Abs(girl.Pos.Y - Pos.Y) < 1.2f && watchLane == Lane && (girl.Pos.X - Pos.X) * Facing > -0.3f;
        // in cover, crouched, she is not seen - unless they are already on her
        if (girl.Hidden && State != "chase") return 0;
        if (dist > rangeM && !lit) return 0;
        if (Kind != "informant" && MathF.Abs(girl.Pos.Y - Pos.Y) > vrange) return 0;
        float ang = MathF.Atan2(MathF.Abs(d.Y), d.X * Facing);
        if (d.X * Facing < 0 && !lit) return 0;
        if (ang > fov * 0.5f && !lit) return 0;
        if (watchLane == Lane && !world.LineOfSight(e, g, Lane)) return 0;
        if (Kind == "informant") return 1;
        return Math.Clamp(1 - dist / MathF.Max(rangeM, 0.1f), 0, 1) * 0.7f + (lit ? 0.3f : 0);
    }

    bool HearsGirl()
    {
        if (girl.Lane != Lane || girl.Noise <= 0) return false;
        return new Vector2(girl.Pos.X - Pos.X, girl.Pos.Y - Pos.Y).Length() < girl.Noise * hear;
    }

    /// <summary>Step toward x; false when the way is blocked (wall, ledge, gap, low ceiling, a drop over 1 m).</summary>
    bool StepToward(float x, float v, float dt)
    {
        float dir = MathF.Sign(x - Pos.X);
        if (MathF.Abs(x - Pos.X) < 0.05f) { Speed = 0; return true; }
        Turn(dir);
        float nx = Pos.X + dir * v * dt;
        if (world.Blocker(nx, Pos.Y, H, Lane, 0.22f) != null) { Speed = 0; return false; }
        float g = world.Ground(nx, Pos.Y, Lane, 0.12f, 0.36f);
        if (float.IsNegativeInfinity(g) || g < Pos.Y - 1) { Speed = 0; return false; }
        Pos.X = nx; Pos.Y = g; Speed = v;
        return true;
    }

    void Turn(float dir) { if (dir != 0) Facing = dir; }

    public void Update(float dt)
    {
        TState += dt;
        switch (State)
        {
            case "idle": Play(Cfg.S("anim", "idle")); break;
            case "walk": AmbientWalk(dt); break;
            case "chained": Play("chained"); break;
            case "follow": Follow(dt); break;
            case "window": Window(dt); break;
            case "catch": case "done": break;
            default: HostileStep(dt); break;
        }
        Pos.Z = level.Lz(Lane) + dz;
        float want = Facing > 0 ? MathF.PI * 0.5f : -MathF.PI * 0.5f;
        if (State == "window") want = Facing * 0.75f;
        float d = (want - Yaw) % MathF.Tau; d = (2 * d) % MathF.Tau - d;
        Yaw += d * Math.Clamp(dt * 5, 0, 1);
    }

    void AmbientWalk(float dt)
    {   // villagers: back and forth between route points, pausing
        if (route.Length < 2) { Play("idle"); return; }
        float x = route[routeI];
        if (MathF.Abs(x - Pos.X) < 0.1f)
        {
            if (TState > pause) { routeI = (routeI + 1) % route.Length; TState = 0; }
            Play(Cfg.S("pause_anim", "idle"));
            return;
        }
        TState = 0;
        float dir = MathF.Sign(x - Pos.X); Turn(dir);
        Pos.X += dir * walkSpeed * 0.85f * dt;
        Play("stalk", walkSpeed * 0.85f / WalkNominal);
    }

    void Follow(float dt)
    {
        history.Enqueue(new Vector3(girl.Pos.X, girl.Pos.Y, girl.Lane));
        if (history.Count < 70) { Play("idle"); return; }
        var p = history.Dequeue();
        float dx = p.X - Pos.X, v = MathF.Abs(dx) / dt;
        if (MathF.Abs(dx) > 0.002f) Turn(MathF.Sign(dx));
        Pos.X = p.X; Pos.Y = p.Y; Lane = (int)p.Z;
        if (v > 1.6f) Play("run", v / RunNominal);
        else if (v > 0.05f) Play("stalk", Math.Clamp(v / WalkNominal, 0.4f, 1.6f) * 1.15f);
        else Play("idle");
    }

    void Window(float dt)
    {
        if (hasTurn)
        {
            tt += dt;
            if (tt > turn) { tt = 0; Facing = -Facing; Meter = MathF.Max(0, Meter - 0.3f); }
        }
        if (cooldown > 0) { cooldown -= dt; Play("search", 0.6f); return; }
        float s = SeesGirl();
        if (s > 0) Meter += dt / noticeMin; else Meter = MathF.Max(0, Meter - dt * 0.6f);
        if (Meter >= 1)
        {
            Meter = 0; TState = 0;
            level.OnAlarm(girl.Pos.X, girl.Lane);
            level.Sfx("alarm_shout", Pos);
            cooldown = 4;
        }
        Play("search", 0.6f);
    }

    void HostileStep(float dt)
    {
        float s = SeesGirl();
        if (State is "patrol" or "pause" or "return" or "search" or "notice")
        {
            if (s > 0)
            {
                float fill = 1f / (noticeMax + (noticeMin - noticeMax) * s);
                Meter = MathF.Min(1, Meter + dt * fill);
                Turn(MathF.Sign(girl.Pos.X - Pos.X));
                if (State != "notice") { State = "notice"; TState = 0; level.Sfx("notice", Pos); }
            }
            else
            {
                Meter = MathF.Max(0, Meter - dt * 0.5f);
                if (State == "notice" && Meter <= 0) { State = "search"; TState = 0; targetX = Pos.X; }
            }
            if (Meter >= 1)
            {
                lastSeen = new Vector2(girl.Pos.X, girl.Pos.Y);
                if (Kind == "scientist") { State = "alarm"; TState = 0; level.OnAlarm(girl.Pos.X, girl.Lane); level.Sfx("alarm_shout", Pos); }
                else { State = "chase"; TState = 0; lostT = 0; level.Sfx("alert", Pos); }
            }
            else if (HearsGirl() && State != "notice")
            {
                State = "search"; TState = 0; targetX = girl.Pos.X;
                Turn(MathF.Sign(girl.Pos.X - Pos.X));
            }
        }
        switch (State)
        {
            case "patrol": Patrol(dt); break;
            case "pause":
                Play("search", 0.8f);
                if (TState > pause) { State = "patrol"; TState = 0; }
                break;
            case "notice": Speed = 0; Play("idle"); break;
            case "chase": Chase(dt, s); break;
            case "search": Search(dt); break;
            case "return": Return(dt); break;
            case "alarm":
                Play("search");
                if (TState > 3) { State = "patrol"; Meter = 0; TState = 0; }
                break;
        }
    }

    void Patrol(float dt)
    {
        if (route.Length == 0) { Play("idle"); return; }
        float x = route[routeI];
        if (!StepToward(x, walkSpeed, dt) || MathF.Abs(x - Pos.X) < 0.06f)
        {
            routeI = (routeI + 1) % route.Length;
            State = "pause"; TState = 0; Speed = 0;
            Play("search", 0.8f); return;
        }
        Play("stalk", walkSpeed / WalkNominal);
    }

    void Chase(float dt, float s)
    {
        if (s > 0 || (girl.Lane == Lane && MathF.Abs(girl.Pos.X - Pos.X) < 2.5f && MathF.Abs(girl.Pos.Y - Pos.Y) < 1)) { lastSeen = new Vector2(girl.Pos.X, girl.Pos.Y); lostT = 0; }
        else lostT += dt;
        bool moved = StepToward(lastSeen.X, chaseSpeed, dt);
        if (moved && Speed > 0) Play("run", chaseSpeed / RunNominal); else Play("search");
        if (girl.State != "dead" && girl.Lane == Lane && MathF.Abs(girl.Pos.X - Pos.X) < catchDist
            && girl.Pos.Y - Pos.Y < 1 && girl.Pos.Y - Pos.Y > -0.6f && girl.State != "ladder")
        {
            State = "catch"; Turn(MathF.Sign(girl.Pos.X - Pos.X)); Play("catch"); Speed = 0;
            girl.Kill("caught"); level.Sfx("catch", Pos);
            return;
        }
        if (lostT > giveUp) { State = "search"; TState = 0; targetX = lastSeen.X; }
    }

    void Search(float dt)
    {
        if (MathF.Abs(targetX - Pos.X) > 0.1f && TState < 6)
        {
            if (StepToward(targetX, walkSpeed, dt)) { Play("stalk", walkSpeed / WalkNominal); return; }
        }
        Play("search");
        if (TState > (Kind == "assassin" ? 8 : 5)) { State = "return"; TState = 0; Meter = 0; }
    }

    void Return(float dt)
    {
        if (route.Length == 0) { State = "patrol"; return; }
        float x = route[routeI];
        if (!StepToward(x, walkSpeed, dt) || MathF.Abs(x - Pos.X) < 0.06f) { State = "patrol"; return; }
        Play("stalk", walkSpeed / WalkNominal);
    }

    /// <summary>Sent by the level: an alarm somewhere, or a scripted hunt.</summary>
    public void Hunt(float x)
    {
        if (!Hostile || Kind is "scientist" or "informant") return;
        lastSeen = new Vector2(x, Pos.Y); lostT = 0;
        if (State is "patrol" or "pause" or "return" or "search" or "notice" or "idle") { State = "chase"; TState = 0; Meter = 1; }
    }
}
