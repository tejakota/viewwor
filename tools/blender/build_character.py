"""
LAST BELL - character kit builder (Blender 4.x, headless):

    blender -b --disable-autoexec --python tools/blender/build_character.py -- \
        tools/blender/base/BaseHuman.blend tools/blender/skeleton.json assets/body.lbm tools/blender/out

Input
  * base/BaseHuman.blend - a realistic quad-topology male base body in A-pose with its own 61-bone skeleton
    and skin weights (supplied by the project owner; ManuelbastioniLAB/MB-Lab origin - see README).
  * skeleton.json - the game's rest skeleton (47 bones), exported by `LastBell --export-skeleton`.

What it does
  1. Cleans the base body (drops cornea, teeth and fur cards), reduces it to a game budget while keeping the
     face and hands dense, and converts it to game space (+Y up, +Z forward, +X = character's left).
  2. Retargets it onto the game skeleton bone by bone (each base bone's segment is mapped onto the matching game
     bone), and converts the base skin weights to the 47 game bones (incl. neck, 3-joint fingers and thumbs, feet).
  3. Paints clothing zones (shirt, sleeves, trousers, skin, lips, stubble, nails) and bakes cavity shading.
  4. Builds the wardrobe as meshes fitted to the body surface: five hair styles, brows, beard, moustache,
     shirt collar, tie, pocket, placket and buttons, belt and buckle, vest, kurta, shawl, chain, bandana, cap,
     glasses, sunglasses, watch, kada, leather shoes, sneakers, chappals and juttis. Each piece inherits the
     body's weights so it moves with the skin.
  5. Writes the engine kit (.lbm, LBM2) and a Rigify-rigged .blend/.glb of the whole wardrobe.
"""
import bpy, bmesh, json, math, os, struct, sys, random
import numpy as np
from mathutils import Vector, Matrix, Quaternion, kdtree, bvhtree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
BASE = argv[0] if len(argv) > 0 else "base/BaseHuman.blend"
SKEL = argv[1] if len(argv) > 1 else "skeleton.json"
OUT_LBM = argv[2] if len(argv) > 2 else "body.lbm"
OUT_DIR = argv[3] if len(argv) > 3 else "out"
os.makedirs(OUT_DIR, exist_ok=True)
SCALE = 1.02          # base body is 1.76 m; the game's characters stand 1.80 m
BODY_TARGET = 8600    # vertex budget of the body after reduction

sk = json.load(open(SKEL))
B = sk["bones"]
NAMES = sorted(B.keys(), key=lambda n: B[n]["index"])
BI = {n: B[n]["index"] for n in NAMES}
NB = len(NAMES)
def O(n): return np.array(B[n]["origin"])
def AX(n, k): return np.array(B[n][k])
FSEG = sk["fingerSeg"]; TSEG = sk["thumbSeg"]
H = sk["hipHeight"]

# ================================================================== 1. load and clean the base body
bpy.ops.wm.open_mainfile(filepath=os.path.abspath(BASE), load_ui=False)
src = next(o for o in bpy.data.objects if o.type == 'MESH' and len(o.data.vertices) > 5000)
arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')

def g(v):  # Blender (Z up, -Y forward) -> game (Y up, +Z forward)
    return np.array([v[0], v[2], -v[1]]) * SCALE
MB = {b.name: (g(arm.matrix_world @ b.head_local), g(arm.matrix_world @ b.tail_local)) for b in arm.data.bones}

me = src.data
mats = [m.name.split(".")[0] if m else "" for m in me.materials]
bm = bmesh.new(); bm.from_mesh(me)
bmesh.ops.delete(bm, geom=[f for f in bm.faces if mats[f.material_index] in ("cornea", "Fur", "Teeth")], context='FACES')
bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
eye_layer = bm.verts.layers.int.new("eye")
for f in bm.faces:
    if mats[f.material_index] == "human_eyes":
        for v in f.verts: v[eye_layer] = 1
for v in bm.verts:  # to game space
    p = g(v.co); v.co = Vector(p)
bm.normal_update()
clean = bpy.data.meshes.new("clean"); bm.to_mesh(clean); bm.free()
for f in clean.polygons: f.use_smooth = True
work = bpy.data.objects.new("work", clean); bpy.context.scene.collection.objects.link(work)
for vg in src.vertex_groups: work.vertex_groups.new(name=vg.name)
# copy the base weights (same vertex order minus deleted ones: rebuild through positions)
kd = kdtree.KDTree(len(me.vertices))
for v in me.vertices: kd.insert(Vector(g(v.co)), v.index)
kd.balance()
for v in clean.vertices:
    _, i, _ = kd.find(v.co)
    for ge in me.vertices[i].groups:
        work.vertex_groups[ge.group].add([v.index], ge.weight, 'REPLACE')
bpy.data.objects.remove(src)

# reduce: keep the face, ears and hands dense, thin out the large smooth areas
eye_attr = clean.attributes["eye"].data
keep = work.vertex_groups.new(name="decimate")
for v in clean.vertices:
    p = v.co
    face = p.y > 1.55 and p.z > 0.02
    hand = abs(p.x) > 0.6
    neck = 1.38 < p.y < 1.62
    w = 0.0 if (face or eye_attr[v.index].value) else (0.35 if hand else (0.3 if neck else 1.0))
    keep.add([v.index], w, 'REPLACE')
n0 = len(clean.vertices)
m = work.modifiers.new("dec", 'DECIMATE'); m.decimate_type = 'COLLAPSE'
m.vertex_group = "decimate"; m.vertex_group_factor = 1.0; m.use_symmetry = True; m.symmetry_axis = 'X'
m.ratio = BODY_TARGET / n0
dg = bpy.context.evaluated_depsgraph_get()
red = bpy.data.meshes.new_from_object(work.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
work.modifiers.clear(); old = work.data; work.data = red; bpy.data.meshes.remove(old)
me = work.data
print("BODY reduced", n0, "->", len(me.vertices))

nv = len(me.vertices)
P0 = np.zeros(nv * 3); me.vertices.foreach_get("co", P0); P0 = P0.reshape(-1, 3)
EYE = np.array([me.attributes["eye"].data[i].value for i in range(nv)], bool)
GN = [vg.name for vg in work.vertex_groups]
Wsrc = np.zeros((nv, len(GN)))
for v in me.vertices:
    for ge in v.groups: Wsrc[v.index, ge.group] = ge.weight
Wsrc[:, GN.index("decimate")] = 0
Wsrc /= np.maximum(Wsrc.sum(1, keepdims=True), 1e-9)

# ================================================================== 2. retarget onto the game skeleton
def tail_of(n, seg):  # end point of a game bone that has no child joint
    return O(n) - AX(n, "y") * seg

def seg_xform(a0, b0, a1, b1):
    """Affine map taking the base bone segment (a0->b0) onto the game bone segment (a1->b1):
    shortest-arc rotation plus stretch along the bone."""
    d0 = b0 - a0; d1 = b1 - a1
    l0, l1 = np.linalg.norm(d0), np.linalg.norm(d1)
    u0, u1 = d0 / l0, d1 / l1
    q = Vector(u0).rotation_difference(Vector(u1))
    R = np.array(q.to_matrix())
    S = np.eye(3) + (l1 / l0 - 1) * np.outer(u0, u0)
    M = R @ S
    return M, a1 - M @ a0

IDENT = (np.eye(3), np.zeros(3))
XF = {}
G2 = {}   # base group -> list of (game bone, share)
for s in ("L", "R"):
    XF[f"upperarm_{s}"] = seg_xform(*MB[f"upperarm_{s}"], O(f"upperarm.{s}"), O(f"forearm.{s}"))
    XF[f"lowerarm_{s}"] = seg_xform(*MB[f"lowerarm_{s}"], O(f"forearm.{s}"), O(f"hand.{s}"))
    hx = seg_xform(MB[f"hand_{s}"][0], MB[f"middle01_{s}"][0], O(f"hand.{s}"), O(f"middle1.{s}"))
    XF[f"hand_{s}"] = hx
    for f in ("index", "middle", "ring", "pinky"):
        XF[f"{f}00_{s}"] = hx
        G2[f"{f}00_{s}"] = [(f"hand.{s}", 1)]
        for j in (1, 2, 3):
            fi = ("index", "middle", "ring", "pinky").index(f)
            end = O(f"{f}{j + 1}.{s}") if j < 3 else tail_of(f"{f}3.{s}", FSEG[fi][2])
            XF[f"{f}0{j}_{s}"] = seg_xform(*MB[f"{f}0{j}_{s}"], O(f"{f}{j}.{s}"), end)
            G2[f"{f}0{j}_{s}"] = [(f"{f}{j}.{s}", 1)]
    for j in (1, 2, 3):
        end = O(f"thumb{j + 1}.{s}") if j < 3 else tail_of(f"thumb3.{s}", TSEG[2])
        XF[f"thumb0{j}_{s}"] = seg_xform(*MB[f"thumb0{j}_{s}"], O(f"thumb{j}.{s}"), end)
        G2[f"thumb0{j}_{s}"] = [(f"thumb{j}.{s}", 1)]
    XF[f"thigh_{s}"] = seg_xform(*MB[f"thigh_{s}"], O(f"thigh.{s}"), O(f"shin.{s}"))
    XF[f"calf_{s}"] = seg_xform(*MB[f"calf_{s}"], O(f"shin.{s}"), O(f"foot.{s}"))
    t = O(f"foot.{s}") - MB[f"foot_{s}"][0]
    XF[f"foot_{s}"] = XF[f"toes_{s}"] = (np.eye(3), t)
    G2.update({f"upperarm_{s}": [(f"upperarm.{s}", 1)], f"lowerarm_{s}": [(f"forearm.{s}", 1)], f"hand_{s}": [(f"hand.{s}", 1)],
               f"thigh_{s}": [(f"thigh.{s}", 1)], f"calf_{s}": [(f"shin.{s}", 1)], f"foot_{s}": [(f"foot.{s}", 1)],
               f"toes_{s}": [(f"foot.{s}", 1)], f"clavicle_{s}": [("chest", 1)]})
G2.update({"pelvis": [("pelvis", 1)], "spine01": [("abdomen", 1)], "spine02": [("abdomen", 0.45), ("chest", 0.55)],
           "spine03": [("chest", 1)], "neck": [("neck", 1)], "head": [("head", 1)]})

P = np.zeros_like(P0)
for gi, gname in enumerate(GN):
    w = Wsrc[:, gi]
    if not w.any(): continue
    M, t = XF.get(gname, IDENT)
    P += w[:, None] * (P0 @ M.T + t)
P[EYE] = P0[EYE]  # the eyes sit on the (unchanged) head
me.vertices.foreach_set("co", P.ravel()); me.update()

# game-bone weights, top 4
Wg = np.zeros((nv, NB))
for gi, gname in enumerate(GN):
    for bone, share in G2.get(gname, []):
        Wg[:, BI[bone]] += Wsrc[:, gi] * share
Wg[EYE] = 0; Wg[EYE, BI["head"]] = 1
# relax the neck: blend chest -> neck -> head by height so the throat stretches evenly
neck_lo, neck_hi = O("neck")[1] - 0.03, MB["head"][0][1] + 0.01
for i in np.where((Wg[:, BI["neck"]] + Wg[:, BI["head"]] > 0.2) & (P[:, 1] < neck_hi) & (P[:, 1] > neck_lo - 0.04) & ~EYE)[0]:
    t = np.clip((P[i, 1] - (neck_lo - 0.04)) / (neck_hi - neck_lo + 0.04), 0, 1)
    if P[i, 2] > 0.06 and P[i, 1] > 1.56: continue  # leave the jaw on the head
    row = np.zeros(NB)
    row[BI["chest"]] = max(0, 1 - 2 * t); row[BI["neck"]] = 1 - abs(2 * t - 1); row[BI["head"]] = max(0, 2 * t - 1)
    keep_other = Wg[i].copy(); keep_other[[BI["chest"], BI["neck"], BI["head"]]] = 0
    tot_other = keep_other.sum()
    Wg[i] = keep_other + row * (1 - tot_other)

def top4(W):
    idx = np.argsort(-W, 1)[:, :4]
    val = np.take_along_axis(W, idx, 1)
    val[val < 0.01] = 0
    val /= np.maximum(val.sum(1, keepdims=True), 1e-9)
    return idx, val

me.calc_loop_triangles() if hasattr(me, "calc_loop_triangles") else None
NRM = np.zeros(nv * 3); me.vertices.foreach_get("normal", NRM); NRM = NRM.reshape(-1, 3)
DOM = np.argmax(Wg, 1)
print("RETARGET done; verts", nv)

# ================================================================== landmarks
EYES = [P[EYE & (P[:, 0] * s > 0)].mean(0) for s in (1, -1)]
EYE_Y = EYES[0][1]; EYE_Z = EYES[0][2]
HEADJ = MB["head"][0]
NECK0 = O("neck")
def sstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)

