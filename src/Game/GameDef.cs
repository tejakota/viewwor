using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Raylib_cs;

namespace Viewwor;

/// <summary>One thing `viewwor check` (and the console, when a game starts) says about a game.json.</summary>
public sealed class Diag
{
    /// <summary>"error": the game will not do what was written; "warning": it runs, but probably not as meant.</summary>
    public string Level, Path, Message;
    public override string ToString() => $"{Level}: {Path}: {Message}";
}

/// <summary>
/// A game made from a folder: a game.json, the model files it names and, if the game has code, a code/ project.
///
///     viewwor new games/mygame        writes one to start from
///     viewwor check games/mygame      says what is wrong with it, without opening a window
///     ./run game games/mygame         plays it
///
/// game.json says who is in the game and what they look like ("hero", "boss", "enemies"), what their blows do
/// ("moves"), what wins and loses ("rules"), where it happens ("arenas": built-in ones changed, or built from
/// nothing - floor, walls, light, props, things to pick up, a goal, guards, hiding places, triggers), what is told
/// before it ("story") and the words on the screens ("texts"). Every part is optional; what is left out is the
/// built-in game's. docs/GAMES.md is the reference; `viewwor schema` writes a JSON Schema for editors.
/// </summary>
public static class GameDef
{
    /// <summary>The game's folder (null: the built-in game).</summary>
    public static string Dir;
    public static string Title = "LAST BELL";
    public static bool Active => Dir != null;
    public static bool HasModels;
    sealed class Part { public string Name, Model; public Action<Look> Dress; }
    static readonly Dictionary<string, Part> parts = new();
    /// <summary>Everything found wrong or doubtful while reading the game.json.</summary>
    public static readonly List<Diag> Issues = new();
    /// <summary>The same, as lines for the console.</summary>
    public static IEnumerable<string> Notes => Issues.Select(i => $"{i.Level}: {i.Path}: {i.Message}");
    /// <summary>The character and prop files the game names that exist (for `viewwor check` to look into).</summary>
    public static readonly List<(string path, string rel, bool character)> Models = new();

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

    // ================================================================== reading JSON with a path and a memory
    /// <summary>A JSON object being read: knows where it is in the file, reports values of the wrong kind, and at the
    /// end reports the keys nothing asked for (a mistyped key is otherwise silently ignored).</summary>
    public sealed class Node
    {
        public readonly JsonElement E; public readonly string Path;
        readonly HashSet<string> asked = new(StringComparer.Ordinal);
        public Node(JsonElement e, string path) { E = e; Path = path; }
        public bool IsObject => E.ValueKind == JsonValueKind.Object;
        string P(string k) => Path + "." + k;
        public bool Has(string k) { asked.Add(k); return IsObject && E.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null; }
        bool Get(string k, out JsonElement v) { asked.Add(k); v = default; return IsObject && E.TryGetProperty(k, out v) && v.ValueKind != JsonValueKind.Null; }

