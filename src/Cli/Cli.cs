using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Viewwor;

/// <summary>
/// The command line: everything about a game that can be done without playing it. None of it opens a window or
/// needs a graphics card, so it runs on a server, in CI and over ssh.
///
///     viewwor new &lt;folder&gt; [--template brawl|duel|trail|holdout] [--title "..."] [--code]
///     viewwor check &lt;folder&gt; [--strict] [--json]
///     viewwor inspect &lt;model.glb&gt; [--json]
///     viewwor list [moves|enemies|props|items|surfaces|walls|lights|poses|looks|texts|rules|arenas] [--json]
///     viewwor schema [file]
///     viewwor build &lt;folder&gt;
///     viewwor doctor [--json]
///
/// Exit codes: 0 fine, 1 the thing looked at has errors, 2 the command was not understood.
/// </summary>
public static class Cli
{
    public const string Version = "0.2.0";
    static readonly string[] verbs = { "new", "check", "inspect", "list", "schema", "build", "doctor", "version", "help", "--help", "-h", "--version" };
    static readonly JsonSerializerOptions jsonOut = new() { WriteIndented = true };

    /// <summary>Runs a command if the arguments are one; null when they are the engine's own (play, --game, --autotest ...).</summary>
    public static int? TryRun(string[] args)
    {
        if (args.Length == 0 || Array.IndexOf(verbs, args[0]) < 0) return null;
        var rest = args.Skip(1).ToArray();
        bool json = rest.Contains("--json");
        string[] pos = Positional(rest, "--template", "--title");
        try
        {
            switch (args[0])
            {
                case "help": case "--help": case "-h": Console.Write(Help); return 0;
                case "version": case "--version": Console.WriteLine($"viewwor {Version}"); return 0;
                case "new": return New(pos, Opt(rest, "--template") ?? "brawl", Opt(rest, "--title"), rest.Contains("--code"));
                case "check": return Check(pos, rest.Contains("--strict"), json);
                case "inspect": return Inspect(pos, json);
                case "list": return List(pos, json);
                case "schema": return Schema(pos);
                case "build": return Build(pos);
                case "doctor": return Doctor(json);
            }
        }
        catch (UsageException e) { Console.Error.WriteLine("viewwor: " + e.Message); return 2; }
        return 2;
    }
    sealed class UsageException : Exception { public UsageException(string m) : base(m) { } }
    static string Opt(string[] a, string name) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
    static string[] Positional(string[] a, params string[] withValue)
    {
        var list = new List<string>();
        for (int i = 0; i < a.Length; i++) { if (withValue.Contains(a[i])) { i++; continue; } if (!a[i].StartsWith("--")) list.Add(a[i]); }
        return list.ToArray();
    }

    public const string Help = @"viewwor - a game engine driven from code and the command line

  A game is a folder: a game.json, the models it names and, if it wants, C# code.

  viewwor new <folder> [--template T] [--title ""NAME""] [--code]
        a new game to start from. Templates:
          brawl    one against a gang, a boss at the end (the default)
          duel     chapters: follow the clues on foot, then fight one man
          trail    stealth: guards on their rounds, hiding places, evidence, a way out - no blows
          holdout  a game with rules written in C# (implies --code)
        --code adds a C# project (code/) with a GameScript to fill in.
  viewwor check <folder> [--strict] [--json]
        reads the game as the engine would and says what is wrong: keys it does not know, files that are
        missing, characters it cannot rig, things placed outside the arena or inside a crate, rules that cannot
        be won. --strict makes warnings count as failures. Exit code 1 when the game has errors.
  viewwor inspect <model.glb> [--json]
        what is in a model: triangles, materials, and - for a character - which of its joints the engine ties
        to which of its bones, and what it will complain about.
  viewwor list [what] [--json]
        the words a game.json can use: moves, enemies, props, items, surfaces, walls, lights, poses, looks,
        texts, rules, arenas.
  viewwor schema [file]
        a JSON Schema of game.json, for completion and checking in an editor (printed, or written to file).
  viewwor build <folder>
        compiles a game's C# code (code/*.csproj) against this engine. Needs the .NET 8 SDK.
  viewwor doctor [--json]
        whether this machine can build and run the engine.
  viewwor version

  Playing is the engine itself:   viewwor --game <folder>      (./run game <folder> builds first)
  docs/CLI.md, docs/GAMES.md and docs/CODE.md have the rest.
";

    // ================================================================== new
    static string TemplatesDir => Path.Combine(GamePaths.Root, "games");
    static readonly (string template, string folder)[] templates = { ("brawl", "starter"), ("duel", "duel"), ("trail", "trail"), ("holdout", "holdout") };

