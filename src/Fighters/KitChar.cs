using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>
/// Kit characters: a rigged, textured character file (assets/kit/NAME.glb) drawn in place of the sculpted
/// vertex-colour body, driven by the game's own skeleton.
///
/// The file standard (tools/kit/make_game_glb.py writes it): a binary glTF with one skin on a Mixamo-named
/// skeleton, bind pose a T-pose, +Y up, facing +Z, metres; per primitive POSITION, NORMAL, TEXCOORD_0, JOINTS_0,
/// WEIGHTS_0 and 16-bit indices; materials named Skin, HairLocks, Hair, Eyes, Teeth, Tongue, Lashes, Brows, Top,
/// Bottom, Shoes with colour / normal / occlusion-roughness textures; optional face shapes (ARKit names).
///
/// How it is driven: nothing of the file's own skeleton is animated. Each of its joints is tied to one of the
/// game's 47 bones (LeftForeArm to forearm.L, Spine2 to chest, ...). When a character is bound to a Look, the
/// file's T-pose is laid onto that Look's own rest pose joint by joint (limbs are turned from the T-pose into
/// the game's A-pose and moved onto the game's joints), which gives one fixed matrix per joint; every frame a
/// joint's skinning matrix is that fixed matrix times the game bone's current frame. So the kit body makes
/// exactly the moves the game's body makes - fists land where the game put them and feet stay on the floor -
/// and the skinning itself runs in the vertex shader.
/// </summary>
public unsafe class KitModel
{
    public class Part
    {
        public string Material; public int Kind; public Mesh Mesh; public Material Mat; public bool TwoSided, HasNrm, HasOrm, HasAlb;
        public Vector3 Avg = Vector3.One;                    // average colour of the colour texture (for re-tinting cloth)
        public Vector3[] BasePos; public (int[] idx, Vector3[] d)[] Morph; public float[] LastW;
    }
    public string Name; public readonly List<Part> Parts = new();
    public string[] Joints; public Vector3[] JointPos; public int[] JointParent; public string[] Shapes = Array.Empty<string>();
    public int Triangles;

    // the file's own node tree and animations (played as they are by games that are not fights: Viewwor.Trail)
    public float Unit = 1;                 // what the file was scaled by to bring its hips a metre up
    public Matrix4x4[] Ibm;                // per joint: from the (scaled) mesh to the joint's own frame, in the file's units
    public int[] JointNode, NodeParent; public Vector3[] NodeT, NodeS; public Quaternion[] NodeR; public string[] NodeName;
    public readonly Dictionary<string, KitAnim> Anims = new();

    // material kinds, as the shader knows them
    public const int Cloth = 0, SkinK = 1, HairK = 2, Eye = 3, Mouth = 4, Lash = 5, Brow = 6, Shoe = 7;
    static int KindOf(string m) => m switch { "Skin" => SkinK, "HairLocks" or "Hair" => HairK, "Eyes" => Eye, "Teeth" or "Tongue" => Mouth, "Lashes" => Lash, "Brows" => Brow, "Shoes" => Shoe, _ => Cloth };

