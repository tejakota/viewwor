using System.Numerics;

namespace Viewwor;

/// <summary>
/// Bodies as masses, the parts the engine was missing (see <see cref="Phys"/>):
///  - two men running into each other exchange momentum (an inelastic collision) instead of being slid apart;
///  - a man lying on the floor is solid to the legs and feet of the men standing: they are stopped by him and go
///    round, a foot is never put down in him, and running into him trips the runner;
///  - a falling man comes down beside the men already on the floor where he can, not through them;
///  - the solvers that move overlapping bodies apart do it at a limited speed, not in one jump.
/// </summary>
public partial class Game
{
    float stepDt = 1f / 60;
    public float StepDt => stepDt;
    readonly Dictionary<Fighter, Vector3> sepStart = new();
    /// <summary>A man on the floor as the legs of the others meet him: his outline in plan (the trunk, head and legs
    /// as one convex shape, each arm as its own) and how high he lies.</summary>
    sealed class FloorPoly { public Vector2[] P; public float Top; }
    readonly List<(Fighter f, FloorPoly[] polys)> floorBodies = new();

    static FloorPoly Hull(List<Vector2> pts, float top)
    {
        if (pts.Count < 3) return null;
        pts.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var h = new Vector2[pts.Count * 2]; int k = 0;
        for (int i = 0; i < pts.Count; i++) { while (k >= 2 && Cross(h[k - 2], h[k - 1], pts[i]) <= 0) k--; h[k++] = pts[i]; }
        for (int i = pts.Count - 2, t = k + 1; i >= 0; i--) { while (k >= t && Cross(h[k - 2], h[k - 1], pts[i]) <= 0) k--; h[k++] = pts[i]; }
        return new FloorPoly { P = h.AsSpan(0, k - 1).ToArray(), Top = top };      // counter-clockwise
    }

    /// <summary>Start of a simulation step: the bodies lying on the floor as they are now.</summary>
    void BeginBodies(float dt)
    {
        stepDt = dt;
        floorBodies.Clear();
        if (!Phys.On) return;
        foreach (var f in Fighters)
        {
            if (f.Removed || !f.HasBones || f.State is not (FState.Down or FState.KO)) continue;
            var groups = new[] { new List<Vector2>(), new List<Vector2>(), new List<Vector2>() }; var tops = new float[3];
            foreach (var q in BallsOf(f))
            {
                int g = q.Bone == Skin.LUp || q.Bone == Skin.LFore || q.Bone == Skin.LHand ? 1 : q.Bone == Skin.RUp || q.Bone == Skin.RFore || q.Bone == Skin.RHand ? 2 : 0;
                tops[g] = MathF.Max(tops[g], q.C.Y + q.R);
                for (int i = 0; i < 8; i++) groups[g].Add(new Vector2(q.C.X + q.R * MathF.Cos(i * MathF.PI / 4), q.C.Z + q.R * MathF.Sin(i * MathF.PI / 4)));
            }
            var polys = new List<FloorPoly>();
            for (int g = 0; g < 3; g++) if (Hull(groups[g], tops[g]) is { } h) polys.Add(h);
            floorBodies.Add((f, polys.ToArray()));
        }
    }

    void MarkPositions()
    {
        sepStart.Clear();
        if (!Phys.On) return;
        foreach (var f in Fighters) if (!f.Removed) sepStart[f] = f.Pos;
    }

    /// <summary>What the contact solvers moved a body by in this step, held to Phys.PushRate: the rest is taken up over
    /// the next steps (a body is pushed out of another, never jumped out).</summary>
    void LimitPushes()
    {
        if (!Phys.On) return;
        float max = Phys.PushRate * stepDt;
        foreach (var (f, p0) in sepStart)
        {
            if (f.Removed) continue;
            var d = U.Flat(f.Pos - p0); float l = d.Length();
            // most of what is asked within a twentieth of a second (a soft body gives), and never faster than PushRate
            float go = MathF.Min(MathF.Min(l, max), l * (1 - MathF.Exp(-stepDt / 0.025f)) + 0.12f * stepDt);
            if (l <= go) continue;
            var np = p0 + d * (go / l); np.Y = f.Pos.Y;
            if (f.HasBones) f.ShiftBones(np - f.Pos);
            f.Pos = np;
        }
    }

