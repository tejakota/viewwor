"""
LAST BELL - sample character models: man, woman, boy, girl and two young kids (Blender 4.x, headless)

    blender -b --disable-autoexec --python tools/blender/build_samples.py -- tools/blender/makehuman tools/blender/samples

Source data (CC0): the MakeHuman II hm08 base mesh, its macro morph targets (gender x age x muscle x weight x
height x proportions x breast), its default skeleton joints and its default skin weights. The MakeHuman project
released these assets as CC0 and claims nothing over output made with them (data/licenses/makehuman_license.txt).

Each sample is morphed exactly the way MakeHuman combines its macro targets (multilinear weights per component,
see macro.json / core/target.py in MakeHuman II), set to a real age, then scaled to a measured mean height:

    sample      sex     age   height   source of the height
    man         male    30    164.9    NCD-RisC: Indian men born 1996 (mean adult height)
    woman       female  30    152.6    NCD-RisC: Indian women born 1996
    boy         male    14    160.6    IAP-2015-based Indian growth reference, boys at 14 y
    girl        female  12    148.7    IAP-2015-based Indian growth reference, girls at 12 y
    kid_boy     male     6    114.6    IAP-2015-based Indian growth reference, boys at 6 y
    kid_girl    female   6    113.3    IAP-2015-based Indian growth reference, girls at 6 y

MakeHuman's age slider maps 0..0.5 linearly to 1..25 years and 0.5..1 to 25..90 years (apps/human.py,
MIN_AGE 1 / MID_AGE 25 / MAX_AGE 90). Ancestry is left at MakeHuman's neutral default (1/3 each of its three
phenotype sets) - MakeHuman has no South Asian set, so nothing more specific can be honestly claimed.

Every model is dressed (top + trousers or skirt, shoes), has hair, brows and eyes, and is rigged with a generated
Rigify rig whose deform bones carry MakeHuman's own skin weights. Output per model: <name>.blend and <name>.glb,
plus a line-up render.
"""
import bpy, bmesh, json, math, os, sys
import numpy as np
from mathutils import Vector, Matrix

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
DATA = argv[0] if len(argv) > 0 else "makehuman"
OUT = argv[1] if len(argv) > 1 else "samples"
os.makedirs(OUT, exist_ok=True)

def years_to_age(y):
    return (y - 1) / 48.0 if y < 25 else 0.5 + (y - 25) / 130.0

SAMPLES = [
    dict(name="man", gender=1.0, years=30, height=1.649, hair="short", bottom="trousers",
         skin=(0.55, 0.36, 0.25), top=(0.20, 0.33, 0.52), pants=(0.16, 0.15, 0.16), shoes=(0.12, 0.08, 0.06)),
    dict(name="woman", gender=0.0, years=30, height=1.526, hair="bun", bottom="trousers",
         skin=(0.60, 0.40, 0.29), top=(0.62, 0.15, 0.24), pants=(0.12, 0.14, 0.25), shoes=(0.45, 0.30, 0.20)),
    dict(name="boy", gender=1.0, years=14, height=1.606, hair="short", bottom="trousers",
         skin=(0.53, 0.35, 0.24), top=(0.90, 0.90, 0.92), pants=(0.10, 0.15, 0.30), shoes=(0.06, 0.06, 0.07)),
    dict(name="girl", gender=0.0, years=12, height=1.487, hair="ponytail", bottom="skirt",
         skin=(0.58, 0.39, 0.27), top=(0.90, 0.90, 0.92), pants=(0.10, 0.15, 0.30), shoes=(0.06, 0.06, 0.07)),
    dict(name="kid_boy", gender=1.0, years=6, height=1.146, hair="short", bottom="trousers",
         skin=(0.56, 0.37, 0.26), top=(0.95, 0.70, 0.15), pants=(0.25, 0.30, 0.45), shoes=(0.80, 0.20, 0.15)),
    dict(name="kid_girl", gender=0.0, years=6, height=1.133, hair="ponytail", bottom="skirt",
         skin=(0.59, 0.40, 0.28), top=(0.45, 0.75, 0.55), pants=(0.55, 0.25, 0.55), shoes=(0.85, 0.85, 0.88)),
]

# ------------------------------------------------------------------ base mesh
V0 = []; FACES = []
cur = None
for line in open(os.path.join(DATA, "base", "hm08", "base.obj")):
    if line.startswith("v "): V0.append([float(x) for x in line.split()[1:4]])
    elif line.startswith("g "): cur = line.split()[1]
    elif line.startswith("f "): FACES.append((cur, [int(t.split("/")[0]) - 1 for t in line.split()[1:]]))
V0 = np.array(V0)
def group_faces(*names): return [f for g, f in FACES if g in names]
print("BASE", len(V0), "verts", len(FACES), "faces")

