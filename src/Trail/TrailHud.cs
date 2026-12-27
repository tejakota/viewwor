using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor.Trail;

/// <summary>Nearly empty: the chapter's name and objective (fading), prompts, evidence notes, chapter cards, the
/// pause menu, a vignette when she is hunted, fades.</summary>
public sealed class TrailHud
{
    static readonly Color Ink = new(232, 226, 210, 255), Quiet = new(154, 166, 171, 255), Gold = new(201, 178, 124, 255);
    readonly TrailGame game;
    string chapter = "", objective = "", prompt = "", toast = "", cardTitle = "", cardLine = "", noteTitle = "", noteText = "";
    float topFade, toastT = 99, cardT = 99, cardHold = 4, fadeIn = 1.2f, fadeOut = -1, fadeOutLen = 1, vig, noteT = -1, idleT;
    readonly Queue<(string, string)> seq = new(); Action seqCb; bool seqOn;
    public bool Paused; int pauseSel;
    public TrailHud(TrailGame g) { game = g; }

    public void SetChapter(int i, string title, string obj) { chapter = $"CHAPTER {i + 1}  -  {title.ToUpperInvariant()}"; Objective(obj); }
    public void Objective(string text) { objective = text; topFade = 6; }
    public void Prompt(string text) => prompt = text;
    public void Toast(string text) { toast = text; toastT = 0; }
    public void Vignette(float k) => vig = k;
    public void FadeOut(float time) { fadeOut = 0; fadeOutLen = time; }
    public bool Blocking => seqOn || Paused || noteT >= 0;
    public void Card(string title, string line, float time = 4) { cardTitle = title; cardLine = line; cardT = 0; cardHold = time; }
    public void Note(string title, string text, bool show) { if (show) { noteTitle = title; noteText = text; noteT = 0; } else Toast(title); }
    public void Sequence(List<(string, string)> cards, Action cb)
    {
        seq.Clear(); foreach (var c in cards) seq.Enqueue(c); seqCb = cb; seqOn = true; NextCard();
    }
    void NextCard()
    {
        if (seq.Count == 0) { seqOn = false; seqCb?.Invoke(); seqCb = null; return; }
        var c = seq.Dequeue(); Card(c.Item1, c.Item2, 4.5f);
    }
    public bool Idle(float secs) { idleT += GetFrameTime(); return idleT > secs; }

    public void Update(float dt)
    {
        topFade = MathF.Max(0, topFade - dt); toastT += dt; fadeIn = MathF.Max(0, fadeIn - dt);
        if (fadeOut >= 0) fadeOut += dt;
        if (cardT < 99) { cardT += dt; if (cardT > 0.6f + cardHold + 1.2f) { cardT = 99; if (seqOn) NextCard(); } }
        if (noteT >= 0) { noteT += dt; if (noteT > 0.4f && (TrailTouch.Tapped || IsKeyPressed(KeyboardKey.E) || IsKeyPressed(KeyboardKey.Enter) || IsKeyPressed(KeyboardKey.Space) || IsGamepadButtonPressed(0, GamepadButton.RightFaceDown))) noteT = -1; }
        if (Paused)
        {
            if (IsKeyPressed(KeyboardKey.Down) || IsKeyPressed(KeyboardKey.S)) pauseSel = (pauseSel + 1) % 3;
            if (IsKeyPressed(KeyboardKey.Up) || IsKeyPressed(KeyboardKey.W)) pauseSel = (pauseSel + 2) % 3;
        }
    }

    /// <summary>The pause menu's choice this frame: 0 nothing, 1 resume, 2 restart from the checkpoint, 3 to the title.</summary>
    public int PauseChoice()
    {
        if (!Paused) return 0;
        if (IsKeyPressed(KeyboardKey.Escape)) { Paused = false; return 1; }
        if (TrailTouch.Tapped)
        {   // a tap on a line is that choice
            int y = GetScreenHeight() / 2 - 110;
            for (int i = 0; i < 3; i++)
                if (MathF.Abs(TrailTouch.TapPos.Y - (y + 86 + i * 40)) < 20 && MathF.Abs(TrailTouch.TapPos.X - GetScreenWidth() / 2f) < 200) { Paused = false; return i + 1; }
        }
        if (IsKeyPressed(KeyboardKey.Enter) || IsKeyPressed(KeyboardKey.Space)) { Paused = false; return pauseSel + 1; }
        return 0;
    }
    public void PauseMenu() { Paused = true; pauseSel = 0; }

    static void Center(string s, int y, int size, Color c) { int w = MeasureText(s, size); DrawText(s, (GetScreenWidth() - w) / 2 + 1, y + 2, size, new Color(0, 0, 0, (int)(c.A * 0.6f))); DrawText(s, (GetScreenWidth() - w) / 2, y, size, c); }
    static Color A(Color c, float a) => new(c.R, c.G, c.B, (byte)(255 * Math.Clamp(a, 0, 1)));

    static IEnumerable<string> Wrap(string text, int size, int width)
    {
        string cur = "";
        foreach (var w in text.Split(' '))
        {
            string test = cur.Length > 0 ? cur + " " + w : w;
            if (MeasureText(test, size) > width && cur.Length > 0) { yield return cur; cur = w; } else cur = test;
        }
        if (cur.Length > 0) yield return cur;
    }

