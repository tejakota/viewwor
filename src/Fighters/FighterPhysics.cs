using System.Numerics;

namespace Viewwor;

/// <summary>
/// The physical side of a fight: blows that actually reach the body they hit, momentum carried from the striking
/// fist or foot into the body it lands on, falls that follow gravity, and getting up the way people do.
///
/// Sources for the numbers:
/// - strike momentum: effective mass x contact speed (see <see cref="Clips.EffectiveMass"/> and the contact speeds in
///   <see cref="Clips.Moves"/>); a fist punch delivers ~17-23 N·s (Adamec et al. 2021).
/// - contact happens while the fist is still moving, at ~78 % of its peak speed (lead straight, PMC9798280).
/// - falls from standing reach the floor ~0.7 s after balance is lost, with an initial ~0.2-0.3 s purely passive,
///   inertial phase (Frontiers in Neurology 2018, 9:986); a conscious faller flexes the knees and hips to lower the
///   body and puts the hands out (impact to the outstretched hands in all induced falls - Hsiao and Robinovitch);
///   a knocked-out fighter shows the "fencing response" - one arm stiffly extended, the other flexed - often before
///   reaching the ground (Hosseini and Lifshitz 2009).
/// - young adults rise from lying on their back by sitting up, then crouching, then standing ("Sit and Crouch",
///   Alexander et al. 2000); from lying face down, by pushing up to hands and knees first.
/// </summary>
public abstract partial class Fighter
{
    /// <summary>Body mass in kg: a 68 kg adult at scale 1, growing with build and with height cubed.</summary>
    public float Mass => 68f * Scale * Scale * Scale * MathF.Sqrt(MathF.Max(0.5f, Look.Width));

    /// <summary>While a strike that measured its contact is on its way: the centre-to-centre distance at which it
    /// meets the target's body (0 otherwise). Lets the two bodies come that close for the blow.</summary>
    public float ContactDist;

    // ------------------------------------------------------------------ reaching the target
    static readonly Matrix4x4[] zb = new Matrix4x4[Skin.BoneCount];
    /// <summary>Head-centre / chest-centre offsets in their bone frames and the flesh around them (m).</summary>
    public static readonly Vector3 HeadCentre = new(0, 0.18f, 0.04f), ChestCentre = new(0, 0.17f, 0.03f);
    public const float HeadR = 0.10f, ChestR = 0.13f;

    /// <summary>Where the target zone (head or chest/belly) is right now, as drawn (world).</summary>
    public Vector3 ZonePoint(Zone z)
    {
        var p = Pose; p.Bob += Rig.GroundOffset(p, Look);
        Rig.Measure(p, Look, zb);
        var local = z == Zone.Head ? Vector3.Transform(HeadCentre, zb[Skin.Head]) : Vector3.Transform(ChestCentre, zb[Skin.Chest]);
        return Pos + Vector3.Transform(local * Scale, Matrix4x4.CreateRotationY(Facing));
    }

    /// <summary>Horizontal distance from this fighter's centre to the target zone at which the striking surface meets
    /// its skin (1 cm of give - two solid bodies cannot pass into each other), and the zone point itself.</summary>
    public float ZoneContact(in Clips.Strike st, AttackDef a, Fighter target, out Vector3 zone)
    {
        zone = target.ZonePoint(a.Zone == Zone.Head ? Zone.Head : Zone.Body);
        float reach = new Vector2(st.Pos.X, st.Pos.Z).Length() * Scale;
        float r = (a.Zone == Zone.Head ? HeadR : ChestR * MathF.Sqrt(target.Look.Width)) * target.Scale;
        return MathF.Max(0.2f, reach + r - 0.01f);
    }
    /// <summary>Centre-to-centre distance at which this strike's knuckles / foot / elbow meet the target's surface.</summary>
    public float ContactDistance(in Clips.Strike st, AttackDef a, Fighter target)
    {
        float reach = new Vector2(st.Pos.X, st.Pos.Z).Length() * Scale;
        // the surface in front of the target's centre line: head ~0.10 m, chest / belly ~0.13 m (scaled with build)
        float surface = (a.Zone == Zone.Head ? 0.10f : 0.13f * MathF.Sqrt(target.Look.Width)) * target.Scale;
        return MathF.Max(0.3f, reach + surface - 0.05f);   // aimed ~5 cm through the surface, as strikers are taught
    }