NL_AZ = None; NL_Y = None
def neckline(p):
    """Height of the shirt's neckline around the base of the neck (lowest at the throat). Measured on the body:
    for every direction it is the lowest height where the neck is still slim, so it never runs out onto the shoulders."""
    az = np.arctan2(p[..., 0], p[..., 2] - 0.0)
    if NL_AZ is None: return 1.468 + 0.045 * (1 - np.cos(az)) / 2
    return np.interp(az, NL_AZ, NL_Y, period=2 * np.pi)
def build_neckline():
    global NL_AZ, NL_Y
    tmp = bvhtree.BVHTree.FromPolygons([Vector(p) for p in P], [tuple(f.vertices) for f in me.polygons if not all(EYE[list(f.vertices)])])
    az = np.linspace(-np.pi, np.pi, 73)[:-1]; ys = []
    for a in az:
        d = Vector((math.sin(a), 0, math.cos(a)))
        y = 1.468 + 0.045 * (1 - math.cos(a)) / 2
        lim = 0.082 + 0.025 * max(0.0, math.cos(a)) ** 2
        for _ in range(40):
            hit = tmp.ray_cast(Vector((0, y, 0.008 + (y - 1.47) * 0.25)), d)
            r = math.hypot(hit[0].x, hit[0].z - 0.005) if hit[0] is not None else 1.0
            if r <= lim: break
            y += 0.0015
        ys.append(y)
    ys = np.array(ys)
    for _ in range(3): ys = (np.roll(ys, 1) + ys + np.roll(ys, -1)) / 3
    NL_AZ, NL_Y = az, ys
    print("NECKLINE front %.3f side %.3f back %.3f" % (ys[36], ys[54], ys[0]))

def arm_param(p, s):
    a = O(f"upperarm.{s}"); b = O(f"hand.{s}")
    d = b - a; return np.clip(((p - a) @ d) / (d @ d), 0, 1)

def is_bone(D, prefix):
    return np.isin(D, [BI[n] for n in NAMES if n.startswith(prefix)])

def beard_mask(p):
    x, y, z = p[..., 0], p[..., 1], p[..., 2]
    front = sstep(-0.02, 0.03, z)
    m = sstep(1.668, 1.655, y) * sstep(1.535, 1.56, y) * front
    m *= 1 - sstep(0.02, 0.03, np.abs(x)) * sstep(1.632, 1.645, y)            # not on the cheekbone near the nose
    lips = (np.abs(x) < 0.025) & (y > 1.592) & (y < 1.628) & (z > 0.136)
    m = np.where(lips, 0, m)
    nose = (np.abs(x) < 0.022) & (y > 1.632) & (z > 0.14)
    m = np.where(nose, 0, m)
    side = sstep(0.083, 0.072, np.abs(x))
    return m * side

def body_zones(P, N, D):
    n = len(P); zone = np.zeros(n, np.uint8); param = np.zeros(n, np.float32)
    x, y, z = P[:, 0], P[:, 1], P[:, 2]
    trunk = np.isin(D, [BI["pelvis"], BI["abdomen"], BI["chest"], BI["neck"], BI["head"]])
    yn = neckline(P)
    torso = trunk & (y < yn) & (D != BI["head"])
    vneck = (z > 0.05) & (np.abs(x) < 0.022 * np.clip((y - (yn - 0.055)) / 0.055, 0, 1)) & (y > yn - 0.055)
    zone[torso & (y >= 1.045)] = 1
    zone[torso & (y < 1.045)] = 5
    for s in ("L", "R"):
        armv = np.isin(D, [BI[f"upperarm.{s}"], BI[f"forearm.{s}"]])
        zone[armv] = 2; param[armv] = arm_param(P[armv], s)
        hand = is_bone(D, "hand." + s) | np.isin(D, [BI[n] for n in NAMES if n.endswith("." + s) and n[:-3] in ("index1", "index2", "index3", "middle1", "middle2", "middle3", "ring1", "ring2", "ring3", "pinky1", "pinky2", "pinky3", "thumb1", "thumb2", "thumb3")])
        zone[hand] = 4
        legv = np.isin(D, [BI[f"thigh.{s}"], BI[f"shin.{s}"]])
        zone[legv & (y > 0.118)] = 3
        # finger nails: back of the last joint
        for f in ("index", "middle", "ring", "pinky", "thumb"):
            last = BI[f"{f}3.{s}"]
            sel = D == last
            if sel.any():
                hx = AX(f"{f}3.{s}", "x") * (1 if s == "L" else -1)
                o = O(f"{f}3.{s}"); ax = -AX(f"{f}3.{s}", "y")
                along = (P[sel] - o) @ ax
                ln = FSEG[("index", "middle", "ring", "pinky").index(f)][2] if f != "thumb" else TSEG[2]
                nail = (N[sel] @ hx > 0.45) & (along > ln * 0.3)
                idx = np.where(sel)[0][nail]; zone[idx] = 27
    # toe nails
    for s in ("L", "R"):
        f = D == BI[f"foot.{s}"]
        toe = f & (z > 0.17) & (y < 0.03) & (N[:, 1] > 0.35)
        zone[toe] = 27
    head = np.isin(D, [BI["head"], BI["neck"]])
    lips = head & (np.abs(x) < 0.027) & (y > 1.590) & (y < 1.630) & (z > 0.132)
    zone[lips] = 6
    zone[head & (beard_mask(P) > 0.5) & (zone == 0)] = 8
    footish = np.isin(D, [BI["foot.L"], BI["foot.R"], BI["shin.L"], BI["shin.R"]]) & (y < 0.135) & (zone == 0)
    zone[footish] = 33
    zone[EYE] = 18
    return zone, param

build_neckline()
ZONE, PARAM = body_zones(P, NRM, DOM)

# eyes: white, iris and pupil by the angle from the eye's forward axis
for c in EYES:
    for i in np.where(EYE & ((P[:, 0] > 0) == (c[0] > 0)))[0]:
        d = P[i] - c; d /= np.linalg.norm(d) + 1e-9
        a = math.acos(max(-1, min(1, d[2])))
        ZONE[i] = 20 if a < 0.17 else (19 if a < 0.47 else 18)

# clothes hang off the body: under the shirt and trousers the anatomy is relaxed (Taubin smoothing, so the
# volume is kept) and the surface lifted a few millimetres; the crotch and chest lose their nude detail
E = np.zeros(len(me.edges) * 2, np.int64); me.edges.foreach_get("vertices", E); E = E.reshape(-1, 2)
def nbr_avg(X):
    s_ = np.zeros_like(X); c_ = np.zeros(len(X))
    np.add.at(s_, E[:, 0], X[E[:, 1]]); np.add.at(s_, E[:, 1], X[E[:, 0]])
    np.add.at(c_, E[:, 0], 1); np.add.at(c_, E[:, 1], 1)
    return s_ / np.maximum(c_, 1).reshape((-1,) + (1,) * (X.ndim - 1))
cloth = (np.isin(ZONE, [1, 5, 3]) | ((ZONE == 2) & (PARAM < 0.32))).astype(float)
for _ in range(4): cloth = 0.5 * cloth + 0.5 * nbr_avg(cloth)
cloth[EYE] = 0
crotch = sstep(1.0, 0.9, P[:, 1]) * sstep(0.12, 0.05, np.abs(P[:, 0])) * sstep(-0.02, 0.04, P[:, 2])
chestd = sstep(1.20, 1.28, P[:, 1]) * sstep(1.42, 1.36, P[:, 1]) * sstep(0.0, 0.05, P[:, 2])
k = np.clip(cloth * (0.55 + 0.4 * np.maximum(crotch, chestd)), 0, 0.95)
V = P.copy()
for it in range(10):
    V = V + (k * (0.5 if it % 2 == 0 else -0.53))[:, None] * (nbr_avg(V) - V)
for it in range(4):
    V = V + (k * 0.5 * crotch)[:, None] * (nbr_avg(V) - V)
P = V
me.vertices.foreach_set("co", P.ravel()); me.update()
NRM = np.zeros(nv * 3); me.vertices.foreach_get("normal", NRM); NRM = NRM.reshape(-1, 3)
P = P + NRM * (0.004 * cloth + 0.004 * crotch * cloth)[:, None]
me.vertices.foreach_set("co", P.ravel()); me.update()
NRM = np.zeros(nv * 3); me.vertices.foreach_get("normal", NRM); NRM = NRM.reshape(-1, 3)

# cavity shading: concave creases (eyelids, nostrils, ears, mouth corners, armpits) darken
def cavity(Pv, Nv, edges, n_iter=2):
    nbr_sum = np.zeros_like(Pv); cnt = np.zeros(len(Pv))
    np.add.at(nbr_sum, edges[:, 0], Pv[edges[:, 1]]); np.add.at(nbr_sum, edges[:, 1], Pv[edges[:, 0]])
    np.add.at(cnt, edges[:, 0], 1); np.add.at(cnt, edges[:, 1], 1)
    lap = nbr_sum / np.maximum(cnt, 1)[:, None] - Pv
    elen = np.linalg.norm(Pv[edges[:, 0]] - Pv[edges[:, 1]], axis=1)
    avg = np.zeros(len(Pv)); np.add.at(avg, edges[:, 0], elen); np.add.at(avg, edges[:, 1], elen); avg /= np.maximum(cnt, 1)
    c = (lap * Nv).sum(1) / np.maximum(avg, 1e-6)   # >0 concave
    for _ in range(n_iter):
        s = np.zeros(len(Pv)); np.add.at(s, edges[:, 0], c[edges[:, 1]]); np.add.at(s, edges[:, 1], c[edges[:, 0]])
        c = 0.5 * c + 0.5 * s / np.maximum(cnt, 1)
    return np.clip(1 - np.maximum(c, 0) * 1.4, 0.45, 1.0)

SHADE = cavity(P, NRM, E)
mouth_in = (np.abs(P[:, 0]) < 0.026) & (P[:, 1] > 1.594) & (P[:, 1] < 1.618) & (P[:, 2] < 0.137) & (P[:, 2] > 0.085)
SHADE[mouth_in] = 0.28; ZONE[mouth_in] = 6

