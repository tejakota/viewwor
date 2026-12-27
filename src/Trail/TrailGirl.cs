using System.Numerics;
using System.Text.Json;

namespace Viewwor.Trail;

/// <summary>
/// The girl. Her movement is driven by measured motion capture: a child's acceleration and braking, the animation
/// matched to her ground speed, brake-then-pivot turning, a lean into acceleration, a real skid stop. Height is real:
/// she walks over terrain made of the world's solids, falls, climbs ledges, uses ladders, crawls under low ceilings,
/// pushes and pulls crates, and walks through doors into other depth lanes.
///
/// Jumps keep the capture's own horizontal travel and are airborne exactly while the captured feet are off the
/// ground (jump: frames 22-31, running leap: 11-19 at 30 fps): a gap is crossed only if there is ground under her
/// when the captured feet come down.
/// </summary>
public sealed class TrailGirl
{
    const float Accel0 = 4.2f, Brake = 5.5f, CrouchAccel = 2.2f, PushAccel = 0.9f, TurnTime = 0.32f, Gravity = 9.81f;
    const float FatalFall = 2.4f;      // metres: a child does not survive more
    const float HardLand = 1.1f, LadderSpeed = 0.42f;
    static (int, int)? Air(string shot) => shot == "jump" ? (22, 31) : shot == "run_leap" ? (11, 19) : null;

    public TrailWorld World; public Func<int, float> LaneZ;
    public int Lane; public Vector3 Pos;
    public J Meta;

    // input (player or solver)
    public float InX; public bool InUp, InDown, InRun, InCrouch, InJump, InGrab;

    public string State = "ground";    // ground | air | climb | ladder | door | dead | frozen
    public float Facing = 1, Yaw, Speed, Accel, Lean, CrouchAmt, PushAmt, PullAmt;
    public bool ForcedCrouch, Hidden;
    public string Shot = ""; public float ShotT, ShotX0, ShotY0;
    float idleTime; bool wasCrouch; float vy, vx, fallFrom;
    public float Noise;                // metres of hearing radius this frame
    public Solid Grabbed;
    public float PivotY;               // the model's offset (the capture's own rise in a climb is taken out)
    public string Mode = "normal";     // normal | climb | hang | scared : which whole-body animation
    public float ClimbRate;            // how fast the climb animation runs

    // per-state scratch
    public float StT, StT2, StRate, StX0, StGrabX, StLandX, StY0, StTop, StZ0, StZ1, StX1, StY1; public bool StCrouch; public int StLane; public Ladder StLadder;

    /// <summary>Going through a door: seconds it takes (0: 1.25), and - if set - never faster at its fastest than this
    /// share of her running speed (a door two lanes away then takes longer than one next door).</summary>
    public float DoorTime, DoorPace;
    public float Walk = 1.06f, Jog = 2.13f, Run = 2.61f, Sneak = 0.37f, Push = 0.35f, Pull = 0.36f;

    public event Action<string> Died; public event Action<float> Landed; public event Action<string> Fired; public event Action<string> Cancelled;

    public void Setup(TrailWorld w, Func<int, float> laneZ, J meta)
    {
        World = w; LaneZ = laneZ; Meta = meta;
        Walk = meta.O("walk").F("speed", Walk); Jog = meta.O("jog").F("speed", Jog); Run = meta.O("run").F("speed", Run);
        Sneak = meta.O("sneak").F("speed", Sneak); Push = meta.O("push").F("speed", Push); Pull = MathF.Abs(meta.O("pull").F("speed", Pull));
        foreach (var k in meta.Keys()) { var rx = meta.O(k).FA("root_x"); if (rx.Length > 0) rootX[k] = rx; }
        climbY = meta.O("climb").FA("root_y"); climbLen = meta.O("climb").F("length", 2.17f);
    }

    readonly Dictionary<string, float[]> rootX = new(); float[] climbY = Array.Empty<float>(); float climbLen = 2.17f;

    public void Fire(string s) { Shot = s; ShotT = 0; ShotX0 = Pos.X; ShotY0 = Pos.Y; Fired?.Invoke(s); }
    public void CancelShot() { if (Shot != "") Cancelled?.Invoke(Shot); Shot = ""; }