    /// <summary>The direction the striking limb is offset from the body's facing at contact (the cross lands right
    /// of centre, the hook well out to the side): turn so it lands on the target's centre line.</summary>
    public static float StrikeYaw(in Clips.Strike st) => MathF.Atan2(st.Pos.X, st.Pos.Z);

    /// <summary>World velocity of the striking surface at contact (m/s).</summary>
    public Vector3 StrikeVelocity(AttackDef a, in Clips.Strike st)
    {
        float speed = Clips.Moves.TryGetValue(a.Kind, out var m) ? m.Speed : 1;
        return Vector3.Transform(st.Vel * speed * AtkSpeed * Scale, Matrix4x4.CreateRotationY(Facing));
    }

    /// <summary>Closes (or opens) the distance during the wind-up so the blow lands on the body at the moment of
    /// contact, and lines the striking limb up with the target. Returns false when the move has no measured contact.</summary>
    bool SpaceStrike(AttackDef a, bool inStart, float dt)
    {
        ContactDist = 0;
        if (a.UsesWeapon || !Clips.Contact(a, out var st)) return false;
        var tgt = LockTarget;
        // Arjun's combo goes on to the next man when the one he was hitting goes down (it kept swinging at the
        // fallen man - about a fifth of his missed blows in the autopilot fights)
        if (IsPlayer && a.Kind != AtkKind.Stomp && (tgt == null || !tgt.Alive || tgt.IsDowned) && AtkT < a.Startup)
        {
            var nt = Game.I.BestTarget(Pos, Fwd, 2.6f, false);
            if (nt != null) { LockTarget = tgt = nt; }
        }
        if (tgt == null || !tgt.Alive || tgt.IsDowned) { MoveVel = Vector3.Zero; return true; }
        float Dz = ZoneContact(st, a, tgt, out var zone);
        float dist = U.FlatDist(Pos, zone);
        float reach = IsPlayer ? 1.5f : 0.9f;          // how far a fighter will step in to land it (Arjun commits: 1.5 m)
        if (dist - Dz > reach + 0.4f) { MoveVel = Vector3.Zero; return true; }   // out of range: the blow whiffs
        // centre-to-centre distance the bodies need to come to (for the body separation)
        ContactDist = MathF.Max(0.3f, U.FlatDist(Pos, tgt.Pos) - (dist - Dz));
        if (inStart)
        {
            Facing = U.DampAngle(Facing, U.YawTo(Pos, zone) - StrikeYaw(st), 20, dt);
            float left = (a.Startup - AtkT) / MathF.Max(0.2f, AtkSpeed) / (Phys.On ? MathF.Max(0.3f, lastFreePace) : 1);
            float v = (dist - Dz) / MathF.Max(left, 0.03f);
            if (Phys.On) v = MathF.Min(stepIn ? 3.4f : v, 3.4f);    // stepping in: as fast as steps can carry a man (a lunge, not a sprint)
            v = Math.Clamp(v, -2.5f, 6f) * SpeedMul;
            // and no faster than he can still stop from when he gets there (the punch lands off a step, not a slide)
            if (Phys.On) v = v >= 0 ? MathF.Min(v, ArriveSpeed(dist - Dz)) : MathF.Max(v, -ArriveSpeed(Dz - dist));
            MoveVel = U.Norm(U.Flat(zone - Pos)) * v;
        }
        else if (IsPlayer)
        {   // through the blow a committed fighter keeps tracking a man who moves - a short drive on into him, the
            // fist following the target (a man stepping away mid-punch was the commonest miss)
            Facing = U.DampAngle(Facing, U.YawTo(Pos, zone) - StrikeYaw(st), 12, dt);
            MoveVel = U.Norm(U.Flat(zone - Pos)) * Math.Clamp((dist - Dz) / 0.06f, 0f, 3f) * SpeedMul;
        }
        else MoveVel = Vector3.Zero;
        return true;
    }

