"""
Move a kit character's bones to fit its body after body blendshapes are dialled in (Blender 4.x).

    blender -b --python refit_skeleton.py -- <character .blend or .glb> <name>_joints.json <output .blend/.glb/.fbx> [KEY=value ...]

Shapes that change proportions (a longer neck, wider hips, a heavier body) move where the joints really are. In a game
engine blendshapes cannot move bones, so for a character you will animate: set the shapes here (KEY=value, or keep the
values saved in the .blend), run this, and export - the bones are moved to the new joint positions (from the
<name>_joints.json motion table), and the shapes are baked into the mesh so it rests exactly on the new skeleton.
Face shapes and expressions do not need this. Run inside Blender's text editor too: then it works on the open file.
"""
import bpy, sys, os, json
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
if argv:
    SRC, JOINTS, OUTF = argv[0], argv[1], argv[2]
    SET = dict(a.split("=") for a in argv[3:] if "=" in a)
    if SRC.endswith(".blend"): bpy.ops.wm.open_mainfile(filepath=SRC)
    else:
        bpy.ops.wm.read_factory_settings(use_empty=True); bpy.ops.import_scene.gltf(filepath=SRC)
else:
    JOINTS = bpy.path.abspath("//") + [f for f in os.listdir(bpy.path.abspath("//")) if f.endswith("_joints.json")][0]
    OUTF, SET = None, {}
J = json.load(open(JOINTS))
rig = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
mesh = next(o for o in bpy.data.objects if o.type == 'MESH' and o.data.shape_keys and len(o.data.shape_keys.key_blocks) > 10)
kb = mesh.data.shape_keys.key_blocks
for k, v in SET.items():
    if k in kb: kb[k].value = float(v)
active = {k.name: k.value for k in kb[1:] if abs(k.value) > 1e-4}
print("shapes set:", active)
pfx = J["bone_prefix"]
new = {}
for bone, (h, t) in J["rest"].items():
    h = Vector(h); t = Vector(t)
    for k, w in active.items():
        mv = J["blendshape_joint_motion"].get(k, {}).get(bone)
        if mv: h += Vector(mv[0]) * w; t += Vector(mv[1]) * w
    new[pfx + bone] = (h, t)
# bake the shapes into the base shape (so the rest mesh matches the new rest skeleton), keep the expressions live
bpy.context.view_layer.objects.active = mesh
basis = kb[0]
import numpy as np
co = np.zeros(len(basis.data) * 3); basis.data.foreach_get("co", co)
acc = co.copy()
for k, w in active.items():
    if k.startswith("EXPR_"): continue
    d = np.zeros_like(co); kb[k].data.foreach_get("co", d); acc += (d - co) * w
for k in kb[1:]:
    d = np.zeros_like(co); k.data.foreach_get("co", d); k.data.foreach_set("co", d - co + acc)
    if not k.name.startswith("EXPR_") and k.name in active: k.value = 0.0
basis.data.foreach_set("co", acc); mesh.data.vertices.foreach_set("co", acc); mesh.data.update()
# move the bones (relative to the armature object)
bpy.context.view_layer.objects.active = rig; bpy.ops.object.mode_set(mode='EDIT')
inv = rig.matrix_world.inverted()
for e in rig.data.edit_bones:
    if e.name in new:
        h, t = new[e.name]; roll = e.roll
        e.head = inv @ h; e.tail = inv @ t; e.roll = roll
bpy.ops.object.mode_set(mode='OBJECT')
print("bones refitted:", len(new))
if OUTF:
    ext = os.path.splitext(OUTF)[1].lower()
    if ext == ".blend": bpy.ops.wm.save_as_mainfile(filepath=OUTF)
    elif ext == ".glb": bpy.ops.export_scene.gltf(filepath=OUTF, export_format='GLB', export_morph_normal=False, export_try_sparse_sk=True)
    else: bpy.ops.export_scene.fbx(filepath=OUTF, add_leaf_bones=False, path_mode='COPY', embed_textures=True, use_mesh_modifiers=False)
    print("WROTE", OUTF)