# ================================================================== 3. wardrobe helpers
KD = kdtree.KDTree(nv)
for i in range(nv): KD.insert(Vector(P[i]), i)
KD.balance()
BODYTRIS = np.array([tuple(t.vertices) for t in me.loop_triangles]) if len(me.loop_triangles) else None
bvh = bvhtree.BVHTree.FromPolygons([Vector(p) for p in P], [tuple(f.vertices) for f in me.polygons if not all(EYE[list(f.vertices)])])

def nearest_idx(Q):
    return np.array([KD.find(Vector(q))[1] for q in Q])

def surface(p, out=0.0):
    """Closest point on the skin (and its normal), pushed `out` metres off it."""
    loc, nrm, _, _ = bvh.find_nearest(Vector(p))
    return np.array(loc) + np.array(nrm) * out, np.array(nrm)

PARTS = {}

def finish(name, V, F, zone, bones, weights, param=None, shade=None, ref_normals=None, recalc=False):
    """Triangulates, orients the faces outward, computes smooth normals and stores a kit part."""
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([tuple(v) for v in V], [], [tuple(f) for f in F])
    mesh.update()
    bm2 = bmesh.new(); bm2.from_mesh(mesh)
    bmesh.ops.triangulate(bm2, faces=bm2.faces[:])
    if recalc: bmesh.ops.recalc_face_normals(bm2, faces=bm2.faces[:])
    if ref_normals is not None:
        bm2.normal_update()
        for f_ in bm2.faces:
            rn = sum((Vector(ref_normals[v.index]) for v in f_.verts), Vector())
            if f_.normal.dot(rn) < 0: f_.normal_flip()
    bm2.to_mesh(mesh); bm2.free()
    for f in mesh.polygons: f.use_smooth = True
    mesh.update()
    n = len(mesh.vertices)
    Nv = np.zeros(n * 3); mesh.vertices.foreach_get("normal", Nv)
    T = np.array([tuple(p.vertices) for p in mesh.polygons], np.int32)
    PARTS[name] = dict(P=np.asarray(V, np.float64), N=Nv.reshape(-1, 3), zone=np.asarray(zone, np.uint8),
                       param=np.zeros(n, np.float32) if param is None else np.asarray(param, np.float32),
                       shade=np.ones(n) if shade is None else np.asarray(shade), bones=np.asarray(bones), w=np.asarray(weights), tris=T, mesh=mesh)
    print(f"PART {name:12s} {n:6d} verts {len(T):6d} tris")

def head_weights(n):
    b = np.zeros((n, 4), np.int32); b[:, 0] = BI["head"]
    w = np.zeros((n, 4)); w[:, 0] = 1
    return b, w

def transfer_weights(Q, k=3):
    b = np.zeros((len(Q), 4), np.int32); w = np.zeros((len(Q), 4)); par = np.zeros(len(Q))
    for qi, q in enumerate(Q):
        hits = KD.find_n(Vector(q), k)
        acc = np.zeros(NB); tw = 0; pr = 0
        for _, i, d in hits:
            if EYE[i]: continue
            ww = 1 / (d + 1e-4); acc += Wg[i] * ww; tw += ww; pr += PARAM[i] * ww
        acc /= max(tw, 1e-9)
        idx = np.argsort(-acc)[:4]; val = acc[idx]; val[val < 0.01] = 0; val /= max(val.sum(), 1e-9)
        b[qi] = idx; w[qi] = val; par[qi] = pr / max(tw, 1e-9)
    return b, w, par

def mesh_edges(F):
    e = set()
    for f in F:
        for a, c in zip(f, list(f[1:]) + [f[0]]): e.add((min(a, c), max(a, c)))
    return np.array(sorted(e))

def laplace(V, F, it, fac=0.5, fixed=None):
    E2 = mesh_edges(F)
    for _ in range(it):
        s = np.zeros_like(V); c = np.zeros(len(V))
        np.add.at(s, E2[:, 0], V[E2[:, 1]]); np.add.at(s, E2[:, 1], V[E2[:, 0]])
        np.add.at(c, E2[:, 0], 1); np.add.at(c, E2[:, 1], 1)
        d = s / np.maximum(c, 1)[:, None] - V
        if fixed is not None: d[fixed] = 0
        V = V + fac * d
    return V

def shell(name, mask_fn, off_fn, zone_fn, subdiv=0, smooth=0, sink=0.0025, weights="transfer", region=None):
    """A garment/hair layer fitted to the skin: the body faces under the mask are lifted off the surface by
    off_fn; where the mask fades out the layer dips under the skin, so its edge reads as a clean contour."""
    mb = mask_fn(P, NRM, DOM)
    if region is not None: mb = mb * region(P, NRM, DOM)
    mb[EYE] = 0
    bmx = bmesh.new(); bmx.from_mesh(me)
    bmx.verts.ensure_lookup_table()
    kill = [f for f in bmx.faces if max(mb[v.index] for v in f.verts) < 0.02]
    bmesh.ops.delete(bmx, geom=kill, context='FACES')
    bmesh.ops.delete(bmx, geom=[v for v in bmx.verts if not v.link_faces], context='VERTS')
    if subdiv:
        bmesh.ops.subdivide_edges(bmx, edges=bmx.edges[:], cuts=subdiv, use_grid_fill=True)
    bmx.normal_update()
    bmx.verts.ensure_lookup_table(); bmx.faces.ensure_lookup_table()
    Q = np.array([v.co[:] for v in bmx.verts]); Nq = np.array([v.normal[:] for v in bmx.verts])
    F = [[v.index for v in f.verts] for f in bmx.faces]
    bmx.free()
    oi = nearest_idx(Q)
    D = DOM[oi]
    m = mask_fn(Q, Nq, D)
    if region is not None: m = m * region(Q, Nq, D)
    off = off_fn(Q, Nq, D, m)
    V = Q + Nq * (off * m - sink * (1 - m))[:, None]
    if smooth: V = laplace(V, F, smooth, 0.4)
    z = zone_fn(V, Q, Nq, D, m)
    if weights == "head": b, w = head_weights(len(V)); par = None
    else: b, w, par = transfer_weights(Q)
    sh = 0.92 + 0.08 * np.random.default_rng(len(name)).random(len(V)) if name.startswith(("hair", "beard", "mustache", "brows")) else None
    finish(name, V, F, z, b, w, par, sh)
    return V, F

def merge(name, names):
    """Joins several finished parts into one."""
    ps = [PARTS.pop(n) for n in names]
    off = 0; F = []; Vs = []; Z = []; Bs = []; Ws = []; pa = []; sh = []
    for p in ps:
        Vs.append(p["P"]); F += [tuple(t + off) for t in p["tris"]]; Z.append(p["zone"]); Bs.append(p["bones"]); Ws.append(p["w"])
        pa.append(p["param"]); sh.append(p["shade"]); off += len(p["P"])
    finish(name, np.vstack(Vs), F, np.concatenate(Z), np.vstack(Bs), np.vstack(Ws), np.concatenate(pa), np.concatenate(sh))

def const(z): return lambda V, Q, N, D, m: np.full(len(V), z, np.uint8)
def on_bones(*names):
    ids = [BI[n] for n in names]
    return lambda Q, N, D: np.isin(D, ids).astype(float)
HEADB = on_bones("head", "neck")
TRUNK = on_bones("pelvis", "abdomen", "chest", "neck")

def tube(points, radius, closed=False, sides=8):
    """Sweeps a circle along a polyline -> (verts, quads)."""
    pts = [np.asarray(p, float) for p in points]; n = len(pts)
    V = []; F = []
    for i, p in enumerate(pts):
        a = pts[(i - 1) % n] if (closed or i > 0) else p; c = pts[(i + 1) % n] if (closed or i < n - 1) else p
        t = c - a; t /= np.linalg.norm(t) + 1e-12
        up = np.array([0, 1, 0]) if abs(t[1]) < 0.9 else np.array([1, 0, 0])
        u = np.cross(t, up); u /= np.linalg.norm(u); w = np.cross(t, u)
        r = radius(i / max(1, n - 1)) if callable(radius) else radius
        for k in range(sides):
            ang = 2 * math.pi * k / sides
            V.append(p + (u * math.cos(ang) + w * math.sin(ang)) * r)
    rng = range(n) if closed else range(n - 1)
    for i in rng:
        j = (i + 1) % n
        for k in range(sides):
            F.append([i * sides + k, i * sides + (k + 1) % sides, j * sides + (k + 1) % sides, j * sides + k])
    if not closed:  # caps
        V.append(pts[0]); V.append(pts[-1]); c0, c1 = len(V) - 2, len(V) - 1
        for k in range(sides):
            F.append([c0, (k + 1) % sides, k]); F.append([c1, (n - 1) * sides + k, (n - 1) * sides + (k + 1) % sides])
    return np.array(V), F

def box(center, size, axes=None):
    hx, hy, hz = np.asarray(size) / 2
    A = np.eye(3) if axes is None else np.asarray(axes)
    c = np.asarray(center)
    V = [c + A[0] * sx * hx + A[1] * sy * hy + A[2] * sz * hz for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]
    F = [[0, 1, 3, 2], [4, 6, 7, 5], [0, 4, 5, 1], [2, 3, 7, 6], [0, 2, 6, 4], [1, 5, 7, 3]]
    return np.array(V), F

def disc(center, normal, r, depth, seg=16):
    n = np.asarray(normal, float); n /= np.linalg.norm(n)
    u = np.cross(n, [0, 1, 0] if abs(n[1]) < 0.9 else [1, 0, 0]); u /= np.linalg.norm(u); w = np.cross(n, u)
    c = np.asarray(center)
    V = [c + (u * math.cos(2 * math.pi * k / seg) + w * math.sin(2 * math.pi * k / seg)) * r + n * d for d in (-depth / 2, depth / 2) for k in range(seg)]
    V += [c - n * depth / 2, c + n * depth / 2]
    F = [[k, (k + 1) % seg, seg + (k + 1) % seg, seg + k] for k in range(seg)]
    F += [[2 * seg, (k + 1) % seg, k] for k in range(seg)] + [[2 * seg + 1, seg + k, seg + (k + 1) % seg] for k in range(seg)]
    return np.array(V), F

def sphere(center, radii, seg=16, rings=10):
    V = []; F = []
    for r in range(rings + 1):
        th = math.pi * r / rings
        for k in range(seg):
            ph = 2 * math.pi * k / seg
            V.append(np.asarray(center) + np.array([math.sin(th) * math.cos(ph), math.cos(th), math.sin(th) * math.sin(ph)]) * radii)
    for r in range(rings):
        for k in range(seg):
            F.append([r * seg + k, r * seg + (k + 1) % seg, (r + 1) * seg + (k + 1) % seg, (r + 1) * seg + k])
    return np.array(V), F

def cat(*meshes):
    V = []; F = []; off = 0
    for v, f in meshes:
        V.append(np.asarray(v)); F += [[i + off for i in face] for face in f]; off += len(v)
    return np.vstack(V), F

def proc(name, V, F, zone, weights="transfer"):
    if weights == "head": b, w = head_weights(len(V)); par = None
    else: b, w, par = transfer_weights(V)
    finish(name, V, F, np.full(len(V), zone, np.uint8) if np.isscalar(zone) else zone, b, w, par, recalc=True)


def nrm_at(Q):
    """Smooth skin normal near a point (average of the nearest vertex normals)."""
    out = []
    for q in Q:
        hits = KD.find_n(Vector(q), 4); n_ = np.zeros(3)
        for _, i, d in hits: n_ += NRM[i] / (d + 1e-4)
        out.append(n_ / (np.linalg.norm(n_) + 1e-12))
    return np.array(out)

def cast(origin, direction):
    hit = bvh.ray_cast(Vector(origin), Vector(direction))
    return None if hit[0] is None else np.array(hit[0])

