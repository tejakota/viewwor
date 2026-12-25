using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>
/// Physics bench: the same short scenes every time, filmed from the side, so the engine can be judged by eye and by
/// the numbers of <see cref="EngineLog"/>.
///   LB_ENGINELOG=1 Viewwor --autotest 1 90 out/ --physlab [--record out/physlab.mp4]
/// Scenes: each of Arjun's blows on a standing man; a jab started from too far away; walking and running across and
/// along a man lying on the floor; running into a standing man; a man kicked backwards over a body on the floor.
/// </summary>
public class PhysLab
{
    enum Kind { Strike, Cross, Along, RunInto, FallOnto }
    static readonly (string label, Kind kind, AttackDef atk, float dist, float secs, bool run)[] Seq =
    {
        ("Jab", Kind.Strike, AttackDef.Jab, 1.0f, 2.4f, false),
        ("Cross", Kind.Strike, AttackDef.Cross, 1.0f, 2.4f, false),
        ("Hook", Kind.Strike, AttackDef.Hook, 0.95f, 2.4f, false),
        ("Uppercut", Kind.Strike, AttackDef.Uppercut, 0.9f, 2.6f, false),
        ("Push kick", Kind.Strike, AttackDef.FrontKick, 1.35f, 3.0f, false),
        ("Roundhouse", Kind.Strike, AttackDef.SpinKick, 1.4f, 3.0f, false),
        ("Side kick", Kind.Strike, AttackDef.SideKick, 1.4f, 3.0f, false),
        ("Jump kick", Kind.Strike, AttackDef.JumpKick, 2.6f, 3.4f, false),
        ("Jab from 2.2 m", Kind.Strike, AttackDef.Jab, 2.2f, 2.4f, false),
        ("Walk across a man on the floor", Kind.Cross, null, 0, 6.2f, false),
        ("Run across a man on the floor", Kind.Cross, null, 0, 4.6f, true),
        ("Walk along a man on the floor", Kind.Along, null, 0, 7.0f, false),
        ("Run into a standing man", Kind.RunInto, null, 0, 4.4f, true),
        ("Kicked back over a man on the floor", Kind.FallOnto, AttackDef.FrontKick, 1.35f, 5.4f, false),
    };
    const float Settle = 1.9f;      // a man put on the floor needs this long to fall and lie still
    public int Index = -1;
    float phaseT; bool done, placed; Enemy cur, body; Vector3 dir, focus;
    readonly List<string> log;
    Vector3 v0Hero; float m0; bool met; float metT;
    Vector3 bodyMid; bool crossed; float minMid = 9;
    public string Label => Index >= 0 && Index < Seq.Length ? Seq[Index].label : "";
    public bool Finished => Index >= Seq.Length;
    public PhysLab(List<string> log) { this.log = log; }

    static readonly Vector3 Origin = new(0, 0, 1.5f);

