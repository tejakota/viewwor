using System.Numerics;

namespace Viewwor;

// A man knocked out goes limp. From the moment his balance is gone his body is seventeen points of mass - hips,
// waist, shoulders, neck, head, elbows, wrists, knees, ankles, toes - held together by his bones and the range of his
// joints and otherwise left to gravity, to the speed he had, and to the blow: how he folds, what he lands on and how
// his limbs come to lie follows from that and is never the same twice. The points meet the floor (with friction),
// crates and walls, and the men already lying there. A man who is only knocked down, and will get up, still falls the
// way a conscious man does (StepFall) and gets up from there.
public abstract partial class Fighter
{
    static readonly bool RagTrace = Environment.GetEnvironmentVariable("LB_RAGTRACE") == "1";
    public const int RagN = 17;
    const int HL = 0, HR = 1, WM = 2, SL = 3, SR = 4, NK = 5, HD = 6, EL = 7, WL = 8, ER = 9, WR = 10, KL = 11, AL = 12, KR = 13, AR = 14, TL = 15, TR = 16;
    static readonly float[] ragR = { 0.115f, 0.115f, 0.12f, 0.115f, 0.115f, 0.10f, 0.125f, 0.042f, 0.036f, 0.042f, 0.036f, 0.058f, 0.048f, 0.058f, 0.048f, 0.032f, 0.032f };
    // kg of a 68 kg man carried by each point (Winter's segment masses, each segment shared between its ends)
    static readonly float[] ragM = { 8.5f, 8.5f, 13f, 6f, 6f, 3f, 5.2f, 2f, 1.3f, 2f, 1.3f, 5f, 2.2f, 5f, 2.2f, 0.5f, 0.5f };
    // points along his bones that meet other bodies too (between two of the seventeen, how far along, how thick)
    static readonly (int a, int b, float t, float r)[] ragMid = {
        (HL, KL, 0.35f, 0.075f), (HL, KL, 0.7f, 0.065f), (HR, KR, 0.35f, 0.075f), (HR, KR, 0.7f, 0.065f), (KL, AL, 0.5f, 0.055f), (KR, AR, 0.5f, 0.055f),
        (AL, TL, 0.6f, 0.055f), (AR, TR, 0.6f, 0.055f), (SL, EL, 0.45f, 0.062f), (SL, EL, 0.75f, 0.058f), (SR, ER, 0.45f, 0.062f), (SR, ER, 0.75f, 0.058f), (EL, WL, 0.33f, 0.052f), (EL, WL, 0.67f, 0.048f), (ER, WR, 0.33f, 0.052f), (ER, WR, 0.67f, 0.048f), (EL, WL, 1.3f, 0.05f), (ER, WR, 1.3f, 0.05f),
        (WM, NK, 0.5f, 0.12f), (HL, SL, 0.6f, 0.10f), (HR, SR, 0.6f, 0.10f) };
    static Vector3[] ragRest; static float[,] ragLen;      // the body's own proportions (metres, scale 1)
    static readonly (int a, int b)[] ragBones = {
        (HL, HR), (HL, WM), (HR, WM), (WM, SL), (WM, SR), (SL, SR), (NK, SL), (NK, SR), (NK, WM), (NK, HD),
        (SL, EL), (EL, WL), (SR, ER), (ER, WR), (HL, KL), (KL, AL), (HR, KR), (KR, AR), (AL, TL), (AR, TR) };
    // ranges of joints, as least and greatest distances between points two bones apart (of the distance at rest)
    static readonly (int a, int b, float lo, float hi)[] ragRange = {
        (HL, SL, 0.84f, 1.05f), (HR, SR, 0.84f, 1.05f), (HL, SR, 0.86f, 1.05f), (HR, SL, 0.86f, 1.05f),   // the spine: bend and twist
        (HD, WM, 0.86f, 1.02f), (HD, SL, 0.72f, 1.25f), (HD, SR, 0.72f, 1.25f) };                         // the neck
    readonly Vector3[] ragP = new Vector3[RagN], ragV = new Vector3[RagN], ragWas = new Vector3[RagN], ragQ = new Vector3[RagN];
    Vector3 ragHipWas, ragHipV;
    float ragDeep, ragWasT = -9, ragStill, ragAge, ragTop; Vector3 ragPos, ragVel; bool ragLanded, ragAsleep;
    readonly Vector3[] ragX = new Vector3[4];
    /// <summary>His body is limp (knocked out) and moved by its own weight.</summary>
    public bool Limp;
    /// <summary>Test: the most any bone was stretched (of its length), over the run.</summary>
    public static float RagWorstStretch; public static int RagCount;