    // ---------------------------------------------------------------- running into each other
    /// <summary>A man does not run on through a standing body. Once he is against one, the part of the velocity he wants
    /// that points into it - beyond what that body is itself moving away at - is dropped: he is stopped by it, or
    /// slides round it. Without this a man who kept running at another kept his running speed on paper (his legs ran
    /// at 6 m/s while he advanced at half that) and shoved the other along, who stood "idle" with his feet shuffling
    /// under him at 4.8 m/s. The first meeting is still a collision (Collide): this is what comes after.</summary>
    public Vector3 BlockedByBodies(Fighter f, Vector3 want)
    {
        // (the player's own body only: the others come up to striking distance and stop there of themselves, and held
        // at every touch in a crowd their speed - and with it their stride - sawed up and down)
        if (!Phys.On || !Phys.SteadyPush || !f.IsPlayer || want.LengthSquared() < 1e-4f) return want;
        foreach (var o in Fighters)
        {
            if (o == f || o.Removed || !o.Alive || o.State is FState.Entering or FState.Grabbed or FState.Fall or FState.Down or FState.GetUp or FState.KO or FState.Falling) continue;
            var d = U.Flat(o.Pos - f.Pos); float l = d.Length();
            // within a hand's breadth of touching the approach is taken off gradually (stopped dead at one distance
            // he was let go again the moment the bodies were moved apart, and ran in once more)
            float k = 1 - U.Clamp01((l - f.Radius - o.Radius) / 0.10f);
            if (k <= 0 || l < 1e-4f) continue;
            var n = d / l;
            // (at a run. At a walk he leans on a man and moves him, as before.)
            if (Vector3.Dot(want, n) < 2f * f.Scale) continue;
            float into = Vector3.Dot(want, n) - MathF.Max(0, Vector3.Dot(o.Vel + o.Knock, n));
            if (into > 0) want -= n * into * k;
        }
        return want;
    }

    /// <summary>Two standing bodies meeting along n (from a to b): what they close at is shared out by their masses
    /// (no bounce - bodies are soft), so the total momentum stays what it was.</summary>
    void Collide(Fighter a, Fighter b, Vector3 n)
    {
        var va = a.Vel + a.Knock; var vb = b.Vel + b.Knock;
        float closing = Vector3.Dot(va - vb, n);
        if (closing < 0.35f) return;
        // a blow on its way closes in to striking distance: the fist or foot is what meets him, not the trunk
        if ((a.ContactDist > 0 && a.LockTarget == b) || (b.ContactDist > 0 && b.LockTarget == a)) return;
        float ma = a is MasterNpc ? 1e4f : a.Mass, mb = b is MasterNpc ? 1e4f : b.Mass;
        float p = closing * ma * mb / (ma + mb);            // N·s
        a.BodyImpulse(-n * p, b);
        b.BodyImpulse(n * p, a);
    }

    // ---------------------------------------------------------------- men on the floor
    /// <summary>How deep (m, in plan) a point with radius r is inside a body lying on the floor, and the way out of
    /// it (the deepest contact's). A point above him is not in him.</summary>
    float FloorDepth(Fighter self, Vector3 p, float r, out Vector3 outDir, Fighter only = null)
    {
        float worst = 0; outDir = Vector3.Zero;
        var q = new Vector2(p.X, p.Z);
        foreach (var (f, polys) in floorBodies)
        {
            if (f == self || (only != null && f != only) || U.FlatDist(f.Pos, p) > 2.6f) continue;
            foreach (var poly in polys)
            {
                if (p.Y - r > poly.Top) continue;
                var P = poly.P; int n = P.Length;
                float inside = float.MinValue; Vector2 inN = default; float best = float.MaxValue; Vector2 bestN = default; bool isIn = true;
                for (int i = 0; i < n; i++)
                {
                    var a = P[i]; var b = P[(i + 1) % n]; var e = b - a; float el = e.Length(); if (el < 1e-6f) continue;
                    var en = new Vector2(e.Y, -e.X) / el;           // outward (the outline runs counter-clockwise)
                    float d = Vector2.Dot(q - a, en);
                    if (d > 0) isIn = false;
                    if (d > inside) { inside = d; inN = en; }
                    float t = Math.Clamp(Vector2.Dot(q - a, e) / (el * el), 0, 1);
                    var c = a + e * t; float dist = (q - c).Length();
                    if (dist < best) { best = dist; bestN = dist > 1e-5f ? (q - c) / dist : en; }
                }
                float sd = isIn ? inside : best; var nn = isIn ? inN : bestN;
                float pen = r - sd;
                if (pen > worst) { worst = pen; outDir = new Vector3(nn.X, 0, nn.Y); }
            }
        }
        return worst;
    }