def grid_part(name, G, OFF, Z, closed=False, weights="transfer", pole=None, param=None):
    """G: R x K skin points, OFF: R x K offsets along the skin normal, Z: R x K zones -> quad strip mesh."""
    R, K = G.shape[:2]
    Q = G.reshape(-1, 3); Nq = nrm_at(Q)
    V = Q + Nq * OFF.reshape(-1, 1)
    F = []
    for i in range(R - 1):
        for k in range(K if closed else K - 1):
            k2 = (k + 1) % K
            F.append([i * K + k, i * K + k2, (i + 1) * K + k2, (i + 1) * K + k])
    zone = Z.reshape(-1)
    if pole is not None:  # close the last row with a fan
        pv, poff = pole; pn = nrm_at([pv])[0]
        V = np.vstack([V, pv + pn * poff]); zone = np.append(zone, zone[-1]); c = len(V) - 1
        for k in range(K): F.append([(R - 1) * K + k, (R - 1) * K + (k + 1) % K, c])
        Q = np.vstack([Q, pv])
    if weights == "head": b, w = head_weights(len(V)); par = None
    else: b, w, par = transfer_weights(Q)
    sh = 0.9 + 0.1 * np.random.default_rng(len(name)).random(len(V)) if name.startswith("hair") else None
    if param is not None: par = np.full(len(V), param)
    RN = Nq if pole is None else np.vstack([Nq, nrm_at([pole[0]])])
    finish(name, V, F, zone.astype(np.uint8), b, w, par, sh, ref_normals=RN)

def ring(center, u, v, K, a0=0.0, a1=2 * math.pi, closed=True):
    """Skin points around an axis: rays from `center` outward in the (u, v) plane."""
    pts = []
    for k in range(K):
        a = a0 + (a1 - a0) * k / (K if closed else K - 1)
        d = u * math.cos(a) + v * math.sin(a)
        h = cast(center, d)
        pts.append(h if h is not None else center + d * 0.05)
    return np.array(pts)

HCEN = np.array([0, 1.70, 0.03])
def sph(theta, elev):
    return np.array([math.cos(elev) * math.sin(theta), math.sin(elev), math.cos(elev) * math.cos(theta)])
def scalp_grid(name, rim_y, off_fn, K=72, R=24, zone=9, rim_soft=0.012):
    """Hair/cap shell on the skull: rows from a clean rim (height rim_y(theta)) to the crown."""
    G = np.zeros((R, K, 3)); OFF = np.zeros((R, K))
    for k in range(K):
        th = 2 * math.pi * k / K
        target = rim_y(th)
        lo, hi = math.radians(-80), math.radians(70)
        for _ in range(22):   # bisection: elevation where the skin is at the rim height
            mid = (lo + hi) / 2; h = cast(HCEN, sph(th, mid))
            if h is None or h[1] < target: lo = mid
            else: hi = mid
        e0 = (lo + hi) / 2
        for i in range(R):
            t = (i / (R - 1)) ** 1.25
            e = e0 + (math.radians(84) - e0) * t
            h = cast(HCEN, sph(th, e)); G[i, k] = h if h is not None else HCEN + sph(th, e) * 0.1
    Q = G.reshape(-1, 3)
    dist = np.zeros((R, K))
    for i in range(1, R): dist[i] = dist[i - 1] + np.linalg.norm(G[i] - G[i - 1], axis=1)
    OFF = off_fn(Q).reshape(R, K) * sstep(0.0, rim_soft, dist) + 0.0006
    top = cast(HCEN, np.array([0, 1, 0]))
    grid_part(name, G, OFF, np.full((R, K), zone), closed=True, weights="head", pole=(top, float(off_fn(top[None])[0])))

def front_grid(name, R, K, xy, off_fn, zone_fn, edge_off=0.0008):
    """A panel on the front of the body: points shot onto the skin from the front; its border lies on the skin."""
    G = np.zeros((R, K, 3)); OFF = np.zeros((R, K)); Z = np.zeros((R, K), np.uint8)
    for i in range(R):
        for k in range(K):
            x, y = xy(i / (R - 1), k / (K - 1))
            h = cast(np.array([x, y, 0.5]), np.array([0, 0, -1.0]))
            G[i, k] = h
    Q = G.reshape(-1, 3)
    OFF = off_fn(Q).reshape(R, K); Z = zone_fn(Q).reshape(R, K)
    OFF[0, :] = OFF[-1, :] = edge_off; OFF[:, 0] = OFF[:, -1] = edge_off
    grid_part(name, G, OFF, Z)

# ================================================================== 4. wardrobe
HC = np.array([0, 1.70, 0.035])   # head centre for hairline azimuth
def hairline(Q, front=1.742):
    az = np.degrees(np.abs(np.arctan2(Q[:, 0] - HC[0], Q[:, 2] - HC[2])))
    xs = [0, 30, 50, 70, 85, 100, 125, 150, 180]
    ys = [front, front - 0.004, 1.718, 1.705, 1.672, 1.700, 1.690, 1.648, 1.628]
    return np.interp(az, xs, ys)

def ears(Q):
    return (np.abs(Q[:, 0]) > 0.068) & (Q[:, 1] < 1.714) & (Q[:, 1] > 1.63) & (Q[:, 2] > -0.035) & (Q[:, 2] < 0.05)

def scalp(front=1.742, ear_cover=False):
    def f(Q, N, D):
        m = sstep(-0.004, 0.006, Q[:, 1] - hairline(Q, front)) * HEADB(Q, N, D)
        if not ear_cover: m = np.where(ears(Q), 0, m)
        return m
    return f

TOP = lambda Q: sstep(1.70, 1.79, Q[:, 1])

# Locks: hair falls from the crown in clumps, so its surface ripples across the flow (around the head) and stays smooth
# along it. A few waves at random phases, slightly tilted, give irregular locks rather than a fluted helmet.
_lrng = np.random.default_rng(31)
_LOCK = [(f, _lrng.uniform(-3, 3), _lrng.uniform(0, 2 * math.pi), a) for f, a in ((23, 0.5), (37, 0.3), (59, 0.2))]
def locks(Q, centre=np.array([0, 1.70, 0.02])):
    rel = Q - centre; az = np.arctan2(rel[:, 0], rel[:, 2]); el = np.arctan2(rel[:, 1], np.hypot(rel[:, 0], rel[:, 2]))
    v = sum(a * np.sin(az * f + el * g + ph) for f, g, ph, a in _LOCK)
    return v * sstep(0.0, 0.7, np.cos(el) + 0.2)      # flattens out at the crown whorl
def ragged(rim, depth=0.0035, n=29, seed=5):
    """A hairline that breaks into small tufts instead of a cut edge."""
    ph = np.random.default_rng(seed).uniform(0, 6.28, 3)
    return lambda th: rim(th) - depth * (0.5 + 0.5 * math.sin(th * n + ph[0])) * (0.6 + 0.4 * math.sin(th * 7 + ph[1]))
FRONT = lambda Q: sstep(0.04, 0.11, Q[:, 2])
hair_zone = const(9)

# --- hair: short crop (gang)
HL = lambda front: (lambda th: float(hairline(np.array([[math.sin(th), 1.7, 0.035 + math.cos(th)]]), front)[0]))
scalp_grid("hair_crop", ragged(HL(1.742), 0.003), lambda Q: 0.0035 + 0.0075 * TOP(Q) + 0.0016 * locks(Q) * (0.4 + TOP(Q)), K=112, R=22)

# --- hair: side parting with a swept fringe (Arjun)
def side_off(Q):
    top = TOP(Q); fr = FRONT(Q) * sstep(1.72, 1.76, Q[:, 1])
    part = 0.004 * np.exp(-((Q[:, 0] - 0.030) / 0.005) ** 2) * sstep(0.0, 0.06, Q[:, 2]) * top
    sweep = 0.005 * sstep(0.03, -0.06, Q[:, 0]) * top
    return 0.005 + 0.014 * top + 0.007 * fr + sweep - part + 0.0022 * locks(Q) * (0.5 + top)
scalp_grid("hair_side", ragged(HL(1.744), 0.0025), side_off, K=112, R=26)

# --- hair: gelled spikes (Vicky)
rng = np.random.default_rng(7)
spikes = []
while len(spikes) < 34:
    d = rng.normal(size=3); d[1] = abs(d[1]) + 0.35; d /= np.linalg.norm(d)
    if d[1] < 0.45: continue
    spikes.append(d)
spikes = np.array(spikes)
def spiky_off(Q):
    rel = Q - np.array([0, 1.70, 0.02]); rel /= np.linalg.norm(rel, axis=1, keepdims=True)
    k = np.exp((rel @ spikes.T - 1) / 0.006).max(1)
    return 0.004 + 0.008 * TOP(Q) + 0.026 * k * sstep(1.72, 1.77, Q[:, 1]) + 0.0012 * locks(Q)
scalp_grid("hair_spiky", ragged(HL(1.746), 0.003), spiky_off, K=96, R=30)

# --- hair: long, to the collar (gang) and long grey with a bun (the Master)
def long_rim(front):
    base = HL(front)
    def f(th):
        a = abs(math.degrees(math.atan2(math.sin(th), math.cos(th))))
        y = base(th)
        if a > 70: y = min(y, float(np.interp(a, [70, 95, 130, 180], [y, 1.645, 1.585, 1.535])))
        return y
    return f
def long_off(Q):
    nape = sstep(1.64, 1.55, Q[:, 1]) * sstep(0.0, -0.04, Q[:, 2])
    base = 0.008 + 0.012 * TOP(Q) + 0.016 * sstep(0.055, 0.08, np.abs(Q[:, 0])) * sstep(0.06, 0.02, Q[:, 2]) + 0.022 * nape
    return base + 0.003 * locks(Q) * (0.5 + nape + TOP(Q))
def long_ends(rim, seed):   # long hair ends in uneven locks at the collar
    ph = np.random.default_rng(seed).uniform(0, 6.28, 2)
    def f(th):
        a = abs(math.degrees(math.atan2(math.sin(th), math.cos(th))))
        j = (0.5 + 0.5 * math.sin(th * 17 + ph[0])) * (0.7 + 0.3 * math.sin(th * 5 + ph[1]))
        return rim(th) + 0.012 * j * float(np.interp(a, [70, 110, 180], [0.15, 1, 1]))
    return f
scalp_grid("hair_long", ragged(long_ends(long_rim(1.744), 3), 0.0025), long_off, K=104, R=28)
scalp_grid("hair_master_s", ragged(long_ends(long_rim(1.756), 4), 0.0025), long_off, K=104, R=28)
bunV, bunF = sphere([0, 1.772, -0.092], np.array([0.034, 0.03, 0.032]))
proc("hair_bun", bunV, bunF, 9, "head")
merge("hair_master", ["hair_master_s", "hair_bun"])

# --- brows
def brow_mask(Q, N, D):
    ax = np.abs(Q[:, 0])
    t = np.clip((ax - 0.011) / 0.052, 0, 1)
    yarc = EYE_Y + 0.0175 + 0.0055 * np.sin(np.pi * np.clip(t * 1.15, 0, 1)) - 0.002 * t
    hh = 0.0048 - 0.0022 * t
    m = sstep(1.0, 0.55, np.abs(Q[:, 1] - yarc) / hh) * sstep(0.009, 0.013, ax) * sstep(0.066, 0.058, ax)
    return m * sstep(0.10, 0.125, Q[:, 2]) * HEADB(Q, N, D)
shell("brows", brow_mask, lambda Q, N, D, m: 0.0012 + 0.0012 * m, const(7), subdiv=2, smooth=1, sink=0.0012, weights="head")