    static readonly Dictionary<string, KitModel> loaded = new();
    public static KitModel Get(string name)
    {
        if (loaded.TryGetValue(name, out var m)) return m;
        // (a name is a file of assets/kit; a path - anything with a slash or ending in .glb - is a file of the game's own folder)
        string path = name.Contains('/') || name.Contains('\\') || name.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) ? GameDef.Resolve(name) : Path.Combine(GamePaths.Root, "assets", "kit", name + ".glb");
        try { m = File.Exists(path) ? new KitModel(name, File.ReadAllBytes(path)) : null; }
        catch (Exception e) { TraceLog(TraceLogLevel.Warning, $"LASTBELL: kit character {name} not loaded: {e.Message}"); m = null; }
        if (m != null) TraceLog(TraceLogLevel.Info, $"LASTBELL: kit character {name}: {m.Parts.Count} parts, {m.Triangles} triangles, {m.Joints.Length} joints, {m.Shapes.Length} face shapes");
        loaded[name] = m; return m;
    }

    static readonly HashSet<string> mixamo = new() { "Hips", "Spine", "Spine1", "Spine2", "Neck", "Head", "HeadTop_End", "Jaw", "LeftEye", "RightEye" };
    /// <summary>A joint's name in the form the loader works with (Mixamo's: Hips, Spine1, LeftForeArm, RightUpLeg ...),
    /// from the forms other tools write: "mixamorig:LeftArm"; Unity / VRM humanoid (LeftUpperArm, LeftLowerLeg, Chest,
    /// UpperChest, LeftToes; VRoid's J_Bip_L_UpperArm); Unreal's mannequin (pelvis, spine_01, upperarm_l, calf_r,
    /// ball_l); Blender-style (upper_arm.L, forearm.R, thigh.L, shin.R, spine.001). Anything else is left as it is
    /// (fingers, extras: they ride on the bone they hang from).</summary>
    public static string Canon(string raw)
    {
        string n = raw ?? ""; int c = n.LastIndexOf(':'); if (c >= 0) n = n[(c + 1)..];
        if (n.StartsWith("mixamorig", StringComparison.OrdinalIgnoreCase)) n = n[9..].TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '_', ':');
        if (mixamo.Contains(n) || n.StartsWith("Left") && n.Length > 4 && char.IsUpper(n[4]) && !n.Contains("Upper") && !n.Contains("Lower") && !n.EndsWith("Toes") || n.StartsWith("Right") && n.Length > 5 && char.IsUpper(n[5]) && !n.Contains("Upper") && !n.Contains("Lower") && !n.EndsWith("Toes")) return n;
        string low = n.ToLowerInvariant(), side = "";
        bool unreal = low.Contains("_0") || low.EndsWith("_l") || low.EndsWith("_r");
        if (low.StartsWith("j_bip_") || low.StartsWith("j_sec_") || low.StartsWith("j_adj_")) { low = low[6..]; if (low.StartsWith("c_")) low = low[2..]; else if (low.StartsWith("l_")) { side = "Left"; low = low[2..]; } else if (low.StartsWith("r_")) { side = "Right"; low = low[2..]; } }
        foreach (var (suf, sd) in new[] { (".l", "Left"), ("_l", "Left"), ("-l", "Left"), (" l", "Left"), (".left", "Left"), ("_left", "Left"), (".r", "Right"), ("_r", "Right"), ("-r", "Right"), (" r", "Right"), (".right", "Right"), ("_right", "Right") })
            if (side == "" && low.EndsWith(suf)) { side = sd; low = low[..^suf.Length]; }
        if (side == "" && low.StartsWith("left")) { side = "Left"; low = low[4..]; } else if (side == "" && low.StartsWith("right")) { side = "Right"; low = low[5..]; }
        string digits = new string(low.Where(char.IsDigit).ToArray()); int num = digits.Length > 0 && int.TryParse(digits, out int dn) ? dn : 0;
        string core = new string(low.Where(char.IsLetter).ToArray());
        switch (core)
        {
            case "hips": case "pelvis": case "hip": return "Hips";
            case "spine": { int k = unreal && digits.Length > 0 ? num - 1 : num; return k <= 0 ? "Spine" : k == 1 ? "Spine1" : "Spine2"; }
            case "chest": return "Spine1";
            case "upperchest": return "Spine2";
            case "neck": return "Neck";
            case "head": return "Head";
            case "shoulder": case "clavicle": case "collar": return side + "Shoulder";
            case "upperarm": case "arm": return side == "" ? n : side + "Arm";
            case "lowerarm": case "forearm": return side + "ForeArm";
            case "hand": return side == "" ? n : side + "Hand";
            case "upperleg": case "thigh": case "upleg": return side + "UpLeg";
            case "lowerleg": case "calf": case "shin": case "leg": return side == "" ? n : side + "Leg";
            case "foot": return side == "" ? n : side + "Foot";
            case "toes": case "toe": case "ball": case "toebase": return side + "ToeBase";
        }
        return n;
    }

    KitModel(string name, byte[] glb)
    {
        Name = name;
        if (BitConverter.ToUInt32(glb, 0) != 0x46546C67) throw new InvalidDataException("not a binary glTF");
        int jl = BitConverter.ToInt32(glb, 12);
        using var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(glb, 20, jl));
        int bin = 20 + jl + 8;
        var J = doc.RootElement; var accs = J.GetProperty("accessors"); var views = J.GetProperty("bufferViews");
        (int off, int count, int ctype) Acc(int i)
        {
            var a = accs[i]; var v = views[a.GetProperty("bufferView").GetInt32()];
            int o = bin + (v.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0) + (a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
            return (o, a.GetProperty("count").GetInt32(), a.GetProperty("componentType").GetInt32());
        }
        float[] Floats(int i, int n) { var (o, c, t) = Acc(i); if (t != 5126) throw new InvalidDataException("float accessor expected"); int st = Stride(i); var f = new float[c * n]; if (st == 0 || st == n * 4) Buffer.BlockCopy(glb, o, f, 0, c * n * 4); else for (int k = 0; k < c; k++) Buffer.BlockCopy(glb, o + k * st, f, k * n * 4, n * 4); return f; }
        // (files from other tools: interleaved buffers, weights as normalised bytes or shorts, 16-bit joint numbers,
        // 8- or 32-bit indices - read into the one form the loader uses)
        int Stride(int i) { var v = views[accs[i].GetProperty("bufferView").GetInt32()]; return v.TryGetProperty("byteStride", out var bs) ? bs.GetInt32() : 0; }
        float[] FloatsAny(int i, int n)
        {
            var (o, c, t) = Acc(i); if (t == 5126) return Floats(i, n);
            int sz = t == 5121 ? 1 : t == 5123 ? 2 : throw new InvalidDataException("float, byte or short accessor expected"); int st = Stride(i); if (st == 0) st = sz * n;
            var f = new float[c * n];
            for (int k = 0; k < c; k++) for (int q = 0; q < n; q++) f[k * n + q] = sz == 1 ? glb[o + k * st + q] / 255f : BitConverter.ToUInt16(glb, o + k * st + q * 2) / 65535f;
            return f;
        }
        byte[] Joints4(int i)
        {
            var (o, c, t) = Acc(i); int sz = t == 5121 ? 1 : t == 5123 ? 2 : throw new InvalidDataException("8- or 16-bit joint numbers expected"); int st = Stride(i); if (st == 0) st = sz * 4;
            var b = new byte[c * 4];
            for (int k = 0; k < c; k++) for (int q = 0; q < 4; q++) { int v = sz == 1 ? glb[o + k * st + q] : BitConverter.ToUInt16(glb, o + k * st + q * 2); if (v > 255) throw new InvalidDataException("more than 256 joints"); b[k * 4 + q] = (byte)v; }
            return b;
        }
        int[] Ints(int i) { var (o, c, t) = Acc(i); var r = new int[c]; for (int k = 0; k < c; k++) r[k] = t == 5125 ? (int)BitConverter.ToUInt32(glb, o + k * 4) : t == 5123 ? BitConverter.ToUInt16(glb, o + k * 2) : glb[o + k]; return r; }

        // skeleton: joint names, rest positions (from the inverse bind matrices) and parents
        var skin = J.GetProperty("skins")[0]; var nodes = J.GetProperty("nodes");
        var jn = skin.GetProperty("joints").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        var ibm = Floats(skin.GetProperty("inverseBindMatrices").GetInt32(), 16);
        Joints = new string[jn.Length]; JointPos = new Vector3[jn.Length]; JointParent = new int[jn.Length];
        var nodeToJoint = new Dictionary<int, int>();
        for (int k = 0; k < jn.Length; k++)
        {
            string nm = nodes[jn[k]].TryGetProperty("name", out var nme) ? nme.GetString() ?? "" : "";
            Joints[k] = Canon(nm); nodeToJoint[jn[k]] = k; JointParent[k] = -1;
            // glTF matrices are column-major for column vectors; read in order they are System.Numerics row-vector matrices
            var m = new Matrix4x4(ibm[k * 16], ibm[k * 16 + 1], ibm[k * 16 + 2], ibm[k * 16 + 3], ibm[k * 16 + 4], ibm[k * 16 + 5], ibm[k * 16 + 6], ibm[k * 16 + 7],
                ibm[k * 16 + 8], ibm[k * 16 + 9], ibm[k * 16 + 10], ibm[k * 16 + 11], ibm[k * 16 + 12], ibm[k * 16 + 13], ibm[k * 16 + 14], ibm[k * 16 + 15]);
            Matrix4x4.Invert(m, out var bind); JointPos[k] = bind.Translation;
        }
        for (int k = 0; k < jn.Length; k++)
            if (nodes[jn[k]].TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) if (nodeToJoint.TryGetValue(c.GetInt32(), out int cj)) JointParent[cj] = k;

        // (a file in centimetres, or of a child or a giant: brought to a body whose hips are a metre up, the size the
        // game's own skeleton is laid out at - the Look then scales it to the character's height like any other)
        float unit = 1; { int hj = Array.IndexOf(Joints, "Hips"); if (hj < 0) throw new InvalidDataException("no hips joint found (joint names: " + string.Join(", ", Joints.Take(10)) + " ...) - see docs/GAMES.md for the names understood"); float hy = JointPos[hj].Y; if (hy > 1e-4f && (hy < 0.7f || hy > 1.25f)) unit = 0.98f / hy; }
        if (unit != 1) for (int k = 0; k < JointPos.Length; k++) JointPos[k] *= unit;
        Unit = unit; JointNode = jn;
        {
            int nn = nodes.GetArrayLength();
            NodeParent = new int[nn]; NodeT = new Vector3[nn]; NodeS = new Vector3[nn]; NodeR = new Quaternion[nn]; NodeName = new string[nn];
            Array.Fill(NodeParent, -1);
            for (int i = 0; i < nn; i++)
            {
                var nd = nodes[i]; NodeS[i] = Vector3.One; NodeR[i] = Quaternion.Identity;
                NodeName[i] = nd.TryGetProperty("name", out var nme2) ? nme2.GetString() ?? "" : "";
                if (nd.TryGetProperty("matrix", out var mx))
                {
                    var f = mx.EnumerateArray().Select(e => e.GetSingle()).ToArray();
                    var m4 = new Matrix4x4(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15]);
                    Matrix4x4.Decompose(m4, out NodeS[i], out NodeR[i], out NodeT[i]);
                }
                if (nd.TryGetProperty("translation", out var tr)) NodeT[i] = new Vector3(tr[0].GetSingle(), tr[1].GetSingle(), tr[2].GetSingle());
                if (nd.TryGetProperty("rotation", out var ro)) NodeR[i] = new Quaternion(ro[0].GetSingle(), ro[1].GetSingle(), ro[2].GetSingle(), ro[3].GetSingle());
                if (nd.TryGetProperty("scale", out var sc)) NodeS[i] = new Vector3(sc[0].GetSingle(), sc[1].GetSingle(), sc[2].GetSingle());
                if (nd.TryGetProperty("children", out var chs)) foreach (var c in chs.EnumerateArray()) NodeParent[c.GetInt32()] = i;
            }
            Ibm = new Matrix4x4[jn.Length];
            for (int k = 0; k < jn.Length; k++)
                Ibm[k] = Matrix4x4.CreateScale(1f / unit) * new Matrix4x4(ibm[k * 16], ibm[k * 16 + 1], ibm[k * 16 + 2], ibm[k * 16 + 3], ibm[k * 16 + 4], ibm[k * 16 + 5], ibm[k * 16 + 6], ibm[k * 16 + 7],
                    ibm[k * 16 + 8], ibm[k * 16 + 9], ibm[k * 16 + 10], ibm[k * 16 + 11], ibm[k * 16 + 12], ibm[k * 16 + 13], ibm[k * 16 + 14], ibm[k * 16 + 15]);
            if (J.TryGetProperty("animations", out var ans))
                foreach (var an in ans.EnumerateArray())
                {
                    var ka = new KitAnim { Name = an.TryGetProperty("name", out var ann) ? ann.GetString() ?? "" : "" };
                    var smp = an.GetProperty("samplers");
                    foreach (var ch in an.GetProperty("channels").EnumerateArray())
                    {
                        var tg = ch.GetProperty("target"); if (!tg.TryGetProperty("node", out var tn)) continue;
                        string path = tg.GetProperty("path").GetString(); int pi = path == "translation" ? 0 : path == "rotation" ? 1 : path == "scale" ? 2 : -1;
                        if (pi < 0) continue;
                        var sm = smp[ch.GetProperty("sampler").GetInt32()];
                        string interp = sm.TryGetProperty("interpolation", out var ip) ? ip.GetString() : "LINEAR";
                        int w = pi == 1 ? 4 : 3;
                        var times = Floats(sm.GetProperty("input").GetInt32(), 1); var vals = Floats(sm.GetProperty("output").GetInt32(), w);
                        if (interp == "CUBICSPLINE")
                        {   // (in-tangent, value, out-tangent per key: the values are used, joined by straight lines)
                            var v2 = new float[times.Length * w];
                            for (int k = 0; k < times.Length; k++) Array.Copy(vals, (k * 3 + 1) * w, v2, k * w, w);
                            vals = v2;
                        }
                        if (times.Length == 0) continue;
                        ka.Chans.Add(new KitAnim.Chan { Node = tn.GetInt32(), Path = pi, Times = times, Vals = vals, Step = interp == "STEP" });
                        ka.Length = MathF.Max(ka.Length, times[^1]);
                    }
                    if (ka.Chans.Count > 0) Anims[ka.Name] = ka;
                }
        }
        // textures, decoded once each
        var texCache = new Dictionary<int, (Texture2D t, Vector3 avg)>();
        (Texture2D t, Vector3 avg) Tex(JsonElement parent, string prop)
        {
            if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(prop, out var ti)) return default;
            int src = J.GetProperty("textures")[ti.GetProperty("index").GetInt32()].GetProperty("source").GetInt32();
            if (texCache.TryGetValue(src, out var done)) return done;
            if (!J.GetProperty("images")[src].TryGetProperty("bufferView", out var ibv)) return default;      // (an image kept outside the file: not read)
            var v = views[ibv.GetInt32()];
            var data = new byte[v.GetProperty("byteLength").GetInt32()];
            Buffer.BlockCopy(glb, bin + (v.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0), data, 0, data.Length);
            var r = StbImageSharp.ImageResult.FromMemory(data, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
            double sr = 0, sg = 0, sb = 0; int n = r.Width * r.Height, step = Math.Max(1, n / 4096), cnt = 0;
            for (int i = 0; i < n; i += step)
            {   // (only the painted part: the unused background of a UV layout is black)
                if (r.Data[i * 4] + r.Data[i * 4 + 1] + r.Data[i * 4 + 2] < 36) continue;
                sr += r.Data[i * 4]; sg += r.Data[i * 4 + 1]; sb += r.Data[i * 4 + 2]; cnt++;
            }
            cnt = Math.Max(cnt, 1);
            Texture2D t;
            fixed (byte* px = r.Data) t = LoadTextureFromImage(new Image { Data = px, Width = r.Width, Height = r.Height, Mipmaps = 1, Format = PixelFormat.UncompressedR8G8B8A8 });
            GenTextureMipmaps(ref t); SetTextureFilter(t, TextureFilter.Trilinear); SetTextureWrap(t, TextureWrap.Repeat);
            return texCache[src] = (t, new Vector3((float)(sr / cnt / 255), (float)(sg / cnt / 255), (float)(sb / cnt / 255)));
        }

        JsonElement mats = J.TryGetProperty("materials", out var mte) ? mte : default;
        foreach (var mesh in J.GetProperty("meshes").EnumerateArray())
        {
            string[] shapes = mesh.TryGetProperty("extras", out var ex) && ex.TryGetProperty("targetNames", out var tn) ? tn.EnumerateArray().Select(e => e.GetString()).ToArray() : Array.Empty<string>();
            if (shapes.Length > Shapes.Length) Shapes = shapes;
            foreach (var p in mesh.GetProperty("primitives").EnumerateArray())
            {
                var at = p.GetProperty("attributes");
                if (!at.TryGetProperty("JOINTS_0", out var je) || !at.TryGetProperty("WEIGHTS_0", out var we)) continue;      // (a part with no skin: a prop in the same file)
                var pos = Floats(at.GetProperty("POSITION").GetInt32(), 3); int nv = pos.Length / 3;
                if (unit != 1) for (int i = 0; i < pos.Length; i++) pos[i] *= unit;
                var uv = at.TryGetProperty("TEXCOORD_0", out var te) ? FloatsAny(te.GetInt32(), 2) : new float[nv * 2];
                var w = FloatsAny(we.GetInt32(), 4); var jb = Joints4(je.GetInt32());
                for (int i = 0; i < nv; i++) { float sw = w[i * 4] + w[i * 4 + 1] + w[i * 4 + 2] + w[i * 4 + 3]; if (sw > 1e-6f && MathF.Abs(sw - 1) > 1e-3f) for (int q = 0; q < 4; q++) w[i * 4 + q] /= sw; }
                int[] idx = p.TryGetProperty("indices", out var ie) ? Ints(ie.GetInt32()) : Enumerable.Range(0, nv).ToArray();
                float[] nrm;
                if (at.TryGetProperty("NORMAL", out var ne)) nrm = Floats(ne.GetInt32(), 3);
                else
                {   // no normals in the file: each vertex gets the mean of its triangles'
                    nrm = new float[nv * 3];
                    for (int i = 0; i + 2 < idx.Length; i += 3)
                    {
                        Vector3 P(int k) => new(pos[idx[k] * 3], pos[idx[k] * 3 + 1], pos[idx[k] * 3 + 2]);
                        var fn = Vector3.Cross(P(i + 1) - P(i), P(i + 2) - P(i));
                        for (int q = 0; q < 3; q++) { nrm[idx[i + q] * 3] += fn.X; nrm[idx[i + q] * 3 + 1] += fn.Y; nrm[idx[i + q] * 3 + 2] += fn.Z; }
                    }
                    for (int i = 0; i < nv; i++) { var v = new Vector3(nrm[i * 3], nrm[i * 3 + 1], nrm[i * 3 + 2]); v = v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : Vector3.UnitY; nrm[i * 3] = v.X; nrm[i * 3 + 1] = v.Y; nrm[i * 3 + 2] = v.Z; }
                }
                bool expanded = nv > 65535;
                if (expanded)
                {   // more vertices than 16-bit indices reach: drawn without indices, a vertex per corner
                    int n2 = idx.Length; var p2 = new float[n2 * 3]; var n3 = new float[n2 * 3]; var u2 = new float[n2 * 2]; var w2 = new float[n2 * 4]; var j2 = new byte[n2 * 4];
                    for (int i = 0; i < n2; i++) { int v = idx[i]; Array.Copy(pos, v * 3, p2, i * 3, 3); Array.Copy(nrm, v * 3, n3, i * 3, 3); Array.Copy(uv, v * 2, u2, i * 2, 2); Array.Copy(w, v * 4, w2, i * 4, 4); Array.Copy(jb, v * 4, j2, i * 4, 4); }
                    pos = p2; nrm = n3; uv = u2; w = w2; jb = j2; nv = n2;
                }
                int ic = idx.Length;
                JsonElement mat = mats.ValueKind == JsonValueKind.Array && p.TryGetProperty("material", out var mie) ? mats[mie.GetInt32()] : default;
                JsonElement pbr = mat.ValueKind == JsonValueKind.Object && mat.TryGetProperty("pbrMetallicRoughness", out var pbe) ? pbe : default;
                var part = new Part { Material = mat.ValueKind == JsonValueKind.Object && mat.TryGetProperty("name", out var mne) ? mne.GetString() ?? "Body" : "Body" };
                part.Kind = KindOf(part.Material); part.TwoSided = part.Kind is HairK or Lash or Brow or Mouth;
                var m = new Mesh { VertexCount = nv, TriangleCount = ic / 3 };
                m.Vertices = (float*)NativeMemory.Alloc((nuint)(nv * 12)); m.Normals = (float*)NativeMemory.Alloc((nuint)(nv * 12));
                m.TexCoords = (float*)NativeMemory.Alloc((nuint)(nv * 8)); m.Tangents = (float*)NativeMemory.Alloc((nuint)(nv * 16));
                m.Colors = (byte*)NativeMemory.Alloc((nuint)(nv * 4)); m.Indices = expanded ? null : (ushort*)NativeMemory.Alloc((nuint)(ic * 2));
                Marshal.Copy(pos, 0, (nint)m.Vertices, nv * 3); Marshal.Copy(nrm, 0, (nint)m.Normals, nv * 3); Marshal.Copy(uv, 0, (nint)m.TexCoords, nv * 2);
                Marshal.Copy(w, 0, (nint)m.Tangents, nv * 4);                 // the four bone weights ride in the tangent slot,
                Marshal.Copy(jb, 0, (nint)m.Colors, nv * 4);                  // the four joint numbers in the colour slot
                if (!expanded) for (int i = 0; i < ic; i++) m.Indices[i] = (ushort)idx[i];
                if (!expanded && p.TryGetProperty("targets", out var tg) && tg.GetArrayLength() > 0)
                {   // face shapes: keep only the vertices each one moves
                    part.BasePos = new Vector3[nv];
                    for (int i = 0; i < nv; i++) part.BasePos[i] = new Vector3(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
                    part.Morph = new (int[], Vector3[])[tg.GetArrayLength()]; int ti2 = 0; bool any = false;
                    foreach (var t in tg.EnumerateArray())
                    {
                        var d = Floats(t.GetProperty("POSITION").GetInt32(), 3); var dl = new List<Vector3>();
                        var idm = new List<int>();
                        for (int i = 0; i < nv; i++) { var v = new Vector3(d[i * 3], d[i * 3 + 1], d[i * 3 + 2]) * unit; if (v.LengthSquared() > 1e-10f) { idm.Add(i); dl.Add(v); } }
                        part.Morph[ti2++] = (idm.ToArray(), dl.ToArray()); any |= idm.Count > 0;
                    }
                    if (!any) { part.Morph = null; part.BasePos = null; } else part.LastW = new float[part.Morph.Length];
                }
                UploadMesh(ref m, part.Morph != null);
                part.Mesh = m; Triangles += ic / 3;
                var mm = LoadMaterialDefault(); mm.Shader = KitChar.Shader;
                var (alb, avg) = Tex(pbr, "baseColorTexture"); var (nt, _) = Tex(mat, "normalTexture"); var (orm, _) = Tex(pbr, "metallicRoughnessTexture");
                if (alb.Id > 0) { mm.Maps[(int)MaterialMapIndex.Albedo].Texture = alb; part.Avg = avg; part.HasAlb = true; }
                if (orm.Id > 0) { mm.Maps[(int)MaterialMapIndex.Metalness].Texture = orm; part.HasOrm = true; }
                if (nt.Id > 0) { mm.Maps[(int)MaterialMapIndex.Normal].Texture = nt; part.HasNrm = true; }
                if (pbr.ValueKind == JsonValueKind.Object && pbr.TryGetProperty("baseColorFactor", out var bc))
                    mm.Maps[(int)MaterialMapIndex.Albedo].Color = new Color((byte)(255 * MathF.Pow(bc[0].GetSingle(), 1 / 2.2f)), (byte)(255 * MathF.Pow(bc[1].GetSingle(), 1 / 2.2f)), (byte)(255 * MathF.Pow(bc[2].GetSingle(), 1 / 2.2f)), (byte)255);
                part.Mat = mm; Parts.Add(part);
            }
        }
    }

    /// <summary>Applies face-shape weights (in the order of Shapes) to the parts that have them.</summary>
    public void SetFace(float[] w)
    {
        foreach (var p in Parts)
        {
            if (p.Morph == null) continue;
            bool same = true; int n = Math.Min(w.Length, p.Morph.Length);
            for (int i = 0; i < n; i++) if (MathF.Abs(w[i] - p.LastW[i]) > 0.004f) { same = false; break; }
            if (same) continue;
            float* v = p.Mesh.Vertices; var b = p.BasePos;
            for (int i = 0; i < b.Length; i++) { v[i * 3] = b[i].X; v[i * 3 + 1] = b[i].Y; v[i * 3 + 2] = b[i].Z; }
            for (int t = 0; t < n; t++)
            {
                p.LastW[t] = w[t]; if (w[t] <= 0.004f) continue;
                var (idx, d) = p.Morph[t]; float k = w[t];
                for (int i = 0; i < idx.Length; i++) { int o = idx[i] * 3; v[o] += d[i].X * k; v[o + 1] += d[i].Y * k; v[o + 2] += d[i].Z * k; }
            }
            UpdateMeshBuffer(p.Mesh, 0, v, b.Length * 12, 0);
        }
    }
}

