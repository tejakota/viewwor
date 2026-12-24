"""Line-up render of the sample models (workbench, vertex colours): front and three-quarter views."""
import bpy, sys, os, math
from mathutils import Vector
argv = sys.argv[sys.argv.index("--") + 1:]
SRC, OUTP = argv[0], argv[1]
names = ["man", "woman", "boy", "girl", "kid_boy", "kid_girl"]
bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene
x = 0.0
for n in names:
    with bpy.data.libraries.load(os.path.join(SRC, n + ".blend"), link=False) as (src, dst):
        dst.collections = [c for c in src.collections if c == n]
    for c in dst.collections:
        sc.collection.children.link(c)
        for o in c.objects:
            if o.parent is None: o.location.x += x
            if o.name == "metarig" or o.name.startswith("metarig"): o.hide_render = True
    x += 0.75
sc.render.engine = 'BLENDER_WORKBENCH'
sc.display.shading.light = 'STUDIO'; sc.display.shading.color_type = 'VERTEX'
sc.display.shading.show_cavity = True
sc.render.resolution_x = 1800; sc.render.resolution_y = 900
sc.world = bpy.data.worlds.new("w"); sc.world.color = (0.32, 0.33, 0.36)
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
cx = (x - 0.75) / 2
def shot(path, loc, tgt, lens):
    cam.location = Vector(loc); cam.rotation_euler = (Vector(tgt) - cam.location).to_track_quat('-Z', 'Y').to_euler()
    cam.data.lens = lens; sc.render.filepath = path; bpy.ops.render.render(write_still=True)
shot(OUTP + "_front.png", (cx, -7.0, 0.95), (cx, 0, 0.8), 50)
shot(OUTP + "_three_quarter.png", (cx + 3.2, -6.2, 1.3), (cx, 0, 0.75), 50)