# --- beard and moustache
def beard_off(Q, N, D, m):
    chin = sstep(1.60, 1.565, Q[:, 1]) * sstep(0.04, 0.10, Q[:, 2])
    return 0.006 + 0.016 * chin + 0.004 * sstep(1.62, 1.58, Q[:, 1])
shell("beard", lambda Q, N, D: beard_mask(Q) * HEADB(Q, N, D), beard_off, const(10), subdiv=0, smooth=2, weights="head")
def mous_mask(Q, N, D):
    ax = np.abs(Q[:, 0]); y = Q[:, 1]
    lo = 1.627 - 0.02 * sstep(0.018, 0.032, ax)
    m = sstep(lo - 0.003, lo + 0.002, y) * sstep(1.644, 1.638, y) * sstep(0.036, 0.029, ax) * sstep(0.118, 0.128, Q[:, 2])
    return m * HEADB(Q, N, D)
shell("mustache", mous_mask, lambda Q, N, D, m: 0.0035 + 0.0025 * m, const(10), subdiv=0, smooth=1, weights="head")

# --- shirt collar (stand + points), pocket, placket and buttons
yn0 = float(neckline(np.array([[0, 1.45, 0.12]]))[0])
pts_parts = []
for sgn in (1, -1):
    A_ = np.array([sgn * 0.011, yn0 + 0.003]); B_ = np.array([sgn * 0.086, yn0 + 0.006]); C_ = np.array([sgn * 0.036, yn0 - 0.07])
    def xy(u, v, A_=A_, B_=B_, C_=C_):
        top = A_ + (B_ - A_) * v; q = top + (C_ - top) * u; return q[0], q[1]
    front_grid(f"collar_pt{sgn}", 8, 8, xy, lambda Q: np.full(len(Q), 0.0062), lambda Q: np.full(len(Q), 21, np.uint8), edge_off=0.0025)
    pts_parts.append(f"collar_pt{sgn}")
merge("collar_pts", pts_parts)
# stand collar: rows climb from the neckline; the band is open at the throat
K = 60; gap = 0.16; rows = [(0.0, 0.0012), (0.0, 0.0045), (0.35, 0.006), (0.7, 0.008), (1.0, 0.0105), (1.0, 0.004)]
G = np.zeros((len(rows), K, 3)); OFF = np.zeros((len(rows), K))
for k in range(K):
    a = gap + (2 * math.pi - 2 * gap) * k / (K - 1)
    d = np.array([math.sin(a), 0, math.cos(a)])
    yb = float(neckline(np.array([[d[0], 0, d[2]]]))[0])
    for ri, (t, o) in enumerate(rows):
        y = yb + 0.032 * t
        G[ri, k] = cast(np.array([0, y, 0.008 + (y - 1.47) * 0.25]), d); OFF[ri, k] = o
grid_part("collar_band", G, OFF, np.full(G.shape[:2], 21))
merge("collar", ["collar_band", "collar_pts"])

front_grid("pocket", 8, 7, lambda u, v: (0.045 + 0.067 * v, 1.372 - 0.082 * u - 0.008 * u * abs(v - 0.5)), lambda Q: np.full(len(Q), 0.0026), lambda Q: np.full(len(Q), 21, np.uint8))

yn0 = float(neckline(np.array([[0, 1.45, 0.12]]))[0])
front_grid("placket", 24, 4, lambda u, v: (-0.013 + 0.026 * v, yn0 - 0.05 - (yn0 - 0.05 - 1.05) * u), lambda Q: np.full(len(Q), 0.0024), lambda Q: np.full(len(Q), 21, np.uint8))
yn0 = float(neckline(np.array([[0, 1.45, 0.12]]))[0])
btn = []
for y in np.arange(yn0 - 0.075, 1.07, -0.085):
    hit = bvh.ray_cast(Vector((0, y, 0.4)), Vector((0, 0, -1)))
    if hit[0] is None: continue
    c = np.array(hit[0]) + np.array(hit[1]) * 0.0042
    btn.append(disc(c, hit[1], 0.0055, 0.0024, 10))
bV, bF = cat(*btn)
proc("button_set", bV, bF, 22)
merge("buttons", ["placket", "button_set"])

# --- school tie
def tie_xy(u, v):
    y_top = yn0 - 0.034; y_bot = 1.10
    y = y_top - (y_top - y_bot) * u
    w = 0.010 + 0.030 * sstep(0.0, 0.85, u)
    x = (v - 0.5) * 2 * w
    if u > 0.9: y += 0.03 * (1 - abs(v - 0.5) * 2) * 0 - (u - 0.9) / 0.1 * 0.03 * (1 - abs(v - 0.5) * 2)
    return x, y
def tie_zone(Q):
    stripe = np.mod(Q[:, 1] - 0.7 * Q[:, 0], 0.042) < 0.011
    return np.where(stripe, 30, 11).astype(np.uint8)
front_grid("tie_blade", 40, 9, tie_xy, lambda Q: np.full(len(Q), 0.0068), tie_zone)
front_grid("tie_knot", 6, 6, lambda u, v: ((v - 0.5) * (0.036 - 0.012 * u), yn0 + 0.004 - 0.042 * u), lambda Q: np.full(len(Q), 0.0125), lambda Q: np.full(len(Q), 11, np.uint8), edge_off=0.006)
merge("tie", ["tie_blade", "tie_knot"])

# --- belt and buckle
rows = [(1.028, 0.0012), (1.028, 0.0058), (1.047, 0.0058), (1.066, 0.0058), (1.066, 0.0012)]
G = np.array([ring(np.array([0, y, -0.01]), np.array([0, 0, 1.0]), np.array([1.0, 0, 0]), 64) for y, _ in rows])
grid_part("belt_band", G, np.array([[o] * 64 for _, o in rows]), np.full(G.shape[:2], 17), closed=True)
hit = bvh.ray_cast(Vector((0, 1.045, 0.5)), Vector((0, 0, -1)))
bc = np.array(hit[0]) + np.array([0, 0, 0.009])
buV, buF = box(bc, (0.052, 0.036, 0.007)); proc("buckle", buV, buF, 15)
merge("belt", ["belt_band", "buckle"])

# --- vest: a sleeveless waistcoat lofted round the torso - open front, cut armholes, over the shoulders to the neck
def torso_grid(name, y_bot, y_top_fn, off, keep, zone, K=72, R=26, center=np.array([0, 1.22, -0.01])):
    G = np.zeros((R, K, 3)); TH = np.zeros((R, K)); 
    for k in range(K):
        th = 2 * math.pi * k / K
        def elev_for(target):
            lo, hi = math.radians(-70), math.radians(85)
            for _ in range(22):
                mid = (lo + hi) / 2; h = cast(center, sph(th, mid))
                if h is None or h[1] < target: lo = mid
                else: hi = mid
            return (lo + hi) / 2
        e0 = elev_for(y_bot); e1 = elev_for(y_top_fn(th))
        for i_ in range(R):
            e = e0 + (e1 - e0) * i_ / (R - 1)
            h = cast(center, sph(th, e)); G[i_, k] = h if h is not None else center + sph(th, e) * 0.15
        TH[:, k] = th
    Q = G.reshape(-1, 3); Nq = nrm_at(Q)
    OFF = np.full(R * K, off); Vv = Q + Nq * OFF[:, None]
    F = []
    for i_ in range(R - 1):
        for k in range(K):
            k2 = (k + 1) % K
            c = (G[i_, k] + G[i_ + 1, k2]) / 2
            if keep(math.atan2(c[0], c[2]), c[1]):
                F.append([i_ * K + k, i_ * K + k2, (i_ + 1) * K + k2, (i_ + 1) * K + k])
    used = sorted({v for f in F for v in f}); remap = {o: n for n, o in enumerate(used)}
    F = [[remap[v] for v in f] for f in F]; Vv = Vv[used]; Qu = Q[used]; Nu = Nq[used]
    # tuck the cut edges onto the shirt
    E2 = mesh_edges(F); cnt = {}
    for f in F:
        for a_, b_ in zip(f, f[1:] + f[:1]): cnt[(min(a_, b_), max(a_, b_))] = cnt.get((min(a_, b_), max(a_, b_)), 0) + 1
    border = {v for e_, c_ in cnt.items() if c_ == 1 for v in e_}
    for v in border: Vv[v] = Qu[v] + Nu[v] * 0.002
    b, w, par = transfer_weights(Qu)
    finish(name, Vv, F, np.full(len(Vv), zone, np.uint8), b, w, par, ref_normals=Nu)
def vest_keep(a, y):
    side = abs(math.sin(a))
    if side > 0.72 and y > 1.25: return False                           # armholes
    if math.cos(a) > 0 and abs(a) < 0.10 + 0.32 * max(0.0, (y - 1.18) / 0.3): return False   # open front, V to the neck
    return True
torso_grid("vest", 1.005, lambda th: float(neckline(np.array([[math.sin(th), 0, math.cos(th)]]))[0]) - 0.004, 0.0095, vest_keep, 11)

# --- shawl (the Master): a stole wrapped round the neck, both ends hanging down the chest
K = 64; rows = [(-0.026, 0.003), (-0.026, 0.011), (-0.01, 0.014), (0.006, 0.014), (0.02, 0.011), (0.024, 0.003)]
G = np.zeros((len(rows), K, 3)); OFF = np.zeros((len(rows), K))
for k in range(K):
    a = 2 * math.pi * k / K; d = np.array([math.sin(a), 0, math.cos(a)])
    yb = float(neckline(np.array([[d[0], 0, d[2]]]))[0])
    for ri, (dy, o) in enumerate(rows):
        y = yb + dy; G[ri, k] = cast(np.array([0, y, 0.008 + (y - 1.47) * 0.25]), d); OFF[ri, k] = o
grid_part("shawl_wrap", G, OFF, np.full(G.shape[:2], 11), closed=True)
ends = []
for sgn in (1, -1):
    def xy(u, v, sgn=sgn):
        x0 = 0.04 + 0.012 * u; x1 = 0.118 + 0.01 * u
        return sgn * (x0 + (x1 - x0) * v), yn0 - 0.01 - (yn0 - 0.01 - (1.02 if sgn > 0 else 1.08)) * u
    front_grid(f"shawl_end{sgn}", 26, 7, xy, lambda Q: np.full(len(Q), 0.019), lambda Q: np.where(Q[:, 1] < (1.045 if Q[:, 0].mean() > 0 else 1.105), 15, 11).astype(np.uint8), edge_off=0.006)
    ends.append(f"shawl_end{sgn}")
merge("shawl", ["shawl_wrap"] + ends)

# --- chain (Vicky)
pts = []
for k in range(48):
    ph = 2 * math.pi * k / 48
    y = 1.505 - 0.135 * ((1 + math.cos(ph)) / 2) ** 2.2
    p0 = np.array([0.08 * math.sin(ph), y, 0.03 + 0.075 * math.cos(ph)])
    pts.append(surface(p0, 0.0048)[0])
cV, cF = tube(pts, 0.0026, closed=True, sides=6)
pV, pF = box(surface([0, 1.345, 0.2], 0.009)[0], (0.024, 0.032, 0.007))
proc("chain", *cat((cV, cF), (pV, pF)), 15)

# --- glasses / sunglasses
def rim(s, w=0.051, h=0.036, r=0.012, z0=0.160, n=28):
    cx, cy = s * 0.0338, EYE_Y + 0.001
    out = []
    for k in range(n):
        a = 2 * math.pi * k / n
        x, y = math.cos(a), math.sin(a)
        # rounded rectangle via superellipse
        e = 4.0
        rx = math.copysign(abs(x) ** (2 / e), x) * w / 2; ry = math.copysign(abs(y) ** (2 / e), y) * h / 2
        ry *= 1 - 0.18 * (y < 0) * abs(x)   # slightly narrower at the bottom outer corner
        X = cx + rx; Y = cy + ry
        out.append(np.array([X, Y, z0 - 2.2 * (abs(X) - 0.03) ** 2 * (abs(X) > 0.03)]))
    return out
