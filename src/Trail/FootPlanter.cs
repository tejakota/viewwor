using System.Numerics;

namespace Viewwor.Trail;

/// <summary>
/// Keeps the girl's standing foot where it stands - the rule the engine's fighters are held to: a foot that is down
/// stays on the spot it came down on until it is lifted.
///
/// Her walk, jog and run are motion capture played at the speed she moves, but a blend of captures, a change of
/// speed, a push or a turn never matches the ground exactly, and the foot that carries her drifted under her.
/// After the animation, each step: a foot whose sole is level with the lower one is pinned to where it was drawn -
/// the heel, then the ball as the foot rolls; the thigh and shin are turned (two-bone solve, the knee bending the way
/// the animation bends it, forward when the capture holds the leg straight) so the ankle stays there while the body
/// moves on; a leg that would have to stretch brings the hips down to it by exactly as much, at most 3 cm; a foot in
/// the air is led no faster than a leg swings (the captures jump it where they loop); let go, a foot eases back to
/// the animation over a tenth of a second. Only what is drawn changes.
/// </summary>
public sealed class FootPlanter
{
    static float Env(string n, float d) => float.TryParse(Environment.GetEnvironmentVariable(n), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : d;
    static readonly float Swing = Env("TRAIL_SWING", 1.1f), MaxPull = Env("TRAIL_PULL", 0.30f), Ease = Env("TRAIL_EASE", 0.04f);
    const float Down = 0.010f, Up = 0.022f, Level = 0.002f, MaxDrop = 0.03f, DropRate = 0.12f, Stretch = 0.9995f, FootMax = 3.5f;
    sealed class Leg
    {
        public int Up, Mid, Foot, Toe; public float HFoot, HToe;
        public bool Pinned, Heel = true, IsHeel = true, LastHeel = true, HasLast, HasDrawn;
        public Vector3 Pin, Off, Last, Ankle, Contact, Target, Drawn; public float EaseT, V;
    }
    readonly Leg[] legs = new Leg[2]; readonly TrailGirl girl; readonly KitModel m; readonly int hips; readonly Matrix4x4[] w;
    public float Drop;

    public FootPlanter(KitModel model, TrailGirl g)
    {
        m = model; girl = g; w = new Matrix4x4[m.NodeParent.Length];
        var rest = new PoseBuf(m.NodeParent.Length); rest.Rest(m); ModelAnim.World(m, rest, Matrix4x4.Identity, w);
        hips = ModelAnim.Node(m, "Hips");
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "Left" : "Right";
            var L = legs[i] = new Leg { Up = ModelAnim.Node(m, side + "UpLeg"), Mid = ModelAnim.Node(m, side + "Leg"), Foot = ModelAnim.Node(m, side + "Foot"), Toe = ModelAnim.Node(m, side + "ToeBase") };
            if (L.Up < 0 || L.Mid < 0 || L.Foot < 0 || L.Toe < 0 || hips < 0) { legs[0] = null; return; }
            L.HFoot = w[L.Foot].Translation.Y; L.HToe = w[L.Toe].Translation.Y;
        }
    }

    bool MayPlant => girl.State == "door" || (girl.State == "ground" && girl.Shot is not ("jump" or "run_leap"));

