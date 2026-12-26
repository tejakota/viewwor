using System.Numerics;

namespace Viewwor;

/// <summary>
/// The limits of a real body, applied to the fighters (see <see cref="Phys"/>):
/// limb speed (a blow takes as long as the limb needs to get there), stepping into range under the grip of the shoes,
/// the momentum of a blow from the limb as it is drawn, and the momentum of two bodies running into each other.
/// </summary>
public abstract partial class Fighter
{
    /// <summary>How far this man's stride is a run rather than a walk (0-1), eased over a few steps.</summary>
    public float RunBlend, RunBlendT = -9;

    /// <summary>Forward speed (m/s) from which a man in a guard runs instead of shuffling. Guard footwork is one foot at
    /// a time: at 2.7 m/s the feet could not keep up and both left the floor together - a glide. People close
    /// distance faster than ~2 m/s by running.</summary>
    public static float GuardRunFrom => Phys.On ? 2.2f : 3.0f;

    // ------------------------------------------------------------------ limb speed
    static readonly Matrix4x4[] gA = new Matrix4x4[Skin.BoneCount], gB = new Matrix4x4[Skin.BoneCount];
    static readonly (int bone, Vector3 off, bool foot, Limb l1, Limb l2)[] Ends =
    {
        (Skin.LHand, new Vector3(0, -0.085f, 0), false, Limb.LFist, Limb.LFist), (Skin.RHand, new Vector3(0, -0.085f, 0), false, Limb.RFist, Limb.RFist),
        (Skin.LFore, new Vector3(0, 0, -0.035f), false, Limb.LElbow, Limb.LElbow), (Skin.RFore, new Vector3(0, 0, -0.035f), false, Limb.RElbow, Limb.RElbow),
        (Skin.LShin, new Vector3(0, 0, 0.045f), true, Limb.LKnee, Limb.LKnee), (Skin.RShin, new Vector3(0, 0, 0.045f), true, Limb.RKnee, Limb.RKnee),
        (Skin.LFoot, new Vector3(0, -0.05f, 0.075f), true, Limb.LFoot, Limb.LFoot), (Skin.RFoot, new Vector3(0, -0.05f, 0.075f), true, Limb.RFoot, Limb.RFoot),
    };
    /// <summary>How much of real time the blow's own clock ran at in the last step (1 = as timed, less = the limb was
    /// at its speed limit, 0 = cocked and waiting for the step-in).</summary>
    public float AtkPace = 1;
    /// <summary>The striking surface's velocity relative to the body in the last step of the wind-up (m/s, world axes).</summary>
    Vector3 limbVel; bool hasLimbVel;
    /// <summary>The man this blow actually met (hit, blocked or shrugged off) - not one it passed as he slipped it.</summary>
    public Fighter Connected;
    float stepInHeld; bool stepIn;

    /// <summary>The blow's pose at time t on its own clock, as UpdatePose builds it (before springs and feet).</summary>
    Pose AttackPoseAt(float t)
    {
        var p = Anim.Attack(Atk, t, Time, WalkPhase, Held != null);
        float from = this is Player pl && pl.IsCounter ? Atk.Startup * 0.6f : 0.08f;
        if (p.C != null && t < from) p = Pose.Lerp(atkFrom, p, U.EaseInOut(t / from));
        // (as it is set on the floor when drawn: a jump stays above it)
        p.Ground = Pos.Y > 0.01f || Atk.Kind is AtkKind.VFlip or AtkKind.JumpKick ? (byte)1 : (byte)0;
        return p;
    }

    /// <summary>The peak speed this blow's striking limb is allowed (m/s): its measured contact speed / 0.78.</summary>
    float StrikeCap(Limb limb, bool foot)
    {
        float cap = foot ? Phys.FootMax : Phys.HandMax;
        if (Clips.Moves.TryGetValue(Atk.Kind, out var m) && m.Contact > 0 && Clips.Contact(Atk, out var st) && st.Limb == limb)
            cap = MathF.Min(cap, m.Contact / Phys.ContactOfPeak);
        return cap * Scale * MathF.Max(1f, MathF.Sqrt(AtkPower));
    }

