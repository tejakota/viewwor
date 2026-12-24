using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>
/// Third-person camera, shot like a film camera operator would follow a fight:
///  - It moves like a camera on a dolly / jib, not a rigid rod: position and aim follow critically damped
///    second-order springs (SmoothDamp), so every move eases in and eases out - no first-order snap-then-crawl.
///  - Framing: in a fight it frames the group - Arjun, the man he faces and anyone else closing in - pulling out or
///    in to fit them (a longer lens, ~46 degrees, compresses the space between them); out of a fight it frames Arjun
///    with lead room ahead of where he runs.
///  - Composition: rule of thirds - Arjun on one third (over his shoulder), the opponent on the other.
///  - The 180-degree rule: the camera stays on one side of the line between Arjun and his opponent. Left to itself
///    it drifts slowly round to a three-quarter view across that line (never crossing it); the player can always
///    turn it, and it waits a moment after the player lets go.
///  - A handheld feel: slow, small drift (a held camera breathes), stronger as Arjun's heart races.
///  - Impacts: punches, landed blows and hits taken still jolt it, but softly - small sways, a few degrees of roll and
///    a short push-in, settling with a little overshoot, instead of a shake.
/// </summary>
public class CameraRig
{
    public Camera3D Cam = new(new Vector3(0, 3, -6), Vector3.Zero, Vector3.UnitY, 50, CameraProjection.Perspective);
    public float Yaw, Pitch = 0.26f, Dist = 5f, BaseFov = 50;
    public bool MasterMode;
    Vector3 target, pos, tVel, pVel;
    float dist, distVel, idleInput = 9, side = 1, fovS, fovVel, blockT;
    bool initialised;
    float sprintFov;

    // springs: offsets in camera space (right, up, forward), roll (deg), fov (deg)
    float ox, vx, oy, vy, oz, vz, roll, vroll, fov, vfov;

    // cinematic override
    public bool Cinematic; public Vector3 CinePos, CineTarget; public float CineFov = 50, CineBlend, CineSpeed = 1.5f;