        public string Str(string k, string def = null)
        {
            if (!Get(k, out var v)) return def;
            if (v.ValueKind == JsonValueKind.String) return v.GetString();
            Error(P(k), $"should be text in quotes, not {Kind(v)}"); return def;
        }
        public float Num(string k, float def, float min = float.MinValue, float max = float.MaxValue)
        {
            if (!Get(k, out var v)) return def;
            if (v.ValueKind != JsonValueKind.Number) { Error(P(k), $"should be a number, not {Kind(v)}"); return def; }
            float f = v.GetSingle();
            if (f < min || f > max) { Error(P(k), $"{f:0.###} is outside {min:0.###} .. {max:0.###}"); return Math.Clamp(f, min, max); }
            return f;
        }
        public bool Bool(string k, bool def)
        {
            if (!Get(k, out var v)) return def;
            if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) return v.GetBoolean();
            Error(P(k), $"should be true or false, not {Kind(v)}"); return def;
        }
        /// <summary>A list of numbers of a given length ([x, z], [r, g, b] ...); null when absent or wrong.</summary>
        public float[] Nums(string k, int least, int most = -1)
        {
            if (!Get(k, out var v)) return null;
            if (most < 0) most = least;
            if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() < least || v.GetArrayLength() > most || v.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.Number))
            { Error(P(k), $"should be a list of {(least == most ? least.ToString() : least + " to " + most)} numbers"); return null; }
            return v.EnumerateArray().Select(x => x.GetSingle()).ToArray();
        }
        /// <summary>A spot on the floor: [x, z] in metres from the arena's centre.</summary>
        public Vector3? Spot(string k) => Nums(k, 2) is { } a ? new Vector3(a[0], 0, a[1]) : null;
        public Vector3? Vec3(string k) => Nums(k, 3) is { } a ? new Vector3(a[0], a[1], a[2]) : null;
        /// <summary>A colour: [r, g, b] (0-255) or "#rrggbb".</summary>
        public Color? Col(string k)
        {
            if (!Get(k, out var v)) return null;
            if (v.ValueKind == JsonValueKind.String && v.GetString() is { Length: 7 } h && h[0] == '#' && int.TryParse(h[1..], System.Globalization.NumberStyles.HexNumber, null, out int rgb)) return U.C(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);
            if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 3 && v.EnumerateArray().All(x => x.ValueKind == JsonValueKind.Number))
            { var c = v.EnumerateArray().Select(x => (int)Math.Clamp(x.GetSingle(), 0, 255)).ToArray(); return U.C(c[0], c[1], c[2]); }
            Error(P(k), "should be a colour: [r, g, b] with numbers 0-255, or \"#rrggbb\""); return null;
        }
        /// <summary>One of a set of words (not case-sensitive).</summary>
        public T? Word<T>(string k) where T : struct, Enum
        {
            string s = Str(k); if (s == null) return null;
            if (Enum.TryParse<T>(s, true, out var e) && !int.TryParse(s, out _)) return e;
            Error(P(k), $"\"{s}\" is not one of: {string.Join(", ", Enum.GetNames<T>().Select(n => n.ToLowerInvariant()))}{Nearest(s, Enum.GetNames<T>().Select(n => n.ToLowerInvariant()))}"); return null;
        }
        public Node Obj(string k)
        {
            if (!Get(k, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Object) return new Node(v, P(k));
            Error(P(k), $"should be an object in braces {{ }}, not {Kind(v)}"); return null;
        }
        /// <summary>A list's entries as nodes (objects) - entries that are not objects are reported.</summary>
        public List<Node> Objs(string k)
        {
            var list = new List<Node>();
            if (!Get(k, out var v)) return list;
            if (v.ValueKind != JsonValueKind.Array) { Error(P(k), $"should be a list in brackets [ ], not {Kind(v)}"); return list; }
            int i = 0;
            foreach (var x in v.EnumerateArray())
            {
                if (x.ValueKind == JsonValueKind.Object) list.Add(new Node(x, $"{P(k)}[{i}]")); else Error($"{P(k)}[{i}]", $"should be an object in braces {{ }}, not {Kind(x)}");
                i++;
            }
            return list;
        }
        public List<(string s, string path)> Strs(string k)
        {
            var list = new List<(string, string)>();
            if (!Get(k, out var v)) return list;
            if (v.ValueKind == JsonValueKind.String) { list.Add((v.GetString(), P(k))); return list; }
            if (v.ValueKind != JsonValueKind.Array) { Error(P(k), $"should be a list of texts, not {Kind(v)}"); return list; }
            int i = 0;
            foreach (var x in v.EnumerateArray()) { if (x.ValueKind == JsonValueKind.String) list.Add((x.GetString(), $"{P(k)}[{i}]")); else Error($"{P(k)}[{i}]", $"should be text in quotes, not {Kind(x)}"); i++; }
            return list;
        }
        public JsonElement? Raw(string k) => Get(k, out var v) ? v : null;
        public IEnumerable<(string name, JsonElement value)> Members() { if (IsObject) foreach (var p in E.EnumerateObject()) yield return (p.Name, p.Value); }
        /// <summary>Marks every key as asked for (an object read member by member).</summary>
        public void AnyKeys() { if (IsObject) foreach (var p in E.EnumerateObject()) asked.Add(p.Name); }
        /// <summary>Reports the keys that nothing read: unknown to the engine, most often a slip of the fingers.</summary>
        public void Done()
        {
            if (!IsObject) return;
            foreach (var p in E.EnumerateObject())
                if (!asked.Contains(p.Name) && !p.Name.StartsWith("//") && !p.Name.StartsWith("$"))
                    Warn(P(p.Name), $"not something the engine reads here{Nearest(p.Name, asked)} (known: {string.Join(", ", asked.OrderBy(x => x))})");
        }
    }
    static string Kind(JsonElement v) => v.ValueKind switch { JsonValueKind.String => "text", JsonValueKind.Number => "a number", JsonValueKind.Array => "a list", JsonValueKind.Object => "an object", JsonValueKind.True or JsonValueKind.False => "true/false", _ => "nothing" };
    public static void Error(string path, string msg) => Issues.Add(new Diag { Level = "error", Path = path, Message = msg });
    public static void Warn(string path, string msg) => Issues.Add(new Diag { Level = "warning", Path = path, Message = msg });

    /// <summary>" - did you mean X?" for a word that is close to one of the known ones.</summary>
    public static string Nearest(string word, IEnumerable<string> known)
    {
        string best = null; int bd = int.MaxValue;
        foreach (var k in known)
        {
            int d = Distance(word.ToLowerInvariant(), k.ToLowerInvariant());
            if (d < bd) { bd = d; best = k; }
        }
        return best != null && bd > 0 && bd <= Math.Max(2, word.Length / 3) ? $" - did you mean \"{best}\"?" : "";
    }
    static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }

    // ================================================================== the vocabulary (also what `viewwor list` prints)
    /// <summary>The built-in props a game.json can place by name ("kind"): how each is drawn, its usual size, and what
    /// it is in a fight (solid, breakable, a barrel that rolls, decoration).</summary>
    public sealed class PropType
    {
        public string Name, What; public Action<Prop> Art; public Vector3 Size; public PropKind Kind = PropKind.Solid;
        public int HP = 2; public Color Debris = U.C(160, 118, 70); public string Sfx = "wood"; public Color? Tint;
    }
    static PropType PT(string n, Action<Prop> art, float w, float h, float d, string what, PropKind k = PropKind.Solid, int hp = 2, string sfx = "wood", Color? debris = null, Color? tint = null)
        => new() { Name = n, Art = art, Size = new Vector3(w, h, d), Kind = k, HP = hp, Sfx = sfx, Debris = debris ?? U.C(160, 118, 70), What = what, Tint = tint };
    public static readonly PropType[] PropTypes =
    {
        PT("crate", PropArt.Crate, 0.9f, 0.9f, 0.9f, "a wooden crate; breaks, can drop an item", PropKind.Breakable, tint: U.C(0, 0, 0, 0)),
        PT("cardboard", PropArt.Cardboard, 0.8f, 0.6f, 0.7f, "a cardboard box; breaks", PropKind.Breakable, 1, "thud", U.C(185, 145, 95)),
        PT("barrel", PropArt.Barrel, 0.6f, 0.9f, 0.6f, "an oil drum; kicked, it rolls and bowls men over", PropKind.Barrel),
        PT("rack", PropArt.Rack, 4.6f, 4.2f, 1.3f, "warehouse shelving"),
        PT("pallets", PropArt.PalletStack, 1.4f, 1.8f, 1.2f, "a stack of pallets"),
        PT("forklift", PropArt.Forklift, 1.3f, 2.2f, 2.6f, "a forklift"),
        PT("truck", PropArt.Truck, 2.5f, 3, 8, "a parked truck", PropKind.Decor),
        PT("tree", PropArt.Tree, 0.5f, 3, 0.5f, "a tree (its trunk is solid)"),
        PT("bench", PropArt.Bench, 2.0f, 0.6f, 0.6f, "a bench", tint: U.C(50, 110, 60)),
        PT("bikestand", PropArt.BikeStand, 3.2f, 1.0f, 1.1f, "a bicycle stand"),
        PT("bin", PropArt.TrashBin, 0.7f, 1, 0.7f, "a dustbin; breaks", PropKind.Breakable, 2, "clang", U.C(40, 110, 60), U.C(40, 110, 60)),
        PT("desks", PropArt.DeskStack, 1.4f, 1.6f, 0.8f, "a pile of school desks; breaks", PropKind.Breakable, 2, "wood", U.C(150, 105, 60)),
        PT("hoop", PropArt.HoopPole, 0.3f, 3, 0.3f, "a basketball pole"),
        PT("tap", PropArt.TapStand, 1.8f, 0.9f, 0.5f, "a row of taps"),
        PT("stall", PropArt.Stall, 2.6f, 2.5f, 1.6f, "a market stall", tint: U.C(230, 60, 50)),
        PT("cart", PropArt.Cart, 2.2f, 1.1f, 1.2f, "a hand cart; breaks", PropKind.Breakable, 3, "wood", U.C(240, 140, 30)),
        PT("scooter", PropArt.Scooter, 0.7f, 1.1f, 1.8f, "a parked scooter", tint: U.C(200, 40, 40)),
        PT("bottles", PropArt.BottleCrate, 0.7f, 0.4f, 0.5f, "a crate of bottles; breaks", PropKind.Breakable, 1, "glass", U.C(230, 190, 40)),
        PT("chaistall", PropArt.ChaiStall, 1.2f, 1.1f, 0.8f, "a tea stall; breaks", PropKind.Breakable, 2, "clang", U.C(70, 90, 120)),
        PT("scaffold", PropArt.Scaffold, 3, 4, 1.2f, "scaffolding"),
        PT("bricks", PropArt.BrickPile, 1.4f, 1.1f, 1.1f, "a pile of bricks (bricks can be taken from it)", PropKind.BrickPile),
        PT("cement", PropArt.CementBags, 1.3f, 0.9f, 0.9f, "cement bags; break", PropKind.Breakable, 1, "thud", U.C(220, 220, 215)),
        PT("mixer", PropArt.Mixer, 1.2f, 1.9f, 2.4f, "a concrete mixer"),
        PT("sand", PropArt.SandPile, 3.2f, 1.0f, 3.2f, "a heap of sand"),
        PT("cabin", PropArt.Cabin, 3.2f, 2.7f, 2.2f, "a site cabin"),
        PT("stairroom", PropArt.StairRoom, 4, 3, 3.6f, "a rooftop stair room"),
        PT("watertank", PropArt.WaterTank, 2.4f, 2.5f, 2.4f, "a water tank"),
        PT("acunit", PropArt.ACUnit, 0.9f, 0.75f, 0.45f, "an air-conditioner unit"),
        PT("dish", PropArt.Dish, 0.5f, 1.8f, 0.5f, "a satellite dish"),
        PT("pot", PropArt.Pot, 0.5f, 0.9f, 0.5f, "a flower pot; breaks", PropKind.Breakable, 1, "thud", U.C(170, 80, 50)),
        PT("gate", PropArt.Gate, 4.5f, 2.7f, 0.3f, "an iron gate", PropKind.Decor),
        PT("clothesline", PropArt.Clothesline, 5, 2.2f, 0.1f, "washing on a line", PropKind.Decor),
        PT("rollerdoor", PropArt.RollerDoor, 4, 4.2f, 0.3f, "a roller shutter (against a wall)", PropKind.Decor),
        PT("wall", PropArt.CompoundWall, 6, 2.2f, 0.3f, "a length of brick wall"),
        PT("fence", PropArt.Fence, 6, 2.5f, 0.1f, "a length of wire fence"),
        PT("parapet", PropArt.Parapet, 6, 1.0f, 0.25f, "a low wall"),
    };
    /// <summary>What the edge of an arena built from nothing can be made of ("walls.style").</summary>
    public static readonly (string name, Action<Prop> art, float height, float thick, Color col, string what)[] WallStyles =
    {
        ("metal", PropArt.MetalWall, 8, 0.4f, U.C(88, 104, 120), "corrugated sheet, 8 m: a warehouse"),
        ("brick", PropArt.CompoundWall, 2.6f, 0.3f, U.C(170, 95, 70), "a compound wall, 2.6 m: a yard"),
        ("fence", PropArt.Fence, 2.5f, 0.1f, U.C(150, 155, 160), "wire fence, 2.5 m: a site, a court"),
        ("parapet", PropArt.Parapet, 1.0f, 0.25f, U.C(170, 165, 155), "a 1 m parapet: a roof"),
        ("none", null, 3f, 0.3f, U.C(0, 0, 0), "nothing drawn (the arena still ends there)"),
    };
    public static readonly (string name, int id)[] Surfaces = { ("plain", Gfx.Plain), ("concrete", Gfx.Concrete), ("grass", Gfx.Grass), ("tiles", Gfx.Tiles), ("asphalt", Gfx.Asphalt), ("planks", Gfx.Planks), ("dirt", Gfx.Dirt), ("brick", Gfx.Brick), ("metal", Gfx.Metal) };
    public static readonly string[] BaseNames = { "warehouse", "school", "market", "construction", "rooftop", "empty" };
    public static readonly string[] LightPresets = { "day", "dusk", "night", "indoor" };
    /// <summary>The poses a story slide's cast can stand in.</summary>
    public static readonly (string name, Func<float, Pose> pose)[] Poses =
    {
        ("relaxed", Anim.Relaxed), ("guard", Anim.Guard), ("armscrossed", Anim.ArmsCrossed), ("point", Anim.Point), ("taunt", Anim.Taunt),
        ("scared", Anim.Scared), ("hunched", Anim.Hunched), ("victory", Anim.Victory), ("down", t => Anim.Down(t, false)), ("knockedout", t => Anim.Down(t, true)),
        ("block", Anim.Block), ("looming", Anim.MasterIdle), ("walking", t => Anim.Locomote(Anim.Relaxed(t), t * 4f, 0.45f, false)),
    };
    public static readonly string[] Roles = { "hero", "friend", "boss", "master" };

    // ================================================================== load
    static readonly JsonDocumentOptions jsonOpts = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Reads dir/game.json and makes it the game. Throws with a plain message when the file is missing or is
    /// not JSON; everything else that is wrong is left out, reported in <see cref="Issues"/>, and the game still runs.</summary>
    public static void Load(string dir)
    {
        dir = Path.GetFullPath(dir);
        string f = Path.Combine(dir, "game.json");
        if (!File.Exists(f)) throw new FileNotFoundException($"no game.json in {dir}");
        JsonElement J;
        try { using var doc = JsonDocument.Parse(File.ReadAllText(f), jsonOpts); J = doc.RootElement.Clone(); }
        catch (JsonException e) { throw new InvalidDataException($"game.json is not valid JSON: line {e.LineNumber + 1}, column {e.BytePositionInLine + 1}: {Plain(e.Message)}"); }
        if (J.ValueKind != JsonValueKind.Object) throw new InvalidDataException("game.json should be one object in braces { }");
        Dir = dir;
        var R = new Node(J, "$");
        Title = R.Str("title") ?? Path.GetFileName(dir).Replace('-', ' ').Replace('_', ' ').ToUpperInvariant();
        string code = R.Str("code");

        foreach (var role in Roles)
            if (R.Obj(role) is { } r)
            {
                var p = new Part { Name = r.Str("name"), Model = Model(r, "model", true), Dress = LookOf(r.Obj("look")) };
                parts[role] = p;
                if (role == "boss") EnemyStats(r, EnemyDef.All[EKind.Vicky], false);
                else if (role == "hero") { if (r.Has("hp")) HeroHP = r.Num("hp", 100, 1, 100000); }
                r.Done();
            }

        if (R.Obj("moves") is { } mv) { foreach (var (name, val) in mv.Members()) Move(name, new Node(val, $"$.moves.{name}")); mv.AnyKeys(); }

        // (kinds first, in two passes, so that one kind can be built on another written further down)
        if (R.Obj("enemies") is { } en)
        {
            en.AnyKeys();
            var todo = en.Members().Select(m => (m.name, node: new Node(m.value, $"$.enemies.{m.name}"))).ToList();
            foreach (var (name, n) in todo)
            {
                if (!n.IsObject) { Error(n.Path, "should be an object in braces { }"); continue; }
                string bas = n.Str("base");
                if (EnemyDef.Get(name) != null) { if (bas != null && !bas.Equals(name, StringComparison.OrdinalIgnoreCase)) Warn(n.Path + ".base", $"{name} is a built-in kind; \"base\" is for kinds of your own"); continue; }
                if (bas == null) { Error(n.Path, $"no kind of enemy called {name}{Nearest(name, EnemyDef.Named.Keys)}. For a kind of your own, say which built-in kind it fights as: \"base\": \"Thug\" (kinds: {string.Join(", ", Enum.GetNames<EKind>())})"); continue; }
                if (!Enum.TryParse<EKind>(bas, true, out var bk) || int.TryParse(bas, out _)) { Error(n.Path + ".base", $"\"{bas}\" is not a built-in kind{Nearest(bas, Enum.GetNames<EKind>())} (kinds: {string.Join(", ", Enum.GetNames<EKind>())})"); continue; }
                EnemyDef.Register(name, bk.ToString());
            }
            foreach (var (name, n) in todo) if (n.IsObject && EnemyDef.Get(name) is { } d) { EnemyStats(n, d, true); n.Done(); }
        }

        if (R.Obj("rules") is { } rl) { RulesOf(rl)?.Invoke(); rl.Done(); }
        if (R.Obj("texts") is { } tx)
        {
            tx.AnyKeys();
            foreach (var (k, v) in tx.Members())
            {
                if (v.ValueKind != JsonValueKind.String) { Error($"$.texts.{k}", "should be text in quotes"); continue; }
                if (!Rules.DefaultTexts.Any(d => d.key.Equals(k, StringComparison.OrdinalIgnoreCase))) Warn($"$.texts.{k}", $"not a text the engine shows{Nearest(k, Rules.DefaultTexts.Select(d => d.key))} (`viewwor list texts` prints them all)");
                Rules.Texts[k] = v.GetString();
            }
        }

        var arenaNodes = R.Objs("arenas");
        if (arenaNodes.Count > 0)
        {
            var builtin = Arenas.All; var list = new List<Func<Arena>>(); var ids = new List<string>();
            foreach (var a in arenaNodes) { list.Add(ArenaOf(a, builtin, ids.Count)); ids.Add(a.Str("id") ?? ""); a.Done(); }
            Arenas.All = list.ToArray();
        }
        else if (R.Has("arenas") && R.Raw("arenas")?.ValueKind == JsonValueKind.Array) Warn("$.arenas", "is empty: the built-in game's five arenas are used");

        // the game's opening: its own slides, or none (the built-in story is the built-in game's)
        Story.Slides.Clear();
        int si = 0;
        foreach (var s in R.Objs("story")) { if (SlideOf(s, si++) is { } sl) Story.Slides.Add(sl); s.Done(); }
        R.Done();

        if (HasModels) KitChar.Enabled = true;
        Scripts.LoadFrom(dir, code);
        foreach (var n in Scripts.Notes) if (n.Contains("not found") || n.Contains("not loaded") || n.Contains("has not been built") || n.Contains("another version") || n.Contains("no class")) Warn("$.code", n[6..]);
        Rules.Keep();
        CheckRules("$.rules", null);
    }
    public static float HeroHP = -1;
    static string Plain(string jsonMessage) { int i = jsonMessage.IndexOf(" LineNumber:", StringComparison.Ordinal); return i > 0 ? jsonMessage[..i] : jsonMessage; }

    /// <summary>A model path of the game.json: null (and a report) when the file is not there.</summary>
    static string Model(Node n, string key, bool character, string given = null, string path = null)
    {
        string rel = given ?? n.Str(key); if (rel == null) return null;
        path ??= n.Path + "." + key;
        string full = Resolve(rel);
        if (!File.Exists(full)) { Error(path, $"file not found: {rel}" + (character ? " (the built-in body is drawn instead)" : " (left out)")); return null; }
        bool glb = rel.EndsWith(".glb", StringComparison.OrdinalIgnoreCase);
        if (character && !glb) { Error(path, $"{rel}: a character has to be a binary glTF (.glb) - export it from Blender as \"glTF Binary\""); return null; }
        if (!character && !glb && !rel.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase)) { Error(path, $"{rel}: a prop has to be a .glb or .gltf file"); return null; }
        if (character) HasModels = true;
        rel = rel.Replace('\\', '/');
        if (!Models.Exists(m => m.rel == rel)) Models.Add((full, rel, character));
        return rel;
    }

    // ---------------------------------------------------------------- looks
    static readonly FieldInfo[] lookFields = typeof(Look).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.Name != "Kit").ToArray();
    public static IEnumerable<(string name, string type)> LookFields => lookFields.Select(f => (char.ToLowerInvariant(f.Name[0]) + f.Name[1..], f.FieldType == typeof(Color) ? "colour" : f.FieldType == typeof(bool) ? "true/false" : "number"));
    /// <summary>"look": the built-in body's colours and clothes, by the names of <see cref="Look"/>'s fields.</summary>
    static Action<Look> LookOf(Node n)
    {
        if (n == null) return null;
        var sets = new List<Action<Look>>();
        foreach (var (name, _) in n.Members().ToList())
        {
            var f = lookFields.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (f == null) { n.Has(name); Warn($"{n.Path}.{name}", $"not a part of a look{Nearest(name, lookFields.Select(x => x.Name))} (`viewwor list looks` prints them)"); continue; }
            object val = f.FieldType == typeof(Color) ? n.Col(name) : f.FieldType == typeof(bool) ? n.Bool(name, false) : f.FieldType == typeof(int) ? (int)n.Num(name, 0) : n.Num(name, 1);
            if (val != null) sets.Add(l => f.SetValue(l, val));
        }
        return sets.Count == 0 ? null : l => { foreach (var s in sets) s(l); };
    }

    // ---------------------------------------------------------------- moves
    static readonly FieldInfo[] moveFields = typeof(AttackDef).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.Name != "Kind").ToArray();
    public static IEnumerable<(string name, AttackDef def)> AllMoves => typeof(AttackDef).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(AttackDef)).Select(f => (f.Name, (AttackDef)f.GetValue(null)));
    public static IEnumerable<string> MoveFieldNames => moveFields.Select(f => char.ToLowerInvariant(f.Name[0]) + f.Name[1..]);
    static AttackDef MoveNamed(string name) => AllMoves.FirstOrDefault(m => m.name.Equals(name, StringComparison.OrdinalIgnoreCase)).def;
    /// <summary>"moves": the numbers of a blow the engine has (its clip and its motion stay the engine's).</summary>
    static void Move(string name, Node n)
    {
        var def = MoveNamed(name);
        if (def == null) { Error(n.Path, $"no move called {name}{Nearest(name, AllMoves.Select(m => m.name))} (`viewwor list moves` prints them)"); return; }
        if (!n.IsObject) { Error(n.Path, "should be an object in braces { }"); return; }
        foreach (var (key, _) in n.Members().ToList())
        {
            var f = moveFields.FirstOrDefault(x => x.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (f == null) { n.Has(key); Warn($"{n.Path}.{key}", $"not a number of a move{Nearest(key, moveFields.Select(x => x.Name))} (known: {string.Join(", ", MoveFieldNames)})"); continue; }
            if (f.FieldType == typeof(float)) f.SetValue(def, n.Num(key, (float)f.GetValue(def), key.Equals("lunge", StringComparison.OrdinalIgnoreCase) ? -20 : 0, 1000));
            else if (f.FieldType == typeof(bool)) f.SetValue(def, n.Bool(key, (bool)f.GetValue(def)));
            else if (f.FieldType == typeof(string)) f.SetValue(def, n.Str(key) ?? (string)f.GetValue(def));
            else if (f.FieldType == typeof(int)) f.SetValue(def, (int)n.Num(key, (int)f.GetValue(def), -1, 1));
            else if (f.FieldType == typeof(Zone)) { if (n.Word<Zone>(key) is { } z) f.SetValue(def, z); }
        }
        if (def.Startup + def.Active + def.Recovery < 0.05f) Error(n.Path, "startup + active + recovery is under 0.05 s: the blow would be over before it is seen");
    }

    // ---------------------------------------------------------------- enemies
    /// <summary>The numbers and names of a kind of enemy (also the boss's: "boss" takes the same keys).</summary>
    static void EnemyStats(Node n, EnemyDef d, bool withModels)
    {
        if (withModels)
        {
            n.Has("base");
            var ms = new List<string>();
            foreach (var (m, mp) in n.Strs("models")) if (Model(n, null, true, m, mp) is { } ok) ms.Add(ok);
            if (Model(n, "model", true) is { } one) ms.Add(one);
            if (ms.Count > 0) d.Models = ms.ToArray();
            if (n.Str("name") is { } nm) d.Title = nm;
            if (LookOf(n.Obj("look")) is { } dress) d.Dress = dress;
        }
        d.HP = n.Num("hp", d.HP, 1, 100000); d.Speed = n.Num("speed", d.Speed, 0.2f, 12); d.Scale = n.Num("scale", d.Scale, 0.6f, 1.6f);
        d.Balance = n.Num("balance", d.Balance, 1, 100000); d.Resist = n.Num("resist", d.Resist, 0, 0.95f); d.Armor = n.Num("armor", d.Armor, 0, 1000);
        d.Block = n.Num("block", d.Block, 0, 1);
        if (n.Nums("cooldown", 2) is { } cd) { d.CdMin = MathF.Min(cd[0], cd[1]); d.CdMax = MathF.Max(cd[0], cd[1]); }
        if (n.Nums("ring", 2) is { } rg) { d.RingMin = MathF.Min(rg[0], rg[1]); d.RingMax = MathF.Max(rg[0], rg[1]); }
        if (n.Nums("nerve", 2) is { } nv) d.Nerve = (Math.Clamp(MathF.Min(nv[0], nv[1]), 0, 1), Math.Clamp(MathF.Max(nv[0], nv[1]), 0, 1));
        if (n.Raw("attacks") is { } at)
        {
            var list = new List<(AttackDef, int)>();
            void Add(string name, int w, string path)
            {
                var m = MoveNamed(name);
                if (m == null) Error(path, $"no move called {name}{Nearest(name, AllMoves.Select(x => x.name))} (`viewwor list moves` prints them)");
                else if (w > 0) list.Add((m, w));
            }
            if (at.ValueKind == JsonValueKind.Object) foreach (var p in at.EnumerateObject()) { if (p.Value.ValueKind == JsonValueKind.Number) Add(p.Name, p.Value.GetInt32(), $"{n.Path}.attacks.{p.Name}"); else Error($"{n.Path}.attacks.{p.Name}", "should be a whole number: how often he picks this move against the others"); }
            else if (at.ValueKind == JsonValueKind.Array) { int i = 0; foreach (var x in at.EnumerateArray()) { if (x.ValueKind == JsonValueKind.String) Add(x.GetString(), 1, $"{n.Path}.attacks[{i}]"); else Error($"{n.Path}.attacks[{i}]", "should be a move's name"); i++; } }
            else Error(n.Path + ".attacks", "should be { \"EPunch\": 3, \"EKick\": 1 } (a move and how often) or a list of move names");
            if (list.Count > 0) d.Attacks = list.ToArray(); else if (at.ValueKind is JsonValueKind.Object or JsonValueKind.Array) Error(n.Path + ".attacks", "no usable move: he keeps the moves of his kind");
        }
        if (n.Has("weapons"))
        {
            var ws = new List<ItemKind>();
            foreach (var (w, wp) in n.Strs("weapons")) if (Enum.TryParse<ItemKind>(w, true, out var ik) && !int.TryParse(w, out _)) ws.Add(ik); else Error(wp, $"\"{w}\" is not an item{Nearest(w, Enum.GetNames<ItemKind>())} (items: {string.Join(", ", Enum.GetNames<ItemKind>())})");
            d.Weapons = ws.Count > 0 ? ws.ToArray() : null;
        }
        if (n.Has("taunts")) d.Taunts = n.Strs("taunts").Select(x => x.s).ToArray() is { Length: > 0 } t ? t : null;
        if (n.Has("downLines")) d.DownLines = n.Strs("downLines").Select(x => x.s).ToArray() is { Length: > 0 } t2 ? t2 : null;
    }
    static EnemyDef KindNamed(string name, string path, bool roster = false)
    {
        var d = EnemyDef.Get(name);
        if (d == null) { Error(path, $"no kind of enemy called {name}{Nearest(name ?? "", EnemyDef.Named.Keys)} (kinds: {string.Join(", ", EnemyDef.Named.Keys)})"); return null; }
        if (roster && d == EnemyDef.All[EKind.Vicky]) { Error(path, "Vicky is the boss: he is not part of a roster (a kind of your own with \"base\": \"Vicky\" can be)"); return null; }
        return d;
    }

    // ---------------------------------------------------------------- rules
    static float[] Per(Node n, string k, float min, float max)
    {
        if (n.Raw(k) is not { } v) return null;
        if (v.ValueKind == JsonValueKind.Number) { float f = n.Num(k, 0, min, max); return new[] { f, f, f }; }
        return n.Nums(k, 3) is { } a ? a.Select(x => Math.Clamp(x, min, max)).ToArray() : null;      // (Nums reports a wrong shape)
    }
    /// <summary>"rules" (the game's, or one arena's): what applying them does, or null when nothing was set.</summary>
    static Action RulesOf(Node n)
    {
        var sets = new List<Action>();
        if (n.Word<WinBy>("win") is { } win)
        {
            sets.Add(() => Rules.Win = win);
            // what goes with a way of winning, unless said otherwise below
            if (win != WinBy.Boss) sets.Add(() => Rules.Boss = false);
            if (win == WinBy.Survive) sets.Add(() => { Rules.OnTimeUp = TimeUp.Victory; Rules.Endless = true; });
            else if (win != WinBy.Boss) sets.Add(() => { if (Rules.OnTimeUp == TimeUp.Master) Rules.OnTimeUp = TimeUp.Defeat; });
            if (win is WinBy.Collect or WinBy.Reach or WinBy.Script && !n.Has("clock")) sets.Add(() => Rules.Clock = new float[] { 0, 0, 0 });
        }
        if (n.Has("boss")) { bool b = n.Bool("boss", true); sets.Add(() => Rules.Boss = b); }
        if (Per(n, "clock", 0, 36000) is { } clock) sets.Add(() => Rules.Clock = clock);
        if (n.Word<TimeUp>("timeUp") is { } tu) sets.Add(() => Rules.OnTimeUp = tu);
        if (Per(n, "enemyDamage", 0, 100) is { } ed) sets.Add(() => Rules.EnemyDamage = ed);
        if (Per(n, "heroDamage", 0, 100) is { } hd) sets.Add(() => Rules.HeroDamage = hd);
        if (Per(n, "enemyHP", 0.01f, 100) is { } eh) sets.Add(() => Rules.EnemyHP = eh);
        if (Per(n, "attackers", 1, 12) is { } atk) sets.Add(() => Rules.Attackers = atk.Select(x => (int)x).ToArray());
        if (Per(n, "active", 1, 16) is { } act) sets.Add(() => Rules.Active = act.Select(x => (int)x).ToArray());
        if (Per(n, "aggression", 0.1f, 5) is { } ag) sets.Add(() => Rules.Aggression = ag);
        if (n.Has("reinforcements"))
        {
            var who = n.Strs("reinforcements").Select(x => KindNamed(x.s, x.path, true)).Where(x => x != null).ToArray();
            sets.Add(() => Rules.Reinforcements = who);
        }
        if (n.Has("endless")) { bool b = n.Bool("endless", false); sets.Add(() => Rules.Endless = b); }
        if (n.Has("heroAttacks")) { bool b = n.Bool("heroAttacks", true); sets.Add(() => Rules.HeroAttacks = b); }
        if (n.Word<Caught>("caught") is { } cg) sets.Add(() => Rules.OnCaught = cg);
        return sets.Count == 0 ? null : () => { foreach (var s in sets) s(); };
    }
    public static void CheckArena(string path, Arena a) => CheckRules(path, a);
    /// <summary>Rules that cannot be won, as they stand now (the game's own, or one arena's after its changes).</summary>
    static void CheckRules(string path, Arena a)
    {
        if (Rules.Win == WinBy.Survive && Rules.Clock.All(c => c <= 0)) Error(path, "\"win\": \"survive\" needs a clock to run out: set \"clock\" to a number of seconds");
        if (Rules.OnTimeUp == TimeUp.Victory && Rules.Win != WinBy.Survive && Rules.Clock.Any(c => c > 0)) Warn(path, "\"timeUp\": \"victory\" - the game is won by waiting, whatever \"win\" says");
        if (a == null) return;
        bool men = a.Roster.Length > 0 || a.Guards.Count > 0;
        if (Rules.Win == WinBy.Gang && !men) Error(path, "\"win\": \"gang\" with nobody to beat: give the arena a \"roster\" or \"guards\"");
        if (Rules.Win == WinBy.Collect && a.Pickups.Count == 0) Error(path, "\"win\": \"collect\" with nothing to pick up: give the arena \"pickups\"");
        if (Rules.Win == WinBy.Reach && a.Goal == null) Error(path, "\"win\": \"reach\" with nowhere to get to: give the arena a \"goal\"");
        if (Rules.Win == WinBy.Script && Scripts.All.Count == 0) Error(path, "\"win\": \"script\" but the game has no code loaded: nothing can ever win it");
        if (Rules.Win == WinBy.Boss && !Rules.Boss) Error(path, "\"win\": \"boss\" with \"boss\": false: there is nobody to beat at the end");
        if (Rules.Endless && Rules.Win == WinBy.Gang) Error(path, "\"endless\": true with \"win\": \"gang\": the gang never runs out");
        if (!Rules.HeroAttacks && Rules.Win is WinBy.Boss or WinBy.Gang) Error(path, "\"heroAttacks\": false with a game won by beating men: it cannot be won");
        if (Rules.OnTimeUp == TimeUp.Master && Rules.Clock.Any(c => c > 0) && Rules.Win is WinBy.Collect or WinBy.Reach && !a.HasWalls) { }
    }

    // ---------------------------------------------------------------- arenas
    static int BaseIndex(Node a, int builtinCount)
    {
        if (a.Raw("base") is not { } b) { a.Has("base"); return a.Has("size") || a.Has("walls") || a.Has("floor") ? 5 : 0; }
        if (b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out int i)) { if (i < 0 || i >= builtinCount) { Error(a.Path + ".base", $"{i} is not a built-in arena (0-{builtinCount - 1}: {string.Join(", ", BaseNames.Take(builtinCount))}; or \"empty\")"); return 0; } return i; }
        if (b.ValueKind == JsonValueKind.String)
        {
            int k = Array.FindIndex(BaseNames, x => x.Equals(b.GetString(), StringComparison.OrdinalIgnoreCase));
            if (k >= 0) return k;
            Error(a.Path + ".base", $"\"{b.GetString()}\" is not a built-in arena{Nearest(b.GetString(), BaseNames)} ({string.Join(", ", BaseNames)})"); return 0;
        }
        Error(a.Path + ".base", "should be a number 0-4 or a name: " + string.Join(", ", BaseNames)); return 0;
    }

    /// <summary>One entry of "arenas", read into the steps that build it (replayed each time its fight starts).</summary>
    static Func<Arena> ArenaOf(Node a, Func<Arena>[] builtin, int index)
    {
        int bi = BaseIndex(a, builtin.Length);
        bool empty = bi == 5;
        var steps = new List<Action<Arena>>();
        string id = a.Str("id"), name = a.Str("name"), place = a.Str("place"), blurb = a.Str("blurb"), objective = a.Str("objective");
        var features = a.Has("features") ? a.Strs("features").Select(x => x.s).ToArray() : null;
        var accent = a.Col("accent");
        steps.Add(ar =>
        {
            if (id != null) ar.Id = id; else if (empty) ar.Id = "arena" + index;
            if (name != null) ar.Name = name; if (place != null) ar.Place = place; if (blurb != null) ar.Blurb = blurb;
            if (features != null) ar.Features = features; if (accent is { } ac) ar.Accent = ac; if (objective != null) ar.Objective = objective;
        });

        // ---- the ground it stands on
        float[] size = a.Nums("size", 2);
        if (size != null && (size[0] < 6 || size[1] < 6 || size[0] > 120 || size[1] > 120)) { Error(a.Path + ".size", "an arena is 6 to 120 metres each way: [width, depth]"); size = null; }
        if (size != null && !empty) Warn(a.Path + ".size", "changes the edge of a built-in arena, but its walls stay where they were drawn: use \"base\": \"empty\" for a size of your own");
        var floor = a.Obj("floor"); int? surf = null; Color? floorCol = null;
        if (floor != null)
        {
            if (floor.Str("surface") is { } sn) { int k = Array.FindIndex(Surfaces, x => x.name.Equals(sn, StringComparison.OrdinalIgnoreCase)); if (k >= 0) surf = Surfaces[k].id; else Error(floor.Path + ".surface", $"\"{sn}\" is not a surface{Nearest(sn, Surfaces.Select(x => x.name))} ({string.Join(", ", Surfaces.Select(x => x.name))})"); }
            floorCol = floor.Col("color"); floor.Done();
        }
        var walls = a.Obj("walls"); int wallStyle = 1; float? wallH = null; Color? wallCol = null;
        if (walls != null)
        {
            if (!empty) Warn(walls.Path, "only an arena with \"base\": \"empty\" has its walls built from this");
            if (walls.Str("style") is { } ws) { int k = Array.FindIndex(WallStyles, x => x.name.Equals(ws, StringComparison.OrdinalIgnoreCase)); if (k >= 0) wallStyle = k; else Error(walls.Path + ".style", $"\"{ws}\" is not a kind of wall{Nearest(ws, WallStyles.Select(x => x.name))} ({string.Join(", ", WallStyles.Select(x => x.name))})"); }
            if (walls.Has("height")) wallH = walls.Num("height", 3, 0.5f, 20);
            wallCol = walls.Col("color"); walls.Done();
        }
        bool clear = a.Bool("clear", false);
        if (clear && empty) Warn(a.Path + ".clear", "an empty arena has nothing to clear");
        steps.Add(ar =>
        {
            if (clear) { ar.Props.RemoveAll(p => !p.IsWall); ar.ItemSpawns.Clear(); ar.Backdrop = null; }
            if (size != null) { ar.MinX = -size[0] / 2; ar.MaxX = size[0] / 2; ar.MinZ = -size[1] / 2; ar.MaxZ = size[1] / 2; }
            if (surf is { } s) ar.FloorSurf = s; if (floorCol is { } fc) ar.FloorCol = fc;
            if (!empty) return;
            float w = ar.MaxX - ar.MinX, d = ar.MaxZ - ar.MinZ;
            var st = WallStyles[wallStyle]; float h = wallH ?? st.height; var col = wallCol ?? st.col;
            ar.WallHeight = MathF.Min(h, 3f);
            if (st.art == null) { ar.Walled = new[] { false, false, false, false }; ar.HasWalls = false; }
            else
            {
                float off = 0.6f;
                ar.Wall(new Vector3(0, 0, ar.MaxZ + off), new Vector3(w + 1.6f, h, st.thick), st.art, Vector3.UnitZ, col);
                ar.Wall(new Vector3(0, 0, ar.MinZ - off), new Vector3(w + 1.6f, h, st.thick), st.art, -Vector3.UnitZ, col);
                ar.Wall(new Vector3(ar.MinX - off, 0, 0), new Vector3(d + 1.6f, h, st.thick), st.art, -Vector3.UnitX, col, 90);
                ar.Wall(new Vector3(ar.MaxX + off, 0, 0), new Vector3(d + 1.6f, h, st.thick), st.art, Vector3.UnitX, col, 90);
            }
            // where things are until the game.json says otherwise
            ar.HeroStart = new Vector3(0, 0, ar.MinZ + d * 0.25f); ar.VickySpot = new Vector3(0, 0, ar.MaxZ - 2.5f);
            ar.MasterFrom = new Vector3(ar.MinX - 3, 0, 0); ar.MasterTo = new Vector3(ar.MinX + 3, 0, 0);
            ar.Entrances.Add((new Vector3(ar.MinX - 3, 0, 0), new Vector3(ar.MinX + 3, 0, 0)));
            ar.Entrances.Add((new Vector3(ar.MaxX + 3, 0, 0), new Vector3(ar.MaxX - 3, 0, 0)));
        });

        // ---- the light
        if (a.Obj("light") is { } li)
        {
            string preset = li.Str("preset");
            if (preset != null && !LightPresets.Contains(preset.ToLowerInvariant())) { Error(li.Path + ".preset", $"\"{preset}\" is not a light{Nearest(preset, LightPresets)} ({string.Join(", ", LightPresets)})"); preset = null; }
            Color? skyTop = li.Col("skyTop"), skyBottom = li.Col("skyBottom"); Vector3? sunDir = null; Color? sunCol = null; float? sunPow = null; Color? ambSky = null, ambGround = null, fog = null; float? fogD = null;
            if (li.Obj("sun") is { } sun) { sunDir = sun.Vec3("dir"); sunCol = sun.Col("color"); if (sun.Has("power")) sunPow = sun.Num("power", 1, 0, 5); sun.Done(); if (sunDir is { } sd && sd.Y >= 0) Warn(sun.Path + ".dir", "points up: the sun's light comes down (a negative middle number)"); }
            if (li.Obj("ambient") is { } amb) { ambSky = amb.Col("sky"); ambGround = amb.Col("ground"); amb.Done(); }
            if (li.Obj("fog") is { } fg) { fog = fg.Col("color"); if (fg.Has("density")) fogD = fg.Num("density", 0.01f, 0, 0.5f); fg.Done(); }
            var lamps = new List<PLight>();
            foreach (var l in li.Objs("lamps"))
            {
                if (l.Vec3("at") is { } at) lamps.Add(new PLight(at, l.Num("range", 10, 0.5f, 80), l.Col("color") ?? U.C(255, 205, 145), l.Num("power", 1.2f, 0, 10))); else Error(l.Path, "a lamp needs \"at\": [x, y, z]");
                l.Done();
            }
            if (lamps.Count > 8) Warn(li.Path + ".lamps", $"{lamps.Count} lamps: the shader lights with the 8 nearest the camera at most");
            li.Done();
            steps.Add(ar =>
            {
                var e = ar.Env;
                switch (preset?.ToLowerInvariant())
                {
                    case "day": e.SkyTop = U.C(90, 130, 190); e.SkyBottom = U.C(190, 205, 215); e.SunDir = Vector3.Normalize(new Vector3(-0.4f, -0.8f, -0.3f)); e.SunCol = U.C(255, 245, 230); e.SunPower = 1f; e.AmbSky = U.C(120, 130, 150); e.AmbGround = U.C(70, 60, 50); e.Fog = U.C(180, 190, 200); e.FogDensity = 0.008f; e.Lights.Clear(); break;
                    case "dusk": e.SkyTop = U.C(60, 60, 110); e.SkyBottom = U.C(235, 140, 90); e.SunDir = Vector3.Normalize(new Vector3(-0.8f, -0.35f, -0.3f)); e.SunCol = U.C(255, 170, 110); e.SunPower = 0.8f; e.AmbSky = U.C(110, 100, 130); e.AmbGround = U.C(70, 50, 45); e.Fog = U.C(200, 140, 110); e.FogDensity = 0.012f; e.Lights.Clear(); break;
                    case "night": e.SkyTop = U.C(8, 10, 22); e.SkyBottom = U.C(24, 28, 46); e.SunDir = Vector3.Normalize(new Vector3(0.3f, -0.9f, 0.2f)); e.SunCol = U.C(140, 160, 210); e.SunPower = 0.28f; e.AmbSky = U.C(60, 68, 96); e.AmbGround = U.C(36, 34, 40); e.Fog = U.C(16, 18, 30); e.FogDensity = 0.02f; e.Lights.Clear(); break;
                    case "indoor": e.SkyTop = U.C(10, 10, 14); e.SkyBottom = U.C(28, 26, 30); e.SunDir = Vector3.Normalize(new Vector3(0.25f, -1f, 0.15f)); e.SunCol = U.C(150, 150, 165); e.SunPower = 0.32f; e.AmbSky = U.C(92, 92, 104); e.AmbGround = U.C(56, 50, 44); e.Fog = U.C(20, 20, 24); e.FogDensity = 0.02f; e.Lights.Clear(); break;
                }
                if (skyTop is { } a1) e.SkyTop = a1; if (skyBottom is { } a2) e.SkyBottom = a2;
                if (sunDir is { } a3 && a3.LengthSquared() > 1e-6f) e.SunDir = Vector3.Normalize(a3); if (sunCol is { } a4) e.SunCol = a4; if (sunPow is { } a5) e.SunPower = a5;
                if (ambSky is { } a6) e.AmbSky = a6; if (ambGround is { } a7) e.AmbGround = a7; if (fog is { } a8) e.Fog = a8; if (fogD is { } a9) e.FogDensity = a9;
                if (lamps.Count > 0) { e.Lights.Clear(); e.Lights.AddRange(lamps); }
            });
        }

        // ---- who and where
        Vector3? heroStart = a.Spot("heroStart"), bossSpot = a.Spot("bossSpot");
        EnemyDef boss = a.Str("boss") is { } bn ? KindNamed(bn, a.Path + ".boss") : null;
        EnemyDef[] roster = null;
        if (a.Has("roster")) roster = a.Strs("roster").Select(x => KindNamed(x.s, x.path, true)).Where(x => x != null).ToArray();
        var entrances = new List<(Vector3, Vector3)>(); bool setEntrances = a.Has("entrances");
        foreach (var e in a.Objs("entrances")) { if (e.Spot("from") is { } ef && e.Spot("to") is { } et) entrances.Add((ef, et)); else Error(e.Path, "an entrance needs \"from\": [x, z] (outside) and \"to\": [x, z] (inside)"); e.Done(); }
        steps.Add(ar =>
        {
            if (heroStart is { } hs) ar.HeroStart = hs; if (bossSpot is { } bs) ar.VickySpot = bs; if (boss != null) ar.Boss = boss;
            if (roster != null) ar.Roster = roster; else if (empty) ar.Roster = Array.Empty<EnemyDef>();
            if (setEntrances) { ar.Entrances.Clear(); ar.Entrances.AddRange(entrances); }
        });

        // ---- what stands in it
        foreach (var p in a.Objs("props"))
        {
            var at = p.Spot("at"); float yaw = p.Num("yaw", 0); var sz = p.Nums("size", 3); var tint = p.Col("tint");
            string kind = p.Str("kind"); int variant = (int)p.Num("variant", 0, 0, 20);
            bool hasModel = p.Has("model");
            string model = hasModel ? Model(p, "model", false) : null;
            if (at == null) { if (!p.Has("at")) Error(p.Path, "a prop needs \"at\": [x, z]"); p.Done(); continue; }
            if (kind != null && hasModel) Warn(p.Path, "has both \"kind\" (a built-in prop) and \"model\" (a file): the model is drawn");
            if (kind == null && !hasModel) { Error(p.Path, "a prop needs \"kind\" (a built-in prop: `viewwor list props`) or \"model\" (a .glb file)"); p.Done(); continue; }
            if (hasModel)
            {
                bool solid = p.Bool("solid", true);
                p.Done();
                if (model == null) continue;
                var size3 = sz != null ? new Vector3(sz[0], sz[1], sz[2]) : new Vector3(1, 1, 1);
                if (solid && MathF.Abs(yaw % 90) > 0.01f) Warn(p.Path + ".yaw", "a solid prop stops bodies as a box square to the arena: with a yaw that is not a multiple of 90 the box and the picture differ");
                var pos = at.Value;
                steps.Add(ar =>
                {
                    void Art(Prop pp) { if (!Gfx.Prop(model, pp.Size, 0)) Gfx.Box(new Vector3(0, pp.Size.Y / 2, 0), pp.Size, U.C(140, 130, 120)); }
                    if (solid) ar.Solid(pos.X, pos.Z, size3, Art, yaw); else ar.Decor(pos.X, pos.Z, size3, Art, yaw);
                });
                continue;
            }
            var pt = PropTypes.FirstOrDefault(x => x.Name.Equals(kind, StringComparison.OrdinalIgnoreCase));
            if (pt == null) { Error(p.Path + ".kind", $"\"{kind}\" is not a built-in prop{Nearest(kind, PropTypes.Select(x => x.Name))} (`viewwor list props` prints them)"); p.AnyKeys(); continue; }
            ItemKind? drop = null; float chance = p.Num("dropChance", 1, 0, 1); int hp = (int)p.Num("hp", pt.HP, 1, 50);
            if (p.Str("drop") is { } dn) { if (Enum.TryParse<ItemKind>(dn, true, out var ik) && !int.TryParse(dn, out _)) drop = ik; else Error(p.Path + ".drop", $"\"{dn}\" is not an item{Nearest(dn, Enum.GetNames<ItemKind>())} ({string.Join(", ", Enum.GetNames<ItemKind>())})"); }
            if (drop != null && pt.Kind != PropKind.Breakable) Warn(p.Path + ".drop", $"a {pt.Name} does not break, so it never drops anything");
            bool? solidSet = p.Has("solid") ? p.Bool("solid", true) : null;
            p.Done();
            {
                var size3 = sz != null ? new Vector3(sz[0], sz[1], sz[2]) : pt.Size; var pos = at.Value;
                if (pt.Kind != PropKind.Decor && MathF.Abs(yaw % 90) > 0.01f && pt.Kind != PropKind.Barrel) Warn(p.Path + ".yaw", "a solid prop stops bodies as a box square to the arena: use a yaw that is a multiple of 90");
                steps.Add(ar =>
                {
                    Prop made;
                    switch (solidSet == false ? PropKind.Decor : pt.Kind)
                    {
                        case PropKind.Barrel: made = ar.Barrel(pos.X, pos.Z, tint ?? U.C(40, 80, 170), variant); break;
                        case PropKind.Breakable: made = ar.Breakable(pos.X, pos.Z, size3, pt.Art, hp, pt.Debris, drop, chance, pt.Sfx, yaw, tint ?? pt.Tint, variant); break;
                        case PropKind.Decor: made = ar.Decor(pos.X, pos.Z, size3, pt.Art, yaw, tint ?? pt.Tint, variant); break;
                        case PropKind.BrickPile: made = ar.Solid(pos.X, pos.Z, size3, pt.Art, yaw, tint ?? pt.Tint, variant); made.Kind = PropKind.BrickPile; break;
                        default: made = ar.Solid(pos.X, pos.Z, size3, pt.Art, yaw, tint ?? pt.Tint, variant); break;
                    }
                });
            }
        }
        foreach (var it in a.Objs("items"))
        {
            var at = it.Spot("at"); var ik = it.Word<ItemKind>("kind");
            if (at == null || ik == null) { if (!it.Has("at") || !it.Has("kind")) Error(it.Path, $"an item needs \"kind\" ({string.Join(", ", Enum.GetNames<ItemKind>())}) and \"at\": [x, z]"); }
            else steps.Add(ar => ar.ItemSpawns.Add((ik.Value, at.Value)));
            it.Done();
        }

        // ---- what makes it more than a fight
        foreach (var p in a.Objs("pickups"))
        {
            if (p.Spot("at") is { } at)
            {
                string pid = p.Str("id") ?? "", label = p.Str("label"), title = p.Str("title"), text = p.Str("text"); var col = p.Col("color"); float heal = p.Num("heal", 0, 0, 10000), rad = p.Num("radius", 0.7f, 0.2f, 5);
                steps.Add(ar => { var pk = new Pickup { Pos = at, Id = pid, Label = label, Title = title, Text = text, Heal = heal, Radius = rad }; if (col is { } c) pk.Color = c; else if (title != null || text != null) pk.Color = U.C(240, 236, 220); ar.Pickups.Add(pk); });
            }
            else if (!p.Has("at")) Error(p.Path, "a pickup needs \"at\": [x, z]");
            p.Done();
        }
        if (a.Obj("goal") is { } g)
        {
            if (g.Spot("at") is { } at) { float rad = g.Num("radius", 1.4f, 0.4f, 10); string label = g.Str("label"); var col = g.Col("color"); steps.Add(ar => { ar.Goal = new GoalZone { Pos = at, Radius = rad }; if (label != null) ar.Goal.Label = label; if (col is { } c) ar.Goal.Color = c; }); }
            else if (!g.Has("at")) Error(g.Path, "a goal needs \"at\": [x, z]");
            g.Done();
        }
        foreach (var h in a.Objs("hides"))
        {
            if (h.Spot("at") is { } at) { var hs = h.Nums("size", 2); steps.Add(ar => ar.Hides.Add(new HideSpot { Pos = at, HX = (hs?[0] ?? 2.4f) / 2, HZ = (hs?[1] ?? 2.4f) / 2 })); }
            else if (!h.Has("at")) Error(h.Path, "a hiding place needs \"at\": [x, z] (and can have \"size\": [width, depth])");
            h.Done();
        }
        foreach (var gd in a.Objs("guards"))
        {
            var kind = gd.Str("kind") is { } kn ? KindNamed(kn, gd.Path + ".kind") : EnemyDef.All[EKind.Thug];
            var route = new List<Vector3>();
            if (gd.Raw("route") is { ValueKind: JsonValueKind.Array } rt)
            {
                int i = 0;
                foreach (var pt in rt.EnumerateArray())
                {
                    if (pt.ValueKind == JsonValueKind.Array && pt.GetArrayLength() == 2 && pt.EnumerateArray().All(x => x.ValueKind == JsonValueKind.Number)) route.Add(new Vector3(pt[0].GetSingle(), 0, pt[1].GetSingle()));
                    else Error($"{gd.Path}.route[{i}]", "should be a spot: [x, z]");
                    i++;
                }
            }
            else if (gd.Spot("at") is { } one) route.Add(one);
            gd.Has("at");
            if (route.Count == 0) Error(gd.Path, "a guard needs \"route\": [[x, z], [x, z], ...] (the spots he walks between) or \"at\": [x, z] (where he stands)");
            var post = new GuardPost { Kind = kind ?? EnemyDef.All[EKind.Thug], Route = route.ToArray(), Speed = gd.Num("speed", 1.3f, 0.2f, 6), Pause = gd.Num("pause", 1.5f, 0, 60), Sight = gd.Num("sight", 7, 1, 40), Cone = gd.Num("cone", 38, 5, 180), Notice = gd.Num("notice", 1.2f, 0.05f, 30), Facing = gd.Has("facing") ? gd.Num("facing", 0) : float.NaN };
            gd.Done();
            if (route.Count > 0) steps.Add(ar => ar.Guards.Add(post));
        }
        int ti = 0;
        foreach (var t in a.Objs("triggers"))
        {
            var at = t.Spot("at"); string tid = t.Str("id") ?? "trigger" + ti; ti++;
            float rad = t.Num("radius", 1.5f, 0.3f, 30); bool once = t.Bool("once", true), needsAll = t.Bool("needsAll", false);
            var acts = new List<Action<Game>>();
            foreach (var d in t.Objs("do")) { if (ActionOf(d) is { } act) acts.Add(act); d.Done(); }
            if (at == null) { if (!t.Has("at")) Error(t.Path, "a trigger needs \"at\": [x, z]"); }
            else
            {
                if (acts.Count == 0 && Scripts.Project(Dir) == null) Warn(t.Path, "does nothing: give it \"do\": [ ... ] (or code that answers GameScript.Trigger)");
                steps.Add(ar => ar.Triggers.Add(new Trigger { Id = tid, Pos = at.Value, Radius = rad, Once = once, NeedsAll = needsAll, Do = gm => { foreach (var act in acts) act(gm); } }));
            }
            t.Done();
        }
        Action arenaRules = null;
        if (a.Obj("rules") is { } ru) { arenaRules = RulesOf(ru); ru.Done(); }
        var intro = new List<Story.Slide>(); int sn2 = 0;
        foreach (var s in a.Objs("story")) { if (SlideOf(s, sn2++, index) is { } sl) intro.Add(sl); s.Done(); }
        steps.Add(ar => { ar.ArenaRules = arenaRules; if (intro.Count > 0) ar.Intro = intro; });

        string apath = a.Path;
        return () =>
        {
            Arena arena = empty ? new Arena { Id = "arena" + index, Name = "ARENA " + (index + 1), FloorSurf = Gfx.Concrete } : builtin[bi]();
            if (empty) { arena.MinX = -12; arena.MaxX = 12; arena.MinZ = -9; arena.MaxZ = 9; }
            foreach (var s in steps) s(arena);
            return arena;
        };
    }

    /// <summary>One thing a trigger does: { "banner": ["TITLE", "line"] }, { "say": "..." }, { "text": "..." },
    /// { "spawn": ["Thug", "Runner"] }, { "win": true } or { "win": ["TITLE", "line"] }, { "lose": "why" }, { "sound": "bell" }.</summary>
    static Action<Game> ActionOf(Node d)
    {
        if (d.Has("banner")) { var b = d.Strs("banner"); string t = b.Count > 0 ? b[0].s : "", s = b.Count > 1 ? b[1].s : ""; return g => g.Banner(t, s, U.C(255, 220, 150), 3f); }
        if (d.Str("say") is { } say) return g => Fx.Say(g.Hero, say, 3f);
        if (d.Str("text") is { } text) return g => Fx.Text(g.Hero.Pos + new Vector3(0, 2.2f, 0), text, U.C(255, 235, 180), 20, 1.6f);
        if (d.Has("spawn")) { var who = d.Strs("spawn").Select(x => KindNamed(x.s, x.path, true)).Where(x => x != null).ToArray(); return g => { foreach (var k in who) g.SpawnEnemy(k); }; }
        if (d.Raw("win") is { } w) { d.Has("win"); if (w.ValueKind == JsonValueKind.Array) { var b = d.Strs("win"); string t = b.Count > 0 ? b[0].s : null, s = b.Count > 1 ? b[1].s : null; return g => g.Win(t, s); } return g => g.Win(); }
        if (d.Str("lose") is { } why) return g => g.Lose(why);
        if (d.Str("sound") is { } snd) return g => Sfx.Play(snd, 0.8f);
        Error(d.Path, "does nothing the engine knows: one of banner, say, text, spawn, win, lose, sound");
        d.AnyKeys(); return null;
    }

    // ---------------------------------------------------------------- story
    /// <summary>A story slide: its text, where it is, where the camera stands, who is in it and how they stand.</summary>
    static Story.Slide SlideOf(Node s, int n, int arenaDefault = 0)
    {
        string text = s.Str("text");
        if (text == null) { Error(s.Path, "a slide needs \"text\""); s.AnyKeys(); return null; }
        var sl = new Story.Slide { Text = text, Speaker = s.Str("speaker") ?? "", Arena = (int)s.Num("arena", arenaDefault, 0, 1000) };
        var cast = new List<(string who, Vector3 at, float yaw, Vector3? facing, Func<float, Pose> pose, float scale, string path)>();
        foreach (var c in s.Objs("cast"))
        {
            string who = c.Str("who") ?? "hero"; var at = c.Spot("at") ?? Vector3.Zero; string pn = c.Str("pose") ?? "relaxed";
            int pi = Array.FindIndex(Poses, x => x.name.Equals(pn, StringComparison.OrdinalIgnoreCase));
            if (pi < 0) { Error(c.Path + ".pose", $"\"{pn}\" is not a pose{Nearest(pn, Poses.Select(x => x.name))} ({string.Join(", ", Poses.Select(x => x.name))})"); pi = 0; }
            if (!Roles.Contains(who.ToLowerInvariant()) && EnemyDef.Get(who) == null) { Error(c.Path + ".who", $"\"{who}\" is neither a part ({string.Join(", ", Roles)}) nor a kind of enemy ({string.Join(", ", EnemyDef.Named.Keys)})"); c.AnyKeys(); continue; }
            cast.Add((who, at, c.Num("yaw", 0) * MathF.PI / 180f, c.Spot("facing"), Poses[pi].pose, c.Num("scale", 1, 0.5f, 2), c.Path));
            c.Done();
        }
        Vector3 centre = cast.Count > 0 ? cast.Aggregate(Vector3.Zero, (acc, c) => acc + c.at) / cast.Count : Vector3.Zero;
        sl.CamPos = centre + new Vector3(2.4f, 1.6f, -3.4f); sl.CamTarget = centre + new Vector3(0, 1.2f, 0);
        if (s.Obj("camera") is { } cam)
        {
            if (cam.Vec3("from") is { } cf) sl.CamPos = cf; if (cam.Vec3("at") is { } ca) sl.CamTarget = ca;
            sl.Fov = cam.Num("fov", 45, 10, 100); cam.Done();
        }
        sl.Cast = () =>
        {
            var list = new List<Actor>(); int k = 0;
            foreach (var (who, at, yaw, facing, pose, scale, _) in cast)
            {
                Look look = who.ToLowerInvariant() switch { "hero" => Looks.Hero(), "friend" => Looks.Kabir(), "boss" => Looks.Vicky(), "master" => Looks.Master(), _ => new Enemy(EnemyDef.Get(who), 40 + n * 7 + k).Look };
                var actor = new Actor(at, yaw, look, pose, scale * (EnemyDef.Get(who)?.Scale ?? 1));
                if (facing is { } f) actor.Facing(f);
                list.Add(actor); k++;
            }
            return list;
        };
        return sl;
    }

    // ================================================================== what the engine asks of the game
    /// <summary>The model and look a named part (hero, friend, boss, master) is drawn with in this game.</summary>
    public static Look Role(this Look l, string role)
    {
        if (!Active) return l;
        parts.TryGetValue(role, out var p);
        if (p?.Model != null) l.Kit = p.Model;
        else if (HasModels) l.Kit = null;       // a game with its own cast: a part it gives no model keeps the sculpted body, not the built-in game's actor
        p?.Dress?.Invoke(l);
        return l;
    }
    public static void Gang(Look l, EKind k, int seed)
    {
        if (!Active) return;
        var ms = EnemyDef.All[k].Models;
        if (ms.Length > 0) l.Kit = ms[Math.Abs(seed) % ms.Length];
        else if (HasModels) l.Kit = null;
    }
    public static string NameOf(string role, string fallback) => Active && parts.TryGetValue(role, out var p) && p.Name != null ? p.Name : fallback;
}
