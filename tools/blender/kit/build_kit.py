"""
CHARACTER KIT - rigged, morphable human characters for any game or animation (Blender 4.x, headless)

    blender -b --disable-autoexec --python tools/blender/kit/build_kit.py -- \
        tools/blender/makehuman tools/blender/kit/presets.json out/CharacterKit [name ...]

For every character in the presets file (or only the names given) this writes out/CharacterKit/<name>/:

    <name>.glb            skinned mesh + humanoid skeleton + every blendshape (glTF 2.0: Unity/glTFast, Unreal,
                          Godot, three.js/Babylon, Blender)
    <name>.fbx            the same for Unity / Unreal / Maya / Mixamo-style pipelines (texture embedded)
    <name>.blend          the same, ready to animate in Blender (smaller kit: see --no-blend)
    <name>_albedo.png     skin + eyes texture (clothes, hair, shoes, teeth are plain recolourable materials)
    <name>_joints.json    rest joint positions and how each blendshape moves them (for re-fitting the skeleton)

What a character is made of (all CC0 data from MakeHuman, see makehuman/LICENSE_makehuman.txt):
  * the MakeHuman hm08 body, morphed to the preset's sex, age, weight, muscle and measured height with MakeHuman's own
    macro targets, combined the way MakeHuman combines them;
  * clothes cut from MakeHuman's fitted helper suit / skirt, eyes, teeth and tongue from its helpers, hair grown from
    the scalp, shoes lofted round the feet; skin hidden under clothes removed (it can never poke through);
  * a standard humanoid skeleton with Mixamo bone names (mixamorig:Hips ... LeftHandIndex3, plus Jaw and the eyes),
    bound in a T-pose with MakeHuman's own skin weights - Unity Humanoid, Unreal IK Retargeter, Godot's humanoid
    profile and Blender retargeting tools map it by name;
  * blendshapes:
      FACE_*  face features - head shape and size, forehead, brows, eyes, nose, mouth, lips, chin, cheeks, ears, neck
      BODY_*  body features - torso, chest, waist, stomach, hips, buttocks, arms, hands, legs, feet, body types,
              circumferences, weight and muscle
      EXPR_*  facial expression units (MakeHuman's 59 face pose units: brows, lids, eye gaze, cheeks, nose, lips,
              jaw, tongue) plus a few ready-made expressions and visemes built from them
    All are deltas on the same mesh, so they mix freely; body and clothes move together.
"""
import bpy, json, math, os, sys
import numpy as np
from mathutils import Vector, Matrix

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
DATA, PRESETS, OUT = argv[0], argv[1], argv[2]
ONLY = [a for a in argv[3:] if not a.startswith("--")]
NO_BLEND = "--no-blend" in argv
os.makedirs(OUT, exist_ok=True)
CFG = json.load(open(PRESETS))["characters"]
if ONLY: CFG = [c for c in CFG if c["name"] in ONLY] + [c for c in CFG if c["name"] not in ONLY and any(c["name"] == d.get("sex_partner") for d in CFG if d["name"] in ONLY)]

def years_to_age(y):   # MakeHuman: 1..25 years over 0..0.5, 25..90 over 0.5..1
    return (y - 1) / 48.0 if y < 25 else 0.5 + (y - 25) / 130.0

# ------------------------------------------------------------------ base mesh
V0 = []; FACES = []; cur = None
for line in open(os.path.join(DATA, "base", "hm08", "base.obj")):
    if line.startswith("v "): V0.append([float(x) for x in line.split()[1:4]])
    elif line.startswith("g "): cur = line.split()[1]
    elif line.startswith("f "): FACES.append((cur, [int(t.split("/")[0]) - 1 for t in line.split()[1:]]))
V0 = np.array(V0); NV = len(V0)
def group_faces(*names): return [f for g, f in FACES if g in names]

# ------------------------------------------------------------------ targets
_tcache = {}
def load_target(path):
    if path not in _tcache:
        idx, d = [], []
        for line in open(os.path.join(DATA, "target", "hm08", path + ".target")):
            if not line.strip() or line.startswith("#"): continue
            p = line.split(); idx.append(int(p[0])); d.append([float(p[1]), float(p[2]), float(p[3])])
        _tcache[path] = (np.array(idx, int), np.array(d))
    return _tcache[path]
def dense(path):
    idx, d = load_target(path); D = np.zeros_like(V0); D[idx] = d; return D

MACRO = json.load(open(os.path.join(DATA, "target", "hm08", "macro.json")))
COMP = MACRO["components"]
LINK = {(md["folder"], t["name"]): t["t"] for md in MACRO["macrodef"] for t in md["targets"]}
def comp_weights(comp, value):
    c = COMP[comp]
    if "steps" not in c: return [(v, w) for v, w in zip(c["values"], value) if w > 0.001]
    st = c["steps"]; vals = c["values"]
    for i in range(len(st) - 1):
        if value <= st[i + 1] + 1e-9:
            k = (value - st[i]) / (st[i + 1] - st[i]); out = []
            if k < 0.999: out.append((vals[i], 1 - k))
            if k > 0.001: out.append((vals[i + 1], k))
            return out
    return [(vals[-1], 1.0)]
def morph(params, extras=None):
    V = V0.copy()
    for path, w in (extras or {}).items():
        if w: idx, d = load_target(path); V[idx] += d * w
    for md in MACRO["macrodef"]:
        lists = [comp_weights(c, params[c]) for c in md["comp"]]
        combos = [("", 1.0)]
        for L in lists: combos = [(n + "-" + v if n else v, f * w) for n, f in combos for v, w in L]
        acc = {}
        for n, f in combos:
            if f <= 0.01: continue
            t = LINK.get((md["folder"], n))
            if t: acc[t] = acc.get(t, 0) + f
        for t, f in acc.items():
            idx, d = load_target(md["folder"] + "/" + t); V[idx] += d * f
    return V

# ------------------------------------------------------------------ feature catalogue (runtime blendshapes)
MOD = json.load(open(os.path.join(DATA, "target", "hm08", "modelling.json")))
LENGTHY = ("length", "height", "-dist-", "napetowaist", "waisttohip")    # these move joints a lot: generator only
def feature_catalogue():
    """[(key, [target paths], group, label)] - left/right pairs merged into one symmetric shape."""
    out = {}
    for name, m in MOD.items():
        g = m["group"]
        if g.startswith(("main|", "gender|genitals")): continue
        for side in ("decr", "incr"):
            if side not in m: continue
            path = m[side]; base = path.split("/")[-1]
            if g.startswith("measure") and any(s in base for s in LENGTHY): continue
            sym = base
            for pre in ("l-", "r-"):
                if sym.startswith(pre): sym = sym[2:]
            cat = "FACE" if g.startswith("face") else "BODY"
            key = f"{cat}_{sym}"
            label = name.replace("L-", "").replace("R-", "") + ("" if "decr" not in m or "incr" not in m else (" -" if side == "decr" else " +"))
            e = out.setdefault(key, dict(key=key, targets=[], group=g.replace("left ", "").replace("right ", ""), label=label.strip()))
            if path not in e["targets"]: e["targets"].append(path)
    return list(out.values())
FEATURES = feature_catalogue()
print("FEATURES", len(FEATURES), "runtime feature shapes")

# ------------------------------------------------------------------ skeleton, weights, face pose units
SKEL = json.load(open(os.path.join(DATA, "rigs", "hm08", "default.mhskel")))
WTS = json.load(open(os.path.join(DATA, "rigs", "hm08", "default_weights.mhw")))["weights"]
BONES = list(SKEL["bones"].keys())
BI = {b: i for i, b in enumerate(BONES)}
PARENT = {b: SKEL["bones"][b]["parent"] for b in BONES}
JV = {j: np.array(v, int) for j, v in SKEL["joints"].items()}
def jpos(V, j): return V[JV[j]].mean(0)
def bhead(V, b): return jpos(V, SKEL["bones"][b]["head"])
def btail(V, b): return jpos(V, SKEL["bones"][b]["tail"])
# per-vertex weights over the 163 MakeHuman bones (sparse rows: up to 8 influences)
WROWS = [dict() for _ in range(NV)]
for b, lst in WTS.items():
    for i, w in lst: WROWS[i][BI[b]] = WROWS[i].get(BI[b], 0) + w
for r in WROWS:
    s = sum(r.values())
    if s > 0:
        for k in r: r[k] /= s
def topo_order():
    out, seen = [], set()
    def visit(b):
        if b in seen: return
        if PARENT[b]: visit(PARENT[b])
        seen.add(b); out.append(b)
    for b in BONES: visit(b)
    return out
ORDER = topo_order()

def fk(V, local_rot):
    """Skinning matrices (4x4, rest world -> posed world) for local rotations given in world axes at rest, applied
    about each bone's head, children inheriting their parents' motion (BVH semantics)."""
    S = {}
    for b in ORDER:
        p = bhead(V, b)
        R = local_rot.get(b)
        M = np.eye(4)
        if R is not None:
            T1 = np.eye(4); T1[:3, 3] = p; T2 = np.eye(4); T2[:3, 3] = -p
            Rm = np.eye(4); Rm[:3, :3] = R
            M = T1 @ Rm @ T2
        S[b] = (S[PARENT[b]] @ M) if PARENT[b] else M
    return S
def skin_points(P, rows, S):
    """Linear blend skinning of points P (n x 3) with weight rows (list of {bone index: w})."""
    out = np.zeros_like(P)
    Ms = {BI[b]: m for b, m in S.items()}
    for i, (p, r) in enumerate(zip(P, rows)):
        if not r: out[i] = p; continue
        acc = np.zeros(3)
        for bi, w in r.items(): m = Ms[bi]; acc += w * (m[:3, :3] @ p + m[:3, 3])
        out[i] = acc
    return out
def skin_linear(rows, S):
    """Per-vertex blended 3x3 linear part (to carry blendshape deltas into the posed bind)."""
    Ms = {BI[b]: m[:3, :3] for b, m in S.items()}
    L = np.zeros((len(rows), 3, 3))
    for i, r in enumerate(rows):
        if not r: L[i] = np.eye(3); continue
        for bi, w in r.items(): L[i] += w * Ms[bi]
    return L

# face pose units (BVH, Z-up: ours = (x, z, -y)) -> rotations in our axes
def parse_bvh(path):
    txt = open(path).read(); head, motion = txt.split("MOTION")
    names, chans = [], []
    for line in head.splitlines():
        t = line.split()
        if not t: continue
        if t[0] in ("ROOT", "JOINT"): names.append(t[1])
        elif t[0] == "CHANNELS": chans.append(t[2:])
    frames = [list(map(float, l.split())) for l in motion.strip().splitlines()[2:] if l.strip()]
    return names, chans, np.array(frames)
C_BVH = np.array([[1, 0, 0], [0, 0, 1], [0, -1, 0]], float)
def rot_axis(ax, deg):
    a = math.radians(deg); c, s = math.cos(a), math.sin(a)
    if ax == "X": return np.array([[1, 0, 0], [0, c, -s], [0, s, c]])
    if ax == "Y": return np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
    return np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]])
PU_NAMES = json.load(open(os.path.join(DATA, "poseunits", "face-poseunits.json")))["framemapping"]
BVH_N, BVH_C, BVH_F = parse_bvh(os.path.join(DATA, "poseunits", "face-poseunits.bvh"))
def poseunit_rots(fi):
    rots, col = {}, 0
    for n, ch in zip(BVH_N, BVH_C):
        vals = BVH_F[fi, col:col + len(ch)]; col += len(ch)
        R = np.eye(3)
        for c, v in zip(ch, vals):
            if c.endswith("rotation"): R = R @ rot_axis(c[0], v)
        if n in BI and n != "root" and not np.allclose(R, np.eye(3), atol=1e-6):
            rots[n] = C_BVH @ R @ C_BVH.T
    return rots
