using System.Numerics;

namespace Viewwor;

/// <summary>
/// Realistic locomotion poses (think GTA / Max Payne): walk, jog and sprint gaits whose stride is synced to the
/// distance actually travelled (so feet don't skate), pelvis/shoulder counter-rotation, arm swing that grows with speed,
/// vertical bob (high at mid-stance when walking, high in the flight phase when running), leaning into acceleration and
/// into turns, boxer-style strafing footwork in combat, stepping when turning on the spot, and a living idle.
/// </summary>
public static class Gait
{
    static float Smooth(float a, float b, float x) { float t = U.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

    /// <summary>Full stride (two steps) length in metres for a given speed. Walking: people keep step length /
    /// cadence (the walk ratio) nearly constant, ~0.0063 m per step/min, at every speed (slow 0.59 m at 96 steps/min,
    /// preferred 0.71 m at 112, fast 0.84 m at 126 - so step = sqrt(0.38 v)); slower walking means shorter steps, not
    /// slow-motion ones. Running (from ~2.5 m/s): ~160-175 steps/min with longer steps. Fighting footwork: short quick
    /// steps (~0.3 m).</summary>
    public static float Stride(float v, float scale, bool footwork = false)
    {
        float walk = 2 * MathF.Sqrt(0.38f * MathF.Max(0.05f, v));
        float run = Clips.Get(Clips.RunCycles[0].Name) != null ? RunStride(v) : 1.0f + 0.42f * v;
        // (with the physical limits a man walks or runs: the change-over is where people make it, about 2 m/s, and is
        // made within 0.4 m/s - a long blend of a walking and a running stride has neither's feet on the ground)
        float k = Phys.On ? Smooth(1.9f, 2.3f, v) : Smooth(2.0f, 3.0f, v);
        float s = walk + (run - walk) * k;
        if (footwork && v < 2.5f) s = MathF.Min(s, 0.35f + 0.35f * v);
        return s * scale;
    }

    /// <summary>Running stride from the captured runs (2.21 m at 2.8 m/s, 2.63 at 3.4, 2.82 at 4.1: 153-176 steps
    /// a minute). Faster than that, runners lengthen the stride more than they quicken the step (cadence rises
    /// only to ~200 steps/min at 6-7 m/s for non-sprinters - Weyand et al. 2000): stride ~ v^0.6. Slower than a jog,
    /// the stride shortens toward the walk's.</summary>
    public static float RunStride(float v)
    {
        var rc = Clips.RunCycles;
        if (v <= rc[0].Speed) return rc[0].Stride * MathF.Pow(MathF.Max(0.3f, v) / rc[0].Speed, 0.5f);
        for (int i = 1; i < rc.Length; i++)
            if (v <= rc[i].Speed) return U.Lerp(rc[i - 1].Stride, rc[i].Stride, (v - rc[i - 1].Speed) / (rc[i].Speed - rc[i - 1].Speed));
        return rc[^1].Stride * MathF.Pow(v / rc[^1].Speed, 0.6f);
    }

    /// <summary>Lays the captured running strides over a pose for a speed: the two captures either side of it
    /// blended (all phase-locked to the same stride phase), weight w. Run faster or slower than any capture, the
    /// legs' and arms' swing is scaled about its centre by the stride wanted over the captured one, so the stance
    /// foot still goes back under the body as fast as the ground goes by (a longer, harder-driven stride for a
    /// sprint, a shorter one for a slow jog) instead of sliding or being dragged.</summary>
    static Pose WithRun(Pose p, float v, float ph, float w, Part parts)
    {
        var rc = Clips.RunCycles;
        int i = 0; while (i < rc.Length - 1 && v > rc[i + 1].Speed) i++;
        float t = i == rc.Length - 1 ? 0 : U.Clamp01((v - rc[i].Speed) / (rc[i + 1].Speed - rc[i].Speed));
        var a = Clips.Get(rc[i].Name);
        a.Sample(a.PhaseTime(ph), out var cp, out var root, out var open);
        float clipStride = rc[i].Stride;
        if (t > 0.001f)
        {
            var b = Clips.Get(rc[i + 1].Name);
            b.Sample(b.PhaseTime(ph), out var cb, out var rb, out var ob);
            for (int k = 0; k < Slot.Count; k++) cp.Q[k] = Quaternion.Slerp(cp.Q[k], cb.Q[k], t);
            root = Vector3.Lerp(root, rb, t); open = Vector2.Lerp(open, ob, t);
            clipStride = U.Lerp(rc[i].Stride, rc[i + 1].Stride, t);
        }
        float amp = Math.Clamp(RunStride(v) / clipStride, 0.75f, 1.35f);
        if (MathF.Abs(amp - 1) > 0.01f)
        {
            var b = t > 0.001f ? Clips.Get(rc[i + 1].Name) : a;
            foreach (int k in new[] { Slot.LThigh, Slot.LShin, Slot.RThigh, Slot.RShin, Slot.LUp, Slot.LFore, Slot.RUp, Slot.RFore })
            {
                var mean = Quaternion.Slerp(a.Mean[k], b.Mean[k], t);
                var q = cp.Q[k]; if (Quaternion.Dot(q, mean) < 0) q = -q;
                cp.Q[k] = Quaternion.Normalize(Quaternion.Slerp(mean, q, amp));
            }
        }
        return Anim.WithClipPose(p, cp, root, open, w, parts, false);
    }

    public static Pose Compute(Fighter f, Pose stance, bool combat, float time)
    {
        var p = ComputeOwn(f, stance, combat, time);
        if (!Phys.On) return p;
        // stepping over a man: the hips and the trunk of a man standing, the legs are the footwork's (StepOver.cs)
        float w = f.OverBlend(time);
        if (w > 0) { f.GuardFootwork = true; f.RunFlight *= 1 - w; p = Pose.Lerp(p, Idle(f, stance, combat, time, f.TurnRate), w * w * (3 - 2 * w)); }
        return p;
    }
    static Pose ComputeOwn(Fighter f, Pose stance, bool combat, float time)
    {
        f.RunFlight = 0;
        var vel = U.Flat(f.GaitVel);
        float v = vel.Length() / MathF.Max(0.6f, f.Scale);
        float fwd = Vector3.Dot(vel, f.Fwd), side = Vector3.Dot(vel, f.Rt);
        float move = Smooth(0.08f, 0.7f, v);
        float turn = f.TurnRate;
        // guard footwork or a run - and once the one or the other, that until it is clearly not (a man going at 37
        // degrees to the way he faces was the one and the other in turn, step by step)
        bool boxerRun = combat && (Phys.On && f.GuardRuns ? fwd > 0.85f * Fighter.GuardRunFrom && fwd > 0.68f * vel.Length() : fwd > Fighter.GuardRunFrom && fwd > (Phys.On ? 0.84f : 0.8f) * vel.Length());
        f.GuardRuns = boxerRun;

        f.GaitMode = move < 0.02f ? "idle" : combat && !boxerRun ? $"strafe v={v:0.0} fwd={fwd:0.0} side={side:0.0} clip={(stance.C != null)}" : $"run v={v:0.0}";
        f.GuardFootwork = move < 0.02f || (combat && !boxerRun);
        if (move < 0.02f)
            return Idle(f, stance, combat, time, turn);

        // running forward in a fight: footwork gives way to a real run with the guard held up
        if (combat && !boxerRun) return Strafe(f, stance, v, fwd, side, move, turn);
        return Run(f, stance, v, move, turn, combat);
    }

    /// <summary>The legs and hips of a run at the speed the body is going, under whatever the rest of the body is
    /// doing (a blow thrown at a run, a hit taken at one): the upper body is the pose given.</summary>
    public static Pose RunUnder(Fighter f, Pose upper)
    {
        var vel = U.Flat(f.GaitVel);
        float v = vel.Length() / MathF.Max(0.6f, f.Scale);
        return Run(f, upper, v, Smooth(0.08f, 0.7f, v), f.TurnRate, true);
    }

    // ------------------------------------------------------------------ free locomotion
    static Pose Run(Fighter f, Pose stance, float v, float move, float turn, bool guardArms)
    {
        float r = Smooth(1.7f, 3.1f, v), s = Smooth(4.4f, 5.9f, v);
        if (Phys.On)
        {   // walk or run, changed over at ~2 m/s - but taken over a few steps (0.3 s), not in the 45 ms a man needs to
            // speed up through the band: the two strides are different shapes and the legs snapped from one to the other
            float want = Smooth(1.9f, 2.3f, v), dtG = Math.Clamp(f.Time - f.RunBlendT, 0, 0.1f);
            f.RunBlend = f.Time - f.RunBlendT > 0.5f ? want : f.RunBlend + Math.Clamp(want - f.RunBlend, -dtG / 0.3f, dtG / 0.3f);
            f.RunBlendT = f.Time;
            r = f.RunBlend;
        }
        float ph = f.GaitPhase;
        float sinL = MathF.Sin(ph), cosL = MathF.Cos(ph);
        float sinR = -sinL, cosR = -cosL;
        var p = guardArms ? stance : Anim.Relaxed(0);
        // walking pace without a guard: the motion-captured walk cycle, phase-locked to the distance covered
        var walk = guardArms ? null : Clips.Get(Clips.Walk);
        float ww = walk == null ? 0 : move * (1 - r);
        // a guarded run keeps the captured arms and torso, the legs and hips run procedurally
        if (guardArms) Anim.FadeClip(ref p, Part.Pelvis | Part.Legs, 1 - move);

        // legs
        float hipAmp = U.Lerp(U.Lerp(15 + 6 * v, 38, r), 50, s) * move * Fighter.FreeAmp[Fighter.FreeKey(v)];
        float kneeSwing = U.Lerp(U.Lerp(48, 95, r), 118, s), kneeStance = U.Lerp(U.Lerp(5, 22, r), 28, s);
        float lean = U.Lerp(U.Lerp(2, 9, r), 18, s);
        // hips flex forward much further than they extend back (more so the faster you go)
        float ext = U.Lerp(0.8f, 0.5f, r);
        float Hip(float sn) => hipAmp * (sn > 0 ? sn * (1 + 0.15f * r) : sn * ext);
        p.LHipP = Hip(sinL) + lean * 0.5f; p.RHipP = Hip(sinR) + lean * 0.5f;
        p.LKnee = U.Lerp(stance.LKnee * 0.3f, kneeStance + (kneeSwing - kneeStance) * MathF.Pow(MathF.Max(0, cosL), 1.4f), move);
        p.RKnee = U.Lerp(stance.RKnee * 0.3f, kneeStance + (kneeSwing - kneeStance) * MathF.Pow(MathF.Max(0, cosR), 1.4f), move);
        // push-off: the trailing leg bends a little more as it leaves the ground when running
        p.LKnee += r * 25 * MathF.Max(0, -sinL) * MathF.Max(0, cosL);
        p.RKnee += r * 25 * MathF.Max(0, -sinR) * MathF.Max(0, cosR);
        p.LHipR = 3; p.RHipR = 3;

        // vertical bob
        float walkBob = -0.008f + 0.02f * MathF.Cos(2 * ph);
        float runBob = -0.065f + 0.05f * MathF.Abs(sinL);
        p.Bob = U.Lerp(stance.Bob, U.Lerp(walkBob, runBob, r), move);

        // pelvis turns with the forward leg, shoulders counter-rotate
        float pelvis = U.Lerp(7, 4, r) * sinL * move * (1 - ww);
        p.Yaw += pelvis;
        p.Twist += -pelvis * 1.4f;
        float sway = U.Lerp(2.5f, 1.2f, r) * MathF.Cos(ph) * move;   // (left out under a capture, below: it has its own)

        // arms swing opposite the legs
        if (!guardArms)
        {
            float armAmp = U.Lerp(U.Lerp(15 + 5 * v, 42, r), 64, s) * move;
            p.LShP = -armAmp * sinL + U.Lerp(4, 12, r); p.RShP = armAmp * sinL + U.Lerp(4, 12, r);
            p.LShR = 7 + 4 * r; p.RShR = 7 + 4 * r;
            p.LShY = U.Lerp(3, 14, r); p.RShY = U.Lerp(3, 14, r);
            float elb = U.Lerp(16, U.Lerp(88, 96, s), r);
            p.LElb = elb + 10 * MathF.Max(0, -sinL) * (1 - r); p.RElb = elb + 10 * MathF.Max(0, sinL) * (1 - r);
            float open = U.Lerp(U.Lerp(0.55f, 0.3f, r), 0.05f, s);
            p.LOpen = open; p.ROpen = open;
        }
        else
        {
            p.LShP = stance.LShP + 8 * sinL * move; p.RShP = stance.RShP - 8 * sinL * move;
        }

        if (ww > 0)
        {   // slow walking takes shorter steps, not the captured (brisk) step in slow motion: the legs swing less
            float amp = Math.Clamp(v / 1.2f, 0.55f, 1f);
            p = Anim.WithClip(p, walk, walk.PhaseTime(ph), ww, Part.All & ~Part.Legs, false);
            p = Anim.WithClip(p, walk, walk.PhaseTime(ph), ww * amp, Part.Legs, false);
        }
        // running: the captured strides (flight phase, knee drive, arm carriage, the pelvis's drop and rise); with a
        // guard up only the hips and legs run, the arms and chest keep the guard
        float rw = Clips.Get(Clips.RunCycles[0].Name) != null ? move * r : 0;
        if (rw > 0)
        {
            p = WithRun(p, v, ph, rw, guardArms ? Part.Pelvis | Part.Legs : Part.All & ~Part.Head);
            if (!guardArms) { p.LOpen = U.Lerp(p.LOpen, 0.3f, rw); p.ROpen = U.Lerp(p.ROpen, 0.3f, rw); }
        }
        f.RunFlight = rw;
        float capt = MathF.Min(1, ww + rw);     // how much of the body's carriage comes from a capture already

        p.LeanS += sway * (1 - capt);
        // weight: lean into acceleration and into curves, head stays level (a captured stride carries its own lean).
        // A walker barely leans: the steps change his speed and direction, and the trunk stays upright (a few degrees
        // at most); a runner leans more, a sprinter most. The lean into a curve is the one the physics asks for,
        // tan = v w / g, with w how fast the path turns (not how fast the body turns - turning on the spot or the
        // camera swinging round made him tip up to 20 degrees sideways while walking), and only part of it at walking
        // pace. The lean into a start or a stop: up to 14 degrees forward and 12 back before, at any speed.
        float accK = U.Lerp(0.35f, U.Lerp(0.9f, 1.2f, s), r);
        p.LeanF = (guardArms ? stance.LeanF : 0) + lean * move * (1 - capt)
            + U.Clamp(f.AccelF * accK, -U.Lerp(2.5f, U.Lerp(6, 9, s), r), U.Lerp(3.5f, U.Lerp(9, 13, s), r));
        float bank = MathF.Atan(v * f.PathTurn / 9.81f) * 57.2958f * U.Lerp(0.3f, U.Lerp(0.65f, 0.8f, s), r);
        float bankMax = U.Lerp(2.5f, U.Lerp(7, 12, s), r) * move;
        p.LeanS += U.Clamp(-bank, -bankMax, bankMax);
        p.HeadP = stance.HeadP - p.LeanF * 0.55f + 3;
        p.HeadY = U.Clamp(turn * 6, -20, 20);   // the head leads a turn
        return p;
    }

    // ------------------------------------------------------------------ combat footwork
    static Pose Strafe(Fighter f, Pose guard, float v, float fwd, float side, float move, float turn)
    {
        var p = guard;
        if (f.SteppedFootwork)
        {   // the feet step for themselves (planted, lifted, put down - FootPlant): only the body's carriage here
            p.Bob = guard.Bob - 0.012f * move;
            // a boxer's footwork keeps the trunk over the feet: only a slight shift of weight toward the step
            p.LeanS += -side / MathF.Max(0.01f, MathF.Sqrt(fwd * fwd + side * side)) * 1.5f * move + U.Clamp(-turn * 0.8f, -2.5f, 2.5f);
            p.LeanF += fwd / MathF.Max(0.01f, MathF.Sqrt(fwd * fwd + side * side)) * 2 * move + U.Clamp(f.AccelF * 0.35f, -3, 3);
            return p;
        }
        float ph = f.GaitPhase;
        float sinL = MathF.Sin(ph);
        float sp = MathF.Max(0.01f, MathF.Sqrt(fwd * fwd + side * side));
        float dF = fwd / sp, dS = side / sp; // dS > 0 = moving to the fighter's right
        float A = MathF.Min(24, 9 + 7 * v) * move;
        float swL = sinL, swR = -sinL;
        p.LHipP = guard.LHipP + A * swL * dF;
        p.RHipP = guard.RHipP + A * swR * dF;
        p.LHipR = guard.LHipR + U.Clamp(-A * swL * dS, -8, 26);
        p.RHipR = guard.RHipR + U.Clamp(A * swR * dS, -8, 26);
        p.LKnee = guard.LKnee + 28 * MathF.Max(0, MathF.Cos(ph)) * move;
        p.RKnee = guard.RKnee + 28 * MathF.Max(0, -MathF.Cos(ph)) * move;
        p.Bob = guard.Bob - 0.015f * move + 0.018f * MathF.Cos(2 * ph) * move;
        p.LeanS += -dS * 1.5f * move + U.Clamp(-turn * 0.8f, -2.5f, 2.5f);
        p.LeanF += dF * 2 * move + U.Clamp(f.AccelF * 0.35f, -3, 3);
        p.Twist += 4 * sinL * move;
        // stepping straight forward or back off a captured guard: the captured walk / backward walk drive hips and legs
        if (guard.C != null)
        {
            var back = Clips.Get(Clips.WalkBack); var walk = Clips.Get(Clips.Walk);
            float bw = Smooth(0.25f, 0.8f, -dF) * move, fw = Smooth(0.35f, 0.85f, dF) * move * 0.75f;
            if (back != null && bw > 0) p = Anim.WithClip(p, back, back.PhaseTime(ph, true), bw, Part.Pelvis | Part.Legs, false);
            if (walk != null && fw > 0) p = Anim.WithClip(p, walk, walk.PhaseTime(ph), fw, Part.Pelvis | Part.Legs, false);
        }
        return p;
    }

    // ------------------------------------------------------------------ standing
    static Pose Idle(Fighter f, Pose stance, bool combat, float time, float turn)
    {
        var p = stance;
        float seed = (f.Id * 37) % 100 * 0.37f;
        if (!combat)
        {
            // weight shifts from foot to foot, the gaze wanders
            float shift = MathF.Sin(time * 0.45f + seed);
            p.LeanS += shift * 1.6f;
            p.Yaw += shift * 2;
            p.LHipR += 2 + shift * 1.5f; p.RHipR += 2 - shift * 1.5f;
            p.LKnee += MathF.Max(0, shift) * 4; p.RKnee += MathF.Max(0, -shift) * 4;   // the unweighted knee softens; its foot stays down
            p.HeadY += MathF.Sin(time * 0.31f + seed * 2) * 14 + MathF.Sin(time * 0.83f + seed) * 4;
            p.HeadP += MathF.Sin(time * 0.27f + seed) * 4;
        }
        else
        {
            // light bounce on the balls of the feet
            p.Bob += MathF.Sin(time * 4.2f + seed) * 0.008f;
        }
        // turning on the spot: small stepping instead of spinning on frozen feet
        float tw = f.SteppedFootwork ? 0 : U.Clamp01((MathF.Abs(turn) - 0.8f) / 2f);
        if (tw > 0)
        {
            float s = MathF.Sin(f.GaitPhase);
            p.LHipP += 12 * s * tw; p.RHipP -= 12 * s * tw;
            p.LKnee += 22 * MathF.Max(0, MathF.Cos(f.GaitPhase)) * tw; p.RKnee += 22 * MathF.Max(0, -MathF.Cos(f.GaitPhase)) * tw;
            p.LeanS += U.Clamp(-turn * 0.6f, -2, 2);
        }
        return p;
    }
}
