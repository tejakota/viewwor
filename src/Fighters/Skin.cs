using System.Numerics;
using System.Runtime.InteropServices;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>
/// One continuous, smoothly skinned body surface per character (torso, neck, arms, legs).
/// Built from elliptical cross-section rings in the bind pose; every ring is weighted between
/// up to two bones so joints bend as a single skin (linear blend skinning, done on the CPU each frame).
/// Clothing is painted with per-vertex colour (shirt, sleeves, trousers, bare skin).
/// </summary>
public unsafe class Skin
{
    public const int Pelvis = 0, Abd = 1, Chest = 2, Head = 3, LUp = 4, LFore = 5, RUp = 6, RFore = 7, LThigh = 8, LShin = 9, RThigh = 10, RShin = 11,
        LHand = 12, RHand = 28, LFoot = 44, RFoot = 45, Neck = 46, BoneCount = 47; // per hand: palm, index 1-3, middle 1-3, ring 1-3, pinky 1-3, thumb 1-3
    public static readonly string[] BoneNames = BuildNames();
    static string[] BuildNames()
    {
        var n = new List<string> { "pelvis", "abdomen", "chest", "head", "upperarm.L", "forearm.L", "upperarm.R", "forearm.R", "thigh.L", "shin.L", "thigh.R", "shin.R" };
        foreach (var side in new[] { "L", "R" })
        {
            n.Add("hand." + side);
            foreach (var f in new[] { "index", "middle", "ring", "pinky" }) for (int j = 1; j <= 3; j++) n.Add($"{f}{j}.{side}");
            n.Add("thumb1." + side); n.Add("thumb2." + side); n.Add("thumb3." + side);
        }
        n.Add("foot.L"); n.Add("foot.R"); n.Add("neck");
        return n.ToArray();
    }
    const int Seg = 16;

    struct Ring { public Vector3 C; public float Rx, Rz; public Color Col; public int B0, B1; public float W1; }

    static readonly Dictionary<Look, Skin> cache = new();
    public static Skin Get(Look L)
    {
        if (!cache.TryGetValue(L, out var s)) { s = HasAsset ? new Skin(L, true) : new Skin(L); cache[L] = s; }
        return s;
    }

    // ------------------------------------------------------------------ what a kit character wears from the sculpted kit
    /// <summary>The sculpted kit's accessories that go on over a rigged kit character (KitChar): they are what tell
    /// the cast apart, and the kit characters have none of their own yet.</summary>
    static readonly HashSet<string> KitExtras = new() { "glasses", "sunglasses", "mustache", "beard", "chain", "bandana", "cap", "watch", "kada", "tie", "pocket" };
    static readonly Dictionary<Look, Skin> extras = new();
    /// <summary>The accessories of this Look as a skin of their own (null: none), drawn on the bone frames given.</summary>
    public static void DrawExtras(Look L, Matrix4x4[] world, float flash)
    {
        if (!HasAsset) return;
        if (!extras.TryGetValue(L, out var s))
        {
            var names = PartsFor(L); names.RemoveAll(n => !KitExtras.Contains(n));
            extras[L] = s = names.Count > 0 ? new Skin(L, true, true) : null;
        }
        if (s == null) return;
        Array.Copy(world, s.World, BoneCount);
        s.Draw(flash);
    }

    // ------------------------------------------------------------------ Blender-sculpted character kit (assets/body.lbm)
    /// <summary>One skinned piece of the sculpted kit: the body, a hair style, a beard, a garment, a pair of shoes...</summary>
    public class Part
    {
        public string Name; public Vector3[] Pos, Nrm; public byte[] Zone, Shade; public float[] Param;
        public byte[] Bone; public float[] W; public int[] Tris;
    }
    public static Dictionary<string, Part> Parts;
    /// <summary>Bind frames of the default build the kit was sculpted on (A-pose).</summary>
    static readonly Matrix4x4[] defInv = new Matrix4x4[BoneCount];
    static readonly Matrix4x4[] defBind = new Matrix4x4[BoneCount];
    public static bool HasAsset => Parts != null;

    // ------------------------------------------------------------------ forearm twist
    // The skeleton has one forearm bone, but a real forearm turns along its length (the radius rolls round the
    // ulna): turning the fist over in a punch, or a captured arm rolled at the elbow, put the whole turn at a
    // single joint and the skin pinched and kinked there ("candy-wrapper"), so the forearm looked bent between
    // elbow and wrist. Each forearm vertex is turned about the forearm's own axis by its share of the roll:
    // none of the hand's roll at the elbow, all of it at the wrist; and the forearm's own roll against the
    // upper arm is unwound near the elbow. (Twist bones, without changing the skeleton or the art.)
    /// <summary>Forearm twist on (off only to compare in tests).</summary>
    public static bool TwistOn = true;
    static readonly Vector3[] foreAxis = new Vector3[2];   // elbow -> wrist, unit, in the forearm's local frame
    static readonly float[] foreLen = new float[2];
    float[] aTwT; sbyte[] aTwS;                             // per influence: 0..1 along the forearm, and side (-1 = none)
    readonly float[] twH = new float[2], twE = new float[2];

