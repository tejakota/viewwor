using System.Numerics;
using System.Text.Json;

namespace Viewwor;

/// <summary>
/// A game made from 3D models, with no code: a folder with a game.json and the model files it names.
///
///     Viewwor --game games/starter
///
/// game.json (every part is optional; what is left out is the built-in game's):
///
///   "title":   the window's and the title screen's name
///   "hero":    { "name": "MAYA", "model": "models/hero.glb" }       a rigged humanoid .glb (docs/GAMES.md: what is accepted)
///   "friend", "boss", "master":  the same - the other named parts
///   "enemies": { "Thug": { "name": "Street tough", "models": ["models/a.glb", "models/b.glb"] }, "Runner": {...}, ... }
///              one entry per kind of enemy the engine knows (Thug, Runner, Brawler, Stick, Knife ...): its name and the
///              models it is drawn with (shared out among the men of that kind)
///   "arenas":  [ { "base": 1, "name": "THE YARD", "place": "behind the mill", "roster": ["Thug", "Runner", "Thug"],
///                  "props": [ { "model": "props/cart.glb", "at": [3.5, -2], "yaw": 30, "size": [1.6, 1.2, 0.9], "solid": true } ] } ]
///              each one starts from a built-in arena (base 0-4: its floor, walls, light and props), renames it, sets who
///              is fought there and adds props of the game's own (drawn from a .glb, standing on the floor, fitted to "size")
///
/// The engine's rules - moves, physics, AI, camera, HUD - are the same for every game; what a game.json changes is
/// who is in it, what they look like, where it happens and who is fought. Anything beyond that is C# (docs/GAMES.md).
/// </summary>
public static class GameDef
{
    /// <summary>The game's folder (null: the built-in game).</summary>
    public static string Dir;
    public static string Title = "LAST BELL";
    /// <summary>What kind of game the folder is: "fight" (the default) or "trail" (docs/TRAIL.md).</summary>
    public static string Kind = "fight";
    public static bool Active => Dir != null;
    public static bool HasModels;
    sealed class Part { public string Name, Model; }
    static readonly Dictionary<string, Part> parts = new();
    static readonly Dictionary<EKind, (string name, string[] models)> kinds = new();
    public static readonly List<string> Notes = new();

