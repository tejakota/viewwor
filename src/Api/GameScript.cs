using System.Reflection;

namespace Viewwor;

/// <summary>
/// A game's own code. Put a class that derives from this in the game's folder (code/*.cs with a project file:
/// `viewwor new mygame --code` writes one), build it (`./run game mygame` does), and the engine calls it:
///
///     public class MyGame : GameScript
///     {
///         public override void Load()                    // once, after game.json: rules, kinds of enemy, arenas
///         {
///             Rules.Win = WinBy.Script;
///             var ninja = EnemyDef.Register("Ninja", basedOn: "Runner");
///             ninja.HP = 90; ninja.Speed = 5;
///         }
///         public override void Tick(Game g, float dt)    // every step of a fight
///         {
///             if (g.FightTime > 60) g.Win("SURVIVED", "one minute on your feet");
///         }
///     }
///
/// Everything public in the engine can be used from here: <see cref="Game"/> (the fight: Hero, Enemies, Arena,
/// SpawnEnemy, Win, Lose, Banner), <see cref="Rules"/>, <see cref="EnemyDef"/>, <see cref="AttackDef"/>,
/// <see cref="Arenas"/> and <see cref="Arena"/> (build one in code), <see cref="Fx"/>, <see cref="Sfx"/>,
/// <see cref="Gfx"/> (draw). docs/CODE.md is the guide.
/// </summary>
public abstract class GameScript
{
    /// <summary>The game's folder.</summary>
    public string Dir => GameDef.Dir;

    /// <summary>Once, after game.json has been read and before the window opens: change rules, register kinds of
    /// enemy, add or replace arenas. No drawing here.</summary>
    public virtual void Load() { }
    /// <summary>A fight has been set up: the arena is built, the hero and the first enemies are in.</summary>
    public virtual void FightStart(Game g) { }
    /// <summary>Every step of a fight still being fought (dt: game seconds, already slowed in slow motion).</summary>
    public virtual void Tick(Game g, float dt) { }
    /// <summary>A blow has been counted. result: Miss, Blocked, Hit, Down, KO ...</summary>
    public virtual void Hit(Game g, Fighter attacker, Fighter target, AttackDef move, HitResult result) { }
    /// <summary>An enemy has been knocked out.</summary>
    public virtual void KO(Game g, Enemy e) { }
    /// <summary>The hero has picked something up.</summary>
    public virtual void Pickup(Game g, Pickup p) { }
    /// <summary>The hero is standing in the arena's goal (every step he is; only once it is open).</summary>
    public virtual void Goal(Game g) { }
    /// <summary>The hero has walked into a trigger.</summary>
    public virtual void Trigger(Game g, Trigger t) { }
    /// <summary>A guard is sure he has seen the hero (before the rules' own consequence: call g.Win/g.Lose to take over).</summary>
    public virtual void Caught(Game g, Enemy guard) { }
    /// <summary>The fight is over and the results screen is up.</summary>
    public virtual void FightEnd(Game g, bool won) { }
    /// <summary>Inside the 3D scene, after the arena and the fighters: draw with <see cref="Gfx"/>.</summary>
    public virtual void DrawWorld(Game g, float time) { }
    /// <summary>Over the HUD, in screen pixels: draw with raylib's 2D calls (Raylib.DrawText ...).</summary>
    public virtual void DrawHud(Game g, float time) { }
}

/// <summary>The game's code, found and loaded: every <see cref="GameScript"/> in the game folder's code/bin/*.dll
/// (or the file game.json's "code" names).</summary>
public static class Scripts
{
    public static readonly List<GameScript> All = new();
    /// <summary>What was loaded and what went wrong, for the console and for `viewwor check`.</summary>
    public static readonly List<string> Notes = new();
    public static bool Disabled;

    public static void Each(Action<GameScript> call)
    {
        for (int i = 0; i < All.Count; i++)
        {
            try { call(All[i]); }
            catch (Exception e) { Console.Error.WriteLine($"game code: {All[i].GetType().Name}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); Errors++; }
        }
    }
    public static int Errors;

    /// <summary>The compiled code of the game in <paramref name="dir"/>: the file "code" names, or what is in code/bin.</summary>
    public static List<string> Find(string dir, string named)
    {
        var found = new List<string>();
        if (named != null) { string f = Path.Combine(dir, named); if (File.Exists(f)) found.Add(f); return found; }
        string bin = Path.Combine(dir, "code", "bin");
        if (Directory.Exists(bin))
            foreach (var f in Directory.GetFiles(bin, "*.dll").OrderBy(x => x, StringComparer.Ordinal))
            {
                string n = Path.GetFileNameWithoutExtension(f);
                if (n is "Viewwor" or "Raylib-cs") continue;
                found.Add(f);
            }
        return found;
    }

    /// <summary>The project file of a game's code (code/*.csproj), or null.</summary>
    public static string Project(string dir)
    {
        string c = Path.Combine(dir, "code");
        return Directory.Exists(c) ? Directory.GetFiles(c, "*.csproj").FirstOrDefault() : null;
    }

    public static void LoadFrom(string dir, string named)
    {
        if (Disabled) { if (Project(dir) != null || named != null) Notes.Add("code: not loaded (--no-code)"); return; }
        var files = Find(dir, named);
        if (files.Count == 0)
        {
            if (named != null) Notes.Add($"code: {named} not found");
            else if (Project(dir) is { } proj) Notes.Add($"code: {Path.GetFileName(proj)} has not been built - run `./run game <folder>` (it builds it) or `viewwor build <folder>`");
            return;
        }
        foreach (var f in files)
        {
            try
            {
                var asm = Assembly.LoadFrom(f);
                int n = 0;
                foreach (var t in asm.GetTypes())
                    if (typeof(GameScript).IsAssignableFrom(t) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null) { All.Add((GameScript)Activator.CreateInstance(t)); n++; }
                Notes.Add(n > 0 ? $"code: {Path.GetFileName(f)}: {n} script{(n == 1 ? "" : "s")} ({string.Join(", ", All.TakeLast(n).Select(x => x.GetType().Name))})" : $"code: {Path.GetFileName(f)} has no class deriving from GameScript");
            }
            catch (ReflectionTypeLoadException e) { Notes.Add($"code: {Path.GetFileName(f)} was built against another version of the engine - build it again ({e.LoaderExceptions.FirstOrDefault()?.Message})"); Errors++; }
            catch (Exception e) { Notes.Add($"code: {Path.GetFileName(f)} not loaded: {e.Message}"); Errors++; }
        }
        Each(s => s.Load());
    }
}
