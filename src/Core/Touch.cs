using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>
/// On-screen touch controls for the Android build, laid out like PUBG Mobile. Drawn on top of the game
/// every frame (from GameUI.Draw, just before EndDrawing) and merged into the InputFrame (from Inp.Read).
///
/// Fight mode:
///   LEFT half  - movement joystick. The icon rests bottom-left; a thumb landing anywhere on the left half
///                picks it up there (it follows the thumb, and returns to rest when released).
///   RIGHT half - the whole pane is the camera: drag anywhere on it to look around. The action buttons sit
///                on top of it: PUNCH / KICK (big), DODGE, BLOCK (hold), RUN (hold), USE, FOCUS (tap to arm
///                the slow-motion strike), PAUSE top-right. Like PUBG's fire button, a thumb that presses
///                PUNCH or KICK can keep sliding to steer the camera.
/// Each finger is given its role when it touches down and keeps it until it lifts, so a camera swipe that
/// passes over a button never presses it, and a joystick thumb that strays right never turns the camera.
/// Menu mode: the joystick becomes a D-pad, and CONFIRM / BACK buttons replace the action cluster.
/// On desktop this class compiles to empty stubs, so the game is byte-for-byte unchanged there.
/// </summary>
public static class Touch
{
#if LASTBELL_ANDROID
    // ---------------------------------------------------------------- tuning
    const float Dead = 0.18f;          // joystick dead-zone (fraction of its radius)
    const int MaxPts = 10;
    const float ArmTimeout = 4f;       // seconds an armed FOCUS waits for an attack
    const float YawPerWidth = 4.4f;    // radians of turn for a swipe across the full screen width
    const float PitchPerHeight = 1.8f; // radians of tilt for a swipe across the full screen height
    const float SteerSlop = 0.012f;    // fraction of screen width a button thumb must slide before it steers

    // ---------------------------------------------------------------- per-finger roles
    enum Role { None, Stick, Button, Camera }
    struct Finger { public int Id; public Role Role; public int Btn; public Vector2 Last, Down; public bool Steering; }
    static Finger[] fingers = new Finger[MaxPts], nextFingers = new Finger[MaxPts];   // swapped each frame, never reallocated
    static int fingerCount;

    static Vector2 stickBase;          // where the joystick is centred while held
    static Vector2 stickKnob;          // the knob, for drawing
    static bool stickHeld;

    // raw "finger is on it" state this frame and last frame; taps fire on the rising edge only,
    // like IsKeyPressed on desktop (otherwise a held button repeats every frame)
    static bool rLight, rHeavy, rDodge, rInteract, rPause, rConfirm, rBack, rFocus, rUp, rDown, rLeft, rRight;
    static bool pLight, pHeavy, pDodge, pInteract, pPause, pConfirm, pBack, pFocus, pUp, pDown, pLeft, pRight;
    static bool tBlockHeld, tSprintHeld;
    static bool menuMode;             // remembers which layout to draw

    // FOCUS (slow-motion strike): on desktop Q is held by the other hand while attacking. A thumb
    // can't hold FOCUS and press PUNCH at once, so here a tap ARMS it: the next punch or kick is a
    // focus strike, and it stays armed through that slow-motion window so follow-ups chain, as
    // holding Q does. Tap again to cancel.
    static bool focusArmed, focusSeen;
    static float armedFor;

    // ---------------------------------------------------------------- layout helpers
    static float W => GetScreenWidth();
    static float H => GetScreenHeight();
    static float S => MathF.Min(W, H);
    // the part of the width clear of a camera notch (the game draws edge to edge, beside the notch)
    static float X0 => W * DeviceScreen.SafeLeft;
    static float UW => W * (1f - DeviceScreen.SafeLeft - DeviceScreen.SafeRight);
    static float X(float f) => X0 + UW * f;

    static Vector2 StickRest => new(X(0.16f), H * 0.72f);
    static float StickR => S * 0.15f;

