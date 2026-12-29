using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>Rendering of the fight, HUD, banners and every menu screen.</summary>
public partial class Game
{
    public int MenuIndex, PauseIndex, StoryIndex;
    public bool NewRecord;
    float storyType, menuTime, hpTrail = 100;
    readonly Dictionary<int, Arena> showcaseArenas = new();
    List<Actor> titleCast, storyCast;
    int storyCastFor = -1;
    int selectCastFor = -1; List<Actor> selectCast;

    class BannerMsg { public string Title, Sub; public Color C; public float T, Dur; }
    readonly List<BannerMsg> banners = new();

    void InitUI()
    {
        var hero = Looks.Hero();
        titleCast = new List<Actor>
        {
            new Actor(new Vector3(-0.2f, 0, 0.2f), 0, hero, Anim.Guard).Facing(new Vector3(0.6f, 0, 3)),
            new Actor(new Vector3(0.6f, 0, 3.0f), 0, Looks.Vicky(), Anim.ArmsCrossed).Facing(new Vector3(-0.2f, 0, 0.2f)),
            new Actor(new Vector3(-1.4f, 0, 3.6f), 0, Looks.Gang(EKind.Thug, 7), Anim.Taunt).Facing(new Vector3(-0.2f, 0, 0.2f)),
            new Actor(new Vector3(2.2f, 0, 2.2f), 0, Looks.Gang(EKind.Stick, 8), t => { var p = Anim.Guard(t); p.RShP = 55; p.RElb = 75; return p; }, 1, ItemKind.Lathi).Facing(new Vector3(-0.2f, 0, 0.2f)),
            new Actor(new Vector3(-2.6f, 0, 1.6f), 0, Looks.Gang(EKind.Brawler, 9), Anim.MasterIdle, 1.08f).Facing(new Vector3(-0.2f, 0, 0.2f)),
        };
    }

    Arena ShowArena(int i)
    {
        i = Math.Clamp(i, 0, Arenas.All.Length - 1);
        if (!showcaseArenas.TryGetValue(i, out var a)) { a = Arenas.All[i](); showcaseArenas[i] = a; }
        return a;
    }

    public void Banner(string title, string sub, Color c, float dur) => banners.Add(new BannerMsg { Title = title, Sub = sub, C = c, Dur = dur });
    void UpdateBanners(float dt) { foreach (var b in banners) b.T += dt; banners.RemoveAll(b => b.T > b.Dur); }

    // ================================================================= menus: update
    void UpdateMenus(float dt, InputFrame input)
    {
        menuTime += dt;
        switch (Screen)
        {
            case Screen.Title:
            {
                if (input.Up) { MenuIndex = (MenuIndex + 4) % 5; Sfx.Play("ui"); }
                if (input.Down) { MenuIndex = (MenuIndex + 1) % 5; Sfx.Play("ui"); }
                if (input.Confirm)
                {
                    Sfx.Play("confirm");
                    switch (MenuIndex)
                    {
                        // (a game made from a folder has no story slides of its own yet: straight to its arenas)
                        case 0: PlayStory(Story.Slides); break;
                        case 1: Screen = Screen.Select; break;
                        case 2: Screen = Screen.Controls; break;
                        case 3: OpenSettings(Screen.Title); break;
                        case 4: quit = true; break;
                    }
                }
                break;
            }
            case Screen.Story:
            {
                storyType += dt * 38;
                var slide = storyNow[StoryIndex];
                if (input.Back) { Sfx.Play("ui"); StoryDone(); break; }
                if (input.Confirm || IsMouseButtonPressed(MouseButton.Left))
                {
                    if (storyType < slide.Text.Length) storyType = slide.Text.Length;
                    else
                    {
                        StoryIndex++; storyType = 0; Sfx.Play("ui");
                        if (StoryIndex >= storyNow.Count) { StoryIndex = 0; Sfx.Play("bell", 0.6f); StoryDone(); }
                    }
                }
                break;
            }
            case Screen.Select:
            {
                if (input.Left) { ArenaIndex = (ArenaIndex + Arenas.All.Length - 1) % Arenas.All.Length; Sfx.Play("ui"); }
                if (input.Right) { ArenaIndex = (ArenaIndex + 1) % Arenas.All.Length; Sfx.Play("ui"); }
                if (input.Up) { Difficulty = (Diff)Math.Max(0, (int)Difficulty - 1); Sfx.Play("ui"); }
                if (input.Down) { Difficulty = (Diff)Math.Min(2, (int)Difficulty + 1); Sfx.Play("ui"); }
                if (input.Back) { Screen = Screen.Title; Sfx.Play("ui"); }
                if (input.Confirm) { Sfx.Play("confirm"); EnterArena(ArenaIndex); }
                break;
            }
            case Screen.Controls:
                if (input.Back || input.Confirm) { Screen = Screen.Title; Sfx.Play("ui"); }
                break;
            case Screen.Paused:
            {
                if (input.Up) { PauseIndex = (PauseIndex + 4) % 5; Sfx.Play("ui"); }
                if (input.Down) { PauseIndex = (PauseIndex + 1) % 5; Sfx.Play("ui"); }
                if (input.Pause) { Screen = Screen.Fight; break; }
                if (input.Confirm)
                {
                    Sfx.Play("confirm");
                    switch (PauseIndex)
                    {
                        case 0: Screen = Screen.Fight; break;
                        case 1: StartFight(ArenaIndex); break;
                        case 2: OpenSettings(Screen.Paused); break;
                        case 3: Screen = Screen.Select; Sfx.Music("menu"); break;
                        case 4: Screen = Screen.Title; Sfx.Music("menu"); break;
                    }
                }
                break;
            }
            case Screen.Settings: UpdateSettings(input); break;
            case Screen.Victory:
            case Screen.Defeat:
            {
                int n = Screen == Screen.Victory ? 4 : 3;
                if (input.Up) { MenuIndex = (MenuIndex + n - 1) % n; Sfx.Play("ui"); }
                if (input.Down) { MenuIndex = (MenuIndex + 1) % n; Sfx.Play("ui"); }
                if (input.Confirm)
                {
                    Sfx.Play("confirm");
                    int k = Screen == Screen.Victory ? MenuIndex : MenuIndex + 1;
                    switch (k)
                    {
                        case 0: EnterArena((ArenaIndex + 1) % Arenas.All.Length); break;
                        case 1: StartFight(ArenaIndex); break;
                        case 2: Screen = Screen.Select; Sfx.Music("menu"); break;
                        case 3: Screen = Screen.Title; Sfx.Music("menu"); break;
                    }
                }
                break;
            }
        }
    }

