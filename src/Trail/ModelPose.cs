using System.Numerics;

namespace Viewwor.Trail;

/// <summary>A pose of a model file's own node tree: each node's translation, rotation and scale.</summary>
public sealed class PoseBuf
{
    public readonly Vector3[] T, S; public readonly Quaternion[] R;
    public PoseBuf(int n) { T = new Vector3[n]; S = new Vector3[n]; R = new Quaternion[n]; }
    public void Rest(KitModel m) { Array.Copy(m.NodeT, T, T.Length); Array.Copy(m.NodeS, S, S.Length); Array.Copy(m.NodeR, R, R.Length); }
    public void CopyFrom(PoseBuf o) { Array.Copy(o.T, T, T.Length); Array.Copy(o.S, S, S.Length); Array.Copy(o.R, R, R.Length); }
    /// <summary>This pose moved k of the way to another.</summary>
    public void Blend(PoseBuf o, float k)
    {
        if (k <= 0) return;
        if (k >= 1) { CopyFrom(o); return; }
        for (int i = 0; i < T.Length; i++) { T[i] += (o.T[i] - T[i]) * k; S[i] += (o.S[i] - S[i]) * k; R[i] = Quaternion.Slerp(R[i], o.R[i], k); }
    }
}

/// <summary>Playing a model file's own animations (KitModel.Anims): sampling, and the frames to draw it with.</summary>
public static class ModelAnim
{
    /// <summary>The animation at time t over the rest pose.</summary>
    public static void Sample(KitModel m, string anim, float t, bool loop, PoseBuf o)
    {
        o.Rest(m);
        if (!m.Anims.TryGetValue(anim, out var a) || a.Length <= 0) return;
        t = loop ? t - MathF.Floor(t / a.Length) * a.Length : Math.Clamp(t, 0, a.Length);
        foreach (var c in a.Chans)
        {
            var ts = c.Times; int n = ts.Length, i;
            if (t <= ts[0]) i = 0; else if (t >= ts[n - 1]) i = n - 1;
            else { int lo = 0, hi = n - 1; while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (ts[mid] <= t) lo = mid; else hi = mid; } i = lo; }
            int j = Math.Min(i + 1, n - 1);
            float k = c.Step || j == i || ts[j] <= ts[i] ? 0 : Math.Clamp((t - ts[i]) / (ts[j] - ts[i]), 0, 1);
            var v = c.Vals;
            if (c.Path == 1)
            {
                var qa = new Quaternion(v[i * 4], v[i * 4 + 1], v[i * 4 + 2], v[i * 4 + 3]);
                o.R[c.Node] = k == 0 ? qa : Quaternion.Slerp(qa, new Quaternion(v[j * 4], v[j * 4 + 1], v[j * 4 + 2], v[j * 4 + 3]), k);
            }
            else
            {
                var va = new Vector3(v[i * 3], v[i * 3 + 1], v[i * 3 + 2]);
                if (k != 0) va += (new Vector3(v[j * 3], v[j * 3 + 1], v[j * 3 + 2]) - va) * k;
                if (c.Path == 0) o.T[c.Node] = va; else o.S[c.Node] = va;
            }
        }
    }

    static readonly Dictionary<KitModel, int[]> orders = new();
    static int[] Order(KitModel m)
    {
        if (orders.TryGetValue(m, out var o)) return o;
        int n = m.NodeParent.Length; var list = new List<int>(n); var done = new bool[n];
        void Add(int i) { if (done[i]) return; if (m.NodeParent[i] >= 0) Add(m.NodeParent[i]); done[i] = true; list.Add(i); }
        for (int i = 0; i < n; i++) Add(i);
        return orders[m] = list.ToArray();
    }

    /// <summary>Every node's frame in the world for a pose (root: where the model stands, its turn and size).</summary>
    public static void World(KitModel m, PoseBuf p, Matrix4x4 root, Matrix4x4[] world)
    {
        foreach (int i in Order(m))
        {
            var local = Matrix4x4.CreateScale(p.S[i]) * Matrix4x4.CreateFromQuaternion(p.R[i]) * Matrix4x4.CreateTranslation(p.T[i]);
            world[i] = local * (m.NodeParent[i] >= 0 ? world[m.NodeParent[i]] : root);
        }
    }

    public static void Skin(KitModel m, Matrix4x4[] world, Matrix4x4[] skin)
    {
        for (int j = 0; j < m.JointNode.Length && j < skin.Length; j++) skin[j] = m.Ibm[j] * world[m.JointNode[j]];
    }

    public static int Node(KitModel m, string name) => Array.IndexOf(m.NodeName, name);
}

