using System.Numerics;
using System.Text.Json;

namespace Viewwor;

/// <summary>
/// What is in a .glb, read without a window or a graphics card: its meshes, materials and - for a character - its
/// skeleton as the engine will understand it (which of the file's joints become which of the engine's bones, which
/// bones the file has nothing for, how far the rest pose is from a T-pose). `viewwor inspect file.glb` prints it;
/// `viewwor check` runs it on every model a game names.
/// </summary>
public sealed class GlbInfo
{
    public string File; public long Bytes;
    public int Meshes, Triangles, Vertices, Skins, Joints, Textures, Animations, FaceShapes;
    public List<string> Materials = new();
    /// <summary>The engine's body parts and the file's joint tied to each (null: the file has none).</summary>
    public List<(string part, string joint)> Rig = new();
    /// <summary>Joints the engine has no bone for: they ride on the bone they hang from (fingers past the third
    /// segment, twist bones, hair, cloth).</summary>
    public List<string> Riding = new();
    public int Fingers;
    /// <summary>How far the upper arms hang below level, in degrees (0: a T-pose; 45-60: an A-pose).</summary>
    public float ArmDrop = float.NaN;
    public float Height;
    public List<string> Errors = new(), Warnings = new();
    public bool Character => Skins > 0;

    /// <summary>The body parts a character must have a joint for; the engine cannot move the body without them.</summary>
    public static readonly string[] Needed = { "Hips", "Spine", "Head", "LeftArm", "LeftForeArm", "LeftHand", "RightArm", "RightForeArm", "RightHand", "LeftUpLeg", "LeftLeg", "LeftFoot", "RightUpLeg", "RightLeg", "RightFoot" };
    static readonly string[] wanted = { "Spine1", "Neck", "LeftShoulder", "RightShoulder", "LeftToeBase", "RightToeBase" };
    const int MaxJoints = 64;
    static readonly string[] shadedMaterials = { "Skin", "Hair", "HairLocks", "Eyes", "Teeth", "Tongue", "Lashes", "Brows", "Top", "Bottom", "Shoes" };