def specs(name, sun):
    parts = []
    rr = 0.0021 if sun else 0.0016
    for s in (1, -1):
        rp = rim(s)
        parts.append(tube(rp, rr, closed=True, sides=6))
        if sun:  # lens
            c = np.mean(rp, 0) + np.array([0, 0, 0.0005])
            V = [c] + rp; F = [[0, 1 + k, 1 + (k + 1) % len(rp)] for k in range(len(rp))]
            parts.append((np.array(V), F))
        hinge = np.array([s * 0.0605, EYE_Y + 0.008, 0.151])
        path = [hinge, np.array([s * 0.069, EYE_Y + 0.008, 0.12]), np.array([s * 0.075, EYE_Y + 0.006, 0.07]),
                np.array([s * 0.077, EYE_Y + 0.004, 0.02]), np.array([s * 0.075, EYE_Y - 0.012, -0.006])]
        fixed = []
        for p in path:
            q, n_ = surface(p, 0)
            fixed.append(p if (p - q) @ n_ > 0.004 else q + n_ * 0.004)
        parts.append(tube(fixed, rr * 1.1, sides=6))
    bridge = [np.array([0.0105, EYE_Y + 0.008, 0.162]), np.array([0, EYE_Y + 0.011, 0.166]), np.array([-0.0105, EYE_Y + 0.008, 0.162])]
    parts.append(tube(bridge, rr, sides=6))
    V, F = cat(*parts)
    z = np.full(len(V), 29 if not sun else 28, np.uint8)
    proc(name, V, F, z, "head")
specs("glasses", False)
specs("sunglasses", True)

# --- bandana and cap
K = 72; rows = [(-0.002, 0.004), (0.0, 0.0145), (0.012, 0.0155), (0.024, 0.0155), (0.036, 0.0145), (0.038, 0.004)]
G = np.zeros((len(rows), K, 3)); OFF = np.zeros((len(rows), K))
for k in range(K):
    th = 2 * math.pi * k / K; d = np.array([math.sin(th), 0, math.cos(th)])
    yb = HL(1.742)(th) if abs(math.degrees(math.atan2(d[0], d[2]))) < 95 else max(HL(1.742)(th), 1.70)
    for ri, (dy, o) in enumerate(rows):
        h = cast(np.array([0, yb + dy, 0.035]), d); G[ri, k] = h; OFF[ri, k] = o
grid_part("bandana_band", G, OFF, np.full(G.shape[:2], 11), closed=True, weights="head")
k1 = box([0.012, 1.722, -0.112], (0.018, 0.07, 0.006), axes=[[1, 0, 0], [0.3, -0.95, -0.1], [0, 0.1, -1]])
k2 = box([-0.012, 1.718, -0.110], (0.018, 0.06, 0.006), axes=[[1, 0, 0], [-0.35, -0.94, -0.1], [0, 0.1, -1]])
proc("bandana_knot", *cat(k1, k2), 11, "head")
merge("bandana", ["bandana_band", "bandana_knot"])

scalp_grid("cap_dome", lambda th: max(HL(1.742)(th) + 0.006, 1.742), lambda Q: np.full(len(Q), 0.0175), zone=11, rim_soft=0.004)
hit = bvh.ray_cast(Vector((0, 1.752, 0.5)), Vector((0, 0, -1)))
fz = hit[0][2] + 0.012
brim = []
for k in range(17):
    a = math.pi * k / 16
    brim.append((math.cos(a), math.sin(a)))
bv = [np.array([0, 1.749, fz - 0.02])]
for (cx, sz) in brim:
    bv.append(np.array([cx * 0.088, 1.749 - 0.012 * sz, fz - 0.02 + sz * 0.078]))
top = np.array(bv); bot = top - np.array([0, 0.005, 0])
V = np.vstack([top, bot]); n1 = len(top)
F = [[0, k + 1, k + 2] for k in range(16)] + [[n1, n1 + k + 2, n1 + k + 1] for k in range(16)]
F += [[k + 1, n1 + k + 1, n1 + k + 2, k + 2] for k in range(16)]
proc("cap_brim", V, F, 11, "head")
merge("cap", ["cap_dome", "cap_brim"])

# --- watch (left wrist) and kada (right wrist)
def wrist_ring(name, s, t0, t1, off, zone):
    a = O(f"forearm.{s}"); b = O(f"hand.{s}"); ax = (b - a) / np.linalg.norm(b - a)
    u = AX(f"hand.{s}", "x"); u = u - ax * (u @ ax); u /= np.linalg.norm(u); v = np.cross(ax, u)
    rows = [(t0, 0.001), (t0, off), (t1, off), (t1, 0.001)]
    G = np.array([ring(a + (b - a) * t, u, v, 32) for t, _ in rows])
    grid_part(name, G, np.array([[o] * 32 for _, o in rows]), np.full(G.shape[:2], zone), closed=True)
wrist_ring("watch_strap", "L", 0.89, 0.935, 0.0042, 17)
def limb_ring(name, ba, bb, t0, t1, off, zone, param=None, K=40):
    a = O(ba); b = O(bb); ax = (b - a) / np.linalg.norm(b - a)
    u = np.array([0, 0, 1.0]); u = u - ax * (u @ ax); u /= np.linalg.norm(u); v = np.cross(ax, u)
    rows = [(t0, 0.0008), (t0, off), (t1, off), (t1, 0.0008)]
    G = np.array([ring(a + (b - a) * t, u, v, K) for t, _ in rows])
    grid_part(name, G, np.array([[o] * K for _, o in rows]), np.full(G.shape[:2], zone), closed=True, param=param)
hems = []
for s_ in ("L", "R"):
    # short sleeve hem sits where the sleeve paint ends (arm param 0.3 = 0.169 m below the shoulder)
    L_up = np.linalg.norm(O(f"forearm.{s_}") - O(f"upperarm.{s_}")); L_arm = L_up + np.linalg.norm(O(f"hand.{s_}") - O(f"forearm.{s_}"))
    t = 0.3 * L_arm / L_up
    limb_ring(f"sleeve_hem{s_}", f"upperarm.{s_}", f"forearm.{s_}", t - 0.06, t + 0.005, 0.0032, 2, param=0.25)
    limb_ring(f"trouser_hem{s_}", f"shin.{s_}", f"foot.{s_}", 0.92, 0.955, 0.003, 3)
    limb_ring(f"cuff{s_}", f"forearm.{s_}", f"hand.{s_}", 0.93, 0.985, 0.0032, 2, param=0.9)
    hems += [f"sleeve_hem{s_}", f"trouser_hem{s_}"]
merge("cuffs", ["cuffL", "cuffR"])
K = 56; G = np.zeros((4, K, 3)); OFF = np.zeros((4, K))
for k in range(K):
    a_ = 2 * math.pi * k / K; d = np.array([math.sin(a_), 0, math.cos(a_)])
    yb = float(neckline(np.array([[d[0], 0, d[2]]]))[0])
    for ri, (dy, o) in enumerate([(-0.012, 0.0008), (-0.012, 0.0028), (0.0, 0.0028), (0.0, 0.0008)]):
        y = yb + dy; G[ri, k] = cast(np.array([0, y, 0.008 + (y - 1.47) * 0.25]), d); OFF[ri, k] = o
grid_part("neckband", G, OFF, np.full(G.shape[:2], 1), closed=True)
hems.append("neckband")
fa = O("forearm.L"); ha = O("hand.L"); wp = fa + (ha - fa) * 0.92
dorsal = AX("hand.L", "x")
q, n_ = surface(wp + dorsal * 0.08, 0)
q, n_ = surface(wp + dorsal * 0.03, 0)
wf = cat(disc(q + n_ * 0.007, n_, 0.0165, 0.0065, 18))
proc("watch_case", *wf, 16)
fV, fF = disc(q + n_ * 0.0104, n_, 0.0125, 0.0012, 18); proc("watch_face", fV, fF, 20)
merge("watch", ["watch_strap", "watch_case", "watch_face"])
wrist_ring("kada", "R", 0.905, 0.93, 0.0058, 16)

# --- kurta skirt (the Master): a lofted, flared panel from the hips to below the knee
def body_extent(y, band=0.012):
    sel = (np.abs(P[:, 1] - y) < band) & ~EYE & ~is_bone(DOM, "upperarm") & ~is_bone(DOM, "forearm") & ~is_bone(DOM, "hand")
    for f in ("index", "middle", "ring", "pinky", "thumb"): sel &= ~is_bone(DOM, f)
    q = P[sel]
    return q[:, 0].max(), -q[:, 0].min(), q[:, 2].max(), -q[:, 2].min()
ys = np.linspace(1.085, 0.50, 18); seg = 40
top_ext = None; V = []; F = []; Wb = []; Ww = []; Z = []
for ri, y in enumerate(ys):
    if y > 0.90: e = np.array(body_extent(y)) + np.array([0.010, 0.010, 0.012, 0.012]); top_ext = e
    else:
        fl = (0.90 - y) / 0.40
        e = top_ext + np.array([0.075, 0.075, 0.055, 0.045]) * fl
    for k in range(seg):
        a = 2 * math.pi * k / seg; c, s_ = math.cos(a), math.sin(a)
        rx = e[0] if c > 0 else e[1]; rz = e[2] if s_ > 0 else e[3]
        ex = 2 / 2.6
        x = math.copysign(abs(c) ** ex, c) * rx; z = math.copysign(abs(s_) ** ex, s_) * rz + 0.005
        V.append([x, y, z])
        sL = float(sstep(-0.04, 0.09, x)); sR = float(sstep(0.04, -0.09, x)); kk = float(sstep(0.99, 0.72, y)) * 0.8
        wl, wr = kk * sL, kk * sR
        Wb.append([BI["pelvis"], BI["thigh.L"], BI["thigh.R"], 0]); Ww.append([1 - wl - wr, wl, wr, 0])
        Z.append(15 if y < 0.535 else 1)
for ri in range(len(ys) - 1):
    for k in range(seg):
        F.append([ri * seg + k, (ri + 1) * seg + k, (ri + 1) * seg + (k + 1) % seg, ri * seg + (k + 1) % seg])
V = np.array(V); V[:seg] = [surface(v, -0.004)[0] for v in V[:seg]]   # tuck the waist edge into the body
finish("kurta", V, F, np.array(Z, np.uint8), np.array(Wb), np.array(Ww))

# --- footwear
FOOT = {}
for s in ("L", "R"):
    A = O(f"foot.{s}")
    sel = (DOM == BI[f"foot.{s}"])
    fwd = (MB[f"toes_{s}"][1] - MB[f"foot_{s}"][0]) * np.array([1, 0, 1]); fwd /= np.linalg.norm(fwd)
    u = (P[sel] - A) @ fwd
    lat_in = np.cross(fwd, [0, 1, 0]); lat_in /= np.linalg.norm(lat_in)
    if lat_in[0] * (1 if s == "L" else -1) > 0: lat_in = -lat_in
    FOOT[s] = dict(A=A, fwd=fwd, u0=u.min(), u1=u.max(), lat=lat_in)
