using System.Numerics;
using Raylib_cs;
using Viewwor;

/// <summary>
/// HOLD OUT: five waves, each bigger than the last; a breath and a little health between them; a kind of enemy
/// with a mind written here. Everything this game is beyond its game.json is in this file.
/// </summary>
public class Holdout : GameScript
{
    const int Waves = 5;
    int wave, score; float rest; bool waiting;

    public override void Load()
    {
        // a kind of enemy of this game's own, with its own mind (below): he keeps his distance until the hero is
        // busy with someone else, then runs in from behind
        var jackal = EnemyDef.Register("Jackal", basedOn: "Runner");
        jackal.Title = "Jackal"; jackal.HP = 40; jackal.Speed = 4.8f;
        jackal.Taunts = new[] { "Behind you!", "Too slow!" };
        jackal.Dress = look => { look.Shirt = look.Sleeve = new Color(40, 40, 46, 255); look.Bandana = true; look.Accent = new Color(220, 180, 40, 255); };
        jackal.Brain = Jackal;
    }

    static readonly Dictionary<Enemy, float> skulked = new();     // how long each Jackal has been circling

    /// <summary>The Jackal's mind. True: this step is decided here; false: the engine's own fighting AI takes it.</summary>
    static bool Jackal(Enemy e, float dt)
    {
        var g = Game.I; var hero = g.Hero;
        if (!hero.Alive) return false;
        var away = e.Pos - hero.Pos; away.Y = 0; float dist = away.Length();
        bool heroBusy = hero.State is FState.Attack or FState.Hitstun or FState.Stagger;
        bool behind = dist > 0.01f && Vector3.Dot(hero.Fwd, away / dist) < -0.2f;
        if (heroBusy || behind && dist < 4.5f) return false;        // his chance: fight as a Runner does
        if (g.GangActive <= 1) return false;                        // nobody left to hide behind: he has to come in
        // he does not skulk for ever: after three seconds of it his nerve holds for six, and he comes in
        skulked.TryGetValue(e, out float t);
        t += dt; if (t > 3) t = -6;
        skulked[e] = t;
        if (t < 0) return false;
        // otherwise: hold a ring six metres out, circling to get behind him
        var radial = dist > 0.01f ? away / dist : Vector3.UnitX;
        var tangent = new Vector3(radial.Z, 0, -radial.X) * e.StrafeDir;
        var want = radial * Math.Clamp(6f - dist, -1, 1) + tangent * 0.8f;
        e.MoveVel = Vector3.Normalize(want) * e.Def.Speed * 0.6f;
        e.Facing = MathF.Atan2(-radial.X, -radial.Z);
        e.State = FState.Move;
        return true;
    }

    public override void FightStart(Game g)
    {
        wave = 0; score = 0; waiting = true; rest = 3.2f;       // (the engine's opening shot takes 2.6 s)
        skulked.Clear();
    }

    public override void Tick(Game g, float dt)
    {
        if (waiting)
        {
            rest -= dt;
            if (rest > 0) return;
            waiting = false; wave++;
            g.Banner($"WAVE {wave}", wave == Waves ? "the last of them" : $"{Waves - wave} more after this", new Color(255, 210, 80, 255), 1.8f);
            for (int i = 0; i < 1 + wave; i++) g.QueueEnemies(EnemyDef.Get(i % 3 == 2 ? "Jackal" : i % 2 == 0 ? "Thug" : "Runner"));
            if (wave >= 3) g.QueueEnemies(EnemyDef.Get("Brawler"));
            return;
        }
        if (g.GangRemaining > 0) return;
        if (wave >= Waves) { g.Win("HELD", $"{score} points"); return; }
        waiting = true; rest = 2.5f;
        g.Hero.HP = MathF.Min(g.Hero.MaxHP, g.Hero.HP + 15);     // a breath between waves
    }

    public override void KO(Game g, Enemy e) => score += e.Def.Id == "Brawler" ? 300 : e.Def.Id == "Jackal" ? 150 : 100;

    public override void Hit(Game g, Fighter attacker, Fighter target, AttackDef move, HitResult result)
    {
        if (attacker == g.Hero && result is HitResult.Hit or HitResult.Down or HitResult.KO) score += 5 * Math.Max(1, g.Hero.Combo);
    }

    public override void DrawHud(Game g, float time)
    {
        int w = Raylib.GetScreenWidth();
        Raylib.DrawText($"WAVE {Math.Max(1, wave)} / {Waves}", w / 2 - 70, 16, 26, Color.White);
        Raylib.DrawText($"{score}", w / 2 - Raylib.MeasureText($"{score}", 40) / 2, 46, 40, new Color(255, 215, 90, 255));
    }
}