/// <summary>One model on screen with a single animation at a time, cross-faded (the guards and the townspeople).</summary>
public sealed class ModelActor
{
    public readonly KitModel Model; readonly PoseBuf cur, prev, tmp; public readonly Matrix4x4[] World, SkinM;
    string anim = "", was = ""; float t, tWas, fade = 1;
    public ModelActor(KitModel m)
    {
        Model = m; int n = m.NodeParent.Length; cur = new PoseBuf(n); prev = new PoseBuf(n); tmp = new PoseBuf(n);
        World = new Matrix4x4[n]; SkinM = new Matrix4x4[Math.Max(1, m.JointNode.Length)];
    }
    public void Update(string name, float scale, float dt, Matrix4x4 root, bool loop = true)
    {
        if (!Model.Anims.ContainsKey(name)) name = "idle";
        if (name != anim) { was = anim; tWas = t; anim = name; t = 0; fade = was == "" ? 1 : 0; }
        t += dt * scale; fade = MathF.Min(1, fade + dt / 0.25f);
        ModelAnim.Sample(Model, anim, t, loop && anim != "catch", cur);
        if (fade < 1) { ModelAnim.Sample(Model, was, tWas, true, prev); prev.Blend(cur, fade); ModelAnim.World(Model, prev, root, World); }
        else ModelAnim.World(Model, cur, root, World);
        ModelAnim.Skin(Model, World, SkinM);
    }
    public Vector3 NodePos(string name) { int i = ModelAnim.Node(Model, name); return i >= 0 ? World[i].Translation : World[0].Translation; }
}

/// <summary>The girl's animation: what her controller is doing, turned into a pose - walk, jog and run blended by her
/// speed, crouch and sneak, pushing and pulling at the speed she moves, the one-off moves over the top (a skid stop,
/// jumps, picking up, squatting, looking round), and the whole-body modes (climbing, hanging in a fall, caught).</summary>
public sealed class GirlAnim
{
    public readonly KitModel Model; readonly TrailGirl g; readonly Dictionary<string, bool> loops = new();
    readonly PoseBuf a, b, c, modeWas; public readonly PoseBuf Out; public readonly Matrix4x4[] World, SkinM;
    float tLoco, tCrouch, tPush, tPull, tClimb, tMode;
    static readonly string[] Shots = { "run_stop", "jump", "run_leap", "pickup", "squat_down", "look_around" };
    readonly float[] shotT = new float[6], shotW = new float[6]; readonly bool[] shotOn = new bool[6], shotOut = new bool[6];
    string mode = "normal"; float modeFade = 1, locoRate = 1, crouchRate = 1;

    public GirlAnim(KitModel m, TrailGirl girl)
    {
        Model = m; g = girl; int n = m.NodeParent.Length;
        a = new PoseBuf(n); b = new PoseBuf(n); c = new PoseBuf(n); modeWas = new PoseBuf(n); Out = new PoseBuf(n);
        World = new Matrix4x4[n]; SkinM = new Matrix4x4[Math.Max(1, m.JointNode.Length)];
        foreach (var k in m.Anims.Keys) loops[k] = girl.Meta.O(k).B("loop");
        loops["climb"] = true;
        girl.Fired += s => { int i = Array.IndexOf(Shots, s); if (i >= 0) { shotOn[i] = true; shotOut[i] = false; shotT[i] = 0; } };
        girl.Cancelled += s => { int i = Array.IndexOf(Shots, s); if (i >= 0 && shotOn[i]) shotOut[i] = true; };
        Out.Rest(m);
    }

    bool Loop(string n) => loops.TryGetValue(n, out bool l) && l;
    float Len(string n) => Model.Anims.TryGetValue(n, out var an) ? an.Length : 1;

    /// <summary>A blend along one axis between animations placed at speeds (all run on together, as recorded).</summary>
    float Space(PoseBuf o, float t, float x, params (string name, float at)[] pts)
    {
        int i = 0; while (i < pts.Length - 2 && x > pts[i + 1].at) i++;
        float k = pts[i + 1].at > pts[i].at ? Math.Clamp((x - pts[i].at) / (pts[i + 1].at - pts[i].at), 0, 1) : 0;
        float rate = Rate(pts[i].name) + (Rate(pts[i + 1].name) - Rate(pts[i].name)) * k;
        ModelAnim.Sample(Model, pts[i].name, t, true, o);
        if (k > 0) { ModelAnim.Sample(Model, pts[i + 1].name, t, true, c); o.Blend(c, k); }
        return rate;
    }