    static void RagPoints(Matrix4x4[] b, Vector3[] o)
    {
        o[HL] = b[Skin.LThigh].Translation; o[HR] = b[Skin.RThigh].Translation; o[WM] = b[Skin.Abd].Translation;
        o[SL] = b[Skin.LUp].Translation; o[SR] = b[Skin.RUp].Translation; o[NK] = b[Skin.Neck].Translation;
        o[HD] = Vector3.Transform(new Vector3(0, 0.14f, 0.03f), b[Skin.Head]);
        o[EL] = b[Skin.LFore].Translation; o[WL] = b[Skin.LHand].Translation; o[ER] = b[Skin.RFore].Translation; o[WR] = b[Skin.RHand].Translation;
        o[KL] = b[Skin.LShin].Translation; o[AL] = b[Skin.LFoot].Translation; o[KR] = b[Skin.RShin].Translation; o[AR] = b[Skin.RFoot].Translation;
        o[TL] = Vector3.Transform(SolePts[2], b[Skin.LFoot]); o[TR] = Vector3.Transform(SolePts[2], b[Skin.RFoot]);
    }

    /// <summary>Where his joints were drawn (kept every step: a limp body starts with the speed it had).</summary>
    void RagRecord() { if (hasBones && !Limp) { RagPoints(Bones, ragWas); ragWasT = Time; } }

    void RagStart(float dt)
    {
        if (ragRest == null)
        {
            var rb = new Matrix4x4[Skin.BoneCount]; Rig.Measure(new Pose(), Look, rb); var r = new Vector3[RagN]; RagPoints(rb, r);
            ragLen = new float[RagN, RagN]; for (int i = 0; i < RagN; i++) for (int j = 0; j < RagN; j++) ragLen[i, j] = (r[i] - r[j]).Length();
            ragRest = r;
        }
        RefreshBones();
        RagPoints(Bones, ragP);
        // the blow's momentum turns him about his feet, as it does a man who falls over (BeginFall)
        for (int i = 0; i < RagN; i++)
        {
            var own = ragWasT > Time - 0.06f - dt && dt > 0 ? (ragP[i] - ragWas[i]) / MathF.Max(dt, Time - ragWasT + 1e-4f) : Vector3.Zero;
            float m = own.Length(); if (m > 3.5f) own *= 3.5f / m;
            ragV[i] = own * 0.5f + fallDir * (fallW * MathF.Max(0, ragP[i].Y - Pos.Y));
        }
        ragV[KL] += Fwd * (0.9f * Scale); ragV[KR] += Fwd * (0.7f * Scale);      // the knees give
        ragHipWas = (ragP[HL] + ragP[HR]) * 0.5f; ragHipV = Vector3.Zero;
        Limp = true; Over = null; ragPos = Pos; ragLanded = ragAsleep = false; ragStill = ragAge = 0; RagCount++;
        for (int i = 0; i < 4; i++) ragX[i] = Vector3.Zero;
        ragTop = 0; for (int i = 0; i < RagN; i++) ragTop = MathF.Max(ragTop, ragP[i].Y);      // (nothing of him goes higher than his head was)
    }

