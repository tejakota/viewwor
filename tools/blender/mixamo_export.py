"""
Mixamo-ready exports of the sample models (Blender 4.x, headless):

    blender -b --disable-autoexec --python tools/blender/mixamo_export.py -- tools/blender/samples tools/blender/mixamo

For each sample (<name>.blend from build_samples.py) this writes
    mixamo/<name>.fbx          single unrigged mesh in T-pose, texture embedded ("embed media")
    mixamo/<name>_obj.zip      the same as .obj + .mtl + texture, zipped for Mixamo's ZIP upload

Mixamo's upload rules (Adobe help): FBX, OBJ or ZIP; embed media in FBX to bring textures; an OBJ needs its .mtl and
textures zipped together. The auto-rigger wants a plain, unrigged character, so the Rigify rig is baked out: the
arms are raised to a T-pose, the pose is applied to the mesh, every part is joined into one mesh, the vertex colours
are baked into a UV texture and the armature, vertex groups and modifiers are removed.
"""
import bpy, bmesh, sys, os, math, zipfile
from mathutils import Vector, Matrix

argv = sys.argv[sys.argv.index("--") + 1:]
SRC, OUT = argv[0], argv[1]
os.makedirs(OUT, exist_ok=True)
NAMES = sys.argv[sys.argv.index("--") + 3:] or ["man", "woman", "boy", "girl", "kid_boy", "kid_girl"]
TEX = 2048