    const int BtnPunch = 0, BtnKick = 1, BtnDodge = 2, BtnBlock = 3, BtnRun = 4, BtnUse = 5,
        BtnOk = 6, BtnBack = 7, BtnPause = 8, BtnFocus = 9;
    static int[] FightButtons = { BtnPunch, BtnKick, BtnDodge, BtnBlock, BtnRun, BtnUse, BtnFocus, BtnPause };

    // ---------------------------------------------------------------- a game's own buttons
    // A game with moves of its own (an elbow, a knee, a low kick) adds a button for each: a short label, and where it
    // sits as fractions of the screen (x across the part clear of the notch, y down). Extra(i) is true on the frame
    // button i is pressed. They are drawn and touched with the fight buttons.
    const int BtnExtra = 10;
    static readonly List<(string Label, float X, float Y)> extras = new();
    static bool[] rExtra = new bool[0], pExtra = new bool[0];
    public static int AddExtra(string label, float x, float y)
    {
        extras.Add((label, x, y));
        rExtra = new bool[extras.Count]; pExtra = new bool[extras.Count];
        FightButtons = FightButtons.Append(BtnExtra + extras.Count - 1).ToArray();
        return extras.Count - 1;
    }
    public static bool Extra(int i) => i >= 0 && i < rExtra.Length && rExtra[i] && !pExtra[i];
    static readonly int[] MenuButtons = { BtnOk, BtnBack };

    static Vector2 BtnPos(int i) => i switch
    {
        BtnPunch => new Vector2(X(0.855f), H * 0.74f),
        BtnKick  => new Vector2(X(0.955f), H * 0.575f),
        BtnDodge => new Vector2(X(0.755f), H * 0.865f),
        BtnBlock => new Vector2(X(0.945f), H * 0.885f),
        BtnRun   => new Vector2(X(0.855f), H * 0.50f),
        BtnUse   => new Vector2(X(0.755f), H * 0.65f),
        BtnFocus => new Vector2(X(0.955f), H * 0.385f),
        BtnOk    => new Vector2(X(0.5f), H * 0.90f),
        BtnBack  => new Vector2(X(0.5f), H * 0.75f),
        >= BtnExtra => new Vector2(X(extras[i - BtnExtra].X), H * extras[i - BtnExtra].Y),
        _        => new Vector2(X(0.955f), H * 0.065f),   // PAUSE
    };

    static float BtnR(int i) => i switch
    {
        BtnPunch or BtnKick => S * 0.08f,
        BtnOk or BtnBack => S * 0.06f,
        BtnPause => S * 0.04f,
        >= BtnExtra => S * 0.05f,
        _ => S * 0.062f,
    };

    static int HitButton(Vector2 p, int[] set)
    {
        int best = -1; float bd = float.MaxValue;
        foreach (int i in set)
        {
            float d = Vector2.Distance(p, BtnPos(i));
            if (d < BtnR(i) * 1.2f && d < bd) { bd = d; best = i; }
        }
        return best;
    }

    static bool CanFocus()
    {
        var g = Game.I;
        return g != null && g.Hero != null && (g.Hero.Focus >= Player.FocusCost || g.FocusActive);
    }