/// <summary>A kit model bound to one character's Look (his proportions in the game's skeleton).</summary>
public unsafe class KitChar
{
    /// <summary>Draw kit characters where a Look names one (--kit on the command line, or LB_KIT=1).</summary>
    public static bool Enabled = Environment.GetEnvironmentVariable("LB_KIT") == "1";
    public static Shader Shader, DepthShader;
    const int MaxJoints = 80;
    static bool ready;
    /// <summary>Test view (LB_KITVIEW=9): the main pass drawn with the shadow-pass shader, to see its skinning.</summary>
    static readonly bool depthView = Environment.GetEnvironmentVariable("LB_KITVIEW") == "9";
    static int lBones, lKind, lFlash, lHasNrm, lHasOrm, lTint, lTintMode, lAvgCol, lAvgLum, lHead, lDBones, lDKind;
    static int lViewPos, lSunDir, lSunCol, lSky, lGround, lFog, lFogD, lLPos, lLCol, lLCount, lLightVP, lShadowMap, lShadowOn;
    static readonly Vector4[] pack = new Vector4[MaxJoints * 3];

    /// <summary>The face the next kit character drawn should wear (set by the fighter just before it draws; null = neutral).</summary>
    public static float[] Face;
    static readonly float[] neutral = new float[32];

