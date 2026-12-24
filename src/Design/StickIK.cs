using System.Numerics;

namespace Viewwor;

/// <summary>
/// Design tool (STICK_IK=1 with --gallery): finds the right arm's angles (shoulder pitch / abduction / rotation,
/// elbow, wrist deviation, forearm rotation) that put the stick hand at a given place relative to the right shoulder
/// and point the stick a given way, inside the joints' ranges, with no part of the stick or the fist inside the man's
/// own body. The swing keys in Anim.Swing come from this rather than from guessed angles.
/// </summary>
public static class StickIK
{
    public record Target(string Name, Vector3 Hand, Vector3 Dir);

    static readonly Matrix4x4[] bones = new Matrix4x4[Skin.BoneCount];
    static readonly List<Rig.Shape> body = new();

    // ranges: shoulder pitch -20..175, abduction -10..110, rotation -70..70, elbow 0..150, wrist -35..22, forearm -80..80
    static readonly float[] lo = { -20, -10, -70, 0, -35, -80 }, hi = { 175, 110, 70, 150, 22, 80 };

    public static (float[] x, float handErr, float dirErr, float pen) Solve(Pose key, Look look, ItemKind item, Target t, float[] seed)
    {
        var sh = Rig.ShaftOf(item).Value; Rig.HeldHandle = ItemDef.All[item].Handle;
        var gr = Rig.GripFor(Rig.HeldHandle);
        var gm = Matrix4x4.CreateRotationY(gr.Yaw * MathF.PI / 180) * Matrix4x4.CreateRotationX(gr.Tilt * MathF.PI / 180) * Matrix4x4.CreateTranslation(gr.Axis.X, gr.Axis.Y, gr.Axis.Z);
        var dirT = Vector3.Normalize(t.Dir);
        (float c, float he, float de, float pen) Cost(float[] x)
        {
            var p = key; p.RShP = x[0]; p.RShR = x[1]; p.RShY = x[2]; p.RElb = x[3]; p.RWrist = x[4]; p.RPron = x[5]; p.Upright = 1;
            Rig.MeasureGripping(p, look, bones);
            var shoulder = bones[Skin.RUp].Translation;
            var g = Vector3.Transform(Vector3.Transform(Vector3.Zero, gm), bones[Skin.RHand]);
            var tip = Vector3.Transform(Vector3.Transform(new Vector3(0, 0, sh.z1), gm), bones[Skin.RHand]);
            var d = Vector3.Normalize(tip - g);
            float he = (g - shoulder - t.Hand).Length();
            float de = MathF.Acos(Math.Clamp(Vector3.Dot(d, dirT), -1, 1)) * 57.3f;
            // the stick and the fist stay out of his own body
            body.Clear(); Rig.BodyShapes(bones, 1, body, true);
            float pen = 0;
            for (float z = sh.z0; z <= sh.z1; z += 0.05f)
            {
                if (MathF.Abs(z) < 0.06f) continue;
                var q = g + d * z;
                foreach (var b in body) pen = MathF.Max(pen, Rig.Inside(b, q, sh.r, out _));
            }
            // a natural wrist and forearm unless they are needed; and near the seed (smooth from key to key)
            float reg = 0.002f * (x[4] * x[4] + 0.5f * x[5] * x[5]) / 100;
            float cont = 0; for (int i = 0; i < 6; i++) cont += (x[i] - seed[i]) * (x[i] - seed[i]);
            return (he / 0.03f * (he / 0.03f) + de / 6 * (de / 6) + pen / 0.01f * (pen / 0.01f) + reg + 0.0004f * cont, he, de, pen);
        }
        var rng = new Random(7);
        float[] best = (float[])seed.Clone(); var bc = Cost(best);
        // several starts: the seed and random ones; coordinate descent with shrinking steps from each
        for (int start = 0; start < 24; start++)
        {
            var x = start == 0 ? (float[])seed.Clone() : Enumerable.Range(0, 6).Select(i => lo[i] + (float)rng.NextDouble() * (hi[i] - lo[i])).ToArray();
            var c = Cost(x);
            for (float step = 24; step >= 0.5f; step *= 0.6f)
            {
                bool moved = true;
                for (int round = 0; round < 40 && moved; round++)
                {
                    moved = false;
                    for (int i = 0; i < 6; i++)
                        foreach (int sgn in new[] { 1, -1 })
                        {
                            var y = (float[])x.Clone(); y[i] = Math.Clamp(y[i] + sgn * step, lo[i], hi[i]);
                            var cy = Cost(y);
                            if (cy.c < c.c - 1e-6f) { x = y; c = cy; moved = true; }
                        }
                }
            }
            if (c.c < bc.c) { best = x; bc = c; }
        }
        return (best, bc.he, bc.de, bc.pen);
    }

    static Pose Guard() => Anim.StickKey(AttackDef.EStick, "ready");

