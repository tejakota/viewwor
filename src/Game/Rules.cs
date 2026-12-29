namespace Viewwor;

/// <summary>How a game is won.</summary>
public enum WinBy
{
    /// <summary>Beat the gang, then the boss who steps in (the built-in game).</summary>
    Boss,
    /// <summary>Beat everyone in the roster; there is no boss.</summary>
    Gang,
    /// <summary>Still be standing when the clock runs out; the roster comes round again for as long as it takes.</summary>
    Survive,
    /// <summary>Pick up everything the arena has laid out ("pickups").</summary>
    Collect,
    /// <summary>Get to the arena's goal ("goal") - after picking everything up, if there is anything to pick up.</summary>
    Reach,
    /// <summary>Only the game's code decides (Game.Win / Game.Lose).</summary>
    Script,
}

/// <summary>What happens when the clock runs out.</summary>
public enum TimeUp { Master, Defeat, Victory }

/// <summary>
/// The rules of a game: what wins it, what the clock does, how hard the gang hits. The defaults are the built-in
/// game's; game.json's "rules" and a game's code change them. Values given per difficulty are in the order
/// easy, normal, hard.
/// </summary>
public static class Rules
{
    public static WinBy Win = WinBy.Boss;
    /// <summary>Whether the boss stands watching and steps in when the gang is down.</summary>
    public static bool Boss = true;
    /// <summary>Seconds on the clock; 0 = no clock.</summary>
    public static float[] Clock = { 240, 180, 140 };
    public static TimeUp OnTimeUp = TimeUp.Master;
    /// <summary>Scales the gang's blows on the hero / the hero's on the gang / the gang's health.</summary>
    public static float[] EnemyDamage = { 0.3f, 0.34f, 0.4f }, HeroDamage = { 1.9f, 1.72f, 1.6f }, EnemyHP = { 0.8f, 0.88f, 0.95f };
    /// <summary>How many may come at the hero at once / how many are in the arena at once.</summary>
    public static int[] Attackers = { 2, 3, 3 }, Active = { 3, 4, 5 };
    /// <summary>How readily they attack (1 = as the kind's own waits between blows).</summary>
    public static float[] Aggression = { 1.05f, 1.15f, 1.35f };
    /// <summary>Who comes when the boss calls for help at half health (empty: nobody).</summary>
    public static EnemyDef[] Reinforcements = EnemyDef.Of(EKind.Thug, EKind.Runner);
    /// <summary>The roster starts again when its last man has come in.</summary>
    public static bool Endless;
    /// <summary>What happens when a guard is sure he has seen the hero.</summary>
    public static Caught OnCaught = Caught.Lose;
    /// <summary>Whether the hero can strike at all (a game of running, hiding or collecting can switch blows off).</summary>
    public static bool HeroAttacks = true;
    /// <summary>The words on the screens and banners a game can replace, by key (game.json "texts"; `viewwor list texts`).</summary>
    public static readonly Dictionary<string, string> Texts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The engine's own words, by key - what a game sees when it sets none of its own.</summary>
    public static readonly (string key, string text)[] DefaultTexts =
    {
        ("fight.title", "FIGHT!"),
        ("fight.sub.boss", "Take down the gang before {master} arrives"),
        ("fight.sub.gang", "Take down every one of them"),
        ("fight.sub.survive", "Stay on your feet until the clock runs out"),
        ("fight.sub.collect", "Pick up everything before they stop you"),
        ("fight.sub.reach", "Get to the way out"),
        ("fight.sub.script", ""),
        ("boss.intro", "Get him, boys!"),
        ("boss.stepsin", "Fine. I'll do it myself."),
        ("boss.stepsin.title", "{boss} STEPS IN"),
        ("boss.stepsin.sub", "Take him down and it's over"),
        ("boss.watching", "{boss} IS WATCHING"),
        ("boss.down", "The Master... will hear about this..."),
        ("clock.label", "BEFORE {MASTER} ARRIVES"),
        ("clock.label.survive", "HOLD OUT"),
        ("clock.label.plain", "TIME LEFT"),
        ("clock.30", "30 SECONDS"),
        ("clock.30.sub", "The Master is on his way"),
        ("timeup.title", "TIME'S UP"),
        ("timeup.sub", "THE MASTER HAS ARRIVED"),
        ("gang.label", "GANG LEFT"),
        ("collect.label", "COLLECTED"),
        ("goal.open", "THE WAY OUT IS OPEN"),
        ("victory.title", "GANG DOWN"),
        ("victory.sub", "Vicky is finished"),
        ("victory.text", "Kabir is safe. Vicky's boys scatter into the night."),
        ("defeat.title", "KNOCKED OUT"),
        ("defeat.text", "The gang left him in the dust. The clock kept running."),
        ("defeat.master.title", "THE MASTER ARRIVED"),
        ("defeat.master.text", "Arjun never made it home."),
        ("defeat.clock.title", "OUT OF TIME"),
        ("defeat.clock.text", "The clock ran out."),
        ("defeat.caught.title", "CAUGHT"),
        ("defeat.caught.text", "They saw you."),
        ("guard.seen", "SEEN!"),
        ("guard.alarm", "THEY KNOW YOU ARE HERE"),
        ("hidden.label", "HIDDEN"),
        ("guards.label", "GUARDS LEFT"),
        ("hint.noattack", "WASD move   SHIFT run (a runner is seen sooner, and cannot hide)   stay out of the lines on the floor"),
        ("fight.sub.stealth", "Do not be seen"),
    };

    /// <summary>The text for a key: the game's, or the engine's; {boss}, {master}, {hero} stand for the cast's names.</summary>
    public static string T(string key)
    {
        if (!Texts.TryGetValue(key, out var s)) { s = ""; foreach (var (k, t) in DefaultTexts) if (k == key) { s = t; break; } }
        if (s.Contains('{'))
            s = s.Replace("{boss}", GameDef.NameOf("boss", "VICKY")).Replace("{master}", GameDef.NameOf("master", "the Master")).Replace("{MASTER}", GameDef.NameOf("master", "THE MASTER").ToUpperInvariant()).Replace("{hero}", GameDef.NameOf("hero", "Arjun"));
        return s;
    }

    // ---- the rules as the game set them, kept so that one arena's changes do not carry into the next
    static readonly System.Reflection.FieldInfo[] fields = typeof(Rules).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).Where(f => !f.IsInitOnly && !f.IsLiteral).ToArray();
    static object[] kept;
    static object Copy(object v) => v is Array a ? a.Clone() : v;
    /// <summary>Remembers the rules as they stand now as the game's own (called once the game is loaded).</summary>
    public static void Keep() => kept = fields.Select(f => Copy(f.GetValue(null))).ToArray();
    /// <summary>Puts the rules back to the game's own (before an arena applies its changes).</summary>
    public static void Restore() { if (kept == null) { Keep(); return; } for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, Copy(kept[i])); }

    public static T At<T>(T[] perDifficulty, Diff d) => perDifficulty[Math.Min((int)d, perDifficulty.Length - 1)];
}