    // ================================================================= drawing
    void Draw()
    {
        BeginDrawing();
        float t = (float)GetTime();
        switch (Screen)
        {
            case Screen.Title: DrawTitle(t); break;
            case Screen.Story: DrawStory(t); break;
            case Screen.Select: DrawSelect(t); break;
            case Screen.Controls: DrawTitle(t, false); DrawControls(); break;
            case Screen.Fight: RenderFightScaled(t); DrawHud(t); break;
            case Screen.Paused: RenderFightScaled(t); DrawHud(t); DrawPause(); break;
            case Screen.Victory: RenderFightScaled(t); DrawResults(true); break;
            case Screen.Defeat: RenderFightScaled(t); DrawResults(false); break;
            case Screen.Settings:
                if (settingsFrom == Screen.Paused) { RenderFightScaled(t); DrawHud(t); } else DrawTitle(t, false);
                DrawSettings(); break;
        }
        Auto?.AfterDraw(this);
        Touch.Draw();
        EndDrawing();
    }

    void RenderFight(float t, bool scaled = false)
    {
        var a = Arena;
        var cam = LabCam ?? Cam.Cam;
        void Scene(bool shadow)
        {
            if (!shadow) { a.Backdrop?.Invoke(t); a.DrawFloor(); }
            a.DrawProps(t, cam.Position, !shadow);
            foreach (var it in Items) it.DrawWorld(t);
            foreach (var f in Fighters) f.Draw();
            if (!shadow) { DrawObjectives(t); Fx.Draw3D(); }
        }
        var center = new Vector3((a.MinX + a.MaxX) / 2, 0, (a.MinZ + a.MaxZ) / 2);
        float extent = MathF.Max(a.MaxX - a.MinX, a.MaxZ - a.MinZ) + 10;
        if (Gfx.BeginShadowPass(a.Env, center, extent)) { Scene(true); Gfx.EndShadowPass(); }
        // the reduced-size scene target opens only after the shadow pass: that pass ends by switching drawing back to
        // the screen, so opening it first meant the scene was always drawn at full size (render scale did nothing)
        bool sc = scaled && Settings.BeginScene();
        ClearBackground(a.Env.SkyBottom);
        DrawRectangleGradientV(0, 0, GetScreenWidth(), GetScreenHeight(), a.Env.SkyTop, a.Env.SkyBottom);
        BeginMode3D(cam);
        Gfx.Apply(a.Env, cam.Position, MasterPhase ? 0.8f : 1f);
        Gfx.BindShadows(true);
        Scene(false);
        EndMode3D();
        if (sc) Settings.EndScene();
    }

    /// <summary>The 3D scene at the render scale (Settings), then upscaled; the HUD is drawn at full resolution.</summary>
    void RenderFightScaled(float t) => RenderFight(t, true);