# ready-made expressions and visemes from the units (weights)
COMBOS = {
    "Smile": {"MouthLeftPullUp": 0.8, "MouthRightPullUp": 0.8, "LeftCheekUp": 0.5, "RightCheekUp": 0.5, "LeftLowerLidUp": 0.25, "RightLowerLidUp": 0.25},
    "Frown": {"MouthLeftPullDown": 0.7, "MouthRightPullDown": 0.7, "LeftBrowDown": 0.6, "RightBrowDown": 0.6, "LeftInnerBrowUp": 0.3, "RightInnerBrowUp": 0.3},
    "Angry": {"LeftBrowDown": 1.0, "RightBrowDown": 1.0, "NoseWrinkler": 0.6, "UpperLipUp": 0.3, "MouthLeftPullSide": 0.3, "MouthRightPullSide": 0.3, "LeftLowerLidUp": 0.4, "RightLowerLidUp": 0.4},
    "Surprised": {"LeftInnerBrowUp": 0.9, "RightInnerBrowUp": 0.9, "LeftOuterBrowUp": 0.9, "RightOuterBrowUp": 0.9, "LeftUpperLidOpen": 0.8, "RightUpperLidOpen": 0.8, "JawDrop": 0.5},
    "Sad": {"LeftInnerBrowUp": 0.9, "RightInnerBrowUp": 0.9, "MouthLeftPullDown": 0.6, "MouthRightPullDown": 0.6, "LeftUpperLidClosed": 0.25, "RightUpperLidClosed": 0.25},
    "Pain": {"LeftBrowDown": 0.7, "RightBrowDown": 0.7, "LeftInnerBrowUp": 0.5, "RightInnerBrowUp": 0.5, "LeftUpperLidClosed": 0.6, "RightUpperLidClosed": 0.6, "LeftLowerLidUp": 0.6, "RightLowerLidUp": 0.6, "MouthLeftPullSide": 0.7, "MouthRightPullSide": 0.7, "UpperLipUp": 0.5, "NasolabialDeepener": 0.6},
    "Blink": {"LeftUpperLidClosed": 1.0, "RightUpperLidClosed": 1.0},
    "Viseme_AA": {"JawDrop": 0.55, "lowerLipDown": 0.3},
    "Viseme_EE": {"JawDrop": 0.15, "UpperLipStretched": 0.8, "MouthLeftPullSide": 0.4, "MouthRightPullSide": 0.4},
    "Viseme_OO": {"LipsKiss": 0.9, "JawDrop": 0.2},
    "Viseme_FV": {"lowerLipBackward": 0.8, "lowerLipUp": 0.5, "UpperLipUp": 0.2},
    "Viseme_MBP": {"lowerLipUp": 0.7, "UpperLipForward": 0.3},
}

# ------------------------------------------------------------------ humanoid skeleton (Mixamo names)
PFX = "mixamorig:"
def side_name(s): return "Left" if s == "L" else "Right"
HUM = []   # (name, parent, head (bone, end), tail (bone, end))
HUM += [("Hips", None, ("spine05", "head"), ("spine04", "head")), ("Spine", "Hips", ("spine04", "head"), ("spine03", "head")),
        ("Spine1", "Spine", ("spine03", "head"), ("spine02", "head")), ("Spine2", "Spine1", ("spine02", "head"), ("neck01", "head")),
        ("Neck", "Spine2", ("neck01", "head"), ("head", "head")), ("Head", "Neck", ("head", "head"), ("head", "tail")),
        ("Jaw", "Head", ("jaw", "head"), ("jaw", "tail"))]
for s in ("L", "R"):
    S_ = side_name(s)
    HUM += [(f"{S_}Eye", "Head", (f"eye.{s}", "head"), (f"eye.{s}", "tail")),
            (f"{S_}Shoulder", "Spine2", (f"clavicle.{s}", "head"), (f"upperarm01.{s}", "head")),
            (f"{S_}Arm", f"{S_}Shoulder", (f"upperarm01.{s}", "head"), (f"lowerarm01.{s}", "head")),
            (f"{S_}ForeArm", f"{S_}Arm", (f"lowerarm01.{s}", "head"), (f"wrist.{s}", "head")),
            (f"{S_}Hand", f"{S_}ForeArm", (f"wrist.{s}", "head"), (f"finger3-1.{s}", "head"))]
    for fi, fn in ((1, "Thumb"), (2, "Index"), (3, "Middle"), (4, "Ring"), (5, "Pinky")):
        par = f"{S_}Hand"
        for j in (1, 2, 3):
            HUM.append((f"{S_}Hand{fn}{j}", par, (f"finger{fi}-{j}.{s}", "head"), (f"finger{fi}-{j}.{s}", "tail"))); par = f"{S_}Hand{fn}{j}"
    HUM += [(f"{S_}UpLeg", "Hips", (f"upperleg01.{s}", "head"), (f"lowerleg01.{s}", "head")),
            (f"{S_}Leg", f"{S_}UpLeg", (f"lowerleg01.{s}", "head"), (f"foot.{s}", "head")),
            (f"{S_}Foot", f"{S_}Leg", (f"foot.{s}", "head"), (f"toe3-1.{s}", "head")),
            (f"{S_}ToeBase", f"{S_}Foot", (f"toe3-1.{s}", "head"), (f"toe3-3.{s}", "tail"))]
def jaw_desc(b):
    while b:
        if b == "jaw": return True
        b = PARENT[b]
    return False
def hum_of(b):
    """MakeHuman bone -> humanoid bone (weights)."""
    s = b[-1] if b.endswith((".L", ".R")) else ""
    base = b[:-2] if s else b
    S_ = side_name(s) if s else ""
    if base in ("root", "spine05") or base == "pelvis": return "Hips"
    if base == "spine04": return "Spine"
    if base == "spine03": return "Spine1"
    if base in ("spine02", "spine01", "breast"): return "Spine2"
    if base.startswith("neck"): return "Neck"
    if base == "eye": return f"{S_}Eye"
    if jaw_desc(b): return "Jaw"
    if base in ("clavicle", "shoulder01"): return f"{S_}Shoulder"
    if base.startswith("upperarm"): return f"{S_}Arm"
    if base.startswith("lowerarm"): return f"{S_}ForeArm"
    if base in ("wrist",) or base.startswith("metacarpal"): return f"{S_}Hand"
    if base.startswith("finger"):
        f, j = base[6:].split("-")
        return f"{S_}Hand{ {'1': 'Thumb', '2': 'Index', '3': 'Middle', '4': 'Ring', '5': 'Pinky'}[f] }{j}"
    if base.startswith("upperleg"): return f"{S_}UpLeg"
    if base.startswith("lowerleg"): return f"{S_}Leg"
    if base == "foot": return f"{S_}Foot"
    if base.startswith("toe"): return f"{S_}ToeBase"
    return "Head"
HUM_NAMES = [h[0] for h in HUM]; HI = {n: i for i, n in enumerate(HUM_NAMES)}
MH2HUM = np.array([HI[hum_of(b)] for b in BONES])

# ------------------------------------------------------------------ helpers
def sstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)
def submesh(faces, keep=None):
    if keep is not None: faces = [f for f in faces if keep(f)]
    used = sorted({v for f in faces for v in f}); remap = {o: n for n, o in enumerate(used)}
    return np.array(used, int), [[remap[v] for v in f] for f in faces]
def vnormals(P, F):
    N = np.zeros_like(P)
    for f in F:
        p = P[f]; n = np.cross(p[1] - p[0], p[2] - p[0]) + (np.cross(p[2] - p[0], p[3] - p[0]) if len(f) > 3 else 0)
        N[f] += n
    return N / (np.linalg.norm(N, axis=1, keepdims=True) + 1e-12)
def laplace(P, F, it, fac=0.5, mask=None):
    E = set()
    for f in F:
        for a, b in zip(f, f[1:] + f[:1]): E.add((min(a, b), max(a, b)))
    E = np.array(sorted(E))
    for _ in range(it):
        s = np.zeros_like(P); c = np.zeros(len(P))
        np.add.at(s, E[:, 0], P[E[:, 1]]); np.add.at(s, E[:, 1], P[E[:, 0]])
        np.add.at(c, E[:, 0], 1); np.add.at(c, E[:, 1], 1)
        d = s / np.maximum(c, 1)[:, None] - P
        P = P + (fac if mask is None else fac * mask[:, None]) * d
    return P
DOM = {}
for b, lst in WTS.items():
    for i, w in lst:
        if w > DOM.get(i, ("", 0))[1]: DOM[i] = (b, w)
def dom(i): return DOM.get(i, ("", 0))[0]
def part_of(b):
    if b.startswith("upperarm"): return "arm"
    if b.startswith(("lowerarm", "wrist", "finger", "metacarpal")): return "forearm"
    if b.startswith(("upperleg", "lowerleg", "pelvis")): return "leg"
    if b.startswith(("foot", "toe")): return "foot"
    return "trunk"
BODY_IDX = np.array(sorted({v for f in group_faces("body") for v in f}), int)
LOOPS = {n: np.array(MOD[k]["measure"], int) for n, k in (("bust", "ME-Torso BustCirc"), ("underbust", "ME-Torso UBustCirc"))}
def girth(V, name):
    P = V[LOOPS[name]]; P = np.vstack([P, P[:1]])      # a girth is a closed loop
    return float(np.linalg.norm(np.diff(P, axis=0), axis=1).sum())
def measure(V, H):
    BVm = V[BODY_IDX]; doms = [dom(i) for i in BODY_IDX]
    def breadth(sel): return 2 * np.abs(BVm[sel][:, 0]).max() if sel.any() else 0
    shj = bhead(V, "upperarm01.L")[1]; hy = bhead(V, "upperleg01.L")[1]
    sh_sel = np.array([d.startswith(("shoulder01", "clavicle", "upperarm01")) for d in doms]) & (np.abs(BVm[:, 1] - shj) < 0.06 * H)
    hip_sel = np.array([d.startswith(("pelvis", "upperleg01", "spine05", "root")) for d in doms]) & (BVm[:, 1] < hy + 0.03 * H) & (BVm[:, 1] > hy - 0.09 * H)
    return breadth(sh_sel) / breadth(hip_sel)

def contour_cut(F, phi):
    """Keep the part of a mesh where phi >= 0, cutting every face that crosses phi = 0 where phi is zero along its
    edges (a smooth edge instead of the mesh's stair-steps). Returns (A, B, T, faces): output vertex k lies between
    input vertices A[k] and B[k] at fraction T[k]."""
    recs, rmap, ecache, out = [], {}, {}, []
    def orig(v):
        if v not in rmap: rmap[v] = len(recs); recs.append((v, v, 0.0))
        return rmap[v]
    def cut(a, b):
        k = (min(a, b), max(a, b))
        if k not in ecache:
            ecache[k] = len(recs); recs.append((a, b, float(phi[a] / (phi[a] - phi[b]))))
        a0, b0, t0 = recs[ecache[k]]
        return ecache[k]
    for f in F:
        if min(phi[v] for v in f) >= 0: out.append([orig(v) for v in f]); continue
        if max(phi[v] for v in f) < 0: continue
        for i_ in range(1, len(f) - 1):
            tri = (f[0], f[i_], f[i_ + 1]); poly = []
            for j_ in range(3):
                a, b = tri[j_], tri[(j_ + 1) % 3]
                if phi[a] >= 0: poly.append(orig(a))
                if (phi[a] >= 0) != (phi[b] >= 0): poly.append(cut(a, b))
            for j_ in range(1, len(poly) - 1): out.append([poly[0], poly[j_], poly[j_ + 1]])
    A = np.array([r[0] for r in recs], int); B = np.array([r[1] for r in recs], int); T = np.array([r[2] for r in recs])
    return A, B, T, out

