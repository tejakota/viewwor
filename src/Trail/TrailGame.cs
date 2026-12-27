using System.Numerics;
using System.Text.Json;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor.Trail;

public sealed class TrailSave
{
    public int Unlocked = 1, Chapter, Checkpoint = -1;
    public Dictionary<string, float[]> CpState = new();
    public List<string> Evidence = new();
    public float Master = 0.9f, Music = 0.8f, SfxVol = 0.9f; public bool Prompts = true;
}

/// <summary>
/// A side-on stealth-puzzle game run by the engine from a folder ("kind": "trail" in its game.json): chapters as
/// data, a girl driven by motion capture, people who see and hear, crates, levers, lifts, doors between depth lanes.
///
///   Viewwor --game path/to/game [--chapter=N] [--solve] [--verify [--all]] [--audit] [--no-plant] [--shots=DIR]
///
///   --chapter=N   start at chapter N        --solve    the solver plays (watch it)
///   --verify      the solver plays without drawing, reports PASS or FAIL and quits; --all: every chapter in turn
///   --audit       with --solve / --verify: measure the girl's feet        --no-plant: without the foot planter
///   --shots=DIR   with --solve: a picture every 0.75 s of play (--shots-until=SECONDS, default 30)
/// </summary>
public sealed class TrailGame
{
    /// <summary>The chapters, in order: from the game's game.json ("chapters": id, title, line).</summary>
    public static (string id, string title, string line)[] Chapters = { ("ch1", "Chapter 1", "") };

