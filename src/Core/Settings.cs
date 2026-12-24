using System.Globalization;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>
/// Graphics settings: quality preset, shadows, anti-aliasing, render scale, frame cap, VSync, fullscreen. Saved to
/// lastbell_settings.txt beside the game. A first run with no saved preset tunes itself during the first fights:
/// below ~45 fps the preset steps down one level (and says so), until play is smooth or it reaches LOW.
/// </summary>
public static class Settings
{
    public enum Preset { Low, Medium, High, Ultra, Custom }
    public static Preset Quality = Preset.High;
    /// <summary>0 = off, else the shadow map's size in pixels.</summary>
    public static int Shadows = 2048;
    public static bool Msaa = true, VSync = true, Fullscreen;
    /// <summary>Fraction of the screen's resolution the 3D scene is drawn at (the HUD is always full resolution).</summary>
    public static float RenderScale = 1f;
    /// <summary>0 = no cap.</summary>
    public static int FpsCap = 60;
    /// <summary>True until a fight has run smoothly at the chosen preset (or the preset is LOW, or the player chose).</summary>
    public static bool AutoTune = true;
    /// <summary>Adaptive resolution: while a fight runs below its frame rate, the 3D scene is drawn at fewer pixels (down
    /// to 60 % of the render scale), and at more again when there is room - on any preset, on any device, at any time,
    /// not only on the first run. (adaptive=0 in the settings file turns it off.)</summary>
    public static bool Adaptive = true;
    /// <summary>What adaptive resolution multiplies the render scale by at the moment (0.6 - 1).</summary>
    public static float Dyn = 1f;

    public static readonly int[] ShadowSteps = { 0, 1024, 2048, 4096 };
    public static readonly float[] ScaleSteps = { 0.5f, 0.67f, 0.75f, 0.85f, 1f };
    public static readonly int[] FpsSteps = { 30, 60, 120, 144, 0 };