    // ------------------------------------------------------------------ momentum
    /// <summary>Momentum from a blow: the body as a whole takes J / m (conservation of momentum), the head or torso
    /// whips according to where it landed and which way the fist or foot was travelling.</summary>
    public bool TakeMomentum(Fighter attacker, AttackDef a, float share = 1)
    {
        Vector3 J;
        if (a.UsesWeapon)
        {
            if (attacker.Held == null) return false;
            J = attacker.WeaponImpulse(a, this) * share;
        }
        else
        {
            if (!Clips.Contact(a, out var st)) return false;
            // the speed the limb was drawn with, relative to the body it lands on (a man walking onto a punch takes more)
            var v = Phys.On ? attacker.DrawnStrikeVelocity(a, st) - U.Flat(Vel + Knock) : attacker.StrikeVelocity(a, st);
            J = v * Clips.EffectiveMass(a, attacker.Mass) * attacker.AtkPower * share;   // N·s
        }
        Knock += U.Flat(J) / Mass;
        if (Phys.On && attacker != this)
        {   // third law: he gets the same momentum back - less what the floor takes through his planted feet while the
            // blow is in contact (mu m g x ~15 ms for a fist, ~0.1 s for a pushing foot; nothing in the air)
            var Jf = U.Flat(J); float jl = Jf.Length();
            bool foot = !a.UsesWeapon && Clips.Contact(a, out var s2) && s2.Limb is Limb.LFoot or Limb.RFoot;
            bool air = attacker.Pos.Y > 0.01f || a.Kind is AtkKind.JumpKick or AtkKind.VFlip;
            float hold = air ? 0 : Phys.Grip * attacker.Mass * (foot ? 0.10f : 0.015f);
            if (jl > hold) attacker.Knock -= Jf * ((jl - hold) / jl) / attacker.Mass;
        }
        LastImpulse = J;
        RotateFromBlow(J, a.Zone, a.UsesWeapon && a.Kind is AtkKind.EStick or AtkKind.WeaponSmash);
        return true;
    }

    /// <summary>
    /// The angular side of a blow. The momentum J lands at a point on the head, chest or leg; about the joint that
    /// part turns on it is an angular impulse r x J, and the part starts turning at w = (r x J) / I:
    /// - the head (5.8 % of body mass) about the base of the neck, I = m (d^2 + k^2), k ~ 7 cm;
    /// - the upper body (head, trunk above the hips and arms, ~49 % of body mass, de Leva 1996, its centre ~0.30 m
    ///   above the hips) about the hip joints.
    /// Neck and trunk muscles then pull them back like damped springs (see Springs): the head peaks within
    /// ~50-100 ms, the trunk in ~0.2 s, as in measured perturbation responses.
    /// </summary>
    void RotateFromBlow(Vector3 J, Zone zone, bool overhead)
    {
        var p = Pose; p.Bob += Rig.GroundOffset(p, Look);
        Rig.Measure(p, Look, zb);
        // the blow in body space: x = his left, y = up, z = forward (scale 1 lengths, real metres x Scale)
        var left = -Rt;
        var Jl = new Vector3(Vector3.Dot(J, left), J.Y, Vector3.Dot(J, Fwd));
        if (Jl.LengthSquared() < 1e-6f) return;
        var from = -Vector3.Normalize(Jl);     // the side the blow arrived from
        float s = Scale, m = Mass;
        Vector3 contact = zone switch
        {
            Zone.Head => Vector3.Transform(HeadCentre, zb[Skin.Head]) + from * HeadR + (overhead ? new Vector3(0, 0.06f, 0) : Vector3.Zero),
            Zone.Legs => (zb[Skin.LThigh].Translation + zb[Skin.LShin].Translation) * 0.5f,
            _ => Vector3.Transform(ChestCentre, zb[Skin.Chest]) + from * ChestR,
        };
        var neck = zb[Skin.Neck].Translation;
        var hip = zb[Skin.Pelvis].Translation;
        const float D = 57.2958f;
        if (zone == Zone.Head)
        {
            var r = (contact - neck) * s;
            float mh = 0.058f * m, I = mh * (r.LengthSquared() + 0.0049f);
            var w = Vector3.Cross(r, Jl) / I * D;
            vHeadP += w.X; vHeadY += w.Y; vHeadR += w.Z;
        }
        {
            var r = (contact - hip) * s;
            float mu = 0.49f * m, I = mu * (0.30f * 0.30f + 0.12f * 0.12f) * s * s;
            var w = Vector3.Cross(r, Jl) / I * D;
            // the trunk turns at the hips and curls at the spine about equally (a body blow doubles you over)
            float spine = zone == Zone.Body ? 0.5f : 0.25f;
            vLeanF += w.X * (1 - spine); vBend += w.X * spine;
            vLeanS += w.Z; vTwist += w.Y;
        }
        if (zone == Zone.Legs) vLeanS += -Jl.X / m * 60;
    }