    /// <summary>One step of the limp body; true when the trunk first meets what it falls on.</summary>
    bool RagStep(float dt)
    {
        if (!Limp) RagStart(dt);
        MoveVel = Vector3.Zero; Knock = Vector3.Zero; Vel = Vector3.Zero;
        // what else moved him this step (another body leaning on him, a crate) moved all of him
        var shift = U.Flat(Pos - ragPos);
        if (shift.LengthSquared() > 1e-10f) { for (int i = 0; i < RagN; i++) ragP[i] += shift; if (shift.Length() > 0.02f) { ragAsleep = false; ragStill = 0; } }
        ragPos = Pos;
        // a foot set down against him, someone falling on him: he is moved by it
        if (ragAsleep && dt > 0 && RagTouched()) { ragAsleep = false; ragStill = 0; ragAge = MathF.Min(ragAge, 3f); }
        if (ragAsleep || dt <= 0) return false;
        ragAge += dt;
        // the men lying here already
        near.Clear();
        foreach (var o in Game.I.Fighters)
            if (o != this && !o.Removed && o.HasBones && o.State is FState.Down or FState.KO && U.FlatDist(o.Pos, Pos) < 2.4f * MathF.Max(o.Scale, Scale)) Rig.BodyShapes(o.Bones, o.Scale, near, false);
            else if (o != this && !o.Removed && o.HasBones && o.State is not (FState.Falling or FState.Grabbed) && U.FlatDist(o.Pos, Pos) < 2f * MathF.Max(o.Scale, Scale)) Rig.BodyShapes(o.Bones, o.Scale, near, false);
        int n = Math.Clamp((int)MathF.Ceiling(dt * 240f), 1, 6); float h = dt / n, k = Scale; float floor = Pos.Y;
        for (int sub = 0; sub < n; sub++)
        {
            float air = MathF.Exp(-0.4f * h);
            for (int i = 0; i < RagN; i++) { ragQ[i] = ragP[i]; ragV[i] = ragV[i] * air + new Vector3(0, -Phys.G * h, 0); ragP[i] += ragV[i] * h; }
            float ke = 0; for (int i = 0; i < RagN; i++) ke += ragM[i] * ragV[i].LengthSquared();
            for (int it = 0; it < 10; it++) { ragDeep = 0; RagSolve(k, floor); }
            for (int i = 0; i < RagN; i++)
            {   // (pushed out of a crowd he goes no faster than he could have fallen; the rest in the next steps)
                var mv = ragP[i] - ragQ[i]; float ml = mv.Length(); if (ml > 6f * h) ragP[i] = ragQ[i] + mv * (6f * h / ml);
            }
            // (the bones have the last word: whatever has hold of him, he is not pulled longer)
            for (int it = 0; it < 12; it++)
            {
                foreach (var (a, b) in ragBones) RagPair(a, b, ragLen[a, b] * k, true, true);
                for (int i = 0; i < RagN; i++) ragP[i].Y = MathF.Max(ragP[i].Y, floor + ragR[i] * k);
            }
            for (int i = 0; i < RagN; i++)
            {
                ragV[i] = (ragP[i] - ragQ[i]) / h;
                float sp = ragV[i].Length(); if (sp > 9f) ragV[i] *= 9f / sp;
                if (ragP[i].Y > ragTop + 0.02f) { ragP[i].Y = ragTop + 0.02f; ragV[i].Y = MathF.Min(0, ragV[i].Y); }
                float r = ragR[i] * k;
                if (ragP[i].Y < floor + r + 0.004f)
                {   // flesh on sand or concrete: it does not bounce, and it grips
                    if (ragV[i].Y > 0.2f) ragV[i].Y = 0.2f;
                    var f = U.Flat(ragV[i]); float fl = f.Length(); float g = 0.7f * Phys.G * h * 3f;
                    f = fl <= g ? Vector3.Zero : f * ((fl - g) / fl); ragV[i] = new Vector3(f.X, ragV[i].Y, f.Z);
                }
            }
            // (his bones and joints hold him together; they do not push: the body never has more motion after them than
            // gravity had given it before)
            float ka = 0; for (int i = 0; i < RagN; i++) ka += ragM[i] * ragV[i].LengthSquared();
            if (ka > ke) { float q = MathF.Sqrt(ke / ka); for (int i = 0; i < RagN; i++) ragV[i] *= q; }
            // the joints' own resistance: neighbours come to move together (a body is limp, not a chain)
            foreach (var (a, b) in ragBones)
            {
                var d = (ragV[b] - ragV[a]) * MathF.Min(0.45f, 7f * h); float wa = 1 / ragM[a], wb = 1 / ragM[b], w = wa + wb;
                ragV[a] += d * (wa / w); ragV[b] -= d * (wb / w);
            }
        }
        near.Clear();
        float e = 0, m0 = 0; for (int i = 0; i < RagN; i++) { e += ragM[i] * ragV[i].LengthSquared(); m0 += ragM[i]; }
        ragStill = MathF.Sqrt(e / m0) < 0.10f ? ragStill + dt : 0;
        // (not at rest while he is still in someone: they shift until they lie on and beside each other)
        if (ragStill > 0.35f && (ragDeep < 0.012f * k || ragAge > 6f) || ragAge > 8f && ragLanded) { ragAsleep = true; for (int i = 0; i < RagN; i++) ragV[i] = Vector3.Zero; }
        if (EngineLog.On || RagTrace)
        {
            float st = 0; foreach (var (a, b) in ragBones) st = MathF.Max(st, MathF.Abs((ragP[a] - ragP[b]).Length() / (ragLen[a, b] * k) - 1)); RagWorstStretch = MathF.Max(RagWorstStretch, st);
            if (RagTrace) Console.WriteLine($"RAG t={ragAge:0.00} {Name} hip={ragP[HL].Y:0.00}/{ragP[HR].Y:0.00} waist={ragP[WM].Y:0.00} neck={ragP[NK].Y:0.00} head={ragP[HD].Y:0.00} knees={ragP[KL].Y:0.00}/{ragP[KR].Y:0.00} feet={ragP[AL].Y:0.00}/{ragP[AR].Y:0.00} hands={ragP[WL].Y:0.00}/{ragP[WR].Y:0.00} rms={MathF.Sqrt(e / m0):0.00} stretch={st * 100:0.0}% off={U.FlatDist(ragP[HL], Pos):0.00} still={ragStill:0.0}");
        }
        var hip = (ragP[HL] + ragP[HR]) * 0.5f;
        var to = new Vector3(hip.X, Pos.Y, hip.Z);
        var gap = to - Pos; float gl = gap.Length(), most = 1.2f * dt + (ragHipV * dt).Length();   // (as fast as the hips themselves move, and a little)
        if (gl > most) to = Pos + gap * (most / gl);
        ragHipV = dt > 0 ? U.Flat(hip - ragHipWas) / dt : Vector3.Zero; ragHipWas = hip;
        MoveVel = Vel = (to - Pos) / dt; ragPos = to;
        float tr = MathF.Min(ragP[WM].Y, MathF.Min(hip.Y, ragP[NK].Y)) - floor;
        if (!ragLanded && (tr < 0.24f * k || ragAge > 2.5f))
        {
            ragLanded = true; LandSpeed = MathF.Max(0.5f, -((ragV[WM].Y + ragV[NK].Y) * 0.5f)) + 1.0f;
            FallSign = Vector3.Dot(fallDir, Fwd) >= 0 ? 1 : -1;
            return true;
        }
        return false;
    }