    static int New(string[] pos, string template, string title, bool code)
    {
        if (pos.Length < 1) throw new UsageException("which folder?   viewwor new games/mygame [--template brawl|duel|trail|holdout] [--code]");
        var t = templates.FirstOrDefault(x => x.template == template.ToLowerInvariant());
        if (t.folder == null) throw new UsageException($"no template called {template}{GameDef.Nearest(template, templates.Select(x => x.template))} (templates: {string.Join(", ", templates.Select(x => x.template))})");
        string dir = Path.GetFullPath(pos[0]);
        if (File.Exists(Path.Combine(dir, "game.json"))) { Console.Error.WriteLine($"viewwor: {pos[0]} already has a game.json - nothing was changed"); return 1; }
        string src = Path.Combine(TemplatesDir, t.folder);
        if (!File.Exists(Path.Combine(src, "game.json"))) { Console.Error.WriteLine($"viewwor: the template is missing from this copy of the engine ({src})"); return 1; }
        Directory.CreateDirectory(dir);
        string name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        title ??= name.Replace('-', ' ').Replace('_', ' ').ToUpperInvariant();
        string json = File.ReadAllText(Path.Combine(src, "game.json"));
        // the template's title becomes the game's; its sample models are named through "assets/", which the engine
        // finds in its own assets wherever the game's folder is
        json = System.Text.RegularExpressions.Regex.Replace(json, "(\"title\"\\s*:\\s*)\"[^\"]*\"", m => m.Groups[1].Value + JsonSerializer.Serialize(title), System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        json = json.Replace("../../assets/", "assets/");
        File.WriteAllText(Path.Combine(dir, "game.json"), json);
        var made = new List<string> { "game.json" };
        Directory.CreateDirectory(Path.Combine(dir, "models"));
        File.WriteAllText(Path.Combine(dir, "models", "README.txt"), "Put your characters (.glb, rigged humanoids in a T-pose) and props here, and name them in game.json:\n\n    \"hero\": { \"name\": \"MAYA\", \"model\": \"models/maya.glb\" }\n\nCheck one before you use it:   viewwor inspect models/maya.glb\n");
        made.Add("models/README.txt");
        string srcCode = Path.Combine(src, "code");
        if (code || Directory.Exists(srcCode))
        {
            string cdir = Path.Combine(dir, "code"); Directory.CreateDirectory(cdir);
            string cls = new string(name.Where(char.IsLetterOrDigit).ToArray()); if (cls.Length == 0 || char.IsDigit(cls[0])) cls = "Game" + cls;
            cls = char.ToUpperInvariant(cls[0]) + cls[1..];
            File.WriteAllText(Path.Combine(cdir, cls + ".csproj"), CodeProject);
            string scriptSrc = Directory.Exists(srcCode) ? Directory.GetFiles(srcCode, "*.cs").FirstOrDefault() : null;
            File.WriteAllText(Path.Combine(cdir, "Game.cs"), scriptSrc != null ? File.ReadAllText(scriptSrc) : CodeTemplate.Replace("MyGame", cls));
            made.Add($"code/{cls}.csproj"); made.Add("code/Game.cs");
            File.WriteAllText(Path.Combine(dir, ".gitignore"), "code/bin/\ncode/obj/\n"); made.Add(".gitignore");
        }
        Console.WriteLine($"{pos[0]}: a new game from the \"{t.template}\" template");
        foreach (var m in made) Console.WriteLine("  " + m);
        Console.WriteLine($"\n  viewwor check {pos[0]}      what the engine makes of it\n  ./run game {pos[0]}         play it" + (made.Count > 2 && made.Any(x => x.EndsWith(".csproj")) ? " (builds the code first)" : ""));
        return 0;
    }

    public const string CodeProject = @"<Project Sdk=""Microsoft.NET.Sdk"">
  <!-- A game's own code. Built by `./run game <folder>` and `viewwor build <folder>`, which say where the engine is
       (ViewworDir); the result, code/bin/<name>.dll, is what the engine loads. -->
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>disable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <EnableDynamicLoading>true</EnableDynamicLoading>
    <OutputPath>bin/</OutputPath>
    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>
    <GenerateDependencyFile>false</GenerateDependencyFile>
    <DebugType>embedded</DebugType>
    <!-- (a game kept in a git repository of the SHA-256 format, which the SDK's git reader cannot parse) -->
    <EnableSourceControlManagerQueries>false</EnableSourceControlManagerQueries>
    <ViewworDir Condition=""'$(ViewworDir)' == ''"">$(MSBuildProjectDirectory)/../../../bin/Release/net8.0</ViewworDir>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include=""Viewwor""><HintPath>$(ViewworDir)/Viewwor.dll</HintPath><Private>false</Private></Reference>
    <Reference Include=""Raylib-cs""><HintPath>$(ViewworDir)/Raylib-cs.dll</HintPath><Private>false</Private></Reference>
  </ItemGroup>
</Project>
";

    public const string CodeTemplate = @"using System.Numerics;
using Viewwor;

/// <summary>This game's own rules. The engine makes one of these when the game is loaded and calls it as the game
/// goes on; docs/CODE.md lists everything that can be used from here.</summary>
public class MyGame : GameScript
{
    public override void Load()
    {
        // once, before the window opens: rules, kinds of enemy, arenas
        // Rules.Win = WinBy.Script;
        // var heavy = EnemyDef.Register(""Heavy"", basedOn: ""Brawler""); heavy.HP = 220;
    }

    public override void FightStart(Game g)
    {
        // a fight has been set up
    }

    public override void Tick(Game g, float dt)
    {
        // every step of a fight: g.Hero, g.Enemies, g.Arena, g.FightTime, g.SpawnEnemy(...), g.Win(), g.Lose(...)
    }

    public override void KO(Game g, Enemy e)
    {
        // an enemy has been knocked out
    }
}
";

    // ================================================================== check
    sealed class Report
    {
        public string game { get; set; } public string title { get; set; } public bool ok { get; set; }
        public int errors { get; set; } public int warnings { get; set; }
        public List<Dictionary<string, string>> issues { get; set; } = new();
        public List<Dictionary<string, object>> arenas { get; set; } = new();
        public List<Dictionary<string, object>> models { get; set; } = new();
        public List<string> code { get; set; } = new();
    }

    static int Check(string[] pos, bool strict, bool json)
    {
        if (pos.Length < 1) throw new UsageException("which game?   viewwor check games/mygame");
        string dir = pos[0];
        if (File.Exists(dir) && Path.GetFileName(dir) == "game.json") dir = Path.GetDirectoryName(Path.GetFullPath(dir));
        var rep = new Report { game = Path.GetFullPath(dir) };
        var builtinArenas = Arenas.All;
        try { GameDef.Load(dir); }
        catch (Exception e) when (e is FileNotFoundException or InvalidDataException) { GameDef.Error("$", e.Message); }
        rep.title = GameDef.Title;
        rep.code.AddRange(Scripts.Notes);

        // the models it names: can the engine use them?
        foreach (var (path, rel, character) in GameDef.Models)
        {
            var g = GlbInfo.Read(path, character);
            foreach (var e in g.Errors) GameDef.Error("model " + rel, e + (character ? " (the built-in body is drawn instead)" : ""));
            foreach (var w in g.Warnings) GameDef.Warn("model " + rel, w);
            rep.models.Add(new() { ["file"] = rel, ["character"] = character, ["triangles"] = g.Triangles, ["joints"] = g.Joints, ["megabytes"] = Math.Round(g.Bytes / 1e6, 1), ["usable"] = g.Errors.Count == 0 });
        }

        // each arena, built as the engine builds it
        if (GameDef.Active)
            for (int i = 0; i < Arenas.All.Length; i++)
            {
                string ap = ReferenceEquals(Arenas.All, builtinArenas) ? $"arena {i}" : $"$.arenas[{i}]";
                Arena a;
                try { a = Arenas.All[i](); Rules.Restore(); a.ArenaRules?.Invoke(); }
                catch (Exception e) { GameDef.Error(ap, "could not be built: " + e.Message); continue; }
                GameDef.CheckArena(ap, a);
                Placement(ap, a);
                rep.arenas.Add(new()
                {
                    ["name"] = a.Name, ["id"] = a.Id, ["size"] = new[] { a.MaxX - a.MinX, a.MaxZ - a.MinZ }, ["win"] = Rules.Win.ToString().ToLowerInvariant(),
                    ["clock"] = Rules.Clock, ["boss"] = Rules.Boss ? (a.Boss?.Id ?? "Vicky") : null, ["roster"] = a.Roster.Select(r => r.Id).ToArray(),
                    ["guards"] = a.Guards.Count, ["pickups"] = a.Pickups.Count, ["goal"] = a.Goal != null, ["hides"] = a.Hides.Count, ["triggers"] = a.Triggers.Count,
                    ["props"] = a.Props.Count(p => !p.IsWall), ["storySlides"] = a.Intro?.Count ?? 0,
                });
            }
        Rules.Restore();

        rep.errors = GameDef.Issues.Count(x => x.Level == "error"); rep.warnings = GameDef.Issues.Count(x => x.Level == "warning");
        rep.ok = rep.errors == 0 && (!strict || rep.warnings == 0);
        foreach (var x in GameDef.Issues) rep.issues.Add(new() { ["level"] = x.Level, ["where"] = x.Path, ["message"] = x.Message });
        if (json) Console.WriteLine(JsonSerializer.Serialize(rep, jsonOut));
        else
        {
            Console.WriteLine($"{pos[0]}: \"{rep.title}\"");
            foreach (var a in rep.arenas)
            {
                var bits = new List<string> { $"win: {a["win"]}" };
                if (((float[])a["clock"]).Any(c => c > 0)) bits.Add("clock " + string.Join("/", ((float[])a["clock"]).Select(c => $"{c:0}")) + " s");
                if (((string[])a["roster"]).Length > 0) bits.Add($"roster {((string[])a["roster"]).Length}");
                if (a["boss"] != null) bits.Add($"boss {a["boss"]}");
                foreach (var k in new[] { "guards", "pickups", "hides", "triggers", "props" }) if ((int)a[k] > 0) bits.Add($"{k} {a[k]}");
                if ((bool)a["goal"]) bits.Add("goal");
                var sz = (float[])a["size"];
                Console.WriteLine($"  arena  {a["name"],-22} {sz[0]:0}x{sz[1]:0} m   {string.Join(", ", bits)}");
            }
            foreach (var m in rep.models) Console.WriteLine($"  model  {m["file"],-40} {((bool)m["character"] ? $"character, {m["joints"]} joints, " : "prop, ")}{(int)m["triangles"]:N0} triangles, {m["megabytes"]} MB");
            foreach (var c in rep.code) Console.WriteLine("  " + c);
            if (rep.issues.Count > 0) Console.WriteLine();
            foreach (var x in GameDef.Issues.OrderBy(x => x.Level == "error" ? 0 : 1)) Console.WriteLine($"  {x.Level,-8}{x.Path}\n          {x.Message}");
            Console.WriteLine();
            Console.WriteLine(rep.errors == 0 && rep.warnings == 0 ? "ok: nothing wrong found" : $"{rep.errors} error{(rep.errors == 1 ? "" : "s")}, {rep.warnings} warning{(rep.warnings == 1 ? "" : "s")}" + (rep.ok ? " - the game runs" : strict && rep.errors == 0 ? " (--strict: warnings count)" : ""));
        }
        return rep.ok ? 0 : 1;
    }

    /// <summary>Things put where they cannot be: outside the arena, inside something solid.</summary>
    static void Placement(string ap, Arena a)
    {
        bool Inside(Vector3 p, float m = 0) => p.X >= a.MinX + m && p.X <= a.MaxX - m && p.Z >= a.MinZ + m && p.Z <= a.MaxZ - m;
        Prop Blocking(Vector3 p, float r) { foreach (var pr in a.Props) if (pr.Collides && !pr.IsWall && pr.Contains(p, r)) return pr; return null; }
        string Where(Vector3 p) => $"[{p.X:0.#}, {p.Z:0.#}]";
        string Bounds() => $"the arena runs from x {a.MinX:0.#} to {a.MaxX:0.#} and z {a.MinZ:0.#} to {a.MaxZ:0.#}";
        void Spot(string what, Vector3 p, bool mustReach, float r = 0.35f)
        {
            if (!Inside(p)) { GameDef.Error(ap, $"{what} at {Where(p)} is outside the arena ({Bounds()})"); return; }
            if (mustReach && Blocking(p, r) is { } pr) GameDef.Error(ap, $"{what} at {Where(p)} is inside a solid prop at {Where(pr.Pos)}: nobody can get to it");
        }
        Spot("heroStart", a.HeroStart, true);
        if (Rules.Boss) Spot("bossSpot", a.VickySpot, true);
        for (int i = 0; i < a.Pickups.Count; i++) Spot($"pickups[{i}]", a.Pickups[i].Pos, true, 0.1f);
        if (a.Goal != null) Spot("goal", a.Goal.Pos, true, 0.1f);
        for (int i = 0; i < a.Hides.Count; i++) Spot($"hides[{i}]", a.Hides[i].Pos, false);
        for (int i = 0; i < a.Triggers.Count; i++) Spot($"triggers[{i}]", a.Triggers[i].Pos, false);
        for (int i = 0; i < a.Guards.Count; i++) for (int k = 0; k < a.Guards[i].Route.Length; k++) Spot($"guards[{i}].route[{k}]", a.Guards[i].Route[k], true);
        foreach (var (kind, p) in a.ItemSpawns) if (!Inside(p)) GameDef.Error(ap, $"item {kind} at {Where(p)} is outside the arena ({Bounds()})");
        foreach (var pr in a.Props) if (!pr.IsWall && pr.Kind != PropKind.Decor && !Inside(pr.Pos, -0.01f)) GameDef.Warn(ap, $"a solid prop at {Where(pr.Pos)} is outside the arena ({Bounds()}): nobody can reach it");
        for (int i = 0; i < a.Entrances.Count; i++)
        {
            var (from, to) = a.Entrances[i];
            if (!Inside(to, 0.3f)) GameDef.Error(ap, $"entrances[{i}].to {Where(to)} is not inside the arena: the men who come in there never arrive ({Bounds()})");
            if (Inside(from)) GameDef.Warn(ap, $"entrances[{i}].from {Where(from)} is inside the arena: men will appear out of thin air there (start them outside the edge)");
            for (int k = 0; k <= 20; k++)
            {
                var q = Vector3.Lerp(from, to, k / 20f);
                if (Blocking(q, 0.45f) is { } pr) { GameDef.Warn(ap, $"a solid prop at {Where(pr.Pos)} stands in the way in from entrances[{i}] ({Where(from)} to {Where(to)}): the men who come in there have to push round it - move it or the entrance"); break; }
            }
        }
        if (a.Roster.Length > 0 && a.Entrances.Count == 0) GameDef.Warn(ap, "has a roster but no entrances: the men appear at random spots inside the arena");
        if (a.Guards.Count > 0 && a.Guards.Any(g => U.FlatDist(g.Route[0], a.HeroStart) < g.Sight * 0.6f && a.SightClear(g.Route[0] + new Vector3(0, 1.6f, 0), a.HeroStart + new Vector3(0, 1.2f, 0)) && !a.Hides.Exists(h => h.Contains(a.HeroStart))))
            GameDef.Warn(ap, "a guard starts within sight of heroStart with nothing between them: the hero may be seen before the player can move");
        if (a.Hides.Count > 0 && a.Guards.Count == 0) GameDef.Warn(ap, "has hiding places but no guards to hide from");
        float w = a.MaxX - a.MinX, d = a.MaxZ - a.MinZ;
        int crowd = a.Roster.Length > 0 ? Rules.Active.Max() : 0;
        if (w * d < 60 && crowd >= 4) GameDef.Warn(ap, $"{w:0}x{d:0} m is small for {crowd} men at once: they will stand on each other (rules.active)");
    }

    // ================================================================== inspect
    static int Inspect(string[] pos, bool json)
    {
        if (pos.Length < 1) throw new UsageException("which file?   viewwor inspect models/hero.glb");
        int bad = 0; var all = new List<object>();
        foreach (var f in pos)
        {
            if (!File.Exists(f)) { Console.Error.WriteLine($"viewwor: no such file: {f}"); bad++; continue; }
            var g = GlbInfo.Read(f, asCharacter: false);
            if (g.Character) g = GlbInfo.Read(f, asCharacter: true);
            if (g.Errors.Count > 0) bad++;
            if (json)
            {
                all.Add(new
                {
                    file = f, megabytes = Math.Round(g.Bytes / 1e6, 2), character = g.Character, usable = g.Errors.Count == 0, meshes = g.Meshes, triangles = g.Triangles, vertices = g.Vertices,
                    materials = g.Materials, textures = g.Textures, animations = g.Animations, joints = g.Joints, faceShapes = g.FaceShapes, fingers = g.Fingers,
                    armsBelowLevelDegrees = float.IsNaN(g.ArmDrop) ? (float?)null : MathF.Round(g.ArmDrop, 1),
                    rig = g.Rig.ToDictionary(r => r.part, r => r.joint), riding = g.Riding, errors = g.Errors, warnings = g.Warnings,
                });
                continue;
            }
            Console.WriteLine($"{f}   {g.Bytes / 1e6:0.0} MB");
            if (g.Meshes > 0 || g.Character)
            {
                Console.WriteLine($"  {(g.Character ? "a character" : "a prop")}: {g.Meshes} mesh{(g.Meshes == 1 ? "" : "es")}, {g.Triangles:N0} triangles, {g.Vertices:N0} vertices, {g.Textures} texture{(g.Textures == 1 ? "" : "s")}" + (g.Animations > 0 ? $", {g.Animations} animation{(g.Animations == 1 ? "" : "s")} (not played: the engine moves the body with its own motion)" : ""));
                if (g.Materials.Count > 0) Console.WriteLine($"  materials: {string.Join(", ", g.Materials.Select(m => m == "" ? "(unnamed)" : m))}");
            }
            if (g.Character && g.Rig.Count > 0)
            {
                Console.WriteLine($"  skeleton: {g.Joints} joints, {g.Fingers} fingers" + (g.FaceShapes > 0 ? $", {g.FaceShapes} face shapes" : "") + (float.IsNaN(g.ArmDrop) ? "" : $"; arms {g.ArmDrop:0} degrees below level at rest") + (g.Height > 0 ? $"; head joint {g.Height:0.00} up" : ""));
                Console.WriteLine("  the engine's body      this file's joint");
                foreach (var (part, joint) in g.Rig) Console.WriteLine($"    {part,-20} {joint ?? (GlbInfo.Needed.Contains(part) ? "-- MISSING --" : "(none)")}");
                if (g.Riding.Count > 0) Console.WriteLine($"  {g.Riding.Count} other joints ride on the bone they hang from: {string.Join(", ", g.Riding.Take(8))}{(g.Riding.Count > 8 ? " ..." : "")}");
            }
            foreach (var e in g.Errors) Console.WriteLine("  error    " + e);
            foreach (var w in g.Warnings) Console.WriteLine("  warning  " + w);
            Console.WriteLine(g.Errors.Count == 0 ? (g.Character ? "  ok: the engine can draw and move this character" : "  ok: usable as a prop") + (g.Warnings.Count > 0 ? $" ({g.Warnings.Count} warning{(g.Warnings.Count == 1 ? "" : "s")})" : "") : "  not usable as it is");
        }
        if (json) Console.WriteLine(JsonSerializer.Serialize(all.Count == 1 ? all[0] : all, jsonOut));
        return bad > 0 ? 1 : 0;
    }

    // ================================================================== list
    static readonly string[] lists = { "moves", "enemies", "props", "items", "surfaces", "walls", "lights", "poses", "looks", "texts", "rules", "arenas" };
    static Dictionary<string, object> Vocabulary()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return new()
        {
            ["moves"] = GameDef.AllMoves.Select(m => new Dictionary<string, object> { ["name"] = m.name, ["shown"] = m.def.Name, ["damage"] = m.def.Damage, ["range"] = m.def.Range, ["startup"] = m.def.Startup, ["active"] = m.def.Active, ["recovery"] = m.def.Recovery, ["power"] = m.def.Power, ["push"] = m.def.Push, ["zone"] = m.def.Zone.ToString().ToLowerInvariant(), ["unblockable"] = m.def.Unblockable }).ToList(),
            ["enemies"] = EnemyDef.Named.Values.Select(d => new Dictionary<string, object> { ["name"] = d.Id, ["base"] = d.Kind.ToString(), ["shown"] = d.Title, ["hp"] = d.HP, ["speed"] = d.Speed, ["scale"] = d.Scale, ["balance"] = d.Balance, ["block"] = d.Block, ["cooldown"] = new[] { d.CdMin, d.CdMax }, ["attacks"] = d.Attacks.ToDictionary(a => GameDef.AllMoves.First(m => m.def == a.atk).name, a => a.w), ["weapons"] = d.Weapons?.Select(w => w.ToString()).ToArray() ?? Array.Empty<string>() }).ToList(),
            ["props"] = GameDef.PropTypes.Select(p => new Dictionary<string, object> { ["kind"] = p.Name, ["what"] = p.What, ["size"] = new[] { p.Size.X, p.Size.Y, p.Size.Z }, ["is"] = p.Kind.ToString().ToLowerInvariant() }).ToList(),
            ["items"] = ItemDef.All.Values.Select(i => new Dictionary<string, object> { ["kind"] = i.Kind.ToString(), ["shown"] = i.Name, ["damage"] = i.Damage, ["reach"] = i.Reach, ["throwable"] = i.Throwable, ["food"] = i.Food, ["heal"] = i.Heal }).ToList(),
            ["surfaces"] = GameDef.Surfaces.Select(s => s.name).ToList(),
            ["walls"] = GameDef.WallStyles.Select(w => new Dictionary<string, object> { ["style"] = w.name, ["what"] = w.what, ["height"] = w.height }).ToList(),
            ["lights"] = GameDef.LightPresets.ToList(),
            ["poses"] = GameDef.Poses.Select(p => p.name).ToList(),
            ["looks"] = GameDef.LookFields.Select(f => new Dictionary<string, object> { ["name"] = f.name, ["takes"] = f.type }).ToList(),
            ["texts"] = Rules.DefaultTexts.Select(t => new Dictionary<string, object> { ["key"] = t.key, ["text"] = t.text }).ToList(),
            ["rules"] = RuleDocs.Select(r => new Dictionary<string, object> { ["key"] = r.key, ["takes"] = r.takes, ["default"] = r.def, ["what"] = r.what }).ToList(),
            ["arenas"] = GameDef.BaseNames.Select((n, i) => new Dictionary<string, object> { ["base"] = i < 5 ? i : "empty", ["name"] = n, ["what"] = i < 5 ? Arenas.Names[i] : "nothing: floor, walls and light from the game.json" }).ToList(),
        };
    }
    public static readonly (string key, string takes, string def, string what)[] RuleDocs =
    {
        ("win", "boss | gang | survive | collect | reach | script", "boss", "what wins: beat the boss after his gang; beat everyone; last until the clock runs out; pick everything up; get to the goal; only the game's code decides"),
        ("boss", "true / false", "true with win: boss", "whether a boss stands watching and steps in when the gang is down"),
        ("clock", "seconds, or [easy, normal, hard]; 0 = none", "[240, 180, 140]", "the time on the clock"),
        ("timeUp", "master | defeat | victory", "master", "what the clock running out does: the unbeatable Master arrives; the game is lost; the game is won"),
        ("enemyDamage", "number or [easy, normal, hard]", "[0.3, 0.34, 0.4]", "scales the enemies' blows on the hero"),
        ("heroDamage", "number or [easy, normal, hard]", "[1.9, 1.72, 1.6]", "scales the hero's blows"),
        ("enemyHP", "number or [easy, normal, hard]", "[0.8, 0.88, 0.95]", "scales the enemies' health"),
        ("attackers", "number or [easy, normal, hard]", "[2, 3, 3]", "how many may come at the hero at once"),
        ("active", "number or [easy, normal, hard]", "[3, 4, 5]", "how many of the roster are in the arena at once"),
        ("aggression", "number or [easy, normal, hard]", "[1.05, 1.15, 1.35]", "how readily they attack"),
        ("reinforcements", "list of kinds of enemy", "[\"Thug\", \"Runner\"]", "who comes when the boss calls for help at half health ([] = nobody)"),
        ("endless", "true / false", "false (true with win: survive)", "the roster starts again when its last man has come in"),
        ("heroAttacks", "true / false", "true", "whether the hero can strike at all"),
        ("caught", "lose | fight", "lose", "what happens when a guard is sure he has seen the hero"),
    };

    static int List(string[] pos, bool json)
    {
        var v = Vocabulary();
        if (pos.Length == 0)
        {
            if (json) { Console.WriteLine(JsonSerializer.Serialize(v, jsonOut)); return 0; }
            Console.WriteLine("viewwor list <what>   - the words a game.json can use:\n");
            foreach (var l in lists) Console.WriteLine($"  {l,-10} {((System.Collections.ICollection)v[l]).Count}");
            return 0;
        }
        string what = pos[0].ToLowerInvariant();
        if (!v.ContainsKey(what)) throw new UsageException($"nothing to list called {pos[0]}{GameDef.Nearest(what, lists)} (lists: {string.Join(", ", lists)})");
        if (json) { Console.WriteLine(JsonSerializer.Serialize(v[what], jsonOut)); return 0; }
        var rows = (System.Collections.IEnumerable)v[what];
        foreach (var r in rows)
        {
            if (r is string s) { Console.WriteLine("  " + s); continue; }
            var d = (Dictionary<string, object>)r; var sb = new StringBuilder("  "); bool first = true;
            foreach (var (k, val) in d)
            {
                string t = val switch
                {
                    float f => f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
                    float[] fa => "[" + string.Join(", ", fa.Select(x => x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))) + "]",
                    string[] sa => "[" + string.Join(", ", sa) + "]",
                    Dictionary<string, int> di => string.Join(" ", di.Select(x => $"{x.Key}x{x.Value}")),
                    bool b => b ? "yes" : "no",
                    _ => val?.ToString() ?? ""
                };
                if (first) { sb.Append(t.PadRight(16)); first = false; } else sb.Append($"  {k} {t}");
            }
            Console.WriteLine(sb.ToString());
        }
        return 0;
    }

