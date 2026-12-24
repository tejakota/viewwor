"""
Put a Mixamo animation (or any animation on a skeleton with Mixamo bone names) on a kit character (Blender 4.x).

    blender -b --python retarget_mixamo.py -- <character .glb/.fbx/.blend> <animation .fbx> <output .glb|.fbx|.blend> [--in-place]

Every kit bone is made to point exactly where the animation's bone points (world space), whatever the two skeletons'
proportions, bone axes and rest poses (Mixamo rests with the elbows bent ~40 degrees, the kit's are straight - copied
naively, a walking arm would bend backwards). The largest remaining direction difference is printed. The hips'
travel is scaled by the ratio of hip heights. --in-place keeps the hips over the spot (no forward travel).
In Unity (Humanoid), Unreal (IK Retargeter) and Godot (humanoid retargeting) none of this is needed: the bone names
map automatically and the engine retargets.
"""
import bpy, sys, os, math
from mathutils import Quaternion
import numpy as np
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:]
CHAR, ANIM, OUTF = argv[0], argv[1], argv[2]
IN_PLACE = "--in-place" in argv

bpy.ops.wm.read_factory_settings(use_empty=True)
def load(path):
    before = set(bpy.data.objects)
    ext = os.path.splitext(path)[1].lower()
    if ext == ".glb" or ext == ".gltf": bpy.ops.import_scene.gltf(filepath=path)
    elif ext == ".fbx": bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=False)
    elif ext == ".blend":
        with bpy.data.libraries.load(path, link=False) as (src, dst): dst.objects = src.objects
        for o in dst.objects:
            if o: bpy.context.scene.collection.objects.link(o)
    return [o for o in bpy.data.objects if o not in before]
tgt_objs = load(CHAR)
tgt = next(o for o in tgt_objs if o.type == 'ARMATURE')
src_objs = load(ANIM)
src = next(o for o in src_objs if o.type == 'ARMATURE')
for o in src_objs:
    if o.type == 'MESH': o.hide_render = True; o.hide_viewport = True

def short(n): return n.split(":")[-1]
src_by = {short(b.name): b.name for b in src.pose.bones}
pairs = [(src_by[short(b.name)], b.name) for b in tgt.pose.bones if short(b.name) in src_by]
print("RETARGET", len(pairs), "bones matched by name")
# Animations made on a skeleton with fewer fingers (Mixamo can rig a hand with only the thumb, index and ring finger -
# this happens with the clips here): the kit's middle and little fingers would stay out straight while the others curl,
# which looks like a claw. A missing finger copies the curl of its neighbours (middle: index and ring; little: ring).
have = set(src_by)
SUB = {}
for b in tgt.pose.bones:
    sn = short(b.name)
    if sn in src_by: continue
    for side in ("Left", "Right"):
        for j in (1, 2, 3):
            if sn == f"{side}HandMiddle{j}": SUB[b.name] = [src_by[n] for n in (f"{side}HandIndex{j}", f"{side}HandRing{j}") if n in have]
            if sn == f"{side}HandPinky{j}": SUB[b.name] = [src_by[n] for n in (f"{side}HandRing{j}",) if n in have]
SUB = {k: v for k, v in SUB.items() if v}
if SUB: print("fingers missing in the animation, copied from their neighbours:", len(SUB))
act = src.animation_data.action if src.animation_data else None
f0, f1 = (int(act.frame_range[0]), int(act.frame_range[1])) if act else (1, 1)
sc = bpy.context.scene; sc.frame_start, sc.frame_end = f0, f1

def wrot(obj, M): return (obj.matrix_world @ M).to_quaternion()
src_rest = {s: wrot(src, src.data.bones[s].matrix_local) for s, _ in pairs}
for v in SUB.values():
    for s_ in v: src_rest.setdefault(s_, wrot(src, src.data.bones[s_].matrix_local))