    public float FloorBodyDepth(Fighter self, Vector3 p) => Phys.On ? FloorDepth(self, p, 0.05f * self.Scale, out _) : 0;

    /// <summary>...nor on another man's foot: beside it, on the side it is nearest to.</summary>
    Vector3 OffOtherFeet(Fighter self, Vector3 p)
    {
        if (!Phys.OffFeet) return p;
        for (int pass = 0; pass < 2; pass++)
            foreach (var o in Fighters)
            {
                if (o == self || o.Removed || !o.HasBones || Low(o) || U.FlatDist(o.Pos, p) > 0.9f * o.Scale) continue;
                foreach (int fb in new[] { Skin.LFoot, Skin.RFoot })
                {
                    var a = Vector3.Transform(new Vector3(0, -0.09f, -0.03f), o.Bones[fb]); if (a.Y - o.Pos.Y > 0.08f) continue;
                    var b = Vector3.Transform(new Vector3(0, -0.09f, 0.17f), o.Bones[fb]);
                    var ab = U.Flat(b - a); float t = Math.Clamp(Vector3.Dot(U.Flat(p - a), ab) / MathF.Max(1e-6f, ab.LengthSquared()), 0, 1);
                    var d = U.Flat(p - a) - ab * t; float l = d.Length(), r = 0.115f * (self.Scale + o.Scale) * 0.5f;
                    if (l >= r) continue;
                    if (l < 1e-3f) { d = U.Flat(self.Pos - o.Pos); l = d.Length(); if (l < 1e-3f) continue; }
                    p += d / l * MathF.Min(r - (l < r ? l : 0), 0.12f);
                }
            }
        return p;
    }

    /// <summary>A place to put a foot down: p, or if that is in a man lying on the floor, the nearest spot short of
    /// him on the way back to where this man stands (his own side of the body - never the far side).</summary>
    public Vector3 OffFloorBodies(Fighter self, Vector3 p)
    {
        if (!Phys.On) return p;
        p = OffOtherFeet(self, p);
        if (floorBodies.Count == 0) return p;
        float r = 0.06f * self.Scale;
        if (FloorDepth(self, p, r, out _) <= 0.002f) return p;
        var back = U.Flat(self.Pos - p); float bl = back.Length();
        if (bl < 0.02f) return p;
        back /= bl;
        // (a short correction only: a foot that would have to be moved further is left to the stride - yanking it half
        // a metre back as it came down made the legs of a man walking against a body snap about)
        for (float t = 0.03f; t <= MathF.Min(bl, 0.16f * self.Scale); t += 0.03f)
        {
            var q = p + back * t;
            if (FloorDepth(self, q, r, out _) <= 0.002f) return q;
        }
        return p;
    }

    /// <summary>Would a man standing at p (his trunk, radius r) be in a crate, a rack or a wall?</summary>
    bool InSolid(Vector3 p, float r)
    {
        var c = new Vector3(p.X, 0.9f, p.Z);
        foreach (var bx in SolidBoxes)
        {
            if (c.X < bx.min.X - r || c.X > bx.max.X + r || c.Z < bx.min.Z - r || c.Z > bx.max.Z + r || bx.max.Y < 0.5f) continue;
            if (BoxPen(bx, c, r, out _) > 0.03f) return true;
        }
        return false;
    }