    /// <summary>The file a game.json path means: in the game's folder; or, for a path that goes through "assets/"
    /// (the engine's own sample models), in the engine's assets wherever the game's folder has been put.</summary>
    public static string Resolve(string rel)
    {
        if (Path.IsPathRooted(rel)) return rel;
        string f = Path.Combine(Dir ?? GamePaths.Root, rel);
        if (File.Exists(f)) return f;
        int i = rel.Replace('\\', '/').IndexOf("assets/", StringComparison.Ordinal);
        return i >= 0 ? Path.Combine(GamePaths.Root, rel.Replace('\\', '/')[i..]) : f;
    }
    static string Str(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static float[] Nums(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.GetSingle()).ToArray() : null;

    /// <summary>Reads dir/game.json. Throws with a plain message when the file is missing or wrong.</summary>
    public static void Load(string dir)
    {
        dir = Path.GetFullPath(dir);
        string f = Path.Combine(dir, "game.json");
        if (!File.Exists(f)) throw new FileNotFoundException($"no game.json in {dir}");
        using var doc = JsonDocument.Parse(File.ReadAllText(f), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var J = doc.RootElement;
        Dir = dir;
        Title = Str(J, "title") ?? Title;
        Kind = Str(J, "kind") ?? "fight";
        if (Kind == "trail") return;      // a side-on stealth game (Viewwor.Trail): its chapters are its own files
        string Model(string rel)
        {
            if (rel == null) return null;
            if (!File.Exists(Resolve(rel))) { Notes.Add($"model not found: {rel} (the built-in body is drawn instead)"); return null; }
            HasModels = true; return rel.Replace('\\', '/');
        }
        foreach (var role in new[] { "hero", "friend", "boss", "master" })
            if (J.TryGetProperty(role, out var r) && r.ValueKind == JsonValueKind.Object) parts[role] = new Part { Name = Str(r, "name"), Model = Model(Str(r, "model")) };
        if (J.TryGetProperty("enemies", out var en) && en.ValueKind == JsonValueKind.Object)
            foreach (var e in en.EnumerateObject())
            {
                if (!Enum.TryParse<EKind>(e.Name, true, out var kind)) { Notes.Add($"enemies: no kind of enemy called {e.Name} (kinds: {string.Join(", ", Enum.GetNames<EKind>())})"); continue; }
                var ms = new List<string>();
                if (e.Value.TryGetProperty("models", out var ma) && ma.ValueKind == JsonValueKind.Array) foreach (var m in ma.EnumerateArray()) if (Model(m.GetString()) is { } ok) ms.Add(ok);
                if (Model(Str(e.Value, "model")) is { } one) ms.Add(one);
                kinds[kind] = (Str(e.Value, "name"), ms.ToArray());
            }
        if (J.TryGetProperty("arenas", out var ar) && ar.ValueKind == JsonValueKind.Array && ar.GetArrayLength() > 0)
        {
            var builtin = Arenas.All; var list = new List<Func<Arena>>();
            foreach (var a in ar.EnumerateArray())
            {
                int bi = a.TryGetProperty("base", out var be) && be.TryGetInt32(out int b0) ? Math.Clamp(b0, 0, builtin.Length - 1) : 0;
                string name = Str(a, "name"), place = Str(a, "place"), blurb = Str(a, "blurb");
                EKind[] roster = null;
                if (a.TryGetProperty("roster", out var ro) && ro.ValueKind == JsonValueKind.Array)
                {
                    var rl = new List<EKind>();
                    foreach (var k in ro.EnumerateArray()) if (Enum.TryParse<EKind>(k.GetString(), true, out var kk) && kk != EKind.Vicky) rl.Add(kk); else Notes.Add($"roster: {k.GetString()} is not a kind of enemy that can be in a roster");
                    if (rl.Count > 0) roster = rl.ToArray();
                }
                var props = new List<(string model, float x, float z, float yaw, Vector3 size, bool solid)>();
                if (a.TryGetProperty("props", out var pr) && pr.ValueKind == JsonValueKind.Array)
                    foreach (var p in pr.EnumerateArray())
                    {
                        string pm = Str(p, "model"); var at = Nums(p, "at"); var sz = Nums(p, "size");
                        if (pm == null || at == null || at.Length < 2 || !File.Exists(Resolve(pm))) { Notes.Add($"prop left out: {pm ?? "(no model)"}"); continue; }
                        props.Add((pm.Replace('\\', '/'), at[0], at[1], p.TryGetProperty("yaw", out var ye) ? ye.GetSingle() : 0, sz != null && sz.Length >= 3 ? new Vector3(sz[0], sz[1], sz[2]) : new Vector3(1, 1, 1), !p.TryGetProperty("solid", out var so) || so.ValueKind != JsonValueKind.False));
                    }
                list.Add(() =>
                {
                    var arena = builtin[bi]();
                    if (name != null) arena.Name = name; if (place != null) arena.Place = place; if (blurb != null) arena.Blurb = blurb;
                    if (roster != null) arena.Roster = roster;
                    foreach (var (pm, x, z, yaw, size, solid) in props)
                    {
                        void Art(Prop pp) { if (!Gfx.Prop(pm, pp.Size, yaw)) Gfx.Box(new Vector3(0, pp.Size.Y / 2, 0), pp.Size, U.C(140, 130, 120)); }
                        if (solid) arena.Solid(x, z, size, Art); else arena.Decor(x, z, size, Art);
                    }
                    return arena;
                });
            }
            Arenas.All = list.ToArray();
        }
        if (HasModels) KitChar.Enabled = true;
    }

    /// <summary>The model a named part (hero, friend, boss, master) is drawn with in this game.</summary>
    public static Look Role(this Look l, string role)
    {
        if (Active && parts.TryGetValue(role, out var p) && p.Model != null) l.Kit = p.Model;
        else if (Active && HasModels) l.Kit = null;       // a game with its own cast: a part it gives no model keeps the sculpted body, not the built-in game's actor
        return l;
    }
    public static void Gang(Look l, EKind k, int seed)
    {
        if (!Active) return;
        if (kinds.TryGetValue(k, out var d) && d.models.Length > 0) l.Kit = d.models[Math.Abs(seed) % d.models.Length];
        else if (HasModels) l.Kit = null;
    }
    public static string NameOf(string role, string fallback) => Active && parts.TryGetValue(role, out var p) && p.Name != null ? p.Name : fallback;
    public static string NameOf(EKind k, string fallback) => Active && kinds.TryGetValue(k, out var d) && d.name != null ? d.name : fallback;
}