    float RootX(string s, float t)
    {
        if (!rootX.TryGetValue(s, out var rx) || rx.Length == 0) return 0;
        float f = Math.Clamp(t * 30f, 0, rx.Length - 1f);
        int i = (int)f, j = Math.Min(i + 1, rx.Length - 1);
        return rx[i] + (rx[j] - rx[i]) * (f - i) - rx[0];
    }

    float ClimbRise(float t)
    {
        if (climbY.Length == 0) return 0;
        float tt = t - MathF.Floor(t / climbLen) * climbLen;
        float f = Math.Clamp(tt * 30f, 0, climbY.Length - 1f);
        int i = (int)f, j = Math.Min(i + 1, climbY.Length - 1);
        return climbY[i] + (climbY[j] - climbY[i]) * (f - i);
    }

    public float Height => CrouchAmt > 0.5f ? TrailWorld.CrouchH : TrailWorld.StandH;
    public bool IsBusy => State != "ground" || Shot is "pickup" or "jump" or "run_leap";
    public float ShotLength(string s) => Meta.O(s).F("length", 1);

    public void Kill(string cause)
    {
        if (State == "dead") return;
        State = "dead"; CancelShot(); Speed = 0;
        Mode = cause is "caught" or "seen" or "shot" ? "scared" : "hang";
        Died?.Invoke(cause);
    }

    public void Freeze(bool on) { if (on) { State = "frozen"; Speed = 0; } else if (State == "frozen") State = "ground"; }

    public void EnterDoor(int toLane, float toX, float toY)
    {
        CancelShot(); State = "door"; Speed = 0;
        StT = 0; StZ0 = Pos.Z; StZ1 = LaneZ(toLane); StX0 = Pos.X; StX1 = toX; StY0 = Pos.Y; StY1 = toY; StLane = toLane;
    }

    static float MoveToward(float a, float b, float d) => MathF.Abs(b - a) <= d ? b : a + MathF.Sign(b - a) * d;
    static float Lerp(float a, float b, float k) => a + (b - a) * k;

    public void Update(float dt)
    {
        Noise = 0; float prev = Speed;
        switch (State)
        {
            case "dead": case "frozen": Speed = MoveToward(Speed, 0, Brake * dt); Post(dt, prev); return;
            case "door": Door(dt); Post(dt, prev); return;
            case "climb": Climb(dt); Post(dt, prev); return;
            case "ladder": OnLadder(dt); Post(dt, prev); return;
            case "air": InAir(dt); Post(dt, prev); return;
        }
        Ground(dt);
        Post(dt, prev);
        if (World.InWater(Pos.X, Pos.Y, Lane)) Kill("water");
    }

    void Door(float dt)
    {
        StT += dt;
        float dist = new Vector3(StX1 - StX0, StY1 - StY0, StZ1 - StZ0).Length();
        if (DoorPace > 0)
        {   // walked through: up to a walk in a few steps' time, across at a steady walk, and down again - so her
            // legs play one gait at its own speed instead of sweeping through every gait and back
            float v = Walk * DoorPace, ramp = MathF.Min(0.35f, dist / v), Tw = dist / v + ramp, t = MathF.Min(StT, Tw);
            float s0 = t < ramp ? 0.5f * v * t * t / ramp : t <= Tw - ramp ? v * (t - 0.5f * ramp) : dist - 0.5f * v * (Tw - t) * (Tw - t) / ramp;
            float e2 = Math.Clamp(s0 / MathF.Max(dist, 1e-4f), 0, 1);
            Pos.Z = Lerp(StZ0, StZ1, e2); Pos.X = Lerp(StX0, StX1, e2); Pos.Y = Lerp(StY0, StY1, e2);
            Speed = t < ramp ? v * t / ramp : t <= Tw - ramp ? v : v * (Tw - t) / ramp;
            if (StT >= Tw) { Lane = StLane; State = "ground"; Speed = 0; }
            return;
        }
        float T = DoorTime > 0 ? DoorTime : 1.25f;
        float k = Math.Clamp(StT / T, 0, 1), e = k * k * (3 - 2 * k);
        Pos.Z = Lerp(StZ0, StZ1, e); Pos.X = Lerp(StX0, StX1, e); Pos.Y = Lerp(StY0, StY1, e);
        // her legs go at the speed she is actually carried through at (the eased move's own speed)
        Speed = dist * 6f * k * (1 - k) / T;
        if (k >= 1) { Lane = StLane; State = "ground"; Speed = 0; }
    }