    public static GlbInfo Read(string path, bool asCharacter)
    {
        var g = new GlbInfo { File = path };
        byte[] b;
        try { b = System.IO.File.ReadAllBytes(path); } catch (Exception e) { g.Errors.Add("cannot be read: " + e.Message); return g; }
        g.Bytes = b.Length;
        if (b.Length < 20 || BitConverter.ToUInt32(b, 0) != 0x46546C67)
        {
            g.Errors.Add(path.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase) ? "a text .gltf: fine for a prop, but it cannot be looked into here (and a character must be a .glb)" : "not a binary glTF (.glb): export it from Blender as File > Export > glTF 2.0, format \"glTF Binary\"");
            if (path.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase) && !asCharacter) { g.Warnings.AddRange(g.Errors); g.Errors.Clear(); }
            return g;
        }
        try { g.Parse(b, asCharacter); }
        catch (Exception e) { g.Errors.Add("damaged or unusual file: " + e.Message); }
        return g;
    }

    void Parse(byte[] b, bool asCharacter)
    {
        int jl = BitConverter.ToInt32(b, 12);
        if (jl <= 0 || 20 + jl > b.Length) throw new InvalidDataException("the JSON part runs past the end of the file");
        using var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(b, 20, jl));
        var J = doc.RootElement; int bin = 20 + jl + 8;
        int Count(string k) => J.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array ? v.GetArrayLength() : 0;
        Meshes = Count("meshes"); Skins = Count("skins"); Textures = Count("textures"); Animations = Count("animations");
        if (J.TryGetProperty("materials", out var mats)) foreach (var m in mats.EnumerateArray()) Materials.Add(m.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "");
        J.TryGetProperty("accessors", out var accs);
        if (J.TryGetProperty("meshes", out var meshes))
            foreach (var mesh in meshes.EnumerateArray())
            {
                if (mesh.TryGetProperty("extras", out var ex) && ex.TryGetProperty("targetNames", out var tn)) FaceShapes = Math.Max(FaceShapes, tn.GetArrayLength());
                if (!mesh.TryGetProperty("primitives", out var prims)) continue;
                foreach (var p in prims.EnumerateArray())
                {
                    int vc = p.TryGetProperty("attributes", out var at) && at.TryGetProperty("POSITION", out var pos) ? accs[pos.GetInt32()].GetProperty("count").GetInt32() : 0;
                    Vertices += vc;
                    Triangles += (p.TryGetProperty("indices", out var ix) ? accs[ix.GetInt32()].GetProperty("count").GetInt32() : vc) / 3;
                    if (asCharacter && at.ValueKind == JsonValueKind.Object && !at.TryGetProperty("JOINTS_0", out _)) Warnings.Add("a mesh part is not skinned to the skeleton: it will not be drawn with the body");
                }
            }
        if (!asCharacter && Skins == 0)
        {
            if (Meshes == 0) Errors.Add("no mesh in the file: nothing to draw");
            if (Triangles > 200_000) Warnings.Add($"{Triangles:N0} triangles is heavy for a prop");
            return;
        }
        if (Skins == 0) { Errors.Add("no skeleton: a character must be a rigged (skinned) humanoid. A mesh from a 3D generator has to go through its rigging step first"); return; }
        if (Skins > 1) Warnings.Add($"{Skins} skins: only the first is used");

        // the skeleton, as KitModel reads it
        var skin = J.GetProperty("skins")[0]; var nodes = J.GetProperty("nodes");
        var jn = skin.GetProperty("joints").EnumerateArray().Select(x => x.GetInt32()).ToArray();
        Joints = jn.Length;
        var names = new string[jn.Length]; var pos3 = new Vector3[jn.Length]; bool havePos = false;
        float[] ibm = null;
        if (skin.TryGetProperty("inverseBindMatrices", out var ib))
        {
            var a = accs[ib.GetInt32()]; var views = J.GetProperty("bufferViews"); var v = views[a.GetProperty("bufferView").GetInt32()];
            int o = bin + (v.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0) + (a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
            int cnt = a.GetProperty("count").GetInt32();
            if (cnt >= jn.Length && o + jn.Length * 64 <= b.Length) { ibm = new float[jn.Length * 16]; Buffer.BlockCopy(b, o, ibm, 0, ibm.Length * 4); havePos = true; }
        }
        for (int k = 0; k < jn.Length; k++)
        {
            var node = nodes[jn[k]];
            names[k] = KitModel.Canon(node.TryGetProperty("name", out var nm) ? nm.GetString() : "");
            if (ibm != null)
            {
                var m = new Matrix4x4(ibm[k * 16], ibm[k * 16 + 1], ibm[k * 16 + 2], ibm[k * 16 + 3], ibm[k * 16 + 4], ibm[k * 16 + 5], ibm[k * 16 + 6], ibm[k * 16 + 7], ibm[k * 16 + 8], ibm[k * 16 + 9], ibm[k * 16 + 10], ibm[k * 16 + 11], ibm[k * 16 + 12], ibm[k * 16 + 13], ibm[k * 16 + 14], ibm[k * 16 + 15]);
                if (Matrix4x4.Invert(m, out var bind)) pos3[k] = bind.Translation;
            }
        }
        string Raw(string canon) { int i = Array.IndexOf(names, canon); return i < 0 ? null : nodes[jn[i]].TryGetProperty("name", out var nm) ? nm.GetString() : canon; }
        foreach (var part in Needed.Concat(wanted)) Rig.Add((part, Raw(part)));
        var missing = Needed.Where(p => Array.IndexOf(names, p) < 0).ToList();
        if (missing.Count > 0)
            Errors.Add($"no joint found for: {string.Join(", ", missing)}. Joint names understood: Mixamo (mixamorig:LeftArm), Unity Humanoid / VRM (LeftUpperArm, J_Bip_L_UpperArm), Unreal (upperarm_l), Blender (upper_arm.L). This file's joints start: {string.Join(", ", jn.Take(8).Select(i => nodes[i].TryGetProperty("name", out var nm) ? nm.GetString() : "?"))}");
        foreach (var w in wanted.Where(p => Array.IndexOf(names, p) < 0 && !p.EndsWith("ToeBase") && !p.EndsWith("Shoulder"))) Warnings.Add($"no {w} joint: that part of the body will move with the one below it");
        if (Joints > MaxJoints) Errors.Add($"{Joints} joints: the engine draws a character with at most {MaxJoints}. Remove helper, twist and cloth bones (tools/kit/make_game_glb.py does), or the built-in body is drawn instead");
        for (int k = 0; k < names.Length; k++)
        {
            if (KitChar.MapsToBone(names[k])) { if (names[k].Contains("Hand") && names[k].Length > 9 && names[k].EndsWith("1")) Fingers++; }
            else Riding.Add(nodes[jn[k]].TryGetProperty("name", out var nm) ? nm.GetString() : "?");
        }
        if (Fingers == 0) Warnings.Add("no finger joints: the hands stay as they are in the file (fists do not close)");

        if (havePos)
        {
            int hips = Array.IndexOf(names, "Hips"), head = Array.IndexOf(names, "Head");
            if (hips >= 0)
            {
                float hy = pos3[hips].Y;
                if (hy < 1e-4f) Warnings.Add("the hips are at or below the floor in the rest pose: the file may be Z-up (export with +Y up) or its rest pose may be wrong");
                if (head >= 0) Height = pos3[head].Y;
            }
            float worst = 0; bool any = false;
            foreach (var side in new[] { "Left", "Right" })
            {
                int sh = Array.IndexOf(names, side + "Arm"), el = Array.IndexOf(names, side + "ForeArm");
                if (sh < 0 || el < 0) continue;
                var d = pos3[el] - pos3[sh]; float flat = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
                if (d.Length() < 1e-5f) continue;
                worst = MathF.Max(worst, MathF.Atan2(-d.Y, flat) * 180 / MathF.PI); any = true;
            }
            if (any)
            {
                ArmDrop = worst;
                if (worst > 70) Errors.Add($"the arms hang {worst:0} degrees below level in the rest pose: the engine needs a T-pose (arms out level) or close to it, or the limbs come out twisted. Re-export in T-pose");
                else if (worst > 35) Warnings.Add($"the arms hang {worst:0} degrees below level in the rest pose (an A-pose): it is turned into the engine's pose, but a T-pose gives cleaner shoulders");
            }
        }
        if (Triangles > 120_000) Warnings.Add($"{Triangles:N0} triangles: heavy for a fighter (the sample characters are about 39,000). tools/kit/make_game_glb.py makes a lean copy");
        if (Bytes > 25_000_000) Warnings.Add($"{Bytes / 1_000_000} MB: large textures make loading slow and an Android package big");
        if (!Materials.Any(m => shadedMaterials.Contains(m))) Warnings.Add("no material is named Skin, Hair, Eyes, Top, Bottom or Shoes: every surface is drawn as plain cloth (name the materials so to get skin, hair and eye shading)");
    }
}