# ------------------------------------------------------------------ MakeHuman macro morphing
MACRO = json.load(open(os.path.join(DATA, "target", "hm08", "macro.json")))
COMP = MACRO["components"]
LINK = {}
for md in MACRO["macrodef"]:
    for t in md["targets"]:
        LINK[(md["folder"], t["name"])] = t["t"]
_tcache = {}
USED = set()
def load_target(folder, name):
    key = (folder, name)
    if key not in _tcache:
        path = os.path.join(DATA, "target", "hm08", folder, name + ".target")
        idx, d = [], []
        for line in open(path):
            if not line.strip() or line.startswith("#"): continue
            p = line.split(); idx.append(int(p[0])); d.append([float(p[1]), float(p[2]), float(p[3])])
        _tcache[key] = (np.array(idx), np.array(d))
        USED.add(os.path.join("target", "hm08", folder, name + ".target"))
    return _tcache[key]

def comp_weights(comp, value):
    c = COMP[comp]
    if "steps" not in c:   # phenotype: barycentric
        return [(v, w) for v, w in zip(c["values"], value) if w > 0.001]
    st = c["steps"]; vals = c["values"]
    for i in range(len(st) - 1):
        if value <= st[i + 1]:
            k = (value - st[i]) / (st[i + 1] - st[i])
            out = []
            if k < 0.999: out.append((vals[i], 1 - k))
            if k > 0.001: out.append((vals[i + 1], k))
            return out
    return [(vals[-1], 1.0)]

def morph(params, extras=None):
    V = V0.copy()
    for (folder, name), w in (extras or {}).items():
        if w:
            idx, d = load_target(folder, name)
            V[idx] += d * w
    for md in MACRO["macrodef"]:
        lists = [comp_weights(c, params[c]) for c in md["comp"]]
        combos = [("", 1.0)]
        for L in lists:
            combos = [(n + "-" + v if n else v, f * w) for n, f in combos for v, w in L]
        acc = {}
        for n, f in combos:
            if f <= 0.01: continue
            t = LINK.get((md["folder"], n))
            if t: acc[t] = acc.get(t, 0) + f
        for t, f in acc.items():
            idx, d = load_target(md["folder"], t)
            V[idx] += d * f
    return V

# ------------------------------------------------------------------ skeleton + weights (MakeHuman default rig)
SKEL = json.load(open(os.path.join(DATA, "rigs", "hm08", "default.mhskel")))
WTS = json.load(open(os.path.join(DATA, "rigs", "hm08", "default_weights.mhw")))["weights"]
def joint(V, name): return V[SKEL["joints"][name]].mean(0)
def bone_ht(V, b):
    return joint(V, SKEL["bones"][b]["head"]), joint(V, SKEL["bones"][b]["tail"])

def mh2def(b):
    """MakeHuman bone -> Rigify deform bone."""
    side = b[-2:] if b.endswith((".L", ".R")) else ""
    base = b[:-2] if side else b
    m = {"root": "spine", "spine05": "spine", "spine04": "spine.001", "spine03": "spine.002", "spine02": "spine.003",
         "spine01": "spine.003", "neck01": "spine.004", "neck02": "spine.004", "neck03": "spine.005", "head": "spine.006"}
    if base in m: return "DEF-" + m[base]
    if base == "pelvis": return "DEF-spine"
    if base in ("breast",): return "DEF-spine.003"
    if base in ("clavicle", "shoulder01"): return f"DEF-shoulder{side}"
    if base.startswith("upperarm"): return f"DEF-upper_arm{side}"
    if base.startswith("lowerarm"): return f"DEF-forearm{side}"
    if base in ("wrist",) or base.startswith("metacarpal"): return f"DEF-hand{side}"
    if base.startswith("finger"):
        f, j = base[6:].split("-")
        names = {"1": "thumb", "2": "f_index", "3": "f_middle", "4": "f_ring", "5": "f_pinky"}
        return f"DEF-{names[f]}.0{j}{side}"
    if base.startswith("upperleg"): return f"DEF-thigh{side}"
    if base.startswith("lowerleg"): return f"DEF-shin{side}"
    if base == "foot": return f"DEF-foot{side}"
    if base.startswith("toe"): return f"DEF-toe{side}"
    return "DEF-spine.006"   # face, jaw, eyes, tongue -> head

W_BY_VERT = {}
for b, lst in WTS.items():
    d = mh2def(b)
    for i, w in lst:
        W_BY_VERT.setdefault(i, {}); W_BY_VERT[i][d] = W_BY_VERT[i].get(d, 0) + w
DOM = {}
for b, lst in WTS.items():
    for i, w in lst:
        if w > DOM.get(i, ("", 0))[1]: DOM[i] = (b, w)
def dom(i): return DOM.get(i, ("", 0))[0]

# ------------------------------------------------------------------ helpers
def sstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)