    public static void Init()
    {
        if (ready) return;
        Shader = LoadShaderFromMemory(Gfx.FixGlsl(KitShaders.Vs), Gfx.FixGlsl(KitShaders.Fs));
        DepthShader = LoadShaderFromMemory(Gfx.FixGlsl(KitShaders.DepthVs), Gfx.FixGlsl(KitShaders.DepthFs));
        Shader.Locs[(int)ShaderLocationIndex.MatrixModel] = GetShaderLocation(Shader, "matModel");
        int L(string n) => GetShaderLocation(Shader, n);
        lBones = L("bones"); lKind = L("kind"); lFlash = L("flash"); lHasNrm = L("hasNrm"); lHasOrm = L("hasOrm"); lTint = L("tint"); lTintMode = L("tintMode"); lAvgCol = L("avgCol"); lAvgLum = L("avgLum"); lHead = L("headPos");
        lViewPos = L("viewPos"); lSunDir = L("sunDir"); lSunCol = L("sunColor"); lSky = L("ambSky"); lGround = L("ambGround"); lFog = L("fogColor"); lFogD = L("fogDensity");
        lLPos = L("lightPos"); lLCol = L("lightCol"); lLCount = L("lightCount"); lLightVP = L("lightVP"); lShadowMap = L("shadowMap"); lShadowOn = L("shadowOn");
        lDBones = GetShaderLocation(DepthShader, "bones"); lDKind = GetShaderLocation(DepthShader, "kind");
        SetShaderValue(Shader, GetShaderLocation(Shader, "debugView"), int.TryParse(Environment.GetEnvironmentVariable("LB_KITVIEW"), out int dv) ? dv : 0, ShaderUniformDataType.Int);
        ready = true;
    }