    // ---------------------------------------------------------------- settings screen
    Screen settingsFrom; int settingsIndex;
    void OpenSettings(Screen from) { settingsFrom = from; settingsIndex = 0; Screen = Screen.Settings; }
    static readonly string[] SettingNames = { "QUALITY", "SHADOWS", "RENDER SCALE", "ANTI-ALIASING", "FRAME CAP", "VSYNC", "FULLSCREEN", "BACK" };
    static string SettingValue(int i) => i switch
    {
        0 => Settings.Quality.ToString().ToUpper(),
        1 => Settings.Shadows == 0 ? "OFF" : Settings.Shadows <= 1024 ? "LOW (1024)" : Settings.Shadows <= 2048 ? "HIGH (2048)" : "ULTRA (4096)",
        2 => $"{Settings.RenderScale * 100:0}%",
        3 => Settings.Msaa ? "4x (on restart)" : "OFF (on restart)",
        4 => Settings.FpsCap == 0 ? "NONE" : $"{Settings.FpsCap} FPS",
        5 => Settings.VSync ? "ON" : "OFF",
        6 => Settings.Fullscreen ? "ON" : "OFF",
        _ => ""
    };
    static int Step(int[] arr, int v, int d) { int i = Array.IndexOf(arr, v); if (i < 0) i = 0; return arr[Math.Clamp(i + d, 0, arr.Length - 1)]; }
    void UpdateSettings(InputFrame input)
    {
        int n = SettingNames.Length;
        if (input.Up) { settingsIndex = (settingsIndex + n - 1) % n; Sfx.Play("ui"); }
        if (input.Down) { settingsIndex = (settingsIndex + 1) % n; Sfx.Play("ui"); }
        int d = input.Right ? 1 : input.Left ? -1 : 0;
        if (input.Back || input.Pause || (input.Confirm && settingsIndex == n - 1)) { Settings.Save(); Screen = settingsFrom; Sfx.Play("ui"); return; }
        if (input.Confirm && d == 0) d = 1;
        if (d == 0) return;
        Sfx.Play("ui");
        Settings.AutoTune = false;                       // the player has chosen
        switch (settingsIndex)
        {
            case 0: Settings.Apply((Settings.Preset)Math.Clamp((int)(Settings.Quality == Settings.Preset.Custom ? Settings.Preset.High : Settings.Quality) + d, 0, 3)); break;
            case 1: Settings.Shadows = Step(Settings.ShadowSteps, Settings.Shadows, d); Settings.Quality = Settings.Preset.Custom; break;
            case 2:
            {
                int i = Array.FindIndex(Settings.ScaleSteps, x => MathF.Abs(x - Settings.RenderScale) < 0.01f); if (i < 0) i = 4;
                Settings.RenderScale = Settings.ScaleSteps[Math.Clamp(i + d, 0, Settings.ScaleSteps.Length - 1)]; Settings.Quality = Settings.Preset.Custom; break;
            }
            case 3: Settings.Msaa = !Settings.Msaa; Settings.Quality = Settings.Preset.Custom; break;
            case 4: Settings.FpsCap = Step(Settings.FpsSteps, Settings.FpsCap, d); break;
            case 5: Settings.VSync = !Settings.VSync; break;
            case 6: Settings.Fullscreen = !Settings.Fullscreen; break;
        }
        Settings.ApplyLive();
        Settings.Save();
    }
    void DrawSettings()
    {
        int W = GetScreenWidth(), H = GetScreenHeight();
        DrawRectangle(0, 0, W, H, U.C(0, 0, 0, 185));
        Txt("SETTINGS", W / 2, 70, 56, U.C(255, 205, 70), 1);
        int y0 = 170;
        for (int i = 0; i < SettingNames.Length; i++)
        {
            bool sel = i == settingsIndex;
            int y = y0 + i * 54;
            if (sel) DrawRectangle(W / 2 - 360, y - 8, 720, 46, U.C(255, 205, 70, 40));
            Txt(SettingNames[i], W / 2 - 330, y, 28, sel ? U.C(255, 220, 120) : U.C(200, 200, 200));
            if (i < SettingNames.Length - 1) Txt((sel ? "<  " : "") + SettingValue(i) + (sel ? "  >" : ""), W / 2 + 330, y, 28, sel ? Color.White : U.C(180, 180, 180), 2);
        }
        Txt($"{GetFPS()} FPS", W / 2, y0 + SettingNames.Length * 54 + 14, 20, U.C(170, 210, 255), 1);
        Txt("Up / Down to choose, Left / Right to change, Esc to go back", W / 2, H - 60, 18, U.C(180, 180, 180), 1);
    }

    // ---------------------------------------------------------------- text helpers
    static void Txt(string s, int x, int y, int size, Color c, int align = 0, float shadow = 0.75f)
    {
        int w = MeasureText(s, size);
        if (align == 1) x -= w / 2; else if (align == 2) x -= w;
        int o = Math.Max(1, size / 18);
        DrawText(s, x + o, y + o, size, U.Alpha(Color.Black, shadow * (c.A / 255f)));
        DrawText(s, x, y, size, c);
    }

    static void Bar(int x, int y, int w, int h, float frac, Color c, Color back, float trail = -1)
    {
        DrawRectangle(x - 2, y - 2, w + 4, h + 4, U.C(0, 0, 0, 160));
        DrawRectangle(x, y, w, h, back);
        if (trail > frac) DrawRectangle(x, y, (int)(w * U.Clamp01(trail)), h, U.C(230, 220, 200, 180));
        DrawRectangle(x, y, (int)(w * U.Clamp01(frac)), h, c);
    }