    // ================================================================== schema
    static int Schema(string[] pos)
    {
        string s = JsonSerializer.Serialize(GameSchema.Build(), jsonOut);
        if (pos.Length > 0) { File.WriteAllText(pos[0], s + "\n"); Console.WriteLine($"written: {pos[0]}   (in game.json: \"$schema\": \"<path to it>\")"); }
        else Console.WriteLine(s);
        return 0;
    }

    // ================================================================== build
    static int Run(string exe, string args, out string output, string cwd = null)
    {
        output = "";
        try
        {
            var p = Process.Start(new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = cwd ?? Environment.CurrentDirectory });
            string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd(); p.WaitForExit(); output = o; return p.ExitCode;
        }
        catch (Exception e) { output = e.Message; return -1; }
    }

    static int Build(string[] pos)
    {
        if (pos.Length < 1) throw new UsageException("which game?   viewwor build games/mygame");
        string dir = Path.GetFullPath(pos[0]);
        string proj = Scripts.Project(dir);
        if (proj == null) { Console.WriteLine($"{pos[0]}: no code to build (no code/*.csproj) - a game.json alone needs no building"); return 0; }
        string engine = GamePaths.Root.TrimEnd(Path.DirectorySeparatorChar);
        int code = Run("dotnet", $"build \"{proj}\" -c Release -v quiet -nologo \"-p:ViewworDir={engine}\"", out string o);
        if (code == -1) { Console.Error.WriteLine("viewwor: the .NET 8 SDK is needed to build a game's code (dotnet was not found): https://dotnet.microsoft.com/download"); return 1; }
        var lines = o.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Contains("error") || l.Contains("warning CS")).Distinct().ToList();
        foreach (var l in lines) Console.WriteLine("  " + l);
        if (code != 0) { Console.Error.WriteLine($"{pos[0]}: the code did not build"); if (lines.Count == 0) Console.Error.WriteLine(o); return 1; }
        Console.WriteLine($"{pos[0]}: code built -> {string.Join(", ", Scripts.Find(dir, null).Select(f => Path.GetRelativePath(dir, f)))}");
        return 0;
    }

    // ================================================================== doctor
    static int Doctor(bool json)
    {
        var rows = new List<(string what, bool ok, bool needed, string detail)>();
        string root = GamePaths.Root;
        void Add(string what, bool ok, bool needed, string detail) => rows.Add((what, ok, needed, detail));
        Add("engine", true, true, $"viewwor {Version}, .NET {Environment.Version}, {System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}");
        foreach (var (f, what) in new[] { ("assets/body.lbm", "the built-in body"), ("assets/clips.lbc", "captured motion"), ("assets/kit", "sample characters"), ("assets/sounds", "sounds"), ("assets/env", "materials and props") })
        {
            string p = Path.Combine(root, f); bool ok = File.Exists(p) || Directory.Exists(p);
            Add(what, ok, f.EndsWith(".lbm") || f.EndsWith(".lbc"), ok ? f : $"{f} is missing beside the engine: build with ./run build, which copies the assets");
        }
        string native = OperatingSystem.IsWindows() ? "raylib.dll" : OperatingSystem.IsMacOS() ? "libraylib.dylib" : "libraylib.so";
        bool haveNative = Directory.Exists(root) && Directory.EnumerateFiles(root, native, SearchOption.AllDirectories).Any();
        Add("raylib (drawing, sound, input)", haveNative, true, haveNative ? native : $"{native} not found under {root}: the engine cannot open a window");
        bool display = !OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("DISPLAY") is { Length: > 0 } || Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is { Length: > 0 };
        bool xvfb = OnPath("xvfb-run");
        Add("a display", display || xvfb, true, display ? "yes" : xvfb ? "none - ./run uses a virtual one (xvfb-run), so tests and films work; nothing is shown" : "none, and no xvfb-run: install xvfb to run the engine here (apt install xvfb)");
        int dn = Run("dotnet", "--version", out string dv);
        Add(".NET SDK (to build the engine and a game's code)", dn == 0, false, dn == 0 ? dv.Trim() : "not found - only needed to build: https://dotnet.microsoft.com/download");
        Add("python3 (./run test)", OnPath("python3") || OnPath("python"), false, OnPath("python3") || OnPath("python") ? "yes" : "not found - only needed for the engine checks");
        Add("ffmpeg (./run film)", OnPath("ffmpeg"), false, OnPath("ffmpeg") ? "yes" : "not found - only needed to record films");
        Add("game templates (viewwor new)", templates.All(t => File.Exists(Path.Combine(TemplatesDir, t.folder, "game.json"))), false, TemplatesDir);
        bool allNeeded = rows.All(r => r.ok || !r.needed);
        if (json) Console.WriteLine(JsonSerializer.Serialize(new { ok = allNeeded, checks = rows.Select(r => new { r.what, r.ok, r.needed, r.detail }) }, jsonOut));
        else
        {
            foreach (var r in rows) Console.WriteLine($"  {(r.ok ? "ok     " : r.needed ? "MISSING" : "absent ")}  {r.what,-48} {r.detail}");
            Console.WriteLine(allNeeded ? "\nready: the engine can run here" : "\nnot ready: see MISSING above");
        }
        return allNeeded ? 0 : 1;
    }
    static bool OnPath(string exe)
    {
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (d.Length == 0) continue;
            if (File.Exists(Path.Combine(d, exe)) || File.Exists(Path.Combine(d, exe + ".exe"))) return true;
        }
        return false;
    }
}