    static readonly int[] lowLeg = { Skin.LShin, Skin.LFoot, Skin.RShin, Skin.RFoot };
    /// <summary>A standing man against a man on the floor: the place he stands on - his hips' width of floor - may not
    /// be in him, nor his shins and feet (they are moved out the way he himself stands from the body, never on
    /// through it). Returns how far he has to move (in plan) and which way.</summary>
    float StandingInFloorBody(Fighter u, Fighter d, out Vector3 dir)
    {
        dir = Vector3.Zero;
        // (a stomp has to get there: the striking leg is the limb solver's business)
        if (u.State == FState.Attack && u.Atk != null && u.Atk.OnlyDowned) return 0;
        if (u.Over == d) return 0;                 // (stepping over him: his feet are where the step has put them)
        var p = u.Pos; p.Y = 0;
        float root = FloorDepth(u, p, 0.27f * u.Scale, out dir, d);
        if (root > 0.005f) return root;
        // his side of the body: the way out from where he stands
        if (FloorDepth(u, p, 1.6f, out var side, d) <= 0) return 0;
        var b = u.Bones; float need = 0;
        void Pt(Vector3 q, float r)
        {
            if (FloorDepth(u, q, r, out _, d) <= 0.01f) return;
            for (float t = 0.02f; t <= 0.5f; t += 0.02f)
                if (FloorDepth(u, q + side * t, r, out _, d) <= 0.01f) { need = MathF.Max(need, t); return; }
            need = MathF.Max(need, 0.5f);
        }
        for (int s = 0; s < 2; s++)
        {
            var knee = b[lowLeg[s * 2]].Translation; var ankle = b[lowLeg[s * 2 + 1]].Translation;
            for (int i = 2; i <= 4; i++) Pt(Vector3.Lerp(knee, ankle, i / 4f), 0.05f * u.Scale);
            for (int i = 0; i <= 2; i++) Pt(Vector3.Transform(new Vector3(0, -0.04f, 0.075f * i), b[lowLeg[s * 2 + 1]]), 0.045f * u.Scale);
        }
        dir = side;
        return need;
    }

    /// <summary>A man lying across the way of someone walking: if a stride takes him over it, with room to land, he
    /// steps over (Fighter.BeginStepOver).</summary>
    static readonly bool OverTrace = Environment.GetEnvironmentVariable("LB_OVERTRACE") == "1";
    /// <summary>How high the body lies along a strip of floor (his own balls, not the whole outline's top).</summary>
    float TopOn(FloorPoly[] polys, Vector3 a, Vector3 b, float half, Fighter d)
    {
        float top = 0; var ab = U.Flat(b - a); float l2 = MathF.Max(1e-6f, ab.LengthSquared());
        foreach (var q in BallsOf(d))
        {
            var w = U.Flat(q.C - a); float t = Math.Clamp(Vector3.Dot(w, ab) / l2, 0, 1);
            if ((w - ab * t).Length() < half + q.R) top = MathF.Max(top, q.C.Y + q.R - d.Pos.Y);
        }
        return top;
    }
    /// <summary>How high the highest body on the floor is under a foot going from a to b (0: nothing in its way).</summary>
    public float FloorTopBetween(Fighter self, Vector3 a, Vector3 b)
    {
        if (!Phys.On || floorBodies.Count == 0) return 0;
        float top = 0;
        foreach (var (d, polys) in floorBodies)
            if (d != self && U.FlatDist(d.Pos, a) < 2.4f) top = MathF.Max(top, TopOn(polys, a, b, 0.05f * self.Scale, d));
        return top;
    }