    // ---------------------------------------------------------------- the scene's light, mirrored from Gfx
    public static void ApplyEnv(Vector3 cam, Vector3 sunDir, Vector3 sunCol, Vector3 sky, Vector3 ground, Vector3 fog, float fogD, Vector4[] lpos, Vector4[] lcol, int n)
    {
        if (!Enabled) return; Init();
        SetShaderValue(Shader, lViewPos, cam, ShaderUniformDataType.Vec3); SetShaderValue(Shader, lSunDir, sunDir, ShaderUniformDataType.Vec3);
        SetShaderValue(Shader, lSunCol, sunCol, ShaderUniformDataType.Vec3); SetShaderValue(Shader, lSky, sky, ShaderUniformDataType.Vec3);
        SetShaderValue(Shader, lGround, ground, ShaderUniformDataType.Vec3); SetShaderValue(Shader, lFog, fog, ShaderUniformDataType.Vec3);
        SetShaderValue(Shader, lFogD, fogD, ShaderUniformDataType.Float);
        SetShaderValueV(Shader, lLPos, lpos, ShaderUniformDataType.Vec4, 8); SetShaderValueV(Shader, lLCol, lcol, ShaderUniformDataType.Vec4, 8);
        SetShaderValue(Shader, lLCount, n, ShaderUniformDataType.Int);
    }
    public static void ApplyShadows(int enabled, Matrix4x4 lightVP, int slot)
    {
        if (!Enabled) return; Init();
        SetShaderValue(Shader, lShadowOn, enabled, ShaderUniformDataType.Int);
        if (enabled == 0) return;
        SetShaderValueMatrix(Shader, lLightVP, lightVP);
        Rlgl.EnableShader(Shader.Id);
        Rlgl.SetUniform(lShadowMap, &slot, (int)ShaderUniformDataType.Int, 1);
    }

    // ---------------------------------------------------------------- binding a model to a Look
    static readonly Dictionary<Look, KitChar> cache = new();
    public static KitChar For(Look L)
    {
        if (!Enabled || L.Kit == null) return null;
        if (cache.TryGetValue(L, out var k)) return k;
        Init();
        var m = KitModel.Get(L.Kit);
        return cache[L] = m == null || m.Joints.Length > MaxJoints ? null : new KitChar(m, L);
    }

    readonly KitModel model; readonly Look look;
    public KitModel Model => model;
    readonly int[] bone; readonly Matrix4x4[] pre;
    readonly Vector3 topTint, bottomTint, shoeTint; readonly bool retint;

    /// <summary>Which of the game's bones a kit joint rides on, and (limbs) the next joint down, used to turn the
    /// limb from the file's T-pose to the game's rest pose.</summary>
    static (int bone, string child, int gameChild) Map(string j)
    {
        bool left = j.StartsWith("Left"); string s = left ? j[4..] : j.StartsWith("Right") ? j[5..] : j; string side = left ? "Left" : "Right";
        int hand = left ? Skin.LHand : Skin.RHand;
        switch (j)
        {
            case "Hips": return (Skin.Pelvis, null, -1);
            case "Spine": return (Skin.Abd, null, -1);
            case "Spine1": case "Spine2": case "LeftShoulder": case "RightShoulder": return (Skin.Chest, null, -1);
            case "Neck": return (Skin.Neck, null, -1);
            case "Head": case "HeadTop_End": case "Jaw": case "LeftEye": case "RightEye": return (Skin.Head, null, -1);
        }
        switch (s)
        {
            case "Arm": return (left ? Skin.LUp : Skin.RUp, side + "ForeArm", left ? Skin.LFore : Skin.RFore);
            case "ForeArm": return (left ? Skin.LFore : Skin.RFore, side + "Hand", hand);
            case "Hand": return (hand, side + "HandMiddle1", hand + 4);
            case "UpLeg": return (left ? Skin.LThigh : Skin.RThigh, side + "Leg", left ? Skin.LShin : Skin.RShin);
            case "Leg": return (left ? Skin.LShin : Skin.RShin, side + "Foot", left ? Skin.LFoot : Skin.RFoot);
            case "Foot": case "ToeBase": case "Toe_End": return (left ? Skin.LFoot : Skin.RFoot, null, -2);
        }
        if (s.StartsWith("Hand") && s.Length > 5)
        {   // fingers: the game's hand is palm, index 1-3, middle 1-3, ring 1-3, pinky 1-3, thumb 1-3
            string f = s[4..^1]; int seg = s[^1] - '1';
            int fi = f switch { "Index" => 0, "Middle" => 1, "Ring" => 2, "Pinky" => 3, "Thumb" => 4, _ => -1 };
            if (fi >= 0 && seg is >= 0 and <= 2)
            {
                int b = hand + 1 + fi * 3 + seg;
                return seg < 2 ? (b, $"{side}Hand{f}{seg + 2}", b + 1) : (b, null, -3);
            }
        }
        return (-1, null, -1);
    }

