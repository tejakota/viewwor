using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

public struct InputFrame
{
    public Vector2 Move;          // x = right, y = forward (camera relative)
    public float CamYaw, CamPitch; // radians delta this frame
    public bool Light, Heavy, Dodge, BlockHeld, Interact, Rage, Sprint, Walk, Focus;
    public bool Pause, Confirm, Back, Up, Down, Left, Right;
}

/// <summary>Keyboard + mouse + gamepad, merged into one frame of intent.</summary>
public static class Inp
{
    public static float MouseSens = 0.0032f;

    public static InputFrame Read(bool fightMode)
    {
        var f = new InputFrame();
        float mx = 0, my = 0;
        if (IsKeyDown(KeyboardKey.W)) my += 1;
        if (IsKeyDown(KeyboardKey.S)) my -= 1;
        if (IsKeyDown(KeyboardKey.D)) mx += 1;
        if (IsKeyDown(KeyboardKey.A)) mx -= 1;

#if LASTBELL_ANDROID
        // raylib maps the first finger to the left mouse button and the mouse position, so the mouse
        // path would punch on every first touch and turn the camera with the thumb-stick: Touch owns it
        const bool useMouse = false;
#else
        const bool useMouse = true;
#endif
        if (fightMode && useMouse)
        {
            var md = GetMouseDelta();
            f.CamYaw -= md.X * MouseSens;
            f.CamPitch += md.Y * MouseSens * 0.6f;
            float k = 2.4f * GetFrameTime();
            if (IsKeyDown(KeyboardKey.Left)) f.CamYaw += k;
            if (IsKeyDown(KeyboardKey.Right)) f.CamYaw -= k;
            if (IsKeyDown(KeyboardKey.Up)) f.CamPitch -= k * 0.5f;
            if (IsKeyDown(KeyboardKey.Down)) f.CamPitch += k * 0.5f;
        }

        f.Light = IsKeyPressed(KeyboardKey.J) || useMouse && IsMouseButtonPressed(MouseButton.Left);
        f.Heavy = IsKeyPressed(KeyboardKey.K) || useMouse && IsMouseButtonPressed(MouseButton.Right);
        f.Dodge = IsKeyPressed(KeyboardKey.Space);
        f.BlockHeld = IsKeyDown(KeyboardKey.LeftControl) || IsKeyDown(KeyboardKey.L) || IsKeyDown(KeyboardKey.C) || useMouse && IsMouseButtonDown(MouseButton.Middle);
        f.Sprint = IsKeyDown(KeyboardKey.LeftShift) || IsKeyDown(KeyboardKey.RightShift);
        f.Walk = IsKeyDown(KeyboardKey.LeftAlt) || IsKeyDown(KeyboardKey.CapsLock);
        f.Interact = IsKeyPressed(KeyboardKey.E) || IsKeyPressed(KeyboardKey.F);
        f.Focus = IsKeyDown(KeyboardKey.Q) || IsKeyDown(KeyboardKey.R) || useMouse && IsMouseButtonDown(MouseButton.Side);
        f.Pause = IsKeyPressed(KeyboardKey.Escape) || IsKeyPressed(KeyboardKey.P);
        f.Confirm = IsKeyPressed(KeyboardKey.Enter) || IsKeyPressed(KeyboardKey.KpEnter) || (!fightMode && IsKeyPressed(KeyboardKey.Space));
        f.Back = IsKeyPressed(KeyboardKey.Escape) || IsKeyPressed(KeyboardKey.Backspace);
        f.Up = IsKeyPressed(KeyboardKey.Up) || IsKeyPressed(KeyboardKey.W);
        f.Down = IsKeyPressed(KeyboardKey.Down) || IsKeyPressed(KeyboardKey.S);
        f.Left = IsKeyPressed(KeyboardKey.Left) || IsKeyPressed(KeyboardKey.A);
        f.Right = IsKeyPressed(KeyboardKey.Right) || IsKeyPressed(KeyboardKey.D);

        if (IsGamepadAvailable(0))
        {
            float lx = GetGamepadAxisMovement(0, GamepadAxis.LeftX), ly = GetGamepadAxisMovement(0, GamepadAxis.LeftY);
            if (MathF.Abs(lx) > 0.18f) mx += lx;
            if (MathF.Abs(ly) > 0.18f) my -= ly;
            float rx = GetGamepadAxisMovement(0, GamepadAxis.RightX), ry = GetGamepadAxisMovement(0, GamepadAxis.RightY);
            if (fightMode && MathF.Abs(rx) > 0.15f) f.CamYaw -= rx * 2.6f * GetFrameTime();
            if (fightMode && MathF.Abs(ry) > 0.15f) f.CamPitch += ry * 1.2f * GetFrameTime();
            f.Light |= IsGamepadButtonPressed(0, GamepadButton.RightFaceLeft);
            f.Heavy |= IsGamepadButtonPressed(0, GamepadButton.RightFaceUp);
            f.Dodge |= IsGamepadButtonPressed(0, GamepadButton.RightFaceDown);
            f.Interact |= IsGamepadButtonPressed(0, GamepadButton.RightFaceRight);
            f.BlockHeld |= IsGamepadButtonDown(0, GamepadButton.RightTrigger1) || IsGamepadButtonDown(0, GamepadButton.RightTrigger2);
            f.Sprint |= IsGamepadButtonDown(0, GamepadButton.LeftTrigger1) || IsGamepadButtonDown(0, GamepadButton.LeftThumb);
            f.Focus |= IsGamepadButtonDown(0, GamepadButton.LeftTrigger2);
            f.Pause |= IsGamepadButtonPressed(0, GamepadButton.MiddleRight);
            f.Confirm |= IsGamepadButtonPressed(0, GamepadButton.RightFaceDown) && !fightMode;
            f.Back |= IsGamepadButtonPressed(0, GamepadButton.RightFaceRight) && !fightMode;
            f.Up |= IsGamepadButtonPressed(0, GamepadButton.LeftFaceUp);
            f.Down |= IsGamepadButtonPressed(0, GamepadButton.LeftFaceDown);
            f.Left |= IsGamepadButtonPressed(0, GamepadButton.LeftFaceLeft);
            f.Right |= IsGamepadButtonPressed(0, GamepadButton.LeftFaceRight);
        }

        Touch.Frame(ref f, fightMode, ref mx, ref my);

        var m = new Vector2(mx, my);
        if (m.Length() > 1) m = Vector2.Normalize(m);
        f.Move = m;
        return f;
    }
}