    // ---------------------------------------------------------------- HUD
    void DrawHud(float t)
    {
        int W = GetScreenWidth(), H = GetScreenHeight();
        float hp = Hero.HP / Hero.MaxHP;
        hpTrail = MathF.Max(hp, U.Damp(hpTrail, hp, 2.5f, GetFrameTime()));
        if (hpTrail < hp) hpTrail = hp;

        // tunnel vision: as his heart passes ~150 bpm the edges of sight darken and close in, pulsing with each beat
        // (loss of peripheral vision under stress); badly hurt, a dull red seeps into the dark
        float tun = Hero.Stress.Tunnel;
        if (tun > 0.01f)
        {
            float pulse = 0.85f + 0.15f * Hero.Stress.Beat;
            int bw = (int)(W * (0.10f + 0.24f * tun)), bh = (int)(H * (0.10f + 0.22f * tun));
            int red = (int)(60 * U.Clamp01((0.45f - hp) / 0.45f));
            var edge = U.C(red / 3, 0, 0, (int)(235 * tun * pulse));
            var clear = U.C(0, 0, 0, 0);
            DrawRectangleGradientH(0, 0, bw, H, edge, clear);
            DrawRectangleGradientH(W - bw, 0, bw, H, clear, edge);
            DrawRectangleGradientV(0, 0, W, bh, edge, clear);
            DrawRectangleGradientV(0, H - bh, W, bh, clear, edge);
            // deep in it, the whole frame dims a little (colour and depth go)
            if (tun > 0.5f) DrawRectangle(0, 0, W, H, U.C(10, 10, 12, (int)(70 * (tun - 0.5f) * 2)));
        }
        if (Fx.ScreenFlash > 0) DrawRectangle(0, 0, W, H, U.Alpha(Fx.ScreenFlashColor, Fx.ScreenFlash * 0.6f));

        // slow motion: letterbox, cold tint and dark edges
        float slow = U.Clamp01((1 - Fx.TimeScale) / 0.8f) * (FocusActive || Fx.TimeScale < 0.9f ? 1 : 0);
        if (slow > 0.01f)
        {
            DrawRectangle(0, 0, W, H, U.C(20, 40, 70, (int)(55 * slow)));
            var edge = U.C(0, 0, 0, (int)(190 * slow));
            DrawRectangleGradientH(0, 0, W / 5, H, edge, U.C(0, 0, 0, 0));
            DrawRectangleGradientH(W - W / 5, 0, W / 5, H, U.C(0, 0, 0, 0), edge);
            int bar = (int)(H * 0.09f * slow);
            DrawRectangle(0, 0, W, bar, Color.Black); DrawRectangle(0, H - bar, W, bar, Color.Black);
        }

        Fx.Draw2D(Cam.Cam);

        // enemy health bars (only when recently hit)
        foreach (var e in Enemies)
        {
            if (!e.Alive || (e.IsBoss && e.Engaged)) continue;
            if (e.Time - e.LastHitTime > 2.5f) continue;
            var wp = e.HeadPos + new Vector3(0, 0.42f, 0);
            if (Vector3.Dot(wp - Cam.Cam.Position, Cam.Forward) < 0.3f) continue;
            var sp = Gfx.WorldToScreen(wp, Cam.Cam);
            Bar((int)sp.X - 30, (int)sp.Y, 60, 5, e.HP / e.MaxHP, U.C(220, 60, 50), U.C(40, 30, 30, 200));
        }

        // the man the next blow goes to (the same choice the lock-on makes): a small chevron over his head, so a
        // player sees who he is about to hit instead of finding out when a punch goes to someone else
        if (!Cam.Cinematic && Hero.Alive)
        {
            var aim = Hero.State == FState.Attack && Hero.LockTarget is { } lt && lt.Alive && !lt.IsDowned ? lt : BestTarget(Hero.Pos, Hero.Fwd, 2.4f, false);
            if (aim != null)
            {
                var wp = aim.HeadPos + new Vector3(0, 0.34f, 0);
                if (Vector3.Dot(wp - Cam.Cam.Position, Cam.Forward) > 0.3f)
                {
                    var sp = Gfx.WorldToScreen(wp, Cam.Cam);
                    float bob = MathF.Sin(t * 5) * 2;
                    var c = U.C(255, 225, 140, 220);
                    DrawTriangle(new Vector2(sp.X - 9, sp.Y - 8 + bob), new Vector2(sp.X, sp.Y + 4 + bob), new Vector2(sp.X + 9, sp.Y - 8 + bob), c);
                }
            }
        }

        // hero panel
        Txt(Hero?.Name ?? "ARJUN", 30, 18, 26, Color.White);
        Bar(30, 50, 340, 18, hp, hp < 0.3f ? U.C(230, 60, 50) : U.C(80, 200, 100), U.C(40, 40, 40, 200), hpTrail);
        // winded: the bar and its word pulse, and the screen's edges grey a little (he is gasping), so a player
        // knows to back off and breathe rather than finding out from weak blows
        float wpulse = Hero.Exhausted ? 0.5f + 0.5f * MathF.Sin(t * 9) : 0;
        if (Hero.Exhausted)
        {
            var e2 = U.C(30, 30, 30, (int)(70 + 50 * wpulse));
            DrawRectangleGradientH(0, 0, W / 6, H, e2, U.C(0, 0, 0, 0));
            DrawRectangleGradientH(W - W / 6, 0, W / 6, H, U.C(0, 0, 0, 0), e2);
        }
        Bar(30, 74, 340, 7, Hero.Stamina / 100f, Hero.Exhausted ? U.Mix(U.C(240, 140, 60), U.C(255, 70, 50), wpulse) : U.C(90, 170, 255), U.C(40, 40, 40, 200));
        Txt(Hero.Exhausted ? "WINDED - BREATHE" : "STAMINA", 378, 70, Hero.Exhausted ? 15 : 12, Hero.Exhausted ? U.Mix(U.C(255, 160, 80), U.C(255, 90, 60), wpulse) : U.C(170, 200, 230));
        bool canFocus = Hero.Focus >= Player.FocusCost;
        Bar(30, 87, 340, 6, Hero.Focus / 100f, canFocus ? U.C(255, 200, 70) : U.C(150, 120, 60), U.C(40, 40, 40, 200));
        if (Rules.HeroAttacks) Txt("FOCUS  [Q] + attack", 378, 83, 12, canFocus ? U.C(255, 210, 110) : U.C(150, 130, 100));
        if (Hero.Held != null)
        {
            var it = Hero.Held;
            Txt(it.Def.Name.ToUpper(), 30, 102, 18, U.C(255, 220, 150));
            if (!it.Def.Throwable) for (int i = 0; i < (int)it.Def.Durability; i++) DrawRectangle(30 + MeasureText(it.Def.Name.ToUpper(), 18) + 12 + i * 10, 107, 7, 9, i < it.Durability ? U.C(255, 220, 150) : U.C(80, 70, 60));
        }

        // clock
        if (!MasterPhase && HasClock)
        {
            bool danger = TimeLeft <= 30;
            float pulse = danger ? 0.5f + 0.5f * MathF.Sin(t * (TimeLeft < 10 ? 14 : 7)) : 0;
            DrawRectangle(W / 2 - 95, 12, 190, 66, U.C(0, 0, 0, 170));
            if (danger) DrawRectangleLines(W / 2 - 95, 12, 190, 66, U.Alpha(U.C(255, 50, 40), pulse));
            Txt(U.Clock(TimeLeft), W / 2, 16, 54, danger ? U.Mix(U.C(255, 255, 255), U.C(255, 60, 50), pulse) : Color.White, 1);
            Txt(Arena.Objective ?? Rules.T(Rules.OnTimeUp == TimeUp.Master ? "clock.label" : Rules.OnTimeUp == TimeUp.Victory ? "clock.label.survive" : "clock.label.plain"), W / 2, 82, 14, U.C(255, 200, 120), 1);
        }
        else if (MasterPhase)
        {
            DrawRectangle(W / 2 - 170, 12, 340, 66, U.C(40, 0, 0, 190));
            Txt("THE MASTER", W / 2, 18, 34, U.C(255, 70, 60), 1);
            Txt("NO WAY OUT", W / 2, 56, 16, U.C(240, 200, 200), 1);
        }

        // gang counter
        int left = GangRemaining;
        if (GangTotal > 0 && ShowGang)
        {
            Txt(Rules.T(Arena.Roster.Length == 0 && Vicky == null ? "guards.label" : "gang.label"), W - 30, 18, 20, U.C(255, 200, 120), 2);
            Txt(Rules.Endless ? $"{GangDown}" : $"{left} / {GangTotal}", W - 30, 42, 40, Color.White, 2);
        }
        if (Vicky != null && Vicky.Alive && !Vicky.Engaged && !MasterPhase) Txt(Rules.T("boss.watching"), W - 30, 86, 14, U.C(255, 120, 100), 2);

        // boss bar
        if (Vicky != null && Vicky.Engaged && Vicky.State != FState.KO && !MasterPhase)
        {
            int bw = Math.Min(620, W - 200);
            Txt(Vicky.Name.ToUpperInvariant(), W / 2, H - 92, 22, U.C(255, 120, 100), 1);
            Bar(W / 2 - bw / 2, H - 64, bw, 14, Vicky.HP / Vicky.MaxHP, U.C(210, 40, 40), U.C(40, 20, 20, 210));
        }

        // combo
        if (Hero.Combo >= 2)
        {
            float a = U.Clamp01(Hero.ComboTimer / 0.6f);
            Txt($"{Hero.Combo} HITS", W - 40, H / 2 - 60, 44, U.Alpha(U.C(255, 220, 90), a), 2);
        }

        // prompt
        if (Prompt.Length > 0 && Screen == Screen.Fight) Txt(Prompt, W / 2, H - (Vicky != null && Vicky.Engaged ? 130 : 70), 22, Color.White, 1);

        DrawObjectivesHud(t);

        // banners
        foreach (var b in banners)
        {
            float k = b.T / b.Dur;
            float alpha = MathF.Min(1, MathF.Min(b.T * 6, (b.Dur - b.T) * 3));
            float scale = 1 + MathF.Max(0, 0.15f - b.T) * 2;
            int fs = (int)(72 * scale);
            DrawRectangle(0, H / 2 - 80, W, 150, U.C(0, 0, 0, (int)(130 * alpha)));
            Txt(b.Title, W / 2, H / 2 - 70, fs, U.Alpha(b.C, alpha), 1);
            if (b.Sub.Length > 0) Txt(b.Sub, W / 2, H / 2 + 14, 26, U.Alpha(Color.White, alpha), 1);
        }

        // intro letterbox
        if (IntroT < 2.8f)
        {
            float k = U.Clamp01((2.8f - IntroT) / 0.4f);
            DrawRectangle(0, 0, W, (int)(70 * k), Color.Black);
            DrawRectangle(0, H - (int)(70 * k), W, (int)(70 * k), Color.Black);
            Txt(Arena.Name, 40, H - 60, 30, U.Alpha(Arena.Accent, k), 0);
        }

        // defeat fade
        if (defeatPending && EndT > 2f)
        {
            float k = U.Clamp01((EndT - 2f) / 2.5f);
            DrawRectangle(0, 0, W, H, U.C(20, 0, 0, (int)(235 * k)));
            if (DefeatReason == "master" && EndT > 3f) Txt(Rules.T("defeat.master.text").ToUpperInvariant(), W / 2, H / 2 - 20, 40, U.Alpha(U.C(230, 200, 200), U.Clamp01((EndT - 3f) / 1f)), 1);
        }
        if (Screen == Screen.Fight && IntroT > 3f && FightTime < 9f && !MasterPhase)
            Txt(Rules.HeroAttacks ? "J/LMB punch   K/RMB kick   Q+attack slow-mo strike   CTRL block   SHIFT sprint   SPACE dodge   E pick up/throw" : Rules.T("hint.noattack"), W / 2, H - 34, 16, U.Alpha(U.C(220, 220, 220), U.Clamp01(9f - FightTime)), 1);
    }