    // ---------------------------------------------------------------- per-frame read (called from Inp.Read)
    public static void Frame(ref InputFrame f, bool fightMode, ref float mx, ref float my)
    {
        if (menuMode != !fightMode) fingerCount = 0;    // layout changed: let every finger lift and re-touch
        menuMode = !fightMode;
        pLight = rLight; pHeavy = rHeavy; pDodge = rDodge; pInteract = rInteract; pPause = rPause;
        pConfirm = rConfirm; pBack = rBack; pFocus = rFocus; pUp = rUp; pDown = rDown; pLeft = rLeft; pRight = rRight;
        rLight = rHeavy = rDodge = rInteract = rPause = rConfirm = rBack = rFocus = false;
        for (int k = 0; k < rExtra.Length; k++) { pExtra[k] = rExtra[k]; rExtra[k] = false; }
        rUp = rDown = rLeft = rRight = false;
        tBlockHeld = tSprintHeld = false;
        float camYaw = 0, camPitch = 0;
        stickHeld = false;

        int n = Math.Min(GetTouchPointCount(), MaxPts);
        var next = nextFingers;
        int[] buttons = fightMode ? FightButtons : MenuButtons;
        bool stickTaken = false;

        for (int i = 0; i < n; i++)
        {
            Vector2 p = GetTouchPosition(i);
            int id = GetTouchPointId(i);

            // the role this finger already has, or a new one decided by where it touched down
            Finger fg = default; bool known = false;
            for (int k = 0; k < fingerCount; k++) if (fingers[k].Id == id) { fg = fingers[k]; known = true; break; }
            if (!known)
            {
                fg = new Finger { Id = id, Last = p, Down = p, Btn = -1 };
                int b = HitButton(p, buttons);
                if (b >= 0) { fg.Role = Role.Button; fg.Btn = b; }
                else if (p.X < W * 0.5f && !stickTaken && !FingerHasRole(Role.Stick))
                {
                    fg.Role = Role.Stick;
                    // pick the joystick up where the thumb landed (kept fully on screen)
                    float r = StickR;
                    stickBase = Vector2.Distance(p, StickRest) < r ? StickRest
                        : new Vector2(Math.Clamp(p.X, X0 + r, W * 0.5f - r), Math.Clamp(p.Y, r, H - r));
                }
                else if (p.X >= W * 0.5f && fightMode) fg.Role = Role.Camera;
                else fg.Role = Role.None;
            }

            switch (fg.Role)
            {
                case Role.Stick:
                {
                    stickTaken = true; stickHeld = true;
                    float r = StickR;
                    Vector2 d = p - stickBase;
                    float len = d.Length() / r;
                    stickKnob = stickBase + (len > 1 ? d / len : d);
                    if (len > Dead)
                    {
                        float e = MathF.Min((len - Dead) / (1 - Dead), 1f);
                        Vector2 v = Vector2.Normalize(d) * e;
                        if (fightMode) { mx += v.X; my -= v.Y; }   // screen up = forward
                        else
                        {
                            rUp |= v.Y < -0.5f; rDown |= v.Y > 0.5f;
                            rLeft |= v.X < -0.5f; rRight |= v.X > 0.5f;
                        }
                    }
                    break;
                }
                case Role.Button:
                {
                    switch (fg.Btn)
                    {
                        case BtnPunch: rLight = true; break;
                        case BtnKick: rHeavy = true; break;
                        case BtnDodge: rDodge = true; break;
                        case BtnBlock: tBlockHeld = true; break;
                        case BtnRun: tSprintHeld = true; break;
                        case BtnUse: rInteract = true; break;
                        case BtnFocus: rFocus = true; break;
                        case BtnPause: rPause = true; break;
                        case BtnOk: rConfirm = true; break;
                        case BtnBack: rBack = true; break;
                        case >= BtnExtra: rExtra[fg.Btn - BtnExtra] = true; break;
                    }
                    // PUBG fire-button feel: the attack thumb can slide on to steer the camera
                    if (fightMode && fg.Btn is BtnPunch or BtnKick)
                    {
                        if (!fg.Steering && Vector2.Distance(p, fg.Down) > W * SteerSlop) fg.Steering = true;
                        if (fg.Steering) { camYaw -= (p.X - fg.Last.X) / W * YawPerWidth; camPitch += (p.Y - fg.Last.Y) / H * PitchPerHeight; }
                    }
                    break;
                }
                case Role.Camera:
                    camYaw -= (p.X - fg.Last.X) / W * YawPerWidth;
                    camPitch += (p.Y - fg.Last.Y) / H * PitchPerHeight;
                    break;
            }
            fg.Last = p;
            next[i] = fg;
        }
        nextFingers = fingers; fingers = next; fingerCount = n;

        // ---------------- FOCUS: tap toggles "armed"; stays on through the slow-motion strike it starts ----------------
        if (!fightMode) { focusArmed = false; focusSeen = false; }
        else
        {
            if (rFocus && !pFocus)
            {
                if (focusArmed) focusArmed = false;
                else if (CanFocus()) { focusArmed = true; focusSeen = false; armedFor = 0; }
            }
            if (focusArmed)
            {
                bool active = Game.I != null && Game.I.FocusActive;
                if (active) focusSeen = true;
                else if (focusSeen) focusArmed = false;                 // the strike played out
                else if ((armedFor += GetFrameTime()) > ArmTimeout || !CanFocus()) focusArmed = false;
            }
        }

        // merge into the input frame: taps on the rising edge, holds while held
        f.Light |= rLight && !pLight; f.Heavy |= rHeavy && !pHeavy; f.Dodge |= rDodge && !pDodge;
        f.Interact |= rInteract && !pInteract; f.Pause |= rPause && !pPause;
        f.Confirm |= rConfirm && !pConfirm; f.Back |= rBack && !pBack;
        f.Up |= rUp && !pUp; f.Down |= rDown && !pDown; f.Left |= rLeft && !pLeft; f.Right |= rRight && !pRight;
        f.BlockHeld |= tBlockHeld; f.Sprint |= tSprintHeld;
        f.Focus |= focusArmed;
        f.CamYaw += camYaw; f.CamPitch += camPitch;
    }

