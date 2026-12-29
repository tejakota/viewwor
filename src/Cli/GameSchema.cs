namespace Viewwor;

/// <summary>A JSON Schema of game.json, made from the same lists the reader checks against, so the two cannot drift:
/// an editor given it completes the keys and words and underlines the wrong ones (`viewwor schema`).</summary>
public static class GameSchema
{
    static Dictionary<string, object> O(params (string k, object v)[] p) => p.ToDictionary(x => x.k, x => x.v);
    static object Str(string d = null) => d == null ? O(("type", "string")) : O(("type", "string"), ("description", d));
    static object Num(string d = null, double? min = null, double? max = null) { var o = O(("type", "number")); if (d != null) o["description"] = d; if (min != null) o["minimum"] = min; if (max != null) o["maximum"] = max; return o; }
    static object Bool(string d = null) => d == null ? O(("type", "boolean")) : O(("type", "boolean"), ("description", d));
    static object Enum(IEnumerable<string> words, string d = null) { var o = O(("enum", words.ToArray())); if (d != null) o["description"] = d; return o; }
    static object Arr(object items, string d = null, int? n = null) { var o = O(("type", "array"), ("items", items)); if (d != null) o["description"] = d; if (n != null) { o["minItems"] = n; o["maxItems"] = n; } return o; }
    static object Obj(string d, params (string k, object v)[] props) { var o = O(("type", "object"), ("properties", props.ToDictionary(x => x.k, x => x.v)), ("additionalProperties", false)); if (d != null) o["description"] = d; return o; }
    static object Ref(string name) => O(("$ref", "#/$defs/" + name));
    static readonly object Spot = Arr(O(("type", "number")), "[x, z] in metres from the arena's centre", 2);
    static readonly object Vec3 = Arr(O(("type", "number")), "[x, y, z] in metres", 3);
    static readonly object Color = O(("description", "[r, g, b] with numbers 0-255, or \"#rrggbb\""), ("oneOf", new object[] { Arr(O(("type", "number"), ("minimum", 0), ("maximum", 255)), null, 3), O(("type", "string"), ("pattern", "^#[0-9a-fA-F]{6}$")) }));
    static object Per(string d) => O(("description", d + " - one number, or [easy, normal, hard]"), ("oneOf", new object[] { O(("type", "number")), Arr(O(("type", "number")), null, 3) }));