    /// <summary>The roll (radians) of child against parent about the child's axis, compared with the bind pose.</summary>
    static float RelRoll(in Matrix4x4 child, in Matrix4x4 parent, in Matrix4x4 rChild, in Matrix4x4 rParent, Vector3 axis)
    {
        Matrix4x4.Invert(parent, out var ip); Matrix4x4.Invert(rParent, out var irp);
        var relP = child * ip; var relR = rChild * irp;               // child-local -> parent-local, posed and at rest
        var ap = Vector3.Normalize(Vector3.TransformNormal(axis, relP));
        var ar = Vector3.Normalize(Vector3.TransformNormal(axis, relR));
        var u = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
        var up = Vector3.TransformNormal(u, relP); var ur = Vector3.TransformNormal(u, relR);
        // swing the rest reference onto the posed axis (shortest arc), then measure the turn about that axis
        float d = Math.Clamp(Vector3.Dot(ar, ap), -1f, 1f);
        var c = Vector3.Cross(ar, ap); float cl = c.Length();
        if (cl > 1e-6f) ur = Vector3.Transform(ur, Quaternion.CreateFromAxisAngle(c / cl, MathF.Acos(d)));
        up -= ap * Vector3.Dot(up, ap); ur -= ap * Vector3.Dot(ur, ap);
        return MathF.Atan2(Vector3.Dot(ap, Vector3.Cross(ur, up)), Vector3.Dot(ur, up));
    }

    /// <summary>Hand roll against the forearm (h) and forearm roll against the upper arm (e), per side, for these bone frames.</summary>
    static void TwistAngles(Matrix4x4[] b, float[] h, float[] e)
    {
        if (!TwistOn) { h[0] = h[1] = e[0] = e[1] = 0; return; }
        for (int s = 0; s < 2; s++)
        {
            int up = s == 0 ? LUp : RUp, fo = s == 0 ? LFore : RFore, ha = s == 0 ? LHand : RHand;
            var a = foreAxis[s];
            // the forearm axis as seen from the hand's own frame, at rest
            var aHand = Vector3.Normalize(Vector3.TransformNormal(a, defBind[fo] * defInv[ha]));
            h[s] = RelRoll(b[ha], b[fo], defBind[ha], defBind[fo], aHand);
            e[s] = RelRoll(b[fo], b[up], defBind[fo], defBind[up], a);
        }
    }

    /// <summary>A forearm vertex (forearm-local) turned by its share of the roll.</summary>
    static Vector3 Twist(Vector3 v, int s, float t, float[] h, float[] e)
    {
        float ang = t * h[s] - (1 - t) * e[s];
        if (MathF.Abs(ang) < 1e-4f) return v;
        var a = foreAxis[s]; float c = MathF.Cos(ang), sn = MathF.Sin(ang);
        return v * c + Vector3.Cross(a, v) * sn + a * (Vector3.Dot(a, v) * (1 - c));
    }