    static bool FingerHasRole(Role r)
    {
        for (int k = 0; k < fingerCount; k++) if (fingers[k].Role == r) return true;
        return false;
    }

    // ---------------------------------------------------------------- overlay drawing (called from GameUI.Draw)
    public static void Draw()
    {
        Color back = new(18, 20, 26, 66);
        Color edge = new(235, 235, 245, 96);

        // movement joystick: rests bottom-left, follows the thumb while held
        Vector2 b = stickHeld ? stickBase : StickRest;
        Vector2 knob = stickHeld ? stickKnob : b;
        float r = StickR;
        DrawCircle((int)b.X, (int)b.Y, r, back);
        DrawCircleLines((int)b.X, (int)b.Y, r, edge);
        DrawCircle((int)knob.X, (int)knob.Y, r * 0.42f, new Color((byte)235, (byte)235, (byte)245, (byte)(stickHeld ? 120 : 70)));
        DrawCircleLines((int)knob.X, (int)knob.Y, r * 0.42f, edge);

        void Btn(int i, bool held, Color accent, bool dim = false)
        {
            Vector2 p = BtnPos(i); float br = BtnR(i);
            Color fill = held ? new Color(accent.R, accent.G, accent.B, (byte)120) : back;
            DrawCircleV(p, br, fill);
            DrawCircleLines((int)p.X, (int)p.Y, br, held ? accent : edge);
            // solid colours: the symbols are built from overlapping shapes, and see-through ones would show bright seams
            Icon(i, p, br * 0.56f, dim ? new Color((byte)105, (byte)108, (byte)118, (byte)255) : new Color((byte)232, (byte)232, (byte)240, (byte)255));
        }

        if (menuMode)
        {
            Btn(BtnOk, rConfirm, new Color((byte)120, (byte)220, (byte)130, (byte)255));
            Btn(BtnBack, rBack, new Color((byte)230, (byte)140, (byte)120, (byte)255));
        }
        else
        {
            Btn(BtnPunch, rLight, new Color((byte)230, (byte)190, (byte)90, (byte)255));
            Btn(BtnKick, rHeavy, new Color((byte)230, (byte)140, (byte)120, (byte)255));
            Btn(BtnDodge, rDodge, new Color((byte)140, (byte)190, (byte)240, (byte)255));
            Btn(BtnBlock, tBlockHeld, new Color((byte)170, (byte)170, (byte)220, (byte)255));
            Btn(BtnRun, tSprintHeld, new Color((byte)140, (byte)220, (byte)190, (byte)255));
            Btn(BtnUse, rInteract, new Color((byte)200, (byte)200, (byte)200, (byte)255));
            // FOCUS lights up gold while armed, and is dimmed when the focus bar is too low to use it
            Btn(BtnFocus, focusArmed, new Color((byte)255, (byte)200, (byte)70, (byte)255), dim: !focusArmed && !CanFocus());
            Btn(BtnPause, rPause, edge);
            for (int k = 0; k < extras.Count; k++)
            {   // (a game's own buttons carry their label)
                Vector2 p = BtnPos(BtnExtra + k); float br = BtnR(BtnExtra + k);
                DrawCircleV(p, br, rExtra[k] ? new Color((byte)230, (byte)190, (byte)90, (byte)120) : back);
                DrawCircleLines((int)p.X, (int)p.Y, br, edge);
                int size = (int)(br * 0.5f), tw = MeasureText(extras[k].Label, size);
                DrawText(extras[k].Label, (int)(p.X - tw / 2f), (int)(p.Y - size / 2f), size, new Color((byte)232, (byte)232, (byte)240, (byte)255));
            }
        }
    }

