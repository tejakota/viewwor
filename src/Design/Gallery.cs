using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>
/// Renders design sheets (character line-up, arena overviews, third-person view) straight from the engine.
/// Run with:  dotnet run -- --gallery &lt;output-folder&gt;
/// </summary>
public static class Gallery
{
    struct Actor { public Vector3 Pos; public float Yaw; public Pose Pose; public Look Look; public float Scale; public ItemKind? Held; public string Label, Sub; }

    static void DrawActor(Actor a)
    {
        Action held = a.Held.HasValue ? () => Item.DrawArt(a.Held.Value, U.C(200, 40, 40)) : null;
        Rig.HeldShaft = a.Held.HasValue ? Rig.ShaftOf(a.Held.Value) : null;
        Rig.HeldHandle = a.Held.HasValue ? ItemDef.All[a.Held.Value].Handle : 0;
        Rig.Draw(a.Pos, a.Yaw, a.Pose, a.Look, a.Scale, 0, held);
        Rig.HeldShaft = null;
    }

    /// <summary>Film strip of each swung-weapon attack and the numbers behind it: the speed of the point of the stick
    /// that lands (3/4 of the way out) through the swing, and when each segment (trunk, shoulder, elbow, wrist) moves
    /// fastest - a kinetic chain peaks in that order, the stick fastest at contact.</summary>
    static void SwingTest(string dir)
    {
        if (Environment.GetEnvironmentVariable("SWING_WINDOW") is string sw) Anim.SwingWindow = float.Parse(sw, System.Globalization.CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("SWING_START") is string sl) Anim.SwingStart = sl.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var env = new Env { SkyTop = U.C(70, 72, 80), SkyBottom = U.C(40, 40, 46), SunDir = new Vector3(0.3f, -0.8f, -0.5f), SunCol = U.C(255, 245, 235), SunPower = 1f,
            AmbSky = U.C(150, 150, 165), AmbGround = U.C(70, 64, 60), Fog = U.C(40, 40, 46), FogDensity = 0.001f };
        var look = Looks.Gang(EKind.Stick, 3);
        var bones = new Matrix4x4[Skin.BoneCount];
        foreach (var (a, item) in new[] { (AttackDef.EStick, ItemKind.Lathi), (AttackDef.WeaponSwing, ItemKind.Pipe), (AttackDef.WeaponSmash, ItemKind.Lathi) })
        {
            var sh = Rig.ShaftOf(item).Value; Rig.HeldHandle = ItemDef.All[item].Handle;
            var gr = Rig.Grips.OrderBy(g => MathF.Abs(g.R - Rig.HeldHandle)).First();
            float total = a.Startup + a.Active + a.Recovery, contact = a.Startup + 0.4f * a.Active, dt = 1 / 240f;
            Vector3 prev = default; Pose pp = default; float vmax = 0, tmax = 0, vc = 0;
            var peak = new (float v, float t)[4];
            for (float t = 0; t <= total; t += dt)
            {
                var p = Anim.Attack(a, t, 0, 0); p.Upright = 1;
                Rig.MeasureGripping(p, look, bones);
                var local = Vector3.Transform(new Vector3(0, 0, sh.z1 * 0.75f), Matrix4x4.CreateRotationY(gr.Yaw * MathF.PI / 180) * Matrix4x4.CreateRotationX(gr.Tilt * MathF.PI / 180) * Matrix4x4.CreateTranslation(gr.Axis.X, gr.Axis.Y, gr.Axis.Z));
                var tip = Vector3.Transform(local, bones[Skin.RHand]);
                if (t > 0)
                {
                    float v = (tip - prev).Length() / dt;
                    if (v > vmax) { vmax = v; tmax = t; }
                    if (MathF.Abs(t - contact) < dt / 2) vc = v;
                    if (t > a.Startup * 0.4f && t < contact + 0.05f)
                    {
                        var rates = new[] { MathF.Abs(p.Twist - pp.Twist), MathF.Abs(p.RShP - pp.RShP), MathF.Abs(p.RElb - pp.RElb), MathF.Abs(p.RWrist - pp.RWrist) };
                        for (int i = 0; i < 4; i++) if (rates[i] / dt > peak[i].v) peak[i] = (rates[i] / dt, t);
                    }
                }
                prev = tip; pp = p;
                if (Environment.GetEnvironmentVariable("SWING_PATH") != null && (int)MathF.Round(t / dt) % 8 == 0)
                {
                    var gw = Vector3.Transform(Vector3.Transform(Vector3.Zero, Matrix4x4.CreateRotationY(gr.Yaw * MathF.PI / 180) * Matrix4x4.CreateRotationX(gr.Tilt * MathF.PI / 180) * Matrix4x4.CreateTranslation(gr.Axis.X, gr.Axis.Y, gr.Axis.Z)), bones[Skin.RHand]);
                    var d = Vector3.Normalize(tip - gw);
                    Console.WriteLine($"   path t={t:0.000} hand=({gw.X:0.00},{gw.Y:0.00},{gw.Z:0.00}) stick up {MathF.Asin(d.Y) * 57.3f:0} heading {MathF.Atan2(d.X, d.Z) * 57.3f:0} (0 fwd, 90 his left, 180 back) tip {(t > 0 ? (tip - prev).Length() : 0):0}");
                }
            }
            {
                // the angle between the forearm (elbow to wrist) and the stick, wrist neutral and at contact
                foreach (var (lab, wv) in new[] { ("neutral", 0f), ("contact", float.NaN) })
                {
                    var p = Anim.Attack(a, contact, 0, 0); p.Upright = 1; if (!float.IsNaN(wv)) p.RWrist = wv;
                    Rig.MeasureGripping(p, look, bones);
                    var el = bones[Skin.RFore].Translation; var wrst = bones[Skin.RHand].Translation;
                    var tipL = Vector3.Transform(new Vector3(0, 0, sh.z1), Matrix4x4.CreateRotationY(gr.Yaw * MathF.PI / 180) * Matrix4x4.CreateRotationX(gr.Tilt * MathF.PI / 180) * Matrix4x4.CreateTranslation(gr.Axis.X, gr.Axis.Y, gr.Axis.Z));
                    var gripL = Vector3.Transform(Vector3.Zero, Matrix4x4.CreateRotationY(gr.Yaw * MathF.PI / 180) * Matrix4x4.CreateRotationX(gr.Tilt * MathF.PI / 180) * Matrix4x4.CreateTranslation(gr.Axis.X, gr.Axis.Y, gr.Axis.Z));
                    var tipW = Vector3.Transform(tipL, bones[Skin.RHand]); var gripW = Vector3.Transform(gripL, bones[Skin.RHand]);
                    var fa = Vector3.Normalize(wrst - el); var st = Vector3.Normalize(tipW - gripW);
                    float ang = MathF.Acos(Math.Clamp(Vector3.Dot(fa, st), -1, 1)) * 57.3f;
                    Console.WriteLine($"   forearm-stick angle, wrist {lab} ({p.RWrist:0}): {ang:0} deg; stick elevation {MathF.Asin(st.Y) * 57.3f:0} deg, forearm elevation {MathF.Asin(fa.Y) * 57.3f:0}");
                }
            }
            Console.WriteLine($"SWING {a.Kind} ({item}): contact at {contact:0.000} s, striking point {vc:0.0} m/s there; fastest {vmax:0.0} m/s at {tmax:0.000} s");
            Console.WriteLine($"   peak angular speed: trunk {peak[0].v:0} deg/s at {peak[0].t:0.000}, shoulder {peak[1].v:0} at {peak[1].t:0.000}, elbow {peak[2].v:0} at {peak[2].t:0.000}, wrist {peak[3].v:0} at {peak[3].t:0.000}");
            // film strip, side on
            int n = int.TryParse(Environment.GetEnvironmentVariable("SWING_N"), out var nn) ? nn : 12;
            var tgt = new Vector3((n - 1) * 0.75f, 1.1f, 0);
            var cam = new Camera3D(tgt + new Vector3(0, 0.3f, 1) * 11.5f, tgt, Vector3.UnitY, 32, CameraProjection.Perspective);
            BeginDrawing(); Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
            Gfx.Box(new Vector3(tgt.X, -0.01f, 0), new Vector3(n * 1.5f + 2, 0.02f, 4), U.C(90, 90, 95));
            float span = a.Startup + a.Active + 0.4f * a.Recovery, t0s = 0;
            if (Environment.GetEnvironmentVariable("SWING_SPAN") is string ss) { var pr = ss.Split(','); t0s = float.Parse(pr[0], System.Globalization.CultureInfo.InvariantCulture); span = float.Parse(pr[1], System.Globalization.CultureInfo.InvariantCulture) - t0s; }
            for (int i = 0; i < n; i++)
            {
                float t = t0s + span * i / (n - 1);
                var ap = Anim.Attack(a, t, 0, 0); ap.Upright = 1;     // standing: as the game draws it
                DrawActor(new Actor { Pos = new Vector3(i * 1.5f, 0, 0), Yaw = 1.57f, Pose = ap, Look = look, Scale = 1, Held = item });
            }
            EndMode3D();
            for (int i = 0; i < n; i++) { float t = t0s + span * i / (n - 1); var sc = Gfx.WorldToScreen(new Vector3(i * 1.5f, 2.35f, 0), cam); Txt($"{t:0.00}s", (int)sc.X, (int)sc.Y, 16, MathF.Abs(t - contact) < span / (n - 1) / 2 ? Color.Yellow : Color.White, true); }
            Save(dir, $"swing_{a.Kind}.png"); EndDrawing();
        }
    }

    static void Shadow(Actor a) => Gfx.Shadow(a.Pos, 0.42f * a.Scale * a.Look.Width, 1);

    static void Sky(Env e)
    {
        ClearBackground(e.SkyBottom);
        DrawRectangleGradientV(0, 0, GetScreenWidth(), GetScreenHeight(), e.SkyTop, e.SkyBottom);
    }

    static void Save(string dir, string name)
    {
        Rlgl.DrawRenderBatchActive();
        var img = LoadImageFromScreen();
        ExportImage(img, Path.Combine(dir, name));
        UnloadImage(img);
    }

    static void Txt(string s, int x, int y, int size, Color c, bool center = false)
    {
        int w = MeasureText(s, size);
        if (center) x -= w / 2;
        DrawText(s, x + 2, y + 2, size, U.Alpha(Color.Black, 0.7f));
        DrawText(s, x, y, size, c);
    }

