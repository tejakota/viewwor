"""
Step 2 of the motion pipeline (plain Python 3 + numpy + scipy): retarget sampled Mixamo clips onto the game rig.

    python3 tools/blender/convert_clips.py /tmp/clipdata assets/clips.lbc assets/clips.json

Retargeting (world-space rotation deltas):
  * every Mixamo bone's motion is taken as its world rotation relative to its rest (T-pose) rotation:
        D(t) = R_mixamo(t) * R_mixamo_rest^-1
  * the matching game bone is put in the same T-pose (W_T: its zero-pose frame turned onto the Mixamo rest bone
    direction - arms out with palms down, legs and spine as they are) and the same delta is applied:
        W_game(t) = D(t) * W_T
  * local joint rotations follow from the game hierarchy: q = W_parent^-1 * W_child.
This carries the full motion (including forearm twist and spine rotation) without depending on how either
skeleton orients its bone axes.

Root: the hips' displacement from rest, scaled to the game body, becomes Bob (height) and a horizontal offset.
Locomotion cycles are made in-place (their average travel is removed and reported as the cycle's stride).

The game's 17 driven joints (in this order):
  pelvis, abdomen, chest, neck, head, upperarm.L, forearm.L, hand.L, upperarm.R, forearm.R, hand.R,
  thigh.L, shin.L, foot.L, thigh.R, shin.R, foot.R

Events (assets/clips.json) are measured from the motion: for strikes, the contact frame (the striking hand's or
foot's greatest reach), the onset (when the limb starts moving toward the target) and the end of the recovery
(when it is back near its starting place); for every clip the duration, travel and whether it loops.
"""
import json, glob, os, sys, struct
import numpy as np
from scipy.spatial.transform import Rotation as Rot, Slerp

SRC = sys.argv[1] if len(sys.argv) > 1 else "/tmp/clipdata"
OUT = sys.argv[2] if len(sys.argv) > 2 else "clips.lbc"
OUTJ = sys.argv[3] if len(sys.argv) > 3 else "clips.json"

C = np.array([[1, 0, 0], [0, 0, 1], [0, -1, 0]], float)      # Blender (Z up, -Y fwd) -> game (Y up, +Z fwd)
GAME_HIP_H = 0.9686

SLOTS = ["pelvis", "abdomen", "chest", "neck", "head", "upperarm.L", "forearm.L", "hand.L", "upperarm.R", "forearm.R",
         "hand.R", "thigh.L", "shin.L", "foot.L", "thigh.R", "shin.R", "foot.R"]
PARENT = {"pelvis": None, "abdomen": "pelvis", "chest": "abdomen", "neck": "chest", "head": "neck",
          "upperarm.L": "chest", "forearm.L": "upperarm.L", "hand.L": "forearm.L",
          "upperarm.R": "chest", "forearm.R": "upperarm.R", "hand.R": "forearm.R",
          "thigh.L": "pelvis", "shin.L": "thigh.L", "foot.L": "shin.L", "thigh.R": "pelvis", "shin.R": "thigh.R", "foot.R": "shin.R"}
SRCBONE = {"pelvis": "Hips", "abdomen": "Spine", "chest": "Spine2", "neck": "Neck", "head": "Head"}
for s, S in (("L", "Left"), ("R", "Right")):
    SRCBONE.update({f"upperarm.{s}": f"{S}Arm", f"forearm.{s}": f"{S}ForeArm", f"hand.{s}": f"{S}Hand",
                    f"thigh.{s}": f"{S}UpLeg", f"shin.{s}": f"{S}Leg", f"foot.{s}": f"{S}Foot"})
FOOT_DIR = np.array([0, -0.0845, 0.1474]); FOOT_DIR /= np.linalg.norm(FOOT_DIR)   # game foot frame: ankle -> toe base

# which clips loop, and which are locomotion cycles made in-place
LOOP = {"Walking", "Walking_Backwards"}
INPLACE = {"Walking", "Walking_Backwards"}

def to_game_R(q):  # q (n,4) wxyz in Blender space -> (n,3,3) in game space
    q = np.atleast_2d(q)
    R = Rot.from_quat(q[:, [1, 2, 3, 0]]).as_matrix()
    return np.einsum("ij,njk,lk->nil", C, R, C)

def shortest_arc(a, b):
    a = a / np.linalg.norm(a); b = b / np.linalg.norm(b)
    v = np.cross(a, b); c = float(np.dot(a, b))
    if np.linalg.norm(v) < 1e-9:
        return np.eye(3) if c > 0 else Rot.from_rotvec(np.pi * np.array([0, 0, 1.0])).as_matrix()
    return Rot.from_rotvec(v / np.linalg.norm(v) * np.arctan2(np.linalg.norm(v), c)).as_matrix()

def rest_pos(d, b): return np.array(d["rest"][b]["p"]) @ C.T
def anim_pos(d, b): return np.array(d["anim"][b]["p"]) @ C.T