    static Quaternion Arc(Vector3 a, Vector3 b)
    {
        a = Vector3.Normalize(a); b = Vector3.Normalize(b);
        float d = Vector3.Dot(a, b);
        if (d > 0.99999f) return Quaternion.Identity;
        var ax = Vector3.Cross(a, b);
        if (ax.LengthSquared() < 1e-10f) ax = Vector3.Cross(a, MathF.Abs(a.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(ax), MathF.Acos(Math.Clamp(d, -1f, 1f)));
    }

    KitChar(KitModel m, Look L)
    {
        model = m; look = L;
        var bind = new Matrix4x4[Skin.BoneCount];
        Rig.Capture(L, bind, aPose: true);                    // this character's rest pose in the game's skeleton
        int J = m.Joints.Length; bone = new int[J]; pre = new Matrix4x4[J];
        int Idx(string n) => Array.IndexOf(m.Joints, n);
        int hips = Idx("Hips");
        float s = hips >= 0 ? bind[Skin.Pelvis].Translation.Y / m.JointPos[hips].Y : 1f;   // the file's size against the game's
        var scale = Matrix4x4.CreateScale(s);
        var turn = new Quaternion[J];
        for (int j = 0; j < J; j++)
        {
            var (b, child, gChild) = Map(m.Joints[j]);
            if (b < 0) { int p = m.JointParent[j]; b = p >= 0 ? bone[p] : Skin.Pelvis; pre[j] = p >= 0 ? pre[p] : scale * Inv(bind[Skin.Pelvis]); turn[j] = p >= 0 ? turn[p] : Quaternion.Identity; bone[j] = b; continue; }
            bone[j] = b; turn[j] = Quaternion.Identity;
            var kj = m.JointPos[j] * s; Matrix4x4 x = Matrix4x4.Identity;
            int ci = child != null ? Idx(child) : -1;
            if (ci >= 0)
            {   // a limb: turn it about its own joint to point where the game's bone points at rest, and put the joint on the game's
                turn[j] = Arc(m.JointPos[ci] - m.JointPos[j], bind[gChild].Translation - bind[b].Translation);
                x = Matrix4x4.CreateTranslation(-kj) * Matrix4x4.CreateFromQuaternion(turn[j]) * Matrix4x4.CreateTranslation(bind[b].Translation);
            }
            else if (gChild == -3)
            {   // a fingertip: as the segment before it was turned
                int p = m.JointParent[j]; turn[j] = turn[p];
                x = Matrix4x4.CreateTranslation(-kj) * Matrix4x4.CreateFromQuaternion(turn[j]) * Matrix4x4.CreateTranslation(bind[b].Translation);
            }
            else if (gChild == -2)
            {   // feet: both stand on the floor at rest, so only slide the foot under the game's ankle
                int foot = Idx((m.Joints[j].StartsWith("Left") ? "Left" : "Right") + "Foot");
                var d = bind[b].Translation - m.JointPos[foot] * s; x = Matrix4x4.CreateTranslation(d.X, 0, d.Z);
            }
            pre[j] = scale * x * Inv(bind[b]);
            // the Look's build, as the sculpted skin applies it: limbs thicken round their bones, the trunk widens
            float sw = MathF.Sqrt(L.Width) * L.Muscle;
            if (b is Skin.LUp or Skin.LFore or Skin.RUp or Skin.RFore or Skin.LThigh or Skin.LShin or Skin.RThigh or Skin.RShin) pre[j] *= Matrix4x4.CreateScale(sw, 1, sw);
            else if (b is Skin.Pelvis or Skin.Abd) pre[j] *= Matrix4x4.CreateScale(L.Width, 1, 1 + (L.Width - 1) * 0.5f + L.Belly * 1.2f);
            else if (b == Skin.Chest) pre[j] *= Matrix4x4.CreateScale(L.Width * L.Muscle, 1, 1 + (L.Width * L.Muscle - 1) * 0.5f);
        }
        // gang members share a few bodies: their own shirt, trouser and shoe colours go over the kit's cloth
        retint = L.Kit.StartsWith("thug");
        topTint = C(L.Shirt); bottomTint = C(L.Pants); shoeTint = C(L.Shoes);
    }
    static Matrix4x4 Inv(Matrix4x4 m) { Matrix4x4.Invert(m, out var r); return r; }
    static Vector3 C(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f);

    /// <summary>Draws a model in a pose of its own skeleton (Viewwor.Trail: the file's own animations): one matrix per
    /// joint, from the mesh as loaded to the world.</summary>
    public static void DrawPose(KitModel model, Matrix4x4[] skin, Vector3 head, float flash = 0)
    {
        Init();
        int J = Math.Min(model.Joints.Length, MaxJoints);
        for (int j = 0; j < J; j++)
        {
            var m = skin[j];
            pack[j * 3] = new Vector4(m.M11, m.M21, m.M31, m.M41); pack[j * 3 + 1] = new Vector4(m.M12, m.M22, m.M32, m.M42); pack[j * 3 + 2] = new Vector4(m.M13, m.M23, m.M33, m.M43);
        }
        model.SetFace(neutral);
        bool depth = Gfx.InShadowPass; var sh = depth ? DepthShader : Shader;
        SetShaderValueV(sh, depth ? lDBones : lBones, pack, ShaderUniformDataType.Vec4, J * 3);
        if (!depth) { SetShaderValue(Shader, lFlash, flash, ShaderUniformDataType.Float); SetShaderValue(Shader, lHead, head, ShaderUniformDataType.Vec3); }
        foreach (var p in model.Parts)
        {
            var mat = p.Mat; mat.Shader = sh;
            if (depth) SetShaderValue(DepthShader, lDKind, p.Kind, ShaderUniformDataType.Int);
            else
            {
                SetShaderValue(Shader, lKind, p.Kind, ShaderUniformDataType.Int);
                SetShaderValue(Shader, lHasNrm, p.HasNrm ? 1 : 0, ShaderUniformDataType.Int); SetShaderValue(Shader, lHasOrm, p.HasOrm ? 1 : 0, ShaderUniformDataType.Int);
                float lum = MathF.Max(0.04f, p.Avg.X * 0.3f + p.Avg.Y * 0.59f + p.Avg.Z * 0.11f);
                SetShaderValue(Shader, lTintMode, 0, ShaderUniformDataType.Int); SetShaderValue(Shader, lTint, Vector3.One, ShaderUniformDataType.Vec3);
                SetShaderValue(Shader, lAvgCol, p.Avg, ShaderUniformDataType.Vec3); SetShaderValue(Shader, lAvgLum, lum, ShaderUniformDataType.Float);
            }
            Rlgl.DisableBackfaceCulling();
            DrawMesh(p.Mesh, mat, Matrix4x4.Identity);
            Rlgl.EnableBackfaceCulling();
        }
    }

    /// <summary>Draws the character for the game's bone frames (world space), in the current pass.</summary>
    public void Draw(Matrix4x4[] world, float flash)
    {
        int J = model.Joints.Length;
        for (int j = 0; j < J; j++)
        {
            var m = pre[j] * world[bone[j]];
            pack[j * 3] = new Vector4(m.M11, m.M21, m.M31, m.M41); pack[j * 3 + 1] = new Vector4(m.M12, m.M22, m.M32, m.M42); pack[j * 3 + 2] = new Vector4(m.M13, m.M23, m.M33, m.M43);
        }
        model.SetFace(Face ?? neutral);
        bool depth = Gfx.InShadowPass || depthView; var sh = depth ? DepthShader : Shader;
        SetShaderValueV(sh, depth ? lDBones : lBones, pack, ShaderUniformDataType.Vec4, J * 3);
        if (!depth)
        {
            SetShaderValue(Shader, lFlash, flash, ShaderUniformDataType.Float);
            var h = world[Skin.Head]; var up = Vector3.Normalize(new Vector3(h.M21, h.M22, h.M23)); float hs = new Vector3(h.M21, h.M22, h.M23).Length();
            SetShaderValue(Shader, lHead, h.Translation + up * 0.11f * hs, ShaderUniformDataType.Vec3);
        }
        foreach (var p in model.Parts)
        {
            if (depth && p.Kind is KitModel.Lash or KitModel.Brow) continue;
            var mat = p.Mat; mat.Shader = sh;
            if (depth) SetShaderValue(DepthShader, lDKind, p.Kind, ShaderUniformDataType.Int);
            else
            {
                SetShaderValue(Shader, lKind, p.Kind, ShaderUniformDataType.Int);
                SetShaderValue(Shader, lHasNrm, p.HasNrm ? 1 : 0, ShaderUniformDataType.Int); SetShaderValue(Shader, lHasOrm, p.HasOrm ? 1 : 0, ShaderUniformDataType.Int);
                bool rt = retint && p.HasAlb && p.Material is "Top" or "Bottom" or "Shoes";
                var tint = p.Material switch { "Top" => topTint, "Bottom" => bottomTint, _ => shoeTint };
                float lum = MathF.Max(0.04f, p.Avg.X * 0.3f + p.Avg.Y * 0.59f + p.Avg.Z * 0.11f);
                SetShaderValue(Shader, lTintMode, rt ? 1 : 0, ShaderUniformDataType.Int);
                SetShaderValue(Shader, lTint, rt ? tint / lum : Vector3.One, ShaderUniformDataType.Vec3);
                SetShaderValue(Shader, lAvgCol, p.Avg, ShaderUniformDataType.Vec3); SetShaderValue(Shader, lAvgLum, lum, ShaderUniformDataType.Float);
            }
            if (p.TwoSided) Rlgl.DisableBackfaceCulling();
            DrawMesh(p.Mesh, mat, Matrix4x4.Identity);
            if (p.TwoSided) Rlgl.EnableBackfaceCulling();
        }
    }
}

/// <summary>One animation of a model file: for each animated node, keys of its translation, rotation or scale.</summary>
public sealed class KitAnim
{
    public sealed class Chan { public int Node, Path; public float[] Times, Vals; public bool Step; }
    public string Name = ""; public float Length; public readonly List<Chan> Chans = new();
}

/// <summary>What a fighter's face is doing, as weights for the kit's face shapes.</summary>
public static class KitFace
{
    static readonly string[] Names = { "eyeBlinkLeft", "eyeBlinkRight", "jawOpen", "browDownLeft", "browDownRight", "browInnerUp", "eyeWideLeft", "eyeWideRight",
        "eyeSquintLeft", "eyeSquintRight", "mouthFrownLeft", "mouthFrownRight", "mouthStretchLeft", "mouthStretchRight", "noseSneerLeft", "noseSneerRight",
        "mouthSmileLeft", "mouthSmileRight", "mouthPressLeft", "mouthPressRight" };
    static readonly float[] target = new float[32];
    const int Blink = 0, Jaw = 2, BrowDown = 3, BrowUp = 5, Wide = 6, Squint = 8, Frown = 10, Stretch = 12, Sneer = 14, Smile = 16, Press = 18;