    static Matrix4x4 Rot(Matrix4x4 a)
    {   // the turning part of a frame (rows made unit length: a node's scale is not a turn)
        var x = Vector3.Normalize(new Vector3(a.M11, a.M12, a.M13)); var y = Vector3.Normalize(new Vector3(a.M21, a.M22, a.M23)); var z = Vector3.Normalize(new Vector3(a.M31, a.M32, a.M33));
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
    }
    static Quaternion Arc(Vector3 a, Vector3 b)
    {
        a = Vector3.Normalize(a); b = Vector3.Normalize(b);
        float d = Math.Clamp(Vector3.Dot(a, b), -1, 1); var ax = Vector3.Cross(a, b);
        if (ax.LengthSquared() < 1e-12f) return Quaternion.Identity;
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(ax), MathF.Acos(d));
    }
    static float MoveToward(float a, float b, float d) => MathF.Abs(b - a) <= d ? b : a + MathF.Sign(b - a) * d;

    /// <summary>Changes the pose the animation made (a.Out) so that the standing foot stays put.</summary>
    public void Apply(GirlAnim a, float dt)
    {
        if (legs[0] == null || dt <= 0) return;
        ModelAnim.World(m, a.Out, a.Root(), w);
        bool ok = MayPlant; var up = Vector3.UnitY;
        // 1. where the animation has each foot, and which is down: the floor is where the lower sole is
        Span<float> hs = stackalloc float[2];
        for (int i = 0; i < 2; i++)
        {
            var L = legs[i];
            L.Ankle = w[L.Foot].Translation; var toe = w[L.Toe].Translation;
            float ha = L.Ankle.Y - L.HFoot, hb = toe.Y - L.HToe;
            L.IsHeel = ha < hb; L.Contact = L.IsHeel ? L.Ankle : toe; hs[i] = MathF.Min(ha, hb);
        }
        float floorY = MathF.Min(hs[0], hs[1]);
        // 2. pin or let go
        float need = 0;
        for (int i = 0; i < 2; i++)
        {
            var L = legs[i]; float h = hs[i] - floorY; var contact = L.Contact; var ankle = L.Ankle;
            // how fast the animation itself carries the part that is down over the ground
            float v = L.V;
            if (L.HasLast && L.IsHeel == L.LastHeel) v = new Vector2(contact.X - L.Last.X, contact.Z - L.Last.Z).Length() / dt;
            L.V = v; L.Last = contact; L.HasLast = true; L.LastHeel = L.IsHeel;
            L.Target = ankle;
            if (L.Pinned)
            {
                if (L.IsHeel != L.Heel) { L.Pin = contact + L.Off; L.Heel = L.IsHeel; }       // the pin goes over to the ball (or back)
                var off = new Vector3(L.Pin.X - contact.X, 0, L.Pin.Z - contact.Z);
                // (the foot that is still the lower one is still carrying her, whatever the animation does with it)
                if (!ok || h > Up || (v > Swing * 1.6f && h > Level) || off.Length() > MaxPull) { L.Pinned = false; L.EaseT = 1; }
                else { L.Off = off; L.Target = ankle + off; }
            }
            else if (ok && (h <= Level || (h < Down && v < Swing)) && L.EaseT <= 0) { L.Pinned = true; L.Pin = contact; L.Heel = L.IsHeel; L.Off = Vector3.Zero; }
            if (!L.Pinned && L.EaseT > 0)
            {
                L.EaseT = MathF.Max(0, L.EaseT - dt / Ease);
                float e = L.EaseT * L.EaseT * (3 - 2 * L.EaseT);
                L.Target = ankle + L.Off * e;
            }
            // a foot in the air moves no faster than a leg swings
            if (ok && !L.Pinned && L.HasDrawn)
            {
                var step = L.Target - L.Drawn; float most = (FootMax + MathF.Abs(girl.Speed)) * dt;
                if (step.Length() > most) L.Target = L.Drawn + step * (most / step.Length());
            }
            L.Drawn = L.Target; L.HasDrawn = ok;
            // what the leg is short of reaching it by: how far the hip has to come straight down
            var H = w[L.Up].Translation;
            float reach = ((w[L.Mid].Translation - H).Length() + (w[L.Foot].Translation - w[L.Mid].Translation).Length()) * Stretch;
            if (L.Pinned || L.EaseT > 0)
            {
                var d = L.Target - H;
                if (d.Length() > reach)
                {
                    float wu = Vector3.Dot(d, up), disc = wu * wu - (d.LengthSquared() - reach * reach);
                    need = MathF.Max(need, disc < 0 ? MaxDrop : -wu - MathF.Sqrt(disc));
                }
            }
        }
        // 3. the hips come down to a standing leg that would have to stretch
        float want = need > 0 ? Math.Clamp(need + 0.0005f, 0, MaxDrop) : 0;
        Drop = want > Drop ? want : MoveToward(Drop, want, DropRate * dt);
        var down = -up * Drop;
        if (Drop > 1e-5f)
        {
            int hp = m.NodeParent[hips];
            var local = down; if (hp >= 0 && Matrix4x4.Invert(w[hp], out var inv)) local = Vector3.TransformNormal(down, inv);
            a.Out.T[hips] += local;
        }
        // 4. the legs
        var forward = Vector3.TransformNormal(Vector3.UnitX, Matrix4x4.CreateRotationY(girl.Yaw));      // the way she faces (her toes point along +X in the file)
        for (int i = 0; i < 2; i++)
        {
            var L = legs[i];
            bool moved = (L.Target - L.Ankle).LengthSquared() > 1e-10f;
            if (!moved && Drop <= 1e-5f) continue;
            Vector3 H = w[L.Up].Translation + down, K = w[L.Mid].Translation + down, A = w[L.Foot].Translation + down;
            var T = moved ? L.Target : L.Ankle;
            float l1 = (K - H).Length(), l2 = (A - K).Length(), d = (T - H).Length(), reach = (l1 + l2) * Stretch;
            if (d > reach)
            {   // the leg cannot get there even so: as far as it goes, and let go
                T = H + (T - H) * (reach / d); d = reach;
                if (L.Pinned) { L.Pinned = false; L.Off = T - L.Ankle; L.Off.Y = 0; L.EaseT = 1; }
            }
            if (d < 1e-4f) continue;
            var dir = (T - H) / d;
            float al = (l1 * l1 - l2 * l2 + d * d) / (2 * d), hgt = MathF.Sqrt(MathF.Max(0, l1 * l1 - al * al));
            // the knee bends the way the animation bends it; a leg the capture holds straight bends forward
            var bend = (K - H) - dir * Vector3.Dot(K - H, dir); var fwd = forward - dir * Vector3.Dot(forward, dir);
            if (bend.Length() < 0.012f || Vector3.Dot(bend, fwd) < 0) bend = fwd;
            if (bend.Length() < 1e-5f) continue;
            bend = Vector3.Normalize(bend);
            var K2 = H + dir * al + bend * hgt;
            var r1 = Arc(K - H, K2 - H); var shin = Vector3.Transform(A - K, r1); var r2 = Arc(shin, T - K2);
            var m1 = Matrix4x4.CreateFromQuaternion(r1); var m2 = Matrix4x4.CreateFromQuaternion(r2);
            var rUp = Rot(w[L.Up]) * m1; var rMid = Rot(w[L.Mid]) * m1 * m2; var rFoot = Rot(w[L.Foot]);
            Matrix4x4.Invert(Rot(w[m.NodeParent[L.Up]]), out var ip); Matrix4x4.Invert(rUp, out var iu); Matrix4x4.Invert(rMid, out var im);
            a.Out.R[L.Up] = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rUp * ip));
            a.Out.R[L.Mid] = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rMid * iu));
            a.Out.R[L.Foot] = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rFoot * im));
        }
    }
}