    public void Draw()
    {
        int W = GetScreenWidth(), H = GetScreenHeight();
        // vignette: darker at the edges, redder as they close in
        if (vig > 0.01f || true)
        {
            var edge = new Color((int)(4 + 70 * vig), 3, 5, (int)(120 + 90 * vig)); var clear = new Color(0, 0, 0, 0);
            DrawRectangleGradientV(0, 0, W, H / 5, edge, clear); DrawRectangleGradientV(0, H - H / 5, W, H / 5, clear, edge);
            DrawRectangleGradientH(0, 0, W / 7, H, edge, clear); DrawRectangleGradientH(W - W / 7, 0, W / 7, H, clear, edge);
        }
        float ta = Math.Clamp(topFade / 1.5f, 0.0f, 1);
        if (ta > 0) { DrawText(chapter, 36, 28, 14, A(Gold, ta)); DrawText(objective, 36, 48, 22, A(Ink, ta)); }
        if (prompt != "") Center(TrailTouch.On && prompt.Length > 3 && prompt[1] == ' ' && prompt[2] == ' ' ? "USE" + prompt[1..] : prompt, H - 78, 20, new Color(241, 223, 180, 255));
        if (toastT < 3.7f) { float a = toastT < 1.2f ? 1 : 1 - (toastT - 1.2f) / 2.5f; int w = MeasureText(toast, 16); DrawText(toast, W - 36 - w, H - 56, 16, A(Gold, a)); }
        if (noteT >= 0)
        {
            int pw = Math.Min(680, W - 80), x = (W - pw) / 2, y = H / 2 - 120;
            DrawRectangle(x, y, pw, 240, new Color(13, 19, 23, 245)); DrawRectangleLines(x, y, pw, 240, new Color(67, 82, 91, 255));
            DrawText(noteTitle, x + 36, y + 28, 24, Gold); int ly = y + 70;
            foreach (var line in Wrap(noteText, 18, pw - 72)) { DrawText(line, x + 36, ly, 18, Ink); ly += 26; }
            DrawText(TrailTouch.On ? "tap to put it away" : "E  put it away", x + 36, y + 200, 15, Quiet);
        }
        if (cardT < 99)
        {
            float a = cardT < 0.6f ? cardT / 0.6f : cardT < 0.6f + cardHold ? 1 : 1 - (cardT - 0.6f - cardHold) / 1.2f;
            DrawRectangle(0, 0, W, H, A(new Color(2, 3, 5, 255), a));
            Center(cardTitle, H / 2 - 44, 36, A(Ink, a));
            int ly = H / 2 + 8; foreach (var line in Wrap(cardLine, 18, 760)) { Center(line, ly, 18, A(Quiet, a)); ly += 26; }
        }
        if (fadeIn > 0) DrawRectangle(0, 0, W, H, A(Color.Black, fadeIn / 1.2f));
        if (fadeOut >= 0) DrawRectangle(0, 0, W, H, A(Color.Black, fadeOut / fadeOutLen));
        if (Paused)
        {
            DrawRectangle(0, 0, W, H, new Color(0, 0, 0, 150));
            int x = W / 2 - 200, y = H / 2 - 110;
            DrawRectangle(x, y, 400, 220, new Color(13, 19, 23, 245)); DrawRectangleLines(x, y, 400, 220, new Color(67, 82, 91, 255));
            Center("PAUSED", y + 24, 22, Gold);
            string[] items = { "Resume", "Restart from the checkpoint", "Leave to the title" };
            for (int i = 0; i < 3; i++) Center((i == pauseSel ? "> " : "") + items[i], y + 76 + i * 40, 20, i == pauseSel ? Ink : Quiet);
        }
    }

    /// <summary>The chapter line of the title screen under a point, or -1.</summary>
    public static int TitleLineAt(Vector2 p)
    {
        int H = GetScreenHeight();
        for (int i = 0; i < TrailGame.Chapters.Length; i++) if (MathF.Abs(p.Y - (H / 6 + 121 + i * 36)) < 18) return i;
        return -1;
    }

    public static void DrawTitle(TrailGame g, int sel)
    {
        int W = GetScreenWidth(), H = GetScreenHeight();
        ClearBackground(new Color(5, 8, 11, 255));
        Center(GameDef.Title.ToUpperInvariant(), H / 6, 48, Ink);
        for (int i = 0; i < TrailGame.Chapters.Length; i++)
        {
            bool open = i < g.Save.Unlocked; var c = !open ? new Color(60, 66, 70, 255) : i == sel ? Ink : Quiet;
            Center($"{(i == sel ? "> " : "")}{i + 1}.  {TrailGame.Chapters[i].title}", H / 6 + 110 + i * 36, 22, c);
        }
        Center(TrailTouch.On ? "tap a chapter to begin" : "Up / Down to choose, Enter to begin, Esc to leave", H - 60, 16, Quiet);
        Center($"evidence found: {g.Save.Evidence.Count}", H - 90, 16, Gold);
    }
}