    static readonly float RateK = float.TryParse(Environment.GetEnvironmentVariable("TRAIL_RATE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float rk) ? rk : 1;
    readonly Dictionary<string, float> rates = new();
    /// <summary>How much faster than recorded a capture is played so that its standing foot keeps up with the ground
    /// at the speed she moves (the capture's own measured shortfall: planted_foot_speed in the animation data).</summary>
    float Rate(string clip)
    {
        if (rates.TryGetValue(clip, out float r)) return r;
        var mt = g.Meta.O(clip); float sp = MathF.Abs(mt.F("speed")), pfs = mt.F("planted_foot_speed");
        return rates[clip] = sp > 0.05f ? sp / MathF.Max(0.3f * sp, sp - RateK * pfs) : 1;
    }

    public void Update(float dt)
    {
        float sp = MathF.Abs(g.Speed);
        tLoco += dt * locoRate; tCrouch += dt * crouchRate;
        locoRate = Space(a, tLoco, Math.Clamp(sp, 0, g.Run), ("idle", 0), ("walk", g.Walk), ("jog", g.Jog), ("run", g.Run));
        if (g.CrouchAmt > 0) { crouchRate = Space(b, tCrouch, Math.Clamp(sp, 0, g.Sneak), ("crouch_idle", 0), ("sneak", g.Sneak)); a.Blend(b, g.CrouchAmt); }
        tPush += dt * (g.PushAmt > 0 ? Math.Clamp(sp / MathF.Max(g.Push, 0.01f), 0, 1.3f) : 1);
        tPull += dt * (g.PullAmt > 0 ? Math.Clamp(sp / MathF.Max(g.Pull, 0.01f), 0, 1.3f) : 1);
        if (g.PushAmt > 0) { ModelAnim.Sample(Model, "push", tPush, true, b); a.Blend(b, g.PushAmt); }
        if (g.PullAmt > 0) { ModelAnim.Sample(Model, "pull", tPull, true, b); a.Blend(b, g.PullAmt); }
        for (int i = 0; i < Shots.Length; i++)
        {
            if (!shotOn[i] && shotW[i] <= 0) continue;
            string s = Shots[i]; float L = Len(s), fin = s is "jump" or "run_leap" ? 0.12f : 0.22f, fout = 0.3f;
            if (shotOn[i])
            {
                shotT[i] += dt;
                if (shotT[i] >= L - fout) shotOut[i] = true;
                if (shotOut[i]) { shotW[i] -= dt / fout; if (shotW[i] <= 0) { shotW[i] = 0; shotOn[i] = false; } }
                else shotW[i] = MathF.Min(1, shotW[i] + dt / fin);
            }
            if (shotW[i] > 0) { ModelAnim.Sample(Model, s, shotT[i], false, b); a.Blend(b, shotW[i]); }
        }
        // whole-body modes, cross-faded over 0.18 s
        if (g.Mode != mode) { modeWas.CopyFrom(Out); mode = g.Mode; modeFade = 0; tMode = 0; }
        tMode += dt; tClimb += dt * g.ClimbRate;
        switch (mode)
        {
            case "climb": ModelAnim.Sample(Model, "climb", tClimb, true, a); break;
            case "hang": ModelAnim.Sample(Model, "hang", tMode, Loop("hang"), a); break;
            case "scared": ModelAnim.Sample(Model, "scared", tMode, Loop("scared"), a); break;
        }
        if (modeFade < 1) { modeFade = MathF.Min(1, modeFade + dt / 0.18f); Out.CopyFrom(modeWas); Out.Blend(a, modeFade); }
        else Out.CopyFrom(a);
    }

    public Matrix4x4 Root(float scale = 1) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationZ(g.Lean * (g.Facing > 0 ? 1 : -1)) * Matrix4x4.CreateRotationY(g.Yaw)
        * Matrix4x4.CreateTranslation(g.Pos + new Vector3(0, g.PivotY, 0));

    public void Solve() { ModelAnim.World(Model, Out, Root(), World); ModelAnim.Skin(Model, World, SkinM); }
}