    bool RagTouched()
    {
        near.Clear();
        foreach (var o in Game.I.Fighters)
            if (o != this && !o.Removed && o.HasBones && !(o.Limp && o.ragAsleep) && o.State is not (FState.Falling or FState.Grabbed) && U.FlatDist(o.Pos, Pos) < 1.9f * MathF.Max(o.Scale, Scale)) Rig.FightShapes(o.Bones, o.Scale, near);
        bool hit = false;
        for (int n = 0; n < near.Count && !hit; n++)
        {
            var sh = near[n]; if (sh.C.Y - Pos.Y > 0.75f * Scale) continue;
            for (int i = 0; i < RagN && !hit; i++) hit = Rig.Inside(sh, ragP[i], ragR[i] * Scale, out _) > 0.015f * Scale;
            foreach (var (a, b, t, r) in ragMid) if (!hit) hit = Rig.Inside(sh, ragP[a] + (ragP[b] - ragP[a]) * t, r * Scale, out _) > 0.015f * Scale;
        }
        near.Clear();
        return hit;
    }

    void RagPair(int a, int b, float rest, bool min, bool max)
    {
        var d = ragP[b] - ragP[a]; float l = d.Length(); if (l < 1e-6f) return;
        float c = l - rest; if (c < 0 && !min || c > 0 && !max) return;
        float wa = 1 / ragM[a], wb = 1 / ragM[b]; d *= c / l / (wa + wb);
        ragP[a] += d * wa; ragP[b] -= d * wb;
    }