    public static void Run(string dir)
    {
        Directory.CreateDirectory(dir);
        if (Environment.GetEnvironmentVariable("GRIP_FIT") != null)
        {
            var gl = Looks.Gang(EKind.Stick, 3);
            foreach (var (r, n) in new[] { (0.014f, "lathi"), (0.021f, "pipe"), (0.022f, "bat"), (0.025f, "shovel") }) GripFit.Run(gl, r, n);
            return;
        }
        float t = 1.3f;
        if (Environment.GetEnvironmentVariable("GUARD_SOLVE") != null)
        {   // the high guard (block): fists at the temples, forearms upright in front of the face, elbows down and
            // in in front of the ribs - search the arm's angles for it (left arm; the right mirrors it)
            var lk = Looks.Hero(); var b = new Matrix4x4[Skin.BoneCount];
            var basep = Anim.Block(1.3f); basep.Upright = 1;
            Rig.Measure(basep, lk, b);
            var head = b[Skin.Head].Translation; var chest = b[Skin.Chest].Translation; var sh = b[Skin.LUp].Translation;
            var hFwd = Vector3.Normalize(new Vector3(b[Skin.Head].M31, b[Skin.Head].M32, b[Skin.Head].M33));
            var hUp = Vector3.Normalize(new Vector3(b[Skin.Head].M21, b[Skin.Head].M22, b[Skin.Head].M23));
            var hSide = Vector3.Normalize(new Vector3(b[Skin.Head].M11, b[Skin.Head].M12, b[Skin.Head].M13));
            Console.WriteLine($"head {head} fwd {hFwd} up {hUp} side {hSide} shoulder {sh} chest {chest}");
            float hx = float.Parse(Environment.GetEnvironmentVariable("GS_HX") ?? "0.085", System.Globalization.CultureInfo.InvariantCulture);
            float hf = float.Parse(Environment.GetEnvironmentVariable("GS_HF") ?? "0.12", System.Globalization.CultureInfo.InvariantCulture);
            float hu = float.Parse(Environment.GetEnvironmentVariable("GS_HU") ?? "0.04", System.Globalization.CultureInfo.InvariantCulture);
            var handT = head + hSide * hx + hFwd * hf + hUp * hu;                 // fist by the temple / cheekbone, in front
            var elbT = new Vector3(sh.X - 0.06f, sh.Y - 0.25f, sh.Z + 0.19f);      // elbow down and in, in front of the ribs
            float best = 9; float[] bv = null;
            float Cost(float[] v)
            {
                var q = basep; q.LShP = v[0]; q.LShR = v[1]; q.LShY = v[2]; q.LElb = v[3];
                Rig.Measure(q, lk, b);
                var hand = Vector3.Transform(new Vector3(0, -0.07f, 0), b[Skin.LHand]); var el = b[Skin.LFore].Translation;
                var fa = Vector3.Normalize(hand - el);
                return (hand - handT).Length() + 0.6f * (el - elbT).Length() + 0.05f * MathF.Max(0, 0.9f - fa.Y);
            }
            for (float a = 20; a <= 120; a += 10) for (float r = -20; r <= 40; r += 10) for (float y = -20; y <= 60; y += 10) for (float e = 90; e <= 155; e += 10)
            { var v = new[] { a, r, y, e }; float c = Cost(v); if (c < best) { best = c; bv = v; } }
            for (float step = 4; step >= 0.5f; step /= 2)
                for (int it = 0; it < 30; it++)
                {
                    bool imp = false;
                    for (int k = 0; k < 4; k++) foreach (float sg in new[] { 1f, -1f })
                    { var v = (float[])bv.Clone(); v[k] += sg * step; if (v[3] > 158) continue; float c = Cost(v); if (c < best) { best = c; bv = v; imp = true; } }
                    if (!imp) break;
                }
            { var q = basep; q.LShP = bv[0]; q.LShR = bv[1]; q.LShY = bv[2]; q.LElb = bv[3]; Rig.Measure(q, lk, b); }
            var hand2 = Vector3.Transform(new Vector3(0, -0.07f, 0), b[Skin.LHand]); var el2 = b[Skin.LFore].Translation;
            Console.WriteLine($"GUARD SOLVE: LShP {bv[0]:0.0} LShR {bv[1]:0.0} LShY {bv[2]:0.0} LElb {bv[3]:0.0}; hand off {(hand2 - handT).Length() * 100:0.0} cm, elbow off {(el2 - elbT).Length() * 100:0.0} cm, forearm up {MathF.Asin(Vector3.Normalize(hand2 - el2).Y) * 57.3f:0} deg, hand {hand2} elbow {el2}");
            return;
        }
        if (Environment.GetEnvironmentVariable("SHUDDER_SCAN") != null)
        {   // every attack's pose stepped at 60 Hz (no physics): leg joints reversing back and forth frame to frame
            var lk = Looks.Hero(); var b0 = new Matrix4x4[Skin.BoneCount];
            static Quaternion Q(Matrix4x4 m) => Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
            foreach (var f in typeof(AttackDef).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (f.GetValue(null) is not AttackDef ad) continue;
                float dur = ad.Startup + ad.Active + ad.Recovery; var prevQ = new Quaternion[4]; var prevW = new Vector3[4]; var prevW2 = new Vector3[4];
                int bad = 0; string first = "";
                for (int i = 0; i * (1 / 60f) <= dur; i++)
                {
                    float tt = i / 60f;
                    var p = Anim.Attack(ad, tt, 1.3f, 0); p.Upright = 1;
                    Rig.Measure(p, lk, b0);
                    int[] jj = { Skin.LThigh, Skin.RThigh, Skin.LShin, Skin.RShin };
                    int[] pp = { Skin.Pelvis, Skin.Pelvis, Skin.LThigh, Skin.RThigh };
                    for (int k = 0; k < 4; k++)
                    {
                        var loc = Quaternion.Normalize(Quaternion.Inverse(Q(b0[pp[k]])) * Q(b0[jj[k]]));
                        if (i > 0)
                        {
                            var d = loc * Quaternion.Inverse(prevQ[k]); if (d.W < 0) d = -d;
                            float ang = 2 * MathF.Acos(Math.Clamp(d.W, -1, 1)) * 180 / MathF.PI;
                            var ax = new Vector3(d.X, d.Y, d.Z); var w = ax.LengthSquared() > 1e-12f ? Vector3.Normalize(ax) * ang : Vector3.Zero;
                            bool Rev(Vector3 u, Vector3 v) => u.Length() > 0.75f && v.Length() > 0.75f && Vector3.Dot(u, v) < -0.3f * u.Length() * v.Length();
                            if (i > 2 && Rev(prevW2[k], prevW[k]) && Rev(prevW[k], w)) { bad++; if (first == "") first = $"t={tt:0.000} joint {k} {prevW[k].Length():0.0}/{w.Length():0.0} deg/tick"; }
                            prevW2[k] = prevW[k]; prevW[k] = w;
                        }
                        prevQ[k] = loc;
                    }
                }
                Console.WriteLine($"SHUDDER {ad.Kind,-12} {bad} {first}");
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("CLAP_SCAN") != null)
        {   // where the palms meet: palm centres (and the gap between them) against the shoulders' inward turn
            var lk = Looks.Vicky(); var bb3 = new Matrix4x4[Skin.BoneCount]; var pc = new PenCheck(lk, Anim.Relaxed(1.3f));
            foreach (float shr in new[] { 12f, 18f, 24f })
                for (float y = 20; y <= 70; y += 5)
                {
                    var q = Anim.Taunt(1.3f, 2); q.Upright = 1; q.LShY = q.RShY = y; q.LShR = q.RShR = shr; q.LWrist = q.RWrist = 0; q.LElb = q.RElb = 92; q.LShP = q.RShP = 38;
                    Rig.Measure(q, lk, bb3);
                    var l = Vector3.Transform(new Vector3(0, -0.07f, 0), bb3[Skin.LHand]); var r = Vector3.Transform(new Vector3(0, -0.07f, 0), bb3[Skin.RHand]);
                    var pr = pc.Eval(q);
                    Console.WriteLine($"CLAP shr {shr} y {y}: L {l.X:0.000},{l.Y:0.000},{l.Z:0.000}  R {r.X:0.000}  gap {(l - r).Length() * 100:0.0} cm  pen {pr.worst * 100:0.0} {pr.where}");
                }
            return;
        }
        if (Environment.GetEnvironmentVariable("PEN_FIX") is { } fixName)
        {   // the smallest change of the arms' angles that takes a held pose's limbs out of the body and out of each
            // other (past the 1 cm soft tissue allows), over four builds of body; the hands kept near where they were
            Pose Make(float tm) => fixName switch
            {
                "folded" => Anim.ArmsCrossed(tm), "block" => Anim.Block(tm), "brawl" => Anim.Guard(tm),
                "clap" => Anim.Taunt(tm, 2), "point" => Anim.Taunt(tm, 3), "hips" => Anim.Taunt(tm, 0), _ => Anim.Relaxed(tm)
            };
            // the clap at its two ends (hands together / apart)
            float[] times = fixName == "clap" ? new[] { MathF.PI / 2 / 7.5f, 3 * MathF.PI / 2 / 7.5f } : new[] { 1.3f };
            var looks = new[] { Looks.Vicky(), Looks.Hero(), Looks.Gang(EKind.Brawler, 23), Looks.Gang(EKind.Thug, 1) };
            var checks = looks.Select(l => new PenCheck(l, Make(1.3f))).ToArray();
            var bb2 = new Matrix4x4[Skin.BoneCount];
            Pose With(Pose q, float[] d) { q.LShP += d[0]; q.LShR += d[1]; q.LShY += d[2]; q.LElb += d[3]; q.RShP += d[4]; q.RShR += d[5]; q.RShY += d[6]; q.RElb += d[7];
                q.LOpen = Math.Clamp(q.LOpen + d[8] / 40f, 0, 1); q.ROpen = Math.Clamp(q.ROpen + d[9] / 40f, 0, 1); q.LWrist = Math.Clamp(q.LWrist + d[10], -35, 20); q.RWrist = Math.Clamp(q.RWrist + d[11], -35, 20); return q; }
            (Vector3 l, Vector3 r) Hands(Pose q) { var z = q; z.Upright = 1; Rig.Measure(z, looks[0], bb2); return (Vector3.Transform(new Vector3(0, -0.07f, 0), bb2[Skin.LHand]), Vector3.Transform(new Vector3(0, -0.07f, 0), bb2[Skin.RHand])); }
            var h0 = times.Select(t => Hands(Make(t))).ToArray();
            float keep = float.Parse(Environment.GetEnvironmentVariable("PF_KEEP") ?? "1", System.Globalization.CultureInfo.InvariantCulture);
            string Detail(float[] d) => string.Join(" | ", times.SelectMany(t => checks.Select((c, i) => { var r = c.Eval(With(Make(t), d)); return $"{i}:{r.worst * 100:0.0}cm {r.where}"; })));
            float Cost(float[] d)
            {
                float c = 0;
                for (int ti = 0; ti < times.Length; ti++)
                {
                    var q = With(Make(times[ti]), d);
                    foreach (var ch in checks) { var r = ch.Eval(q); c += r.sum * 2 + r.worst * 20; }
                    var h = Hands(q); c += keep * ((h.l - h0[ti].l).Length() + (h.r - h0[ti].r).Length());
                }
                foreach (var x in d) c += 0.0008f * MathF.Abs(x);
                return c;
            }
            var dv = new float[12]; float best = Cost(dv);
            Console.WriteLine($"PEN_FIX {fixName} before: cost {best:0.000}  {Detail(dv)}");
            for (float step = 8; step >= 0.5f; step /= 2)
                for (int it = 0; it < 25; it++)
                {
                    bool imp = false;
                    for (int k = 0; k < 12; k++) foreach (float sg in new[] { 1f, -1f })
                    { var w = (float[])dv.Clone(); w[k] += sg * step; float c = Cost(w); if (c < best - 1e-5f) { best = c; dv = w; imp = true; } }
                    if (!imp) break;
                }
            Console.WriteLine($"PEN_FIX {fixName} after:  cost {best:0.000}  delta L {dv[0]:0.0} {dv[1]:0.0} {dv[2]:0.0} {dv[3]:0.0}  R {dv[4]:0.0} {dv[5]:0.0} {dv[6]:0.0} {dv[7]:0.0}  open {dv[8] / 40:0.00} {dv[9] / 40:0.00} wrist {dv[10]:0.0} {dv[11]:0.0}");
            Console.WriteLine($"   {Detail(dv)}");
            var hh = Hands(With(Make(times[0]), dv)); Console.WriteLine($"   hands moved {(hh.l - h0[0].l).Length() * 100:0.0} / {(hh.r - h0[0].r).Length() * 100:0.0} cm");
            {
                var env = new Env { SkyTop = U.C(70, 72, 80), SkyBottom = U.C(40, 40, 46), SunDir = new Vector3(0.3f, -0.8f, -0.5f), SunCol = U.C(255, 245, 235), SunPower = 1f,
                    AmbSky = U.C(150, 150, 165), AmbGround = U.C(70, 64, 60), Fog = U.C(40, 40, 46), FogDensity = 0.001f };
                var dirs = new[] { new Vector3(0, 0.15f, 1), new Vector3(0.7f, 0.2f, 0.7f), new Vector3(1, 0.1f, 0), new Vector3(0.05f, 1f, 0.35f) };
                for (int li = 0; li < 2; li++)
                    for (int vi = 0; vi < dirs.Length; vi++)
                    {
                        var q = With(Make(times[0]), dv); q.Upright = 1;
                        var tgt = new Vector3(0, 1.3f, 0.1f);
                        var cam = new Camera3D(tgt + Vector3.Normalize(dirs[vi]) * 1.3f, tgt, vi == 3 ? Vector3.UnitZ : Vector3.UnitY, 40, CameraProjection.Perspective);
                        BeginDrawing(); Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
                        Rig.Draw(Vector3.Zero, 0, q, looks[li * 2], 1, 0); EndMode3D();
                        Save(dir, $"fix{li}_{vi}.png"); EndDrawing();
                    }
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("PEN_TEST") != null)
        {   // parts passing through each other in the held poses, on the real skinned mesh (clothes included): every
            // vertex of one part that lies under the surface of another (behind the nearest surface vertex's normal)
            int Group(int bone) => bone is Skin.Chest or Skin.Abd or Skin.Pelvis or Skin.Neck ? 0 : bone == Skin.Head ? 1
                : bone is Skin.LUp or Skin.LFore || (bone >= Skin.LHand && bone < Skin.RHand) ? 2
                : bone is Skin.RUp or Skin.RFore || (bone >= Skin.RHand && bone < Skin.LFoot) ? 3
                : bone is Skin.LThigh or Skin.LShin or Skin.LFoot ? 4 : 5;
            string[] gname = { "trunk", "head", "L arm", "R arm", "L leg", "R leg" };
            var oldFold = Anim.Relaxed(1.3f); oldFold.LShP = 26; oldFold.LShR = 6; oldFold.LShY = 62; oldFold.LElb = 72; oldFold.RShP = 30; oldFold.RShR = 6; oldFold.RShY = 66; oldFold.RElb = 68; oldFold.LOpen = oldFold.ROpen = 0.8f;
            oldFold.LHipR = 10; oldFold.RHipR = 10; oldFold.HeadP = -6; oldFold.LeanF = -3;
            var cases = new List<(string n, Pose p, Look l)>();
            foreach (var (ln, lk0) in new[] { ("vicky", Looks.Vicky()), ("hero", Looks.Hero()), ("brawler", Looks.Gang(EKind.Brawler, 23)), ("thug", Looks.Gang(EKind.Thug, 1)) })
            {
                cases.Add(($"{ln} folded (old)", oldFold, lk0));
                cases.Add(($"{ln} folded", Anim.ArmsCrossed(1.3f), lk0));
                for (int v = 0; v < 4; v++) cases.Add(($"{ln} taunt{v}", Anim.Taunt(1.3f, v), lk0));
                cases.Add(($"{ln} clap together", Anim.Taunt(MathF.PI / 2 / 7.5f, 2), lk0)); cases.Add(($"{ln} clap apart", Anim.Taunt(3 * MathF.PI / 2 / 7.5f, 2), lk0));
                cases.Add(($"{ln} relaxed", Anim.Relaxed(1.3f), lk0));
                cases.Add(($"{ln} guard", Anim.ClipGuard(1.3f), lk0));
                cases.Add(($"{ln} block", Anim.Block(1.3f), lk0));
                cases.Add(($"{ln} brawl guard", Anim.Guard(1.3f), lk0));
                cases.Add(($"{ln} point", Anim.Point(1.3f), lk0));
                cases.Add(($"{ln} victory", Anim.Victory(1.3f), lk0));
            }
            var bb = new Matrix4x4[Skin.BoneCount];
            foreach (var (cn, p0, lk) in cases)
            {
                var pz = p0; pz.Upright = 1;
                Rig.Measure(pz, lk, bb);
                var sk = Skin.Get(lk);
                var (P, N, B, W) = sk.SkinnedAll(bb);
                if (P.Length == 0) { Console.WriteLine($"{cn}: no mesh"); continue; }
                int nv = P.Length;
                var gw = new float[nv, 6];
                for (int i = 0; i < nv; i++) for (int k = 0; k < 4; k++) if (W[i * 4 + k] > 0) gw[i, Group(B[i * 4 + k])] += W[i * 4 + k];
                // a spatial hash of each group's surface
                const float cell = 0.03f;
                var grid = new Dictionary<(int, int, int, int), List<int>>();
                (int, int, int) Cell(Vector3 v) => ((int)MathF.Floor(v.X / cell), (int)MathF.Floor(v.Y / cell), (int)MathF.Floor(v.Z / cell));
                for (int i = 0; i < nv; i++) for (int g = 0; g < 6; g++) if (gw[i, g] >= 0.5f)
                {
                    var c = Cell(P[i]); var key = (g, c.Item1, c.Item2, c.Item3);
                    if (!grid.TryGetValue(key, out var lst)) grid[key] = lst = new List<int>(); lst.Add(i);
                }
                var report = new List<string>();
                for (int ga = 0; ga < 6; ga++) for (int gb = 0; gb < 6; gb++)
                {
                    if (ga == gb || (ga <= 1 && gb <= 1) || (ga >= 4 && gb == 0) || (ga == 0)) continue;   // limbs into everything else
                    int cnt = 0; float worst = 0; string where = "";
                    for (int i = 0; i < nv; i++)
                    {
                        if (gw[i, ga] < 0.98f) continue;                      // only vertices wholly of the part (no joint blends)
                        var c = Cell(P[i]); float bd = 9; int bj = -1;
                        for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                            if (grid.TryGetValue((gb, c.Item1 + dx, c.Item2 + dy, c.Item3 + dz), out var lst))
                                foreach (int j in lst) { float d = (P[j] - P[i]).LengthSquared(); if (d < bd) { bd = d; bj = j; } }
                        if (bj < 0) continue;
                        float depth = -Vector3.Dot(P[i] - P[bj], N[bj]);
                        if (depth > 0.004f && MathF.Sqrt(bd) < 0.045f)
                        {
                            cnt++;
                            if (depth > worst) { worst = depth; int db = 0; float dw = 0; for (int k = 0; k < 4; k++) if (W[i * 4 + k] > dw) { dw = W[i * 4 + k]; db = B[i * 4 + k]; } where = Skin.BoneNames[db]; }
                        }
                    }
                    if (cnt > 0) report.Add($"{gname[ga]}->{gname[gb]} {cnt} verts, deepest {worst * 100:0.0} cm ({where})");
                }
                var pcr = new PenCheck(lk, pz).Eval(pz);
                Console.WriteLine($"PEN {cn,-24}: past what cloth/flesh give: {(pcr.worst > 0 ? $"{pcr.worst * 100:0.0} cm {pcr.where}" : "none")}   raw: " + (report.Count == 0 ? "clear" : string.Join("; ", report)));
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("FOLD_SOLVE") != null)
        {   // arms folded across the chest, as people really stand: upper arms hanging close to the sides, a little
            // forward; the elbows bent past a right angle so the forearms lie across the lower chest, stacked - the
            // left (inner) one against the body with its hand tucked under the right upper arm, the right (outer) one
            // over it with its hand on the outside of the left upper arm, just above the elbow. Searched over both
            // arms' angles at once against those targets, with the forearms kept out of the chest and of each other.
            var lk = Looks.Vicky(); var b = new Matrix4x4[Skin.BoneCount];
            var basep = Anim.Relaxed(1.3f); basep.Upright = 1; basep.LHipR = 10; basep.RHipR = 10; basep.HeadP = -6; basep.LeanF = -3;
            basep.LOpen = 0.55f; basep.ROpen = 0.5f;
            Rig.Measure(basep, lk, b);
            var shL = b[Skin.LUp].Translation; var shR = b[Skin.RUp].Translation;
            float upLen = (b[Skin.LFore].Translation - shL).Length();
            var fwd = Vector3.UnitZ; var lft = Vector3.Normalize(shL - shR); lft.Y = 0; lft = Vector3.Normalize(lft);
            Console.WriteLine($"shL {shL} shR {shR} upper arm {upLen:0.000} left {lft}");
            var tshapes = new List<Rig.Shape>(); Rig.BodyShapes(b, 1, tshapes, new[] { Skin.Chest, Skin.Abd });
            float Front(float x, float y) { for (float z = 0.4f; z > -0.2f; z -= 0.002f) foreach (var sh in tshapes) if (Rig.Inside(sh, new Vector3(x, y, z), 0, out _) > 0) return z; return float.NaN; }
            foreach (float yy in new[] { 1.2f, 1.25f, 1.3f, 1.35f }) Console.WriteLine($"front y={yy}: " + string.Join(" ", new[] { -0.2f, -0.15f, -0.1f, 0f, 0.1f, 0.15f, 0.2f }.Select(xx => $"{xx}:{Front(xx, yy):0.000}")));
            float E(string n, float d) => float.Parse(Environment.GetEnvironmentVariable(n) ?? d.ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);
            // elbows forward of the chest, close in at its sides (the forearms must pass in front of it); the outer
            // (right) arm's a little higher and further forward so its forearm lies over the inner one
            var elL = shL + Vector3.Normalize(new Vector3(0, -E("FS_LD", 0.20f), E("FS_LF", 0.17f)) - lft * E("FS_LI", 0.02f)) * upLen;
            var elR = shR + Vector3.Normalize(new Vector3(0, -E("FS_RD", 0.18f), E("FS_RF", 0.20f)) + lft * E("FS_RI", 0.02f)) * upLen;
            var handL = elR + (shR - elR) * E("FS_AL", 0.2f) + lft * E("FS_TIN", 0.035f) - Vector3.UnitY * 0.02f - fwd * E("FS_TB", 0.01f);   // tucked in under the right upper arm, just above its elbow
            var handR = elL + (shL - elL) * E("FS_AR", 0.25f) + lft * E("FS_OUT", 0.05f) + fwd * E("FS_OF", 0.02f);                      // round the outside of the left upper arm
            var torso = new List<Rig.Shape>();
            float best = 99; float[] bv = null;
            float[] probe = { 0.2f, 0.4f, 0.6f, 0.8f, 1f }; float pen = E("FS_PEN", 3);
            float armR = E("FS_ARMR", 0.045f); float soft = E("FS_SOFT", 0.015f);   // soft tissue and cloth give a little where an arm presses in
            float yCross = shL.Y - E("FS_DROP", 0.22f);
            // a hand on (or under) the other upper arm: how far the palm's centre is from lying on that arm's skin,
            // between 15 % and 45 % of the way up from its elbow, on the given side of it
            float OnArm(Vector3 h, Vector3 sh, Vector3 el, Vector3 side, float gapWant)
            {
                var ax = sh - el; float L2 = ax.LengthSquared();
                float t = Math.Clamp(Vector3.Dot(h - el, ax) / L2, 0, 1);
                var cp = el + ax * t; var rad = h - cp; float d = rad.Length();
                float c = MathF.Abs(d - (armR + gapWant)) + 0.5f * (MathF.Max(0, 0.15f - t) + MathF.Max(0, t - 0.45f)) * MathF.Sqrt(L2);
                if (d > 1e-4f) c += 0.06f * MathF.Max(0, 0.5f - Vector3.Dot(rad / d, side));
                return c;
            }
            // on the real skinned mesh: the fingers rest on the arm and the clothes, not in them
            float mw = E("FS_MW", 0.5f);
            PenCheck[] meshChecks = Environment.GetEnvironmentVariable("FS_MESH") != null ? new[] { new PenCheck(lk, basep), new PenCheck(Looks.Gang(EKind.Brawler, 23), basep), new PenCheck(Looks.Hero(), basep) } : null;
            float Cost(float[] v)
            {
                var q = basep; q.LShP = v[0]; q.LShR = v[1]; q.LShY = v[2]; q.LElb = v[3]; q.RShP = v[4]; q.RShR = v[5]; q.RShY = v[6]; q.RElb = v[7];
                Rig.Measure(q, lk, b);
                var hL = Vector3.Transform(new Vector3(0, -0.07f, 0), b[Skin.LHand]); var eL = b[Skin.LFore].Translation; var sL = b[Skin.LUp].Translation;
                var hR = Vector3.Transform(new Vector3(0, -0.07f, 0), b[Skin.RHand]); var eR = b[Skin.RFore].Translation; var sR = b[Skin.RUp].Translation;
                float c = (hL - handL).Length() + (hR - handR).Length() + 0.7f * ((eL - elL).Length() + (eR - elR).Length());
                var fl = hL - eL; var fr = hR - eR;
                torso.Clear(); Rig.BodyShapes(b, 1, torso, new[] { Skin.Chest, Skin.Abd, Skin.Pelvis });
                var arms = new List<Rig.Shape>(); Rig.BodyShapes(b, 1, arms, new[] { Skin.LUp, Skin.RUp });
                foreach (var f in probe)
                {
                    var pl = eL + fl * f; var pr = eR + fr * f;
                    float rr = f >= 1 ? 0.02f : 0.035f;              // the hand may press into the clothes a little
                    foreach (var sh in torso) { c += pen * MathF.Max(0, Rig.Inside(sh, pr, rr, out _) - soft); c += pen * MathF.Max(0, Rig.Inside(sh, pl, rr, out _) - soft); }
                    if (f < 0.8f) foreach (var sh in arms) { c += pen * Rig.Inside(sh, pr, 0.035f, out _); c += pen * Rig.Inside(sh, pl, 0.035f, out _); }
                    for (int j = 0; j < probe.Length; j++)
                    {
                        float dd = (pr - (eL + fl * probe[j])).Length(); if (dd < 0.07f) c += pen * (0.07f - dd);
                    }
                }
                // the upper arms hang beside the chest, not through it
                foreach (var f in new[] { 0.3f, 0.6f, 0.9f })
                    foreach (var sh in torso) { c += pen * Rig.Inside(sh, sL + (eL - sL) * f, 0.04f, out _); c += pen * Rig.Inside(sh, sR + (eR - sR) * f, 0.04f, out _); }
                // both forearms in front of the body; the right one in front of the left one
                c += 3 * (MathF.Max(0, 0.1f - (eL.Z + hL.Z) / 2) + MathF.Max(0, 0.1f - (eR.Z + hR.Z) / 2));
                c += 2 * MathF.Max(0, 0.04f - Vector3.Dot((eR + hR) / 2 - (eL + hL) / 2, fwd));
                if (meshChecks != null) foreach (var mc in meshChecks) { var r = mc.Eval(q); c += mw * (r.sum + 5 * r.worst); }
                return c;
            }
            // the shoulder's three angles are Euler angles (pitch, then a turn about the vertical, then abduction), so
            // turning the upper arm about its own length takes all three together: search them widely, from many
            // random starts, then refine
            var rnd = new Random(7);
            float[] lo = { -30, -40, -180, 40 }, hi = { 130, 110, 180, 155 };
            float[] Rand() { var v = new float[8]; for (int k = 0; k < 8; k++) v[k] = lo[k % 4] + (float)rnd.NextDouble() * (hi[k % 4] - lo[k % 4]); return v; }
            float[] Refine(float[] v0, ref float c0)
            {
                var v = v0;
                for (float step = 16; step >= 0.5f; step /= 2)
                    for (int it = 0; it < 40; it++)
                    {
                        bool imp = false;
                        for (int k = 0; k < 8; k++) foreach (float sg in new[] { 1f, -1f })
                        { var w = (float[])v.Clone(); w[k] = Math.Clamp(w[k] + sg * step, lo[k % 4], hi[k % 4]); float c = Cost(w); if (c < c0) { c0 = c; v = w; imp = true; } }
                        if (!imp) break;
                    }
                return v;
            }
            if (meshChecks != null)
            {   // from the solved pose: the least change that lifts the hands onto the surfaces
                var a0 = Anim.ArmsCrossed(1.3f); bv = new[] { a0.LShP, a0.LShR, a0.LShY, a0.LElb, a0.RShP, a0.RShR, a0.RShY, a0.RElb };
                best = Cost(bv); Console.WriteLine($"mesh start {best:0.000}");
                bv = Refine(bv, ref best);
                if (Environment.GetEnvironmentVariable("FS_MESH_RESTART") != null)
                {
                    var st = new List<(float c, float[] v)>();
                    for (int i = 0; i < 2500; i++) { var v = Rand(); st.Add((Cost(v), v)); }
                    foreach (var (c0, v0) in st.OrderBy(q => q.c).Take(8))
                    {
                        float c = c0; var v = Refine(v0, ref c);
                        Console.WriteLine($"  mstart {c0:0.000} -> {c:0.000}: {string.Join(' ', v.Select(x => x.ToString("0.0")))}");
                        if (c < best) { best = c; bv = v; }
                    }
                }
                foreach (var mc in meshChecks) { var q = basep; q.LShP = bv[0]; q.LShR = bv[1]; q.LShY = bv[2]; q.LElb = bv[3]; q.RShP = bv[4]; q.RShR = bv[5]; q.RShY = bv[6]; q.RElb = bv[7]; var r = mc.Eval(q); Console.WriteLine($"  mesh {r.worst * 100:0.0} cm {r.where}"); }
            }
            var starts = new List<(float c, float[] v)>();
            if (meshChecks == null) {
            for (int i = 0; i < 3000; i++) { var v = Rand(); starts.Add((Cost(v), v)); }
            foreach (var (c0, v0) in starts.OrderBy(q => q.c).Take(12))
            {
                float c = c0; var v = Refine(v0, ref c);
                Console.WriteLine($"  start {c0:0.000} -> {c:0.000}: {string.Join(' ', v.Select(x => x.ToString("0.0")))}");
                if (c < best) { best = c; bv = v; }
            }
            }
            Cost(bv);
            var hL2 = Vector3.Transform(new Vector3(0, -0.07f, 0), b[Skin.LHand]); var hR2 = Vector3.Transform(new Vector3(0, -0.07f, 0), b[Skin.RHand]);
            Console.WriteLine($"targets: elL {elL} elR {elR} handL {handL} handR {handR}\n got: elL {b[Skin.LFore].Translation} elR {b[Skin.RFore].Translation} hL {hL2} hR {hR2}");
            Console.WriteLine($"FOLD SOLVE cost {best:0.000}: L {bv[0]:0.0} {bv[1]:0.0} {bv[2]:0.0} {bv[3]:0.0}  R {bv[4]:0.0} {bv[5]:0.0} {bv[6]:0.0} {bv[7]:0.0}");
            {
                var env = new Env { SkyTop = U.C(70, 72, 80), SkyBottom = U.C(40, 40, 46), SunDir = new Vector3(0.3f, -0.8f, -0.5f), SunCol = U.C(255, 245, 235), SunPower = 1f,
                    AmbSky = U.C(150, 150, 165), AmbGround = U.C(70, 64, 60), Fog = U.C(40, 40, 46), FogDensity = 0.001f };
                var q = basep; q.LShP = bv[0]; q.LShR = bv[1]; q.LShY = bv[2]; q.LElb = bv[3]; q.RShP = bv[4]; q.RShR = bv[5]; q.RShY = bv[6]; q.RElb = bv[7];
                var dirs = new[] { new Vector3(0, 0.15f, 1), new Vector3(0.7f, 0.2f, 0.7f), new Vector3(1, 0.1f, 0), new Vector3(0.05f, 1f, 0.35f) };
                for (int vi = 0; vi < dirs.Length; vi++)
                {
                    var tgt = new Vector3(0, 1.3f, 0.1f);
                    var cam = new Camera3D(tgt + Vector3.Normalize(dirs[vi]) * 1.6f, tgt, vi == 3 ? Vector3.UnitZ : Vector3.UnitY, 40, CameraProjection.Perspective);
                    BeginDrawing(); Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
                    Rig.Draw(Vector3.Zero, 0, q, lk, 1, 0); EndMode3D();
                    Save(dir, $"fold_{vi}.png"); EndDrawing();
                }
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("GUARD_TEST") != null)
        {   // the guard and the block (and the brawler's guard), front / three-quarter / side / top, close
            var env = new Env { SkyTop = U.C(70, 72, 80), SkyBottom = U.C(40, 40, 46), SunDir = new Vector3(0.3f, -0.8f, -0.5f), SunCol = U.C(255, 245, 235), SunPower = 1f,
                AmbSky = U.C(150, 150, 165), AmbGround = U.C(70, 64, 60), Fog = U.C(40, 40, 46), FogDensity = 0.001f };
            var poses = new (string n, Pose p, Look l)[] { ("guard", Anim.ClipGuard(1.3f), Looks.Hero()), ("block", Anim.Block(1.3f), Looks.Hero()), ("brawler", Anim.Guard(1.3f), Looks.Gang(EKind.Brawler, 4)),
                ("shell", Anim.React(Anim.ClipGuard(1.3f), Zone.Head, new Vector3(1, 0, 0.3f), 0.8f, false, false, 0.4f, 0.6f), Looks.Hero()),
                ("overhead", Anim.React(Anim.ClipGuard(1.3f), Zone.Head, new Vector3(1, 0, 0.3f), 0.8f, true, false, 0.4f, 0.6f), Looks.Hero()),
                ("folded", Anim.ArmsCrossed(1.3f), Looks.Vicky()), ("foldbrawler", Anim.ArmsCrossed(1.3f), Looks.Gang(EKind.Brawler, 23)),
                ("foldhero", Anim.ArmsCrossed(1.3f), Looks.Hero()), ("foldgloat", Anim.Taunt(1.3f, 1), Looks.Vicky()) };
            if (Environment.GetEnvironmentVariable("GUARD_ONLY") is { } only) poses = poses.Where(q => q.n == only).ToArray();
            var dirs = new[] { new Vector3(0, 0.15f, 1), new Vector3(0.7f, 0.2f, 0.7f), new Vector3(1, 0.1f, 0), new Vector3(0.05f, 1f, 0.35f) };
            foreach (var (n, p0, lk) in poses)
                for (int vi = 0; vi < dirs.Length; vi++)
                {
                    var p = p0; p.Upright = 1;
                    var tgt = new Vector3(0, 1.3f, 0.1f);
                    var cam = new Camera3D(tgt + Vector3.Normalize(dirs[vi]) * 1.9f, tgt, vi == 3 ? Vector3.UnitZ : Vector3.UnitY, 40, CameraProjection.Perspective);
                    BeginDrawing(); Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
                    Rig.Draw(Vector3.Zero, 0, p, lk, 1, 0); EndMode3D();
                    Save(dir, $"guard_{n}_{vi}.png"); EndDrawing();
                }
            return;
        }
        if (Environment.GetEnvironmentVariable("NECK_TEST") != null)
        {
            var env = new Env { SkyTop = U.C(70, 72, 80), SkyBottom = U.C(40, 40, 46), SunDir = new Vector3(0.3f, -0.8f, -0.5f), SunCol = U.C(255, 245, 235), SunPower = 1f,
                AmbSky = U.C(150, 150, 165), AmbGround = U.C(70, 64, 60), Fog = U.C(40, 40, 46), FogDensity = 0.001f };
            var looks = new[] { Looks.Hero(), Looks.Gang(EKind.Thug, 1), Looks.Gang(EKind.Brawler, 4), Looks.Master(), Looks.Vicky(), Looks.Gang(EKind.Runner, 2) };
            for (int li = 0; li < looks.Length; li++)
                for (int vi = 0; vi < 2; vi++)
                {
                    var tgt = new Vector3(0, 1.55f, 0);
                    var d = vi == 0 ? new Vector3(0, 0.1f, 1) : new Vector3(0.8f, 0.15f, 0.6f);
                    var cam = new Camera3D(tgt + Vector3.Normalize(d) * 0.95f, tgt, Vector3.UnitY, 40, CameraProjection.Perspective);
                    BeginDrawing(); Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
                    Rig.Draw(Vector3.Zero, 0, Anim.Relaxed(0), looks[li], 1, 0); EndMode3D();
                    Save(dir, $"neck_{li}{vi}.png"); EndDrawing();
                }
            return;
        }
        if (Environment.GetEnvironmentVariable("FEET_TEST") != null)
        {
            var env = new Env { SkyTop = U.C(70, 72, 80), SkyBottom = U.C(40, 40, 46), SunDir = new Vector3(0.3f, -0.8f, -0.5f), SunCol = U.C(255, 245, 235), SunPower = 1f,
                AmbSky = U.C(150, 150, 165), AmbGround = U.C(70, 64, 60), Fog = U.C(40, 40, 46), FogDensity = 0.001f };
            for (int fi = 0; fi < 4; fi++)
            {
                var look = Looks.Hero(); look.Feet = fi;
                var pose = Anim.Relaxed(0); pose.LHipR = 8; pose.RHipR = 8;
                var dirs = new[] { new Vector3(0.9f, 0.5f, 0.6f), new Vector3(-0.2f, 0.4f, 1f), new Vector3(-1f, 0.3f, -0.4f) };
                for (int vi = 0; vi < 3; vi++)
                {
                    var tgt = new Vector3(0.12f, 0.05f, 0.06f);
                    var cam = new Camera3D(tgt + Vector3.Normalize(dirs[vi]) * 0.55f, tgt, Vector3.UnitY, 40, CameraProjection.Perspective);
                    BeginDrawing(); Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
                    Gfx.Box(new Vector3(0, -0.01f, 0), new Vector3(2, 0.02f, 2), U.C(90, 90, 95));
                    Rig.Draw(Vector3.Zero, 0, pose, look, 1, 0); EndMode3D();
                    Save(dir, $"feet_{fi}{vi}.png"); EndDrawing();
                }
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("HAND_TEST") != null)
        {
            // close-ups of the right hand: open, relaxed, fist - from the back, the palm side and the thumb side
            var env = new Env { SkyTop = U.C(70, 72, 80), SkyBottom = U.C(40, 40, 46), SunDir = new Vector3(0.3f, -0.8f, -0.5f), SunCol = U.C(255, 245, 235), SunPower = 1f,
                AmbSky = U.C(150, 150, 165), AmbGround = U.C(70, 64, 60), Fog = U.C(40, 40, 46), FogDensity = 0.001f };
            var look = Looks.Hero();
            float[] opens = { 1f, 0.5f, 0f };
            for (int oi = 0; oi < 3; oi++)
            {
                var pose = Anim.Relaxed(0); pose.RShP = 75; pose.RElb = 15; pose.RShY = 0; pose.RShR = 10; pose.ROpen = opens[oi];
                for (int vi = 0; vi < 3; vi++)
                {
                    BeginDrawing(); Sky(env);
                    var skin = Skin.Get(look);
                    var cam0 = new Camera3D(new Vector3(0, 1.5f, 2), new Vector3(0, 1.3f, 0), Vector3.UnitY, 30, CameraProjection.Perspective);
                    BeginMode3D(cam0); Gfx.Apply(env, cam0.Position); Gfx.BindShadows(false); Rig.Draw(Vector3.Zero, 0, pose, look, 1, 0); EndMode3D();
                    var hw = skin.World[Skin.RHand];
                    var hp = new Vector3(hw.M41, hw.M42, hw.M43) + new Vector3(hw.M21, hw.M22, hw.M23) * -0.07f;
                    var dirs = new[] { new Vector3(-0.2f, 1f, 0.3f), new Vector3(0.4f, -0.9f, 0.4f), new Vector3(-1f, 0.2f, 0.4f) };
                    var cam = new Camera3D(hp + Vector3.Normalize(dirs[vi]) * 0.32f, hp, Vector3.UnitY, 40, CameraProjection.Perspective);
                    if (vi == 0) cam.Up = Vector3.UnitZ;
                    Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
                    Rig.Draw(Vector3.Zero, 0, pose, look, 1, 0); EndMode3D();
                    Save(dir, $"hand_{oi}{vi}.png"); EndDrawing();
                }
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("STICK_SEARCH") is string which0)
        {
            // grip beside the head (to his right), stick back over the shoulder: search the right arm's angles
            var look = Looks.Gang(EKind.Stick, 3);
            var bones = new Matrix4x4[Skin.BoneCount];
            var shapes = new List<Rig.Shape>();
            bool windup = which0 == "windup";
            var want = Vector3.Normalize(windup ? new Vector3(-0.15f, 0.15f, -1f) : new Vector3(-0.2f, 0.75f, -0.65f));
            var results = new List<(float score, string desc)>();
            for (float shp = 30; shp <= 170; shp += 10)
                for (float shr = 10; shr <= 110; shr += 10)
                    for (float shy = -50; shy <= 70; shy += 10)
                        for (float elb = 50; elb <= 150; elb += 10)
                        {
                            var p = Anim.ClipGuard(0); Anim.FadeClip(ref p, Part.RArm, 0);
                            p.RShP = shp; p.RShR = shr; p.RShY = shy; p.RElb = elb;
                            Rig.Measure(p, look, bones);
                            shapes.Clear(); Rig.BodyShapes(bones, 1, shapes, true);
                            var head = shapes.First(x => x.Bone == Skin.Head);
                            var item = Matrix4x4.CreateRotationX(Rig.GripTilt * MathF.PI / 180) * Matrix4x4.CreateTranslation(Rig.GripAxis.X, Rig.GripAxis.Y, Rig.GripAxis.Z) * bones[Skin.RHand];
                            var grip = Vector3.Transform(Vector3.Zero, item);
                            var sdir = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, item));
                            var rel = grip - head.C;                    // +X is his left: the right side is -X
                            float pen = 0;
                            for (float z = -0.25f; z <= 1.3f; z += 0.025f)
                            {
                                if (MathF.Abs(z) < 0.06f) continue;
                                var pt = grip + sdir * z;
                                foreach (var sh in shapes) pen = MathF.Max(pen, Rig.Inside(sh, pt, 0.016f, out _));
                            }
                            // the gripping fist itself must not be inside his head or body
                            var fist = Vector3.Transform(new Vector3(0, -0.06f, 0), bones[Skin.RHand]);
                            float fpen = 0; foreach (var sh in shapes) fpen = MathF.Max(fpen, Rig.Inside(sh, fist, 0.045f, out _));
                            float score = Vector3.Dot(sdir, want) * 2
                                - MathF.Max(0, 0.21f - (-rel.X)) * 20                     // at least ~21 cm out to his right
                                - MathF.Max(0, MathF.Abs(rel.Y - (windup ? 0.08f : 0f)) - 0.08f) * 15   // about ear height
                                - MathF.Max(0, MathF.Abs(rel.Z + (windup ? 0.05f : 0f)) - 0.10f) * 15   // in line with the head
                                - pen * 60 - fpen * 60;
                            results.Add((score, $"{shp},{shr},{shy},{elb}: rel=({rel.X:0.00},{rel.Y:0.00},{rel.Z:0.00}) dir=({sdir.X:0.00},{sdir.Y:0.00},{sdir.Z:0.00}) stickPen={pen * 100:0.0}cm fistPen={fpen * 100:0.0}cm"));
                        }
            foreach (var r in results.OrderByDescending(r => r.score).Take(8)) Raylib.TraceLog(TraceLogLevel.Info, $"LASTBELL: grip {r.score:0.00} {r.desc}");
            return;
        }
        if (Environment.GetEnvironmentVariable("STICK_IK") != null) { StickIK.Run(); return; }
        if (Environment.GetEnvironmentVariable("SWING_TEST") != null) { SwingTest(dir); return; }
        if (Environment.GetEnvironmentVariable("STICK_TEST") != null)
        {
            var env = new Env { SkyTop = U.C(70, 72, 80), SkyBottom = U.C(40, 40, 46), SunDir = new Vector3(0.3f, -0.8f, -0.5f), SunCol = U.C(255, 245, 235), SunPower = 1f,
                AmbSky = U.C(150, 150, 165), AmbGround = U.C(70, 64, 60), Fog = U.C(40, 40, 46), FogDensity = 0.001f };
            var look = Looks.Gang(EKind.Stick, 3);
            var cand = new List<(Pose, string)>();
            {
                var p = Anim.ClipGuard(0);
                Anim.FadeClip(ref p, Part.RArm, 0);
                (p.RShP, p.RShR, p.RShY, p.RElb) = Enemy.StickReady; p.ROpen = 0;
                cand.Add((p, "ready"));
                if (Environment.GetEnvironmentVariable("STICK_W") is string sw)
                    foreach (var c in sw.Split(';'))
                    {
                        var v = c.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                        var q = Anim.ClipGuard(0); Anim.FadeClip(ref q, Part.RArm, 0);
                        q.RShP = v[0]; q.RShR = v[1]; q.RShY = v[2]; q.RElb = v[3]; q.ROpen = 0; cand.Add((q, c));
                    }
                var a = AttackDef.EStick;
                foreach (var (k, nm) in new[] { (0.5f, "wind-up"), (1f, "lifted"), (1.15f, "coming down"), (1.4f, "strike") })
                    cand.Add((Anim.Attack(a, a.Startup * k, 0, 0), nm));
            }
            foreach (var (view, nm) in new[] { (0.35f, "front"), (1.45f, "side"), (2.6f, "back") })
            {
                float sp = 1.5f, mid = (cand.Count - 1) * sp / 2;
                var tgt = new Vector3(mid, 1.1f, 0);
                var cam = new Camera3D(tgt + Vector3.Normalize(new Vector3(0, 0.15f, 1)) * (2 + cand.Count * 1.4f), tgt, Vector3.UnitY, 32, CameraProjection.Perspective);
                BeginDrawing(); Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
                Gfx.Box(new Vector3(mid, -0.01f, 0), new Vector3(cand.Count * sp + 2, 0.02f, 4), U.C(90, 90, 95));
                for (int i = 0; i < cand.Count; i++)
                {
                    DrawActor(new Actor { Pos = new Vector3(i * sp, 0, 0), Yaw = view, Pose = cand[i].Item1, Look = look, Scale = 1, Held = ItemKind.Lathi });
                    if (nm == "front") Raylib.TraceLog(TraceLogLevel.Info, $"LASTBELL: lathi {cand[i].Item2}: into the body {Rig.HeldPenBefore * 100:0} cm before, {Rig.HeldPenAfter * 100:0.0} cm after");
                }
                for (int i = 0; i < 4; i++) DrawActor(new Actor { Pos = new Vector3(i * sp * 1.2f, 0, -3.2f), Yaw = view, Pose = Anim.Taunt(1.3f + i * 0.4f, i), Look = Looks.Gang(EKind.Thug, 2 + i), Scale = 1 });
                EndMode3D();
                for (int i = 0; i < cand.Count; i++) { var sc = Gfx.WorldToScreen(new Vector3(i * sp, 2.3f, 0), cam); Txt(cand[i].Item2, (int)sc.X, (int)sc.Y, 16, Color.White, true); }
                Save(dir, $"stick_{nm}.png"); EndDrawing();
            }
            // close-ups of the gripping hand from four sides
            {
                var p = cand[0].Item1;
                var hb = new Matrix4x4[Skin.BoneCount];
                var at = new Vector3(0, 0, 30);
                Rig.Measure(p, look, hb);
                var hand = Vector3.Transform(new Vector3(Rig.GripAxis.X, Rig.GripAxis.Y, 0), hb[Skin.RHand]) + at;
                var dirs = new[] { new Vector3(-1, 0.2f, 0.3f), new Vector3(1, 0.3f, 0.2f), new Vector3(0, 0.4f, 1), new Vector3(0.2f, 0.5f, -1) };
                for (int v = 0; v < 4; v++)
                {
                    var cam = new Camera3D(hand + Vector3.Normalize(dirs[v]) * 0.38f, hand, Vector3.UnitY, 40, CameraProjection.Perspective);
                    BeginDrawing(); Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
                    DrawActor(new Actor { Pos = at, Yaw = 0, Pose = p, Look = look, Scale = 1, Held = ItemKind.Lathi });
                    EndMode3D(); Save(dir, $"grip_{v}.png"); EndDrawing();
                }
            }
            // close-ups of the head and shoulders, from the front-left, front and front-right
            for (int i = 0; i < 5 && i < cand.Count; i++)
                for (int v = 0; v < 3; v++)
                {
                    var head = new Vector3(i * 4f, 1.5f, 20);
                    var dirv = new[] { new Vector3(-0.8f, 0.1f, 1), new Vector3(0, 0.1f, 1), new Vector3(0.8f, 0.1f, 1) }[v];
                    var cam = new Camera3D(head + Vector3.Normalize(dirv) * 1.3f, head, Vector3.UnitY, 40, CameraProjection.Perspective);
                    BeginDrawing(); Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
                    DrawActor(new Actor { Pos = new Vector3(i * 4f, 0, 20), Yaw = 0.35f, Pose = cand[i].Item1, Look = look, Scale = 1, Held = ItemKind.Lathi });
                    EndMode3D(); Txt(cand[i].Item2 + $"  into body before {Rig.HeldPenBefore * 100:0.0} cm, after {Rig.HeldPenAfter * 100:0.0} cm", 12, 12, 20, Color.White);
                    Save(dir, $"stickface_{i}{v}.png"); EndDrawing();
                }
            return;
        }
        if (Environment.GetEnvironmentVariable("CLIP_TEST") is string which)
        {
            // contact sheets of the motion-captured clips (and the game's moves built on them) on the game body
            var env = new Env { SkyTop = U.C(70, 72, 80), SkyBottom = U.C(40, 40, 46), SunDir = new Vector3(0.3f, -0.8f, -0.5f), SunCol = U.C(255, 245, 235), SunPower = 1f,
                AmbSky = U.C(150, 150, 165), AmbGround = U.C(70, 64, 60), Fog = U.C(40, 40, 46), FogDensity = 0.001f };
            var look = Looks.Hero();
            foreach (var f in typeof(AttackDef).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                if (f.GetValue(null) is AttackDef ad) Clips.Contact(ad, out _);
            void Sheet(string name, (Pose p, string label)[] cells, float yaw, float sp = 1.25f)
            {
                float mid = (cells.Length - 1) * sp / 2;
                var tgt = new Vector3(mid, 0.9f, 0);
                var cam = new Camera3D(tgt + Vector3.Normalize(new Vector3(0, 0.12f, 1)) * (1.8f + cells.Length * 1.25f), tgt, Vector3.UnitY, 32, CameraProjection.Perspective);
                BeginDrawing(); Sky(env); BeginMode3D(cam); Gfx.Apply(env, cam.Position); Gfx.BindShadows(false);
                Gfx.Box(new Vector3(mid, -0.01f, 0), new Vector3(cells.Length * sp + 2, 0.02f, 4), U.C(90, 90, 95));
                for (int i = 0; i < cells.Length; i++) Rig.Draw(new Vector3(i * sp, 0, 0), yaw, cells[i].p, look, 1, 0);
                EndMode3D();
                for (int i = 0; i < cells.Length; i++)
                {
                    var sc = Gfx.WorldToScreen(new Vector3(i * sp, 2.05f, 0), cam);
                    Txt(cells[i].label, (int)sc.X, (int)sc.Y, 18, Color.White, true);
                }
                Txt(name, 20, 16, 26, U.C(255, 220, 150));
                Save(dir, $"clip_{name}.png"); EndDrawing();
            }
            float front = 0.35f, side = 1.45f;
            var names = which == "all" ? new[] { "Punch_Combo", "Cross_Punch", "Hook_Punch", "Uppercut", "Mma_Kick", "Elbow_Punching", "Flip_Kick", "Throw_Object",
                "Taking_Punch", "Hit_To_Body", "Stunned", "Crouch_To_Stand", "Walking", "Walking_Backwards", "Roll_Kicking" } : which.Split(',');
            foreach (var n in names)
            {
                var c = Clips.Get(n);
                if (c == null) continue;
                int k = 7;
                var cells = Enumerable.Range(0, k).Select(i => { int f = (int)MathF.Round(i * (c.Frames - 1) / (float)(k - 1)); return (Anim.WithClip(default, c, f / c.Fps, 1), "f" + f); }).ToArray();
                Sheet(n, cells, front);
                Sheet(n + "_side", cells, side);
            }
            // the game's own poses built on the captures
            var game = new List<(Pose, string)> { (Anim.ClipGuard(0), "guard"), (Anim.HitClip(Zone.Head, 0.15f), "hit head"), (Anim.HitClip(Zone.Body, 0.2f), "hit body") };
            foreach (var a in new[] { AttackDef.Jab, AttackDef.Cross, AttackDef.Hook, AttackDef.Uppercut, AttackDef.FrontKick })
                game.Add((Anim.Attack(a, a.Startup + a.Active * 0.5f, 0, 0), a.Name));
            Sheet("game_moves", game.ToArray(), front);
            Sheet("game_moves_side", game.ToArray(), side);
            foreach (var (nm, lp) in new[] { ("on back", Anim.Down(0, false)), ("on back KO", Anim.Down(0, true)), ("face down", Anim.DownFront(0, false)), ("face down KO", Anim.DownFront(0, true)) })
            {
                var q = lp; q.Bob += Rig.GroundOffset(q, look);
                Raylib.TraceLog(TraceLogLevel.Info, $"LASTBELL: lying {nm}: " + Rig.FloorReport(q, look));
            }
            var slips = new List<(Pose, string)>();
            foreach (var (dv, nm) in new[] { (new Vector2(1, 0), "slip right"), (new Vector2(-1, 0), "slip left"), (new Vector2(0, -1), "step back") })
                foreach (var k in new[] { 0.25f, 0.5f })
                    slips.Add((Anim.Slip(Anim.ClipGuard(0), k, dv), $"{nm} {k:0.00}"));
            Sheet("game_slip", slips.ToArray(), front);
            // each defence at its deepest point, then the counter that follows from it, at contact
            foreach (var dk in Enum.GetValues<DodgeKind>())
            {
                var c = Defence.Counter(dk);
                var cells = new (Pose, string)[]
                {
                    (Anim.ClipGuard(0), "guard"),
                    (Anim.Defend(Anim.ClipGuard(0), 0.3f, dk), Defence.Name(dk)),
                    (Anim.Defend(Anim.ClipGuard(0), 0.55f, dk), dk.ToString()),
                    (Pose.Lerp(Anim.Defend(Anim.ClipGuard(0), 0.55f, dk), Anim.Attack(c, c.Startup * 0.5f, 0, 0), U.EaseInOut(0.5f / 0.6f)), "counter: " + c.Name),
                    (Anim.Attack(c, c.Startup + c.Active * 0.5f, 0, 0), c.Name + " lands"),
                };
                Sheet("defence_" + dk, cells, side);
            }
            var down = Anim.Down(0, false);
            var rise = Enumerable.Range(0, 7).Select(i => { float tt = i * Anim.RiseTimeFor(-1) / 6; return (Anim.Rise(down, tt, -1, 0), $"{tt:0.00}s"); }).ToArray();
            Sheet("game_getup", rise, side);
            var downF = Anim.DownFront(0, false);
            rise = Enumerable.Range(0, 7).Select(i => { float tt = i * Anim.RiseTimeFor(1) / 6; return (Anim.Rise(downF, tt, 1, 0), $"{tt:0.00}s"); }).ToArray();
            Sheet("game_getup_front", rise, side);
            // falls: the pendulum fall played through at fixed steps (back / KO / front)
            foreach (var (nm, sign, ko, v0) in new[] { ("fall_back", -1, false, 0.6f), ("fall_ko", -1, true, 0.3f), ("fall_front", 1, false, 0.6f) })
            {
                var cells = new List<(Pose, string)>();
                float th = 0.07f, w = v0, tt = 0, buck = 0, next = 0;
                var from = Anim.ClipGuard(0);
                while (th < 1.45f && tt < 3)
                {
                    Pose At() { var fp = Anim.Fall(from, th, sign, ko, buck, tt, 1); fp.RootZ += sign * Rig.HipH * MathF.Sin(MathF.Min(th, 1.45f)) * (1 - 0.25f * buck); return fp; }
                    if (tt >= next) { cells.Add((At(), $"{tt:0.00}s")); next += 0.12f; }
                    float dt = 1 / 120f; buck = MathF.Min(1, buck + dt / (ko ? 0.3f : 0.45f));
                    float L = 2f / 3f * 1.78f * (1 - (ko ? 0.28f : 0.18f) * buck);
                    w += 9.81f / L * MathF.Sin(th) * dt; th += w * dt; tt += dt;
                }
                var last = Anim.Fall(from, th, sign, ko, buck, tt, 1); last.RootZ += sign * Rig.HipH * MathF.Sin(MathF.Min(th, 1.45f)) * (1 - 0.25f * buck);
                cells.Add((last, $"{tt:0.00}s hit"));
                Sheet(nm, cells.ToArray(), side, 1.45f);
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("SEE_TEST") is string mode)
        {
            var a = Arenas.Warehouse();
            var thug = Looks.Gang(EKind.Thug, 5);
            var p0 = new Vector3(-4.6f, 0, -1.8f);
            var cam = new Camera3D(p0 + new Vector3(1.0f, 1.5f, 2.4f), p0 + new Vector3(0, 1.2f, 0), Vector3.UnitY, 40, CameraProjection.Perspective);
            if (Gfx.BeginShadowPass(a.Env, Vector3.Zero, 38)) { a.DrawProps(t, cam.Position, false); Rig.Draw(p0, 0.3f, Anim.Hit(0.5f), thug, 1, 0); Gfx.EndShadowPass(); }
            BeginDrawing(); Sky(a.Env); BeginMode3D(cam); Gfx.Apply(a.Env, cam.Position); Gfx.BindShadows(mode != "noshadow");
            a.DrawFloor(); a.DrawProps(t, cam.Position);
            Rig.Draw(p0, 0.3f, Anim.Hit(0.5f), thug, 1, mode == "flash" ? 0.4f : mode == "flash1" ? 1f : 0);
            EndMode3D(); Save(dir, "see_" + mode + ".png"); EndDrawing();
            return;
        }

        // ------------------------------------------------------------ characters
        if (Environment.GetEnvironmentVariable("GALLERY_SKIP_LINEUP") == null)
        {
            var env = new Env
            {
                SkyTop = U.C(18, 18, 26), SkyBottom = U.C(62, 46, 52), SunDir = new Vector3(0.35f, -0.65f, -0.75f), SunCol = U.C(255, 240, 225), SunPower = 0.95f,
                AmbSky = U.C(120, 120, 145), AmbGround = U.C(60, 52, 48), Fog = U.C(30, 26, 34), FogDensity = 0.012f
            };
            env.Lights.Add(new PLight(new Vector3(-6, 2.5f, -2.5f), 9, U.C(255, 80, 60), 0.9f));
            env.Lights.Add(new PLight(new Vector3(6, 2.5f, -2.5f), 9, U.C(80, 140, 255), 0.9f));

            var guard = Anim.Guard(t);
            var stickPose = Anim.Guard(t); stickPose.RShP = 60; stickPose.RElb = 70;
            var cast = new List<Actor>
            {
                new() { Look = Looks.Hero(), Pose = guard, Label = "ARJUN", Sub = "the hero" },
                new() { Look = Looks.Kabir(), Pose = Anim.Relaxed(t), Label = "KABIR", Sub = "his friend" },
                new() { Look = Looks.Gang(EKind.Thug, 1), Pose = Anim.Taunt(t + 0.2f), Label = "THUG", Sub = "gang foot soldier" },
                new() { Look = Looks.Gang(EKind.Runner, 2), Pose = Anim.Guard(t + 0.7f), Label = "CHAIN-SNATCHER", Sub = "fast, weak" },
                new() { Look = Looks.Gang(EKind.Stick, 3), Pose = stickPose, Held = ItemKind.Lathi, Label = "LATHI-WALA", Sub = "armed, long reach" },
                new() { Look = Looks.Gang(EKind.Brawler, 4), Pose = Anim.MasterIdle(t), Scale = 1.12f, Label = "PEHLWAN", Sub = "heavy, shrugs off jabs" },
                new() { Look = Looks.Vicky(), Pose = Anim.ArmsCrossed(t), Label = "VICKY", Sub = "the rowdy" },
                new() { Look = Looks.Master(), Pose = Anim.MasterIdle(t), Scale = 1.34f, Label = "THE MASTER", Sub = "arrives when time runs out" },
            };
            float spacing = 1.45f;
            for (int i = 0; i < cast.Count; i++)
            {
                var c = cast[i];
                if (c.Scale == 0) c.Scale = 1;
                float x = (i - (cast.Count - 1) / 2f) * spacing + (i == cast.Count - 1 ? 0.35f : 0);
                c.Pos = new Vector3(x, 0, MathF.Abs(x) * 0.18f);
                c.Yaw = -x * 0.05f;
                cast[i] = c;
            }
            var cam = new Camera3D(new Vector3(0, 1.9f, 9.6f), new Vector3(0, 1.05f, 0), Vector3.UnitY, 46, CameraProjection.Perspective);
            if (Gfx.BeginShadowPass(env, Vector3.Zero, 16)) { foreach (var c in cast) DrawActor(c); Gfx.EndShadowPass(); }
            BeginDrawing();
            Sky(env);
            BeginMode3D(cam);
            Gfx.Apply(env, cam.Position);
            Gfx.BindShadows(true);
            Gfx.Surf(Gfx.Concrete);
            Gfx.Box(new Vector3(0, -0.5f, 0), new Vector3(60, 1, 60), U.C(78, 74, 76));
            Gfx.Surf(Gfx.Plain);
            foreach (var c in cast) DrawActor(c);
            EndMode3D();
            Txt("LAST BELL  -  CHARACTER DESIGNS", 40, 30, 40, U.C(255, 210, 80));
            Txt("Rigged base body + Blender-built wardrobe, skinned in real time (raylib + C#)", 40, 78, 20, U.C(220, 220, 220));
            foreach (var c in cast)
            {
                var sp = Gfx.WorldToScreen(c.Pos + new Vector3(0, -0.05f, 0.4f), cam);
                Txt(c.Label, (int)sp.X, (int)sp.Y + 14, 20, U.C(255, 220, 120), true);
                Txt(c.Sub, (int)sp.X, (int)sp.Y + 38, 14, U.C(210, 210, 210), true);
            }
            Save(dir, "01_characters.png");
            EndDrawing();
        }

        // ------------------------------------------------------------ close-up: faces & hands
        {
            var env = new Env
            {
                SkyTop = U.C(24, 22, 30), SkyBottom = U.C(70, 52, 56), SunDir = new Vector3(0.45f, -0.55f, -0.7f), SunCol = U.C(255, 238, 220), SunPower = 1.0f,
                AmbSky = U.C(125, 125, 150), AmbGround = U.C(70, 60, 55), Fog = U.C(30, 26, 34), FogDensity = 0.01f
            };
            env.Lights.Add(new PLight(new Vector3(-2.5f, 2.2f, -1.2f), 6, U.C(255, 90, 60), 1.0f));
            var g = Anim.Guard(t);
            var open = Anim.Relaxed(t); open.RShP = 60; open.RElb = 70; open.RShY = 20; open.ROpen = 1; open.LShP = 58; open.LElb = 88; open.LShY = 25; open.LOpen = 0.35f;
            var cast = new List<Actor>
            {
                new() { Pos = new Vector3(-0.55f, 0, 0), Yaw = 0.25f, Look = Looks.Hero(), Pose = g, Scale = 1 },
                new() { Pos = new Vector3(0.6f, 0, -0.2f), Yaw = -0.3f, Look = Looks.Vicky(), Pose = open, Scale = 1 },
            };
            var cam = new Camera3D(new Vector3(0, 1.45f, 2.3f), new Vector3(0, 1.3f, 0), Vector3.UnitY, 40, CameraProjection.Perspective);
            if (Gfx.BeginShadowPass(env, Vector3.Zero, 6)) { foreach (var c in cast) DrawActor(c); Gfx.EndShadowPass(); }
            BeginDrawing();
            Sky(env);
            BeginMode3D(cam);
            Gfx.Apply(env, cam.Position);
            Gfx.BindShadows(Environment.GetEnvironmentVariable("NOSHADOW") == null);
            Gfx.Surf(Gfx.Concrete);
            Gfx.Box(new Vector3(0, -0.5f, 0), new Vector3(30, 1, 30), U.C(78, 74, 76));
            Gfx.Surf(Gfx.Plain);
            foreach (var c in cast) DrawActor(c);
            EndMode3D();
            Txt("CLOSE-UP  -  faces, five-finger hands, clenched fists", 40, 30, 32, U.C(255, 210, 80));
            if (Environment.GetEnvironmentVariable("SHADOW_DEBUG") != null) Gfx.DebugDrawShadowMap(1100, 400, 480);
            Save(dir, "09_closeup_hands_faces.png");
            EndDrawing();

            // feet
            var g2 = Anim.Guard(t);
            var walk = Anim.Locomote(Anim.Relaxed(t), 0.9f, 0.6f, false);
            var thug = Looks.Gang(EKind.Thug, 3); thug.Feet = 2;
            var run = Looks.Gang(EKind.Runner, 2);
            var feetCast = new List<Actor>
            {
                new() { Pos = new Vector3(-0.95f, 0, 0), Yaw = 0.5f, Look = Looks.Hero(), Pose = g2, Scale = 1, Label = "School shoes" },
                new() { Pos = new Vector3(-0.3f, 0, 0.1f), Yaw = -0.2f, Look = thug, Pose = walk, Scale = 1, Label = "Chappals" },
                new() { Pos = new Vector3(0.35f, 0, 0), Yaw = 0.3f, Look = run, Pose = Anim.Guard(t + 1), Scale = 1, Label = "Sneakers" },
                new() { Pos = new Vector3(1.1f, 0, -0.1f), Yaw = -0.4f, Look = Looks.Master(), Pose = Anim.MasterIdle(t), Scale = 1.3f, Label = "Juttis" },
            };
            var fcam = new Camera3D(new Vector3(0.05f, 0.55f, 1.75f), new Vector3(0.05f, 0.18f, 0), Vector3.UnitY, 44, CameraProjection.Perspective);
            if (Gfx.BeginShadowPass(env, Vector3.Zero, 6)) { foreach (var c in feetCast) DrawActor(c); Gfx.EndShadowPass(); }
            BeginDrawing();
            Sky(env);
            BeginMode3D(fcam);
            Gfx.Apply(env, fcam.Position);
            Gfx.BindShadows(true);
            Gfx.Surf(Gfx.Concrete);
            Gfx.Box(new Vector3(0, -0.5f, 0), new Vector3(30, 1, 30), U.C(78, 74, 76));
            Gfx.Surf(Gfx.Plain);
            foreach (var c in feetCast) DrawActor(c);
            EndMode3D();
            Txt("CLOSE-UP  -  feet: ankle joint keeps soles flat, real footwear", 40, 30, 32, U.C(255, 210, 80));
            foreach (var c in feetCast)
            {
                var sp = Gfx.WorldToScreen(c.Pos + new Vector3(0, 0, 0.3f), fcam);
                Txt(c.Label, (int)sp.X, Math.Min(GetScreenHeight() - 40, (int)sp.Y + 20), 22, Color.White, true);
            }
            Save(dir, "10_closeup_feet.png");
            EndDrawing();
        }

        // ------------------------------------------------------------ gait contact sheet
        {
            var env = new Env
            {
                SkyTop = U.C(24, 22, 30), SkyBottom = U.C(70, 60, 66), SunDir = new Vector3(0.3f, -0.8f, -0.5f), SunCol = U.C(255, 240, 225), SunPower = 0.95f,
                AmbSky = U.C(125, 125, 150), AmbGround = U.C(70, 60, 55), Fog = U.C(30, 26, 34), FogDensity = 0.005f
            };
            var rows = new (string label, float speed, bool combat, Vector3 dir)[]
            {
                ("WALK 1.6 m/s", 1.6f, false, Vector3.UnitX), ("JOG 4.0 m/s", 4.0f, false, Vector3.UnitX),
                ("SPRINT 6.3 m/s", 6.3f, false, Vector3.UnitX), ("FIGHT FOOTWORK (side-step)", 2.4f, true, -Vector3.UnitZ),
            };
            var actors = new List<(Vector3 pos, float yaw, Pose pose)>();
            var look = Looks.Hero();
            for (int r = 0; r < rows.Length; r++)
                for (int k = 0; k < 7; k++)
                {
                    var f = new Player { Pos = new Vector3((k - 3) * 1.25f, (rows.Length - 1 - r) * 2.4f, 0), Facing = MathF.PI / 2 };
                    f.Look = look;
                    f.Vel = rows[r].dir * rows[r].speed;
                    f.GaitPhase = k / 7f * MathF.Tau;
                    var stance = rows[r].combat ? Anim.Guard(t) : Anim.Relaxed(t);
                    actors.Add((f.Pos, f.Facing, Gait.Compute(f, stance, rows[r].combat, t)));
                }
            var cam = new Camera3D(new Vector3(0, 4.3f, 30f), new Vector3(0, 4.3f, 0), Vector3.UnitY, 10.4f, CameraProjection.Orthographic);
            if (Gfx.BeginShadowPass(env, new Vector3(0, 4, 0), 16)) { foreach (var a in actors) Rig.Draw(a.pos, a.yaw, a.pose, look, 1, 0); Gfx.EndShadowPass(); }
            BeginDrawing();
            Sky(env);
            BeginMode3D(cam);
            Gfx.Apply(env, cam.Position);
            Gfx.BindShadows(true);
            Gfx.Surf(Gfx.Concrete);
            for (int r = 0; r < rows.Length; r++) Gfx.Box(new Vector3(0, r * 2.4f - 0.05f, 0), new Vector3(10, 0.1f, 2), U.C(78, 74, 76));
            Gfx.Surf(Gfx.Plain);
            foreach (var a in actors) Rig.Draw(a.pos, a.yaw, a.pose, look, 1, 0);
            EndMode3D();
            Txt("LOCOMOTION  -  one full stride per row (left to right)", 520, 860, 26, U.C(255, 210, 80));
            for (int r = 0; r < rows.Length; r++)
            {
                var sp = Gfx.WorldToScreen(new Vector3(-4.9f, (rows.Length - 1 - r) * 2.4f + 1.9f, 0), cam);
                Txt(rows[r].label, 20, (int)sp.Y, 18, Color.White);
            }
            Save(dir, "11_gait.png");
            EndDrawing();
        }

        // ------------------------------------------------------------ arenas
        for (int ai = 0; ai < Arenas.All.Length; ai++)
        {
            var a = Arenas.All[ai]();
            var cast = new List<Actor>();
            float heroYaw = U.YawTo(a.HeroStart, a.VickySpot);
            cast.Add(new Actor { Pos = a.HeroStart, Yaw = heroYaw, Look = Looks.Hero(), Pose = Anim.Guard(t), Scale = 1 });
            cast.Add(new Actor { Pos = a.VickySpot, Yaw = U.YawTo(a.VickySpot, a.HeroStart), Look = Looks.Vicky(), Pose = Anim.ArmsCrossed(t), Scale = 1 });
            var kinds = new[] { EKind.Thug, EKind.Stick, EKind.Runner, EKind.Brawler, EKind.Thug };
            for (int i = 0; i < kinds.Length; i++)
            {
                float ang = heroYaw + 0.9f + i * 1.15f;
                var p = a.HeroStart + U.Dir(ang) * (2.6f + (i % 2) * 0.8f);
                foreach (var pr in a.Props) if (pr.Collides && pr.Contains(p, 0.6f)) p = a.HeroStart + U.Dir(ang) * 1.9f;
                var pose = i % 2 == 0 ? Anim.Guard(t + i) : Anim.Taunt(t + i);
                cast.Add(new Actor { Pos = p, Yaw = U.YawTo(p, a.HeroStart), Look = Looks.Gang(kinds[i], i + ai * 10), Pose = pose, Scale = kinds[i] == EKind.Brawler ? 1.12f : 1, Held = kinds[i] == EKind.Stick ? ItemKind.Lathi : null });
            }
            var items = a.ItemSpawns.Select(s => new Item(s.kind, s.pos)).ToList();

            // overview
            float cx = (a.MinX + a.MaxX) / 2, cz = (a.MinZ + a.MaxZ) / 2;
            var cam = new Camera3D(new Vector3(cx + a.MaxX * 0.62f, 14.5f, a.MinZ * 1.75f), new Vector3(cx - 0.5f, -0.5f, cz + 1.0f), Vector3.UnitY, 50, CameraProjection.Perspective);
            RenderArena(a, cam, cast, items, t);
            DrawArenaCard(a, ai);
            Save(dir, $"{ai + 2:00}_arena_{a.Id}.png");
            EndDrawing();
        }

        // ------------------------------------------------------------ third-person gameplay view
        {
            var a = Arenas.Warehouse();
            var hero = new Actor { Pos = new Vector3(-1, 0, -2.2f), Yaw = 0.35f, Look = Looks.Hero(), Scale = 1 };
            var punch = AttackDef.Cross;
            hero.Pose = Anim.Attack(punch, punch.Startup + punch.Active * 0.8f, t, 0);
            var cast = new List<Actor> { hero };
            var hit = Anim.Hit(0.6f);
            var victim = hero.Pos + U.Dir(hero.Yaw) * 1.05f;
            cast.Add(new Actor { Pos = victim, Yaw = hero.Yaw + MathF.PI, Look = Looks.Gang(EKind.Thug, 5), Pose = hit, Scale = 1 });
            cast.Add(new Actor { Pos = new Vector3(2.2f, 0, 0.8f), Yaw = U.YawTo(new Vector3(2.2f, 0, 0.8f), hero.Pos), Look = Looks.Gang(EKind.Stick, 6), Pose = Anim.Attack(AttackDef.EStick, 0.3f, t, 0), Held = ItemKind.Pipe, Scale = 1 });
            cast.Add(new Actor { Pos = new Vector3(-3.4f, 0, 0.6f), Yaw = U.YawTo(new Vector3(-3.4f, 0, 0.6f), hero.Pos), Look = Looks.Gang(EKind.Brawler, 7), Pose = Anim.Guard(t), Scale = 1.12f });
            cast.Add(new Actor { Pos = new Vector3(0.8f, 0, 3.5f), Yaw = U.YawTo(new Vector3(0.8f, 0, 3.5f), hero.Pos), Look = Looks.Gang(EKind.Runner, 8), Pose = Anim.Taunt(t), Scale = 1 });
            cast.Add(new Actor { Pos = a.VickySpot, Yaw = U.YawTo(a.VickySpot, hero.Pos), Look = Looks.Vicky(), Pose = Anim.ArmsCrossed(t), Scale = 1 });
            var items = a.ItemSpawns.Select(s => new Item(s.kind, s.pos)).ToList();
            float camYaw = hero.Yaw - 0.5f;
            var target = hero.Pos + new Vector3(0, 1.3f, 0);
            var camPos = target - U.Dir(camYaw) * 4.8f + new Vector3(0, 1.3f, 0) + U.Right(camYaw) * 1.0f;
            var cam = new Camera3D(camPos, target + U.Dir(camYaw) * 2.5f + U.Right(camYaw) * 1.0f, Vector3.UnitY, 62, CameraProjection.Perspective);
            RenderArena(a, cam, cast, items, t, () =>
            {
                Fx.Clear();
                Fx.Burst(victim + new Vector3(0, 1.45f, 0) - U.Dir(hero.Yaw) * 0.2f, U.C(255, 230, 140), 1.2f);
                foreach (var p in Fx.Parts) { p.Life = p.Max * 0.25f; p.P += p.V * 0.03f; }
                Fx.Draw3D();
                Fx.Clear();
            });
            MockHud();
            Save(dir, "07_third_person_view.png");
            EndDrawing();
        }

        // ------------------------------------------------------------ the Master arrives (time-out sequence)
        {
            var a = Arenas.Warehouse();
            a.Env.Lights.Add(new PLight(new Vector3(-13.5f, 2.5f, 0), 9, U.C(255, 40, 30), 2.2f));
            a.Env.AmbSky = U.C(70, 55, 60); a.Env.SunPower = 0.2f;
            var heroPos = new Vector3(-7.2f, 0, 0.6f);
            var mPos = new Vector3(-10.2f, 0, 0.1f);
            var mPose = Anim.Locomote(Anim.MasterIdle(t), 1.2f, 0.5f, false);
            var cast = new List<Actor>
            {
                new() { Pos = mPos, Yaw = U.YawTo(mPos, heroPos), Look = Looks.Master(), Pose = mPose, Scale = 1.34f },
                new() { Pos = heroPos, Yaw = U.YawTo(heroPos, mPos), Look = Looks.Hero(), Pose = Anim.Hunched(t), Scale = 1 },
                new() { Pos = new Vector3(-4.5f, 0, 3.6f), Yaw = U.YawTo(new Vector3(-4.5f, 0, 3.6f), heroPos), Look = Looks.Vicky(), Pose = Anim.Point(t), Scale = 1 },
                new() { Pos = new Vector3(-6.5f, 0, -3.6f), Yaw = U.YawTo(new Vector3(-6.5f, 0, -3.6f), mPos), Look = Looks.Gang(EKind.Thug, 21), Pose = Anim.Relaxed(t), Scale = 1 },
                new() { Pos = new Vector3(-3.6f, 0, -1.5f), Yaw = U.YawTo(new Vector3(-3.6f, 0, -1.5f), heroPos), Look = Looks.Gang(EKind.Runner, 22), Pose = Anim.Taunt(t), Scale = 1 },
                new() { Pos = new Vector3(-9.2f, 0, 3.8f), Yaw = U.YawTo(new Vector3(-9.2f, 0, 3.8f), mPos), Look = Looks.Gang(EKind.Brawler, 23), Pose = Anim.ArmsCrossed(t), Scale = 1.12f },
            };
            var cam = new Camera3D(new Vector3(-4.6f, 1.05f, 2.6f), new Vector3(-10.4f, 2.0f, -0.2f), Vector3.UnitY, 55, CameraProjection.Perspective);
            RenderArena(a, cam, cast, new List<Item>(), t);
            DrawRectangle(0, 0, GetScreenWidth(), GetScreenHeight(), U.C(120, 0, 0, 50));
            int W = GetScreenWidth();
            Txt("TIME'S UP", W / 2, 60, 64, U.C(255, 60, 50), true);
            Txt("THE MASTER HAS ARRIVED", W / 2, 135, 32, Color.White, true);
            Txt("No health bar. No escape. If the clock hits zero, he finishes it.", W / 2, GetScreenHeight() - 60, 22, U.C(230, 210, 210), true);
            Save(dir, "08_master_arrives.png");
            EndDrawing();
        }
    }

    static void RenderArena(Arena a, Camera3D cam, List<Actor> cast, List<Item> items, float t, Action extra = null)
    {
        void Scene(bool shadow)
        {
            if (!shadow) { a.Backdrop?.Invoke(t); a.DrawFloor(); }
            a.DrawProps(t, cam.Position, !shadow);
            foreach (var it in items) it.DrawWorld(t);
            foreach (var c in cast) DrawActor(c);
            if (!shadow) extra?.Invoke();
        }
        var center = new Vector3((a.MinX + a.MaxX) / 2, 0, (a.MinZ + a.MaxZ) / 2);
        float extent = MathF.Max(a.MaxX - a.MinX, a.MaxZ - a.MinZ) + 10;
        if (Gfx.BeginShadowPass(a.Env, center, extent)) { Scene(true); Gfx.EndShadowPass(); }
        BeginDrawing();
        ClearBackground(Color.Black);
        Sky(a.Env);
        BeginMode3D(cam);
        Gfx.Apply(a.Env, cam.Position);
        Gfx.BindShadows(true);
        Scene(false);
        EndMode3D();
    }

    static void DrawArenaCard(Arena a, int index)
    {
        int W = GetScreenWidth();
        DrawRectangle(0, 0, W, 132, U.C(0, 0, 0, 150));
        Txt($"ARENA {index + 1}/5", 40, 18, 20, a.Accent);
        Txt(a.Name, 40, 42, 44, Color.White);
        Txt(a.Place + "  -  " + a.Blurb, 40, 94, 20, U.C(220, 220, 220));
        int y = GetScreenHeight() - 30 - a.Features.Length * 28;
        DrawRectangle(24, y - 14, 560, a.Features.Length * 28 + 24, U.C(0, 0, 0, 150));
        foreach (var f in a.Features) { DrawRectangle(40, y + 6, 8, 8, a.Accent); Txt(f, 58, y, 20, U.C(235, 235, 235)); y += 28; }
        Txt($"Gang size: {a.Roster.Length} + Vicky", W - 300, GetScreenHeight() - 50, 20, a.Accent);
    }

    static void MockHud()
    {
        int W = GetScreenWidth();
        // timer
        DrawRectangle(W / 2 - 90, 14, 180, 64, U.C(0, 0, 0, 170));
        Txt("2:47", W / 2, 20, 52, Color.White, true);
        Txt("BEFORE THE MASTER ARRIVES", W / 2, 84, 14, U.C(255, 200, 120), true);
        // hero bars
        Txt("ARJUN", 30, 20, 24, Color.White);
        DrawRectangle(30, 50, 330, 20, U.C(30, 30, 30, 200)); DrawRectangle(30, 50, 250, 20, U.C(70, 200, 90));
        DrawRectangle(30, 74, 330, 8, U.C(30, 30, 30, 200)); DrawRectangle(30, 74, 290, 8, U.C(90, 170, 255));
        DrawRectangle(30, 86, 330, 8, U.C(30, 30, 30, 200)); DrawRectangle(30, 86, 140, 8, U.C(255, 170, 40));
        Txt("RAGE", 368, 82, 14, U.C(255, 170, 40));
        // gang counter
        Txt("GANG LEFT", W - 200, 20, 20, U.C(255, 200, 120));
        Txt("8 / 11", W - 200, 44, 40, Color.White);
        // combo
        Txt("4 HITS", W - 220, 300, 48, U.C(255, 220, 80));
        Txt("COMBO", W - 205, 350, 20, Color.White);
        // prompt
        Txt("[E] Pick up Steel Pipe", W / 2, GetScreenHeight() - 70, 22, Color.White, true);
    }
}