    public Vector3 Forward => Vector3.Normalize(Cam.Target - Cam.Position);
    public Vector3 RightV => Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitY));

    public void Snap(Player hero)
    {
        Yaw = hero.Facing; initialised = false;
    }

    /// <summary>Critically damped spring toward a goal (Unity's SmoothDamp): reaches it in about smoothTime,
    /// easing in and out, never overshooting.</summary>
    static Vector3 SmoothDamp(Vector3 cur, Vector3 goal, ref Vector3 vel, float smoothTime, float dt, float maxSpeed = float.MaxValue)
    {
        float omega = 2f / MathF.Max(0.0001f, smoothTime), x = omega * dt;
        float e = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        var change = cur - goal;
        float maxChange = maxSpeed * smoothTime;                 // a dolly has a top speed
        if (change.Length() > maxChange) change = Vector3.Normalize(change) * maxChange;
        var g2 = cur - change;
        var temp = (vel + omega * change) * dt;
        vel = (vel - omega * temp) * e;
        return g2 + (change + temp) * e;
    }
    static float SmoothDamp(float cur, float goal, ref float vel, float smoothTime, float dt)
    {
        float omega = 2f / MathF.Max(0.0001f, smoothTime), x = omega * dt;
        float e = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        float change = cur - goal, temp = (vel + omega * change) * dt;
        vel = (vel - omega * temp) * e;
        return goal + (change + temp) * e;
    }

    public void Update(float dt, Player hero, Fighter focus, InputFrame input, bool allowInput)
    {
        if (allowInput)
        {
            Yaw += input.CamYaw;
            Pitch = U.Clamp(Pitch + input.CamPitch, 0.08f, 0.9f);
            idleInput = MathF.Abs(input.CamYaw) > 1e-4f ? 0 : idleInput + dt;
        }

        // ease the camera back behind Arjun when he runs with nothing nearby
        float speed = new Vector2(hero.MoveVel.X, hero.MoveVel.Z).Length();
        if (idleInput > 0.8f && speed > 2.5f && focus == null)
            Yaw = U.DampAngle(Yaw, hero.Facing, hero.Sprinting ? 1.6f : 1.0f, dt);

        // the 180-degree rule: in a fight the camera keeps to one side of the line from Arjun to his opponent and,
        // when the player leaves it alone, drifts round to a three-quarter view over his shoulder across that line
        if (focus != null && !MasterMode || (MasterMode && focus != null))
        {
            float line = U.YawTo(hero.Pos, focus.Pos);
            float off = U.Wrap(Yaw - line);
            if (MathF.Abs(off) > 0.12f) side = MathF.Sign(off);                       // which side we are on
            float want = line + side * 0.55f;                                           // ~32 degrees off the line
            float err = U.Wrap(want - Yaw);
            if (idleInput > 1.2f && MathF.Abs(err) > 0.09f)
                Yaw += err * (1 - MathF.Exp(-dt / 1.6f));                                // slow, like an operator repositioning
        }

        // ---- framing: who should be in the shot
        var look = hero.Pos + new Vector3(0, 1.35f, 0);
        if (hero.State is FState.Down or FState.KO or FState.Fall) look.Y = 0.7f;
        float spread = 0.6f;
        if (focus != null)
        {
            var mid = (hero.Pos + focus.Pos) * 0.5f + new Vector3(0, 1.25f * MathF.Max(1, focus.Scale * 0.9f), 0);
            look = Vector3.Lerp(look, mid, MasterMode ? 0.45f : 0.38f);
            // the group: everyone closing in within 3.5 m
            if (Game.I != null)
                foreach (var f in Game.I.Fighters)
                    if (f != hero && f.Alive && !f.Removed && f.State is not (FState.Entering or FState.Spectate or FState.Watch) && U.FlatDist(f.Pos, hero.Pos) < 3.5f)
                        spread = MathF.Max(spread, U.FlatDist(f.Pos, look));
            spread = MathF.Max(spread, U.FlatDist(hero.Pos, look));
        }
        else
        {   // lead room: the camera looks a little ahead of where he moves
            var v = new Vector3(hero.Vel.X, 0, hero.Vel.Z);
            float vl = v.Length();
            if (vl > 0.5f) look += v / vl * MathF.Min(1.1f, vl * 0.25f);
        }

        // distance that fits the group in the frame (with a margin), between a close two-shot and a wide shot
        float lens = (MasterMode ? 56 : focus != null ? 46 : BaseFov);
        float half = lens * 0.5f * MathF.PI / 180;
        float fit = spread / MathF.Tan(half * 0.72f) + 0.9f;
        float wantDist = focus != null ? Math.Clamp(fit, 3.9f, 7.2f) : 5.2f;
        if (hero.Sprinting) wantDist += 0.7f;
        float wantPitch = focus != null ? -0.04f : 0f;                // a slightly lower angle in a fight
        if (MasterMode) wantDist = MathF.Max(wantDist, 6.0f);
        if (hero.IsDowned || hero.State == FState.KO) { wantDist = 3.6f; wantPitch = 0.12f; }
        dist = SmoothDamp(dist == 0 ? wantDist : dist, wantDist, ref distVel, 0.9f, dt);
        fovS = SmoothDamp(fovS == 0 ? lens : fovS, lens, ref fovVel, 1.2f, dt);

        if (!initialised) { target = look; initialised = true; pos = look - U.Dir(Yaw) * dist + new Vector3(0, 2, 0); tVel = pVel = Vector3.Zero; }
        target = SmoothDamp(target, look, ref tVel, 0.24f, dt);

        float p = Pitch + wantPitch;
        var back = new Vector3(-MathF.Sin(Yaw) * MathF.Cos(p), MathF.Sin(p), -MathF.Cos(Yaw) * MathF.Cos(p));
        // over the shoulder on the side we keep to: Arjun on one third of the frame, the opponent on the other
        var shoulder = U.Right(Yaw) * (focus != null ? -side * 0.55f : 0.45f);
        var wantPos = target + back * dist + shoulder;
        if (wantPos.Y < 0.5f) wantPos.Y = 0.5f;
        // a body between Arjun and the camera: like an operator, first swing round it (orbit to the nearest clear
        // angle, up to 45 degrees either way); only if every angle is blocked, come in front of it
        bool blocked = false;
        if (Game.I != null)
        {
            float Occluded(Vector3 wp)
            {
                var rr0 = wp - target; float b = 1;
                foreach (var f in Game.I.Fighters)
                {
                    if (f == hero || f.Removed || f.State == FState.Falling) continue;
                    float rr = (0.42f + 0.2f) * f.Scale;
                    for (int i = 1; i <= 24; i++)
                    {
                        float tt = i / 24f; var q = target + rr0 * tt;
                        if (q.Y < f.Pos.Y - 0.1f || q.Y > f.Pos.Y + 1.95f * f.Scale) continue;
                        if (U.FlatDist(q, f.Pos) < rr) { b = MathF.Min(b, tt - 0.06f); break; }
                    }
                }
                return b;
            }
            Vector3 PosAt(float yaw)
            {
                var bk = new Vector3(-MathF.Sin(yaw) * MathF.Cos(p), MathF.Sin(p), -MathF.Cos(yaw) * MathF.Cos(p));
                var w = target + bk * dist + U.Right(yaw) * (focus != null ? -side * 0.55f : 0.45f);
                if (w.Y < 0.5f) w.Y = 0.5f; return w;
            }
            var ray = wantPos - target; float best = Occluded(wantPos);
            if (best < 1)
            {
                float found = float.NaN;
                for (int k = 1; k <= 9 && float.IsNaN(found); k++)
                    foreach (float sg in new[] { 1f, -1f })
                    {
                        float yy = Yaw + sg * k * 5 * MathF.PI / 180;
                        // (never round onto the far side of the line of action)
                        if (focus != null && MathF.Sign(U.Wrap(yy - U.YawTo(hero.Pos, focus.Pos))) != side) continue;
                        if (Occluded(PosAt(yy)) >= 1) { found = yy; break; }
                    }
                if (!float.IsNaN(found)) { Yaw += U.Wrap(found - Yaw) * (1 - MathF.Exp(-dt / 0.6f)); best = 1; }
            }
            if (best < 1) { wantPos = target + ray * MathF.Max(0.35f, best); blocked = true; }
            // crates, barrels and racks between Arjun and the camera: crane up over a low one, come in front of a
            // tall one - never film through a prop, never sit inside one
            var ar = Game.I.Arena;
            if (ar != null)
            {
                ray = wantPos - target; float bestP = 1; float lift = 0;
                foreach (var pr in ar.Props)
                {
                    if (!pr.Collides) continue;
                    float top = pr.Pos.Y + pr.Size.Y;
                    for (int i = 2; i <= 24; i++)
                    {
                        float tt = i / 24f; var q = target + ray * tt;
                        if (q.Y > top + 0.25f) continue;
                        if (MathF.Abs(q.X - pr.Pos.X) < pr.HX + 0.25f && MathF.Abs(q.Z - pr.Pos.Z) < pr.HZ + 0.25f)
                        {
                            if (top < 1.9f) lift = MathF.Max(lift, top + 0.45f - wantPos.Y);
                            else bestP = MathF.Min(bestP, tt - 0.08f);
                            break;
                        }
                    }
                }
                if (lift > 0) wantPos.Y += lift;
                if (bestP < 1) { wantPos = target + ray * MathF.Max(0.35f, bestP); blocked = true; }
                wantPos.X = U.Clamp(wantPos.X, ar.MinX + 0.4f, ar.MaxX - 0.4f); wantPos.Z = U.Clamp(wantPos.Z, ar.MinZ + 0.4f, ar.MaxZ - 0.4f);
                foreach (var pr in ar.Props)
                    if (pr.Collides && wantPos.Y < pr.Pos.Y + pr.Size.Y + 0.2f) pr.Push(ref wantPos, 0.3f, out _);
            }
        }
        // the dolly: eases in and out; moves in quicker when a body would block the view
        // (a man crossing the shot for a moment is let pass - an operator doesn't lurch at every passer-by; one
        // who stays in the way is avoided with a smooth move, not a jump)
        blockT = blocked ? blockT + dt : 0;
        if (blocked && blockT < 0.2f) wantPos = pos + (wantPos - pos) * 0.15f;
        pos = SmoothDamp(pos, wantPos, ref pVel, blocked ? 0.3f : 0.42f, dt, blocked ? 8f : 5.5f);

        // springs (slightly under-damped: a held camera settles with a little give)
        static void S(ref float x, ref float v, float dt, float k, float c) { v += (-k * x - c * v) * dt; x += v * dt; }
        S(ref ox, ref vx, dt, 45, 10); S(ref oy, ref vy, dt, 45, 10); S(ref oz, ref vz, dt, 45, 10);
        S(ref roll, ref vroll, dt, 40, 9); S(ref fov, ref vfov, dt, 40, 10);
        roll = U.Clamp(roll, -6, 6); fov = U.Clamp(fov, -8, 9);
        ox = U.Clamp(ox, -0.35f, 0.35f); oy = U.Clamp(oy, -0.3f, 0.3f); oz = U.Clamp(oz, -0.5f, 0.6f);

        var fwd = Vector3.Normalize(target - pos);
        var right = Vector3.Normalize(Vector3.Cross(fwd, Vector3.UnitY));
        var up = Vector3.Cross(right, fwd);
        var shake = Fx.ShakeOffset((float)Raylib.GetTime()) * 0.6f;
        // handheld: slow drift (incommensurate sines ~0.2-0.9 Hz), larger when his heart races
        float tt0 = (float)Raylib.GetTime();
        float hand = 0.012f + 0.02f * U.Clamp01((hero.Stress.HeartRate - 90) / 90f);
        var drift = right * hand * (MathF.Sin(tt0 * 0.53f) * 0.6f + MathF.Sin(tt0 * 1.37f + 1.3f) * 0.4f)
                  + up * hand * (MathF.Sin(tt0 * 0.71f + 2.1f) * 0.6f + MathF.Sin(tt0 * 1.13f + 0.4f) * 0.4f);
        float driftRoll = (MathF.Sin(tt0 * 0.41f + 0.7f) * 0.35f + MathF.Sin(tt0 * 0.89f) * 0.15f) * (0.5f + 25 * hand);
        var camPos = pos + right * ox + up * oy + fwd * oz + shake + drift;
        var camTarget = target + shake * 0.5f + right * ox * 0.5f + drift * 0.4f;
        float r = (roll + driftRoll) * MathF.PI / 180f;
        var rolledUp = Vector3.Normalize(up * MathF.Cos(r) + right * MathF.Sin(r));

        float hs = new Vector2(hero.Vel.X, hero.Vel.Z).Length();
        sprintFov = U.Damp(sprintFov, hero.Sprinting ? 7f : hs > 3 ? 2f : 0f, 2f, dt);
        float baseFov = fovS + sprintFov;
        if (Cinematic) CineBlend = MathF.Min(1, CineBlend + dt * CineSpeed); else CineBlend = MathF.Max(0, CineBlend - dt * MathF.Max(2f, CineSpeed * 0.7f));
        float cb = U.EaseInOut(CineBlend);
        Cam.Position = Vector3.Lerp(camPos, CinePos + shake + drift, cb);
        Cam.Target = Vector3.Lerp(camTarget, CineTarget + drift * 0.4f, cb);
        Cam.Up = Vector3.Normalize(Vector3.Lerp(rolledUp, Vector3.UnitY, cb * 0.85f));
        Cam.FovY = U.Lerp(baseFov + fov, CineFov, cb);
    }

    /// <summary>A man knocked out by Arjun: the camera leans in on the moment.</summary>
    public void OnKnockout() { vz += 2.0f; vfov -= 22; }

    // ------------------------------------------------------------------ fight reactions
    public void OnSwing(AttackDef a)
    {
        vx += a.Side * 0.6f; vroll += a.Side * 6f;
        if (a.Kind is AtkKind.FrontKick or AtkKind.SpinKick or AtkKind.SideKick or AtkKind.JumpKick or AtkKind.WeaponSmash) { vz += 1.2f; vy -= 0.6f; }
        if (a.Kind == AtkKind.Uppercut) vy += 0.8f;
    }

    public void OnLanded(AttackDef a, HitResult r)
    {
        float k = r == HitResult.Blocked ? 0.4f : 1f;
        vz += (1.4f + a.Power * 0.025f) * k;
        vroll += a.Side * (8 + a.Power * 0.12f) * k;
        vfov -= (12 + a.Power * 0.18f) * k;
        Fx.Shake((0.025f + a.Power * 0.0012f) * k);
    }

    public void OnHeroHit(Vector3 dir, float power, Zone zone)
    {
        // dir is the direction the blow pushes Arjun
        var right = RightV; var fwd = Forward;
        float x = Vector3.Dot(dir, right), z = Vector3.Dot(dir, fwd);
        vx += x * (2.2f + power * 0.04f);
        vz += z * (1.8f + power * 0.03f) - 0.8f;
        vy += zone == Zone.Head ? 0.8f : -0.9f;
        vroll += -MathF.Sign(x == 0 ? 1 : x) * (13 + power * 0.3f);
        vfov += 16 + power * 0.3f;
        Fx.Shake(0.08f + power * 0.003f);
        Fx.FlashScreen(U.C(170, 0, 0), 0.18f + power * 0.003f);
    }

    public void OnLand() { vy -= 3f; vroll += 10; Fx.Shake(0.22f); }
    public void OnParry() { vfov -= 30; vz += 1.5f; }
    public void OnImpact(float strength) { vz -= strength * 0.05f; Fx.Shake(0.15f + strength * 0.012f); }
}