def make_object(name, V, F, colors, vweights, coll):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in V], [], [tuple(f) for f in F])
    me.update()
    for p in me.polygons: p.use_smooth = True
    ob = bpy.data.objects.new(name, me); coll.objects.link(ob)
    col = me.color_attributes.new("Col", 'BYTE_COLOR', 'POINT')
    for i, c in enumerate(colors): col.data[i].color = (c[0], c[1], c[2], 1.0)
    groups = {}
    for i, wd in enumerate(vweights):
        for g, w in wd.items():
            if g not in groups: groups[g] = ob.vertex_groups.new(name=g)
            groups[g].add([i], w, 'REPLACE')
    return ob

def submesh(V, faces, keep_face=None):
    used = sorted({v for f in faces for v in f if True})
    if keep_face is not None:
        faces = [f for f in faces if keep_face(f)]
        used = sorted({v for f in faces for v in f})
    remap = {o: n for n, o in enumerate(used)}
    return np.array(used), V[used], [[remap[v] for v in f] for f in faces]

def vnormals(V, F):
    N = np.zeros_like(V)
    for f in F:
        p = V[f]; n = np.cross(p[1] - p[0], p[2] - p[0]) + (np.cross(p[2] - p[0], p[3] - p[0]) if len(f) > 3 else 0)
        N[f] += n
    return N / (np.linalg.norm(N, axis=1, keepdims=True) + 1e-12)

def laplace(V, F, it, fac=0.5, mask=None):
    E = set()
    for f in F:
        for a, b in zip(f, f[1:] + f[:1]): E.add((min(a, b), max(a, b)))
    E = np.array(sorted(E))
    for _ in range(it):
        s = np.zeros_like(V); c = np.zeros(len(V))
        np.add.at(s, E[:, 0], V[E[:, 1]]); np.add.at(s, E[:, 1], V[E[:, 0]])
        np.add.at(c, E[:, 0], 1); np.add.at(c, E[:, 1], 1)
        d = s / np.maximum(c, 1)[:, None] - V
        k = fac if mask is None else fac * mask[:, None]
        V = V + k * d
    return V