def foot_uv(Q):
    u = np.zeros(len(Q)); lat = np.zeros(len(Q))
    for s in ("L", "R"):
        f = FOOT[s]; sel = (Q[:, 0] > 0) == (s == "L")
        u[sel] = ((Q[sel] - f["A"]) @ f["fwd"] - f["u0"]) / (f["u1"] - f["u0"])
        c = f["A"] + f["fwd"] * (f["u0"] + 0.5 * (f["u1"] - f["u0"]))
        lat[sel] = (Q[sel] - c) @ f["lat"]
    return u, lat
def make_shoe(name, sole_t, collar, open0, open1, margin, toe_ext, zone_fn, pointy=False, R=38, KU=20, spring=0.0):
    """A shoe lofted around the measured foot. Each cross-section is a sole (flat bottom, slight welt) under a
    rounded upper that encloses the foot (+margin); the throat is left open for the ankle; heel and toe round off."""
    allV = []; allF = []; allZ = []
    for s_ in ("L", "R"):
        f = FOOT[s_]; A = f["A"]; fwd = f["fwd"]; lat = f["lat"]
        cmax = max(collar(f_) for f_ in np.linspace(0, 1, 11)) if callable(collar) else collar
        sel = np.isin(DOM, [BI[f"foot.{s_}"], BI[f"shin.{s_}"]]) & (P[:, 1] < cmax + 0.012) & ((P[:, 0] > 0) == (s_ == "L"))
        F_ = P[sel] - A
        u = F_ @ fwd; l = F_ @ lat; y = P[sel][:, 1]
        u0, u1 = u.min(), u.max()
        bins = np.linspace(u0, u1, 26)
        def env(vals, default):
            out = []
            for b in range(len(bins)):
                m = np.abs(u - bins[b]) < (u1 - u0) / 24
                out.append(vals[m].max() if m.any() else default)
            out = np.array(out)
            for _ in range(4): out = np.maximum(out, np.convolve(np.pad(out, 1, mode="edge"), [1 / 3] * 3, mode="valid"))
            return out
        med = env(l, 0.03); latm = env(-l, 0.03); top = env(y, 0.05)
        us = np.linspace(u0 - 0.008, u1 + toe_ext, R)
        rows = []
        for uu in us:
            fr = (uu - u0) / (u1 - u0)
            wm = np.interp(uu, bins, med) + margin; wl = np.interp(uu, bins, latm) + margin
            h = np.interp(uu, bins, top) + margin * 1.25
            st = sole_t(fr) if callable(sole_t) else sole_t
            if fr <= open1: h = collar(fr) if callable(collar) else collar
            kh = math.sqrt(max(0.0, 1 - max(0.0, (u0 + 0.028 - uu) / 0.036) ** 2))
            if pointy:
                tl = u1 - 0.004
                kt = max(0.0, 1 - max(0.0, (uu - tl) / (u1 + toe_ext - tl))) ** 1.3
            else:   # rounded (almond) toe: a long cubic roll-off so the toes stay covered
                tl = u1 - 0.028
                tt = max(0.0, (uu - tl) / (u1 + toe_ext - tl))
                kt = max(0.0, 1 - tt ** 3) ** (1 / 3)
            k = max(0.05, min(kh, kt))
            wmk, wlk = wm * k, wl * k
            ht = st + (h - st) * (0.3 + 0.7 * k)
            lift = 0.028 * ((uu - u1) / toe_ext) ** 2 if (pointy and uu > u1) else 0.0
            if spring and fr > 0.78: lift += spring * ((fr - 0.78) / (1.0 + toe_ext / (u1 - u0) - 0.78)) ** 2
            flare = 0.0028 * k
            loop = []; kinds = []
            for kk in range(KU + 1):          # upper: lateral side -> over the instep -> medial side
                a = math.pi * kk / KU
                lx = -math.cos(a); ly = math.sin(a)
                e = 2 / 2.5
                lxe = math.copysign(abs(lx) ** e, lx); lye = abs(ly) ** e
                loop.append((lxe * (wmk if lxe > 0 else wlk), st + lye * (ht - st))); kinds.append(("up", lye))
            loop.append((wmk + flare, st)); kinds.append(("sole", 0))           # medial welt
            loop.append((wmk + flare * 0.6, -0.003)); kinds.append(("sole", 0))
            for b in range(1, 6):
                loop.append((wmk - (wmk + wlk) * b / 6, -0.003)); kinds.append(("sole", 0))
            loop.append((-wlk - flare * 0.6, -0.003)); kinds.append(("sole", 0))
            loop.append((-wlk - flare, st)); kinds.append(("sole", 0))
            pts = []
            for (ll, yy) in loop:
                pnt = A + fwd * uu + lat * ll; pnt[1] = yy + lift; pts.append(pnt)
            rows.append((pts, kinds, fr))
        K = len(rows[0][0]); base = sum(len(v) for v in allV)
        V = np.array([p for r_ in rows for p in r_[0]])
        Z = []
        for pts, kinds, fr in rows:
            for (kind, lye), pnt in zip(kinds, pts):
                Z.append(zone_fn("sole" if kind == "sole" else "up", fr, lye, pnt))
        F = []
        for i_ in range(R - 1):
            fr = rows[i_][2]; kinds = rows[i_][1]
            for kk in range(K):
                k2 = (kk + 1) % K
                if open0 <= fr <= open1 and kinds[kk][0] == "up" and kinds[k2][0] == "up" and min(kinds[kk][1], kinds[k2][1]) > 0.62:
                    continue   # the throat
                F.append([base + i_ * K + kk, base + i_ * K + k2, base + (i_ + 1) * K + k2, base + (i_ + 1) * K + kk])
        V = np.vstack([V, np.mean(rows[0][0], 0), np.mean(rows[-1][0], 0)])
        c0, c1 = base + R * K, base + R * K + 1
        for kk in range(K):
            F.append([c0, base + (kk + 1) % K, base + kk]); F.append([c1, base + (R - 1) * K + kk, base + (R - 1) * K + (kk + 1) % K])
        Z += [Z[0], Z[-1]]
        allV.append(V); allF += F; allZ.append(np.array(Z, np.uint8))
    V = np.vstack(allV)
    b, w, par = transfer_weights(V)
    finish(name, V, allF, np.concatenate(allZ), b, w, recalc=True)

def shoe_z(kind, fr, lye, p):
    if kind == "sole": return 12
    if fr > 0.80: return 25
    if 0.42 < fr < 0.68 and lye > 0.93: return 20
    if fr < 0.05 and lye > 0.8: return 26
    return 13
# school shoe (lace-up derby): stacked heel under a thinner forefoot sole, quarters below the ankle bones,
# laced throat over the instep, rounded toe with a little toe spring
make_shoe("shoes", lambda fr: 0.013 + 0.013 * sstep(0.30, 0.18, fr), lambda fr: 0.072 + 0.022 * sstep(0.32, 0.04, fr),
          0.08, 0.44, 0.0065, 0.024, shoe_z, spring=0.007)
def sneaker_z(kind, fr, lye, p):
    if kind == "sole": return 24
    if lye < 0.10: return 24                                              # foxing band above the midsole
    if 0.22 < lye < 0.42 and 0.30 < fr < 0.78: return 14                  # side stripe
    if 0.40 < fr < 0.70 and lye > 0.94: return 24 if math.sin(fr * 120) > -0.2 else 13
    if fr < 0.07 and lye > 0.55: return 14                                # heel tab
    return 13
# trainer: ~30 mm heel / ~22 mm forefoot foam stack, padded collar, toe spring
make_shoe("sneakers", lambda fr: 0.022 + 0.008 * sstep(0.45, 0.15, fr), lambda fr: 0.100 + 0.018 * sstep(0.30, 0.04, fr),
          0.06, 0.42, 0.009, 0.02, sneaker_z, spring=0.011)
def jutti_z(kind, fr, lye, p):
    if kind == "sole": return 12
    if 0.41 < fr < 0.46 and lye > 0.5: return 15                        # embroidered vamp edge
    if fr < 0.40 and lye > 0.92: return 15                                # stitched topline
    if 0.52 < fr < 0.92 and lye > 0.6:                                    # a small buti motif repeated on the vamp
        a = (fr * 22) % 1.0; b = (lye * 9) % 1.0
        if (a - 0.5) ** 2 + (b - 0.5) ** 2 < 0.05: return 15
    return 13
# Punjabi jutti: flat leather sole, closed embroidered upper, back rising toward the Achilles, pointed upturned tip
make_shoe("juttis", 0.009, lambda fr: 0.046 + 0.040 * sstep(0.22, 0.02, fr), 0.06, 0.42, 0.0055, 0.045, jutti_z, pointy=True)

# chappals: rubber sole + thong straps over the bare foot
slabs = []
for s in ("L", "R"):
    sel = (DOM == BI[f"foot.{s}"]) & (P[:, 1] < 0.016)
    pts2 = P[sel][:, [0, 2]]
    # convex hull (monotone chain)
    pts2 = pts2[np.lexsort((pts2[:, 1], pts2[:, 0]))]
    def cross(o, a, b): return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lower, upper = [], []
    for p in pts2:
        while len(lower) >= 2 and cross(lower[-2], lower[-1], p) <= 0: lower.pop()
        lower.append(p)
    for p in pts2[::-1]:
        while len(upper) >= 2 and cross(upper[-2], upper[-1], p) <= 0: upper.pop()
        upper.append(p)
    hull = np.array(lower[:-1] + upper[:-1]); c = hull.mean(0)
    hull = c + (hull - c) * (1 + 0.007 / np.linalg.norm(hull - c, axis=1, keepdims=True))
    n = len(hull)
    top = [[h[0], 0.003, h[1]] for h in hull]; bot = [[h[0], -0.009, h[1]] for h in hull]
    Vs = np.array(top + bot + [[c[0], 0.003, c[1]], [c[0], -0.009, c[1]]])
    Fs = [[k, (k + 1) % n, n + (k + 1) % n, n + k] for k in range(n)]
    Fs += [[2 * n, (k + 1) % n, k] for k in range(n)] + [[2 * n + 1, n + k, n + (k + 1) % n] for k in range(n)]
    slabs.append((Vs, Fs))
sV, sF = cat(*slabs)
proc("chappal_soles", sV, sF, 12)
straps = []
for s_ in ("L", "R"):
    f = FOOT[s_]; L_ = f["u1"] - f["u0"]
    G0 = f["A"] + f["fwd"] * (f["u0"] + 0.85 * L_) + f["lat"] * 0.017; G0[1] = 0.01
    for side in (1, -1):
        E_ = f["A"] + f["fwd"] * (f["u0"] + 0.55 * L_) + f["lat"] * side * 0.055; E_[1] = 0.005
        line = []
        for t in np.linspace(0, 1, 12):
            q = G0 + (E_ - G0) * t; q[1] += 0.07 * math.sin(math.pi * t) * 0.6
            sp, n_ = surface(q, 0.0035); line.append(sp)
        line[-1] = E_ + np.array([0, 0.004, 0])
        straps.append(tube(line, 0.0034, sides=6))
    straps.append(tube([G0 + np.array([0, -0.004, 0]), surface(G0 + np.array([0, 0.03, 0]), 0.003)[0]], 0.0028, sides=6))
proc("chappal_straps", *cat(*straps), 14)
merge("chappals", ["chappal_soles", "chappal_straps"])

# ================================================================== 5. body + eyes parts
bmb = bmesh.new(); bmb.from_mesh(me); bmb.verts.ensure_lookup_table()
idx, val = top4(Wg)
def body_part(name, keep_eye):
    sel = EYE if keep_eye else ~EYE
    remap = -np.ones(nv, np.int64); remap[sel] = np.arange(sel.sum())
    F = []
    for f in me.polygons:
        vs = list(f.vertices)
        if all(sel[vs]): F.append([int(remap[v]) for v in vs])
    finish(name, P[sel], F, ZONE[sel], idx[sel], val[sel], PARAM[sel], SHADE[sel])