    /// <summary>Loads the kit produced by tools/blender/build_character.py. Without it the procedural skin is used.</summary>
    public static void LoadAsset(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var r = new BinaryReader(File.OpenRead(path));
            if (new string(r.ReadChars(4)) != "LBM2") { Raylib.TraceLog(TraceLogLevel.Warning, "LASTBELL: body.lbm is an old format"); return; }
            int nb = r.ReadInt32(), np = r.ReadInt32();
            if (nb != BoneCount) return;
            var parts = new Dictionary<string, Part>();
            int total = 0;
            for (int pi = 0; pi < np; pi++)
            {
                string name = new string(r.ReadChars(r.ReadByte()));
                int nv = r.ReadInt32(), nt = r.ReadInt32();
                var a = new Part { Name = name, Pos = new Vector3[nv], Nrm = new Vector3[nv], Zone = new byte[nv], Shade = new byte[nv], Param = new float[nv], Bone = new byte[nv * 4], W = new float[nv * 4], Tris = new int[nt * 3] };
                for (int i = 0; i < nv; i++)
                {
                    a.Pos[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    a.Nrm[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    a.Zone[i] = r.ReadByte(); a.Shade[i] = r.ReadByte(); a.Param[i] = r.ReadSingle();
                    for (int k = 0; k < 4; k++) a.Bone[i * 4 + k] = r.ReadByte();
                    for (int k = 0; k < 4; k++) a.W[i * 4 + k] = r.ReadSingle();
                }
                for (int i = 0; i < nt * 3; i++) a.Tris[i] = r.ReadInt32();
                parts[name] = a; total += nv;
            }
            if (!parts.ContainsKey("body")) return;
            var bind = new Matrix4x4[BoneCount];
            Rig.Capture(new Look(), bind, aPose: true);
            for (int i = 0; i < BoneCount; i++) { defBind[i] = bind[i]; Matrix4x4.Invert(bind[i], out defInv[i]); }
            for (int s = 0; s < 2; s++)
            {
                int fo = s == 0 ? LFore : RFore, ha = s == 0 ? LHand : RHand;
                var wrist = Vector3.Transform(bind[ha].Translation, defInv[fo]);   // the wrist, in forearm space
                foreLen[s] = wrist.Length(); foreAxis[s] = wrist / foreLen[s];
            }
            Parts = parts;
            Rig.MeshBody = true;
            Raylib.TraceLog(TraceLogLevel.Info, $"LASTBELL: sculpted kit loaded ({np} parts, {total} verts)");
        }
        catch (Exception e) { Raylib.TraceLog(TraceLogLevel.Warning, "LASTBELL: body mesh not loaded: " + e.Message); }
    }

    /// <summary>The kit pieces a character wears.</summary>
    public static List<string> PartsFor(Look L)
    {
        var p = new List<string> { "body", "eyes", "brows" };
        p.Add(L.HairStyle switch { 0 => "hair_crop", 1 => "hair_spiky", 2 => "hair_long", 4 => "hair_side", 5 => "hair_master", _ => "" });
        if (L.Beardy) p.Add("beard");
        if (L.Mustache || L.Beardy) p.Add("mustache");
        if (L.Sunglasses) p.Add("sunglasses"); else if (L.Glasses) p.Add("glasses");
        if (L.Kurta) p.Add("kurta");
        else
        {
            p.Add("belt");
            if (L.Collar) p.Add("collar");
            if (L.Tie) { p.Add("tie"); p.Add("pocket"); } else p.Add("buttons");
        }
        if (L.Vest) p.Add("vest");
        if (L.Shawl) p.Add("shawl");
        if (L.Chain) p.Add("chain");
        if (L.Bandana) p.Add("bandana");
        if (L.Cap) p.Add("cap");
        if (L.Watch) p.Add("watch");
        if (L.LongSleeves) p.Add("cuffs");
        if (L.Kada) p.Add("kada");
        p.Add(L.Feet switch { 1 => "sneakers", 2 => "chappals", 3 => "juttis", _ => "shoes" });
        p.RemoveAll(n => n == "" || !Parts.ContainsKey(n));
        return p;
    }

    /// <summary>Colour of a paint zone for a character (zone ids are written by build_character.py).</summary>
    static Color ZoneColor(Look L, int zone, float param, Vector3 p)
    {
        float H = Rig.HipH;
        switch (zone)
        {
            case 0: return L.Skin;
            case 1: return L.Shirt;
            case 2: return L.LongSleeves ? (param > 0.985f ? L.Skin : L.Sleeve) : (param < 0.3f ? L.Sleeve : L.Skin);
            case 3: return L.Pants;
            case 4: return L.Skin;
            case 5: return L.Kurta ? L.Shirt : L.Pants;
            case 6: return U.Mix(L.Skin, U.C(125, 55, 55), 0.38f);
            case 7: return U.Mix(L.Hair, U.C(22, 18, 16), L.HairStyle == 5 ? 0.15f : 0.5f);
            case 8: return L.Stubble || L.Beardy ? U.Mix(L.Skin, L.Beard, 0.32f) : L.Skin;
            case 9: return L.Hair;
            case 10: return L.Beard;
            case 11: return L.Accent;
            case 12: return L.Sole;
            case 13: return L.Shoes;
            case 14: return L.Strap;
            case 15: return U.C(232, 186, 70);
            case 16: return U.C(196, 198, 204);
            case 17: return U.C(30, 24, 21);
            case 18: return U.C(236, 232, 224);
            case 19: return L.Eye;
            case 20: return U.C(12, 11, 12);
            case 21: return U.Mul(L.Shirt, 0.94f);
            case 22: return L.Shirt.R + L.Shirt.G + L.Shirt.B > 300 ? U.C(225, 222, 210) : U.Mul(L.Shirt, 0.55f);
            case 24: return U.C(236, 233, 226);
            case 25: return U.Mul(L.Shoes, 1.25f);
            case 26: return U.Mul(L.Shoes, 0.7f);
            case 27: return U.Mix(L.Skin, U.C(232, 205, 195), 0.22f);
            case 28: return U.C(16, 16, 20);
            case 29: return U.C(26, 26, 28);
            case 30: return U.Mul(L.Accent, 0.75f);
            case 31: return L.Sleeve;
            case 32: return U.Mix(L.Skin, U.C(110, 60, 50), 0.18f);
            case 33: return L.Feet switch { 0 => U.C(34, 34, 40), 1 => U.C(228, 228, 224), _ => L.Skin }; // socks under shoes
            default: return U.C(255, 0, 255);
        }
    }

    /// <summary>What a zone of the kit is made of, for the shader: 0 as painted, 1 skin, 2 cotton, 3 trouser twill,
    /// 4 hair, 6 leather, 7 metal, 8 checked cotton, 9 stubbled skin.</summary>
    static int MaterialClass(Look L, int zone, float param)
    {
        int shirt = L.Pattern == 1 ? 8 : 2;
        switch (zone)
        {
            case 0: case 4: case 6: case 27: case 32: return 1;
            case 8: return L.Stubble || L.Beardy ? 9 : 1;
            case 1: case 21: case 31: return shirt;
            case 2: return (L.LongSleeves ? param > 0.985f : param >= 0.3f) ? 1 : shirt;    // sleeve or the bare arm below it
            case 22: return 2;
            case 3: return 3;
            case 5: return L.Kurta ? 2 : 3;
            case 7: case 9: case 10: return 4;
            case 11: case 30: return 2;
            case 13: case 25: case 26: return L.Feet == 1 ? 2 : 6;                            // sneakers are canvas
            case 14: return 6;
            case 15: case 16: return 7;
            default: return 0;
        }
    }

    readonly bool fromAsset;
    Vector3[] aLocal; Vector3[] aNLocal; int[] aBone; float[] aW; // 4 per vertex
    /// <summary>Per vertex: the joint it is blended around (the hip or knee it bends over), or -1 for a plain blend.
    /// A linear blend averages where the two bones would put the vertex; when the joint bends far (a kick takes the
    /// thigh past 90 degrees) those places lie on either side of an arc, and their average falls inside it - the
    /// buttock flattens and the hip pinches. Blended around the joint (the direction from it and the distance from
    /// it averaged apart), the skin keeps its distance from the joint and so its volume.</summary>
    sbyte[] aJoint;
    public static bool JointBlend = Environment.GetEnvironmentVariable("LB_NOJB") != "1";   // (test: LB_NOJB=1, plain blend)
    float lastSum = float.NaN; bool lastBlend = true;

    static bool IsLimb(int b) => b is LUp or LFore or RUp or RFore or LThigh or LShin or RThigh or RShin;

    /// <summary>Assembles the character from kit parts and fits the default sculpt to this character's build
    /// (width, muscle, belly) bone by bone: limbs are scaled around their bones, the trunk around the spine.</summary>
    Skin(Look L, bool asset, bool extrasOnly = false)
    {
        fromAsset = true;
        var names = PartsFor(L);
        if (extrasOnly) names.RemoveAll(n => !KitExtras.Contains(n));
        int nv = 0, nt = 0;
        foreach (var n in names) { nv += Parts[n].Pos.Length; nt += Parts[n].Tris.Length / 3; }
        vcount = nv;
        float W = L.Width, M = L.Muscle, belly = L.Belly, H = Rig.HipH, sw = MathF.Sqrt(W) * M;
        aLocal = new Vector3[nv * 4]; aNLocal = new Vector3[nv * 4]; aBone = new int[nv * 4]; aW = new float[nv * 4];
        aTwT = new float[nv * 4]; aTwS = new sbyte[nv * 4];
        pos = new Vector3[nv];
        mesh = new Mesh { VertexCount = nv, TriangleCount = nt };
        mesh.Vertices = (float*)NativeMemory.AllocZeroed((nuint)(nv * 12));
        mesh.Normals = (float*)NativeMemory.AllocZeroed((nuint)(nv * 12));
        mesh.Colors = (byte*)NativeMemory.AllocZeroed((nuint)(nv * 4));
        mesh.Indices = (ushort*)NativeMemory.AllocZeroed((nuint)(nt * 6));
        // the shader's view of each vertex: where it is on the unposed body (so cloth weaves move with it) and what
        // it is made of (carried in the tangent slot, which nothing else of the body uses)
        mesh.Tangents = (float*)NativeMemory.AllocZeroed((nuint)(nv * 16));
        int vo = 0, to = 0;
        foreach (var n in names)
        {
            var A = Parts[n];
            for (int i = 0; i < A.Pos.Length; i++)
            {
                var p = A.Pos[i]; var nr = A.Nrm[i]; int v = vo + i;
                var c = U.Mul(ZoneColor(L, A.Zone[i], A.Param[i], p), A.Shade[i] / 255f);
                mesh.Colors[v * 4] = c.R; mesh.Colors[v * 4 + 1] = c.G; mesh.Colors[v * 4 + 2] = c.B; mesh.Colors[v * 4 + 3] = 255;
                mesh.Tangents[v * 4] = p.X; mesh.Tangents[v * 4 + 1] = p.Y; mesh.Tangents[v * 4 + 2] = p.Z;
                mesh.Tangents[v * 4 + 3] = MaterialClass(L, A.Zone[i], A.Param[i]);
                // trunk width: shoulders and chest take Width*Muscle, the waist Width, tapering back to normal up the neck
                float chest = U.Clamp01((p.Y - (H + 0.2f)) / 0.15f);
                float wx = U.Lerp(W, W * M, chest);
                if (p.Y > H + 0.5f) wx = U.Lerp(wx, 1 + (W * M - 1) * 0.3f, U.Clamp01((p.Y - (H + 0.5f)) / 0.07f));
                if (p.Y > H + 0.6f) wx = 1;
                for (int k = 0; k < 4; k++)
                {
                    int b = A.Bone[i * 4 + k]; float w = A.W[i * 4 + k];
                    aBone[v * 4 + k] = b; aW[v * 4 + k] = w;
                    var lp = Vector3.Transform(p, defInv[b]);
                    var ln = Vector3.TransformNormal(nr, defInv[b]);
                    if (b is Pelvis or Abd or Chest)
                    {
                        lp.X *= wx; ln.X /= wx;
                        if (belly > 0 && p.Z > 0)
                        {
                            float bump = MathF.Exp(-MathF.Pow((p.Y - (H + 0.14f)) / 0.13f, 2));
                            lp.Z += belly * 1.1f * bump * U.Clamp01(p.Z / 0.08f);
                            lp.X *= 1 + belly * 0.8f * bump;
                        }
                    }
                    else if (IsLimb(b)) { lp.X *= sw; lp.Z *= sw; ln.X /= sw; ln.Z /= sw; }
                    aLocal[v * 4 + k] = lp; aNLocal[v * 4 + k] = Vector3.Normalize(ln);
                    int ts = b == LFore ? 0 : b == RFore ? 1 : -1;
                    aTwS[v * 4 + k] = (sbyte)ts;
                    if (ts >= 0) aTwT[v * 4 + k] = U.Clamp01(Vector3.Dot(lp, foreAxis[ts]) / foreLen[ts]);
                }
            }
            for (int t = 0; t < A.Tris.Length; t++) mesh.Indices[to + t] = (ushort)(A.Tris[t] + vo);
            vo += A.Pos.Length; to += A.Tris.Length;
        }
        aJoint = new sbyte[nv];
        for (int v = 0; v < nv; v++)
        {
            float Wb(int b) { float s0 = 0; for (int k = 0; k < 4; k++) if (aBone[v * 4 + k] == b) s0 += aW[v * 4 + k]; return s0; }
            const float min = 0.02f;
            float trunk = Wb(Pelvis) + Wb(Abd), lt = Wb(LThigh), rt = Wb(RThigh), ls = Wb(LShin), rs = Wb(RShin);
            int j = -1;
            if (trunk >= min && MathF.Max(lt, rt) >= min) j = lt >= rt ? LThigh : RThigh;       // round the hip
            else if (lt >= min && ls >= min) j = LShin;                                        // round the knee
            else if (rt >= min && rs >= min) j = RShin;
            aJoint[v] = (sbyte)j;
        }
        var bind = new Matrix4x4[BoneCount];
        Rig.Capture(L, bind, aPose: true);
        for (int b = 0; b < BoneCount; b++) World[b] = bind[b];
        DeformAsset();
        UploadMesh(ref mesh, true);
    }

    /// <summary>Sculpted-mesh vertices whose strongest bone passes the filter (indices, and that bone).</summary>
    public List<(int v, int bone)> VerticesOf(Func<int, bool> bone)
    {
        var res = new List<(int, int)>();
        if (aW == null) return res;
        for (int i = 0; i < vcount; i++)
        {
            int best = -1; float bw = 0;
            for (int k = 0; k < 4; k++) if (aW[i * 4 + k] > bw) { bw = aW[i * 4 + k]; best = aBone[i * 4 + k]; }
            if (best >= 0 && bone(best)) res.Add((i, best));
        }
        return res;
    }

    /// <summary>Every vertex of the sculpted mesh (clothes and all) skinned to the given bone frames, with its
    /// normal and its four bone weights - for checking a pose for parts passing through each other.</summary>
    public (Vector3[] p, Vector3[] n, int[] bone, float[] w) SkinnedAll(Matrix4x4[] bones)
    {
        if (aW == null) return (Array.Empty<Vector3>(), Array.Empty<Vector3>(), Array.Empty<int>(), Array.Empty<float>());
        var P = new Vector3[vcount]; var N = new Vector3[vcount];
        float[] h = new float[2], e = new float[2]; TwistAngles(bones, h, e);
        for (int i = 0; i < vcount; i++)
        {
            Vector3 p = Vector3.Zero, n = Vector3.Zero;
            for (int k = 0; k < 4; k++)
            {
                float w = aW[i * 4 + k]; if (w <= 0) continue;
                var m = bones[aBone[i * 4 + k]];
                p += Vector3.Transform(Local(i * 4 + k, h, e), m) * w; n += Vector3.TransformNormal(LocalN(i * 4 + k, h, e), m) * w;
            }
            P[i] = p; N[i] = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitY;
        }
        return (P, N, aBone, aW);
    }

    /// <summary>A vertex's skinned position and normal for the given bone frames.</summary>
    public (Vector3 p, Vector3 n) DeformedPN(int i, Matrix4x4[] bones)
    {
        Vector3 p = Vector3.Zero, n = Vector3.Zero;
        float[] h = new float[2], e = new float[2]; TwistAngles(bones, h, e);
        for (int k = 0; k < 4; k++)
        {
            float w = aW[i * 4 + k]; if (w <= 0) continue;
            var m = bones[aBone[i * 4 + k]];
            p += Vector3.Transform(Local(i * 4 + k, h, e), m) * w; n += Vector3.TransformNormal(LocalN(i * 4 + k, h, e), m) * w;
        }
        return (RoundJoint(i, bones, p), n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitY);
    }

    /// <summary>Where a vertex of the sculpted mesh is for the given bone frames (linear blend skinning).</summary>
    public Vector3 Deformed(int i, Matrix4x4[] bones)
    {
        Vector3 p = Vector3.Zero;
        float[] h = new float[2], e = new float[2]; TwistAngles(bones, h, e);
        for (int k = 0; k < 4; k++)
        {
            float w = aW[i * 4 + k];
            if (w > 0) p += Vector3.Transform(Local(i * 4 + k, h, e), bones[aBone[i * 4 + k]]) * w;
        }
        return RoundJoint(i, bones, p);
    }

    Vector3 Local(int o, float[] h, float[] e) => aTwS[o] < 0 ? aLocal[o] : Twist(aLocal[o], aTwS[o], aTwT[o], h, e);
    Vector3 LocalN(int o, float[] h, float[] e) => aTwS[o] < 0 ? aNLocal[o] : Twist(aNLocal[o], aTwS[o], aTwT[o], h, e);

    void DeformAsset()
    {
        TwistAngles(World, twH, twE);
        // linear blend skinning, split across the CPU cores in chunks
        float* V = mesh.Vertices, N = mesh.Normals;
        nint vp = (nint)V, np = (nint)N;
#if LASTBELL_ANDROID
        // phones mix fast and slow cores: with one chunk a core, every frame waits for the slowest one;
        // twice as many smaller chunks let the fast cores pick up the slack
        int chunks = Math.Max(1, Math.Min(Environment.ProcessorCount * 2, vcount / 1200));
#else
        int chunks = Math.Max(1, Math.Min(Environment.ProcessorCount, vcount / 2500));
#endif
        if (chunks == 1) { DeformRange(0, vcount, V, N); return; }
        Parallel.For(0, chunks, c =>
        {
            int a = vcount * c / chunks, b = vcount * (c + 1) / chunks;
            DeformRange(a, b, (float*)vp, (float*)np);
        });
    }

    void DeformRange(int from, int to, float* V, float* N)
    {
        for (int i = from; i < to; i++)
        {
            Vector3 p = Vector3.Zero, n = Vector3.Zero;
            int o = i * 4;
            int jb = aJoint != null && JointBlend ? aJoint[i] : -1;
            Vector3 jc = jb >= 0 ? World[jb].Translation : default, jdir = Vector3.Zero; float jlen = 0;
            for (int k = 0; k < 4; k++)
            {
                float w = aW[o + k];
                if (w <= 0) continue;
                ref var m = ref World[aBone[o + k]];
                int ts = aTwS[o + k];
                if (ts < 0)
                {
                    var q = Vector3.Transform(aLocal[o + k], m);
                    p += q * w;
                    n += Vector3.TransformNormal(aNLocal[o + k], m) * w;
                    if (jb >= 0)
                    {   // the same point, as a direction and a distance from the joint (see RoundJoint)
                        var r = q - jc; float rl = r.Length();
                        if (rl > 1e-6f) jdir += r * (w / rl);
                        jlen += rl * w;
                    }
                }
                else
                {
                    float tt = aTwT[o + k];
                    p += Vector3.Transform(Twist(aLocal[o + k], ts, tt, twH, twE), m) * w;
                    n += Vector3.TransformNormal(Twist(aNLocal[o + k], ts, tt, twH, twE), m) * w;
                }
            }
            if (jb >= 0) { float dl = jdir.Length(); if (dl > 0.2f) p = jc + jdir * (jlen / dl); }
            float l = n.Length(); if (l > 1e-6f) n /= l;
            V[i * 3] = p.X; V[i * 3 + 1] = p.Y; V[i * 3 + 2] = p.Z;
            N[i * 3] = n.X; N[i * 3 + 1] = n.Y; N[i * 3 + 2] = n.Z;
        }
    }

    /// <summary>A vertex blended round its joint (see aJoint): each bone's place for it as a direction and a distance
    /// from the joint centre, averaged apart. Others (and with JointBlend off) keep the plain blend p.</summary>
    Vector3 RoundJoint(int i, Matrix4x4[] bones, Vector3 p)
    {
        int jb = aJoint != null && JointBlend ? aJoint[i] : -1;
        if (jb < 0) return p;
        var c = bones[jb].Translation;
        Vector3 dir = Vector3.Zero; float len = 0; int o = i * 4;
        for (int k = 0; k < 4; k++)
        {
            float w = aW[o + k];
            if (w <= 0) continue;
            var q = Vector3.Transform(aLocal[o + k], bones[aBone[o + k]]) - c;   // (no twisting bones at hips or knees)
            float ql = q.Length();
            if (ql > 1e-6f) dir += q / ql * w;
            len += ql * w;
        }
        float dl = dir.Length();
        return dl > 0.2f ? c + dir / dl * len : p;               // (near-opposite directions: the plain blend)
    }

    float PoseSum()
    {
        float s = 0;
        for (int i = 0; i < BoneCount; i++) { var m = World[i]; s += (m.M41 + m.M42 * 3 + m.M43 * 7 + m.M11 * 13 + m.M22 * 17 + m.M33 * 19 + m.M21 * 23) * (i + 1); }
        return s;
    }

    public readonly Matrix4x4[] World = new Matrix4x4[BoneCount];
    readonly Matrix4x4[] invBind = new Matrix4x4[BoneCount];
    readonly List<(int start, int rings)> tubes = new();
    Vector3[] local0, local1; int[] b0, b1; float[] w1;
    Vector3[] pos;
    Mesh mesh;
    int vcount;

    Skin(Look L)
    {
        // bind pose: capture the rest-pose bone frames from the rig itself (nothing is drawn)
        var bind = new Matrix4x4[BoneCount];
        Rig.Capture(L, bind);
        for (int i = 0; i < BoneCount; i++) Matrix4x4.Invert(bind[i], out invBind[i]);

        var rings = new List<Ring>();
        BuildTorso(L, rings);
        BuildArm(L, +1, rings); BuildArm(L, -1, rings);
        BuildLeg(L, +1, rings); BuildLeg(L, -1, rings);

        vcount = rings.Count * Seg;
        local0 = new Vector3[vcount]; local1 = new Vector3[vcount]; b0 = new int[vcount]; b1 = new int[vcount]; w1 = new float[vcount];
        pos = new Vector3[vcount];
        var cols = new Color[vcount];
        for (int r = 0; r < rings.Count; r++)
        {
            var ring = rings[r];
            for (int j = 0; j < Seg; j++)
            {
                float a = j / (float)Seg * MathF.Tau;
                var p = ring.C + new Vector3(MathF.Cos(a) * ring.Rx, 0, MathF.Sin(a) * ring.Rz);
                int v = r * Seg + j;
                b0[v] = ring.B0; b1[v] = ring.B1; w1[v] = ring.W1;
                local0[v] = Vector3.Transform(p, invBind[ring.B0]);
                local1[v] = Vector3.Transform(p, invBind[ring.B1]);
                cols[v] = ring.Col;
            }
        }

        // GPU mesh
        int tris = 0;
        foreach (var t in tubes) tris += (t.rings - 1) * Seg * 2;
        mesh = new Mesh { VertexCount = vcount, TriangleCount = tris };
        mesh.Vertices = (float*)NativeMemory.AllocZeroed((nuint)(vcount * 3 * 4));
        mesh.Normals = (float*)NativeMemory.AllocZeroed((nuint)(vcount * 3 * 4));
        mesh.Colors = (byte*)NativeMemory.AllocZeroed((nuint)(vcount * 4));
        mesh.Indices = (ushort*)NativeMemory.AllocZeroed((nuint)(tris * 3 * 2));
        for (int v = 0; v < vcount; v++) { mesh.Colors[v * 4] = cols[v].R; mesh.Colors[v * 4 + 1] = cols[v].G; mesh.Colors[v * 4 + 2] = cols[v].B; mesh.Colors[v * 4 + 3] = 255; }
        int k = 0;
        foreach (var (start, n) in tubes)
            for (int r = 0; r < n - 1; r++)
                for (int j = 0; j < Seg; j++)
                {
                    int a = (start + r) * Seg + j, b = (start + r) * Seg + (j + 1) % Seg;
                    int c = (start + r + 1) * Seg + j, d = (start + r + 1) * Seg + (j + 1) % Seg;
                    mesh.Indices[k++] = (ushort)a; mesh.Indices[k++] = (ushort)c; mesh.Indices[k++] = (ushort)b;
                    mesh.Indices[k++] = (ushort)b; mesh.Indices[k++] = (ushort)c; mesh.Indices[k++] = (ushort)d;
                }
        Deform();
        UploadMesh(ref mesh, true);
    }

    // ------------------------------------------------------------------ shape definition (bind pose, metres)
    void Tube(List<Ring> rings, List<Ring> t) { tubes.Add((rings.Count, t.Count)); rings.AddRange(t); }
    static Ring R(Vector3 c, float rx, float rz, Color col, int b0, int b1 = -1, float w1 = 0) => new() { C = c, Rx = rx, Rz = rz, Col = col, B0 = b0, B1 = b1 < 0 ? b0 : b1, W1 = w1 };

    void BuildTorso(Look L, List<Ring> rings)
    {
        float W = L.Width, M = L.Muscle, b = L.Belly, H = Rig.HipH;
        var pants = L.Kurta ? L.Shirt : L.Pants; var shirt = L.Shirt; var skin = L.Skin;
        var t = new List<Ring>
        {
            R(new(0, H - 0.115f, -0.01f), 0.06f * W, 0.05f, pants, Pelvis),
            R(new(0, H - 0.065f, -0.004f), 0.145f * W, 0.088f, pants, Pelvis),
            R(new(0, H - 0.03f, 0.0f), 0.163f * W, 0.104f + b * 0.2f, pants, Pelvis),
            R(new(0, H + 0.03f, 0.0f), 0.166f * W, 0.106f + b * 0.35f, pants, Pelvis),
            R(new(0, H + 0.068f, 0.0f), 0.164f * W, 0.104f + b * 0.45f, pants, Pelvis, Abd, 0.3f),
            R(new(0, H + 0.075f, 0.0f), 0.163f * W, 0.104f + b * 0.5f, shirt, Pelvis, Abd, 0.4f),
            R(new(0, H + 0.15f, 0.006f + b * 0.5f), 0.159f * W, 0.1f + b, shirt, Abd),
            R(new(0, H + 0.22f, 0.006f + b * 0.45f), 0.158f * W, 0.099f + b * 0.8f, shirt, Abd, Chest, 0.3f),
            R(new(0, H + 0.29f, 0.008f + b * 0.2f), 0.166f * W * M, 0.104f + b * 0.4f, shirt, Abd, Chest, 0.7f),
            R(new(0, H + 0.36f, 0.012f), 0.176f * W * M, 0.112f, shirt, Chest),
            R(new(0, H + 0.42f, 0.012f), 0.181f * W * M, 0.113f, shirt, Chest),
            R(new(0, H + 0.465f, 0.0f), 0.178f * W * M, 0.104f, shirt, Chest),
            R(new(0, H + 0.5f, -0.012f), 0.155f * W * M, 0.088f, shirt, Chest),
            R(new(0, H + 0.527f, -0.014f), 0.1f * W * M, 0.068f, shirt, Chest),
            R(new(0, H + 0.533f, -0.01f), 0.064f * MathF.Sqrt(M), 0.06f, skin, Chest),
            R(new(0, H + 0.575f, -0.004f), 0.055f * MathF.Sqrt(M), 0.057f, skin, Chest, Head, 0.45f),
            R(new(0, H + 0.62f, 0.004f), 0.05f, 0.053f, skin, Chest, Head, 0.85f),
            R(new(0, H + 0.665f, 0.012f), 0.046f, 0.05f, skin, Head),
        };
        Tube(rings, t);
    }

    void BuildArm(Look L, int s, List<Ring> rings)
    {
        float W = L.Width, M = L.Muscle, sw = MathF.Sqrt(W) * M, H = Rig.HipH;
        var sh = new Vector3(s * Rig.ShX * W * M, H + Rig.AbdY + Rig.ShY, Rig.AbdZ + Rig.ShZ);
        int up = s > 0 ? LUp : RUp, fo = s > 0 ? LFore : RFore;
        var skin = L.Skin; var sleeve = L.Sleeve;
        bool longS = L.LongSleeves;
        Color C(float dy) => longS ? sleeve : (dy > -0.155f ? sleeve : skin);
        float Sl(float dy) => !longS && dy > -0.155f ? 1.12f : (longS ? 1.06f : 1f);
        var t = new List<Ring>();
        void Add(float dy, float rx, float rz, int bA, int bB, float w, float inward = 0, float colDy = float.NaN)
        {
            float cd = float.IsNaN(colDy) ? dy : colDy;
            float k = Sl(cd);
            t.Add(R(sh + new Vector3(-s * inward, dy, 0), rx * sw * k, rz * sw * k, C(cd), bA, bB, w));
        }
        Add(0.05f, 0.042f, 0.062f, Chest, up, 0.1f, 0.03f);
        Add(0.02f, 0.058f, 0.068f, Chest, up, 0.4f, 0.008f);
        Add(-0.03f, 0.062f, 0.066f, Chest, up, 0.8f);
        Add(-0.09f, 0.055f, 0.058f, up, up, 0);
        Add(-0.15f, 0.051f, 0.054f, up, up, 0);
        if (!longS) { Add(-0.152f, 0.051f, 0.054f, up, up, 0, 0, -0.2f); }
        Add(-0.2f, 0.048f, 0.05f, up, up, 0);
        Add(-0.245f, 0.043f, 0.046f, up, fo, 0.15f);
        Add(-0.28f, 0.041f, 0.043f, up, fo, 0.5f);
        Add(-0.315f, 0.043f, 0.046f, up, fo, 0.88f);
        Add(-0.37f, 0.043f, 0.045f, fo, fo, 0);
        Add(-0.44f, 0.036f, 0.038f, fo, fo, 0);
        if (longS) { Add(-0.48f, 0.035f, 0.037f, fo, fo, 0); t.Add(R(sh + new Vector3(0, -0.482f, 0), 0.031f * sw, 0.033f * sw, skin, fo)); }
        t.Add(R(sh + new Vector3(0, -0.5f, 0), 0.031f * sw, 0.033f * sw, skin, fo));
        t.Add(R(sh + new Vector3(0, -0.528f, 0), 0.028f * sw, 0.03f * sw, skin, fo));
        Tube(rings, t);
    }

    void BuildLeg(Look L, int s, List<Ring> rings)
    {
        float W = L.Width, tt = MathF.Sqrt(W) * L.Muscle, H = Rig.HipH;
        var hip = new Vector3(s * Rig.HipX * W, H - Rig.HipDrop, Rig.HipZ);
        int th = s > 0 ? LThigh : RThigh, sn = s > 0 ? LShin : RShin;
        var pants = L.Pants;
        var t = new List<Ring>();
        void Add(float dy, float rx, float rz, float z, int bA, int bB, float w) => t.Add(R(hip + new Vector3(0, dy, z), rx * tt, rz * tt, pants, bA, bB, w));
        Add(0.05f, 0.084f, 0.092f, 0, Pelvis, Pelvis, 0);
        Add(-0.01f, 0.088f, 0.093f, 0.004f, Pelvis, th, 0.55f);
        Add(-0.07f, 0.086f, 0.088f, 0.008f, th, th, 0);
        Add(-0.18f, 0.08f, 0.08f, 0.01f, th, th, 0);
        Add(-0.3f, 0.068f, 0.068f, 0.006f, th, th, 0);
        Add(-0.39f, 0.059f, 0.061f, 0.004f, th, sn, 0.15f);
        Add(-0.43f, 0.056f, 0.059f, 0.006f, th, sn, 0.5f);
        Add(-0.47f, 0.055f, 0.057f, 0.0f, th, sn, 0.85f);
        Add(-0.55f, 0.057f, 0.06f, -0.01f, sn, sn, 0);
        Add(-0.64f, 0.052f, 0.054f, -0.008f, sn, sn, 0);
        Add(-0.72f, 0.047f, 0.048f, -0.003f, sn, sn, 0);
        Add(-0.785f, 0.05f, 0.053f, -0.004f, sn, sn, 0);
        Add(-0.8f, 0.03f, 0.034f, 0, sn, sn, 0);
        Tube(rings, t);
    }

    // ------------------------------------------------------------------ per frame
    void Deform()
    {
        for (int v = 0; v < vcount; v++)
        {
            float w = w1[v];
            var p0 = Vector3.Transform(local0[v], World[b0[v]]);
            pos[v] = w <= 0 ? p0 : Vector3.Lerp(p0, Vector3.Transform(local1[v], World[b1[v]]), w);
        }
        float* V = mesh.Vertices, N = mesh.Normals;
        for (int v = 0; v < vcount; v++) { V[v * 3] = pos[v].X; V[v * 3 + 1] = pos[v].Y; V[v * 3 + 2] = pos[v].Z; }
        foreach (var (start, n) in tubes)
            for (int r = 0; r < n; r++)
            {
                int rp = Math.Max(0, r - 1), rn = Math.Min(n - 1, r + 1);
                var centre = Vector3.Zero;
                for (int j = 0; j < Seg; j++) centre += pos[(start + r) * Seg + j];
                centre /= Seg;
                for (int j = 0; j < Seg; j++)
                {
                    int v = (start + r) * Seg + j;
                    var along = pos[(start + rn) * Seg + j] - pos[(start + rp) * Seg + j];
                    var around = pos[(start + r) * Seg + (j + 1) % Seg] - pos[(start + r) * Seg + (j + Seg - 1) % Seg];
                    var nrm = Vector3.Cross(around, along);
                    float l = nrm.Length();
                    nrm = l > 1e-8f ? nrm / l : Vector3.UnitY;
                    if (Vector3.Dot(nrm, pos[v] - centre) < 0) nrm = -nrm;
                    N[v * 3] = nrm.X; N[v * 3 + 1] = nrm.Y; N[v * 3 + 2] = nrm.Z;
                }
            }
    }

    /// <summary>Milliseconds spent skinning since the last reset (profiling).</summary>
    public static double ProfDeform;
    public void Draw(float flash)
    {
        if (fromAsset)
        {
            // the shadow pass and the main pass draw the same pose: skin it only once
            float sum = PoseSum();
            if (sum != lastSum || lastBlend != JointBlend)
            {
                lastSum = sum; lastBlend = JointBlend;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                DeformAsset();
                ProfDeform += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                UpdateMeshBuffer(mesh, 0, mesh.Vertices, vcount * 12, 0);
                UpdateMeshBuffer(mesh, 2, mesh.Normals, vcount * 12, 0);
            }
            Gfx.DrawSkinMesh(mesh, flash);
            return;
        }
        Deform();
        UpdateMeshBuffer(mesh, 0, mesh.Vertices, vcount * 12, 0);
        UpdateMeshBuffer(mesh, 2, mesh.Normals, vcount * 12, 0);
        Gfx.DrawSkinMesh(mesh, flash);
    }
}