    /// <summary>Eases the fighter's face towards what his state calls for and returns it in the model's shape order.</summary>
    public static float[] Update(Fighter f, KitModel m, float[] cur, float[] outW, float dt)
    {
        var t = target; Array.Clear(t);
        static void Set(float[] t, int i, float v) { t[i] = v; t[i + 1] = v; }
        void Both(int i, float v) => Set(t, i, v);
        switch (f.State)
        {
            case FState.Attack: Both(BrowDown, 0.9f); Both(Sneer, 0.5f); t[Jaw] = 0.22f; Both(Stretch, 0.25f); Both(Squint, 0.3f); break;
            case FState.Hitstun: case FState.Stagger: case FState.Grabbed: Both(Squint, 1f); t[BrowUp] = 0.7f; t[Jaw] = 0.4f; Both(Stretch, 0.6f); Both(Frown, 0.4f); break;
            case FState.Fall: case FState.Falling: Both(Wide, 0.7f); t[BrowUp] = 0.6f; t[Jaw] = 0.45f; break;
            case FState.Down: case FState.KO: Both(Blink, 1f); t[Jaw] = 0.25f; Both(Frown, 0.3f); break;
            case FState.GetUp: Both(Squint, 0.6f); Both(BrowDown, 0.5f); Both(Frown, 0.5f); break;
            case FState.Block: case FState.Dodge: Both(BrowDown, 0.6f); Both(Squint, 0.45f); Both(Press, 0.7f); break;
            case FState.Taunt: case FState.Victory: Both(Smile, 0.7f); Both(BrowDown, 0.2f); break;
            case FState.Spectate: case FState.Watch: Both(BrowDown, 0.25f); t[Smile] = 0.3f; break;
            default: Both(BrowDown, 0.35f); Both(Press, 0.3f); break;
        }
        if (f.State is not (FState.Down or FState.KO))
        {   // blinking, at each fighter's own rhythm
            float period = 2.6f + (f.Id & 7) * 0.35f, ph = (f.Time + (f.Id & 15) * 0.4f) % period;
            if (ph < 0.14f) Both(Blink, MathF.Max(t[Blink], 1 - MathF.Abs(ph - 0.07f) / 0.07f));
        }
        float k = 1 - MathF.Exp(-dt * 14f);
        for (int i = 0; i < Names.Length; i++) cur[i] += (t[i] - cur[i]) * (i < 2 ? MathF.Min(1, k * 3) : k);
        Array.Clear(outW);
        for (int i = 0; i < m.Shapes.Length && i < outW.Length; i++) { int n = Array.IndexOf(Names, m.Shapes[i]); if (n >= 0) outW[i] = cur[n]; }
        return outW;
    }
}

/// <summary>Shaders for kit characters: skinning in the vertex shader, the game's own lighting (sun, shadow map, sky
/// and ground ambient, point lights, fog, impact flash) with colour, normal and occlusion-roughness textures.</summary>
public static class KitShaders
{
    const string Skinning = @"
in vec3 vertexPosition;
in vec3 vertexNormal;
in vec2 vertexTexCoord;
in vec4 vertexColor;        // four joint numbers (0..255 as 0..1)
in vec4 vertexTangent;      // their four weights
uniform vec4 bones[240];    // three rows of each joint's matrix
uniform mat4 mvp;
vec3 skin(vec4 p)
{
    vec3 r = vec3(0.0);
    for (int k = 0; k < 4; k++)
    {
        float w = vertexTangent[k];
        if (w <= 0.0) continue;
        int j = int(vertexColor[k] * 255.0 + 0.5) * 3;
        r += vec3(dot(bones[j], p), dot(bones[j + 1], p), dot(bones[j + 2], p)) * w;
    }
    return r;
}";

    public const string Vs = "#version 330\n" + Skinning + @"
uniform mat4 matModel;
out vec3 fragPos;
out vec3 fragNormal;
out vec2 fragUV;
void main()
{
    vec3 wp = skin(vec4(vertexPosition, 1.0));
    fragPos = wp;
    fragNormal = normalize(skin(vec4(vertexNormal, 0.0)));
    fragUV = vertexTexCoord;
    gl_Position = mvp * vec4(wp, 1.0);
}";

    public const string DepthVs = "#version 330\n" + Skinning + @"
void main() { gl_Position = mvp * vec4(skin(vec4(vertexPosition, 1.0)), 1.0); }";

    public const string DepthFs = @"#version 330
uniform int kind;
out vec4 finalColor;
void main() { finalColor = vec4(1.0); }";