    void Climb(float dt)
    {
        StT += dt;
        float k = Math.Clamp(StT / StT2, 0, 1);
        Mode = "climb"; ClimbRate = StRate;
        float reach = Math.Clamp(k / 0.22f, 0, 1), lift = Math.Clamp((k - 0.18f) / 0.62f, 0, 1), over = Math.Clamp((k - 0.72f) / 0.28f, 0, 1);
        lift = lift * lift * (3 - 2 * lift);
        Pos.X = Lerp(StX0, StGrabX, reach); Pos.X = Lerp(Pos.X, StLandX, over); Pos.Y = Lerp(StY0, StTop, lift);
        PivotY = -ClimbRise(StT * StRate) * (1 - over);      // hold the captured hips still while she is lifted
        Speed = 0;
        if (k >= 1)
        {
            PivotY = 0; State = "ground"; Mode = "normal";
            if (StCrouch) { CrouchAmt = 1; ForcedCrouch = true; }
        }
    }

    void OnLadder(float dt)
    {
        var l = StLadder; float dir = (InUp ? 1 : 0) - (InDown ? 1 : 0);
        Mode = "climb"; ClimbRate = MathF.Abs(dir) * 1.6f;
        if (dir != 0) StT += dt * 1.6f;
        Pos.X = MoveToward(Pos.X, l.X, dt * 1.5f);
        Pos.Y = Math.Clamp(Pos.Y + dir * LadderSpeed * dt, l.Y0, l.Y1);
        PivotY = -ClimbRise(StT); Speed = 0;
        if (dir > 0 && Pos.Y >= l.Y1 - 0.01f)
        {   // step off onto whichever side has floor at the top
            foreach (float side in new[] { Facing, -Facing })
            {
                float gx = l.X + side * 0.42f;
                if (MathF.Abs(World.Ground(gx, l.Y1, Lane) - l.Y1) < 0.05f) { Pos.X = gx; Pos.Y = l.Y1; Facing = side; break; }
            }
            LeaveLadder();
        }
        else if (dir < 0 && Pos.Y <= l.Y0 + 0.01f) { Pos.Y = World.Ground(Pos.X, l.Y0 + 0.05f, Lane); LeaveLadder(); }
        else if (InJump) { InJump = false; LeaveLadder(); StartFall(0); }
    }

    void LeaveLadder() { PivotY = 0; State = "ground"; Mode = "normal"; }
    void StartFall(float v) { State = "air"; vy = 0; vx = v; fallFrom = Pos.Y; CancelShot(); Mode = "hang"; }

    void InAir(float dt)
    {
        vy -= Gravity * dt;
        float nx = Pos.X + vx * dt;
        if (World.Blocker(nx, Pos.Y, TrailWorld.CrouchH, Lane) == null) Pos.X = nx; else vx = 0;
        vx *= 0.995f;
        float ny = Pos.Y + vy * dt;
        float g = World.Ground(Pos.X, Pos.Y, Lane, TrailWorld.HalfW, 0.02f);
        if (ny <= g)
        {
            Pos.Y = g; State = "ground"; Mode = "normal";
            float h = fallFrom - g;
            Landed?.Invoke(h);
            Noise = 4 + h * 2;
            if (h > FatalFall) { Kill("fall"); return; }
            Speed = vx * 0.5f;
            if (h > HardLand) Fire("squat_down");
            return;
        }
        Pos.Y = ny;
        if (Pos.Y < World.KillY) Kill("fall");
        else if (World.InWater(Pos.X, Pos.Y, Lane)) Kill("water");
    }

