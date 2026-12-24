"""Front silhouettes of each sample's body (no clothes/hair), normalised to the same height, for proportion checks."""
import bpy, sys, os
from mathutils import Vector
argv = sys.argv[sys.argv.index("--") + 1:]
SRC, OUTD = argv[0], argv[1]
for n in ["man", "woman", "boy", "girl", "kid_boy", "kid_girl"]:
    bpy.ops.wm.open_mainfile(filepath=os.path.join(SRC, n + ".blend"), load_ui=False)
    sc = bpy.context.scene
    body = bpy.data.objects[f"{n}_body"]
    for o in sc.objects:
        if o.type == 'MESH' and o != body: o.hide_render = True
    zs = [ (body.matrix_world @ v.co).z for v in body.data.vertices ]
    H = max(zs) - min(zs)
    sc.render.engine = 'BLENDER_WORKBENCH'
    sc.display.shading.light = 'FLAT'; sc.display.shading.color_type = 'SINGLE'
    sc.display.shading.single_color = (0, 0, 0)
    sc.world = bpy.data.worlds.new("w"); sc.world.color = (1, 1, 1)
    sc.render.resolution_x = 700; sc.render.resolution_y = 900
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
    cam.data.type = 'ORTHO'; cam.data.ortho_scale = H * 1.12
    cam.location = Vector((0, -5, H / 2)); cam.rotation_euler = (1.5708, 0, 0)
    sc.render.filepath = os.path.join(OUTD, f"sil_{n}.png"); bpy.ops.render.render(write_still=True)