    /// <summary>How far the blow's clock moves in this step: its own speed, held back so that no hand or foot moves
    /// faster than a human limb can (the wind-up then simply takes the time the limb needs), and held cocked while the
    /// body is still stepping into range.</summary>
    float AttackStep(float dt)
    {
        float full = dt * AtkSpeed;
        if (!Phys.On || dt <= 0 || Atk == null) { AtkPace = 1; return full; }
        if (StepInHold(dt)) { AtkPace = 0; return 0; }
        var p0 = AttackPoseAt(AtkT); p0.Bob += Rig.GroundOffset(p0, Look); Rig.Measure(p0, Look, gA);
        Limb strike = Limb.Auto;
        if (!Atk.UsesWeapon && Clips.Contact(Atk, out var st)) strike = st.Limb;
        float step = full; Vector3 sv = default; bool got = false;
        for (int it = 0; it < 3; it++)
        {
            var p1 = AttackPoseAt(AtkT + step); p1.Bob += Rig.GroundOffset(p1, Look); Rig.Measure(p1, Look, gB);
            float worst = 0;
            foreach (var (bone, off, foot, l1, l2) in Ends)
            {
                var d = (Vector3.Transform(off, gB[bone]) - Vector3.Transform(off, gA[bone])) * Scale;
                bool isStrike = strike != Limb.Auto && (strike == l1 || strike == l2);
                float cap = StrikeCap(isStrike ? strike : Limb.Auto, foot);
                worst = MathF.Max(worst, d.Length() / dt / cap);
                if (isStrike) { sv = d / dt; got = true; }
            }
            if (worst <= 1.02f) break;
            step = MathF.Max(step / worst, full * 0.08f);
            if (step <= full * 0.08f + 1e-7f && it > 0) break;
        }
        if (Phys.LimbGuard && Phys.PaceLoop && StrikeLagT > Time - 0.05f - dt && StrikeLag > 0.01f * Scale)
        {   // the limb as it was drawn is behind the movement - with the body's own speed and the aim on top of the
            // movement's, its end was at a limb's speed: the movement waits for it (it arrives when it can, on time
            // by its own clock, instead of being counted from behind or drawn faster than an arm moves)
            float m = (StrikeFoot ? EngineLog.FootMax : EngineLog.FistMax) * 0.93f * Scale * dt;
            float pace = StrikeAnim > 1e-4f ? Math.Clamp((m - StrikeLag) / StrikeAnim, 0f, 1f) : StrikeLag > m * 0.5f ? 0f : 1f;
            step = MathF.Min(step, full * pace);
        }
        AtkPace = step / full; lastFreePace = AtkPace;
        if (got && AtkT < Atk.Startup && AtkT > Atk.Startup * 0.6f)
        {   // the speed it comes in at: the fastest of the last part of the wind-up (a capture whose contact frame is
            // the limb's full extension has it almost stopped there)
            var wv = Vector3.Transform(sv, Matrix4x4.CreateRotationY(Facing));
            if (!hasLimbVel || wv.LengthSquared() > limbVel.LengthSquared()) limbVel = wv;
            hasLimbVel = true;
        }
        return step;
    }

    /// <summary>World velocity of the striking surface at contact as it was drawn: the limb's own motion plus the
    /// body's. Falls back to the table's contact speed when the limb was not measured.</summary>
    public Vector3 DrawnStrikeVelocity(AttackDef a, in Clips.Strike st)
    {
        var table = StrikeVelocity(a, st);
        if (!Phys.On || !hasLimbVel) return table;
        var v = limbVel;
        // the direction the clip strikes in is kept (the last step before contact can be a few degrees off it); the
        // speed is what was drawn, within what the clip can explain
        float sp = Math.Clamp(v.Length(), 0.5f * table.Length(), 1.4f * table.Length());
        var dir = table.LengthSquared() > 1e-6f ? Vector3.Normalize(table) : U.Norm(v);
        return dir * sp + U.Flat(Vel + Knock);
    }

    /// <summary>The bones of the arm or leg that is delivering this man's blow at <paramref name="other"/> right now
    /// (null if none): that limb meets him as a blow, not as a body to be pushed away from.</summary>
    public int[] StrikingAt(Fighter other)
    {
        if (State != FState.Attack || Atk == null || Atk.UsesWeapon || !(LockTarget == other || HitSet.Contains(other)) || !Clips.Contact(Atk, out var st)) return null;
        return st.Limb switch
        {
            Limb.LFist or Limb.LElbow => ArmL, Limb.RFist or Limb.RElbow => ArmR, Limb.LFoot or Limb.LKnee => LegL, Limb.RFoot or Limb.RKnee => LegR, _ => null
        };
    }
    static readonly int[] ArmL = { Skin.LUp, Skin.LFore, Skin.LHand }, ArmR = { Skin.RUp, Skin.RFore, Skin.RHand }, LegL = { Skin.LThigh, Skin.LShin, Skin.LFoot }, LegR = { Skin.RThigh, Skin.RShin, Skin.RFoot };