    /// <summary>Momentum a swung weapon delivers: the shaft turning about the hands has an effective mass
    /// I_grip / r^2 at the point of contact r (uniform shaft, I_grip = m (z1^3 - z0^3) / 3 (z1 - z0)), plus the arm
    /// behind it (2.9 kg at the fist, Walilko et al. 2005) geared down by (h / (h + r))^2 for a shoulder-to-hand
    /// length h; the contact point moves at the tip speed scaled to its radius; a bounce off the body (restitution
    /// e) adds (1 + e).</summary>
    public Vector3 WeaponImpulse(AttackDef a, Fighter target)
    {
        var d = Held.Def;
        var sh = Rig.ShaftOf(Held.Kind) ?? (-0.1f, 0.6f, 0.03f);
        float z0 = sh.z0 * Scale, z1 = sh.z1 * Scale, h = 0.55f * Scale;
        float r = 0.75f * z1;
        float I = d.Mass * (z1 * z1 * z1 - z0 * z0 * z0) / (3 * (z1 - z0));
        float mEff = I / (r * r) + 2.9f * MathF.Pow(h / (h + r), 2);
        float v = d.TipSpeed * (h + r) / (h + z1) * AtkPower;
        var flat = U.Norm(U.Flat(target.Pos - Pos));
        Vector3 dir = a.Kind is AtkKind.EStick or AtkKind.WeaponSmash
            ? Vector3.Normalize(flat * 0.6f - Vector3.UnitY * 0.8f)                       // overhand: down and through
            : Vector3.Normalize(flat * 0.45f + Rt * (a.Side >= 0 ? -1 : 1) * 0.9f);      // a flat swing comes across
        return dir * mEff * v * (1 + d.Restitution);
    }

    /// <summary>The last blow's momentum (N·s, world).</summary>
    public Vector3 LastImpulse;

    /// <summary>How much of the last head blow came straight on (1) rather than from the side or below (0).</summary>
    public float Frontal
    {
        get
        {
            var j = LastImpulse; float l = j.Length();
            return l < 1e-3f ? 1 : MathF.Max(0, -Vector3.Dot(j, Fwd)) / l;
        }
    }

    /// <summary>Feet sliding or bracing against the floor: Coulomb friction (constant deceleration) rather than a
    /// fixed fraction per second. Braced on both feet ~0.6 g, stumbling ~0.4 g, a body sliding on the floor ~0.45 g.</summary>
    float KnockDecel => State switch
    {
        FState.Fall => 0, // the fall itself carries the body (pendulum below)
        FState.Stagger => 0.4f * 9.81f,
        FState.Down or FState.KO => 0.45f * 9.81f,
        _ => 0.6f * 9.81f
    };

    void Friction(float dt)
    {
        float s = Knock.Length(), a = KnockDecel * dt;
        Knock = s <= a ? Vector3.Zero : Knock * ((s - a) / s);
    }

    // ------------------------------------------------------------------ falling
    // the body as a rigid pendulum pivoting on the feet: theta'' = (g / L) sin(theta), L = 2/3 of the body's height for
    // a uniform rod pivoting at one end; the knees giving way shorten it
    float fallTh, fallW, fallBuckle, fallOver;
    Vector3 fallDir, fallPivot;
    bool fallKO;
    public float FallAngle => fallTh;
    public bool FallKO => fallKO;