for n in NAMES:
    bpy.ops.wm.open_mainfile(filepath=os.path.abspath(os.path.join(SRC, n + ".blend")), load_ui=False)
    sc = bpy.context.scene
    rig = next(o for o in bpy.data.objects if o.type == 'ARMATURE' and o.name.endswith("_rig"))
    pb = rig.pose.bones
    # FK arms, raised to horizontal about the shoulder (T-pose)
    for s in ("L", "R"):
        if f"upper_arm_parent.{s}" in pb: pb[f"upper_arm_parent.{s}"]["IK_FK"] = 1.0
    bpy.context.view_layer.update()
    for s in ("L", "R"):
        b = pb[f"upper_arm_fk.{s}"]
        d = rig.data.bones[f"DEF-forearm.{s}"].tail_local - rig.data.bones[f"DEF-upper_arm.{s}"].head_local
        target = Vector((1 if s == "L" else -1, 0, 0))
        d.y = 0  # keep the arm's forward angle, only lift it
        ang = d.normalized().angle(target)
        axis = Vector((0, 1 if s == "L" else -1, 0))
        if d.z > 0: ang = -ang
        h = b.matrix.to_translation()
        R = Matrix.Translation(h) @ Matrix.Rotation(-ang, 4, axis) @ Matrix.Translation(-h)
        b.matrix = R @ b.matrix
        bpy.context.view_layer.update()
    # bake the pose into every mesh, join them
    meshes = [o for o in bpy.data.objects if o.type == "MESH" and not o.name.startswith(("metarig", "WGT-")) and len(o.data.polygons) > 0]
    dg = bpy.context.evaluated_depsgraph_get()
    for o in meshes:
        for m in list(o.modifiers):
            if m.type == 'SUBSURF': o.modifiers.remove(m)
    dg = bpy.context.evaluated_depsgraph_get()
    baked = []
    for o in meshes:
        me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
        me.transform(o.matrix_world)
        nb = bpy.data.objects.new(o.name + "_baked", me); sc.collection.objects.link(nb)
        baked.append(nb)
    for o in list(bpy.data.objects):
        if o not in baked: bpy.data.objects.remove(o)
    bpy.ops.object.select_all(action='DESELECT')
    for o in baked: o.select_set(True)
    bpy.context.view_layer.objects.active = baked[0]
    bpy.ops.object.join()
    ob = bpy.context.active_object; ob.name = n
    ob.vertex_groups.clear()
    ob.data.materials.clear()
    # UVs
    bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(66), island_margin=0.003)
    bpy.ops.object.mode_set(mode='OBJECT')
    # bake vertex colours -> texture (emission bake)
    img = bpy.data.images.new(f"{n}_albedo", TEX, TEX)
    mat = bpy.data.materials.new(f"{n}_mat"); mat.use_nodes = True
    nt = mat.node_tree; nt.nodes.clear()
    outn = nt.nodes.new("ShaderNodeOutputMaterial"); em = nt.nodes.new("ShaderNodeEmission")
    vc = nt.nodes.new("ShaderNodeVertexColor"); vc.layer_name = "Col"
    tex = nt.nodes.new("ShaderNodeTexImage"); tex.image = img
    nt.links.new(vc.outputs["Color"], em.inputs["Color"]); nt.links.new(em.outputs["Emission"], outn.inputs["Surface"])
    outn.is_active_output = True; outn.target = 'ALL'; em.inputs["Strength"].default_value = 1.0
    for nd in nt.nodes: nd.select = False
    tex.select = True; nt.nodes.active = tex
    ob.data.materials.append(mat)
    ob.active_material_index = 0
    ob.data.uv_layers.active_index = 0
    # rasterise the vertex colours into UV space (barycentric interpolation per triangle), then pad the islands
    import numpy as np
    me = ob.data; me.calc_loop_triangles()
    uvl = me.uv_layers.active.data
    UV = np.zeros(len(me.loops) * 2); uvl.foreach_get("uv", UV); UV = UV.reshape(-1, 2) * (TEX - 1)
    LV = np.zeros(len(me.loops), np.int64); me.loops.foreach_get("vertex_index", LV)
    COL = np.zeros(len(me.vertices) * 4, np.float32); me.color_attributes["Col"].data.foreach_get("color_srgb", COL); COL = COL.reshape(-1, 4)[:, :3]
    TL = np.zeros(len(me.loop_triangles) * 3, np.int64); me.loop_triangles.foreach_get("loops", TL); TL = TL.reshape(-1, 3)
    buf = np.zeros((TEX, TEX, 3), np.float32); cov = np.zeros((TEX, TEX), bool)
    for tri in TL:
        P = UV[tri]; C = COL[LV[tri]]
        x0, y0 = np.floor(P.min(0)).astype(int); x1, y1 = np.ceil(P.max(0)).astype(int)
        xs, ys = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
        px = np.stack([xs.ravel() + 0.5, ys.ravel() + 0.5], 1)
        v0, v1 = P[1] - P[0], P[2] - P[0]; den = v0[0] * v1[1] - v1[0] * v0[1]
        if abs(den) < 1e-9: continue
        d = px - P[0]
        b1 = (d[:, 0] * v1[1] - v1[0] * d[:, 1]) / den; b2 = (v0[0] * d[:, 1] - d[:, 0] * v0[1]) / den; b0 = 1 - b1 - b2
        inside = (b0 >= -0.02) & (b1 >= -0.02) & (b2 >= -0.02)
        if not inside.any(): continue
        c = b0[inside, None] * C[0] + b1[inside, None] * C[1] + b2[inside, None] * C[2]
        X = np.clip(xs.ravel()[inside], 0, TEX - 1); Y = np.clip(ys.ravel()[inside], 0, TEX - 1)
        buf[Y, X] = c; cov[Y, X] = True
    for _ in range(8):   # dilate the islands so mip-mapping and filtering never pull in black
        grow = ~cov
        acc = np.zeros_like(buf); cnt = np.zeros((TEX, TEX), np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            sh = np.roll(np.roll(cov, dy, 0), dx, 1); acc += np.roll(np.roll(buf, dy, 0), dx, 1) * sh[..., None]; cnt += sh
        fill = grow & (cnt > 0)
        buf[fill] = acc[fill] / cnt[fill][:, None]; cov |= fill
    rgba = np.concatenate([buf, np.ones((TEX, TEX, 1), np.float32)], 2)
    img.pixels.foreach_set(rgba.ravel())
    print("BAKE texels", int(cov.sum()), float(buf.max()))
    tex_path = os.path.abspath(os.path.join(OUT, f"{n}_albedo.png"))
    img.filepath_raw = tex_path; img.file_format = 'PNG'; img.save()
    # final material: image -> Principled (what Mixamo / game engines read)
    nt.nodes.clear()
    outn = nt.nodes.new("ShaderNodeOutputMaterial"); bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    tex = nt.nodes.new("ShaderNodeTexImage"); tex.image = img
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"]); nt.links.new(bsdf.outputs["BSDF"], outn.inputs["Surface"])
    outn.is_active_output = True
    bsdf.inputs["Roughness"].default_value = 0.7
    if "Col" in ob.data.color_attributes: ob.data.color_attributes.remove(ob.data.color_attributes["Col"])
    for p in ob.data.polygons: p.use_smooth = True
    # FBX with embedded texture
    bpy.ops.object.select_all(action='DESELECT'); ob.select_set(True)
    bpy.ops.export_scene.fbx(filepath=os.path.abspath(os.path.join(OUT, f"{n}.fbx")), use_selection=True,
                             path_mode='COPY', embed_textures=True, add_leaf_bones=False, bake_anim=False,
                             mesh_smooth_type='FACE', apply_scale_options='FBX_SCALE_ALL')
    # OBJ + MTL + texture, zipped
    objp = os.path.abspath(os.path.join(OUT, f"{n}.obj"))
    bpy.ops.wm.obj_export(filepath=objp, export_selected_objects=True, export_materials=True, path_mode='STRIP',
                          export_uv=True, export_normals=True, export_colors=False)
    zp = os.path.join(OUT, f"{n}_obj.zip")
    with zipfile.ZipFile(zp, "w", zipfile.ZIP_DEFLATED) as z:
        z.write(objp, f"{n}.obj"); z.write(objp[:-4] + ".mtl", f"{n}.mtl"); z.write(tex_path, f"{n}_albedo.png")
    os.remove(objp); os.remove(objp[:-4] + ".mtl")
    print("MIXAMO", n, len(ob.data.vertices), "verts", len(ob.data.polygons), "faces",
          os.path.getsize(os.path.join(OUT, f"{n}.fbx")) // 1024, "KB fbx")
print("DONE")