    // ---------------------------------------------------------------- title
    void DrawTitle(float t, bool menu = true)
    {
        var a = ShowArena(1);
        float ang = t * 0.12f;
        var target = new Vector3(0.2f, 1.2f, 1.6f);
        var cam = new Camera3D(target + new Vector3(MathF.Sin(ang) * 5.5f, 0.6f, -MathF.Cos(ang) * 5.5f), target, Vector3.UnitY, 46, CameraProjection.Perspective);
        Showcase.Render(a, cam, titleCast, t);
        int W = GetScreenWidth(), H = GetScreenHeight();
        DrawRectangleGradientH(0, 0, W / 2 + 120, H, U.C(0, 0, 0, 200), U.C(0, 0, 0, 0));
        if (!menu) return;
        Txt(GameDef.Title, 70, 80, GameDef.Title.Length > 12 ? 70 : 110, U.C(255, 205, 70));
        Txt("One school boy. One gang. One clock.", 76, 200, 26, U.C(235, 235, 235));
        string[] items = { "STORY MODE", "QUICK FIGHT", "CONTROLS", "SETTINGS", "QUIT" };
        for (int i = 0; i < items.Length; i++)
        {
            bool sel = i == MenuIndex;
            int y = 300 + i * 62;
            if (sel) DrawRectangle(60, y - 8, 360, 50, U.C(255, 205, 70, 40));
            if (sel) DrawRectangle(60, y - 8, 6, 50, U.C(255, 205, 70));
            Txt(items[i], 84, y, 34, sel ? U.C(255, 220, 120) : U.C(200, 200, 200));
        }
        Txt("Arrows / W S to choose, ENTER to select", 76, H - 60, 18, U.C(180, 180, 180));
        Txt("C# + raylib", W - 30, H - 40, 16, U.C(160, 160, 160), 2);
    }