    // ---------------------------------------------------------------- button symbols
    // Drawn from raylib shapes (no image files), centred on c, about 2*u across.
    // The action buttons show a stick fighter doing the move, in the style of the game's fighters:
    //   PUNCH straight punch . KICK high kick . DODGE faded figure where you stood, arrow, you ducked out of the way
    //   BLOCK forearms up over the face, a hit glancing off . RUN sprinting runner . USE crouching to lift a crate
    //   FOCUS hourglass with sand (slow motion) . PAUSE bars . OK tick . BACK arrow
    static void Icon(int i, Vector2 c, float u, Color col)
    {
        float t = MathF.Max(2f, u * 0.22f);                     // stroke width
        Vector2 P(float x, float y) => new(c.X + x * u, c.Y + y * u);
        Color ink = col;                                         // what L and Head draw with (DODGE swaps it for the faded figure)
        void L(float x0, float y0, float x1, float y1, float w = 1f)    // rounded stroke, w = width multiplier
        {
            float tw = t * w;
            DrawLineEx(P(x0, y0), P(x1, y1), tw, ink); DrawCircleV(P(x0, y0), tw / 2, ink); DrawCircleV(P(x1, y1), tw / 2, ink);
        }
        void Head(float x, float y) => DrawCircleV(P(x, y), u * 0.3f, ink);
        void ArcArrow(float cx, float cy, float rad, float a0, float a1)   // clockwise arc with an arrowhead at a1 (degrees)
        {
            DrawRing(P(cx, cy), u * rad - t * 0.45f, u * rad + t * 0.45f, a0, a1, 18, col);
            float a = a1 * MathF.PI / 180f;
            Vector2 tip = P(cx + MathF.Cos(a) * rad, cy + MathF.Sin(a) * rad);
            Vector2 dir = Vector2.Normalize(new Vector2(-MathF.Sin(a), MathF.Cos(a)));
            Vector2 nrm = new(-dir.Y, dir.X);
            Tri(tip + dir * u * 0.42f, tip + nrm * u * 0.33f, tip - nrm * u * 0.33f);
        }
        void Tri(Vector2 a, Vector2 b, Vector2 d)              // raylib wants counter-clockwise on screen
        {
            float cross = (b.X - a.X) * (d.Y - a.Y) - (b.Y - a.Y) * (d.X - a.X);
            if (cross > 0) (b, d) = (d, b);
            DrawTriangle(a, b, d, col);
        }
        void Box(float x0, float y0, float x1, float y1, float round, Color? k = null) =>
            DrawRectangleRounded(new Rectangle(c.X + x0 * u, c.Y + y0 * u, (x1 - x0) * u, (y1 - y0) * u), round, 8, k ?? col);

        switch (i)
        {
            case BtnPunch:   // stick fighter throwing a straight punch to the right
                Head(-0.55f, -0.95f);
                L(-0.6f, -0.55f, -0.72f, 0.2f, 1.3f);                                 // torso, leaning in
                L(-0.6f, -0.4f, 0.65f, -0.45f, 1.3f);                                 // punching arm, straight
                DrawCircleV(P(0.78f, -0.45f), u * 0.26f, col);                        // fist
                L(-0.6f, -0.4f, -0.95f, -0.05f); L(-0.95f, -0.05f, -0.55f, -0.2f);   // guard arm
                L(-0.72f, 0.2f, -0.25f, 1.0f, 1.3f); L(-0.72f, 0.2f, -1.05f, 1.0f, 1.3f);   // stance
                L(1.2f, -0.75f, 1.45f, -0.9f, 0.7f); L(1.25f, -0.45f, 1.55f, -0.45f, 0.7f); L(1.2f, -0.15f, 1.45f, 0f, 0.7f);  // impact
                break;
            case BtnKick:    // stick fighter throwing a high side kick to the right
                Head(-0.85f, -0.95f);
                L(-0.7f, -0.55f, -0.35f, 0.2f, 1.3f);                                 // torso leaning back
                L(-0.6f, -0.35f, -1.15f, -0.05f); L(-0.6f, -0.35f, -0.2f, -0.75f);   // arms
                L(-0.35f, 0.2f, -0.75f, 1.2f, 1.3f);                                  // standing leg
                L(-0.35f, 0.2f, 0.75f, -0.35f, 1.5f);                                 // kicking leg
                L(0.75f, -0.35f, 0.95f, -0.75f, 1.2f);                                // foot
                L(1.2f, -0.05f, 1.45f, 0.1f, 0.7f); L(1.15f, 0.25f, 1.4f, 0.5f, 0.7f); L(1.3f, -0.45f, 1.55f, -0.4f, 0.7f);  // impact
                break;
            case BtnDodge:   // a faded figure where you stood, an arrow over the top, you ducked low out of the way
                ink = new Color((byte)(col.R * 0.45f), (byte)(col.G * 0.45f), (byte)(col.B * 0.5f), (byte)255);
                Head(-0.8f, -0.9f); L(-0.8f, -0.55f, -0.8f, 0.35f, 1.3f);
                L(-0.8f, 0.35f, -1.1f, 1.1f, 1.3f); L(-0.8f, 0.35f, -0.5f, 1.1f, 1.3f);
                L(-0.8f, -0.35f, -1.15f, 0.05f); L(-0.8f, -0.35f, -0.45f, 0.05f);
                ink = col;
                Head(0.8f, 0.15f);
                L(0.6f, 0.35f, 0.15f, 0.65f, 1.3f);                                   // back, bent low
                L(0.15f, 0.65f, 0.6f, 0.85f, 1.3f); L(0.6f, 0.85f, 0.55f, 1.15f, 1.3f);
                L(0.15f, 0.65f, -0.15f, 1.15f, 1.3f);
                L(0.5f, 0.45f, 0.95f, 0.7f);
                ArcArrow(0f, -0.1f, 0.72f, 200f, 320f);
                break;
            case BtnBlock:   // front view, both forearms up over the face, a hit glancing off the guard
                Head(0f, -0.7f);
                L(0f, -0.3f, 0f, 0.45f, 1.3f);
                L(0f, 0.45f, -0.45f, 1.15f, 1.3f); L(0f, 0.45f, 0.45f, 1.15f, 1.3f);
                L(-0.05f, -0.3f, -0.55f, -0.05f, 1.1f); L(-0.55f, -0.05f, -0.35f, -1.05f, 1.2f);
                L(0.05f, -0.3f, 0.55f, -0.05f, 1.1f); L(0.55f, -0.05f, 0.35f, -1.05f, 1.2f);
                L(1.0f, -0.95f, 1.3f, -1.1f, 0.7f); L(1.05f, -0.6f, 1.45f, -0.6f, 0.7f); L(1.0f, -0.25f, 1.3f, -0.1f, 0.7f);
                break;
            case BtnRun:     // side view runner leaning into a sprint, with speed lines
                Head(0.35f, -0.95f);
                L(0.2f, -0.6f, -0.1f, 0.15f, 1.3f);
                L(-0.1f, 0.15f, 0.4f, 0.45f, 1.3f); L(0.4f, 0.45f, 0.3f, 1.05f, 1.3f);
                L(-0.1f, 0.15f, -0.45f, 0.6f, 1.3f); L(-0.45f, 0.6f, -0.95f, 0.5f, 1.3f);
                L(0.15f, -0.45f, 0.5f, -0.2f); L(0.5f, -0.2f, 0.7f, -0.55f);
                L(0.15f, -0.45f, -0.25f, -0.2f); L(-0.25f, -0.2f, -0.55f, -0.45f);
                L(-1.45f, -0.55f, -0.9f, -0.55f, 0.8f); L(-1.55f, -0.15f, -0.95f, -0.15f, 0.8f);
                break;
            case BtnUse:     // pick up / throw: crouching figure lifting a crate, arrow up
                Head(-0.55f, -0.55f);
                L(-0.6f, -0.2f, -0.7f, 0.45f, 1.3f);
                L(-0.7f, 0.45f, -0.25f, 0.6f, 1.3f); L(-0.25f, 0.6f, -0.4f, 1.1f, 1.3f);
                L(-0.7f, 0.45f, -0.95f, 1.1f, 1.3f);
                L(-0.6f, -0.05f, 0.1f, 0.25f);
                Box(0.1f, 0f, 0.9f, 0.75f, 0.15f);
                Box(0.18f, 0.08f, 0.82f, 0.67f, 0.15f, new Color((byte)44, (byte)48, (byte)60, (byte)255));
                L(0.18f, 0.08f, 0.82f, 0.67f, 0.5f);
                L(0.5f, -0.3f, 0.5f, -0.95f);
                Tri(P(0.5f, -1.35f), P(0.15f, -0.85f), P(0.85f, -0.85f));
                break;
            case BtnFocus:   // hourglass with sand running = slow motion
                L(-0.75f, -1.0f, 0.75f, -1.0f, 1.2f); L(-0.75f, 1.0f, 0.75f, 1.0f, 1.2f);
                L(-0.55f, -0.95f, -0.08f, 0f, 0.6f); L(0.55f, -0.95f, 0.08f, 0f, 0.6f);
                L(-0.08f, 0f, -0.55f, 0.95f, 0.6f); L(0.08f, 0f, 0.55f, 0.95f, 0.6f);
                Tri(P(-0.32f, -0.45f), P(0.32f, -0.45f), P(0f, -0.08f));
                Tri(P(-0.45f, 0.88f), P(0.45f, 0.88f), P(0f, 0.45f));
                L(0f, -0.05f, 0f, 0.5f, 0.35f);
                break;
            case BtnPause:
                Box(-0.55f, -0.65f, -0.15f, 0.65f, 0.3f);
                Box(0.15f, -0.65f, 0.55f, 0.65f, 0.3f);
                break;
            case BtnOk:      // tick
                L(-0.6f, 0.05f, -0.15f, 0.5f); L(-0.15f, 0.5f, 0.65f, -0.45f);
                break;
            case BtnBack:    // arrow left
                L(0.65f, 0f, -0.3f, 0f);
                Tri(P(-0.75f, 0f), P(-0.15f, -0.5f), P(-0.15f, 0.5f));
                break;
        }
    }

#else
    // ---------------- desktop stubs: zero behaviour, same call sites ----------------
    public static void Frame(ref InputFrame f, bool fightMode, ref float mx, ref float my) { }
    public static void Draw() { }
    public static int AddExtra(string label, float x, float y) => -1;
    public static bool Extra(int i) => false;
#endif
}