    void Ground(float dt)
    {
        Hidden = CrouchAmt > 0.6f && World.HiddenAt(Pos.X, Pos.Y, Lane);
        // ---- one-shots own the body while they play ----
        if (Shot == "look_around" && (MathF.Abs(InX) > 0.1f || InCrouch || InJump || InUp)) { CancelShot(); idleTime = 0; }
        if (Shot != "")
        {
            ShotT += dt;
            float L = ShotLength(Shot);
            if (Shot is "run_stop" or "jump" or "run_leap")
            {
                float nx0 = ShotX0 + Facing * RootX(Shot, ShotT);
                if (World.Blocker(nx0, Pos.Y, Height, Lane) == null) { Speed = (nx0 - Pos.X) / MathF.Max(dt, 1e-4f); Pos.X = nx0; }
                else { Speed = 0; ShotX0 = Pos.X - Facing * RootX(Shot, ShotT); }
                var air = Air(Shot); float f = ShotT * 30f;
                bool airborne = air is { } a0 && f >= a0.Item1 && f < a0.Item2;
                if (!airborne)
                {
                    float g0 = World.Ground(Pos.X, Pos.Y, Lane, TrailWorld.HalfW, 0.45f);
                    if (float.IsNegativeInfinity(g0) || g0 < Pos.Y - 0.35f)
                    {
                        if (air == null || f >= air.Value.Item2) { StartFall(Speed); return; }
                    }
                    else Pos.Y = g0;
                }
            }
            else Speed = 0;
            float release = Shot != "run_stop" ? L - 0.25f : L - 0.35f;
            if (ShotT >= release)
            {
                if (Shot == "run_leap") Speed = Facing * Run * 0.9f;
                Shot = "";
            }
            return;
        }

        // ---- crawlspaces force a crouch ----
        float head = World.Ceiling(Pos.X, Pos.Y, Lane) - Pos.Y;
        ForcedCrouch = head < TrailWorld.StandH;
        bool wantCrouch = InCrouch || ForcedCrouch;
        if (wantCrouch && !wasCrouch && MathF.Abs(Speed) < 0.2f && !ForcedCrouch) { wasCrouch = true; CrouchAmt = 1; Fire("squat_down"); return; }
        wasCrouch = wantCrouch;
        CrouchAmt = MoveToward(CrouchAmt, wantCrouch ? 1 : 0, dt / 0.35f);
        Hidden = CrouchAmt > 0.6f && World.HiddenAt(Pos.X, Pos.Y, Lane);

        // ---- ladders ----
        if (InUp || InDown)
        {
            var l = World.LadderAt(Pos.X, Pos.Y, Lane);
            if (l != null && ((InUp && Pos.Y < l.Y1 - 0.05f) || (InDown && Pos.Y > l.Y0 + 0.05f))) { State = "ladder"; StLadder = l; StT = 0; Speed = 0; return; }
        }
        // ---- ledges ----
        if ((InJump || InUp) && CrouchAmt < 0.5f && MathF.Abs(Speed) < 1.2f)
        {
            var lg = World.LedgeAt(Pos.X, Pos.Y, Facing, Lane);
            if (lg != null)
            {
                InJump = false;
                float h = lg.Top - Pos.Y, T = 0.75f + 0.75f * h / 1.75f;
                State = "climb"; StT = 0; StT2 = T; StRate = 2.17f / T * 0.55f; StX0 = Pos.X; StGrabX = lg.Face - Facing * 0.14f;
                StLandX = lg.LandX; StY0 = Pos.Y; StTop = lg.Top; StCrouch = lg.Crouch;
                CancelShot(); Speed = 0;
                return;
            }
        }
        // ---- jump ----
        if (InJump && CrouchAmt < 0.3f && PushAmt < 0.1f && PullAmt < 0.1f) { InJump = false; Fire(MathF.Abs(Speed) > 1.5f ? "run_leap" : "jump"); return; }
        InJump = false;
        // ---- turning: brake, then pivot ----
        float wantDir = MathF.Sign(InX);
        bool pulling = false;
        if (InGrab && Grabbed == null) Grabbed = CrateAhead();
        if (Grabbed != null && InGrab && wantDir == -Facing) pulling = true;
        else if (wantDir != 0 && wantDir != Facing)
        {
            Speed = MoveToward(Speed, 0, Brake * dt);
            if (MathF.Abs(Speed) < 0.15f) Facing = wantDir;
        }
        // ---- crates: push into them, or hold E and back away to pull ----
        var crate = CrateAhead();
        Grabbed = crate != null && InGrab ? crate : pulling ? Grabbed : null;
        bool pushing = crate != null && wantDir == Facing && CrouchAmt < 0.2f && !InGrab;
        PushAmt = MoveToward(PushAmt, pushing ? 1 : 0, dt / 0.3f);
        PullAmt = MoveToward(PullAmt, pulling ? 1 : 0, dt / 0.3f);
        // ---- locomotion target ----
        float top = InRun ? Run : Walk;
        if (CrouchAmt > 0.5f) top = Sneak;
        if (pushing) top = Push;
        if (pulling) top = Pull;
        float target = 0;
        if (pulling) target = -Facing * Pull * MathF.Abs(InX);
        else if (wantDir == Facing) target = Facing * top * MathF.Abs(InX);
        float a = Accel0;
        if (CrouchAmt > 0.5f) a = CrouchAccel;
        if (pushing || pulling) a = PushAccel;
        if (MathF.Abs(target) < MathF.Abs(Speed) || MathF.Sign(target) != MathF.Sign(Speed)) a = Brake;
        if (target == 0 && MathF.Abs(Speed) > 2f && CrouchAmt < 0.2f) { Fire("run_stop"); return; }
        Speed = MoveToward(Speed, target, a * dt);
        float dx = Speed * dt, nx = Pos.X + dx;
        if (pushing && dx * Facing > 0) { if (MoveCrate(crate, dx)) Pos.X = nx; else Speed = 0; }
        else if (pulling && Grabbed != null)
        {
            if (World.Blocker(nx, Pos.Y, Height, Lane, TrailWorld.HalfW, Grabbed) == null && MoveCrate(Grabbed, dx)) Pos.X = nx; else Speed = 0;
        }
        else
        {
            var b = World.Blocker(nx, Pos.Y, Height, Lane);
            if (b == null) Pos.X = nx;
            else { Speed = 0; Pos.X = dx > 0 ? b.X0 - TrailWorld.HalfW - 0.001f : b.X1 + TrailWorld.HalfW + 0.001f; }
        }
        // ---- terrain under her ----
        float g = World.Ground(Pos.X, Pos.Y, Lane);
        if (float.IsNegativeInfinity(g) || g < Pos.Y - 0.36f) { StartFall(Speed); return; }
        Pos.Y = g;
        if (MathF.Abs(Speed) > 1.7f) Noise = 6; else if (MathF.Abs(Speed) > 0.6f && CrouchAmt < 0.5f) Noise = 1.6f;
        idleTime = MathF.Abs(Speed) < 0.05f && CrouchAmt < 0.1f ? idleTime + dt : 0;
        if (idleTime > 3.2f) { idleTime = -7; Fire("look_around"); }
    }