body_part("body", False)
merge("body", ["body"] + hems)
body_part("eyes_full", True)
ep = PARTS.pop("eyes_full")
eyesV = []; eyesF = []; ez = []
for c in EYES:
    r_ = np.percentile(np.linalg.norm(P[EYE & ((P[:, 0] > 0) == (c[0] > 0))] - c, axis=1), 60)
    sv, sf = sphere(c, np.array([r_, r_, r_]), seg=20, rings=12)
    # rotate the sphere's pole to face forward (+Z) so the iris rings are clean
    sv = c + (sv - c) @ np.array([[1, 0, 0], [0, 0, 1], [0, -1, 0]])
    d = (sv - c) / r_
    ang = np.arccos(np.clip(d[:, 2], -1, 1))
    ez.append(np.where(ang < 0.17, 20, np.where(ang < 0.47, 19, 18)))
    eyesV.append(sv); eyesF.append(sf)
V_, F_ = cat(*zip(eyesV, eyesF)) if False else cat((eyesV[0], eyesF[0]), (eyesV[1], eyesF[1]))
b_, w_ = head_weights(len(V_))
finish("eyes", V_, F_, np.concatenate(ez).astype(np.uint8), b_, w_, recalc=True)

# ================================================================== 6. engine kit (.lbm, LBM2)
ORDER = ["body", "eyes", "brows"] + sorted(n for n in PARTS if n not in ("body", "eyes", "brows"))
with open(OUT_LBM, "wb") as f:
    f.write(b"LBM2"); f.write(struct.pack("<ii", NB, len(ORDER)))
    for name in ORDER:
        p = PARTS[name]; n = len(p["P"]); T = p["tris"]
        nb_ = name.encode(); f.write(struct.pack("<B", len(nb_))); f.write(nb_)
        f.write(struct.pack("<ii", n, len(T)))
        buf = bytearray()
        for i in range(n):
            buf += struct.pack("<6f", *p["P"][i], *p["N"][i])
            buf += struct.pack("<BBf", int(p["zone"][i]), int(np.clip(p["shade"][i], 0, 1) * 255), float(p["param"][i]))
            buf += struct.pack("<4B", *[int(b) for b in p["bones"][i]])
            buf += struct.pack("<4f", *[float(w) for w in p["w"][i]])
        f.write(buf)
        f.write(np.asarray(T, "<i4").tobytes())
print("LBM2 written", OUT_LBM, {n: len(PARTS[n]["P"]) for n in ORDER})

# ================================================================== 7. Blender deliverable: Rigify rig + every part bound
for o in list(bpy.data.objects): bpy.data.objects.remove(o)
G2B = Matrix(((1, 0, 0, 0), (0, 0, -1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))
def gb(v): return (G2B @ Vector(v).to_4d()).to_3d()
ok_rigify = False
try:
    bpy.ops.preferences.addon_enable(module="rigify")
    bpy.ops.object.armature_human_metarig_add()
    meta_rig = bpy.context.active_object; meta_rig.name = "metarig"
    bpy.ops.object.mode_set(mode='EDIT')
    eb = meta_rig.data.edit_bones
    for b in list(eb):
        if b.name == "face" or (b.parent and any(p.name == "face" for p in b.parent_recursive)) or b.name.startswith(("breast", "pelvis")):
            eb.remove(b)
    def setb(name, head, tail):
        if name in eb: eb[name].head = gb(head); eb[name].tail = gb(tail)
    T0 = O("abdomen"); NK = O("neck"); HJ = MB["head"][0]
    setb("spine", np.array([0, H - 0.06, -0.02]), T0)
    setb("spine.001", T0, T0 + np.array([0, 0.1156, 0.01]))
    setb("spine.002", T0 + np.array([0, 0.1156, 0.01]), T0 + np.array([0, 0.27, 0.0]))
    setb("spine.003", T0 + np.array([0, 0.27, 0.0]), NK)
    setb("spine.004", NK, (NK + HJ) / 2)
    setb("spine.005", (NK + HJ) / 2, HJ)
    setb("spine.006", HJ, HJ + np.array([0, 0.165, 0.017]))
    for s in ("L", "R"):
        S = O(f"upperarm.{s}")
        setb(f"shoulder.{s}", MB[f"clavicle_{s}"][0], S + np.array([0, 0.02, 0]))
        elbow = O(f"forearm.{s}") + np.array([0, 0, -0.025])
        setb(f"upper_arm.{s}", S, elbow); setb(f"forearm.{s}", elbow, O(f"hand.{s}"))
        setb(f"hand.{s}", O(f"hand.{s}"), O(f"middle1.{s}"))
        for fi, (gf, rf) in enumerate((("index", "f_index"), ("middle", "f_middle"), ("ring", "f_ring"), ("pinky", "f_pinky"))):
            for j in range(3):
                a = O(f"{gf}{j + 1}.{s}"); b = O(f"{gf}{j + 2}.{s}") if j < 2 else tail_of(f"{gf}3.{s}", FSEG[fi][2])
                setb(f"{rf}.0{j + 1}.{s}", a, b)
            setb(f"palm.0{fi + 1}.{s}", O(f"hand.{s}") + (O(f"{gf}1.{s}") - O(f"hand.{s}")) * 0.15, O(f"{gf}1.{s}"))
        for j in range(3):
            a = O(f"thumb{j + 1}.{s}"); b = O(f"thumb{j + 2}.{s}") if j < 2 else tail_of(f"thumb3.{s}", TSEG[2])
            setb(f"thumb.0{j + 1}.{s}", a, b)
        Hj = O(f"thigh.{s}"); K = O(f"shin.{s}") + np.array([0, 0, 0.025]); A = O(f"foot.{s}")
        toe0 = MB[f"toes_{s}"][0] + (O(f"foot.{s}") - MB[f"foot_{s}"][0]); toe1 = MB[f"toes_{s}"][1] + (O(f"foot.{s}") - MB[f"foot_{s}"][0])
        setb(f"thigh.{s}", Hj, K); setb(f"shin.{s}", K, A); setb(f"foot.{s}", A, toe0); setb(f"toe.{s}", toe0, toe1)
        sx = 1 if s == "L" else -1
        setb(f"heel.02.{s}", A + np.array([sx * 0.04, -0.1, -0.05]), A + np.array([-sx * 0.04, -0.1, -0.05]))
    bpy.ops.object.mode_set(mode='OBJECT')
    bpy.ops.object.select_all(action='DESELECT')
    meta_rig.select_set(True); bpy.context.view_layer.objects.active = meta_rig
    bpy.ops.pose.rigify_generate()
    rig = bpy.data.objects.get("rig") or next(o for o in bpy.data.objects if o.type == 'ARMATURE' and o != meta_rig)
    ok_rigify = True
    print("RIGIFY generated", rig.name, len(rig.data.bones), "bones")
except Exception as ex:
    print("RIGIFY failed:", ex); rig = None

GAME2DEF = {"pelvis": "DEF-spine", "abdomen": "DEF-spine.001", "chest": "DEF-spine.003", "neck": "DEF-spine.004", "head": "DEF-spine.006"}
for s in ("L", "R"):
    GAME2DEF.update({f"upperarm.{s}": f"DEF-upper_arm.{s}", f"forearm.{s}": f"DEF-forearm.{s}", f"hand.{s}": f"DEF-hand.{s}",
                     f"thigh.{s}": f"DEF-thigh.{s}", f"shin.{s}": f"DEF-shin.{s}", f"foot.{s}": f"DEF-foot.{s}"})
    for j in (1, 2, 3): GAME2DEF[f"thumb{j}.{s}"] = f"DEF-thumb.0{j}.{s}"
    for gf, rf in (("index", "f_index"), ("middle", "f_middle"), ("ring", "f_ring"), ("pinky", "f_pinky")):
        for j in range(3): GAME2DEF[f"{gf}{j + 1}.{s}"] = f"DEF-{rf}.0{j + 1}.{s}"
defnames = {b.name for b in rig.data.bones} if rig else set()
PREVIEW = {0: (0.67, 0.45, 0.31), 1: (0.95, 0.95, 0.96), 2: (0.95, 0.95, 0.96), 3: (0.15, 0.2, 0.36), 4: (0.67, 0.45, 0.31), 5: (0.15, 0.2, 0.36),
           6: (0.55, 0.32, 0.29), 7: (0.1, 0.08, 0.07), 8: (0.6, 0.42, 0.3), 9: (0.07, 0.06, 0.05), 10: (0.1, 0.09, 0.08), 11: (0.5, 0.08, 0.12),
           12: (0.1, 0.09, 0.08), 13: (0.1, 0.09, 0.09), 14: (0.15, 0.35, 0.65), 15: (0.9, 0.73, 0.27), 16: (0.77, 0.78, 0.8), 17: (0.12, 0.09, 0.08),
           18: (0.93, 0.91, 0.88), 19: (0.16, 0.1, 0.07), 20: (0.05, 0.05, 0.05), 21: (0.9, 0.9, 0.91), 22: (0.85, 0.85, 0.8), 24: (0.93, 0.91, 0.89),
           25: (0.14, 0.12, 0.12), 26: (0.07, 0.06, 0.06), 27: (0.8, 0.66, 0.6), 28: (0.06, 0.06, 0.08), 29: (0.1, 0.1, 0.1), 30: (0.35, 0.05, 0.08)}
coll = bpy.data.collections.new("LastBell kit"); bpy.context.scene.collection.children.link(coll)
for name in ORDER:
    p = PARTS[name]; mesh = p["mesh"]
    mesh.transform(G2B); mesh.update()
    ob = bpy.data.objects.new(name, mesh); coll.objects.link(ob)
    col = mesh.color_attributes.new("zones", 'BYTE_COLOR', 'POINT')
    for i in range(len(mesh.vertices)):
        c = PREVIEW.get(int(p["zone"][i]), (1, 0, 1)); sh = float(p["shade"][i])
        col.data[i].color = (c[0] * sh, c[1] * sh, c[2] * sh, 1.0)
    if name not in ("body", "eyes", "brows", "hair_side", "collar", "tie", "pocket", "belt", "shoes", "watch"):
        ob.hide_set(True); ob.hide_render = True   # the .blend opens dressed as Arjun; other pieces are hidden
    if rig is not None:
        groups = {}
        for i in range(len(mesh.vertices)):
            for b_, w_ in zip(p["bones"][i], p["w"][i]):
                if w_ <= 0: continue
                bn = NAMES[int(b_)]
                if bn not in groups:
                    nm = GAME2DEF.get(bn, bn); groups[bn] = ob.vertex_groups.new(name=nm if nm in defnames else bn)
                groups[bn].add([i], float(w_), 'REPLACE')
        ob.parent = rig
        mod = ob.modifiers.new("Armature", 'ARMATURE'); mod.object = rig
if rig is not None:
    bpy.data.objects["metarig"].hide_set(True); bpy.data.objects["metarig"].hide_render = True
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(os.path.join(OUT_DIR, "lastbell_character.blend")))
try:
    bpy.ops.object.select_all(action='DESELECT')
    for o in coll.objects: o.hide_set(False); o.select_set(True)
    if rig: rig.select_set(True)
    bpy.ops.export_scene.gltf(filepath=os.path.abspath(os.path.join(OUT_DIR, "lastbell_character.glb")), export_format='GLB', use_selection=True, export_def_bones=True, export_attributes=True)
except Exception as ex:
    print("GLB export failed:", ex)
print("DONE rigify=", ok_rigify)