    public static Dictionary<string, object> Build()
    {
        var kinds = EnemyDef.Named.Keys.ToArray(); var builtin = System.Enum.GetNames<EKind>();
        var moves = GameDef.AllMoves.Select(m => m.name).ToArray(); var items = System.Enum.GetNames<ItemKind>();
        var look = O(("type", "object"), ("description", "the built-in body's colours and clothes"), ("additionalProperties", false),
            ("properties", GameDef.LookFields.ToDictionary(f => f.name, f => f.type == "colour" ? Color : f.type == "true/false" ? Bool() : Num())));
        var stats = new (string, object)[]
        {
            ("name", Str("shown on screen")), ("model", Str("a rigged humanoid .glb")), ("look", Ref("look")),
            ("hp", Num("health", 1)), ("speed", Num("metres a second", 0.2, 12)), ("scale", Num("size against the hero", 0.6, 1.6)), ("balance", Num("how much it takes to knock him down", 1)),
            ("resist", Num("share of balance damage shrugged off", 0, 0.95)), ("armor", Num("blows weaker than this do not stagger him", 0)), ("block", Num("chance he blocks a blow he sees coming", 0, 1)),
            ("cooldown", Arr(O(("type", "number")), "seconds between his attacks: [least, most]", 2)), ("ring", Arr(O(("type", "number")), "how far off he circles: [least, most] metres", 2)),
            ("nerve", Arr(O(("type", "number")), "how readily he closes in, 0-1: [least, most]", 2)),
            ("attacks", O(("description", "the moves he throws and how often: { \"EPunch\": 3, \"EKick\": 1 }, or a list of names"), ("oneOf", new object[] { O(("type", "object"), ("propertyNames", Enum(moves)), ("additionalProperties", O(("type", "integer"), ("minimum", 0)))), Arr(Enum(moves)) }))),
            ("weapons", Arr(Enum(items), "what he may come in holding")), ("taunts", Arr(Str(), "what he shouts across the arena")), ("downLines", Arr(Str(), "what he says over the hero when he is down")),
        };
        var rules = Obj("what wins and loses, and how hard it is",
            ("win", Enum(System.Enum.GetNames<WinBy>().Select(x => x.ToLowerInvariant()))), ("boss", Bool()), ("clock", Per("seconds on the clock; 0 = none")),
            ("timeUp", Enum(System.Enum.GetNames<TimeUp>().Select(x => x.ToLowerInvariant()))), ("enemyDamage", Per("scales the enemies' blows")), ("heroDamage", Per("scales the hero's blows")),
            ("enemyHP", Per("scales the enemies' health")), ("attackers", Per("how many may attack at once")), ("active", Per("how many are in the arena at once")), ("aggression", Per("how readily they attack")),
            ("reinforcements", Arr(Enum(kinds))), ("endless", Bool()), ("heroAttacks", Bool()), ("caught", Enum(System.Enum.GetNames<Caught>().Select(x => x.ToLowerInvariant()))));
        var slide = Obj("a story slide", ("text", Str()), ("speaker", Str()), ("arena", Num("which of the game's arenas it is set in (0 = the first)", 0)),
            ("camera", Obj(null, ("from", Vec3), ("at", Vec3), ("fov", Num(null, 10, 100)))),
            ("cast", Arr(Obj(null, ("who", Enum(GameDef.Roles.Concat(kinds))), ("at", Spot), ("yaw", Num("degrees")), ("facing", Spot), ("pose", Enum(GameDef.Poses.Select(p => p.name))), ("scale", Num(null, 0.5, 2))))));
        var action = O(("type", "object"), ("description", "one thing a trigger does"), ("minProperties", 1), ("maxProperties", 1), ("additionalProperties", false), ("properties", O(
            ("banner", Arr(Str(), "[\"TITLE\", \"line under it\"]")), ("say", Str("the hero says it")), ("text", Str("floats over the hero")), ("spawn", Arr(Enum(kinds), "these come in through the entrances")),
            ("win", O(("oneOf", new object[] { Bool(), Arr(Str()) }))), ("lose", Str("the game is lost; the text is the reason shown")), ("sound", Str("a sound's name: bell, ding, whoosh ...")))));
        var arena = Obj("where it happens",
            ("base", O(("description", "a built-in arena to start from (0-4 or its name), or \"empty\" for one built from nothing"), ("oneOf", new object[] { O(("type", "integer"), ("minimum", 0), ("maximum", 4)), Enum(GameDef.BaseNames) }))),
            ("id", Str("a short name records are kept under")), ("name", Str()), ("place", Str()), ("blurb", Str()), ("objective", Str("what the player is told to do")), ("features", Arr(Str())), ("accent", Color),
            ("size", Arr(O(("type", "number"), ("minimum", 6), ("maximum", 120)), "[width, depth] in metres", 2)), ("clear", Bool("remove the base arena's own props and items")),
            ("floor", Obj(null, ("surface", Enum(GameDef.Surfaces.Select(s => s.name))), ("color", Color))),
            ("walls", Obj("the edge of an empty arena", ("style", Enum(GameDef.WallStyles.Select(w => w.name))), ("height", Num(null, 0.5, 20)), ("color", Color))),
            ("light", Obj(null, ("preset", Enum(GameDef.LightPresets)), ("skyTop", Color), ("skyBottom", Color), ("sun", Obj(null, ("dir", Vec3), ("color", Color), ("power", Num(null, 0, 5)))),
                ("ambient", Obj(null, ("sky", Color), ("ground", Color))), ("fog", Obj(null, ("color", Color), ("density", Num(null, 0, 0.5)))),
                ("lamps", Arr(Obj(null, ("at", Vec3), ("range", Num()), ("color", Color), ("power", Num())))))),
            ("heroStart", Spot), ("bossSpot", Spot), ("boss", Enum(kinds, "the kind of enemy who is the boss here")),
            ("roster", Arr(Enum(kinds), "who is fought, in the order they come in")), ("entrances", Arr(Obj(null, ("from", Spot), ("to", Spot)))),
            ("props", Arr(Obj("a built-in prop (\"kind\") or a model of your own (\"model\")", ("kind", Enum(GameDef.PropTypes.Select(p => p.Name))), ("model", Str("a .glb or .gltf file")), ("at", Spot), ("yaw", Num("degrees")),
                ("size", Arr(O(("type", "number")), "[width, height, depth]", 3)), ("solid", Bool()), ("tint", Color), ("variant", Num()), ("hp", Num()), ("drop", Enum(items)), ("dropChance", Num(null, 0, 1))))),
            ("items", Arr(Obj(null, ("kind", Enum(items)), ("at", Spot)))),
            ("pickups", Arr(Obj("something to pick up; with a title or text it is a clue", ("at", Spot), ("id", Str()), ("label", Str()), ("title", Str()), ("text", Str()), ("color", Color), ("heal", Num()), ("radius", Num())))),
            ("goal", Obj("the place to get to", ("at", Spot), ("radius", Num()), ("label", Str()), ("color", Color))),
            ("hides", Arr(Obj("a place guards cannot see into", ("at", Spot), ("size", Arr(O(("type", "number")), "[width, depth]", 2))))),
            ("guards", Arr(Obj("a man who walks a route and watches", ("kind", Enum(kinds)), ("route", Arr(Spot)), ("at", Spot), ("speed", Num()), ("pause", Num("seconds at each spot")), ("sight", Num("metres")), ("cone", Num("half the width of what he sees, degrees")), ("notice", Num("seconds of seeing before he is sure")), ("facing", Num("degrees, for one who stands"))))),
            ("triggers", Arr(Obj("a spot that does something when the hero walks into it", ("id", Str()), ("at", Spot), ("radius", Num()), ("once", Bool()), ("needsAll", Bool("only once everything is picked up")), ("do", Arr(Ref("action")))))),
            ("rules", Ref("rules")), ("story", Arr(Ref("slide"), "slides shown before this arena")));
        var enemy = O(("type", "object"), ("additionalProperties", false), ("properties", stats.Concat(new (string, object)[] { ("base", Enum(builtin, "the built-in kind a kind of your own fights as")), ("models", Arr(Str(), "character files shared out among his men")) }).ToDictionary(x => x.Item1, x => x.Item2)));
        var part = Obj("a named part", ("name", Str()), ("model", Str("a rigged humanoid .glb")), ("look", Ref("look")));
        var move = O(("type", "object"), ("additionalProperties", false), ("properties", GameDef.MoveFieldNames.ToDictionary(n => n, n => n == "zone" ? Enum(new[] { "head", "body", "legs" }) : n is "onlyDowned" or "unblockable" or "usesWeapon" or "grab" ? Bool() : n is "name" or "sfx" ? Str() : Num())));
        return O(
            ("$schema", "https://json-schema.org/draft/2020-12/schema"), ("title", "viewwor game.json"), ("type", "object"), ("additionalProperties", false),
            ("properties", O(
                ("$schema", Str()), ("title", Str("the window's and the title screen's name")), ("code", Str("the game's compiled code, if not code/bin/*.dll")),
                ("hero", O(("type", "object"), ("additionalProperties", false), ("properties", O(("name", Str()), ("model", Str()), ("look", Ref("look")), ("hp", Num("health", 1)))))),
                ("friend", part), ("master", part),
                ("boss", O(("type", "object"), ("additionalProperties", false), ("properties", stats.ToDictionary(x => x.Item1, x => x.Item2)))),
                ("enemies", O(("type", "object"), ("description", "kinds of enemy: the built-in ones changed, and kinds of your own (\"base\")"), ("additionalProperties", enemy))),
                ("moves", O(("type", "object"), ("description", "the numbers of the engine's blows"), ("propertyNames", Enum(moves)), ("additionalProperties", move))),
                ("rules", Ref("rules")), ("texts", O(("type", "object"), ("propertyNames", Enum(Rules.DefaultTexts.Select(t => t.key))), ("additionalProperties", O(("type", "string"))))),
                ("story", Arr(Ref("slide"), "the game's opening")), ("arenas", Arr(arena)))),
            ("$defs", O(("look", look), ("rules", rules), ("slide", slide), ("action", action))));
    }
}
