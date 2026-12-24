"""Step 1 of the motion pipeline: sample Mixamo FBX clips (Blender, headless) into per-frame world transforms.

    blender -b --disable-autoexec --python tools/blender/extract_clips.py -- tools/blender/mixamo_clips /tmp/clipdata

Writes <clip>.json per FBX: fps, frame count, and for each used mixamorig bone its rest and per-frame world
rotation (quaternion w,x,y,z) and head position, in Blender space (Z up)."""
import bpy, sys, os, glob, json
argv = sys.argv[sys.argv.index("--") + 1:]
SRC, OUT = argv[0], argv[1]
os.makedirs(OUT, exist_ok=True)
BONES = ["Hips", "Spine", "Spine1", "Spine2", "Neck", "Head", "HeadTop_End"]
for s in ("Left", "Right"):
    BONES += [f"{s}Shoulder", f"{s}Arm", f"{s}ForeArm", f"{s}Hand", f"{s}HandIndex1", f"{s}HandIndex2", f"{s}HandIndex3",
              f"{s}HandRing1", f"{s}HandThumb1", f"{s}UpLeg", f"{s}Leg", f"{s}Foot", f"{s}ToeBase", f"{s}Toe_End"]
for f in sorted(glob.glob(os.path.join(SRC, "*.fbx"))):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=f, automatic_bone_orientation=False)
    arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
    act = arm.animation_data.action
    f0, f1 = int(act.frame_range[0]), int(act.frame_range[1])
    sc = bpy.context.scene
    data = {"fps": sc.render.fps, "frames": f1 - f0 + 1, "rest": {}, "anim": {}}
    for b in BONES:
        bb = arm.data.bones["mixamorig:" + b]
        m = arm.matrix_world @ bb.matrix_local
        q = m.to_quaternion()
        data["rest"][b] = {"q": [q.w, q.x, q.y, q.z], "p": list(m.to_translation())}
        data["anim"][b] = {"q": [], "p": []}
    for fr in range(f0, f1 + 1):
        sc.frame_set(fr)
        for b in BONES:
            m = arm.matrix_world @ arm.pose.bones["mixamorig:" + b].matrix
            q = m.to_quaternion()
            data["anim"][b]["q"].append([q.w, q.x, q.y, q.z]); data["anim"][b]["p"].append(list(m.to_translation()))
    name = os.path.splitext(os.path.basename(f))[0]
    json.dump(data, open(os.path.join(OUT, name + ".json"), "w"))
    print("CLIP", name, data["frames"], "frames")