    Solid CrateAhead()
    {
        foreach (var s in World.Solids)
        {
            if (s.Kind != "crate" || s.Lane != Lane || !s.Active) continue;
            if (MathF.Abs(s.Y0 - Pos.Y) > 0.12f) continue;
            float face = Facing > 0 ? s.X0 : s.X1, gap = (face - Pos.X) * Facing;
            if (gap > TrailWorld.HalfW - 0.02f && gap < TrailWorld.HalfW + 0.12f) return s;
        }
        return null;
    }

    bool MoveCrate(Solid c, float dx)
    {
        float w = c.X1 - c.X0, cx = (c.X0 + c.X1) * 0.5f + dx;
        foreach (var s in World.Solids)
        {
            if (s == c || s.Lane != c.Lane || s.OneWay || !s.OverlapsX(cx - w * 0.5f, cx + w * 0.5f)) continue;
            if (s.Y1 > c.Y0 + 0.05f && s.Y0 < c.Y1 - 0.02f) return false;
        }
        c.X0 += dx; c.X1 += dx;
        return true;
    }

    static float LerpAngle(float a, float b, float k)
    {
        float d = (b - a) % MathF.Tau; d = (2 * d) % MathF.Tau - d;
        return a + d * k;
    }

    void Post(float dt, float prev)
    {
        Accel = Lerp(Accel, (Speed - prev) / MathF.Max(dt, 1e-4f), 1 - MathF.Exp(-dt * 10));
        float targetYaw = Facing > 0 ? 0 : MathF.PI;
        if (State == "ladder") targetYaw = MathF.PI * 0.5f;
        if (State == "door") targetYaw = StZ1 < StZ0 ? MathF.PI * 0.5f : -MathF.PI * 0.5f;
        if (PullAmt > 0.5f) targetYaw = Facing > 0 ? 0 : MathF.PI;
        Yaw = LerpAngle(Yaw, targetYaw, Math.Clamp(dt / TurnTime * 2.2f, 0, 1));
        float wantLean = Shot == "" && State == "ground" ? Math.Clamp(-Accel * Facing * 0.022f, -0.11f, 0.11f) : 0;
        Lean = Lerp(Lean, wantLean, 1 - MathF.Exp(-dt * 6));
        if (State != "door") Pos.Z = LaneZ(Lane);
        if (State == "ground" && Shot == "") Mode = "normal";
    }
}