    const float Stature = 1.78f, LyingPelvis = 0.13f;

    void BeginFall(Vector3 dir, float speed)
    {
        fallDir = U.Norm(U.Flat(dir)); if (fallDir.LengthSquared() < 0.5f) fallDir = -Fwd;
        fallDir = Game.I.ClearFallDir(this, fallDir);
        FallSign = Vector3.Dot(fallDir, Fwd) >= 0 ? 1 : -1;
        fallKO = HP <= 0;
        fallTh = 0.07f;                                   // ~4 degrees: balance already lost
        float lc = 0.56f * Stature * Scale;               // centre of mass height
        fallW = MathF.Max(0.35f, speed / lc);             // the blow's momentum sets the initial rotation
        fallBuckle = 0;
        fallPivot = Pos;
        // (his hips are taken to be where they are, already this far over his feet: starting the count at zero threw
        // the body 7 cm forward in the first step of every fall, 13 cm when he was carried fast)
        fallOver = Phys.On ? Rig.HipH * Scale * MathF.Sin(fallTh) : 0;
        Knock = Vector3.Zero;
    }

    /// <summary>One step of the fall; returns true on impact with the floor.</summary>
    bool StepFall(float dt)
    {
        // aim the body square to the fall: it twists toward falling straight back or straight forward
        float want = U.YawTo(Vector3.Zero, FallSign < 0 ? -fallDir : fallDir);
        Facing = U.DampAngle(Facing, want, 5, dt);
        // knees give way: at once when knocked out, a controlled squat when conscious
        fallBuckle = MathF.Min(1, fallBuckle + dt / (fallKO ? 0.3f : 0.45f));
        float L = 2f / 3f * Stature * Scale * (1 - (fallKO ? 0.28f : 0.18f) * fallBuckle);
        fallW += 9.81f / L * MathF.Sin(fallTh) * dt;
        fallTh += fallW * dt;
        float hip = Rig.HipH * Scale;
        float over = hip * MathF.Sin(MathF.Min(fallTh, 1.45f)) * (1 - 0.25f * fallBuckle);
        var target = fallPivot + fallDir * over;
        // A falling man that something else moved (another body pressing on him, a crate he was moved out of) is not
        // pulled back to the line he started on - that sent him 90 cm in one step. He carries on from where he is:
        // each step adds only how much further the hips have come over the feet.
        MoveVel = dt > 0 ? (Phys.On ? fallDir * (over - fallOver) : target - Pos) / dt : Vector3.Zero;
        fallOver = over;
        if (hip * MathF.Cos(fallTh) > LyingPelvis * Scale) return false;
        // impact: whatever horizontal speed is left slides the body along the floor
        Knock = fallDir * hip * fallW * MathF.Cos(fallTh) * 0.6f;
        LandSpeed = hip * fallW * MathF.Sin(fallTh);
        return true;
    }