def convert(d):
    n = d["frames"]
    def rp(b): return rest_pos(d, b)
    # game bones' T-pose frames (W_T)
    WT = {k: np.eye(3) for k in SLOTS}
    for s, S in (("L", "Left"), ("R", "Right")):
        down = np.array([0, -1.0, 0])
        WT[f"upperarm.{s}"] = shortest_arc(down, rp(f"{S}ForeArm") - rp(f"{S}Arm"))
        WT[f"forearm.{s}"] = shortest_arc(down, rp(f"{S}Hand") - rp(f"{S}ForeArm"))
        WT[f"hand.{s}"] = shortest_arc(down, (rp(f"{S}HandIndex1") + rp(f"{S}HandRing1")) / 2 - rp(f"{S}Hand"))
        WT[f"thigh.{s}"] = shortest_arc(down, rp(f"{S}Leg") - rp(f"{S}UpLeg"))
        WT[f"shin.{s}"] = shortest_arc(down, rp(f"{S}Foot") - rp(f"{S}Leg"))
        WT[f"foot.{s}"] = shortest_arc(FOOT_DIR, rp(f"{S}ToeBase") - rp(f"{S}Foot"))
    W = {}
    for k in SLOTS:
        b = SRCBONE[k]
        Rt = to_game_R(np.array(d["anim"][b]["q"]))
        Rr = to_game_R(np.array(d["rest"][b]["q"]))[0]
        D = np.einsum("nij,kj->nik", Rt, Rr)          # R(t) * Rrest^T
        W[k] = np.einsum("nij,jk->nik", D, WT[k])
    Q = np.zeros((n, len(SLOTS), 4))
    for i, k in enumerate(SLOTS):
        p = PARENT[k]
        L = W[k] if p is None else np.einsum("nji,njk->nik", W[p], W[k])
        q = Rot.from_matrix(L).as_quat()            # x y z w
        # keep quaternions on one hemisphere frame to frame (clean interpolation)
        for f in range(1, n):
            if np.dot(q[f], q[f - 1]) < 0: q[f] = -q[f]
        Q[:, i] = q
    hips = anim_pos(d, "Hips"); hr = rest_pos(d, "Hips")
    k = GAME_HIP_H / hr[1]
    root = (hips - hr) * k
    # fingers: openness from the index finger's curl (or as given, for captures without fingers)
    if "open" in d: return Q, root, np.array(d["open"], float)
    opens = []
    for S in ("Left", "Right"):
        h = anim_pos(d, f"{S}Hand"); i1 = anim_pos(d, f"{S}HandIndex1"); i2 = anim_pos(d, f"{S}HandIndex2"); i3 = anim_pos(d, f"{S}HandIndex3")
        a = i1 - h; b = i3 - i2
        cos = np.sum(a * b, 1) / (np.linalg.norm(a, axis=1) * np.linalg.norm(b, axis=1) + 1e-9)
        curl = np.degrees(np.arccos(np.clip(cos, -1, 1)))
        opens.append(np.clip(1 - (curl - 10) / 120, 0, 1))
    return Q, root, np.stack(opens, 1)

def events(d, name):
    n = d["frames"]; fps = d["fps"]
    hips = anim_pos(d, "Hips"); chest = anim_pos(d, "Spine2")
    ev = {"frames": n, "fps": fps}
    limbs = {"LeftHand": "hand.L", "RightHand": "hand.R", "LeftFoot": "foot.L", "RightFoot": "foot.R"}
    best = None
    for b in limbs:
        p = anim_pos(d, b) if "Hand" in b else anim_pos(d, b.replace("Foot", "ToeBase"))
        rel = p - (chest if "Hand" in b else hips)
        reach = rel[:, 2] + 0.35 * np.abs(rel[:, 0]) + (0.6 * rel[:, 1] if "Foot" in b else 0.25 * rel[:, 1])
        gain = reach - reach[0]
        i = int(np.argmax(gain))
        if best is None or gain[i] > best[1]: best = (b, gain[i], i, p)
    b, g, hit, p = best
    v = np.linalg.norm(np.diff(p, axis=0), axis=1) * fps
    onset = hit
    while onset > 0 and v[onset - 1] > 0.22 * v[:hit].max(): onset -= 1
    end = hit
    while end < n - 1 and np.linalg.norm(p[end] - p[0]) > 0.12: end += 1
    ev.update(limb=b, hit=hit, onset=onset, end=end, reach=round(float(g), 3))
    drift = hips[-1] - hips[0]
    ev["travel"] = [round(float(drift[0]), 3), round(float(drift[2]), 3)]
    ev["loop"] = name in LOOP or bool(d.get("loop"))
    return ev

clips = []; meta = {}
for f in sorted(glob.glob(os.path.join(SRC, "*.json"))):
    name = os.path.basename(f)[:-5]
    d = json.load(open(f))
    Q, root, opens = convert(d)
    ev = events(d, name)
    if name in INPLACE or d.get("inplace"):
        n = len(root); t = np.arange(n) / (n - 1)
        travel = root[-1] - root[0]
        root[:, 0] -= travel[0] * t; root[:, 2] -= travel[2] * t
        ev["stride"] = round(float(np.hypot(travel[0], travel[2])), 3)
        root[:, [0, 2]] -= root[0, [0, 2]]
    clips.append((name, d["fps"], Q, root, opens, ev["loop"]))
    meta[name] = ev
    print(f"{name:18s} {ev}")

with open(OUT, "wb") as fo:
    fo.write(b"LBC1"); fo.write(struct.pack("<ii", len(clips), len(SLOTS)))
    for name, fps, Q, root, opens, loop in clips:
        nb = name.encode(); fo.write(struct.pack("<B", len(nb))); fo.write(nb)
        fo.write(struct.pack("<fii", float(fps), Q.shape[0], 1 if loop else 0))
        for fr in range(Q.shape[0]):
            fo.write(np.asarray(Q[fr], "<f4").tobytes())
            fo.write(np.asarray(root[fr], "<f4").tobytes())
            fo.write(np.asarray(opens[fr], "<f4").tobytes())
json.dump(meta, open(OUTJ, "w"), indent=1)
print("wrote", OUT, OUTJ)