    void RagSolve(float k, float floor)
    {
        foreach (var (a, b, lo, hi) in ragRange) { RagPair(a, b, ragLen[a, b] * lo * k, true, false); RagPair(a, b, ragLen[a, b] * hi * k, false, true); }
        {   // the waist stays between hips and neck: a spine curves, it does not fold at one place
            var hm = (ragP[HL] + ragP[HR]) * 0.5f; var ax = ragP[NK] - hm; float al = ax.Length();
            if (al > 1e-4f)
            {
                ax /= al; var on = hm + ax * Math.Clamp(Vector3.Dot(ragP[WM] - hm, ax), 0.05f * k, al); var off = ragP[WM] - on; float ol = off.Length(), lim = 0.055f * k;
                if (ol > lim)
                {
                    var c = off * ((ol - lim) / ol) * 0.5f;
                    ragP[WM] -= c * 0.6f; ragP[HL] += c * 0.35f; ragP[HR] += c * 0.35f; ragP[NK] += c * 0.3f;
                }
            }
        }
        // elbows and knees fold the one way they fold, and not flat
        var x = ragP[HL] - ragP[HR]; var up = ragP[NK] - (ragP[HL] + ragP[HR]) * 0.5f; var fw = Vector3.Cross(x, up); float fl = fw.Length();
        var sx = ragP[SL] - ragP[SR]; var sf = Vector3.Cross(sx, ragP[NK] - ragP[WM]); float sl = sf.Length();
        for (int s = 0; s < 2; s++)
        {
            int H = s == 0 ? HL : HR, K = s == 0 ? KL : KR, A = s == 0 ? AL : AR, S = s == 0 ? SL : SR, E = s == 0 ? EL : ER, W = s == 0 ? WL : WR, T = s == 0 ? TL : TR;
            if (fl > 1e-5f) RagBulge(H, K, A, Forward(fw / fl, up, ragP[A] - ragP[H]));
            if (sl > 1e-5f) RagBulge(S, E, W, -Forward(sf / sl, ragP[NK] - ragP[WM], ragP[W] - ragP[S]));
            RagPair(H, A, 0.36f * k, true, false); RagPair(S, W, 0.22f * k, true, false);
            RagPair(K, T, ragLen[K, T] * 0.92f * k, true, false); RagPair(K, T, ragLen[K, T] * 1.12f * k, false, true);
            // the thigh does not go far behind him, nor the knee up into his ribs
            RagPair(K, NK, 0.40f * k, true, false); RagPair(K, WM, ragLen[K, WM] * 1.02f * k, false, true);
            // arms outside the trunk
            RagPair(E, WM, 0.20f * k, true, false); RagPair(W, WM, 0.17f * k, true, false); RagPair(W, HD, 0.14f * k, true, false); RagPair(E, NK, 0.16f * k, true, false);
            RagPair(W, H, 0.12f * k, true, false);
        }
        RagPair(KL, KR, 0.13f * k, true, false); RagPair(AL, AR, 0.12f * k, true, false); RagPair(WL, WR, 0.08f * k, true, false);
        foreach (var (a, b) in ragBones) RagPair(a, b, ragLen[a, b] * k, true, true);
        for (int t = 0; t < 2; t++)
        {   // an ankle turns some 45 degrees any way from where it rests, no more
            int K = t == 0 ? KL : KR, A = t == 0 ? AL : AR, T = t == 0 ? TL : TR;
            if (ragX[2 + t] == Vector3.Zero || (ragP[K] - ragP[A]).LengthSquared() < 1e-6f || (ragP[T] - ragP[A]).LengthSquared() < 1e-8f) continue;
            var rest = Vector3.Transform(Vector3.Normalize(SolePts[2]), Frame(ragX[2 + t], ragP[K] - ragP[A]));
            var now = Vector3.Normalize(ragP[T] - ragP[A]); float an = MathF.Acos(Math.Clamp(Vector3.Dot(rest, now), -1, 1));
            if (an > 0.78f) ragP[T] = ragP[A] + Vector3.Transform(rest, Quaternion.Slerp(Quaternion.Identity, FromTo(rest, now), 0.78f / an)) * (ragLen[A, T] * k);
        }
        for (int i = 0; i < RagN; i++)
        {
            float r = ragR[i] * k; var p = ragP[i];
            if (p.Y < floor + r)
            {   // (on the floor, and held by it: friction in proportion to how hard it presses)
                float press = floor + r - p.Y; p.Y = floor + r;
                var t = U.Flat(p - ragQ[i]); float tl = t.Length(); if (tl > 1e-7f) p -= t * MathF.Min(1, 0.7f * press / tl);
            }
            foreach (var bx in Game.I.SolidBoxes)
            {
                if (p.X < bx.min.X - r || p.X > bx.max.X + r || p.Z < bx.min.Z - r || p.Z > bx.max.Z + r || p.Y > bx.max.Y + r || p.Y < bx.min.Y - r) continue;
                var c = Vector3.Clamp(p, bx.min, bx.max); var d = p - c; float l = d.Length();
                if (l > 1e-5f) { if (l < r) p = c + d * (r / l); continue; }
                float x0 = p.X - bx.min.X, x1 = bx.max.X - p.X, z0 = p.Z - bx.min.Z, z1 = bx.max.Z - p.Z, y1 = bx.max.Y - p.Y, m = MathF.Min(MathF.Min(x0, x1), MathF.Min(MathF.Min(z0, z1), y1));
                if (m > 0.35f) continue;
                if (m == y1) p.Y = bx.max.Y + r; else if (m == x0) p.X = bx.min.X - r; else if (m == x1) p.X = bx.max.X + r; else if (m == z0) p.Z = bx.min.Z - r; else p.Z = bx.max.Z + r;
            }
            foreach (var sh in near)
            {
                float pen = Rig.Inside(sh, p, r, out var o); if (pen <= 0) continue;
                ragDeep = MathF.Max(ragDeep, pen);
                // (a man lands on another man, he is not shot out from under him: mostly upwards)
                if (o.Y < 0.3f && sh.C.Y - floor < 0.3f * k) o = Vector3.Normalize(new Vector3(o.X, 0.5f, o.Z));
                p += o * MathF.Min(pen, ragLanded ? 0.0008f * k : 0.004f * k);
            }
            ragP[i] = p;
        }
        if (near.Count > 0)
            foreach (var (a, b, t, rr) in ragMid)
            {
                var p = Vector3.Lerp(ragP[a], ragP[b], t); if (t > 1) p = ragP[a] + (ragP[b] - ragP[a]) * t;
                Vector3 push = default;
                foreach (var sh in near)
                {
                    float pen = Rig.Inside(sh, p, rr * k, out var o); if (pen <= 0) continue;
                    ragDeep = MathF.Max(ragDeep, pen);
                    if (o.Y < 0.3f && sh.C.Y - floor < 0.3f * k) o = Vector3.Normalize(new Vector3(o.X, 0.5f, o.Z));
                    push += o * MathF.Min(pen, ragLanded ? 0.0008f * k : 0.004f * k); p += o * MathF.Min(pen, ragLanded ? 0.0008f * k : 0.004f * k);
                }
                float ta = Math.Clamp(1 - t, 0, 1), tb = MathF.Min(t, 1), q = ta * ta + tb * tb;
                ragP[a] += push * (ta / q); ragP[b] += push * (tb / q);
            }
    }