    static string FilePath => Path.Combine(GamePaths.Root, "lastbell_settings.txt");

#if LASTBELL_ANDROID
    // Phones start at MEDIUM and tune down from there. TuneRev 2: Android 1.0.1 tuned itself while shadows were
    // silently broken (so HIGH looked smooth and tuning switched off); 1.0.2 makes shadows work, so a settings
    // file from before then is tuned again once, from MEDIUM.
    const Preset FirstRun = Preset.Medium;
    const int TuneRev = 2;
#else
    const Preset FirstRun = Preset.High;
    const int TuneRev = 1;
#endif
    static int loadedTuneRev;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Apply(Preset p)
    {
        Quality = p;
        switch (p)
        {
            case Preset.Low: Shadows = 0; Msaa = false; RenderScale = 0.67f; FpsCap = 60; break;
            case Preset.Medium: Shadows = 1024; Msaa = false; RenderScale = 0.85f; FpsCap = 60; break;
            case Preset.High: Shadows = 2048; Msaa = true; RenderScale = 1f; FpsCap = 60; break;
            case Preset.Ultra: Shadows = 4096; Msaa = true; RenderScale = 1f; FpsCap = 0; break;
        }
    }

    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) { Apply(FirstRun); AutoTune = true; return; }
            loadedTuneRev = 1;
            foreach (var line in File.ReadAllLines(FilePath))
            {
                var kv = line.Split('=', 2); if (kv.Length != 2) continue;
                string k = kv[0].Trim(), v = kv[1].Trim();
                switch (k)
                {
                    case "quality": if (Enum.TryParse<Preset>(v, true, out var q)) Quality = q; break;
                    case "shadows": int.TryParse(v, NumberStyles.Integer, Inv, out Shadows); break;
                    case "msaa": Msaa = v == "1"; break;
                    case "vsync": VSync = v == "1"; break;
                    case "fullscreen": Fullscreen = v == "1"; break;
                    case "renderScale": float.TryParse(v, NumberStyles.Float, Inv, out RenderScale); break;
                    case "fpsCap": int.TryParse(v, NumberStyles.Integer, Inv, out FpsCap); break;
                    case "autoTune": AutoTune = v == "1"; break;
                    case "adaptive": Adaptive = v != "0"; break;
                    case "tuneRev": int.TryParse(v, NumberStyles.Integer, Inv, out loadedTuneRev); break;
                }
            }
            RenderScale = Math.Clamp(RenderScale, 0.5f, 1f);
            if (loadedTuneRev < TuneRev)
            {
                // tuned under older rules: start again from the first-run preset (only ever lowers it)
                if (Quality == Preset.Custom || Quality > FirstRun) Apply(FirstRun);
                AutoTune = Quality != Preset.Low;
                Save();
            }
        }
        catch { Apply(FirstRun); }
    }

    public static void Save()
    {
        try
        {
            File.WriteAllLines(FilePath, new[]
            {
                $"quality={Quality}", $"shadows={Shadows}", $"msaa={(Msaa ? 1 : 0)}", $"vsync={(VSync ? 1 : 0)}",
                $"fullscreen={(Fullscreen ? 1 : 0)}", $"renderScale={RenderScale.ToString(Inv)}", $"fpsCap={FpsCap}",
                $"autoTune={(AutoTune ? 1 : 0)}", $"adaptive={(Adaptive ? 1 : 0)}", $"tuneRev={TuneRev}",
            });
        }
        catch { }
    }

    /// <summary>Window flags that must be set before the window opens (anti-aliasing takes effect on restart).</summary>
    public static ConfigFlags WindowFlags => (Msaa ? ConfigFlags.Msaa4xHint : 0) | (VSync ? ConfigFlags.VSyncHint : 0) | ConfigFlags.ResizableWindow;

    /// <summary>Applies everything that can change while the game runs.</summary>
    public static void ApplyLive()
    {
        Gfx.SetShadowRes(Shadows);
        SetTargetFPS(FpsCap);
        if (VSync) SetWindowState(ConfigFlags.VSyncHint); else ClearWindowState(ConfigFlags.VSyncHint);
#if !LASTBELL_ANDROID
        bool full = IsWindowState(ConfigFlags.BorderlessWindowMode);
        if (full != Fullscreen) ToggleBorderlessWindowed();
#endif
    }

    // ---------------------------------------------------------------- render scale
    static RenderTexture2D sceneRT; static int rtW, rtH;
    /// <summary>Begins drawing the 3D scene at the render scale; false = draw straight to the screen.</summary>
    public static bool BeginScene()
    {
        float rs = RenderScale * (Adaptive ? Dyn : 1);
        if (rs >= 0.999f) return false;
        int w = Math.Max(64, (int)(GetScreenWidth() * rs) / 16 * 16), h = Math.Max(64, (int)(GetScreenHeight() * rs) / 16 * 16);
        if (w != rtW || h != rtH)
        {
            if (rtW > 0) UnloadRenderTexture(sceneRT);
            sceneRT = LoadRenderTexture(w, h); rtW = w; rtH = h;
            SetTextureFilter(sceneRT.Texture, TextureFilter.Bilinear);
        }
        if (sceneRT.Id == 0) return false;
        BeginTextureMode(sceneRT);
        return true;
    }
    /// <summary>Ends the scaled scene and draws it over the whole screen.</summary>
    public static void EndScene()
    {
        EndTextureMode();
        DrawTexturePro(sceneRT.Texture, new Rectangle(0, 0, rtW, -rtH), new Rectangle(0, 0, GetScreenWidth(), GetScreenHeight()), System.Numerics.Vector2.Zero, 0, Color.White);
    }

    // ---------------------------------------------------------------- adaptive resolution
    static float adT, adSum, adSince, adBlock = 20; static int adN;
    /// <summary>Called each fight frame with the real frame time, once first-run tuning is done. Below 88 % of the
    /// frame rate asked for (the cap, or 60) over a second and a half, the scene's resolution goes down a step; after a
    /// while at full rate it tries a step up, and waits twice as long before the next try if that did not hold.</summary>
    public static void Adapt(float realDt, float fightTime)
    {
        if (!Adaptive || AutoTune) return;
        if (fightTime < 3f || realDt <= 0 || realDt > 0.5f) { adT = adSum = 0; adN = 0; return; }
        adT += realDt; adSum += realDt; adN++; adSince += realDt;
        if (adT < 1.5f) return;
        float fps = adN / adSum, want = FpsCap > 0 ? MathF.Min(FpsCap, 60) : 60;
        adT = adSum = 0; adN = 0;
        if (fps < 0.88f * want && Dyn > 0.6f)
        {
            if (adSince < 6f) adBlock = MathF.Min(120, adBlock * 2);      // the last step up did not hold
            Dyn = MathF.Max(0.6f, Dyn - (fps < 0.7f * want ? 0.2f : 0.1f)); adSince = 0;
        }
        else if (fps > 0.97f * want && Dyn < 1f && adSince > adBlock) { Dyn = MathF.Min(1f, Dyn + 0.1f); adSince = 0; }
    }

    // ---------------------------------------------------------------- first-run tuning
    static float tuneT, tuneSum; static int tuneN;
    /// <summary>Called each fight frame with the real frame time. Returns a message when the preset was lowered.</summary>
    public static string Tune(float realDt, float fightTime)
    {
        if (!AutoTune) return null;
        if (fightTime < 3f) { tuneT = 0; tuneSum = 0; tuneN = 0; return null; }   // skip loading hitches
        tuneT += realDt; tuneSum += realDt; tuneN++;
        if (tuneT < 6f) return null;
        float fps = tuneN / tuneSum;
        tuneT = 0; tuneSum = 0; tuneN = 0;
        if (fps >= 45 || Quality == Preset.Low) { AutoTune = false; Save(); return null; }
        var next = Quality switch { Preset.Ultra => Preset.High, Preset.High => Preset.Medium, _ => Preset.Low };
        Apply(next); ApplyLive();
        if (next == Preset.Low) AutoTune = false;
        Save();
        return $"Graphics set to {next.ToString().ToUpper()} for smoother play ({fps:0} fps) - change it in SETTINGS";
    }
}