    public const string Fs = @"#version 330
in vec3 fragPos;
in vec3 fragNormal;
in vec2 fragUV;
uniform sampler2D texture0;   // colour
uniform sampler2D texture1;   // occlusion (r), roughness (g)
uniform sampler2D texture2;   // normal map
uniform vec4 colDiffuse;
uniform int kind;             // 0 cloth, 1 skin, 2 hair, 3 eyes, 4 teeth and tongue, 5 lashes, 6 brows, 7 shoes
uniform int hasNrm;
uniform int hasOrm;
uniform int tintMode;         // 1: the cloth is re-coloured (texture brightness times tint)
uniform vec3 tint;
uniform vec3 avgCol;      // the colour texture's average
uniform float avgLum;
uniform vec3 headPos;
uniform float flash;
uniform int debugView;
uniform vec3 viewPos;
uniform vec3 sunDir;
uniform vec3 sunColor;
uniform vec3 ambSky;
uniform vec3 ambGround;
uniform vec3 fogColor;
uniform float fogDensity;
uniform vec4 lightPos[8];
uniform vec4 lightCol[8];
uniform int lightCount;
uniform mat4 lightVP;
uniform sampler2D shadowMap;
uniform int shadowOn;
out vec4 finalColor;

float shadowFactor(vec3 n, vec3 L)
{
    if (shadowOn == 0) return 1.0;
    vec4 lp = lightVP * vec4(fragPos, 1.0);
    vec3 pc = lp.xyz / lp.w * 0.5 + 0.5;
    if (pc.x < 0.0 || pc.x > 1.0 || pc.y < 0.0 || pc.y > 1.0 || pc.z > 1.0) return 1.0;
    float bias = max(0.0022 * (1.0 - dot(n, L)), 0.0007);
    vec2 texel = 1.0 / vec2(textureSize(shadowMap, 0));
    float lit = 0.0;
    for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        {
            float d = texture(shadowMap, pc.xy + vec2(x, y) * texel * 1.2).r;
            lit += (pc.z - bias > d) ? 0.0 : 1.0;
        }
    return lit / 9.0;
}

void main()
{
    vec4 tex = texture(texture0, fragUV);
    if (kind == 5 && tex.a < 0.4) discard;
    vec3 base = tex.rgb * colDiffuse.rgb;
    if (tintMode == 1) base = tint * mix(avgLum, dot(tex.rgb, vec3(0.3, 0.59, 0.11)), 0.45);
    else if (kind == 0) base = mix(avgCol * colDiffuse.rgb, base, 0.5);
    vec3 n = normalize(fragNormal);
    if (!gl_FrontFacing) n = -n;
    vec3 V = normalize(viewPos - fragPos);

    // the surface's own axes from how position and texture coordinates change across the pixel
    vec3 dp1 = dFdx(fragPos), dp2 = dFdy(fragPos);
    vec2 du1 = dFdx(fragUV), du2 = dFdy(fragUV);
    vec3 dp2p = cross(dp2, n), dp1p = cross(n, dp1);
    vec3 T = dp2p * du1.x + dp1p * du2.x;
    vec3 B = dp2p * du1.y + dp1p * du2.y;
    float inv = inversesqrt(max(max(dot(T, T), dot(B, B)), 1e-20));
    T *= inv; B *= inv;
    if (hasNrm == 1)
    {
        vec3 t = texture(texture2, fragUV).xyz * 2.0 - 1.0;
        if (t.z < 0.45) t = vec3(0.0, 0.0, 1.0);          // a damaged texel in a baked map: leave the surface as it is
        float k = kind == 1 ? 0.8 : kind == 2 ? 0.5 : 1.0;
        n = normalize(n + (T * t.x - B * t.y) * k);
    }
    float occ = 1.0, rough = 0.75;
    if (hasOrm == 1) { vec3 o = texture(texture1, fragUV).rgb; occ = mix(1.0, max(o.r, 0.55), kind == 1 ? 0.7 : 0.3); rough = o.g; }

    float wrap = 0.12, specAmt = 0.04, specPow = 14.0;
    vec3 scatter = vec3(0.0);
    bool aniso = false;
    if (kind == 1) {                                   // skin: light wraps round and warms at the shadow line
        wrap = 0.42; specPow = mix(70.0, 10.0, rough); specAmt = mix(0.22, 0.04, rough);
        scatter = vec3(0.16, 0.035, 0.015);
    } else if (kind == 2 || kind == 6) {               // hair: one soft volume, and a sheen across the strands
        vec3 round = normalize(fragPos - headPos);
        if (kind == 2) n = normalize(mix(n, round, 0.6));
        base *= kind == 2 ? 0.55 : 0.8;
        aniso = true; specAmt = kind == 2 ? 0.10 : 0.03; specPow = 60.0; wrap = 0.35;
    } else if (kind == 3) {                            // eyes: wet
        specAmt = 0.9; specPow = 220.0; wrap = 0.3;
    } else if (kind == 4) {                            // teeth and tongue sit inside the mouth
        base *= 0.6; specAmt = 0.25; specPow = 40.0; wrap = 0.3;
    } else if (kind == 5) {
        base *= 0.5;
    } else if (kind == 7) {                            // shoes: a polish
        specAmt = mix(0.4, 0.06, rough); specPow = mix(50.0, 12.0, rough);
    }

    float up = n.y * 0.5 + 0.5;
    vec3 amb = mix(ambGround, ambSky, up) * occ;
    vec3 L = normalize(-sunDir);
    float raw = dot(n, L);
    float ndl = max((raw + wrap) / (1.0 + wrap), 0.0);
    float sh = shadowFactor(normalize(fragNormal), L);
    vec3 col = base * (amb * mix(0.72, 1.0, sh) + sunColor * ndl * sh);
    col += base * sunColor * scatter * smoothstep(-0.45, 0.05, raw) * (1.0 - smoothstep(0.05, 0.6, raw)) * mix(0.5, 1.0, sh);
    if (specAmt > 0.0)
    {
        vec3 H = normalize(L + V);
        float sp;
        if (aniso) { float th = dot(B, H); sp = pow(sqrt(max(0.0, 1.0 - th * th)), specPow); }
        else sp = pow(max(dot(n, H), 0.0), specPow);
        col += sunColor * sp * specAmt * sh * step(0.0, raw + 0.2);
    }
    for (int i = 0; i < 8; i++)
    {
        if (i >= lightCount) break;
        vec3 d = lightPos[i].xyz - fragPos;
        float dist = length(d);
        float att = clamp(1.0 - dist / lightPos[i].w, 0.0, 1.0);
        att *= att;
        vec3 Ld = d / max(dist, 0.001);
        float nd = max(dot(n, Ld), 0.0) * 0.75 + 0.25;
        col += base * lightCol[i].rgb * lightCol[i].a * att * nd * mix(0.4, 1.0, sh) * mix(0.8, 1.0, occ);
        if (specAmt > 0.05) col += lightCol[i].rgb * lightCol[i].a * att * pow(max(dot(n, normalize(Ld + V)), 0.0), specPow) * specAmt * 0.6;
    }
    float rim = pow(1.0 - max(dot(n, V), 0.0), 3.0);
    col += rim * (kind == 1 ? 0.22 : 0.14) * ambSky * occ;
    if (n.y < 0.8) col *= mix(0.62, 1.0, clamp(fragPos.y * 1.1, 0.0, 1.0));

    col = mix(col, col * vec3(1.55, 1.2, 1.1) + vec3(0.07, 0.02, 0.0), flash);
    float dist = length(viewPos - fragPos);
    float fog = 1.0 - exp(-pow(dist * fogDensity, 1.6));
    col = mix(col, fogColor, clamp(fog, 0.0, 1.0));
    if (debugView == 1) col = base;
    if (debugView == 2) col = vec3(sh);
    if (debugView == 3) col = n * 0.5 + 0.5;
    if (debugView == 4) col = vec3(occ, rough, 0.0);
    finalColor = vec4(col, 1.0);
}";
}
