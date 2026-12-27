using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor.Trail;

/// <summary>
/// The side-on game on a touch screen. Left thumb: a stick that appears where the thumb lands - sideways to walk,
/// pushed to its edge to run, up for doors and ladders, down to drop or climb down. Right thumb: JUMP, USE (held:
/// take hold of a crate), CROUCH (a switch). PAUSE in the top corner. In menus and on notes a tap is the choice.
///
/// It reads raylib's touch points, so it is the same code on a phone and on a desktop touch screen; it shows itself
/// the first time a finger touches (always on Android). VIEWWOR_TOUCH=1 shows it on a desktop and lets the mouse
/// stand in for one finger (for trying the layout and for the test pictures).
/// </summary>
public static class TrailTouch
{
    static readonly bool Forced = Environment.GetEnvironmentVariable("VIEWWOR_TOUCH") == "1";
    /// <summary>The controls are shown and read.</summary>
    public static bool On =
#if LASTBELL_ANDROID
        true;
#else
        Forced;
#endif

    enum Role { None, Stick, Jump, Use, Crouch, Pause, Tap }
    struct Finger { public int Id; public Role Role; public Vector2 Down, Last; public bool Seen; }
    static readonly Finger[] fingers = new Finger[8]; static int count;
    static Vector2 stickBase; static bool stickHeld;

    // what the game reads
    public static float X, Y;                       // the stick, -1..1 (Y up is positive)
    public static bool Run, UseHeld, Crouch;
    public static bool JumpPressed, UsePressed, PausePressed, Tapped;
    public static Vector2 TapPos;

    static float W => GetScreenWidth();
    static float H => GetScreenHeight();
    static float S => MathF.Min(W, H);
    static float X0 => W * DeviceScreen.SafeLeft;
    static float UW => W * (1f - DeviceScreen.SafeLeft - DeviceScreen.SafeRight);
    static float Fx(float f) => X0 + UW * f;
    static float StickR => S * 0.15f;
    static Vector2 StickRest => new(Fx(0.15f), H * 0.72f);
    static Vector2 Pos(Role r) => r switch
    {
        Role.Jump => new Vector2(Fx(0.925f), H * 0.76f),
        Role.Use => new Vector2(Fx(0.795f), H * 0.87f),
        Role.Crouch => new Vector2(Fx(0.935f), H * 0.52f),
        _ => new Vector2(Fx(0.955f), H * 0.075f),
    };
    static float Rad(Role r) => r switch { Role.Jump => S * 0.085f, Role.Pause => S * 0.042f, _ => S * 0.068f };
    static readonly Role[] Buttons = { Role.Jump, Role.Use, Role.Crouch, Role.Pause };

    /// <summary>Once a frame, before the game reads it. inGame: the play controls are live (otherwise every touch is a tap).</summary>
    public static void Frame(bool inGame)
    {
        JumpPressed = UsePressed = PausePressed = Tapped = false;
        int n = GetTouchPointCount();
        bool mouse = Forced && n == 0;
        if (n > 0) On = true;
        if (!On) return;
        for (int k = 0; k < count; k++) fingers[k].Seen = false;
        int total = mouse ? (IsMouseButtonDown(MouseButton.Left) ? 1 : 0) : Math.Min(n, fingers.Length);
        UseHeld = false; stickHeld = false;
        for (int i = 0; i < total; i++)
        {
            var p = mouse ? GetMousePosition() : GetTouchPosition(i);
            int id = mouse ? 99 : GetTouchPointId(i);
            int at = -1;
            for (int k = 0; k < count; k++) if (fingers[k].Id == id) { at = k; break; }
            if (at < 0)
            {   // a finger comes down: what it is for is decided by where
                if (count >= fingers.Length) continue;
                var f = new Finger { Id = id, Down = p, Last = p, Role = Role.Tap };
                if (inGame)
                {
                    Role hit = Role.None; float best = float.MaxValue;
                    foreach (var b in Buttons) { float d = Vector2.Distance(p, Pos(b)); if (d < Rad(b) * 1.25f && d < best) { best = d; hit = b; } }
                    if (hit != Role.None) f.Role = hit;
                    else if (p.X < W * 0.5f && !HasRole(Role.Stick))
                    {
                        f.Role = Role.Stick; float r = StickR;
                        stickBase = Vector2.Distance(p, StickRest) < r ? StickRest
                                  : new Vector2(Math.Clamp(p.X, X0 + r, W * 0.5f), Math.Clamp(p.Y, r, H - r));
                    }
                    else f.Role = Role.None;
                    if (f.Role == Role.Jump) JumpPressed = true;
                    if (f.Role == Role.Use) UsePressed = true;
                    if (f.Role == Role.Crouch) Crouch = !Crouch;
                    if (f.Role == Role.Pause) PausePressed = true;
                }
                at = count; fingers[count++] = f;
            }
            fingers[at].Last = p; fingers[at].Seen = true;
            if (fingers[at].Role == Role.Use) UseHeld = true;
            if (fingers[at].Role == Role.Stick)
            {
                stickHeld = true;
                var d = (p - stickBase) / StickR; float l = d.Length(); if (l > 1) d /= l;
                X = MathF.Abs(d.X) < 0.22f ? 0 : d.X; Y = MathF.Abs(d.Y) < 0.22f ? 0 : -d.Y;
                Run = l > 0.92f && MathF.Abs(d.X) > 0.6f;
            }
        }
        // fingers that lifted
        for (int k = count - 1; k >= 0; k--)
        {
            if (fingers[k].Seen) continue;
            if (fingers[k].Role == Role.Tap && Vector2.Distance(fingers[k].Down, fingers[k].Last) < S * 0.06f) { Tapped = true; TapPos = fingers[k].Last; }
            fingers[k] = fingers[--count];
        }
        if (!stickHeld) { X = Y = 0; Run = false; }
        if (!inGame) { X = Y = 0; Run = UseHeld = false; }
    }

    static bool HasRole(Role r) { for (int k = 0; k < count; k++) if (fingers[k].Role == r) return true; return false; }
    static bool Down(Role r) => HasRole(r);

    /// <summary>The controls, drawn over the game (not over a menu or a note).</summary>
    public static void Draw(string useLabel)
    {
        if (!On) return;
        var ring = new Color(232, 226, 210, 70); var fill = new Color(232, 226, 210, 26); var lit = new Color(241, 223, 180, 90);
        var c = stickHeld ? stickBase : StickRest;
        DrawCircleV(c, StickR, fill); DrawCircleLinesV(c, StickR, ring);
        DrawCircleV(c + new Vector2(X, -Y) * StickR * 0.7f, StickR * 0.36f, stickHeld ? lit : ring);
        foreach (var b in Buttons)
        {
            var p = Pos(b); float r = Rad(b);
            bool on = b == Role.Crouch ? Crouch : Down(b);
            DrawCircleV(p, r, on ? lit : fill); DrawCircleLinesV(p, r, ring);
            string s = b switch { Role.Jump => "JUMP", Role.Use => useLabel, Role.Crouch => "CROUCH", _ => "II" };
            int size = (int)(S * (b == Role.Pause ? 0.032f : 0.026f)), w = MeasureText(s, size);
            DrawText(s, (int)(p.X - w / 2f), (int)(p.Y - size / 2f), size, new Color(232, 226, 210, on ? 255 : 170));
        }
    }
}