    public Vector3 TryStepOver(Fighter f, Vector3 want)
    {
        if (!Phys.StepOver || floorBodies.Count == 0 || f.State != FState.Move || f is MasterNpc || f.Pos.Y > 0.01f) return want;
        float v = want.Length(); if (v < 0.5f) return want;
        var dir = want / v; float k = f.Scale, now = U.Flat(f.Vel).Length();
        if (Vector3.Dot(dir, f.Fwd) < 0.3f || f.Knock.LengthSquared() > 0.25f) return want;
        float look = 0.5f * k + MathF.Max(0, now * now - 4f) / 14f;
        var side = new Vector3(dir.Z, 0, -dir.X); var p0 = f.Pos; p0.Y = 0;
        foreach (var (d, polys) in floorBodies)
        {
            if (d == f || d.State is not (FState.Down or FState.KO) || U.FlatDist(d.Pos, f.Pos) > look + 2.2f || d.Knock.LengthSquared() > 0.04f) continue;
            // how far off he begins and ends along a line this much to the side, and whether a stride takes one over there
            (float near, float far, bool can) Line(float off)
            {
                float near = float.MaxValue, far = float.MinValue; var q = p0 + side * off;
                for (int c = -1; c <= 1; c++)
                    for (float t = 0; t <= look + 1.5f * k; t += 0.04f)
                        if (FloorDepth(f, q + dir * t + side * (0.13f * c * k), 0.02f, out _, d) > 0) { near = MathF.Min(near, t); far = MathF.Max(far, t); }
                if (near > 90 || near < 0.12f * k || far - near > 0.52f * k) return (near, far, false);
                // (a knee drawn up, a man lying on another: not here)
                if (TopOn(polys, q + dir * near, q + dir * far, 0.22f * k, d) > 0.40f * k) return (near, far, false);
                var land = q + dir * (far + 0.35f * k);
                if (InSolid(land, 0.26f * k) || InSolid(q + dir * ((near + far) * 0.5f), 0.22f * k)) return (near, far, false);
                for (int c = -1; c <= 1; c++) for (float t = 0.10f; t <= 0.62f; t += 0.08f) if (FloorDepth(f, q + dir * (far + t * k) + side * (0.13f * c * k), 0.03f, out _) > 0) return (near, far, false);
                foreach (var o in Fighters) if (o != f && o != d && !o.Removed && !Low(o) && U.FlatDist(o.Pos, land) < 0.55f * k) return (near, far, false);
                return (near, far, true);
            }
            var (near, far, can) = Line(0);
            if (near > look + 0.9f * k) continue;
            if (can)
            {
                if (near > look) continue;
                float top = TopOn(polys, p0 + dir * near, p0 + dir * far, 0.22f * k, d);
                f.BeginStepOver(d, dir, near, far, top, MathF.Max(v, now));
                return want;
            }
            float way = f.RoundWay(side, Vector3.Dot(side, f.Vel) < 0 ? -1 : 1);
            // too wide here (across his spread arms): he bears toward the nearest place where he can be stepped over
            for (float o = 0.12f; o <= 0.85f * k; o += 0.12f)
                for (int sg = -1; sg <= 1; sg += 2)
                {
                    float off = o * sg * way;
                    var (n2, _, c2) = Line(off);
                    if (!c2) continue;
                    if (OverTrace) Console.WriteLine($"OVER? t={FightTime:0.000} {f.Name} near={near:0.00} far={far:0.00}: bears {off:0.00}");
                    // (short of him he goes sideways only as far as it takes, and not on into him)
                    float ahead = MathF.Max(0, near - 0.36f * k);
                    f.RoundTaken(side * MathF.Sign(off));
                    var w = dir * ahead + side * (off + MathF.Sign(off) * 0.08f);
                    return w.LengthSquared() > 1e-4f ? Vector3.Normalize(w) * v : want;
                }
        }
        return want;
    }

    /// <summary>A man does not keep walking into a body at his feet: the part of the velocity he wants that points
    /// into a man on the floor right in front of him is dropped (the player slides along the body, the others turn
    /// along it and go round). Without this he was pushed back off the body, walked into it again and was stopped
    /// again, five times a second - his speed, and with it his stride, sawing between 0.2 and 1.6 m/s.</summary>
    public Vector3 SteerOffFloorBodies(Fighter f, Vector3 want)
    {
        if (!Phys.On || floorBodies.Count == 0 || want.LengthSquared() < 1e-4f) return want;
        if (f.State == FState.Attack && f.Atk != null && f.Atk.OnlyDowned) return want;
        var p = f.Pos; p.Y = 0;
        if (FloorDepth(f, p, (0.27f + 0.07f) * f.Scale, out var n) <= 0) return want;
        float asked = want.Length();
        float into = -Vector3.Dot(want, n);
        if (into <= 0) return want;
        want += n * into;
        if (!f.IsPlayer && f.State is FState.Move or FState.Idle)
        {
            var t = new Vector3(-n.Z, 0, n.X);
            var goal = f.LockTarget != null ? U.Flat(f.LockTarget.Pos - f.Pos) : Hero != null ? U.Flat(Hero.Pos - f.Pos) : t;
            float side = Vector3.Dot(t, goal);
            if (MathF.Abs(side) < 0.15f) side = Vector3.Dot(t, f.Vel) != 0 ? Vector3.Dot(t, f.Vel) : (f.Id & 1) == 0 ? 1 : -1;
            side = f.RoundWay(t, side);
            want += t * MathF.Sign(side) * into * 0.9f;
            if (want.Length() > asked) want *= asked / want.Length();
        }
        return want;
    }