    void DrawControls()
    {
        int W = GetScreenWidth(), H = GetScreenHeight();
        DrawRectangle(0, 0, W, H, U.C(0, 0, 0, 170));
        Txt("CONTROLS", W / 2, 60, 56, U.C(255, 205, 70), 1);
        string[,] rows =
        {
            { "Move (momentum: lean into turns, plant to stop)", "W A S D  /  left stick" },
            { "Sprint  /  walk", "hold SHIFT  /  hold ALT   (LB / stick tilt)" },
            { "Camera", "Mouse  /  arrow keys  /  right stick" },
            { "Punch (jab - cross - hook - uppercut)", "J  /  left mouse  /  X" },
            { "Kick (again: side kick, jump kick; after a punch: roundhouse)", "K  /  right mouse  /  Y" },
            { "Block (tap just before a hit to counter)", "CTRL, C or L  /  RB" },
            { "Focus strike: slow motion + close-up (hold, then attack)", "Q  /  LT" },
            { "Dodge roll", "SPACE  /  A" },
            { "Pick up / throw weapon, grab a brick", "E  /  B" },
            { "Stomp a downed thug", "Punch near him" },
            { "Pause", "ESC or P  /  START" },
        };
        for (int i = 0; i < rows.GetLength(0); i++)
        {
            int y = 130 + i * 40;
            Txt(rows[i, 0], W / 2 - 40, y, 22, U.C(230, 230, 230), 2);
            Txt(rows[i, 1], W / 2 + 10, y, 22, U.C(255, 210, 120));
        }
        Txt("Balance: every hit drains it. Run out and you go down. Hard hits into walls and props hurt extra.", W / 2, H - 140, 18, U.C(200, 200, 200), 1);
        Txt("Stamina: punches, kicks and rolls cost it. Winded fighters hit weaker and slower.", W / 2, H - 112, 18, U.C(200, 200, 200), 1);
        Txt("ENTER / ESC to go back", W / 2, H - 60, 20, U.C(180, 180, 180), 1);
    }

    // ---------------------------------------------------------------- story
    void DrawStory(float t)
    {
        var s = storyNow[StoryIndex];
        var a = ShowArena(s.Arena);
        if (storyCastFor != StoryIndex) { storyCast = s.Cast(); storyCastFor = StoryIndex; }
        Env env = a.Env;
        if (s.Mood != null)
        {
            env = new Env { SkyTop = a.Env.SkyTop, SkyBottom = a.Env.SkyBottom, SunDir = a.Env.SunDir, SunCol = a.Env.SunCol, SunPower = a.Env.SunPower, AmbSky = a.Env.AmbSky, AmbGround = a.Env.AmbGround, Fog = a.Env.Fog, FogDensity = a.Env.FogDensity, Lights = new List<PLight>(a.Env.Lights) };
            s.Mood(env);
        }
        float drift = MathF.Sin(t * 0.25f) * s.Drift;
        var cam = new Camera3D(s.CamPos + new Vector3(drift, 0, 0), s.CamTarget, Vector3.UnitY, s.Fov, CameraProjection.Perspective);
        Showcase.Render(a, cam, storyCast, t, null, env);
        int W = GetScreenWidth(), H = GetScreenHeight();
        DrawRectangle(0, 0, W, 60, Color.Black);
        DrawRectangle(0, H - 170, W, 170, U.C(0, 0, 0, 225));
        int shown = Math.Min(s.Text.Length, (int)storyType);
        int y = H - 140;
        if (s.Speaker.Length > 0) { Txt(s.Speaker, 70, y - 6, 22, U.C(255, 120, 100)); y += 26; }
        foreach (var line in Wrap(s.Text.Substring(0, shown), 30, W - 140)) { Txt(line, 70, y, 30, Color.White); y += 38; }
        Txt($"{StoryIndex + 1}/{storyNow.Count}    ENTER continue    ESC skip", W - 40, H - 34, 16, U.C(170, 170, 170), 2);
    }