    /// <summary>For checking: the gap (m) between this fighter's striking surface, as drawn now, and the nearest
    /// body surface of the target (head, chest, belly); negative = pressing into it.</summary>
    public float StrikeGap(AttackDef a, Fighter target)
    {
        if (!Clips.Contact(a, out var st)) return float.NaN;
        var bones = new Matrix4x4[Skin.BoneCount];
        Vector3 World(Fighter f, Vector3 local) => f.Pos + Vector3.Transform(local * f.Scale, Matrix4x4.CreateRotationY(f.Facing));
        var p = DrawnPose;
        Rig.Measure(p, Look, bones);
        var (bone, off) = st.Limb switch
        {
            Limb.LFist => (Skin.LHand, new Vector3(0, -0.085f, 0)), Limb.RFist => (Skin.RHand, new Vector3(0, -0.085f, 0)),
            Limb.LFoot => (Skin.LFoot, new Vector3(0, -0.05f, 0.075f)), Limb.RFoot => (Skin.RFoot, new Vector3(0, -0.05f, 0.075f)),
            Limb.LKnee => (Skin.LShin, new Vector3(0, 0, 0.045f)), Limb.RKnee => (Skin.RShin, new Vector3(0, 0, 0.045f)),
            Limb.LElbow => (Skin.LFore, new Vector3(0, 0, -0.035f)), _ => (Skin.RFore, new Vector3(0, 0, -0.035f))
        };
        var hit = World(this, Vector3.Transform(off, bones[bone]));
        // measured against the same solid body shapes the collisions use; the fist / foot / elbow radius subtracted
        float limbR = (st.Limb is Limb.LFoot or Limb.RFoot ? 0.05f : 0.045f) * Scale;
        var shapes = new List<Rig.Shape>();
        Rig.FightShapes(target.Bones, target.Scale, shapes);
        // distance to the nearest surface: grow the limb radius until it touches (bisection on the ellipsoid test)
        float gap = float.MaxValue;
        foreach (var sh in shapes)
        {
            float pen = Rig.Inside(sh, hit, limbR, out _);
            if (pen > 0) { gap = MathF.Min(gap, -pen); continue; }
            float lo = 0, hi = 1.5f;
            if (Rig.Inside(sh, hit, limbR + hi, out _) <= 0) continue;
            for (int i = 0; i < 18; i++) { float mid = (lo + hi) / 2; if (Rig.Inside(sh, hit, limbR + mid, out _) > 0) hi = mid; else lo = mid; }
            gap = MathF.Min(gap, hi);
        }
        return gap;
    }

    /// <summary>Where a blow actually lands, as drawn: the point of the target's body (or the forearm he blocks with)
    /// that the striking surface - knuckles, instep, elbow, or the part of the stick that meets him - touches.
    /// Null if the striking part can't be found. gap: how far the striking surface was from that skin.</summary>
    public Vector3? ImpactPoint(AttackDef a, Fighter target, out float gap) => ImpactPoint(a, target, out gap, out _);