/// <summary>
/// Measures the girl's feet while a chapter is played (--audit, with --solve or --verify): of the steps in which a
/// foot is on the floor, how many it slides in (moving along the floor faster than 0.3 m/s), and how far it slides
/// a second - by what she is doing. The foot that carries her is the lower one; the other counts too when its sole
/// (the lower of heel and ball) is level with it, within 3 mm. Read from the skeleton as it is drawn.
/// </summary>
public sealed class FootAudit
{
    const float Slide = 0.3f, OnFloor = 0.003f;
    readonly KitModel m; readonly TrailGirl girl; readonly GirlAnim anim; readonly int[] foot = new int[2], toe = new int[2]; readonly float[] hFoot = new float[2], hToe = new float[2];
    readonly Vector3[] last = new Vector3[2]; readonly bool[] has = new bool[2], lastHeel = { true, true };
    readonly Dictionary<string, (int on, int slid, float metres, float secs)> stats = new(); float worst, t; string worstAt = "";

    public FootAudit(KitModel model, TrailGirl g, GirlAnim a)
    {
        m = model; girl = g; anim = a;
        var w = new Matrix4x4[m.NodeParent.Length]; var rest = new PoseBuf(w.Length); rest.Rest(m); ModelAnim.World(m, rest, Matrix4x4.Identity, w);
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "Left" : "Right";
            foot[i] = ModelAnim.Node(m, side + "Foot"); toe[i] = ModelAnim.Node(m, side + "ToeBase");
            if (foot[i] >= 0) hFoot[i] = w[foot[i]].Translation.Y; if (toe[i] >= 0) hToe[i] = w[toe[i]].Translation.Y;
        }
    }

    string Doing()
    {
        if (girl.State != "ground") return girl.State;
        if (girl.Shot != "") return girl.Shot;
        if (girl.PushAmt > 0.5f) return "push";
        if (girl.PullAmt > 0.5f) return "pull";
        float v = MathF.Abs(girl.Speed);
        string gait = v < 0.05f ? "stand" : v < (girl.Walk + girl.Jog) * 0.5f ? "walk" : v < (girl.Jog + girl.Run) * 0.5f ? "jog" : "run";
        if (girl.CrouchAmt > 0.5f) gait = v < 0.05f ? "crouch" : "sneak";
        return gait;
    }

    public void Measure(float dt)
    {
        if (foot[0] < 0 || toe[0] < 0 || foot[1] < 0 || toe[1] < 0 || dt <= 0) return;
        t += dt; string key = Doing();
        if (!(girl.State is "ground" or "door") || girl.Shot is "jump" or "run_leap") { has[0] = has[1] = false; return; }      // off the floor: ladders, ledges, the air
        stats.TryGetValue(key, out var s); s.secs += dt;
        Span<float> hs = stackalloc float[2]; Span<bool> heel = stackalloc bool[2]; var pts = new Vector3[2];
        for (int f = 0; f < 2; f++)
        {
            var a = anim.World[foot[f]].Translation; var b = anim.World[toe[f]].Translation;
            float ha = a.Y - hFoot[f], hb = b.Y - hToe[f];
            pts[f] = ha < hb ? a : b; hs[f] = MathF.Min(ha, hb); heel[f] = ha < hb;
        }
        float lowest = MathF.Min(hs[0], hs[1]);
        for (int f = 0; f < 2; f++)
        {
            bool on = hs[f] <= lowest + OnFloor;
            if (on && has[f] && heel[f] == lastHeel[f])
            {
                float d = new Vector2(pts[f].X - last[f].X, pts[f].Z - last[f].Z).Length();
                s.on++;
                if (d / dt > Slide) { s.slid++; s.metres += d; if (d / dt > worst) { worst = d / dt; worstAt = $"{key} at {t:0.0} s"; } }
            }
            last[f] = pts[f]; has[f] = on; lastHeel[f] = heel[f];
        }
        stats[key] = s;
    }

    public string Report(int chapter)
    {
        int on = 0, sl = 0; float mt = 0, secs = 0; var lines = new List<string>();
        foreach (var k in stats.Keys.OrderBy(x => x, StringComparer.Ordinal))
        {
            var s = stats[k]; on += s.on; sl += s.slid; mt += s.metres; secs += s.secs;
            if (s.on > 0) lines.Add($"AUDIT   {k,-12} {s.secs,6:0.0} s  sliding {100f * s.slid / s.on,5:0.0}% of foot-on-floor frames, {100f * s.metres / MathF.Max(s.secs, 0.001f),5:0.0} cm slid per second");
        }
        return $"AUDIT ch{chapter} feet: {100f * sl / MathF.Max(on, 1):0.0}% of foot-on-floor frames sliding, {100f * mt / MathF.Max(secs, 0.001f):0.0} cm slid per second, fastest {worst:0.0} m/s ({worstAt}) [frames={on} slid={sl} metres={mt:0.000} secs={secs:0.0}]\n" + string.Join("\n", lines);
    }
}
