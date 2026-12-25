using System.Numerics;

namespace Viewwor;

// Stepping over a man on the floor. A body lying across the way is not a wall: a walker lifts one foot over it, sets
// it down on the far side, and brings the other after it, his hips coming down as far as the long step needs; a
// runner checks his speed and takes it in one long stride. Where the body lies along the way (too long to stride),
// or there is no room to land, he goes round it as before (SteerOffFloorBodies).
public abstract partial class Fighter
{
    /// <summary>The man being stepped over (null: none).</summary>
    public Fighter Over;
    /// <summary>How many times he has stepped over a man on the floor.</summary>
    public int SteppedOver;
    Vector3 overDir; float overNear, overFar, overTop, overT, overV, overW; int overLead = -1;
    Vector3 roundDir; float roundT = -9;
    /// <summary>Which way round a man on the floor: along t (positive) or against it. Once he has set off one way he
    /// keeps to it while he is at it - chosen anew at each step he went left, right, left, on the spot.</summary>
    public float RoundWay(Vector3 t, float want)
    {
        float s = want < 0 ? -1 : 1;
        if (Time - roundT < 0.6f && roundDir != Vector3.Zero) { float d = Vector3.Dot(roundDir, t); if (MathF.Abs(d) > 0.05f) s = d < 0 ? -1 : 1; }
        RoundTaken(t * s);
        return s;
    }
    public void RoundTaken(Vector3 dir) { roundDir = dir; roundT = Time; }
    float Along(Vector3 p) => p.X * overDir.X + p.Z * overDir.Z;
    static readonly bool Trace = Environment.GetEnvironmentVariable("LB_OVERTRACE") == "1";
    bool OverActive => Over != null && State is FState.Move or FState.Idle && Over != null;
    bool OverClose => OverActive && Along(Pos) > overNear - 0.80f * Scale;
    static float OverArc(float u) { float x = 2 * u - 1; x *= x; return 1 - x * x; }

    public void BeginStepOver(Fighter d, Vector3 dir, float near, float far, float top, float speed)
    {
        Over = d; overDir = dir; overNear = Along(Pos) + near; overFar = Along(Pos) + far; overTop = top; overT = 0; overLead = -1;
        overV = Math.Clamp(speed, 0.9f, 2.0f) * MathF.Sqrt(Scale);
    }

    /// <summary>The velocity he wants while stepping over: on across, no further than his feet allow.</summary>
    Vector3 OverVelocity(Vector3 want, float dt)
    {
        if (Over == null) return want;
        if (State is FState.Fall or FState.Down or FState.KO or FState.GetUp or FState.Grabbed or FState.Falling) { Over = null; return want; }
        float s = Along(Pos);
        var off = U.Flat(Over.Pos - Pos);
        if (Over.State is not (FState.Down or FState.KO) || Over.Removed || s < overNear - 1.6f * Scale || off.Length() > 2.6f * Scale || overT > 3.5f) { Over = null; return want; }
        if (!OverActive) return want;
        if (Trace) Console.WriteLine($"OVER t={Game.I.FightTime:0.000} s={s:0.00} near={overNear:0.00} far={overFar:0.00} top={overTop:0.00} v={Vel.Length():0.0} lead={overLead} L={plants[0].Mode} {Along(plants[0].BallW):0.00} R={plants[1].Mode} {Along(plants[1].BallW):0.00} soleL={SoleHeight(0)*100:0} soleR={SoleHeight(1)*100:0}");
        overT += dt;
        float v = overV;
        bool l = FootOver(0), r = FootOver(1);
        if (l && r) { if (s > overFar + 0.22f * Scale) { Over = null; SteppedOver++; } return overDir * MathF.Max(v, Vector3.Dot(want, overDir)); }
        // the hips stay over the feet: not past the standing foot by more than a stride's half
        bool going = plants[0].IsOver || plants[1].IsOver;
        float stand = plants[0].Mode == FootMode.Planted ? Along(plants[0].BallW) : plants[1].Mode == FootMode.Planted ? Along(plants[1].BallW) : s;
        float limit = l || r ? overFar + 0.26f * Scale : going ? MathF.Min(overNear + 0.34f * Scale, stand + 0.52f * Scale) : overNear - 0.18f * Scale;
        if (Vel.LengthSquared() > v * v && s < overNear - 0.42f * Scale) v = MathF.Min(Vel.Length(), v + MathF.Max(0, overNear - 0.42f * Scale - s) * 3.5f);
        v = MathF.Min(v, MathF.Max(0, (limit - s) / 0.18f));
        return overDir * v;
    }
    float overBlendT = -9;
    /// <summary>0..1: how much of him is stepping over (eased over 0.15 s).</summary>
    public float OverBlend(float time)
    {
        float dt = Math.Clamp(time - overBlendT, 0, 0.1f); overBlendT = time;
        bool on = OverClose;
        return overW = Math.Clamp(overW + (on ? dt : -dt) / 0.15f, 0, 1);
    }
    bool FootOver(int s) => plants[s].Mode == FootMode.Planted && Along(plants[s].HasBall ? plants[s].BallW : plants[s].Anchor) > overFar;