def rot_between(a, b):
    a = a / np.linalg.norm(a); b = b / np.linalg.norm(b)
    v = np.cross(a, b); c = float(np.dot(a, b)); s = np.linalg.norm(v)
    if s < 1e-9: return np.eye(3)
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + K + K @ K * ((1 - c) / (s * s))

G2B = np.array([[1, 0, 0], [0, 0, -1], [0, 1, 0]], float)   # MakeHuman (Y up, +Z forward) -> Blender (Z up, -Y forward)

# ------------------------------------------------------------------ build
bpy.ops.wm.read_factory_settings(use_empty=True)
SHOULDER_HIP = {}
catalogue_out = None
for S in CFG:
    name = S["name"]; H = S["height"]; s_ = H / 1.65
    print(f"=== {name}")
    params = dict(phenotype=[1 / 3, 1 / 3, 1 / 3], gender=S["gender"], age=years_to_age(S["years"]), muscle=S.get("muscle", 0.5),
                  weight=S.get("weight", 0.5), proportion=0.5, height=0.5, cupsize=0.5, firmness=0.5)
    extras = {}
    for k, v in S.get("features", {}).items():
        f = next((e for e in FEATURES if e["key"] == k), None)
        for t in (f["targets"] if f else [k]): extras[t] = extras.get(t, 0) + v
    def place(Vm):
        yb = Vm[BODY_IDX][:, 1] * 0.1
        return (yb.max() - yb.min())
    lo, hi = 0.0, 1.0
    for _ in range(14):
        params["height"] = (lo + hi) / 2
        if place(morph(params, extras)) < H: lo = params["height"]
        else: hi = params["height"]
    def finish(Vm):
        Vm = Vm * 0.1; yb = Vm[BODY_IDX][:, 1]
        k = H / (yb.max() - yb.min())
        return (Vm - np.array([0, yb.min(), 0])) * k, k
    if S.get("sex_partner") in SHOULDER_HIP and S.get("puberty", 0) > 0:
        target = SHOULDER_HIP[S["sex_partner"]] * (1 - 0.10 * S["puberty"])
        lo_, hi_ = 0.0, 1.0
        for _ in range(12):
            mid = (lo_ + hi_) / 2
            ex = dict(extras); ex["measure/measure-shoulder-dist-decr"] = ex.get("measure/measure-shoulder-dist-decr", 0) + mid; ex["measure/measure-hips-circ-incr"] = ex.get("measure/measure-hips-circ-incr", 0) + mid
            Vt, _ = finish(morph(params, ex))
            if measure(Vt, H) > target: lo_ = mid
            else: hi_ = mid
        mid = (lo_ + hi_) / 2
        extras["measure/measure-shoulder-dist-decr"] = extras.get("measure/measure-shoulder-dist-decr", 0) + mid
        extras["measure/measure-hips-circ-incr"] = extras.get("measure/measure-hips-circ-incr", 0) + mid
        print(f"  sex-difference correction {mid:.3f}")
    if "underbust_cm" in S:
        # body weight from the underbust girth (the band size): MakeHuman's weight slider, solved
        want = S["underbust_cm"] / 100; lo_, hi_ = 0.2, 1.0
        for _ in range(12):
            params["weight"] = (lo_ + hi_) / 2
            Vt, _ = finish(morph(params, extras))
            if girth(Vt, "underbust") < want: lo_ = params["weight"]
            else: hi_ = params["weight"]
        print(f"  weight {params['weight']:.3f} for underbust {S['underbust_cm']} cm")
    if "bust_minus_underbust_cm" in S:
        # cup size from the bra-sizing measure itself (EN 13402: cup = bust girth - underbust girth; B = 14-16 cm)
        want = S["bust_minus_underbust_cm"] / 100
        lo_, hi_ = 0.0, 1.0
        for _ in range(14):
            params["cupsize"] = (lo_ + hi_) / 2
            Vt, _ = finish(morph(params, extras))
            if girth(Vt, "bust") - girth(Vt, "underbust") < want: lo_ = params["cupsize"]
            else: hi_ = params["cupsize"]
        Vt, _ = finish(morph(params, extras))
        print(f"  cup size {params['cupsize']:.3f}: bust {girth(Vt, 'bust') * 100:.1f} cm, underbust {girth(Vt, 'underbust') * 100:.1f} cm, difference {(girth(Vt, 'bust') - girth(Vt, 'underbust')) * 100:.1f} cm")
    Vraw = morph(params, extras)
    V, K = finish(Vraw)            # metres, MakeHuman axes, feet on the floor
    if S["gender"] < 0.5:
        print(f"  bust {girth(V, 'bust') * 100:.1f} cm, underbust {girth(V, 'underbust') * 100:.1f} cm")
    SHOULDER_HIP[name] = measure(V, H)
    dscale = 0.1 * K               # target units (dm) -> metres for this character

    # ---------- parts: positions, source base vertex per output vertex, colours, material, weight override
    parts = []   # dict(name, P, F, src, col, mat, wover)
    bi, BF = submesh(group_faces("body"))
    BV = V[bi]
    col = np.tile(np.array(S["skin"]), (len(BV), 1))
    eyeL = (bhead(V, "eye.L"), btail(V, "eye.L")); eyeR = (bhead(V, "eye.R"), btail(V, "eye.R"))
    for e_head, _ in (eyeL, eyeR):     # brows: an arc above each eye
        rel = BV - e_head; ax = np.abs(rel[:, 0]); y = rel[:, 1]
        t = np.clip(ax / (0.035 * s_), 0, 1)
        arc = 0.020 * s_ + 0.004 * np.sin(np.pi * t)
        sel = (np.sign(rel[:, 0]) == np.sign(e_head[0])) & (np.abs(y - arc) < 0.0045 * s_) & (ax < 0.030 * s_) & (rel[:, 2] > 0.0)
        col[sel] = np.array([0.08, 0.06, 0.05])
    doms = [dom(int(i)) for i in bi]
    hips_y = bhead(V, "upperleg01.L")[1]
    waist_y = bhead(V, "spine04")[1] - 0.02 * H
    neck_y = bhead(V, "neck01")[1]
    sh = {s: bhead(V, f"upperarm01.{s}") for s in ("L", "R")}
    el = {s: bhead(V, f"lowerarm01.{s}") for s in ("L", "R")}
    an = {s: bhead(V, f"foot.{s}") for s in ("L", "R")}
    kn = {s: bhead(V, f"lowerleg01.{s}") for s in ("L", "R")}
    knee_y = (kn["L"][1] + kn["R"][1]) / 2; hem_y = knee_y + 0.01 * H
    # skin that the clothes always cover is removed (it would only ever show by poking through)
    NUDE = os.environ.get("KIT_NUDE") == "1"     # inspection aid: the bare body, no clothes or shoes
    def covered(j):
        if NUDE: return False
        p = BV[j]; b = doms[j]; s = "L" if p[0] > 0 else "R"
        if b.startswith(("spine0", "breast", "clavicle", "shoulder01", "pelvis", "root")) and b != "spine01" or b.startswith("spine01"):
            if waist_y < p[1] < neck_y - 0.075 * H and not b.startswith(("clavicle",)): return True
            if p[1] <= waist_y and p[1] > hips_y - 0.02 * H: return S["bottom"] != "skirt" or p[1] > hips_y + 0.01 * H
            if b.startswith("clavicle") and waist_y < p[1] < neck_y - 0.075 * H: return True
        if b.startswith("upperarm"):
            a, e = sh[s], el[s]; t = np.dot(p - a, e - a) / np.dot(e - a, e - a)
            return 0.08 < t < 0.36
        if b.startswith(("upperleg", "lowerleg", "pelvis")):
            if S["bottom"] == "skirt": return p[1] > hem_y + 0.06 * H and p[1] < hips_y - 0.02 * H
            return an[s][1] + 0.07 * H < p[1] < waist_y - 0.01 * H      # (up to the waist: the seat and the hips too)
        return False
    cov = np.array([covered(j) for j in range(len(BV))])
    keepF = [f for f in BF if not all(cov[v] for v in f)]
    kb, BF2 = submesh(keepF)
    parts.append(dict(name="body", src=bi[kb], F=BF2, col=col[kb], mat="Skin", wover=None))
    print(f"  body {len(bi)} -> {len(kb)} verts (covered skin removed)")

    # clothes from the fitted helper suit
    ti, TF = submesh(group_faces("helper-tights")); TV = V[ti]
    # each suit vertex is classed by the body bone of the skin right under it (MakeHuman's helper-suit weights let the
    # hanging forearm lead some vertices at the side of the hips - the cut then left holes there)
    tdom = []
    for i0 in range(0, len(TV), 300):
        dd = np.linalg.norm(TV[i0:i0 + 300, None, :] - BV[None, :, :], axis=2)
        tdom += [doms[k] for k in np.argmin(dd, axis=1)]
    def tvert_kind(j):
        p = TV[j]; b = tdom[j]; kind = part_of(b); s = "L" if p[0] > 0 else "R"
        # the top ends at one level all round (hips included), whatever bone a vertex follows
        if kind in ("trunk", "leg") and p[1] > waist_y - 0.05 * H: return "top"
        if kind == "trunk": return "bottom"
        if kind == "arm":
            a, e = sh[s], el[s]; t = np.dot(p - a, e - a) / np.dot(e - a, e - a)
            return "top" if t < 0.45 else None
        if kind == "leg":
            if S["bottom"] == "skirt": return "bottom" if p[1] > kn[s][1] + 0.18 * (hips_y - kn[s][1]) else None
            return "bottom" if p[1] > an[s][1] + 0.02 * H else None
        return None
    kinds = [tvert_kind(j) for j in range(len(TV))]
    def is_kind(v, kname):
        if kinds[v] == kname: return True
        # trousers come up under the top's hem all round (front, back and over the hips) so no skin shows
        return kname == "bottom" and kinds[v] == "top" and part_of(tdom[v]) in ("trunk", "leg") and TV[v][1] < waist_y + 0.025 * H
    # a top worn with trousers hangs over them to mid-hip; with a skirt it is tucked in, ending just under the waistband
    top_hem_y = waist_y - (0.015 if S["bottom"] == "skirt" else 0.05) * H
    cloth = []; top_bvh = None
    for kname, colr in () if NUDE else (("top", S["top"]),) + ((("bottom", S["pants"]),) if S["bottom"] != "skirt" else ()):
        src2 = tt = None
        if kname == "top":
            # The top is cut from the suit along smooth lines, not face by face (which leaves notches and steps):
            # a level hem, sleeves square to the arm, and a crew neck round the base of the neck.
            phi = np.full(len(TV), -1.0)
            clav_y = (bhead(V, "clavicle.L")[1] + bhead(V, "clavicle.R")[1]) / 2
            nb = np.array([d.startswith("neck") for d in doms]) & (BV[:, 1] > neck_y + 0.004 * H) & (BV[:, 1] < neck_y + 0.02 * H)
            ncx, ncz = BV[nb][:, 0].mean(), BV[nb][:, 2].mean()
            naz = np.arctan2(BV[nb][:, 0] - ncx, BV[nb][:, 2] - ncz); nr = np.hypot(BV[nb][:, 0] - ncx, BV[nb][:, 2] - ncz)
            bins = np.linspace(-np.pi, np.pi, 13)
            Rb = np.array([np.median(nr[(naz >= a0) & (naz < a1)]) if ((naz >= a0) & (naz < a1)).any() else nr.mean() for a0, a1 in zip(bins[:-1], bins[1:])])
            def neck_R(az): return np.interp(az, (bins[:-1] + bins[1:]) / 2, Rb, period=2 * np.pi)
            for j in range(len(TV)):
                p = TV[j]; b = tdom[j]; kind = part_of(b); s = "L" if p[0] > 0 else "R"
                if kind not in ("trunk", "leg", "arm"): continue
                a, e = sh[s], el[s]; L_ = np.linalg.norm(e - a)
                ta = np.dot(p - a, e - a) / L_ ** 2
                ph = (0.45 - ta) * L_                                      # the sleeve ends square to the arm
                if kind != "arm":
                    # body vertices: the sleeve's end applies only round the arm itself (under the arm, where body
                    # bones lead), not to the trunk lower down that the hanging arm points toward
                    near_arm = np.linalg.norm((p - a) - ta * (e - a)) < 0.075 * s_
                    ph = min(ph if near_arm else 1.0, p[1] - top_hem_y)
                if p[1] > neck_y - 0.06 * H:
                    # crew neck: the edge runs at the back just below the cervicale (C7, the neck bone's head), at the
                    # sides over the neck-shoulder point, in front 1.5 cm above the suprasternal notch (~ the
                    # sternoclavicular joints) - and only near the neck (the shoulders' tops stay covered)
                    az = np.arctan2(p[0] - ncx, p[2] - ncz); ca = np.cos(az)
                    side = neck_y - 0.010 * H
                    hgt = side + (clav_y + 0.009 * H - side) * max(ca, 0.0) + (neck_y - 0.006 * H - side) * max(-ca, 0.0)
                    ph = min(ph, max(hgt - p[1], np.hypot(p[0] - ncx, p[2] - ncz) - (neck_R(az) + 0.030 * s_)))
                phi[j] = ph
            if os.environ.get("KIT_DEBUG"):
                from collections import Counter as _C
                band = [j for j in range(len(TV)) if waist_y - 0.05 * H < TV[j][1] < waist_y + 0.15 * H and phi[j] < 0]
                print("  DEBUG top band verts cut away:", len(band), _C(tdom[j] for j in band).most_common(8))
            A_, B_, T_, CF = contour_cut(TF, phi)
            CF = [list(f) for f in CF]
            # keep the garment itself (one connected piece), not crumbs the cut leaves on the neck
            par = list(range(len(A_)))
            def fnd(x):
                while par[x] != x: par[x] = par[par[x]]; x = par[x]
                return x
            for f in CF:
                for v in f[1:]: par[fnd(v)] = fnd(f[0])
            from collections import Counter as _C
            main = _C(fnd(f[0]) for f in CF).most_common(1)[0][0]
            CF = [f for f in CF if fnd(f[0]) == main]
            used = sorted({v for f in CF for v in f}); remap = {v: i for i, v in enumerate(used)}
            CF = [[remap[v] for v in f] for f in CF]; A_, B_, T_ = A_[used], B_[used], T_[used]
            src, src2, tt = ti[A_], ti[B_], T_
            CV = V[src] * (1 - tt)[:, None] + V[src2] * tt[:, None]
        else:
            keep = lambda f: any(is_kind(v, "bottom") for v in f) and not any(kinds[v] is None and part_of(tdom[v]) in ("forearm", "foot") for v in f)
            loc, CF = submesh(TF, keep)
            if not len(loc): continue
            src = ti[loc]; CV = V[src]
        thick = np.full(len(CV), 0.0065 if kname == "top" else 0.004)
        if kname == "bottom": thick[CV[:, 1] > waist_y - 0.03 * H] = 0.0005     # the waistband tucked under the top (which ends at -0.05 H) stays inside it
        off = thick[:, None] * vnormals(CV, CF)
        # the cloth is relaxed a little so it hangs rather than shrink-wraps - but not over the breasts, where relaxing
        # flattens the chest (a fitted top keeps the bust's shape)
        bmask = np.array([0.15 if (dom(int(i)).startswith("breast") and S["gender"] < 0.5) or (dom(int(i)).startswith("spine0") and S["gender"] < 0.5 and abs(V[i][1] - bhead(V, "breast.L")[1]) < 0.06 * H) else 1.0 for i in src])
        CV2 = laplace(CV + off, CF, 3, 0.35, bmask)
        if kname == "top" and S["gender"] >= 0.5:
            # cloth bridges a hollow: below the chest a T-shirt hangs from the front of the pectorals instead of
            # following the fold under them (shrink-wrapped, that fold reads as a bust)
            ny = bhead(V, "breast.L")[1]; cz = bhead(V, "spine03")[2]; bw = 0.01 * s_
            band = (np.abs(CV2[:, 1] - ny) < 0.012 * H) & (CV2[:, 2] > cz)
            xb = np.round(CV2[:, 0] / bw).astype(int); zn = {}
            for x_, z_ in zip(xb[band], CV2[band, 2]): zn[x_] = max(zn.get(x_, -9), z_)
            front = (CV2[:, 2] > cz) & (CV2[:, 1] < ny) & (CV2[:, 1] > waist_y - 0.07 * H) & np.array([x_ in zn for x_ in xb])
            zt = np.array([zn.get(x_, -9) for x_ in xb]) - 0.15 * (ny - CV2[:, 1])
            CV2[front, 2] = np.maximum(CV2[front, 2], zt[front])
            # ... and across the groove between the pectorals: each horizontal slice of the chest's front takes its
            # upper hull (a shirt spans the sternum from one side of the chest to the other)
            ys_ = np.arange(ny - 0.03 * H, ny + 0.06 * H, 0.004 * s_)
            for y0 in ys_:
                sl = np.where((np.abs(CV2[:, 1] - y0) < 0.002 * s_) & (CV2[:, 2] > cz) & (np.abs(CV2[:, 0]) < 0.12 * s_))[0]
                if len(sl) < 4: continue
                o = sl[np.argsort(CV2[sl, 0])]; hull = []
                for v in o:   # monotone chain, upper hull in (x, z)
                    while len(hull) >= 2:
                        a_, b_ = CV2[hull[-2]], CV2[hull[-1]]
                        if (b_[0] - a_[0]) * (CV2[v][2] - a_[2]) - (b_[2] - a_[2]) * (CV2[v][0] - a_[0]) >= 0: hull.pop()
                        else: break
                    hull.append(v)
                hx, hz = CV2[hull, 0], CV2[hull, 2]
                CV2[o, 2] = np.maximum(CV2[o, 2], np.interp(CV2[o, 0], hx, hz))
            CV2 = laplace(CV2, CF, 1, 0.3, front.astype(float))
        # a hem is a level line: the open edge's vertices at the waist (top) or the ankles (trousers) share one height
        ecount = {}
        for f in CF:
            for a, b in zip(f, f[1:] + f[:1]): e = (min(a, b), max(a, b)); ecount[e] = ecount.get(e, 0) + 1
        bnd = sorted({v for e, c in ecount.items() if c == 1 for v in e})
        if kname == "top":
            # openings (collar, sleeves) are smooth curves: each edge vertex eases toward its two edge neighbours
            nbr = {}
            for e, c in ecount.items():
                if c == 1: nbr.setdefault(e[0], []).append(e[1]); nbr.setdefault(e[1], []).append(e[0])
            ov = [v for v in bnd if CV2[v][1] > waist_y - 0.025 * H and len(nbr.get(v, [])) == 2]
            for _ in range(10):
                CV2[ov] = 0.5 * CV2[ov] + 0.25 * np.array([CV2[nbr[v][0]] + CV2[nbr[v][1]] for v in ov])
        if kname == "top": hem = [v for v in bnd if CV2[v][1] < waist_y - 0.025 * H]
        else: hem = [v for v in bnd if CV2[v][1] < knee_y]
        if hem:
            if kname == "top": CV2[hem, 1] = np.median(CV2[hem, 1])    # relaxing waves the cut line: level again
            else:
                for sgn in (1, -1):
                    hs = [v for v in hem if np.sign(CV2[v][0]) == sgn]
                    if hs: CV2[hs, 1] = np.median(CV2[hs, 1])
        if kname == "bottom" and top_bvh is not None:
            # under the top the trousers always stay at least 2.5 mm inside it (each is relaxed on its own, and over
            # the hips' curve the relaxing could bring the waistband out through the top)
            for v in range(len(CV2)):
                if CV2[v][1] < waist_y - 0.08 * H: continue
                loc, nrm, _, d = top_bvh.find_nearest(Vector(CV2[v]), 0.03 * s_)
                if loc is None: continue
                sd = (Vector(CV2[v]) - loc).dot(nrm)
                if sd > -0.0025: CV2[v] = np.array(loc - nrm * 0.0025)
        if kname == "bottom" and top_bvh is not None:
            # ... and the top's lower edge stays at least 2 mm outside the trousers it overlaps
            from mathutils.bvhtree import BVHTree
            bot_bvh = BVHTree.FromPolygons([Vector(c) for c in CV2], [list(f) for f in CF])
            tp_ = next(q for q in parts if q["name"] == "top"); TP = tp_["P"]
            for v in range(len(TP)):
                if TP[v][1] > waist_y - 0.0 * H: continue
                loc, nrm, _, d = bot_bvh.find_nearest(Vector(TP[v]), 0.03 * s_)
                if loc is None: continue
                if (Vector(TP[v]) - loc).dot(nrm) < 0.002: TP[v] = np.array(loc + nrm * 0.002)
        if kname == "top":
            from mathutils.bvhtree import BVHTree
            top_bvh = BVHTree.FromPolygons([Vector(c) for c in CV2], [list(f) for f in CF])
        pd_ = dict(name=kname, src=src, F=CF, col=np.tile(np.array(colr), (len(src), 1)), mat="Top" if kname == "top" else "Bottom", wover=None, P=CV2)
        if src2 is not None: pd_.update(src2=src2, t=tt)
        parts.append(pd_)
    if S["bottom"] == "skirt" and not NUDE:
        sf = [f for f in group_faces("helper-skirt") if any(V[v][1] > hem_y for v in f)]
        ki, KF = submesh(sf); KV = V[ki].copy(); KV[:, 1] = np.maximum(KV[:, 1], hem_y)
        KV = laplace(KV + vnormals(KV, KF) * (0.004 + 0.007 * sstep(hem_y + 0.1 * H, waist_y, KV[:, 1]))[:, None], KF, 2, 0.3)   # the waistband sits over the top's hem
        # the tucked-in top stays at least 3 mm inside the skirt's waistband
        from mathutils.bvhtree import BVHTree
        sk_bvh = BVHTree.FromPolygons([Vector(c) for c in KV], [list(f) for f in KF])
        tp_ = next(q for q in parts if q["name"] == "top"); TP = tp_["P"]
        for v in range(len(TP)):
            if TP[v][1] > waist_y + 0.02 * H: continue
            loc, nrm, _, d = sk_bvh.find_nearest(Vector(TP[v]), 0.03 * s_)
            if loc is None: continue
            if (Vector(TP[v]) - loc).dot(nrm) > -0.003: TP[v] = np.array(loc - nrm * 0.003)
        parts.append(dict(name="skirt", src=ki, F=KF, col=np.tile(np.array(S["pants"]), (len(ki), 1)), mat="Bottom", wover=None, P=KV))

    # hair grown from the scalp
    headv = np.array([d == "head" or d.startswith(("temporalis", "levator", "oculi", "orbicularis", "special0", "risorius", "oris", "jaw")) for d in doms])
    hc = BV[headv].mean(0); hx = np.abs(BV[headv][:, 0]).max()
    eye_y = (eyeL[0][1] + eyeR[0][1]) / 2
    def scalp_mask(P):
        az = np.degrees(np.abs(np.arctan2(P[:, 0] - hc[0], P[:, 2] - hc[2])))
        hl = np.interp(az, [0, 35, 60, 85, 100, 130, 180], np.array([0.072, 0.066, 0.05, 0.022, 0.045, 0.02, -0.035]) * s_ + eye_y)
        m = sstep(hl - 0.004 * s_, hl + 0.006 * s_, P[:, 1])
        ears = (np.abs(P[:, 0]) > 0.86 * hx) & (P[:, 1] < eye_y + 0.035 * s_) & (P[:, 1] > eye_y - 0.05 * s_)
        return np.where(ears, 0.0, m)
    hm = scalp_mask(BV) * headv
    BN = vnormals(BV, BF)
    # The hair ends exactly on the hairline: each face crossing it is cut where the height above the hairline is zero
    # (interpolated along its edges), so the edge follows the smooth hairline instead of stepping along the mesh's
    # faces (a saw-tooth edge). New vertices on cut edges take their shapes and weights from both ends.
    def above_line(P):
        az = np.degrees(np.abs(np.arctan2(P[:, 0] - hc[0], P[:, 2] - hc[2])))
        hl = np.interp(az, [0, 35, 60, 85, 100, 130, 180], np.array([0.072, 0.066, 0.05, 0.022, 0.045, 0.02, -0.035]) * s_ + eye_y)
        phi = P[:, 1] - (hl + 0.001 * s_)
        ears = (np.abs(P[:, 0]) > 0.86 * hx) & (P[:, 1] < eye_y + 0.035 * s_) & (P[:, 1] > eye_y - 0.05 * s_)
        return np.where(ears, -0.02, phi)
    phi = np.where(headv, above_line(BV), -0.05)
    recs, rmap, ecache, HF = [], {}, {}, []
    def orig(v):
        if v not in rmap: rmap[v] = len(recs); recs.append((v, v, 0.0))
        return rmap[v]
    def cut(a, b):
        k = (min(a, b), max(a, b))
        if k not in ecache:
            t = phi[a] / (phi[a] - phi[b]); ecache[k] = len(recs); recs.append((a, b, float(t)) if a < b else (a, b, float(t)))
        r = recs[ecache[k]]
        return ecache[k]
    for f in BF:
        if max(phi[v] for v in f) < -0.002 or not all(headv[v] for v in f): continue
        for i_ in range(1, len(f) - 1):
            tri = (f[0], f[i_], f[i_ + 1]); poly = []
            for j_ in range(3):
                a, b = tri[j_], tri[(j_ + 1) % 3]
                if phi[a] >= 0: poly.append(orig(a))
                if (phi[a] >= 0) != (phi[b] >= 0): poly.append(cut(a, b))
            for j_ in range(1, len(poly) - 1): HF.append([poly[0], poly[j_], poly[j_ + 1]])
    RA = np.array([r[0] for r in recs]); RB = np.array([r[1] for r in recs]); RT = np.array([r[2] for r in recs])
    # (cut() stores the edge's first-seen end as 'a' with t measured from it)
    HV0 = BV[RA] * (1 - RT)[:, None] + BV[RB] * RT[:, None]
    HN = BN[RA] * (1 - RT)[:, None] + BN[RB] * RT[:, None]; HN /= np.linalg.norm(HN, axis=1, keepdims=True) + 1e-12
    phv = above_line(HV0)
    top_ = sstep(eye_y + 0.04 * s_, BV[headv][:, 1].max(), HV0[:, 1])
    thick = ((0.0035 + 0.008 * top_) if S["hair"] == "short" else (0.004 + 0.006 * top_)) * s_
    HV = HV0 + HN * (0.0008 * s_ + thick * sstep(0.0, 0.012 * s_, phv))[:, None]
    bnd_h = set()
    ec_ = {}
    for f in HF:
        for a, b in zip(f, f[1:] + f[:1]): e = (min(a, b), max(a, b)); ec_[e] = ec_.get(e, 0) + 1
    edge_v = np.zeros(len(HV)); edge_v[[v for e, c in ec_.items() if c == 1 for v in e]] = 1
    HV = laplace(HV, HF, 1, 0.3, 1 - edge_v)          # smooth the cap, keep the hairline where it was cut
    hcol = np.array([0.05, 0.04, 0.035])
    parts.append(dict(name="hair", src=bi[RA], src2=bi[RB], t=RT, F=HF, col=np.tile(hcol, (len(HV), 1)), mat="Hair", wover="Head", P=HV))
    ymid = eye_y + 0.01 * s_; zmin = BV[headv][:, 2].min()
    def blob(c, r, seg=14, rings=9):
        P_, F_ = [], []
        for a in range(rings + 1):
            th = math.pi * a / rings
            for b in range(seg):
                ph = 2 * math.pi * b / seg
                P_.append(np.array(c) + np.array([math.sin(th) * math.cos(ph) * r[0], math.cos(th) * r[1], math.sin(th) * math.sin(ph) * r[2]]))
        for a in range(rings):
            for b in range(seg): F_.append([a * seg + b, (a + 1) * seg + b, (a + 1) * seg + (b + 1) % seg, a * seg + (b + 1) % seg])
        return np.array(P_), F_
    def nearest_src(P, pool):
        return np.array([pool[np.argmin(np.linalg.norm(V[pool] - p, axis=1))] for p in P])
    scalp_pool = bi[np.where(headv)[0]]
    if S["hair"] == "bun":
        P_, F_ = blob([0, ymid - 0.01 * s_, zmin - 0.018 * s_], np.array([0.033, 0.030, 0.030]) * s_)
        parts.append(dict(name="hair_bun", src=nearest_src(P_, scalp_pool), F=F_, col=np.tile(hcol, (len(P_), 1)), mat="Hair", wover="Head", P=P_))
    if S["hair"] == "ponytail":
        pts = [np.array([0, ymid + 0.005 * s_, zmin - 0.006 * s_])]
        for kq in range(1, 9): pts.append(pts[0] + np.array([0, -0.022 * kq * s_, -0.012 * s_ * math.sin(kq / 9 * math.pi / 2)]))
        P_, F_ = [], []; sides = 10
        for i_, p in enumerate(pts):
            r = (0.016 - 0.0012 * i_) * s_ * (1.15 if i_ == 0 else 1)
            for kk in range(sides):
                a = 2 * math.pi * kk / sides; P_.append(p + np.array([math.cos(a) * r, 0, math.sin(a) * r]))
        for i_ in range(len(pts) - 1):
            for kk in range(sides): F_.append([i_ * sides + kk, i_ * sides + (kk + 1) % sides, (i_ + 1) * sides + (kk + 1) % sides, (i_ + 1) * sides + kk])
        P_.append(pts[-1] + np.array([0, -0.01 * s_, 0])); c_ = len(P_) - 1
        for kk in range(sides): F_.append([(len(pts) - 1) * sides + kk, (len(pts) - 1) * sides + (kk + 1) % sides, c_])
        P_ = np.array(P_)
        top_pt = np.repeat(nearest_src(pts[:1], scalp_pool), len(P_))   # the tail hangs from where it is tied
        parts.append(dict(name="ponytail", src=top_pt, F=F_, col=np.tile(hcol, (len(P_), 1)), mat="Hair", wover="Head", P=P_))
        tieP, tieF = blob(pts[0] + np.array([0, -0.004 * s_, 0]), np.array([0.018, 0.007, 0.018]) * s_, 10, 5)
        parts.append(dict(name="hair_tie", src=np.repeat(top_pt[:1], len(tieP)), F=tieF, col=np.tile(np.array(S["top"]), (len(tieP), 1)), mat="Top", wover="Head", P=tieP))

    # eyes, teeth, tongue (MakeHuman helpers)
    for s, (eh, et) in (("L", eyeL), ("R", eyeR)):
        ei, EF = submesh(group_faces(f"helper-{s.lower()}-eye")); EV = V[ei]
        c = EV.mean(0); fwd = (et - eh) / np.linalg.norm(et - eh)
        d = EV - c; d /= np.linalg.norm(d, axis=1, keepdims=True) + 1e-12
        ang = np.arccos(np.clip(d @ fwd, -1, 1))
        ecol = np.where(ang[:, None] < 0.2, np.array([0.03, 0.03, 0.03]), np.where(ang[:, None] < 0.5, np.array([0.18, 0.10, 0.06]), np.array([0.93, 0.91, 0.88])))
        parts.append(dict(name=f"eye_{s}", src=ei, F=EF, col=ecol, mat="Eyes", wover=None))
    for g, mat in (("helper-upper-teeth", "Teeth"), ("helper-lower-teeth", "Teeth"), ("helper-tongue", "Tongue")):
        gi, GF = submesh(group_faces(g))
        GV = V[gi].copy()
        if mat == "Teeth":   # the helper teeth sit a little proud of the closed lips: set them 2.5 mm back and 4 % smaller
            c_ = GV.mean(0); GV = c_ + (GV - c_) * 0.96 + np.array([0, 0, -0.0025 * s_])
        parts.append(dict(name=g[7:], src=gi, P=GV, F=GF, col=np.tile(np.array([0.92, 0.9, 0.84] if mat == "Teeth" else [0.62, 0.32, 0.32]), (len(gi), 1)), mat=mat, wover=None))

    # shoes lofted round each foot
    for s in ("L", "R"):
        fh, ft = bhead(V, f"foot.{s}"), btail(V, f"foot.{s}")
        fwd = (bhead(V, f"toe3-1.{s}") - fh) * np.array([1, 0, 1]); fwd /= np.linalg.norm(fwd)
        lat = np.cross(fwd, [0, 1, 0]); lat /= np.linalg.norm(lat)
        sel = np.array([(d.startswith(("foot", "toe")) and d.endswith(s)) or (d.startswith("lowerleg02") and d.endswith(s) and BV[j][1] < fh[1] + 0.02 * s_) for j, d in enumerate(doms)])
        F_ = BV[sel] - fh; u = F_ @ fwd; l = F_ @ lat; y = BV[sel][:, 1]
        u0, u1 = u.min(), u.max(); bins = np.linspace(u0, u1, 20)
        def env(vals):
            out = np.array([vals[np.abs(u - b) < (u1 - u0) / 18].max() if (np.abs(u - b) < (u1 - u0) / 18).any() else 0.02 for b in bins])
            for _ in range(3): out = np.maximum(out, np.convolve(np.pad(out, 1, mode="edge"), [1 / 3] * 3, mode="valid"))
            return out
        lp, ln, tp = env(l), env(-l), env(y)
        R_, KU = 34, 20; sole = 0.012 * s_; collar = fh[1] - 0.005 * s_; margin = 0.005 * s_
        P_, Fs, C_ = [], [], []
        for i_ in range(R_):
            uu = u0 - 0.006 * s_ + (u1 + 0.018 * s_ - (u0 - 0.006 * s_)) * i_ / (R_ - 1); fr = (uu - u0) / (u1 - u0)
            a_ = np.interp(uu, bins, lp) + margin; b_ = np.interp(uu, bins, ln) + margin
            h = collar if fr < 0.42 else np.interp(uu, bins, tp) + margin
            kh = math.sqrt(max(0.0, 1 - max(0.0, (u0 + 0.025 * s_ - uu) / (0.031 * s_)) ** 2))
            tl = u1 - 0.025 * s_; tt = max(0.0, (uu - tl) / (u1 + 0.018 * s_ - tl)); kt = max(0.0, 1 - tt ** 3) ** (1 / 3)
            kk_ = max(0.05, min(kh, kt)); a_ *= kk_; b_ *= kk_
            ht = sole + (h - sole) * (0.3 + 0.7 * kk_)
            ring_ = []
            for q in range(KU + 1):
                ang = math.pi * q / KU; lx = -math.cos(ang); ly = math.sin(ang)
                lxe = math.copysign(abs(lx) ** 0.8, lx); lye = abs(ly) ** 0.8
                ring_.append((lxe * (a_ if lxe > 0 else b_), sole + lye * (ht - sole), "up", lye))
            for (ll, yy) in ((a_ + 0.002, sole), (a_, -0.002), (0, -0.002), (-b_, -0.002), (-b_ - 0.002, sole)): ring_.append((ll, yy, "sole", 0))
            for ll, yy, kind, lye in ring_:
                pnt = fh + fwd * uu + lat * ll; pnt[1] = yy
                P_.append(pnt); C_.append(np.array(S["shoes"]) * (0.45 if kind == "sole" else 1.0))
        Kr = len(ring_)
        for i_ in range(R_ - 1):
            fr = i_ / (R_ - 1)
            for q in range(Kr):
                q2 = (q + 1) % Kr
                if 0.06 < fr < 0.42 and q < KU and q2 <= KU and min(ring_[q][3], ring_[q2][3]) > 0.62: continue
                Fs.append([i_ * Kr + q, i_ * Kr + q2, (i_ + 1) * Kr + q2, (i_ + 1) * Kr + q])
        P_ = np.array(P_); P_ = np.vstack([P_, P_[:Kr].mean(0), P_[-Kr:].mean(0)]); c0, c1 = len(P_) - 2, len(P_) - 1
        for q in range(Kr): Fs.append([c0, (q + 1) % Kr, q]); Fs.append([c1, (R_ - 1) * Kr + q, (R_ - 1) * Kr + (q + 1) % Kr])
        C_ += [C_[0], C_[-1]]
        foot_pool = bi[np.where(sel)[0]]
        if not NUDE: parts.append(dict(name=f"shoe_{s}", src=nearest_src(P_, foot_pool), F=Fs, col=np.array(C_), mat="Shoes", wover=None, P=P_, shoe=True))

    # Skin that is hidden under the clothes or inside a shoe is removed - except a margin at every opening (collar,
    # sleeves, hem, waistband, trouser cuffs, shoe collar) - so it can never show through in any pose: a deep crouch
    # or a high kick squeezes skin and cloth differently.
    from mathutils.bvhtree import BVHTree as _BVH
    from mathutils.kdtree import KDTree as _KD
    from mathutils import Vector as _V
    cover = [p_ for p_ in parts if p_["mat"] in ("Top", "Bottom", "Shoes") and p_["name"] != "hair_tie"]
    if cover:
        CP = np.vstack([p_.get("P", V[p_["src"]]) for p_ in cover]); CF_, CB_, o_ = [], [], 0
        for p_ in cover:
            n_ = len(p_.get("P", p_["src"])); ec = {}
            for f in p_["F"]:
                q = [v + o_ for v in f]
                for k_ in range(1, len(q) - 1): CF_.append((q[0], q[k_], q[k_ + 1]))
                for a_, b_ in zip(q, q[1:] + q[:1]): e = (min(a_, b_), max(a_, b_)); ec[e] = ec.get(e, 0) + 1
            CB_ += [v for e, c in ec.items() if c == 1 for v in e]; o_ += n_
        cbv = _BVH.FromPolygons([_V(c) for c in CP], CF_, all_triangles=True)
        kd = _KD(len(CB_))
        for i_, v in enumerate(CB_): kd.insert(_V(CP[v]), i_)
        kd.balance()
        body = parts[0]; BVk = V[body["src"]]
        hidden = np.zeros(len(BVk), bool)
        # hidden = the cloth lies right over the skin: a ray out along the skin's normal meets it within 3 cm (a
        # nearest-point test misfires next to an opening - neck skin above a collar 'inside' the collar's edge)
        BNk = vnormals(V, [list(f) for f in group_faces("body")])[body["src"]]
        for j, pnt in enumerate(BVk):
            hit = cbv.ray_cast(_V(pnt), _V(BNk[j]), 0.03 * s_)
            if hit[0] is None: continue
            if kd.find(_V(pnt))[2] > 0.025 * s_: hidden[j] = True
        keepF2 = [f for f in body["F"] if not all(hidden[v] for v in f)]
        kb2, BF3 = submesh(keepF2)
        body.update(src=body["src"][kb2], F=BF3, col=body["col"][kb2])
        body["P"] = V[body["src"]]
        print(f"  hidden skin removed: body now {len(kb2)} vertices")

    # clothes take their skin weights from the body right under them (MakeHuman's helper suit has weights of its own that
    # differ a little from the body's - in a high kick or a deep crouch the skin then pokes through the cloth)
    BODY_ALL = BODY_IDX
    def nearest_body(Pc):
        out = np.zeros(len(Pc), int)
        for i0 in range(0, len(Pc), 400):
            d = np.linalg.norm(Pc[i0:i0 + 400, None, :] - V[BODY_ALL][None, :, :], axis=2); out[i0:i0 + 400] = BODY_ALL[np.argmin(d, axis=1)]
        return out
    for p_ in parts:
        if p_["mat"] in ("Top", "Bottom") and p_["name"] != "hair_tie":
            Pr = V[p_["src"]] if "src2" not in p_ else V[p_["src"]] * (1 - p_["t"])[:, None] + V[p_["src2"]] * p_["t"][:, None]
            p_["wsrc"] = nearest_body(Pr)
            # a sleeve follows the arm all round - under the arm too, where the skin nearest it (in MakeHuman's
            # arms-down rest) can be the side of the chest; otherwise the T-pose leaves a step at the sleeve's edge
            for sd_ in ("L", "R"):
                a, e = sh[sd_], el[sd_]; L_ = np.linalg.norm(e - a)
                ta = (Pr - a) @ (e - a) / L_ ** 2
                rad = np.linalg.norm((Pr - a) - ta[:, None] * (e - a), axis=1)
                on = (ta > 0.12) & (rad < 0.075 * s_) & (np.sign(Pr[:, 0]) == (1 if sd_ == "L" else -1))
                if on.any():
                    pool = BODY_ALL[np.array([dom(int(i)).startswith("upperarm") and np.sign(V[i][0]) == np.sign(a[0]) for i in BODY_ALL])]
                    d = np.linalg.norm(Pr[on][:, None, :] - V[pool][None, :, :], axis=2)
                    p_["wsrc"][on] = pool[np.argmin(d, axis=1)]

    # ---------- assemble one mesh (MakeHuman axes, metres, rest pose)
    P = np.vstack([p.get("P", V[p["src"]]) for p in parts])
    SRC = np.concatenate([p["src"] for p in parts])
    SRC2 = np.concatenate([p.get("src2", p["src"]) for p in parts])
    TT = np.concatenate([p.get("t", np.zeros(len(p["src"]))) for p in parts])
    def gather(D):   # a base-vertex quantity at every output vertex (cut vertices: between their two source vertices)
        return D[SRC] * (1 - TT)[:, None] + D[SRC2] * TT[:, None] if D.ndim == 2 else D[SRC] * (1 - TT) + D[SRC2] * TT
    COL = np.vstack([p["col"] for p in parts])
    F_all, MATS, off = [], [], 0
    MAT_NAMES = ["Skin", "Eyes", "Hair", "Top", "Bottom", "Shoes", "Teeth", "Tongue"]
    for p in parts:
        n = len(p.get("P", p["src"]))
        F_all += [[v + off for v in f] for f in p["F"]]; MATS += [MAT_NAMES.index(p["mat"])] * len(p["F"]); off += n
    def blend_rows(a, b, t):
        if t <= 0 or a is b: return a
        r = {}
        for k, w in a.items(): r[k] = r.get(k, 0) + w * (1 - t)
        for k, w in b.items(): r[k] = r.get(k, 0) + w * t
        return r
    WSRC = np.concatenate([p.get("wsrc", np.full(len(p["src"]), -1)) for p in parts])
    ROWS = [WROWS[w_] if w_ >= 0 else blend_rows(WROWS[i], WROWS[j], t) for i, j, t, w_ in zip(SRC, SRC2, TT, WSRC)]
    # Cloth is stiffer than skin: its weights are smoothed across the garment, so neighbouring cloth vertices that
    # took weights from different bones (hip vs thigh at the hem, chest vs arm at the armpit) move together - no
    # scalloped hem when the legs swing, no skin-like creases over the chest.
    o_ = 0
    for p_ in parts:
        n_ = len(p_.get("P", p_["src"]))
        if p_["mat"] in ("Top", "Bottom") and p_["name"] != "hair_tie":
            nb_ = [set() for _ in range(n_)]
            for f in p_["F"]:
                for a_, b_ in zip(f, f[1:] + f[:1]): nb_[a_].add(b_); nb_[b_].add(a_)
            rows_ = [dict(ROWS[o_ + i]) for i in range(n_)]
            for _ in range(6 if p_["name"] == "top" else 3):
                new_ = []
                for i in range(n_):
                    r = {k: 0.5 * w for k, w in rows_[i].items()}
                    if nb_[i]:
                        c = 0.5 / len(nb_[i])
                        for j in nb_[i]:
                            for k, w in rows_[j].items(): r[k] = r.get(k, 0) + c * w
                    else: r = rows_[i]
                    new_.append(r)
                rows_ = new_
            for i in range(n_):
                r = {k: w for k, w in rows_[i].items() if w > 0.01}; z = sum(r.values())
                ROWS[o_ + i] = {k: w / z for k, w in r.items()}
        o_ += n_
    LIPW = np.zeros(NV)
    for b in BONES:
        if b.startswith("oris"):
            for i, w in WTS.get(b, []): LIPW[i] += w
    LIP = sstep(0.6, 0.95, gather(LIPW)) * 0.8    # only the lips themselves (the oris muscles' core), not the skin round them
    WOVER = []
    for p in parts:
        WOVER += [p["wover"]] * len(p.get("P", p["src"]))
    P_REST = P.copy()
    print(f"  mesh {len(P)} verts, {len(F_all)} faces")

    # ---------- blendshape deltas (rest pose, MakeHuman axes, metres)
    SHAPES = []   # (key, delta n x 3, kind, label, group)
    joint_names_used = sorted({h[2][0] for h in HUM} | {h[3][0] for h in HUM})
    def joint_delta_from_dense(D):    # how a dense base-vertex delta moves the joints the humanoid bones are built on
        out = {}
        for b in joint_names_used:
            for end in ("head", "tail"):
                j = SKEL["bones"][b][end]; out[j] = D[JV[j]].mean(0)
        return out
    JDELTA = {}
    for f in FEATURES:
        D = np.zeros_like(V0)
        for t in f["targets"]:
            idx, d = load_target(t); D[idx] += d
        D *= dscale
        dl = gather(D)
        if np.abs(dl).max() < 2e-4: continue
        SHAPES.append((f["key"], dl, "feature", f["label"], f["group"])); JDELTA[f["key"]] = joint_delta_from_dense(D)
    for comp, lab in (("weight", "Weight"), ("muscle", "Muscle"), ("cupsize", "Breast size")):
        for sign, nm in ((1, "incr"), (-1, "decr")):
            p2 = dict(params); p2[comp] = float(np.clip(params[comp] + 0.5 * sign, 0, 1))
            if abs(p2[comp] - params[comp]) < 1e-6: continue
            D = (morph(p2, extras) - Vraw) * dscale
            if np.abs(gather(D)).max() < 2e-4: continue      # (breast size does nothing on a male body)
            key = f"BODY_{'breast-size' if comp == 'cupsize' else comp}-{nm}"
            SHAPES.append((key, gather(D), "feature", f"{lab} {'+' if sign > 0 else '-'}", "body|weight and muscle" if comp != "cupsize" else "gender|breast")); JDELTA[key] = joint_delta_from_dense(D)
    # expression units: MakeHuman's face pose units skinned with its own face bones
    PU = {}
    for fi, pu in enumerate(PU_NAMES):
        if fi == 0: continue
        rots = poseunit_rots(fi)
        if not rots: continue
        Sm = fk(V, rots)
        # every vertex takes its source vertex's motion (cloth, hair and shoes sit on the skin they come from)
        U = np.unique(np.concatenate([SRC, SRC2]))
        Dfull = np.zeros_like(V); Dfull[U] = skin_points(V[U], [WROWS[i] for i in U], Sm) - V[U]
        D = gather(Dfull)
        if np.abs(D).max() < 1e-5: continue
        PU[pu] = D
        SHAPES.append((f"EXPR_{pu}", D, "expression", pu, "expression|unit"))
    for cname, mix in COMBOS.items():
        D = sum(PU[k] * w for k, w in mix.items() if k in PU)
        SHAPES.append((f"EXPR_{cname}", D, "expression", cname, "expression|ready-made"))
    print(f"  {len(SHAPES)} blendshapes ({sum(1 for s in SHAPES if s[2] == 'feature')} features, {sum(1 for s in SHAPES if s[2] == 'expression')} expressions)")

    # ---------- T-pose bind: arms out level, elbows and wrists straight (Mixamo / Unity Humanoid convention)
    # A real arm does not rise to horizontal at the shoulder joint alone: past ~30 deg the shoulder girdle turns with
    # it (scapulohumeral rhythm - of the first 90 deg, ~60 at the glenohumeral joint and ~30 by the scapula, about
    # half of that by the clavicle lifting at the sternoclavicular joint), so in a T-pose the collarbones are raised
    # ~15 deg above their arms-down position. The bind pose does the same. Animations made on T-pose skeletons lower
    # the collarbones as the arms come down; with a level-collarbone bind that drop came on top of an already-low
    # collarbone and the shoulders sagged into a steep slope.
    def clav_elev(theta):   # clavicle elevation (deg) for humerothoracic elevation theta (deg)
        return 15.0 * float(np.clip((theta - 30.0) / 60.0, 0.0, 1.0))
    rots = {}
    for s in ("L", "R"):
        sx = 1 if s == "L" else -1
        u = bhead(V, f"lowerarm01.{s}") - bhead(V, f"upperarm01.{s}")
        f_ = bhead(V, f"wrist.{s}") - bhead(V, f"lowerarm01.{s}")
        h_ = bhead(V, f"finger3-1.{s}") - bhead(V, f"wrist.{s}")
        theta0 = math.degrees(math.acos(np.clip(-u[1] / np.linalg.norm(u), -1, 1)))   # MakeHuman's rest arm, from hanging
        lift = math.radians(clav_elev(90.0) - clav_elev(theta0)) * sx                  # about +Z (forward): lateral end up
        c_, s2 = math.cos(lift), math.sin(lift)
        Rc = np.array([[c_, -s2, 0], [s2, c_, 0], [0, 0, 1.0]])
        rots[f"clavicle.{s}"] = Rc
        if s == "L": print(f"  T-pose: rest arm {theta0:.0f} deg from hanging; collarbones raised {math.degrees(abs(lift)):.1f} deg")
        rots[f"upperarm01.{s}"] = rot_between(u, Rc.T @ np.array([sx, 0, 0.0]))
        rots[f"lowerarm01.{s}"] = rot_between(f_, u)
        rots[f"wrist.{s}"] = rot_between(h_, f_)
    ST = fk(V, rots)
    ROWS_T = []
    for r, wo in zip(ROWS, WOVER):
        if wo is None: ROWS_T.append(r)
        else:   # parts bound wholly to one bone keep that for the pose too
            ROWS_T.append({BI["head"]: 1.0} if wo == "Head" else {BI[f"foot.{'L' if wo.startswith('Left') else 'R'}"]: 1.0})
    PT = skin_points(P, ROWS_T, ST)
    LT = skin_linear(ROWS_T, ST)
    SHAPES = [(k, np.einsum("nij,nj->ni", LT, d), kind, lab, grp) for k, d, kind, lab, grp in SHAPES]
    # joints in the T-pose (head of each MakeHuman bone moves with its parent, tail with the bone)
    def posed_joint(b, end):
        p = jpos(V, SKEL["bones"][b][end]); m = ST[b] if end == "tail" else (ST[PARENT[b]] if PARENT[b] else np.eye(4))
        return m[:3, :3] @ p + m[:3, 3], m[:3, :3]

    # ---------- Blender objects
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    for m in list(bpy.data.meshes): bpy.data.meshes.remove(m)
    for a in list(bpy.data.armatures): bpy.data.armatures.remove(a)
    for mt in list(bpy.data.materials): bpy.data.materials.remove(mt)
    for im in list(bpy.data.images): bpy.data.images.remove(im)
    coll = bpy.context.scene.collection
    def gb(p): return G2B @ p
    PB = (G2B @ PT.T).T
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in PB], [], [tuple(f) for f in F_all]); me.update()
    me.polygons.foreach_set("material_index", MATS)
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    ob = bpy.data.objects.new(name, me); coll.objects.link(ob)
    ca = me.color_attributes.new("Col", 'BYTE_COLOR', 'POINT')
    for i, c in enumerate(COL): ca.data[i].color = (c[0], c[1], c[2], 1.0)

    # armature
    arm = bpy.data.armatures.new(f"{name}_skeleton"); rig = bpy.data.objects.new(f"{name}_rig", arm); coll.objects.link(rig)
    bpy.context.view_layer.objects.active = rig; rig.select_set(True)
    bpy.ops.object.mode_set(mode='EDIT')
    JREST = {}
    for hn, par, (hb, he), (tb, te) in HUM:
        e = arm.edit_bones.new(PFX + hn)
        hp, _ = posed_joint(hb, he); tp_, _ = posed_joint(tb, te)
        if hn in ("Hips",):
            hp = (posed_joint("upperleg01.L", "head")[0] + posed_joint("upperleg01.R", "head")[0]) / 2 * np.array([0, 1, 1]) + np.array([0, 0.02 * s_, 0])
        if np.linalg.norm(tp_ - hp) < 0.01 * s_: tp_ = hp + np.array([0, 0.03 * s_, 0])
        e.head = Vector(gb(hp)); e.tail = Vector(gb(tp_)); JREST[hn] = (gb(hp).tolist(), gb(tp_).tolist())
        if par: e.parent = arm.edit_bones[PFX + par]; e.use_connect = False
    # end bones (Mixamo has them; retargeters use them for lengths)
    for endn, par, src in (("HeadTop_End", "Head", ("head", "tail")),):
        e = arm.edit_bones.new(PFX + endn); hp, _ = posed_joint(*src)
        e.head = Vector(gb(hp)); e.tail = Vector(gb(hp + np.array([0, 0.05 * s_, 0]))); e.parent = arm.edit_bones[PFX + par]
    # bone rolls: arms / fingers roll so their local Z points forward-up consistently; legs and spine face forward
    for e in arm.edit_bones:
        if "Hand" in e.name or "Arm" in e.name or "Shoulder" in e.name: e.align_roll(Vector((0, 0, 1)))
        else: e.align_roll(Vector((0, -1, 0)))
    bpy.ops.object.mode_set(mode='OBJECT')
    # elbows and knees are hinges: in the .blend they can only bend the way real ones do (Limit Rotation). Which local
    # axis and sign bends each one forward (elbow: the hand comes forward; knee: the foot goes back) is found by
    # trying it, not assumed.
    def hinge_limits(bone, child_tip_bone, want_dir, lo, hi):
        pb = rig.pose.bones[PFX + bone]
        pb.rotation_mode = 'XYZ'
        tip0 = (rig.matrix_world @ rig.pose.bones[PFX + child_tip_bone].head).copy() if child_tip_bone else None
        best = None
        for ax in range(3):
            for sgn in (1, -1):
                pb.rotation_euler = (0, 0, 0); r = [0, 0, 0]; r[ax] = sgn * math.radians(40); pb.rotation_euler = r
                bpy.context.view_layer.update()
                tip = rig.matrix_world @ (rig.pose.bones[PFX + child_tip_bone].head if child_tip_bone else pb.tail)
                head = rig.matrix_world @ pb.head
                d = (tip - head).normalized()
                score = d.dot(Vector(want_dir))
                if best is None or score > best[0]: best = (score, ax, sgn)
        pb.rotation_euler = (0, 0, 0); bpy.context.view_layer.update()
        _, ax, sgn = best
        c = pb.constraints.new('LIMIT_ROTATION'); c.owner_space = 'LOCAL'; c.name = "Hinge (anatomical range)"
        rng = {0: (lo, hi)}; lims = [(-5, 5), (-90, 90), (-5, 5)]   # twist (Y) left fairly free
        for a in range(3):
            l, h = lims[a] if a != ax else ((math.radians(lo), math.radians(hi)) if sgn > 0 else (math.radians(-hi), math.radians(-lo)))
            if a != ax: l, h = math.radians(l), math.radians(h)
            setattr(c, f"use_limit_{'xyz'[a]}", True); setattr(c, f"min_{'xyz'[a]}", l); setattr(c, f"max_{'xyz'[a]}", h)
        return ax, sgn
    for sd in ("Left", "Right"):
        hinge_limits(f"{sd}ForeArm", f"{sd}Hand", (0, -1, 0), -5, 160)   # flexion brings the hand forward (-Y)
        hinge_limits(f"{sd}Leg", f"{sd}Foot", (0, 1, -0.6), -3, 160)      # flexion takes the foot back (+Y)
    ob.parent = rig
    am = ob.modifiers.new("Armature", 'ARMATURE'); am.object = rig
    # skin weights: MakeHuman bones -> humanoid bones, at most 4 influences, normalised
    HW = np.zeros((len(P), len(HUM_NAMES)))
    for i, (r, wo) in enumerate(zip(ROWS, WOVER)):
        if wo is not None: HW[i, HI[wo]] = 1.0; continue
        for b, w in r.items(): HW[i, MH2HUM[b]] += w
    for i in range(len(HW)):
        row = HW[i]
        if (row > 0).sum() > 4:
            keep = np.argsort(row)[-4:]; m = np.zeros_like(row); m[keep] = row[keep]; row = m
        HW[i] = row / max(row.sum(), 1e-9)
    groups = {n: ob.vertex_groups.new(name=PFX + n) for n in HUM_NAMES}
    for j, n in enumerate(HUM_NAMES):
        idx = np.where(HW[:, j] > 1e-4)[0]
        for i in idx: groups[n].add([int(i)], float(HW[i, j]), 'REPLACE')

    # shape keys
    ob.shape_key_add(name="Basis", from_mix=False)
    for k, d, kind, lab, grp in SHAPES:
        sk = ob.shape_key_add(name=k, from_mix=False)
        co = (PB + (G2B @ d.T).T).ravel()
        sk.data.foreach_set("co", co)
        sk.slider_min = 0.0; sk.slider_max = 1.0

    # ---------- UVs + texture (skin and eyes baked from the vertex colours), plain recolourable materials
    bpy.ops.object.select_all(action='DESELECT'); ob.select_set(True); bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(66), island_margin=0.003)
    bpy.ops.object.mode_set(mode='OBJECT')
    TEX = 2048
    me.calc_loop_triangles()
    UV = np.zeros(len(me.loops) * 2); me.uv_layers.active.data.foreach_get("uv", UV); UV = UV.reshape(-1, 2) * (TEX - 1)
    LV = np.zeros(len(me.loops), np.int64); me.loops.foreach_get("vertex_index", LV)
    TL = np.zeros(len(me.loop_triangles) * 3, np.int64); me.loop_triangles.foreach_get("loops", TL); TL = TL.reshape(-1, 3)
    TPOLY = np.zeros(len(me.loop_triangles), np.int64); me.loop_triangles.foreach_get("polygon_index", TPOLY)
    MATS_A = np.array(MATS)
    buf = np.zeros((TEX, TEX, 3), np.float32); cov_ = np.zeros((TEX, TEX), bool)
    # every texel is shaded from its own point on the body (not from the coarse vertex colours): brows with soft edges,
    # a clean hairline under the hair's edge, lips, and a round iris and pupil
    skin_c = np.array(S["skin"]); brow_c = np.array([0.07, 0.055, 0.045]); hair_c = hcol
    lip_c = skin_c * np.array([0.86, 0.68, 0.68])
    eyes_ = {"L": eyeL, "R": eyeR}
    eye_c = {s: V[parts[[p["name"] for p in parts].index(f"eye_{s}")]["src"]].mean(0) for s in ("L", "R")}
    def shade(mat, X3, lipw):
        if mat == 1:   # eyes
            out = np.tile(np.array([0.93, 0.91, 0.88]), (len(X3), 1))
            for s in ("L", "R"):
                eh, et = eyes_[s]; fwd = (et - eh) / np.linalg.norm(et - eh)
                d = X3 - eye_c[s]; dn = np.linalg.norm(d, axis=1) + 1e-12
                ang = np.arccos(np.clip((d @ fwd) / dn, -1, 1)); mine = (np.sign(X3[:, 0]) == np.sign(eye_c[s][0]))
                iris = 1 - sstep(0.40, 0.46, ang); pupil = 1 - sstep(0.16, 0.20, ang)
                c = out * (1 - iris[:, None]) + np.array([0.20, 0.11, 0.06]) * iris[:, None]
                c = c * (1 - pupil[:, None]) + np.array([0.02, 0.02, 0.02]) * pupil[:, None]
                out[mine] = c[mine]
            return out
        out = np.tile(skin_c, (len(X3), 1))
        out = out * (1 - lipw[:, None]) + lip_c * lipw[:, None]
        for s in ("L", "R"):
            eh, _ = eyes_[s]; rel = X3 - eh; ax = np.abs(rel[:, 0]); y = rel[:, 1]
            t = np.clip(ax / (0.035 * s_), 0, 1)
            arc = 0.020 * s_ + 0.004 * np.sin(np.pi * t) - 0.003 * s_ * t * t
            half = (0.0042 - 0.0022 * t) * s_
            m = (1 - sstep(half * 0.6, half, np.abs(y - arc))) * (1 - sstep(0.026 * s_, 0.032 * s_, ax)) * (np.sign(rel[:, 0]) == np.sign(eh[0])) * (rel[:, 2] > 0.0)
            out = out * (1 - m[:, None] * 0.92) + brow_c * (m[:, None] * 0.92)
        near_head = np.linalg.norm(X3 - hc, axis=1) < 0.16 * s_
        hm_ = scalp_mask(X3) * near_head * (X3[:, 1] > eye_y - 0.06 * s_)
        out = out * (1 - hm_[:, None]) + hair_c * hm_[:, None]
        return out
    for tri, pi in zip(TL, TPOLY):
        mat = MATS_A[pi]
        if mat not in (0, 1): continue
        Pt = UV[tri]; Xt = P_REST[LV[tri]]; Lt = LIP[LV[tri]]
        x0, y0 = np.floor(Pt.min(0)).astype(int); x1, y1 = np.ceil(Pt.max(0)).astype(int)
        xs, ys = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
        px = np.stack([xs.ravel() + 0.5, ys.ravel() + 0.5], 1)
        v0, v1 = Pt[1] - Pt[0], Pt[2] - Pt[0]; den = v0[0] * v1[1] - v1[0] * v0[1]
        if abs(den) < 1e-9: continue
        dd = px - Pt[0]
        b1 = (dd[:, 0] * v1[1] - v1[0] * dd[:, 1]) / den; b2 = (v0[0] * dd[:, 1] - dd[:, 0] * v0[1]) / den; b0 = 1 - b1 - b2
        inside = (b0 >= -0.02) & (b1 >= -0.02) & (b2 >= -0.02)
        if not inside.any():
            # a triangle smaller than a texel still owns the texels under its corners (otherwise they are filled
            # from whatever island lies next to them in the atlas - a dark patch of hair or brow colour on the skin)
            B = np.eye(3); X3 = B @ Xt; c = shade(mat, X3, B @ Lt)
            X = np.clip(np.floor(Pt[:, 0]).astype(int), 0, TEX - 1); Y = np.clip(np.floor(Pt[:, 1]).astype(int), 0, TEX - 1)
            buf[Y, X] = c; cov_[Y, X] = True
            continue
        B = np.stack([b0[inside], b1[inside], b2[inside]], 1)
        X3 = B @ Xt; lw = B @ Lt
        c = shade(mat, X3, lw)
        X = np.clip(xs.ravel()[inside], 0, TEX - 1); Y = np.clip(ys.ravel()[inside], 0, TEX - 1)
        buf[Y, X] = c; cov_[Y, X] = True
    for _ in range(8):
        grow = ~cov_; acc = np.zeros_like(buf); cnt = np.zeros((TEX, TEX), np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            shf = np.roll(np.roll(cov_, dy, 0), dx, 1); acc += np.roll(np.roll(buf, dy, 0), dx, 1) * shf[..., None]; cnt += shf
        fill = grow & (cnt > 0); buf[fill] = acc[fill] / cnt[fill][:, None]; cov_ |= fill
    buf[~cov_] = np.array(S["skin"])
    lin = np.where(buf <= 0.04045, buf / 12.92, ((buf + 0.055) / 1.055) ** 2.4)   # vertex colours are sRGB values
    img = bpy.data.images.new(f"{name}_albedo", TEX, TEX)
    img.pixels.foreach_set(np.concatenate([buf, np.ones((TEX, TEX, 1), np.float32)], 2).ravel())
    cdir = os.path.join(OUT, name); os.makedirs(cdir, exist_ok=True)
    tex_path = os.path.abspath(os.path.join(cdir, f"{name}_albedo.png"))
    img.filepath_raw = tex_path; img.file_format = 'PNG'; img.save()
    flat = {"Hair": hcol, "Top": S["top"], "Bottom": S["pants"], "Shoes": S["shoes"], "Teeth": [0.92, 0.9, 0.84], "Tongue": [0.62, 0.32, 0.32]}
    def srgb2lin(c): c = np.array(c, float); return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
    for mn in MAT_NAMES:
        mt = bpy.data.materials.new(mn); mt.use_nodes = True
        nt = mt.node_tree; bsdf = nt.nodes.get("Principled BSDF")
        if mn in ("Skin", "Eyes"):
            tx = nt.nodes.new("ShaderNodeTexImage"); tx.image = img
            nt.links.new(tx.outputs["Color"], bsdf.inputs["Base Color"])
        else:
            c = srgb2lin(flat[mn]); bsdf.inputs["Base Color"].default_value = (c[0], c[1], c[2], 1.0)
        bsdf.inputs["Roughness"].default_value = {"Eyes": 0.15, "Teeth": 0.35, "Tongue": 0.4, "Hair": 0.55, "Skin": 0.6}.get(mn, 0.8)
        if mn == "Shoes": bsdf.inputs["Roughness"].default_value = 0.5
        me.materials.append(mt)
    ob["kit_source"] = "MakeHuman hm08 (CC0) - LAST BELL character kit"
    rig["kit_character"] = name

    # ---------- joints file: rest joints and per-blendshape joint motion (for re-fitting bones to body morphs)
    jdel = {}
    for k, jd in JDELTA.items():
        moves = {}
        for hn, par, (hb, he), (tb, te) in HUM:
            if hn in ("Hips",):
                dh = (jd[SKEL["bones"]["upperleg01.L"]["head"]] + jd[SKEL["bones"]["upperleg01.R"]["head"]]) / 2 * np.array([0, 1, 1])
            else: dh = jd[SKEL["bones"][hb][he]]
            dt = jd[SKEL["bones"][tb][te]]
            _, Rh = posed_joint(hb, he); _, Rt = posed_joint(tb, te)
            dh = G2B @ (Rh @ dh); dt = G2B @ (Rt @ dt)
            if max(np.abs(dh).max(), np.abs(dt).max()) > 5e-4: moves[hn] = [np.round(dh, 5).tolist(), np.round(dt, 5).tolist()]
        if moves: jdel[k] = moves
    json.dump({"character": name, "bone_prefix": PFX, "rest": {k: [np.round(v[0], 5).tolist(), np.round(v[1], 5).tolist()] for k, v in JREST.items()},
               "blendshape_joint_motion": jdel}, open(os.path.join(cdir, f"{name}_joints.json"), "w"))

    # ---------- exports
    bpy.ops.object.select_all(action='DESELECT'); ob.select_set(True); rig.select_set(True); bpy.context.view_layer.objects.active = rig
    bpy.ops.export_scene.gltf(filepath=os.path.abspath(os.path.join(cdir, f"{name}.glb")), export_format='GLB', use_selection=True,
                              export_skins=True, export_morph=True, export_morph_normal=False, export_try_sparse_sk=True,
                              export_animations=False, export_apply=False, export_yup=True, export_colors=False)
    bpy.ops.export_scene.fbx(filepath=os.path.abspath(os.path.join(cdir, f"{name}.fbx")), use_selection=True,
                             object_types={'ARMATURE', 'MESH'}, add_leaf_bones=False, primary_bone_axis='Y', secondary_bone_axis='X',
                             bake_anim=False, path_mode='COPY', embed_textures=True, use_mesh_modifiers=False,
                             mesh_smooth_type='FACE', apply_scale_options='FBX_SCALE_ALL', use_armature_deform_only=True)
    if not NO_BLEND:
        img.pack()
        bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(os.path.join(cdir, f"{name}.blend")), compress=True)
    # catalogue: every blendshape any character has (breast size exists only on female bodies)
    if catalogue_out is None: catalogue_out = {}
    for k, d, kind, lab, grp in SHAPES:
        e = catalogue_out.setdefault(k, {"key": k, "kind": kind, "label": lab, "group": grp, "characters": []}); e["characters"].append(name)
    json.dump({"blendshapes": list(catalogue_out.values()), "expressions_ready_made": COMBOS,
               "bones": [PFX + n for n in HUM_NAMES] + [PFX + "HeadTop_End"]}, open(os.path.join(OUT, "features.json"), "w"), indent=1)
    print(f"  written {cdir}: " + ", ".join(f"{f} {os.path.getsize(os.path.join(cdir, f)) // 1024} KB" for f in sorted(os.listdir(cdir))))
print("DONE")