    static List<string> Wrap(string text, int size, int width)
    {
        var lines = new List<string>(); var cur = "";
        foreach (var w in text.Split(' '))
        {
            var test = cur.Length == 0 ? w : cur + " " + w;
            if (MeasureText(test, size) > width && cur.Length > 0) { lines.Add(cur); cur = w; } else cur = test;
        }
        if (cur.Length > 0) lines.Add(cur);
        return lines;
    }

    // ---------------------------------------------------------------- arena select
    void DrawSelect(float t)
    {
        var a = ShowArena(ArenaIndex);
        Rules.Restore(); a.ArenaRules?.Invoke();       // what is shown is this arena's game: its clock, its boss
        if (selectCastFor != ArenaIndex)
        {
            selectCastFor = ArenaIndex;
            selectCast = new List<Actor>
            {
                new Actor(a.HeroStart, 0, Looks.Hero(), Anim.Guard).Facing(a.VickySpot),
            };
            if (Rules.Boss) selectCast.Add(new Actor(a.VickySpot, 0, a.Boss != null ? new Enemy(a.Boss, 0).Look : Looks.Vicky(), Anim.ArmsCrossed).Facing(a.HeroStart));
            // who is fought there: the built-in game's four kinds, or (a game from a folder) the kinds of this arena's roster
            var defs = GameDef.Active ? a.Roster.Distinct().Take(4).ToArray() : EnemyDef.Of(EKind.Thug, EKind.Stick, EKind.Runner, EKind.Brawler);
            var kinds = defs.Select(d => d.Kind).ToArray();
            foreach (var gp in a.Guards) if (gp.Route.Length > 0) selectCast.Add(new Actor(gp.Route[0], 0, new Enemy(gp.Kind, 30 + selectCast.Count).Look, Anim.Relaxed, gp.Kind.Scale).Facing(gp.Route.Length > 1 ? gp.Route[1] : a.HeroStart));
            float hy = U.YawTo(a.HeroStart, a.VickySpot);
            for (int i = 0; i < kinds.Length; i++)
            {
                var p = a.HeroStart + U.Dir(hy + 1.0f + i * 1.3f) * 2.8f;
                foreach (var pr in a.Props) if (pr.Collides && pr.Contains(p, 0.6f)) p = a.HeroStart + U.Dir(hy + 1.0f + i * 1.3f) * 1.9f;
                var k = kinds[i];
                Func<float, Pose> pose = i % 2 == 0 ? Anim.Guard : Anim.Taunt;
                if (k == EKind.Stick) pose = tt => { var pp = Anim.Guard(tt); pp.RShP = 55; pp.RElb = 75; return pp; };
                selectCast.Add(new Actor(p, 0, GameDef.Active ? new Enemy(defs[i], 30 + i + ArenaIndex * 5).Look : Looks.Gang(k, 30 + i + ArenaIndex * 5), pose, defs[i].Scale, k == EKind.Stick ? ItemKind.Lathi : null).Facing(a.HeroStart));
            }
        }
        float ang = t * 0.1f;
        var c = new Vector3((a.MinX + a.MaxX) / 2, 0, (a.MinZ + a.MaxZ) / 2);
        float r = MathF.Max(a.MaxX - a.MinX, a.MaxZ - a.MinZ) * 0.85f;
        var cam = new Camera3D(c + new Vector3(MathF.Sin(ang) * r, r * 0.62f, -MathF.Cos(ang) * r), c + new Vector3(0, -1, 0), Vector3.UnitY, 48, CameraProjection.Perspective);
        var items = a.ItemSpawns.Select(s => new Item(s.kind, s.pos)).ToList();
        Showcase.Render(a, cam, selectCast, t, items);

        int W = GetScreenWidth(), H = GetScreenHeight();
        DrawRectangleGradientH(0, 0, 640, H, U.C(0, 0, 0, 215), U.C(0, 0, 0, 0));
        Txt("CHOOSE YOUR BATTLEGROUND", 50, 36, 26, U.C(200, 200, 200));
        Txt($"<  {ArenaIndex + 1} / {Arenas.All.Length}  >", 50, 80, 22, a.Accent);
        Txt(a.Name, 50, 112, 48, Color.White);
        Txt(a.Place, 50, 168, 20, a.Accent);
        int y = 204;
        foreach (var line in Wrap(a.Blurb, 20, 540)) { Txt(line, 50, y, 20, U.C(225, 225, 225)); y += 26; }
        y += 14;
        if (a.Features.Length > 0) { Txt("WHAT'S HERE", 50, y, 18, U.C(170, 170, 170)); y += 28; }
        foreach (var f in a.Features) { DrawRectangle(52, y + 7, 8, 8, a.Accent); Txt(f, 70, y, 20, U.C(235, 235, 235)); y += 28; }
        y += 20;
        Txt("DIFFICULTY", 50, y, 18, U.C(170, 170, 170)); y += 28;
        string[] dn = { "EASY", "NORMAL", "HARD" };
        for (int i = 0; i < 3; i++)
        {
            bool sel = (int)Difficulty == i;
            var lim = Rules.At(Rules.Clock, (Diff)i);
            Txt(lim > 0 ? $"{dn[i]}   {U.Clock(lim)}" : dn[i], 70, y, 22, sel ? U.C(255, 220, 120) : U.C(150, 150, 150));
            if (sel) DrawRectangle(52, y + 4, 8, 14, U.C(255, 220, 120));
            y += 30;
        }
        y += 10;
        { var bits = new List<string>(); if (a.Roster.Length > 0) bits.Add($"Gang: {a.Roster.Length}" + (Rules.Boss ? " + " + (a.Boss?.Title ?? GameDef.NameOf("boss", "Vicky")) : "")); if (a.Guards.Count > 0) bits.Add($"Guards: {a.Guards.Count}"); if (a.Pickups.Count > 0) bits.Add($"To find: {a.Pickups.Count}"); if (a.Objective != null) bits.Add(a.Objective); Txt(string.Join("    ", bits), 50, y, 20, U.C(220, 220, 220)); y += 28; }
        if (Best.TryGetValue(a.Id, out var best)) Txt(Rules.Clock.Any(c => c > 0) ? $"Best: finished with {U.Clock(best)} to spare" : "Done", 50, y, 20, U.C(140, 230, 140));
        Txt("LEFT / RIGHT arena    UP / DOWN difficulty    ENTER fight    ESC back", W / 2, H - 40, 18, U.C(200, 200, 200), 1);
    }