    /// <summary>As above, with the skin's outward normal there (the way the splash leaves the surface).</summary>
    public Vector3? ImpactPoint(AttackDef a, Fighter target, out float gap, out Vector3 normal)
    {
        gap = float.NaN; normal = Vector3.UnitY;
        if (!hasBones || !target.HasBones) return null;
        var shapes = new List<Rig.Shape>();
        Rig.FightShapes(target.Bones, target.Scale, shapes);
        // the nearest skin to a point: grow a sphere until it touches a part; the touching side is the skin there
        (float g, Vector3 surf, Vector3 n) Nearest(Vector3 pt, float r)
        {
            float bestG = float.MaxValue; Vector3 bestS = pt, bestN = Vector3.UnitY;
            foreach (var sh in shapes)
            {
                float pen = Rig.Inside(sh, pt, r, out var n);
                if (pen > 0) { if (-pen < bestG) { bestG = -pen; bestS = pt + n * (pen - r); bestN = n; } continue; }
                float lo = 0, hi = 1.2f;
                if (Rig.Inside(sh, pt, r + hi, out _) <= 0) continue;
                for (int i = 0; i < 16; i++) { float mid = (lo + hi) / 2; if (Rig.Inside(sh, pt, r + mid, out _) > 0) hi = mid; else lo = mid; }
                if (hi < bestG) { Rig.Inside(sh, pt, r + hi + 0.002f, out var n2); bestG = hi; bestS = pt - n2 * (hi + r); bestN = n2; }
            }
            return (bestG, bestS, bestN);
        }
        if (a.UsesWeapon && Held != null && Rig.ShaftOf(Held.Kind) is { } sh0)
        {
            // along the shaft, the part closest to him is what lands
            float best = float.MaxValue; Vector3 at = default, an = Vector3.UnitY;
            for (int i = 0; i <= 20; i++)
            {
                float z = sh0.z0 + (sh0.z1 - sh0.z0) * i / 20f;
                var pt = Vector3.Transform(new Vector3(0, 0, z), ShaftFrame());
                var (g, s2, n3) = Nearest(pt, sh0.r * Scale);
                if (g < best) { best = g; at = s2; an = n3; }
            }
            gap = best; normal = an; return at;
        }
        int bone; Vector3 off; float limbR;
        if (Clips.Contact(a, out var st))
        {
            (bone, off) = st.Limb switch
            {
                Limb.LFist => (Skin.LHand, new Vector3(0, -0.085f, 0)), Limb.RFist => (Skin.RHand, new Vector3(0, -0.085f, 0)),
                Limb.LFoot => (Skin.LFoot, new Vector3(0, -0.05f, 0.075f)), Limb.RFoot => (Skin.RFoot, new Vector3(0, -0.05f, 0.075f)),
                Limb.LKnee => (Skin.LShin, new Vector3(0, 0, 0.045f)), Limb.RKnee => (Skin.RShin, new Vector3(0, 0, 0.045f)),
            Limb.LElbow => (Skin.LFore, new Vector3(0, 0, -0.035f)), _ => (Skin.RFore, new Vector3(0, 0, -0.035f))
            };
            limbR = (st.Limb is Limb.LFoot or Limb.RFoot ? 0.05f : 0.045f) * Scale;
        }
        else
        {   // a procedural blow: whichever fist or foot is nearest him
            float bd = float.MaxValue; bone = Skin.RHand; off = new Vector3(0, -0.085f, 0);
            foreach (var (b, o) in new[] { (Skin.LHand, new Vector3(0, -0.085f, 0)), (Skin.RHand, new Vector3(0, -0.085f, 0)), (Skin.LFoot, new Vector3(0, -0.05f, 0.075f)), (Skin.RFoot, new Vector3(0, -0.05f, 0.075f)) })
            {
                float g0 = Nearest(Vector3.Transform(o, Bones[b]), 0.045f * Scale).g;
                if (g0 < bd) { bd = g0; bone = b; off = o; }
            }
            limbR = 0.045f * Scale;
        }
        var hit = Vector3.Transform(off, Bones[bone]);
        var (gg, surf, nn) = Nearest(hit, limbR);
        if (Phys.On && Phys.LimbGuard && Phys.LimbLands && bone is Skin.LHand or Skin.RHand or Skin.LFoot or Skin.RFoot)
        {   // a blow lands with whichever part of the forearm and fist (shin and foot) meets him first: a kick that
            // comes round onto his head with the ankle or the shin has landed, though the ball of the foot is past him;
            // a hook stopped on his raised forearm by its own forearm has landed there
            bool leg = bone is Skin.LFoot or Skin.RFoot;
            int midB = bone == Skin.LHand ? Skin.LFore : bone == Skin.RHand ? Skin.RFore : bone == Skin.LFoot ? Skin.LShin : Skin.RShin;
            var e = Bones[bone].Translation; var j = Bones[midB].Translation;
            float r2 = (leg ? 0.05f : 0.04f) * Scale;
            for (int k = 0; k < (leg ? 4 : 3); k++)
            {
                var (g2, s2, n2) = Nearest(k == 0 ? e : k == 1 ? (e + j) * 0.5f : k == 2 ? j : Vector3.Transform(SolePts[2] + new Vector3(0, 0.03f, -0.01f), Bones[bone]), k == 3 ? 0.03f * Scale : r2);
                if (g2 < gg) { gg = g2; surf = s2; nn = n2; }
            }
        }
        gap = gg; normal = nn; return surf;
    }

    /// <summary>The held stick's frame (world, the shaft along +Z) from the right hand as it is now: the grip
    /// solved on the hand mesh for the handle's thickness (as the rig draws it).</summary>
    public Matrix4x4 ShaftFrame()
    {
        var gr = Rig.GripFor(Held?.Def.Handle ?? 0.014f);
        return Matrix4x4.CreateRotationY(gr.Yaw * MathF.PI / 180) * Matrix4x4.CreateRotationX(gr.Tilt * MathF.PI / 180)
             * Matrix4x4.CreateTranslation(gr.Axis.X, gr.Axis.Y, gr.Axis.Z) * Bones[Skin.RHand];
    }

    /// <summary>Vertical speed of the hips when they hit the floor (m/s).</summary>
    public float LandSpeed;
}