    /// <summary>The way "forward" of a trunk is for a limb pointing along dir (carried round with the limb).</summary>
    static Vector3 Forward(Vector3 f, Vector3 up, Vector3 limb)
    {
        var u = Vector3.Normalize(up); var d = limb.LengthSquared() > 1e-8f ? Vector3.Normalize(limb) : -u;
        return Vector3.Transform(f, FromTo(-u, d));
    }
    void RagBulge(int a, int m, int b, Vector3 fwd)
    {
        var ab = ragP[b] - ragP[a]; float l2 = ab.LengthSquared(); if (l2 < 1e-6f) return;
        var w = ragP[m] - (ragP[a] + ab * Math.Clamp(Vector3.Dot(ragP[m] - ragP[a], ab) / l2, 0, 1));
        float d = Vector3.Dot(w, fwd); if (d >= 0) return;
        float wm = 1 / ragM[m], wa = 1 / ragM[a], wb = 1 / ragM[b], s = -d / (wm + 0.25f * (wa + wb)) * 0.5f;
        ragP[m] += fwd * (s * wm); ragP[a] -= fwd * (s * wa * 0.5f); ragP[b] -= fwd * (s * wb * 0.5f);
    }

    static Quaternion Frame(Vector3 x, Vector3 y)
    {
        y = Vector3.Normalize(y); x -= y * Vector3.Dot(x, y); x = x.LengthSquared() > 1e-8f ? Vector3.Normalize(x) : Vector3.Normalize(Vector3.Cross(y, MathF.Abs(y.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitZ));
        var z = Vector3.Cross(x, y);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }

    /// <summary>Test: the furthest any joint was drawn from where the limp body has it, over the run, and which.</summary>
    public static float RagWorstOff; public static string RagWorstJoint = "";
    static readonly string[] ragNames = { "hip.L", "hip.R", "waist", "shoulder.L", "shoulder.R", "neck", "head", "elbow.L", "wrist.L", "elbow.R", "wrist.R", "knee.L", "ankle.L", "knee.R", "ankle.R", "toe.L", "toe.R" };
    public static readonly float[] RagOff = new float[RagN];
    public static string RagOffs => string.Join(" ", ragNames.Select((n, i) => $"{n} {RagOff[i] * 100:0}"));
    void RagAudit()
    {
        if (!EngineLog.On || !Limp) return;
        var q = new Vector3[RagN]; RagPoints(Bones, q);
        for (int i = 0; i < RagN; i++) { float d = (q[i] - ragP[i]).Length(); RagOff[i] = MathF.Max(RagOff[i], d); if (d > RagWorstOff) { RagWorstOff = d; RagWorstJoint = $"{ragNames[i]} of {Name}, {ragAge:0.0} s into the fall"; } }
    }

    /// <summary>The limp body as a pose of the skeleton.</summary>
    Pose RagPose()
    {
        var toWorld = Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateRotationY(Facing) * Matrix4x4.CreateTranslation(Pos);
        Matrix4x4.Invert(toWorld, out var inv);
        var p = new Vector3[RagN]; for (int i = 0; i < RagN; i++) p[i] = Vector3.Transform(ragP[i], inv);
        var r = ragRest; var c = new ClipPose(); for (int i = 0; i < Slot.Count; i++) { c.Q[i] = Quaternion.Identity; c.W[i] = 1; }
        var hip = (p[HL] + p[HR]) * 0.5f; var rh = (r[HL] + r[HR]) * 0.5f;
        var qP = Quaternion.Normalize(Frame(p[HL] - p[HR], p[WM] - hip) * Quaternion.Inverse(Frame(r[HL] - r[HR], r[WM] - rh)));
        var sh = (p[SL] + p[SR]) * 0.5f; var rs = (r[SL] + r[SR]) * 0.5f;
        var qC = Quaternion.Normalize(Frame(p[SL] - p[SR], (p[NK] + sh) * 0.5f - p[WM]) * Quaternion.Inverse(Frame(r[SL] - r[SR], (r[NK] + rs) * 0.5f - r[WM])));
        c.Q[Slot.Pelvis] = qP;
        var rel = Quaternion.Normalize(Quaternion.Inverse(qP) * qC); if (rel.W < 0) rel = -rel;
        c.Q[Slot.Abd] = Quaternion.Slerp(Quaternion.Identity, rel, 0.45f); c.Q[Slot.Chest] = Quaternion.Normalize(Quaternion.Inverse(c.Q[Slot.Abd]) * rel);
        // the head: along the neck's line, turned with the shoulders
        var hd = Vector3.Transform(p[HD] - p[NK], Quaternion.Inverse(qC)); var qN = FromTo(r[HD] - r[NK], hd);
        c.Q[Slot.Neck] = Quaternion.Slerp(Quaternion.Identity, qN, 0.45f); c.Q[Slot.Head] = Quaternion.Normalize(Quaternion.Inverse(c.Q[Slot.Neck]) * qN);
        void Limb(int i, int a, int m, int b, Quaternion par, int slotU, int slotM, bool knee, out Quaternion qLow)
        {
            var u = Vector3.Normalize(p[m] - p[a]); var l = Vector3.Normalize(p[b] - p[m]);
            var xRef = Vector3.Transform(Vector3.UnitX, FromTo(Vector3.Transform(-Vector3.UnitY, par), u) * par);
            var cr = Vector3.Cross(u, l) * (knee ? 1 : -1); float sn = cr.Length(), bend = MathF.Atan2(sn, Vector3.Dot(u, l));
            // the hinge lies across the fold: a limb that is bent is turned as its bend says; one nearly straight keeps
            // the way it was turned (the turn about its own length is the one thing the points do not say)
            var toBodyR = Matrix4x4.CreateRotationY(-Facing);
            var x = ragX[i] != Vector3.Zero ? Vector3.TransformNormal(ragX[i], toBodyR) : xRef;
            x -= u * Vector3.Dot(x, u); x = x.LengthSquared() > 1e-6f ? Vector3.Normalize(x) : xRef;
            if (sn > 1e-4f)
            {
                cr /= sn; float w = U.Clamp01((bend * 57.3f - 4) / 14); w = w * w * (3 - 2 * w);
                x = Vector3.Transform(x, Quaternion.CreateFromAxisAngle(u, MathF.Atan2(Vector3.Dot(Vector3.Cross(x, cr), u), Vector3.Dot(x, cr)) * w));
            }
            ragX[i] = Vector3.TransformNormal(x, Matrix4x4.CreateRotationY(Facing));
            var qU = Frame(x, -u);
            c.Q[slotU] = Quaternion.Normalize(Quaternion.Inverse(par) * qU);
            c.Q[slotM] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, knee ? MathF.Min(bend, 2.7f) : -MathF.Min(bend, 2.7f));
            qLow = Quaternion.Normalize(qU * c.Q[slotM]);
        }
        Limb(0, SL, EL, WL, qC, Slot.LUp, Slot.LFore, false, out var qAL); Limb(1, SR, ER, WR, qC, Slot.RUp, Slot.RFore, false, out var qAR);
        // the hands lie on what is under them (a hand hangs from a wrist: it does not stand on its fingers)
        Quaternion Hand(Quaternion qF, int W)
        {
            var dir = Vector3.Transform(-Vector3.UnitY, qF); const float len = 0.19f; float lowest = (0.02f - p[W].Y) / len;
            if (dir.Y >= lowest) return Quaternion.Identity;
            float y = Math.Clamp(lowest, -1, 0.9f); var h = new Vector3(dir.X, 0, dir.Z); if (h.LengthSquared() < 1e-6f) h = Vector3.Transform(Vector3.UnitZ, qF) with { Y = 0 };
            if (h.LengthSquared() < 1e-6f) h = Vector3.UnitZ;
            var to = Vector3.Normalize(h) * MathF.Sqrt(1 - y * y) + new Vector3(0, y, 0);
            return FromTo(-Vector3.UnitY, Vector3.Transform(to, Quaternion.Inverse(qF)));
        }
        c.Q[Slot.LHand] = Hand(qAL, WL); c.Q[Slot.RHand] = Hand(qAR, WR);
        Limb(2, HL, KL, AL, qP, Slot.LThigh, Slot.LShin, true, out var qSL); Limb(3, HR, KR, AR, qP, Slot.RThigh, Slot.RShin, true, out var qSR);
        Quaternion Foot(Quaternion qS, int A, int T)
        {
            var q = FromTo(Vector3.Normalize(SolePts[2]), Vector3.Transform(Vector3.Normalize(p[T] - p[A]), Quaternion.Inverse(qS)));
            float a = 2 * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0, 1)); if (q.W < 0) q = -q;
            return a > 0.85f ? Quaternion.Slerp(Quaternion.Identity, q, 0.85f / a) : q;
        }
        c.Q[Slot.LFoot] = Foot(qSL, AL, TL); c.Q[Slot.RFoot] = Foot(qSR, AR, TR);
        var root = hip - Vector3.Transform(rh - new Vector3(0, Rig.HipH, 0), qP);
        var o = new Pose { C = c, RootX = root.X, RootZ = root.Z, Bob = root.Y - Rig.HipH, LOpen = 0.55f, ROpen = 0.55f, Ground = 1, Upright = 0 };
        return o;
    }
}