    /// <summary>Walking or running into a man on the floor: he is stopped by him as by a low wall. The player slides
    /// along him; the others turn along him and walk round; at a run the feet are caught - a stumble.</summary>
    void HitFloorBody(Fighter u, Fighter d, Vector3 n)
    {
        var v = u.Vel + u.Knock;
        float into = -Vector3.Dot(v, n);
        if (into <= 0) return;
        float inVel = -Vector3.Dot(u.Vel, n);
        float v0sq = u.Vel.LengthSquared();
        if (inVel > 0)
        {
            u.Vel += n * inVel;
            if (!u.IsPlayer && u.State is FState.Move or FState.Idle)
            {   // round him, on the side his own goal is
                var t = new Vector3(-n.Z, 0, n.X);
                var goal = u.LockTarget != null ? U.Flat(u.LockTarget.Pos - u.Pos) : Hero != null ? U.Flat(Hero.Pos - u.Pos) : t;
                float side = Vector3.Dot(t, goal);
                if (MathF.Abs(side) < 0.15f) side = Vector3.Dot(t, u.Vel) != 0 ? Vector3.Dot(t, u.Vel) : (u.Id & 1) == 0 ? 1 : -1;
                side = u.RoundWay(t, side);
                u.Vel += t * MathF.Sign(side) * inVel * 0.9f;
                // (turned along him, not sped up: in the corner between two of his limbs it added up to 9 m/s)
                float now = u.Vel.Length(), had = MathF.Sqrt(v0sq); if (now > had) u.Vel *= had / now;
            }
        }
        float inKnock = -Vector3.Dot(u.Knock, n);
        if (inKnock > 0) u.Knock += n * inKnock;
        // the body on the floor takes what his mass and the floor's hold on him let through (a few cm/s)
        d.Knock -= n * into * u.Mass / (u.Mass + d.Mass) * 0.15f;
        if (into > 2.6f * u.Scale && u.State is FState.Move or FState.Idle or FState.Stagger && u is not MasterNpc)
        {   // feet caught at a run: the trunk carries on over them
            EngineLog.Struck(u);
            u.Knock += -n * into * 0.35f;
            u.Balance -= 14f * into;
            if (u.Balance <= 0 && !u.IsPlayer) { u.StartFall(-n, into * 0.6f); return; }
            if (u.Balance <= 0) u.Balance = u.BalanceMax * 0.3f;
            u.StunTime = 0.35f; u.SetState(FState.Stagger);
        }
    }

    /// <summary>Which way a man losing his balance comes down: the way he was sent, turned by the least that lands
    /// him beside the men already on the floor rather than through them.</summary>
    public Vector3 ClearFallDir(Fighter f, Vector3 dir)
    {
        if (!Phys.On || floorBodies.Count == 0) return dir;
        float len = 1.75f * f.Scale, half = 0.28f * f.Scale;
        int Cost(Vector3 d)
        {
            int c = 0;
            for (int i = 0; i <= 10; i++) if (FloorDepth(f, f.Pos + d * (len * i / 10f - 0.15f), half, out _) > 0) c++;
            return c;
        }
        int best = Cost(dir); if (best == 0) return dir;
        var bestDir = dir;
        foreach (float deg in new[] { 20f, -20f, 40f, -40f, 60f, -60f })
        {
            var d = Vector3.Transform(dir, Matrix4x4.CreateRotationY(deg * MathF.PI / 180));
            int c = Cost(d);
            if (c < best) { best = c; bestDir = d; if (c == 0) break; }
        }
        return bestDir;
    }
}