    public static void Run()
    {
        var look = Looks.Gang(EKind.Stick, 3);
        // hand place relative to the right shoulder joint, and the stick's direction; body space: +X his left, +Y up, +Z forward
        // (a long stick gripped at its butt lands on a head while it still points up from a hand at chest height: the
        // head is higher than the hand and a metre on along the stick)
        var sets = new (AttackDef a, ItemKind item, Target[] keys)[]
        {
            (AttackDef.EStick, ItemKind.Lathi, new[] {
                new Target("ready",    new(0.02f, 0.02f, 0.26f), new(-0.15f, 0.85f, -0.5f)),
                new Target("chamber",  new(-0.06f, 0.2f, -0.02f), new(-0.25f, 0.4f, -0.9f)),
                new Target("overtop",  new(0.02f, 0.48f, 0.12f), new(-0.05f, 0.6f, -0.8f)),
                // contact: the arm out in front at shoulder height, the stick close to level (8 degrees up) - in
                // this grip, wrist snapped and forearm turned, the stick runs on nearly along the forearm, so a level
                // arm is what brings it level - landing on the side of the head with its outer third, ~1.75 m between
                // the two men (the blow's spacing, Fighter.WeaponSpacing). It used to land from a hand at belly height
                // with the stick sloping 29 degrees UP into the head, like a spear thrust from below.
                new Target("contact",  new(0.30f, 0.04f, 0.53f), new(-0.09f, 0.14f, 0.99f)),
                // follow-through: down and across his own body to the left, the stick clear of the man he hit
                new Target("follow",   new(0.28f, -0.45f, 0.35f), new(0.8f, -0.45f, 0.4f)) }),
            (AttackDef.WeaponSwing, ItemKind.Pipe, new[] {
                new Target("ready",    new(0.02f, 0.02f, 0.26f), new(-0.15f, 0.85f, -0.5f)),
                // a flat swing stays flat: the pipe back past the right shoulder, trailing level through the arc,
                // landing near level across at head height. (It was solved with the pipe raised 27-37 degrees in the
                // wind-up, and on the way through it stood straight up just as the blow began, so it landed as a
                // rising diagonal.)
                new Target("chamber",  new(-0.35f, 0.05f, 0.1f), new(-0.6f, 0.15f, -0.78f)),
                new Target("overtop",  new(-0.2f, 0.02f, 0.45f), new(-0.6f, 0.1f, 0.8f)),
                new Target("contact",  new(0.28f, 0.02f, 0.5f), new(0.45f, 0.08f, 0.89f)),
                new Target("follow",   new(0.42f, -0.14f, 0.26f), new(0.85f, -0.05f, -0.5f)) }),
            (AttackDef.WeaponSmash, ItemKind.Lathi, new[] {
                new Target("ready",    new(0.02f, 0.02f, 0.26f), new(-0.15f, 0.85f, -0.5f)),
                new Target("chamber",  new(0.04f, 0.42f, -0.08f), new(0.0f, -0.25f, -0.95f)),
                new Target("overtop",  new(0.05f, 0.5f, 0.15f), new(0.0f, 0.55f, -0.83f)),
                new Target("contact",  new(0.28f, 0.02f, 0.53f), new(-0.08f, 0.10f, 0.99f)),
                new Target("follow",   new(0.15f, -0.5f, 0.35f), new(0.75f, -0.45f, 0.48f)) }),
        };
        foreach (var (lab, ang) in new[] { ("arm forward", new float[] { 90, 0, 0, 0, 0, 0 }), ("arm out", new float[] { 0, 90, 0, 0, 0, 0 }), ("arm up", new float[] { 175, 0, 0, 0, 0, 0 }) })
        {
            var p = Guard(); p.RShP = ang[0]; p.RShR = ang[1]; p.RShY = ang[2]; p.RElb = ang[3]; p.Upright = 1; p.LeanF = 0; p.Twist = 0; p.Bend = 0; p.LeanS = 0;
            Rig.MeasureGripping(p, look, bones);
            var h = bones[Skin.RHand].Translation - bones[Skin.RUp].Translation;
            Console.WriteLine($"   check {lab}: wrist at ({h.X:0.00}, {h.Y:0.00}, {h.Z:0.00}) from the shoulder");
        }
        foreach (var (a, item, keys) in sets)
        {
            var seed = new float[] { 70, 10, 0, 110, 0, 0 };
            Console.WriteLine($"IK {a.Kind}");
            foreach (var k in keys)
            {
                // a forehand flat swing is thrown palm-up (forearm turned out): start its solve from there, or it
                // stays on the palm-down side, where a level stick pointing across to the left cannot be reached
                if (a.Kind == AtkKind.WeaponSwing && k.Name != "ready") seed[5] = MathF.Max(seed[5], 55);
                var key = Anim.StickKey(a, k.Name);
                var (x, he, de, pen) = Solve(key, look, item, k, seed);
                Console.WriteLine($"   new[] {{ {x[0]:0}f, {x[1]:0}f, {x[2]:0}f, {x[3]:0}f, {x[4]:0}f, {x[5]:0}f }},   // {k.Name}");
                Console.WriteLine($"   {k.Name,-8} shP {x[0]:0} shR {x[1]:0} shY {x[2]:0} elb {x[3]:0} wrist {x[4]:0} pron {x[5]:0}   | hand off {he * 100:0.0} cm, stick off {de:0} deg, in body {pen * 100:0.0} cm");
                seed = x;
            }
        }
    }
}