    // ---------------------------------------------------------------- pause / results
    void DrawPause()
    {
        int W = GetScreenWidth(), H = GetScreenHeight();
        DrawRectangle(0, 0, W, H, U.C(0, 0, 0, 160));
        Txt("PAUSED", W / 2, H / 2 - 170, 64, U.C(255, 205, 70), 1);
        string[] items = { "RESUME", "RESTART FIGHT", "SETTINGS", "ARENA SELECT", "MAIN MENU" };
        for (int i = 0; i < items.Length; i++)
        {
            bool sel = i == PauseIndex;
            Txt(items[i], W / 2, H / 2 - 60 + i * 56, 34, sel ? U.C(255, 220, 120) : U.C(200, 200, 200), 1);
        }
    }

    void DrawResults(bool win)
    {
        int W = GetScreenWidth(), H = GetScreenHeight();
        DrawRectangle(0, 0, W, H, win ? U.C(0, 0, 0, 150) : U.C(25, 0, 0, 225));
        if (win)
        {
            Txt(winTitle ?? Rules.T("victory.title"), W / 2, 70, 80, U.C(255, 215, 90), 1);
            Txt(winSub != null && winTitle != null ? winSub : Rules.T("victory.text"), W / 2, 160, 24, U.C(230, 230, 230), 1);
            float tl = HasClock ? TimeLeft / TimeLimit : 0.5f, hpk = Hero.HP / Hero.MaxHP;
            float score = tl * 0.6f + hpk * 0.4f;
            string grade = score > 0.62f ? "S" : score > 0.45f ? "A" : score > 0.3f ? "B" : "C";
            Txt("GRADE", W / 2 + 280, 222, 20, U.C(200, 200, 200), 1);
            Txt(grade, W / 2 + 280, 248, 110, U.C(255, 215, 90), 1);
            (string, string)[] stats =
            {
                ("Time to spare", U.Clock(TimeLeft) + (NewRecord ? "   NEW BEST" : "")),
                ("Thugs taken down", $"{Hero.KOs}"),
                ("Longest combo", $"{Hero.MaxCombo}"),
                ("Wall & prop slams", $"{Hero.Slams}"),
                ("Thrown off edges", $"{Hero.RingOuts}"),
                ("Counters", $"{Hero.Parries}"),
                ("Damage taken", $"{(int)Hero.DamageTaken}"),
            };
            for (int i = 0; i < stats.Length; i++)
            {
                Txt(stats[i].Item1, W / 2 - 300, 222 + i * 31, 22, U.C(210, 210, 210));
                Txt(stats[i].Item2, W / 2 - 40, 222 + i * 31, 22, U.C(255, 235, 180));
            }
            string[] items = { "NEXT ARENA", "FIGHT AGAIN", "ARENA SELECT", "MAIN MENU" };
            for (int i = 0; i < items.Length; i++) Txt(items[i], W / 2, H - 205 + i * 44, 28, i == MenuIndex ? U.C(255, 220, 120) : U.C(190, 190, 190), 1);
        }
        else
        {
            bool master = DefeatReason == "master";
            string key = DefeatReason is "master" or "clock" or "caught" ? "defeat." + DefeatReason : "defeat";
            bool own = DefeatReason is not ("master" or "clock" or "caught" or "gang");      // a reason of the game's own code: its text
            Txt(Rules.T(own ? "defeat.title" : key + ".title"), W / 2, 110, 76, U.C(255, 70, 60), 1);
            Txt(own ? DefeatReason : Rules.T(key + ".text"), W / 2, 205, 28, U.C(235, 210, 210), 1);
            Txt((GangTotal > 0 ? $"Gang beaten: {GangDown} / {GangTotal}     " : "") + (PickupsTotal > 0 ? $"Found: {Collected} / {PickupsTotal}     " : "") + (master || !HasClock ? "" : $"Time left: {U.Clock(TimeLeft)}"), W / 2, 270, 24, U.C(220, 220, 220), 1);
            string[] items = { "TRY AGAIN", "ARENA SELECT", "MAIN MENU" };
            for (int i = 0; i < items.Length; i++) Txt(items[i], W / 2, H - 230 + i * 50, 32, i == MenuIndex ? U.C(255, 220, 120) : U.C(190, 190, 190), 1);
        }
    }
}