    // ------------------------------------------------------------------ stepping into range
    /// <summary>The blow waits cocked (a quarter of the way into its wind-up) while the body, which can only
    /// accelerate as hard as its shoes grip, is still too far away to land it - the step-in of a real punch or kick.</summary>
    bool StepInHold(float dt)
    {
        stepIn = false;
        if (Atk.UsesWeapon || !Clips.Contact(Atk, out var st)) return false;
        if (Clips.Moves.TryGetValue(Atk.Kind, out var cm) && cm.RootMotion) return false;
        if (AtkT < Atk.Startup * 0.25f || AtkT >= Atk.Startup) return false;
        var tgt = LockTarget;
        if (tgt == null || !tgt.Alive || tgt.IsDowned || stepInHeld > Phys.StepInMax) return false;
        float Dz = ZoneContact(st, Atk, tgt, out var zone);
        float D = U.FlatDist(Pos, zone) - Dz;
        if (Phys.TurnLimit && MathF.Abs(U.Wrap(U.YawTo(Pos, zone) - StrikeYaw(st) - Facing)) > 0.6f)
        {   // still turning to face him: the blow stays cocked (it is not thrown at a man behind one's back)
            stepInHeld += dt; stepIn = true;
            return true;
        }
        float reach = IsPlayer ? 1.5f : 0.9f;
        if (D > reach + 0.4f) return false;             // too far to commit to: the blow goes out and misses
        float left = (Atk.Startup - AtkT) / MathF.Max(0.2f, AtkSpeed) / MathF.Max(0.3f, lastFreePace);
        var dir = U.Norm(U.Flat(zone - Pos));
        float vc = MathF.Max(0, Vector3.Dot(Vel, dir));
        // what the body can still cover before contact: its speed now, plus what the shoes' grip adds; the arm or leg
        // itself can be aimed a hand's breadth further (see ReachStrike)
        // (the travelling is done here, on stepping feet, before the blow goes: once it is under way the feet stand)
        float can = 0.35f * vc * left + 0.12f * Scale;
        if (D <= can) return false;
        stepInHeld += dt; stepIn = true;
        return true;
    }
    float lastFreePace = 1;

    /// <summary>The speed to close a distance with so the body can still stop there (v^2 = 2 a d).</summary>
    public static float ArriveSpeed(float d) => MathF.Sqrt(2 * Phys.Grip * MathF.Max(0, d));

    // ------------------------------------------------------------------ bodies running into each other
    /// <summary>A push from another body (N·s, horizontal): what opposes this man's own walking stops his legs, the
    /// rest carries him; a hard one makes him stagger, or fall if his balance is gone.</summary>
    public void BodyImpulse(Vector3 J, Fighter from)
    {
        var dv = U.Flat(J) / Mass; float l = dv.Length();
        if (l < 1e-4f) return;
        var n = dv / l;
        float against = -Vector3.Dot(Vel, n);             // how fast he is walking into the push
        float take = Math.Clamp(against, 0, l);
        EngineLog.Struck(this);
        Vel += n * take;
        float rest = l - take;
        if (rest <= 0) return;
        Knock += n * rest;
        if (State is FState.Fall or FState.Down or FState.KO or FState.GetUp or FState.Grabbed or FState.Falling or FState.Entering) return;
        if (rest < 0.6f * Scale) return;
        // carried faster than a standing man's feet can catch without stepping (Hof's margin, as for a blow)
        LastHitTime = Time;
        Balance -= 22f * rest * (1 - BalanceResist);
        if (this is MasterNpc) return;
        if (Balance <= 0 && rest > 1.6f * Scale) { if (Held != null && !IsPlayer) Game.I.DropHeld(this); StartFall(n, Knock.Length()); return; }
        if (Balance <= 0) Balance = BalanceMax * 0.3f;
        if (State is FState.Idle or FState.Move or FState.Block or FState.Watch or FState.Taunt or FState.Hitstun)
        {
            StunTime = MathF.Min(0.7f, 0.22f + 0.1f * rest);
            SetState(FState.Stagger);
        }
    }
}