    public void Update(Game g, float dt)
    {
        var hero = g.Hero;
        g.IntroT = MathF.Max(g.IntroT, 3f); g.TimeLeft = 170;
        if (Finished) return;
        phaseT += dt;
        if (Index < 0 || phaseT > Seq[Index].secs)
        {
            if (Index >= 0 && Seq[Index].kind is Kind.Cross or Kind.Along && body != null && body.HasBones && placed)
            {   // did he go over the man on the floor? (where his path meets the body: its middle, taken as he set off)
                float past = Vector3.Dot(hero.Pos - bodyMid, dir);
                log.Add($"ENGINE {Seq[Index].label}: he ended {past:0.00} m {(past > 0 ? "past" : "short of")} the middle of the body, {MathF.Abs(Vector3.Dot(hero.Pos - bodyMid, new Vector3(-dir.Z, 0, dir.X))):0.00} m to the side of his line; least distance of his feet line to it {minMid:0.00} m - {(hero.SteppedOver > steppedWas ? "he stepped over him" : crossed ? "HE WENT THROUGH HIM" : "he went round him")}");
            }
            crossed = false; minMid = 9;
            Index++; phaseT = 0; done = placed = met = false; body = null;
            if (Finished) { EngineLog.Scope = ""; return; }
            var s = Seq[Index];
            EngineLog.Scope = s.label;
            hero.HP = hero.MaxHP; hero.Balance = hero.BalanceMax; hero.Stamina = 100; hero.Knock = Vector3.Zero; hero.Vel = hero.MoveVel = Vector3.Zero;
            if (hero.State != FState.Idle) hero.SetState(FState.Idle);
            hero.Pos = Origin; hero.Facing = MathF.PI / 2; dir = Vector3.UnitX; EngineLog.Placed(hero); steppedWas = hero.SteppedOver;
            switch (s.kind)
            {
                case Kind.Strike:
                    cur = g.LabEnemy(EKind.Thug, null, hero.Pos + dir * s.dist, hero.Facing + MathF.PI);
                    break;
                case Kind.Cross: case Kind.Along:
                    // a man knocked out, falling along +Z (across the walker's path) or along +X (along it)
                    body = g.LabEnemy(EKind.Thug, null, Origin + new Vector3(2.6f, 0, s.kind == Kind.Cross ? -0.9f : 0), 0);
                    body.HP = 0; body.StartFall(s.kind == Kind.Cross ? Vector3.UnitZ : Vector3.UnitX, 1.2f);
                    cur = null;
                    break;
                case Kind.RunInto:
                    cur = g.LabEnemy(EKind.Thug, null, Origin + dir * 5.5f, hero.Facing + MathF.PI);
                    break;
                case Kind.FallOnto:
                    body = g.LabEnemy(EKind.Thug, null, Origin + new Vector3(s.dist + 1.2f, 0, -0.9f), 0);
                    body.HP = 0; body.StartFall(Vector3.UnitZ, 1.2f);
                    cur = g.LabEnemy(EKind.Runner, null, hero.Pos + dir * s.dist, hero.Facing + MathF.PI, keep: true);
                    cur.Balance = 1;      // he goes down with this kick
                    break;
            }
        }
        var sc = Seq[Index];
        focus = hero.Pos + dir * 1.0f;
        switch (sc.kind)
        {
            case Kind.Strike:
                if (!done) hero.Facing = U.YawTo(hero.Pos, cur.Pos);
                if (!done && phaseT > 0.6f && hero.State is FState.Idle or FState.Move) { hero.LockTarget = cur; hero.StartAttack(sc.atk); done = true; }
                focus = (hero.Pos + cur.Pos) * 0.5f;
                break;
            case Kind.Cross: case Kind.Along:
                if (phaseT < Settle) { hero.Pos = Origin; hero.Facing = MathF.PI / 2; hero.Vel = Vector3.Zero; EngineLog.Placed(hero); }
                else if (!placed && body.HasBones)
                {   // start two metres short of the middle of the body as it lies, the path straight over his belly
                    var mid = U.Flat((body.Bones[Skin.Pelvis].Translation + body.Bones[Skin.Chest].Translation) * 0.5f);
                    hero.Pos = mid - dir * (sc.kind == Kind.Along ? 2.6f : 2.2f); placed = true; EngineLog.Placed(hero); bodyMid = mid;
                }
                if (body.HasBones) focus = U.Flat(body.Bones[Skin.Pelvis].Translation);
                if (placed)
                {   // over him = within a foot's width of the middle of his trunk (or anywhere along it, walking lengthwise)
                    var rel = hero.Pos - bodyMid; float along = Vector3.Dot(rel, dir), across = MathF.Abs(Vector3.Dot(rel, new Vector3(-dir.Z, 0, dir.X)));
                    float dist = sc.kind == Kind.Cross ? MathF.Sqrt(along * along + MathF.Max(0, across - 0.5f) * MathF.Max(0, across - 0.5f)) : MathF.Sqrt(MathF.Max(0, MathF.Abs(along) - 0.6f) * MathF.Max(0, MathF.Abs(along) - 0.6f) + across * across);
                    minMid = MathF.Min(minMid, dist);
                    if (dist < 0.08f) crossed = true;
                }
                break;
            case Kind.RunInto:
                focus = cur.Pos - dir * 0.6f;
                if (!met && U.FlatDist(hero.Pos, cur.Pos) < hero.Radius + cur.Radius + 0.12f)
                {
                    met = true; metT = phaseT; v0Hero = hero.Vel + hero.Knock; m0 = hero.Mass * Vector3.Dot(v0Hero, dir) + cur.Mass * Vector3.Dot(cur.Vel + cur.Knock, dir);
                }
                if (met && metT >= 0 && phaseT - metT > 0.05f)
                {
                    float vh = Vector3.Dot(hero.Vel + hero.Knock, dir), vt = Vector3.Dot(cur.Vel + cur.Knock, dir);
                    log.Add($"ENGINE collision (run into a standing man): Arjun {hero.Mass:0} kg at {Vector3.Dot(v0Hero, dir):0.0} m/s meets {cur.Mass:0} kg at rest; 0.05 s later Arjun {vh:0.0} m/s, he {vt:0.0} m/s (state {cur.State}); momentum before {m0:0} kg.m/s, after {hero.Mass * vh + cur.Mass * vt:0} - an inelastic collision would leave both at {m0 / (hero.Mass + cur.Mass):0.0} m/s");
                    metT = -1;
                }
                break;
            case Kind.FallOnto:
                if (phaseT < Settle) { hero.Pos = Origin; hero.Facing = MathF.PI / 2; EngineLog.Placed(hero); }
                if (!done && phaseT > Settle && hero.State is FState.Idle or FState.Move) { hero.LockTarget = cur; hero.StartAttack(sc.atk); done = true; }
                if (cur.State is FState.Idle) cur.Balance = 1;      // he goes down with this kick
                focus = cur.Pos;
                break;
        }
        // side-on camera, a little above, so feet and floor are in view
        g.LabCam = new Camera3D(focus + new Vector3(0, 1.45f, -4.4f), focus + new Vector3(0, 0.75f, 0), Vector3.UnitY, 40, CameraProjection.Perspective);
    }

    int steppedWas;

    /// <summary>The walker's stick: along +X in the world, whatever the game camera is doing.</summary>
    public InputFrame Input(Game g)
    {
        var f = new InputFrame();
        if (Finished) return f;
        var sc = Seq[Index];
        bool go = sc.kind is Kind.Cross or Kind.Along ? placed : sc.kind == Kind.RunInto && phaseT > 0.5f;
        if (!go) return f;
        var camF = U.Dir(g.Cam.Yaw); var camR = U.Right(g.Cam.Yaw);
        f.Move = new Vector2(Vector3.Dot(dir, camR), Vector3.Dot(dir, camF));
        if (sc.run) f.Sprint = sc.kind == Kind.RunInto; else f.Walk = true;
        return f;
    }
}