tgt_rest = {t: wrot(tgt, tgt.data.bones[t].matrix_local) for _, t in pairs}
for t in SUB: tgt_rest[t] = wrot(tgt, tgt.data.bones[t].matrix_local)
# The two rest poses are both 'T-poses' but not identical: Mixamo's skeletons rest with the elbows bent ~40 degrees,
# the kit's arms are straight. Copying each arm bone's turn away from its own rest would then leave the kit's elbow 40
# degrees less bent than the source's - a walking arm (elbow bent 5-20 degrees) ends up bent BACKWARDS. So each kit
# arm bone (upper arm, forearm, hand) is first swung onto the source bone's rest direction, and the source's motion is
# applied from there: those bones point exactly where the source's point. (Other bones: see below.)
def wdir(obj, b): return (obj.matrix_world.to_3x3() @ (b.tail_local - b.head_local)).normalized()
align = {}
for s, t in pairs:
    # Only the arm chain is swung onto the source's rest direction. Every other bone keeps its turn AWAY FROM ITS OWN
    # REST: the two skeletons place the pelvis, spine, neck, clavicle and foot bones differently (Mixamo's clavicle
    # bone rests 20 deg below horizontal, the kit's 10 deg; its pelvis bone 15 deg off; its foot bone 16 deg), so
    # copying those directions outright would drop the shoulders ~25 deg (sloped, collapsed shoulders), tilt the
    # pelvis, push the neck forward and tip the feet. Both characters stand upright with flat feet at rest, so the
    # turn from rest is the motion itself.
    if short(t).replace("Left", "").replace("Right", "") in ("Arm", "ForeArm", "Hand"):
        align[t] = wdir(tgt, tgt.data.bones[t]).rotation_difference(wdir(src, src.data.bones[s]))
    else:
        align[t] = Quaternion()
hips_s = next((s for s, t in pairs if short(s) == "Hips"), None); hips_t = next((t for s, t in pairs if short(t) == "Hips"), None)
hs0 = (src.matrix_world @ src.data.bones[hips_s].head_local) if hips_s else Vector()
ht0 = (tgt.matrix_world @ tgt.data.bones[hips_t].head_local) if hips_t else Vector()
k = ht0.z / hs0.z if hips_s and abs(hs0.z) > 1e-6 else 1.0
print(f"hip heights: animation {hs0.z:.3f} m, character {ht0.z:.3f} m -> travel x{k:.3f}")

for pb in tgt.pose.bones: pb.rotation_mode = 'QUATERNION'
# Fingers: each joint's CURL is measured on the animation (the angle between a finger bone and the bone before it) and
# applied as a curl toward this character's own palm, about each joint's own hinge, within real ranges (knuckle 0-90,
# middle joint 0-105, end joint 0-80 degrees; thumb less). Copying finger rotations directly fails whenever the two
# hands rest differently (palm down vs palm forward, three fingers vs five): the fingers curl sideways into a claw.
FN = ("Thumb", "Index", "Middle", "Ring", "Pinky")
FINGERS = {}
for side in ("Left", "Right"):
    for fn in FN:
        for j in (1, 2, 3):
            tn = next((b.name for b in tgt.pose.bones if short(b.name) == f"{side}Hand{fn}{j}"), None)
            if not tn: continue
            srcs = [src_by[n] for n in ([f"{side}Hand{fn}{j}"] if f"{side}Hand{fn}{j}" in src_by else
                    ([f"{side}HandIndex{j}", f"{side}HandRing{j}"] if fn == "Middle" else [f"{side}HandRing{j}"] if fn == "Pinky" else [])) if n in src_by]
            if not srcs: continue
            FINGERS[tn] = (srcs, side, fn, j)
def hinge_axis(tn, side):
    """The local axis (and sign) that curls this finger joint toward the palm, found by trying (T-pose: palms down).
    The thumb folds across the palm toward the middle joint of the index finger."""
    pb = tgt.pose.bones[tn]; best = None
    palm = Vector((0, 0, -1))
    if "Thumb" in tn:
        ix = next((b for b in tgt.pose.bones if short(b.name) == f"{side}HandIndex2"), None)
        if ix: palm = ((tgt.matrix_world @ ix.head) - (tgt.matrix_world @ pb.head)).normalized() + Vector((0, 0, -0.5))
    for ax in (Vector((1, 0, 0)), Vector((0, 0, 1))):
        for sg in (1, -1):
            pb.rotation_quaternion = Quaternion(ax, sg * 0.6); bpy.context.view_layer.update()
            d = (tgt.matrix_world.to_3x3() @ (pb.tail - pb.head)).normalized()
            sc_ = d.dot(palm.normalized())
            if best is None or sc_ > best[0]: best = (sc_, ax * sg)
    pb.rotation_quaternion = Quaternion(); bpy.context.view_layer.update()
    return best[1]
