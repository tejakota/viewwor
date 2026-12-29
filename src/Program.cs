using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

public static class Program
{
    /// <summary>Writes the rest-pose skeleton (engine coordinates: +Y up, +Z forward, +X = character's left) for the Blender pipeline.</summary>
    static void ExportSkeleton(string path)
    {
        var bones = new System.Numerics.Matrix4x4[Skin.BoneCount];
        Rig.Capture(new Look(), bones, aPose: true);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string V(float x, float y, float z) => $"[{x.ToString("0.#####", inv)}, {y.ToString("0.#####", inv)}, {z.ToString("0.#####", inv)}]";
        var lines = new List<string>();
        for (int i = 0; i < bones.Length; i++)
        {
            var m = bones[i];
            lines.Add($"  \"{Skin.BoneNames[i]}\": {{\"index\": {i}, \"origin\": {V(m.M41, m.M42, m.M43)}, \"x\": {V(m.M11, m.M12, m.M13)}, \"y\": {V(m.M21, m.M22, m.M23)}, \"z\": {V(m.M31, m.M32, m.M33)}}}");
        }
        var segs = string.Join(", ", Rig.FingerSeg.Select(f => "[" + string.Join(", ", f.Select(x => x.ToString(inv))) + "]"));
        File.WriteAllText(path, "{\n\"bones\": {\n" + string.Join(",\n", lines) + "\n},\n" +
            $"\"hipHeight\": {Rig.HipH.ToString(inv)}, \"fingerSeg\": [{segs}], \"thumbSeg\": [{string.Join(", ", Rig.ThumbSeg.Select(x => x.ToString(inv)))}]\n}}\n");
        Console.WriteLine("skeleton written to " + path);
    }

    public static void Main(string[] args)
    {
        // the command line that needs no window: new, check, inspect, list, schema, build, doctor (src/Cli)
        if (Cli.TryRun(args) is { } exit) { Environment.Exit(exit); return; }
        Scripts.Disabled = args.Contains("--no-code");
        int vi = Array.IndexOf(args, "--voices");
        if (vi >= 0)
        {   // dev: write every synthesised voice sound as a WAV (no window needed)
            string dir = vi + 1 < args.Length ? args[vi + 1] : "voices";
            Directory.CreateDirectory(dir);
            foreach (var (name, d) in Voice.All())
            {
                float m = 1e-4f; foreach (var x in d) m = MathF.Max(m, MathF.Abs(x));
                using var w = new BinaryWriter(File.Create(Path.Combine(dir, name + ".wav")));
                w.Write("RIFF"u8); w.Write(36 + d.Length * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(22050); w.Write(44100); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(d.Length * 2);
                foreach (var x in d) w.Write((short)(x / m * 0.85f * 32000));
            }
            Console.WriteLine("voices written to " + dir);
            return;
        }
        bool gallery = args.Length > 0 && args[0] == "--gallery";
        Settings.Load();
        int gdi = Array.IndexOf(args, "--game");
        if (gdi >= 0 && gdi + 1 < args.Length)
        {   // a game made from models: a folder with a game.json (GameDef)
            try { GameDef.Load(args[gdi + 1]); foreach (var n in GameDef.Notes) Console.WriteLine("game.json: " + n); foreach (var n in Scripts.Notes) Console.WriteLine(n); }
            catch (Exception e) { Console.Error.WriteLine("game not loaded: " + e.Message); Environment.Exit(2); }
        }
        else if (new[] { Path.Combine(GamePaths.Root, "game"), Path.Combine(GamePaths.Root, "assets", "game") }.FirstOrDefault(d => File.Exists(Path.Combine(d, "game.json"))) is { } shipped)
        {   // a game shipped with the engine: its folder, named "game", beside the assets (a desktop package) or in
            // them (the APK: everything it carries is unpacked into the assets folder)
            try { GameDef.Load(shipped); foreach (var n in GameDef.Notes) Console.WriteLine("game.json: " + n); } catch (Exception e) { Console.Error.WriteLine("game not loaded: " + e.Message); }
        }
        if (args.Contains("--kit")) KitChar.Enabled = true;
        // draw the rigged, textured kit characters (assets/kit)
        if (args.Contains("--arcade")) Phys.On = false;      // the engine without the physical limits of Phys.cs (for comparison)
        Fighter.UseGaitTables();
        SetConfigFlags(gallery ? ConfigFlags.Msaa4xHint | ConfigFlags.VSyncHint | ConfigFlags.ResizableWindow : Settings.WindowFlags);
#if LASTBELL_ANDROID
        // Open the window at the phone's own shape (a 1280x720 window gets pillarboxed: black bars left and
        // right on today's ~20:9 phones). 720 rows keeps the HUD's text the size it has on desktop, and the
        // GPU scales it up to the panel. Unknown shape: 0x0 = raylib takes the full native resolution.
        float aspect = DeviceScreen.Aspect;
        int winH = aspect > 1f ? 720 : 0, winW = aspect > 1f ? (int)MathF.Round(720 * aspect) : 0;
        InitWindow(winW, winH, GameDef.Title);
#else
        InitWindow(gallery ? 1600 : 1280, gallery ? 900 : 720, GameDef.Title);
#endif
        SetExitKey(KeyboardKey.Null);
        {   // the window and taskbar icon (assets/icon.png; the .exe's own icon is Viewwor.ico, set in Viewwor.csproj)
            var iconPath = Path.Combine(GamePaths.Root, "assets", "icon.png");
            if (File.Exists(iconPath)) { var icon = LoadImage(iconPath); SetWindowIcon(icon); UnloadImage(icon); }
        }
        Gfx.Init();
#if !LASTBELL_ANDROID
        if (!gallery) { if (Settings.Fullscreen) ToggleBorderlessWindowed(); }   // Android is always full screen
#endif
        int xi0 = Array.IndexOf(args, "--export-skeleton");
        if (xi0 < 0 && !args.Contains("--procedural-skin")) Skin.LoadAsset(Path.Combine(GamePaths.Root, "assets", "body.lbm"));
        if (!args.Contains("--no-clips")) Clips.Load(Path.Combine(GamePaths.Root, "assets", "clips.lbc"));
        int xi = Array.IndexOf(args, "--export-skeleton");
        if (xi >= 0)
        {
            ExportSkeleton(args.Length > xi + 1 ? args[xi + 1] : "skeleton.json");
            CloseWindow();
            return;
        }
        if (gallery)
        {
            Gallery.Run(args.Length > 1 ? args[1] : "gallery");
            CloseWindow();
            return;
        }
        new Game().Run(args);
        CloseWindow();
    }
}