    /// <summary>The footwork of the step over (called for each foot in place of the usual rules): true if it has
    /// taken this foot's step in hand.</summary>
    bool StepOverFoot(int s, Plant pl, Plant other, Quaternion qF, Vector3 homeW, float fkYaw, Vector3 ballNow)
    {
        if (!OverClose || pl.Mode == FootMode.Swing) return false;
        float at = Along(Pos), lo = 0, hi = 0;
        for (int i = 0; i < 3; i++)
        {   // how far the foot reaches before and behind its ball along the way he goes
            float d = Vector3.Dot(U.Flat(Vector3.Transform(Vector3.Transform(SolePts[i] - SolePts[1], qF), Matrix4x4.CreateRotationY(Facing))), overDir) * Scale;
            lo = MathF.Min(lo, d); hi = MathF.Max(hi, d);
        }
        bool me = FootOver(s), he = FootOver(1 - s);
        if (me) return pl.Mode == FootMode.Planted;
        if (pl.Mode == FootMode.Free && SoleHeight(s) < 0.012f * Scale) { pl.Anchor = ballNow; }
        bool up = pl.Mode == FootMode.Free;
        var side = new Vector3(overDir.Z, 0, -overDir.X);
        float lat = Math.Clamp(Vector3.Dot(U.Flat(homeW - Pos), side), -0.22f * Scale, 0.22f * Scale);
        Vector3 Spot(float along) { var p = Pos + overDir * (along - at) + side * lat; p.Y = Pos.Y; return p; }
        void Go(float along, float T, bool over)
        {
            pl.Mode = FootMode.Swing; pl.S0 = ballNow; pl.Up0 = MathF.Max(0, (ballNow.Y - Pos.Y) / Scale); pl.S0.Y = Pos.Y; pl.Pivot = 1; pl.Y0 = pl.HasSole ? drawnYaw[s] : fkYaw; pl.U = 0;
            pl.T = T; pl.Land = Spot(along); pl.HasLand = true; pl.IsOver = over; pl.W = 1;
            pl.Arc = over ? overTop + 0.07f * Scale : 0.05f * Scale; lastStepT = Time; lastStepFoot = s; Steps++;
        }
        float quick = overV > 1.5f ? 0.30f : 0.42f;
        float oth = Along(other.HasBall ? other.BallW : other.Anchor), mine = Along(ballNow), edge = overNear - 0.04f * Scale - hi;
        bool othStands = other.Mode == FootMode.Planted;
        if (he) { if (at > (overNear + overFar) * 0.5f - 0.06f * Scale || pl.MustStep || up) Go(overFar + 0.30f * Scale - lo, quick, true); }
        else if (othStands && oth > edge - 0.30f * Scale)
        {   // the other foot stands close before him: this one goes over
            if (at > overNear - 0.42f * Scale && (up || mine <= oth + 0.10f * Scale)) { overLead = s; Go(overFar + 0.04f * Scale - lo, quick, true); }
        }
        else if (mine < edge - 0.30f * Scale && (up || othStands && mine <= oth + 0.02f)) Go(edge - 0.06f * Scale, up ? 0.20f : 0.26f, false);   // a step up to him first
        pl.MustStep = false;
        return pl.Mode != FootMode.Free;
    }
}