def material(name):
    mat = bpy.data.materials.new(name); mat.use_nodes = True
    nt = mat.node_tree; bsdf = nt.nodes.get("Principled BSDF")
    vc = nt.nodes.new("ShaderNodeVertexColor"); vc.layer_name = "Col"
    nt.links.new(vc.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.7
    return mat
MAT = material("lastbell_sample")

# ------------------------------------------------------------------ build each sample
bpy.ops.wm.read_factory_settings(use_empty=True)
MAT = material("lastbell_sample")
bpy.ops.preferences.addon_enable(module="rigify")
G2B = Matrix(((1, 0, 0, 0), (0, 0, -1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))   # MakeHuman (Y up, +Z fwd) -> Blender
def gb(v): return (G2B @ Vector((float(v[0]), float(v[1]), float(v[2]))).to_4d()).to_3d()

BODY_IDX = sorted({v for f in group_faces("body") for v in f})
BODY_DOMS = [dom(i) for i in BODY_IDX]
def measure(V, H):
    """Bideltoid, waist and hip breadth (front view) of the morphed body, in metres."""
    BVm = V[BODY_IDX]
    def breadth(sel): return 2 * np.abs(BVm[sel][:, 0]).max() if sel.any() else 0
    shj = joint(V, SKEL["bones"]["upperarm01.L"]["head"])[1]
    hy = joint(V, SKEL["bones"]["upperleg01.L"]["head"])[1]
    trunk = np.array([d_.startswith(("spine", "pelvis", "root", "breast")) for d_ in BODY_DOMS])
    sh_sel = np.array([d_.startswith(("shoulder01", "clavicle", "upperarm01")) for d_ in BODY_DOMS]) & (np.abs(BVm[:, 1] - shj) < 0.06 * H)
    hip_sel = np.array([d_.startswith(("pelvis", "upperleg01", "spine05", "root")) for d_ in BODY_DOMS]) & (BVm[:, 1] < hy + 0.03 * H) & (BVm[:, 1] > hy - 0.09 * H)
    waists = [breadth(trunk & (np.abs(BVm[:, 1] - y) < 0.006 * H)) for y in np.linspace(hy + 0.06 * H, shj - 0.14 * H, 14)]
    m = dict(bideltoid=breadth(sh_sel), hip=breadth(hip_sel), waist=min(w for w in waists if w > 0))
    m["shoulder_hip"] = m["bideltoid"] / m["hip"]; m["waist_hip"] = m["waist"] / m["hip"]
    return m

# Sex differences checked against anthropometric data: shoulder/hip breadth ratio is ~1.27-1.30 in men and
# ~1.14-1.17 in women (PMC7334977, table 5), i.e. women's ratio is ~0.90 of men's. MakeHuman's female macro gets
# most of the way; the rest is made up with MakeHuman's own CC0 measurement targets (shoulder distance, hip
# circumference). Hip widening is a pubertal change, so the 12-year-old gets half of the adult correction and the
# 6-year-olds none (pre-pubertal skeletons differ too little to sex reliably).
SEX_RATIO = 0.90
PUBERTY = {"woman": 1.0, "girl": 0.5, "kid_girl": 0.0}
MALE_RATIO = {}
lineup = []
for si, S in enumerate(SAMPLES):
    for o in list(bpy.data.objects): bpy.data.objects.remove(o)
    for c in list(bpy.data.collections): bpy.data.collections.remove(c)
    coll = bpy.data.collections.new(S["name"]); bpy.context.scene.collection.children.link(coll)
    params = dict(phenotype=[1 / 3, 1 / 3, 1 / 3], gender=S["gender"], age=years_to_age(S["years"]), muscle=0.5,
                  weight=0.5, proportion=0.5, height=0.5, cupsize=0.5, firmness=0.5)
    body_idx = sorted({v for f in group_faces("body") for v in f})
    # reach the measured height with MakeHuman's own height morph (it lengthens the limbs and trunk the way
    # real height variation does); only a small residual is left to a uniform scale
    lo, hi = 0.0, 1.0
    for _ in range(14):
        params["height"] = (lo + hi) / 2
        yb = morph(params)[body_idx][:, 1] * 0.1
        if yb.max() - yb.min() < S["height"]: lo = params["height"]
        else: hi = params["height"]
    V = morph(params) * 0.1                                   # decimetres -> metres
    yb = V[body_idx][:, 1]
    k = S["height"] / (yb.max() - yb.min())
    V = (V - np.array([0, yb.min(), 0])) * k
    H = S["height"]
    print(f"SAMPLE {S['name']}: age value {params['age']:.3f}, height morph {params['height']:.3f}, morphed height {(yb.max() - yb.min()):.3f} m -> {H} m")
    partner = {"woman": "man", "girl": "boy", "kid_girl": "kid_boy"}.get(S["name"])
    if partner is None:
        MALE_RATIO[S["name"]] = measure(V, H)["shoulder_hip"]
    elif PUBERTY[S["name"]] > 0 and partner in MALE_RATIO:
        target = MALE_RATIO[partner] * (1 - (1 - SEX_RATIO) * PUBERTY[S["name"]])
        def ratio_for(a_):
            ex = {("measure", "measure-shoulder-dist-decr"): a_, ("measure", "measure-hips-circ-incr"): a_}
            Vt = morph(params, ex) * 0.1; ybt = Vt[body_idx][:, 1]
            Vt = (Vt - np.array([0, ybt.min(), 0])) * (H / (ybt.max() - ybt.min()))
            return measure(Vt, H)["shoulder_hip"], Vt
        lo_, hi_ = 0.0, 1.0
        for _ in range(12):
            mid = (lo_ + hi_) / 2
            r_, _v = ratio_for(mid)
            if r_ > target: lo_ = mid
            else: hi_ = mid
        r_, V = ratio_for((lo_ + hi_) / 2)
        print(f"  sex-difference correction {S['name']}: targets weight {(lo_ + hi_) / 2:.3f}, shoulder/hip {r_:.3f} (target {target:.3f}, partner {MALE_RATIO[partner]:.3f})")

    # ---------- body: skin, lips, brows painted; clothes relaxed underneath
    bi, BV, BF = submesh(V, group_faces("body"))
    BN = vnormals(BV, BF)
    eyeL = bone_ht(V, "eye.L"); eyeR = bone_ht(V, "eye.R")
    skin = np.array(S["skin"])
    col = np.tile(skin, (len(BV), 1))
    doms = [dom(int(i)) for i in bi]
    hips_y = joint(V, SKEL["bones"]["upperleg01.L"]["head"])[1]
    # brows: an arc above each eye
    for e_head, e_tail in (eyeL, eyeR):
        c = e_head
        rel = BV - c
        ax = np.abs(rel[:, 0]); y = rel[:, 1]
        t = np.clip((ax - 0.0) / (0.035 * H / 1.65), 0, 1)
        side = np.sign(rel[:, 0]) == np.sign(c[0])
        arc = 0.020 * H / 1.65 + 0.004 * np.sin(np.pi * t)
        sel = side & (np.abs(y - arc) < 0.0045 * H / 1.65) & (ax < 0.030 * H / 1.65) & (rel[:, 2] > 0.0)
        col[sel] = np.array([0.08, 0.06, 0.05])
    # lips
    jaw = joint(V, SKEL["bones"]["jaw"]["tail"]) if "jaw" in SKEL["bones"] else None
    # nails are left as skin; feet/hands skin
    BC = col
    bW = [W_BY_VERT.get(int(i), {}) for i in bi]

    MEAS = measure(V, H)
    print("MEASURE", S["name"], {k: round(float(v), 3) for k, v in MEAS.items()})

    # ---------- clothes from MakeHuman's helper-tights (a fitted body suit) cut into a top and trousers
    ti, TV, TF = submesh(V, group_faces("helper-tights"))
    TN = vnormals(TV, TF)
    tdom = [dom(int(i)) for i in ti]
    def part_of(b):
        if b.startswith(("upperarm",)): return "arm"
        if b.startswith(("lowerarm", "wrist", "finger", "metacarpal")): return "forearm"
        if b.startswith(("upperleg", "lowerleg", "pelvis")): return "leg"
        if b.startswith(("foot", "toe")): return "foot"
        return "trunk"
    waist_y = joint(V, SKEL["bones"]["spine04"]["head"])[1] - 0.02 * H
    sh = {s: joint(V, SKEL["bones"][f"upperarm01.{s}"]["head"]) for s in ("L", "R")}
    el = {s: joint(V, SKEL["bones"][f"lowerarm01.{s}"]["head"]) for s in ("L", "R")}
    an = {s: joint(V, SKEL["bones"][f"foot.{s}"]["head"]) for s in ("L", "R")}
    kn = {s: joint(V, SKEL["bones"][f"lowerleg01.{s}"]["head"]) for s in ("L", "R")}
    def tvert_kind(j):
        p = TV[j]; b = tdom[j]; kind = part_of(b); s = "L" if p[0] > 0 else "R"
        if kind == "trunk": return "top" if p[1] > waist_y - 0.05 * H else "bottom"
        if kind == "arm":
            a, e = sh[s], el[s]; t = np.dot(p - a, e - a) / np.dot(e - a, e - a)
            return "top" if t < 0.45 else None
        if kind == "leg":
            if S["bottom"] == "skirt": return "bottom" if p[1] > kn[s][1] + 0.18 * (hips_y - kn[s][1]) else None
            return "bottom" if p[1] > an[s][1] + 0.02 * H else None
        return None
    kinds = [tvert_kind(j) for j in range(len(TV))]
    cloth_objs = []
    def is_kind(v, kname):
        if kinds[v] == kname: return True
        # trousers come up under the top's hem so no skin shows at the waist
        return kname == "bottom" and kinds[v] == "top" and part_of(tdom[v]) == "trunk" and TV[v][1] < waist_y + 0.01 * H
    for kname, colr in (("top", S["top"]),) + ((("bottom", S["pants"]),) if S["bottom"] != "skirt" else ()):
        if kname == "top": keep = lambda f: sum(is_kind(v, "top") for v in f) >= 3
        else: keep = lambda f: any(is_kind(v, "bottom") for v in f) and not any(kinds[v] is None and part_of(tdom[v]) in ("forearm", "foot") for v in f)
        sub_idx, CV, CF = submesh(TV, TF, keep)
        if len(CV) == 0: continue
        CN = vnormals(CV, CF)
        CV = laplace(CV + CN * (0.0065 if kname == "top" else 0.004), CF, 3, 0.35)
        cw = [W_BY_VERT.get(int(ti[j]), {}) for j in sub_idx]
        cloth_objs.append(("top" if kname == "top" else "trousers", CV, CF, np.tile(np.array(colr), (len(CV), 1)), cw))

    # skirt from MakeHuman's helper-skirt
    if S["bottom"] == "skirt":
        knee_y = (kn["L"][1] + kn["R"][1]) / 2
        hem_y = knee_y + 0.01 * H     # knee-length: cut the long helper skirt along a level hem
        ki, KV, KF = submesh(V, [f for f in group_faces("helper-skirt") if any(V[v][1] > hem_y for v in f)])
        KV[:, 1] = np.maximum(KV[:, 1], hem_y)
        KN = vnormals(KV, KF)
        KV = laplace(KV + KN * 0.003, KF, 2, 0.3)
        cloth_objs.append(("skirt", KV, KF, np.tile(np.array(S["pants"]), (len(KV), 1)), [W_BY_VERT.get(int(i), {}) for i in ki]))

    # hair: grown from the body's own scalp faces inside a measured hairline, lifted off the skin; at the hairline
    # the layer dips under the skin so its edge reads as a clean line
    skull_y = joint(V, SKEL["bones"]["head"]["head"])[1]
    s_ = H / 1.65
    eye_y = (eyeL[0][1] + eyeR[0][1]) / 2
    headv = np.array([d_ == "head" or d_.startswith(("temporalis", "levator", "oculi", "orbicularis", "special0", "risorius", "oris", "jaw")) for d_ in doms])
    hc = BV[headv].mean(0)
    hx = np.abs(BV[headv][:, 0]).max()
    def scalp_mask(P):
        az = np.degrees(np.abs(np.arctan2(P[:, 0] - hc[0], P[:, 2] - hc[2])))
        hl = np.interp(az, [0, 35, 60, 85, 100, 130, 180],
                       np.array([0.072, 0.066, 0.05, 0.022, 0.045, 0.02, -0.035]) * s_ + eye_y)
        m = sstep(hl - 0.004 * s_, hl + 0.006 * s_, P[:, 1])
        ears = (np.abs(P[:, 0]) > 0.86 * hx) & (P[:, 1] < eye_y + 0.035 * s_) & (P[:, 1] > eye_y - 0.05 * s_)
        return np.where(ears, 0.0, m)
    hm = scalp_mask(BV) * headv
    hfaces = [f for f in BF if max(hm[v] for v in f) > 0.02]
    hidx, HV, HF = submesh(BV, hfaces)
    HN = BN[hidx]; m_ = hm[hidx]
    top = sstep(eye_y + 0.04 * s_, BV[headv][:, 1].max(), HV[:, 1])
    thick = (0.0035 + 0.008 * top) if S["hair"] == "short" else (0.004 + 0.006 * top)
    HV = HV + HN * (thick * s_ * m_ - 0.002 * (1 - m_))[:, None]
    HV = laplace(HV, HF, 1, 0.3)
    ymid = eye_y + 0.01 * s_
    zmin = BV[headv][:, 2].min()
    hcol = np.tile(np.array([0.05, 0.04, 0.035]), (len(HV), 1))
    hair_parts = [("hair", HV, HF, hcol, [{"DEF-spine.006": 1.0}] * len(HV))]
    def blob(c, r, seg=14, rings=9):
        P_, F_ = [], []
        for a in range(rings + 1):
            th = math.pi * a / rings
            for b in range(seg):
                ph = 2 * math.pi * b / seg
                P_.append(np.array(c) + np.array([math.sin(th) * math.cos(ph) * r[0], math.cos(th) * r[1], math.sin(th) * math.sin(ph) * r[2]]))
        for a in range(rings):
            for b in range(seg):
                F_.append([a * seg + b, (a + 1) * seg + b, (a + 1) * seg + (b + 1) % seg, a * seg + (b + 1) % seg])
        return np.array(P_), F_
    if S["hair"] == "bun":
        P_, F_ = blob([0, ymid - 0.01 * s_, zmin - 0.018 * s_], np.array([0.033, 0.030, 0.030]) * s_)
        hair_parts.append(("hair_bun", P_, F_, np.tile(hcol[0], (len(P_), 1)), [{"DEF-spine.006": 1.0}] * len(P_)))
    if S["hair"] == "ponytail":
        pts = [np.array([0, ymid + 0.005 * s_, zmin - 0.006 * s_])]
        for kq in range(1, 9):
            pts.append(pts[0] + np.array([0, -0.022 * kq * s_, -0.012 * s_ * math.sin(kq / 9 * math.pi / 2)]))
        P_, F_ = [], []
        sides = 10
        for i_, p in enumerate(pts):
            r = (0.016 - 0.0012 * i_) * s_ * (1.15 if i_ == 0 else 1)
            for kk in range(sides):
                a = 2 * math.pi * kk / sides
                P_.append(p + np.array([math.cos(a) * r, 0, math.sin(a) * r]))
        for i_ in range(len(pts) - 1):
            for kk in range(sides):
                F_.append([i_ * sides + kk, i_ * sides + (kk + 1) % sides, (i_ + 1) * sides + (kk + 1) % sides, (i_ + 1) * sides + kk])
        P_.append(pts[-1] + np.array([0, -0.01 * s_, 0])); c_ = len(P_) - 1
        for kk in range(sides): F_.append([(len(pts) - 1) * sides + kk, (len(pts) - 1) * sides + (kk + 1) % sides, c_])
        P_ = np.array(P_)
        wts = [{"DEF-spine.006": 1.0}] * len(P_)
        hair_parts.append(("ponytail", P_, F_, np.tile(hcol[0], (len(P_), 1)), wts))
        tieP, tieF = blob(pts[0] + np.array([0, -0.004 * s_, 0]), np.array([0.018, 0.007, 0.018]) * s_, 10, 5)
        hair_parts.append(("hair_tie", tieP, tieF, np.tile(np.array(S["top"]), (len(tieP), 1)), [{"DEF-spine.006": 1.0}] * len(tieP)))

    # ---------- eyes (MakeHuman's eyeball helpers) with iris and pupil
    eye_parts = []
    for s, (eh, et) in (("L", eyeL), ("R", eyeR)):
        ei, EV, EF = submesh(V, group_faces(f"helper-{s.lower()}-eye"))
        c = EV.mean(0); fwd = (et - eh); fwd /= np.linalg.norm(fwd)
        d = EV - c; d /= np.linalg.norm(d, axis=1, keepdims=True) + 1e-12
        ang = np.arccos(np.clip(d @ fwd, -1, 1))
        ecol = np.where(ang[:, None] < 0.2, np.array([0.03, 0.03, 0.03]), np.where(ang[:, None] < 0.5, np.array([0.18, 0.10, 0.06]), np.array([0.93, 0.91, 0.88])))
        eye_parts.append((f"eye.{s}", EV, EF, ecol, [{"DEF-spine.006": 1.0}] * len(EV)))

    # ---------- shoes lofted around each foot (flat-bottomed sole, rounded upper, open throat)
    shoe_parts = []
    for s in ("L", "R"):
        fh, ft = bone_ht(V, f"foot.{s}")
        toe = joint(V, SKEL["bones"][f"toe3-1.{s}"]["head"])
        fwd = (toe - fh) * np.array([1, 0, 1]); fwd /= np.linalg.norm(fwd)
        lat = np.cross(fwd, [0, 1, 0]); lat /= np.linalg.norm(lat)
        sel = np.array([(d_.startswith(("foot", "toe")) and d_.endswith(s)) or (d_.startswith("lowerleg02") and d_.endswith(s) and BV[j][1] < fh[1] + 0.02 * s_) for j, d_ in enumerate(doms)])
        F_ = BV[sel] - fh
        u = F_ @ fwd; l = F_ @ lat; y = BV[sel][:, 1]
        u0, u1 = u.min(), u.max()
        bins = np.linspace(u0, u1, 20)
        def env(vals):
            out = np.array([vals[np.abs(u - b) < (u1 - u0) / 18].max() if (np.abs(u - b) < (u1 - u0) / 18).any() else 0.02 for b in bins])
            for _ in range(3): out = np.maximum(out, np.convolve(np.pad(out, 1, mode="edge"), [1 / 3] * 3, mode="valid"))
            return out
        lp, ln, tp = env(l), env(-l), env(y)
        R, KU = 34, 20; sole = 0.012 * s_; collar = fh[1] - 0.005 * s_; margin = 0.005 * s_
        P_, Fs, C_ = [], [], []
        for i_ in range(R):
            uu = u0 - 0.006 * s_ + (u1 + 0.018 * s_ - (u0 - 0.006 * s_)) * i_ / (R - 1)
            fr = (uu - u0) / (u1 - u0)
            a_ = np.interp(uu, bins, lp) + margin; b_ = np.interp(uu, bins, ln) + margin
            h = collar if fr < 0.42 else np.interp(uu, bins, tp) + margin
            kh = math.sqrt(max(0.0, 1 - max(0.0, (u0 + 0.025 * s_ - uu) / (0.031 * s_)) ** 2))
            tl = u1 - 0.025 * s_; tt = max(0.0, (uu - tl) / (u1 + 0.018 * s_ - tl))
            kt = max(0.0, 1 - tt ** 3) ** (1 / 3)
            kk_ = max(0.05, min(kh, kt)); a_ *= kk_; b_ *= kk_
            ht = sole + (h - sole) * (0.3 + 0.7 * kk_)
            ring_ = []
            for q in range(KU + 1):
                ang = math.pi * q / KU; lx = -math.cos(ang); ly = math.sin(ang)
                lxe = math.copysign(abs(lx) ** 0.8, lx); lye = abs(ly) ** 0.8
                ring_.append((lxe * (a_ if lxe > 0 else b_), sole + lye * (ht - sole), "up", lye))
            for (ll, yy) in ((a_ + 0.002, sole), (a_, -0.002), (0, -0.002), (-b_, -0.002), (-b_ - 0.002, sole)):
                ring_.append((ll, yy, "sole", 0))
            for ll, yy, kind, lye in ring_:
                pnt = fh + fwd * uu + lat * ll; pnt[1] = yy
                P_.append(pnt); C_.append(np.array(S["shoes"]) * (0.45 if kind == "sole" else 1.0))
        K = len(ring_)
        for i_ in range(R - 1):
            fr = i_ / (R - 1)
            for q in range(K):
                q2 = (q + 1) % K
                if 0.06 < fr < 0.42 and q < KU and q2 <= KU and min(ring_[q][3], ring_[q2][3]) > 0.62: continue
                Fs.append([i_ * K + q, i_ * K + q2, (i_ + 1) * K + q2, (i_ + 1) * K + q])
        P_ = np.array(P_)
        P_ = np.vstack([P_, P_[:K].mean(0), P_[-K:].mean(0)]); c0, c1 = len(P_) - 2, len(P_) - 1
        for q in range(K): Fs.append([c0, (q + 1) % K, q]); Fs.append([c1, (R - 1) * K + q, (R - 1) * K + (q + 1) % K])
        C_ += [C_[0], C_[-1]]
        w_ = {f"DEF-foot.{s}": 1.0}
        shoe_parts.append((f"shoe.{s}", P_, Fs, np.array(C_), [w_] * len(P_)))

    # ---------- relax the anatomy under the clothes so the cloth layer sits cleanly
    under = np.array([part_of(d_) in ("trunk", "leg", "arm") for d_ in doms], float)
    BV2 = laplace(BV, BF, 4, 0.4, under * 0.8)

    # ---------- Rigify rig from MakeHuman's joints
    bpy.ops.object.armature_human_metarig_add()
    meta = bpy.context.active_object; meta.name = "metarig"
    bpy.ops.object.mode_set(mode='EDIT')
    eb = meta.data.edit_bones
    for b in list(eb):
        if b.name == "face" or (b.parent and any(p.name == "face" for p in b.parent_recursive)) or b.name.startswith(("breast", "pelvis")):
            eb.remove(b)
    def J(b, end="head"): return joint(V, SKEL["bones"][b][end])
    def setb(n, h, t):
        if n in eb: eb[n].head = gb(h); eb[n].tail = gb(t)
    setb("spine", J("spine05"), J("spine04")); setb("spine.001", J("spine04"), J("spine03"))
    setb("spine.002", J("spine03"), J("spine02")); setb("spine.003", J("spine02"), J("neck01"))
    setb("spine.004", J("neck01"), J("neck03")); setb("spine.005", J("neck03"), J("head"))
    setb("spine.006", J("head"), J("head", "tail"))
    for s in ("L", "R"):
        setb(f"shoulder.{s}", J(f"clavicle.{s}"), J(f"clavicle.{s}", "tail"))
        elbow = J(f"lowerarm01.{s}") + np.array([0, 0, -0.012])
        setb(f"upper_arm.{s}", J(f"upperarm01.{s}"), elbow); setb(f"forearm.{s}", elbow, J(f"wrist.{s}"))
        setb(f"hand.{s}", J(f"wrist.{s}"), J(f"finger3-1.{s}"))
        for fi, rf in ((2, "f_index"), (3, "f_middle"), (4, "f_ring"), (5, "f_pinky")):
            for j in (1, 2, 3): setb(f"{rf}.0{j}.{s}", J(f"finger{fi}-{j}.{s}"), J(f"finger{fi}-{j}.{s}", "tail"))
            mc = f"metacarpal{fi - 1}.{s}"
            if mc in SKEL["bones"]: setb(f"palm.0{fi - 1}.{s}", J(mc), J(f"finger{fi}-1.{s}"))
        for j in (1, 2, 3): setb(f"thumb.0{j}.{s}", J(f"finger1-{j}.{s}"), J(f"finger1-{j}.{s}", "tail"))
        knee = J(f"lowerleg01.{s}") + np.array([0, 0, 0.012])
        setb(f"thigh.{s}", J(f"upperleg01.{s}"), knee); setb(f"shin.{s}", knee, J(f"foot.{s}"))
        setb(f"foot.{s}", J(f"foot.{s}"), J(f"toe3-1.{s}")); setb(f"toe.{s}", J(f"toe3-1.{s}"), J(f"toe3-3.{s}", "tail"))
        sx = 1 if s == "L" else -1
        hp = J(f"foot.{s}"); hp = np.array([hp[0], 0.005, hp[2] - 0.04 * s_])
        setb(f"heel.02.{s}", hp + np.array([sx * 0.03 * s_, 0, 0]), hp - np.array([sx * 0.03 * s_, 0, 0]))
    bpy.ops.object.mode_set(mode='OBJECT')
    bpy.ops.object.select_all(action='DESELECT'); meta.select_set(True); bpy.context.view_layer.objects.active = meta
    bpy.ops.pose.rigify_generate()
    rig = next(o for o in bpy.data.objects if o.type == 'ARMATURE' and o != meta)
    rig.name = f"{S['name']}_rig"
    meta.hide_set(True); meta.hide_render = True
    for o in list(bpy.context.scene.collection.objects):
        if o.name in (rig.name, meta.name):
            bpy.context.scene.collection.objects.unlink(o); coll.objects.link(o)

    # ---------- objects
    objs = [make_object(f"{S['name']}_body", BV2, BF, BC, bW, coll)]
    for nm, PV, PF, PC, PW in cloth_objs + hair_parts + eye_parts + shoe_parts:
        objs.append(make_object(f"{S['name']}_{nm}", PV, PF, PC, PW, coll))
    for ob in objs:
        ob.data.transform(G2B); ob.data.update()
        ob.data.materials.append(MAT)
        ob.parent = rig
        m = ob.modifiers.new("Armature", 'ARMATURE'); m.object = rig
        if not ob.name.endswith(("_body",)) and "eye" not in ob.name and "shoe" not in ob.name:
            sm = ob.modifiers.new("Subdivision", 'SUBSURF'); sm.levels = 1; sm.render_levels = 2
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(os.path.join(OUT, f"{S['name']}.blend")))
    bpy.ops.object.select_all(action='DESELECT')
    for o in coll.objects:
        if o != meta: o.select_set(True)
    bpy.ops.export_scene.gltf(filepath=os.path.abspath(os.path.join(OUT, f"{S['name']}.glb")), export_format='GLB',
                              use_selection=True, export_def_bones=True, export_apply=False)
    lineup.append(S["name"])
    print("SAMPLE written", S["name"], sum(len(o.data.vertices) for o in objs), "verts")

json.dump(sorted(USED), open(os.path.join(OUT, "used_targets.json"), "w"), indent=1)
print("DONE", lineup)