from mathutils import Quaternion
AX = {tn: hinge_axis(tn, v[1]) for tn, v in FINGERS.items()}
LIMIT = {1: 90, 2: 105, 3: 80}; THUMB = {1: 30, 2: 45, 3: 45}
# How far each finger may close on THIS hand: the joints are curled together (in the 90 : 105 : 80 pattern of a fist)
# until the fingertip's pad reaches the palm's skin - a finger can rest on the palm but never sink into it (with the
# full angles the tips went inside the hand and the fist looked like stumps). Found by trying, on the skinned mesh.
tmesh = next(o for o in tgt_objs if o.type == 'MESH' and len(o.vertex_groups) > 10)
import numpy as np
def eval_co():
    dg = bpy.context.evaluated_depsgraph_get(); ev = tmesh.evaluated_get(dg); me = ev.to_mesh()
    co = np.zeros(len(me.vertices) * 3); me.vertices.foreach_get("co", co); ev.to_mesh_clear()
    return (np.array(tmesh.matrix_world) @ np.c_[co.reshape(-1, 3), np.ones(len(co) // 3)].T).T[:, :3]
vg = {g.name: g.index for g in tmesh.vertex_groups}
W = {}
for v in tmesh.data.vertices:
    for g in v.groups:
        if g.weight > 0.5: W.setdefault(g.group, []).append(v.index)
REST = eval_co()
FIST = {}
for side in ("Left", "Right"):
    hand = next(b.name for b in tgt.pose.bones if short(b.name) == f"{side}Hand")
    palm_v = np.array(W.get(vg.get(hand, -1), []))
    if not len(palm_v): continue
    pz = REST[palm_v][:, 2]; palm_level = np.percentile(pz, 8)          # the palm's skin (palms face down in the T-pose)
    for fn in ("Index", "Middle", "Ring", "Pinky"):
        bones = [next((b.name for b in tgt.pose.bones if short(b.name) == f"{side}Hand{fn}{j}"), None) for j in (1, 2, 3)]
        if None in bones or bones[0] not in AX: continue
        tip_v = np.array(W.get(vg.get(bones[2], -1), []))
        if not len(tip_v): continue
        best = 1.0
        for k in np.linspace(0.05, 1.0, 20):
            for j, b in enumerate(bones): tgt.pose.bones[b].rotation_quaternion = Quaternion(AX[b], math.radians(k * LIMIT[j + 1]))
            bpy.context.view_layer.update()
            co = eval_co()
            # the tip is under the palm (in the fist) and has come back up to the palm's skin
            tip = co[tip_v]; back = (tip[:, 2] > palm_level - 0.004)
            near = np.linalg.norm(tip[:, :2].mean(0) - REST[palm_v][:, :2].mean(0)) < 0.06
            if k > 0.5 and back.any() and near: best = k - 0.05; break
        for b in bones: tgt.pose.bones[b].rotation_quaternion = Quaternion()
        FIST[(side, fn)] = best
bpy.context.view_layer.update()
print("fist closure per finger (1 = the full 90/105/80):", {f"{a[0]}{a[1]}": round(b, 2) for a, b in FIST.items()})
def parent_dir_src(sn):
    b = src.pose.bones[sn].parent
    return (src.matrix_world.to_3x3() @ (b.tail - b.head)).normalized() if b else None
def dir_src(sn):
    b = src.pose.bones[sn]; return (src.matrix_world.to_3x3() @ (b.tail - b.head)).normalized()
def src_curl(sn, j):
    if j == 1:
        # knuckle: against the hand's own direction at rest-relative terms (the source hand at rest holds its fingers
        # straight out from the hand), so the knuckle's curl is its turn relative to the hand, less the rest angle
        hb = src.pose.bones[sn].parent; rest_ang = math.degrees(src.data.bones[sn].vector.angle(src.data.bones[hb.name].vector)) if hb else 0
        return max(0.0, math.degrees(dir_src(sn).angle(parent_dir_src(sn))) - rest_ang)
    return math.degrees(dir_src(sn).angle(parent_dir_src(sn)))
print("fingers curled from the animation:", len(FINGERS))
order = [b.name for b in tgt.data.bones]   # parents before children
tmap = dict((t, s) for s, t in pairs)
first = None
worst_dir = 0.0
for f in range(f0, f1 + 1):
    sc.frame_set(f)
    for tn in order:
        if tn in FINGERS: continue
        if tn in SUB and False:   # (replaced by the finger curl below) the animation does not have: its neighbours' curl, about its own rest
            qs = [wrot(src, src.pose.bones[s_].matrix) @ src_rest[s_].inverted() for s_ in SUB[tn]]
            q = qs[0] if len(qs) == 1 else qs[0].slerp(qs[1], 0.5)
            tp = tgt.pose.bones[tn]
            Mw = tgt.matrix_world.inverted().to_quaternion() @ (q @ tgt_rest[tn])
            tp.matrix = Matrix.LocRotScale(tp.matrix.to_translation(), Mw, None)
            bpy.context.view_layer.update()
            tp.keyframe_insert("rotation_quaternion", frame=f)
            continue
        if tn not in tmap: continue
        sn = tmap[tn]; sp = src.pose.bones[sn]; tp = tgt.pose.bones[tn]
        q = wrot(src, sp.matrix) @ src_rest[sn].inverted()              # the bone's world turn away from its T-pose
        want = q @ align[tn] @ tgt_rest[tn]                               # the same turn on this character's bone
        Mw = tgt.matrix_world.inverted().to_quaternion() @ want
        M = tp.matrix.copy()
        loc = M.to_translation()
        if tn == hips_t:
            hw = src.matrix_world @ sp.head
            if first is None: first = hw.copy()
            d = (hw - hs0) * k
            if IN_PLACE: d.x = 0; d.y = 0
            loc = tgt.matrix_world.inverted() @ (ht0 + d)
        tp.matrix = Matrix.LocRotScale(loc, Mw, None)
        bpy.context.view_layer.update()
        tp.keyframe_insert("rotation_quaternion", frame=f)
        if tn == hips_t: tp.keyframe_insert("location", frame=f)
    grip = {}
    for side in ("Left", "Right"):   # how closed the hand is: the index finger's curl, 0 (open) .. 1 (fist)
        c = [sum(src_curl(s_, j) for s_ in v[0]) / len(v[0]) for tn, v in FINGERS.items() if v[1] == side and v[2] == "Index" for j in [v[3]]]
        grip[side] = min(1.0, (sum(c) / max(1, len(c))) / 70.0)
    for tn, (srcs, side, fn, j) in FINGERS.items():
        a = sum(src_curl(s_, j) for s_ in srcs) / len(srcs)
        if fn == "Thumb": a = max(a, grip[side] * THUMB[j])     # in a fist the thumb folds over the fingers
        a = min(a, (THUMB if fn == "Thumb" else LIMIT)[j] * (FIST.get((side, fn), 1.0) if fn != "Thumb" else 1.0))
        tp = tgt.pose.bones[tn]; tp.rotation_quaternion = Quaternion(AX[tn], math.radians(a))
        tp.keyframe_insert("rotation_quaternion", frame=f)
    bpy.context.view_layer.update()
    # check: every bone points where the source bone points
    for sn, tn in pairs:
        if tn in FINGERS or short(tn).replace("Left", "").replace("Right", "") not in ("Arm", "ForeArm", "Hand"): continue
        ds = (src.matrix_world.to_3x3() @ (src.pose.bones[sn].tail - src.pose.bones[sn].head)).normalized()
        dt_ = (tgt.matrix_world.to_3x3() @ (tgt.pose.bones[tn].tail - tgt.pose.bones[tn].head)).normalized()
        err = math.degrees(ds.angle(dt_)); worst_dir = max(worst_dir, err)
for o in src_objs: bpy.data.objects.remove(o)

# ---------- contacts: a hand never goes into the body
# The source actor has other proportions (limb lengths, thigh and chest thickness), so a hand that rests on the
# actor's knee or brushes the actor's thigh would end up inside this character's. The body that hands must stay out
# of (legs, hips, trunk, neck, head - skin and clothes) is measured once at rest, per bone, as an outer radius round
# the bone's axis at each height and angle: a closed solid that moves rigidly with its bone. Each frame, forearm,
# hand and finger vertices are tested against it; where any is inside, the upper arm turns about the shoulder just
# enough to bring it out onto the surface (a 4 mm gap), the elbow's bend kept as animated, until nothing is inside.
GAP = 0.004
mesh_obs = [o for o in tgt_objs if o.type == 'MESH' and len(o.data.vertices) > 1000]
body_ob = max(mesh_obs, key=lambda o: len(o.data.vertices)) if mesh_obs else None
if body_ob is not None and "--no-contacts" not in argv:
    me_ = body_ob.data; gname = {g.index: g.name for g in body_ob.vertex_groups}
    vdom = []
    for v in me_.vertices:
        best = max(v.groups, key=lambda g: g.weight, default=None)
        vdom.append(gname.get(best.group, "") if best else "")
    Wa = np.array(tgt.matrix_world.inverted() @ body_ob.matrix_world)
    co0 = np.empty(len(me_.vertices) * 3); me_.vertices.foreach_get("co", co0); co0 = co0.reshape(-1, 3) @ Wa[:3, :3].T + Wa[:3, 3]
    SOLID = [t for _, t in pairs if short(t) in ("Hips", "Spine", "Spine1", "Spine2", "Neck", "Head", "LeftUpLeg", "LeftLeg", "RightUpLeg", "RightLeg")]
    NT, NA, T0, T1 = 36, 24, -0.6, 1.6
    solid = {}
    for bn in SOLID:
        bb = tgt.data.bones[bn]; h0 = np.array(bb.head_local); ax = np.array(bb.tail_local) - h0; L = np.linalg.norm(ax); ax /= L
        ref = np.array(bb.matrix_local.to_3x3().col[2]); ref -= ax * ref.dot(ax); ref /= np.linalg.norm(ref); ref2 = np.cross(ax, ref)
        idx = np.array([i for i, n in enumerate(vdom) if n == bn], int)
        if len(idx) < 20: continue
        d = co0[idx] - h0; t = d @ ax / L; rv = d - np.outer(d @ ax, ax); r = np.linalg.norm(rv, axis=1)
        th = np.arctan2(rv @ ref2, rv @ ref)
        ti = np.clip(((t - T0) / (T1 - T0) * NT).astype(int), 0, NT - 1); ai = ((th + np.pi) / (2 * np.pi) * NA).astype(int) % NA
        R = np.zeros((NT, NA)); np.maximum.at(R, (ti, ai), r)
        # 'inside' needs a real wall on every side: empty bins stay empty (open), small gaps between bins are closed
        for _ in range(2):
            Rn = np.maximum(np.roll(R, 1, 1), np.roll(R, -1, 1)); R = np.where((R == 0) & (np.roll(R, 1, 1) > 0) & (np.roll(R, -1, 1) > 0), Rn, R)
        solid[bn] = (h0, ax, L, ref, ref2, R * 0.97)       # 3 % inside the outermost vertex: cloth folds, not the body
    movers = {side: np.array([i for i, n in enumerate(vdom) if short(n).startswith(side) and short(n)[len(side):].startswith(("ForeArm", "Hand"))], int) for side in ("Left", "Right")}
    arm_pb = {side: tgt.pose.bones[next(t for _, t in pairs if short(t) == f"{side}Arm")] for side in ("Left", "Right")}
    def eval_arm(idx):
        dg = bpy.context.evaluated_depsgraph_get(); e = body_ob.evaluated_get(dg); m = e.to_mesh()
        co = np.empty(len(m.vertices) * 3); m.vertices.foreach_get("co", co); e.to_mesh_clear()
        return co.reshape(-1, 3)[idx] @ Wa[:3, :3].T + Wa[:3, 3]
    def inside_depth(bn, Q):
        h0, ax, L, ref, ref2, R = solid[bn]
        d = Q - h0; t = d @ ax / L; rv = d - np.outer(d @ ax, ax); r = np.linalg.norm(rv, axis=1)
        th = np.arctan2(rv @ ref2, rv @ ref)
        ti = np.clip(((t - T0) / (T1 - T0) * NT).astype(int), 0, NT - 1); ai = ((th + np.pi) / (2 * np.pi) * NA).astype(int) % NA
        wall = R[ti, ai]
        return np.where((t > T0) & (t < T1) & (wall > 0), wall + GAP - r, -1.0), rv, r, t, wall
    UP = np.array(tgt.matrix_world.inverted().to_3x3() @ Vector((0, 0, 1))); UP /= np.linalg.norm(UP)
    SPHERE = [np.array(v) / np.linalg.norm(v) for v in ((x, y, z) for x in (-1, 0, 1) for y in (-1, 0, 1) for z in (-1, 0, 1)) if any(v)]
    Mw_ = np.array(tgt.matrix_world)
    def floor_depth(P):     # how far below the floor (world z = 0) the lowest point is, plus the gap
        z = P @ Mw_[2, :3] + Mw_[2, 3]
        return float(GAP - z.min())
    def exit_dir(P, shoulder):
        """The way out for points of P that are inside: over a limb lying across (a forearm on a knee) - up, the way
        it would rest on it; near a surface - straight out of it; otherwise toward the shoulder the arm reaches from."""
        best = (0.0, None)
        fd = floor_depth(P)
        if fd > 0: best = (fd, [UP.copy()])                              # a hand on the ground: up off it
        for bn in solid:
            pbm = tgt.pose.bones[bn].matrix; Mr = np.array(tgt.data.bones[bn].matrix_local @ pbm.inverted())
            Q = P @ Mr[:3, :3].T + Mr[:3, 3]; dep, rv, r, t, wall = inside_depth(bn, Q); ins = dep > 0
            if not ins.any() or dep.max() <= best[0]: continue
            ax_w = np.array(pbm.to_3x3() @ tgt.data.bones[bn].matrix_local.to_3x3().inverted() @ Vector(solid[bn][1]))
            back = np.array(Mr[:3, :3].T)                       # rest -> posed rotation
            cands = [back @ rv[ins].sum(0)]                                # straight out of the surface
            up_perp = UP - ax_w * UP.dot(ax_w)
            if np.linalg.norm(up_perp) > 0.3: cands.append(up_perp)          # up, resting on a limb lying across
            sh = np.array(shoulder) - P[ins].mean(0); cands.append(sh - ax_w * sh.dot(ax_w))   # toward the shoulder
            best = (float(dep.max()), [c / (np.linalg.norm(c) + 1e-9) for c in cands if np.linalg.norm(c) > 1e-6])
        return best
    def need_along(P, d_w):
        """How far P has to move along d_w (posed armature space) for every point to be out of every solid."""
        need, worst, at = 0.0, 0.0, None
        fd = floor_depth(P)
        if fd > 0:
            worst = fd; up_ = float(np.dot(d_w, UP)); need = fd / up_ if up_ > 0.2 else 0.24; at = P[np.argmin(P @ Mw_[2, :3])]
        for bn in solid:
            pbm = tgt.pose.bones[bn].matrix; Mr = np.array(tgt.data.bones[bn].matrix_local @ pbm.inverted())
            Q = P @ Mr[:3, :3].T + Mr[:3, 3]; dep = inside_depth(bn, Q)[0]; ins = dep > 0
            if not ins.any(): continue
            worst = max(worst, float(dep.max())); dr = Mr[:3, :3] @ d_w; Qi = Q[ins]
            for st in range(1, 61):
                if (inside_depth(bn, Qi + dr * 0.004 * st)[0] <= 0).all(): break
            if 0.004 * st > need: need, at = 0.004 * st, P[ins].mean(0)
        return worst, need, at
    best_bn = [None]
    worst_before = worst_after = 0.0; frames_fixed = 0; corr = {}; prev_dir = {}
    for f in range(f0, f1 + 1):
        sc.frame_set(f); touched = False
        for side in ("Left", "Right"):
            dir_w = None; q_start = arm_pb[side].matrix.to_quaternion()
            for it in range(12):
                P = eval_arm(movers[side])
                if dir_w is None:
                    # of the ways out, the one needing the least movement (the previous frame's way first: the
                    # correction stays continuous from frame to frame)
                    dep0, cands = exit_dir(P, arm_pb[side].head)
                    worst_before = max(worst_before, dep0 - GAP)
                    if cands is None: prev_dir[side] = None; break
                    if prev_dir.get(side) is not None: cands = [prev_dir[side]] + cands
                    cands = cands + SPHERE              # and every other way, for a hand wedged between two parts
                    scored = [(need_along(P, c)[1] * (0.8 if k == 0 and prev_dir.get(side) is not None else 1.0), k, c) for k, c in enumerate(cands)]
                    dir_w = min(scored, key=lambda x: x[0])[2]; prev_dir[side] = dir_w
                dep, need, at = need_along(P, dir_w)
                if os.environ.get("CONTACT_DEBUG") and dep > 0: print("  CDBG", f, side, it, round(dep * 1000), round(need * 1000))
                if dep <= 0.001 or at is None: break
                pb = arm_pb[side]; hd = pb.head.copy()
                v = Vector(at) - hd; R_ = v.rotation_difference(v + Vector(dir_w * need)).to_matrix().to_4x4()
                pb.matrix = Matrix.Translation(hd) @ R_ @ Matrix.Translation(-hd) @ pb.matrix
                bpy.context.view_layer.update(); touched = True
            corr.setdefault(side, {})[f] = arm_pb[side].matrix.to_quaternion() @ q_start.inverted()
            worst_after = max(worst_after, need_along(eval_arm(movers[side]), UP)[0] - GAP)
        if touched:
            frames_fixed += 1
            for side in ("Left", "Right"): arm_pb[side].keyframe_insert("rotation_quaternion", frame=f)
    # ease every correction in and out over a few frames (a contact that starts or ends must not pop): each frame
    # takes the largest of its neighbours' corrections, fading 25 % per frame of distance
    for side in corr:
        have = {f_: q_ for f_, q_ in corr[side].items() if q_.angle > 0.003}
        if not have: continue
        for f_ in range(f0, f1 + 1):
            best_q, best_a = corr[side].get(f_, Quaternion()), corr[side].get(f_, Quaternion()).angle
            for g_, q_ in have.items():
                k_ = 1 - 0.25 * abs(f_ - g_)
                if k_ <= 0 or g_ == f_: continue
                if q_.angle * k_ > best_a + 1e-4: best_q, best_a = Quaternion(q_.axis, q_.angle * k_), q_.angle * k_
            cur = corr[side].get(f_, Quaternion())
            if best_a - cur.angle > 1e-4:
                sc.frame_set(f_); pb = arm_pb[side]; hd = pb.head.copy()
                R_ = (best_q @ cur.inverted()).to_matrix().to_4x4()
                pb.matrix = Matrix.Translation(hd) @ R_ @ Matrix.Translation(-hd) @ pb.matrix
                bpy.context.view_layer.update(); pb.keyframe_insert("rotation_quaternion", frame=f_)
                corr[side][f_] = best_q
    for side in corr:
        print("  CORR", side, " ".join(f"{f_}:{math.degrees(q_.angle):.0f}" for f_, q_ in corr[side].items() if q_.angle > 0.01))
    print(f"CONTACTS: hands/forearms inside the body up to {max(0, worst_before) * 1000:.1f} mm before, {max(0.0, worst_after) * 1000:.1f} mm after; {frames_fixed} frames adjusted")
if tgt.animation_data and tgt.animation_data.action: tgt.animation_data.action.name = os.path.splitext(os.path.basename(ANIM))[0]
ext = os.path.splitext(OUTF)[1].lower()
bpy.ops.object.select_all(action='DESELECT')
for o in tgt_objs: o.select_set(True)
if ext == ".glb": bpy.ops.export_scene.gltf(filepath=OUTF, export_format='GLB', use_selection=True, export_animations=True, export_morph_normal=False, export_try_sparse_sk=True)
elif ext == ".fbx": bpy.ops.export_scene.fbx(filepath=OUTF, use_selection=True, add_leaf_bones=False, bake_anim=True, path_mode='COPY', embed_textures=True, use_mesh_modifiers=False)
else: bpy.ops.wm.save_as_mainfile(filepath=OUTF)
print("WROTE", OUTF, f"frames {f0}-{f1}; arm bones' largest direction difference from the source (before contacts): {worst_dir:.2f} deg")