    public string Dir; public readonly Dictionary<string, string> Args = new();
    public TrailSave Save = new(); public J GirlMeta; public int Deaths; public readonly List<string> VerifyResults = new();
    public bool Verify => Args.ContainsKey("verify");
    /// <summary>game.json "door_pace": going through a door she is never faster than this share of her running speed
    /// (0, the default: every door takes 1.25 s, however far the lane behind it is).</summary>
    public float DoorPace;
    string SavePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), saveName, "save.json");
    static string saveName = "ViewworTrail";

    public static void Run(string dir, string[] args)
    {
        var g = new TrailGame { Dir = dir };
        foreach (var a in args) if (a.StartsWith("--")) { var kv = a[2..].Split('=', 2); g.Args[kv[0]] = kv.Length > 1 ? kv[1] : "1"; }
        // (chapter titles can be the game's own)
        try
        {
            var gj = new J(JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "game.json"))).RootElement);
            var cs = gj.A("chapters");
            // (as many chapters as the game lists - or, when it lists none, as it has files for)
            int n = cs.Count;
            if (n == 0) while (File.Exists(Path.Combine(dir, "data", "chapters", $"ch{n + 1}.json"))) n++;
            if (n > 0 && n != Chapters.Length)
            {
                var was = Chapters; Chapters = new (string id, string title, string line)[n];
                for (int i = 0; i < n; i++) Chapters[i] = i < was.Length && cs.Count == 0 ? was[i] : ($"ch{i + 1}", $"Chapter {i + 1}", "");
            }
            for (int i = 0; i < cs.Count && i < Chapters.Length; i++) Chapters[i] = (cs[i].S("id", Chapters[i].id), cs[i].S("title", Chapters[i].title), cs[i].S("line", Chapters[i].line));
            string t = new string(gj.S("title", "").Where(char.IsLetterOrDigit).ToArray());
            if (t.Length > 0) saveName = t;
        }
        catch (Exception) { }
        try { var gj2 = new J(JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "game.json"))).RootElement); g.DoorPace = gj2.F("door_pace"); } catch (Exception) { }
        g.GirlMeta = new J(JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "data", "girl_anim_meta.json"))).RootElement);
        g.Load();
        KitChar.Enabled = true;
        g.Loop();
    }

    void Load()
    {
        if (Verify || !File.Exists(SavePath)) return;
        try
        {
            var d = new J(JsonDocument.Parse(File.ReadAllText(SavePath)).RootElement);
            Save.Unlocked = d.I("unlocked", 1); Save.Chapter = d.I("chapter"); Save.Checkpoint = d.I("checkpoint", -1);
            Save.Evidence = d.SA("evidence").ToList(); Save.Prompts = d.B("prompts", true);
            foreach (var k in d.O("cp_state").Keys()) Save.CpState[k] = d.O("cp_state").FA(k);
        }
        catch (Exception) { Save = new TrailSave(); }
    }

    public void WriteSave()
    {
        if (Verify) return;
        try
        {
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(SavePath));
            var o = new Dictionary<string, object> { ["unlocked"] = Save.Unlocked, ["chapter"] = Save.Chapter, ["checkpoint"] = Save.Checkpoint, ["evidence"] = Save.Evidence, ["prompts"] = Save.Prompts, ["cp_state"] = Save.CpState };
            File.WriteAllText(SavePath, JsonSerializer.Serialize(o));
        }
        catch (Exception) { }
    }

    public bool HasEvidence(string id) => Save.Evidence.Contains(id);
    public void AddEvidence(string id) { if (!HasEvidence(id)) { Save.Evidence.Add(id); WriteSave(); } }
    public void ReachCheckpoint(int i, Dictionary<string, float[]> st) { Save.Checkpoint = i; Save.CpState = st; WriteSave(); }
    public void ChapterDone(int i) { Save.Unlocked = Math.Max(Save.Unlocked, Math.Min(i + 2, Chapters.Length)); Save.Checkpoint = -1; Save.CpState = new(); WriteSave(); }

    TrailChapter Start(int i, bool fromCheckpoint)
    {
        Save.Chapter = i;
        if (!fromCheckpoint) { Save.Checkpoint = -1; Save.CpState = new(); }
        WriteSave();
        return new TrailChapter(this, i);
    }

    void Loop()
    {
        const float dt = 1f / 60f;
        bool auto = Args.ContainsKey("solve") || Verify;
        TrailChapter ch = null; int titleSel = 0;
        if (Args.TryGetValue("chapter", out var cs) && int.TryParse(cs, out int cn)) ch = Start(Math.Clamp(cn - 1, 0, Chapters.Length - 1), false);
        else if (auto) ch = Start(Verify && Args.ContainsKey("all") ? 0 : Save.Chapter, false);
        SetTargetFPS(Verify ? 0 : 60);
        double acc = 0;
        while (!WindowShouldClose())
        {
            if (ch == null)
            {   // the title: pick a chapter
                if (IsKeyPressed(KeyboardKey.Down) || IsKeyPressed(KeyboardKey.S)) titleSel = Math.Min(titleSel + 1, Save.Unlocked - 1);
                if (IsKeyPressed(KeyboardKey.Up) || IsKeyPressed(KeyboardKey.W)) titleSel = Math.Max(titleSel - 1, 0);
                if (IsKeyPressed(KeyboardKey.Escape)) break;
                TrailTouch.Frame(false);
                if (TrailTouch.Tapped && TrailHud.TitleLineAt(TrailTouch.TapPos) is int tl && tl >= 0 && tl < Save.Unlocked)
                { titleSel = tl; ch = Start(titleSel, titleSel == Save.Chapter && Save.Checkpoint >= 0); continue; }
                if (IsKeyPressed(KeyboardKey.Enter) || IsKeyPressed(KeyboardKey.Space) || IsGamepadButtonPressed(0, GamepadButton.RightFaceDown))
                { ch = Start(titleSel, titleSel == Save.Chapter && Save.Checkpoint >= 0); continue; }
                BeginDrawing(); TrailHud.DrawTitle(this, titleSel); EndDrawing();
                continue;
            }
            if (Verify)
            {   // as fast as it goes, nothing drawn
                for (int k = 0; k < 600 && !Done(ch); k++) ch.Step(dt);
                PollInputEvents();
            }
            else
            {
                acc = Math.Min(acc + GetFrameTime(), 0.1);
                if (auto && ch.Game.Args.ContainsKey("shots")) acc = dt;      // (recording: one step a frame)
                while (acc >= dt - 1e-6) { acc -= dt; if (!ch.Hud.Paused) ch.Step(dt); ch.Hud.Update(dt); if (Done(ch)) break; }
                ch.Draw(dt);
            }
            if (ch.Solver is { Finished: true })
            {
                if (!Verify) { if (ch.Hud.Idle(3)) break; continue; }
                if (Args.ContainsKey("all") && ch.Idx + 1 < Chapters.Length) { ch.Dispose(); ch = Start(ch.Idx + 1, false); continue; }
                Console.WriteLine("VERIFY SUMMARY\n" + string.Join("\n", VerifyResults));
                break;
            }
            if (ch.Restart) { int i = ch.Idx; ch.Dispose(); ch = Start(i, true); }
            else if (ch.NextChapter >= 0) { int i = ch.NextChapter; ch.Dispose(); ch = Start(i, false); }
            else if (ch.ToTitle) { ch.Dispose(); ch = null; titleSel = Math.Min(Save.Chapter, Save.Unlocked - 1); }
        }
        ch?.Dispose();
    }

    static bool Done(TrailChapter ch) => ch.Solver is { Finished: true } || ch.Restart || ch.NextChapter >= 0 || ch.ToTitle;
}
