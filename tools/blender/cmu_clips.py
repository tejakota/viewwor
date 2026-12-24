"""CMU motion capture (mocap.cs.cmu.edu, BVH by B. Hahne / cgspeed, 2010 release) into the motion pipeline.

    python3 tools/blender/cmu_clips.py <cmu bvh data dir> /tmp/cmudata
    python3 tools/blender/convert_clips.py /tmp/cmudata /tmp/cmu.lbc /tmp/cmu.json
    python3 tools/blender/merge_clips.py assets/clips.lbc assets/clips.json /tmp/cmu.lbc /tmp/cmu.json

Writes one <clip>.json per entry of SPEC in the same form tools/blender/extract_clips.py writes for Mixamo FBX
(per-frame world rotation and position of the Mixamo-named bones, plus the rest pose, in Blender space), so
convert_clips.py retargets both the same way. The BVH's frame 0 is a T-pose; it is the rest pose here.

Cuts are given in seconds of the source. A locomotion cycle ('cycle': 'L') is cut from one left heel strike to the
next found in the window (two steps), turned to run along +Z, resampled to 30 fps, and closed into a seamless loop
(the small mismatch between its last and first frame spread over the cycle). Other cuts can be turned so the actor
faces +Z at their first frame ('face': True). Hands: CMU captures no finger curl; 'open' sets it (0 fist .. 1 flat).

The CMU database: "free for use in research and commercial projects worldwide" (mocap.cs.cmu.edu). The data used
in this project was obtained from mocap.cs.cmu.edu. The database was created with funding from NSF EIA-0196217.
"""
import sys, os, json
import numpy as np
from scipy.spatial.transform import Rotation as Rot, Slerp
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bvh

# name: source, window (s), options
SPEC = {
    # locomotion cycles (one stride, heel strike to heel strike): jog 2.6 m/s (subject 16), run 3.4 m/s (subject 9),
    # faster run 4.2 m/s (subject 16). Subjects 141/143's "run" files play at twice the speed of any human
    # cadence (343 steps/min at 120 fps): their frame rate is wrong in the BVH, so they are not used; subject 127's
    # runs are crouched (an obstacle course: 25-30 degrees more trunk lean than ordinary running's 5-12).
    "CMU_Jog":     dict(src="16_35", t=(0.1, 1.36), cycle="R", open=0.35),
    "CMU_Run":     dict(src="09_01", t=(0.05, 1.24), cycle="R", open=0.25),
    "CMU_RunFast": dict(src="16_46", t=(0.1, 0.9), cycle="R", open=0.2),
    # a boxer's guard between punches (subject 14, "boxing", 9.1-10.6 s): weight rocking on the balls of the feet,
    # knees soft, hips 2-6 cm under standing height, feet ~0.45 m apart. Mirrored (the actor stands right foot
    # forward) so the left foot leads, as in the game's orthodox stance; looped in place.
    # getting up (subjects 139/140, "get up from ground"): from lying on the back (sits up, turns onto a hand and
    # knee, stands - 140_08) and from lying face down (hands and knees, one foot forward, stands - 139_16). Turned
    # so the body lies along +Z as it lands in the game: on the back with the feet toward +Z (it fell backwards),
    # face down with the head toward +Z (it fell forwards).
    "CMU_RiseBack":  dict(src="140_08", t=(0.6, 6.3), face="feet", open=0.8),
    "CMU_RiseFront": dict(src="139_16", t=(1.0, 4.4), face="crown", open=0.8),
    "CMU_Guard":   dict(src="14_01", t=(9.13, 10.58), loop=True, face="head", mirror=True, open=0.1, fps=30),
    # kicks (subject 135, karate "martial arts walks"): one left-leg kick cut from each walk, from the guard
    # before it to the foot back down - a front kick (mae-geri, 135_04 at 4.87 s: a chambered knee, then the ball
    # of the foot driven straight out at the belly) and a roundhouse (mawashi-geri, 135_07 at 3.69 s: the hip
    # turns over and the shin whips round at head/rib height). Fists closed.
    # Each cut runs from a quarter second before the foot leaves the floor to just after it lands. The actor kicks
    # with his rear leg from a long right-foot-forward stance; mirrored, it is the rear (right) leg's kick from the
    # game's orthodox left-forward guard. It is pinned to the standing foot ('anchor': the walk's forward travel
    # is removed, so the kick is thrown off the planted foot) and its origin is put under the hips at the moment
    # the kicking foot passes beneath them ('origin': the chamber, where the game starts the kick from its guard;
    # the cut reports that frame).
    "CMU_FrontKick": dict(src="135_04", t=(4.20, 5.44), face="head", open=0.05, mirror=True, anchor="LeftFoot", origin="RightFoot"),
    "CMU_Roundhouse": dict(src="135_07", t=(2.98, 4.37), face="head", open=0.05, mirror=True, anchor="LeftFoot", origin="RightFoot"),
    # jump kick (subject 75, "jump kick"): a standing flying front kick - a crouch, both feet off at 1.88 s with the
    # left knee tucked up, the right foot fully out at 2.00 s with the hips 1.3 m up, landing at 2.12-2.22 s. It
    # covers ~2 m forward: played with root motion, the fighter flies at the man in front of him.
    # The actor is no martial artist: his knees bend sideways and twist, the kicking knee is still bent 31 degrees at
    # the hit and both feet are pointed like a dancer's (148 degrees shin to toe) - cleaned by fix_legs.
    "CMU_JumpKick": dict(src="75_16", t=(1.40, 2.60), face="travel", open=0.05,
                         fix_legs=dict(kick="Right", hit=1.973, knee=12, ankle=30, strike_ankle=22, across=0.6, height=0.22)),
}

# BVH joint -> Mixamo name used by convert_clips.py
MAP = {"Hips": "Hips", "Spine": "Spine", "Spine1": "Spine2", "Neck": "Neck", "Head": "Head"}
for S, s in (("Left", "L"), ("Right", "R")):
    MAP.update({f"{S}Shoulder": f"{S}Shoulder", f"{S}Arm": f"{S}Arm", f"{S}ForeArm": f"{S}ForeArm", f"{S}Hand": f"{S}Hand",
                f"{S}HandIndex1": f"{S}HandIndex1", f"{S}FingerBase": f"{S}HandRing1",
                f"{S}UpLeg": f"{S}UpLeg", f"{S}Leg": f"{S}Leg", f"{S}Foot": f"{S}Foot", f"{S}ToeBase": f"{S}ToeBase"})

C = np.array([[1, 0, 0], [0, 0, 1], [0, -1, 0]], float)   # Blender -> game; BVH (Y up, faces +Z) is game space


def to_blender(R=None, p=None):
    if R is not None: return np.einsum("ji,...jk,kl->...il", C, R, C)   # C^T R C
    return p @ C                                                        # C^T p for row vectors


def _twist(Rm, axis):
    """The part of rotation Rm about axis (swing-twist): its signed angle in radians."""
    q = Rot.from_matrix(Rm).as_quat()             # x, y, z, w
    pr = np.dot(q[:3], axis)
    return 2 * np.arctan2(pr, q[3])


def fix_legs(Rs, Ps, RT, PT, o, hit, name, k):
    """Cleans the legs of an amateur capture, in place (world rotations Rs[n, b] and positions Ps[n, b] of the MAP
    bones; RT/PT the rest pose): every knee is made a pure hinge (the capture's sideways bend and twist at the knee
    removed - the hip, knee and foot then lie in one plane, the knee pointing where the thigh points); the kicking
    leg (o["kick"]) is straightened towards o["knee"] degrees at the hit, blended in over the frames before it and out
    after; and each foot's bend from its rest angle on the shin is capped (o["ankle"], and o["strike_ankle"] for the
    kicking foot at the hit - a ball-of-the-foot strike, not a pointed toe). Then the kicking leg, whole, is swung at
    the hip so the foot drives straight out in front: at the hit it is o["across"] of the way from the hip's line to
    the body's centre line, o["height"] m above the hips (k: metres per unit)."""
    names = list(MAP)
    n = Rs.shape[0]
    def ix(b): return names.index(b)
    for S in ("Left", "Right"):
        th, sh, ft, to = ix(f"{S}UpLeg"), ix(f"{S}Leg"), ix(f"{S}Foot"), ix(f"{S}ToeBase")
        rel0 = RT[th].T @ RT[sh]                                          # knee at rest
        D = np.array([rel0.T @ (Rs[f, th].T @ Rs[f, sh]) for f in range(n)])
        rv = Rot.from_matrix(D).as_rotvec()
        # the hinge axis: the knee's dominant rotation axis over the clip
        _, _, vt = np.linalg.svd(rv); axis = vt[0]
        if np.dot(rv.sum(0), axis) < 0: axis = -axis                      # flexion positive
        ang = np.array([_twist(D[f], axis) for f in range(n)])
        ang = np.maximum(ang, np.radians(2))                              # no hyperextension
        if S == o["kick"]:
            f_idx = np.arange(n)
            w = np.clip(1 - np.maximum(hit - f_idx - 1, f_idx - hit - 1.5) / 4.0, 0, 1)   # full at the hit, ~4 frames each side
            w = w * w * (3 - 2 * w)
            tgt = np.radians(o["knee"])
            ang = np.where(ang > tgt, ang + (tgt - ang) * w, ang)
        else:
            w = np.zeros(n)
        old_bend = np.degrees(rv[:, :] @ axis)
        relF0 = RT[sh].T @ RT[ft]; relT0 = RT[ft].T @ RT[to]
        for f in range(n):
            relT = Rs[f, ft].T @ Rs[f, to]
            relF = Rs[f, sh].T @ Rs[f, ft]
            Rs[f, sh] = Rs[f, th] @ rel0 @ Rot.from_rotvec(axis * ang[f]).as_matrix()
            dF = Rot.from_matrix(relF0.T @ relF).as_rotvec(); a = np.linalg.norm(dF)
            cap = np.radians(o["ankle"] + (o["strike_ankle"] - o["ankle"]) * w[f])
            if a > cap: dF *= cap / a
            Rs[f, ft] = Rs[f, sh] @ relF0 @ Rot.from_rotvec(dF).as_matrix()
            Rs[f, to] = Rs[f, ft] @ relT
            # positions down the leg, from the hip
            for par, ch in ((th, sh), (sh, ft), (ft, to)):
                Ps[f, ch] = Ps[f, par] + Rs[f, par] @ (RT[par].T @ (PT[ch] - PT[par]))
        if S == o["kick"] and o.get("height") is not None:
            hp = ix("Hips"); hf = int(np.floor(hit)); fr = hit - hf
            # (the hit falls between frames: aim the frame before it, weighted to where the foot is at the hit)
            H = Ps[hf, th]; F = Ps[hf, ft]; L = np.linalg.norm(F - H)
            # the body's frame at the hit: forward is +Z (the cut faces its travel), up +Y
            want = np.array([H[0] + (Ps[hf, hp][0] - H[0]) * o["across"], Ps[hf, hp][1] + o["height"] / k, 0.0])
            dz2 = L * L - (want[0] - H[0]) ** 2 - (want[1] - H[1]) ** 2
            want[2] = H[2] + np.sqrt(max(dz2, 0.01 * L * L))
            a_, b_ = (F - H) / L, (want - H) / np.linalg.norm(want - H)
            ax = np.cross(a_, b_); sn = np.linalg.norm(ax)
            if sn > 1e-6:
                swing = ax / sn * np.arctan2(sn, np.dot(a_, b_))
                for f in range(n):
                    if w[f] <= 0: continue
                    Q = Rot.from_rotvec(swing * w[f]).as_matrix()
                    for b in (th, sh, ft, to): Rs[f, b] = Q @ Rs[f, b]
                    for par, ch in ((th, sh), (sh, ft), (ft, to)):
                        Ps[f, ch] = Ps[f, par] + Rs[f, par] @ (RT[par].T @ (PT[ch] - PT[par]))
                print(f"  {name} {S} leg swung {np.degrees(np.linalg.norm(swing)):.0f} deg at the hip: foot from "
                      f"{np.round((F - Ps[hf, hp]) * k, 2)} to {np.round((Ps[hf, ft] - Ps[hf, hp]) * k, 2)} m of the hips")
        hf = int(round(hit))
        print(f"  {name} {S} knee: hinge axis {np.round(axis, 2)}, bend at the hit {np.degrees(ang[min(hf, n - 1)]):.0f} deg "
              f"(capture {np.degrees(np.linalg.norm(rv[min(hf, n - 1)])):.0f}, of it off-hinge {np.degrees(np.linalg.norm(rv[min(hf, n - 1)] - axis * (rv[min(hf, n - 1)] @ axis))):.0f})")

def sole(P, sk, side, k):
    ank = P[:, sk.index(f"{side}Foot")] * k; toe = P[:, sk.index(f"{side}ToeBase")] * k
    return np.minimum(ank[:, 1] - 0.075, toe[:, 1])


def strikes(h):
    """Frames where a foot lands: its sole comes down through 2.5 cm (and was at least 4 cm up in the 0.3 s before,
    or the cut starts with it coming down)."""
    out = []
    for i in range(1, len(h)):
        if h[i - 1] >= 0.025 > h[i] and h[max(0, i - 36):i].max() > 0.035: out.append(i)
    return out


def build(name, o, data_dir, out_dir):
    s = o["src"]; sk = bvh.load(os.path.join(data_dir, f"{int(s.split('_')[0]):03d}", f"{s}.bvh"))
    # the T-pose (frame 0) stood up: its root put at the height that sets the soles on the floor (some sessions -
    # the get-ups - start their T-pose frame where the actor lies)
    t0 = sk.motion[0:1].copy(); t0[0, 0:3] = 0
    m0 = sk.motion; sk.motion = t0; PT, RT = sk.fk(); sk.motion = m0
    sole0 = min(PT[0, sk.index("LeftToeBase"), 1], PT[0, sk.index("LeftFoot"), 1] - 0.0)
    legH = -sole0
    P, R = sk.fk()
    k = 0.95 / legH                              # metres per BVH unit (a 0.95 m hip height)
    PT[0, :, 1] += legH
    fps = sk.fps
    i0, i1 = max(1, int(o["t"][0] * fps)), min(len(P) - 1, int(o["t"][1] * fps))
    if o.get("cycle"):
        side = "Left" if o["cycle"] == "L" else "Right"
        hs = [i for i in strikes(sole(P, sk, side, k)) if i0 <= i <= i1]
        if len(hs) < 2: raise SystemExit(f"{name}: fewer than two {side.lower()} strikes in the window ({hs})")
        i0, i1 = hs[0], hs[1]
    T = (i1 - i0) / fps
    rate = o.get("fps", 60 if o.get("cycle") else 30)       # cycles at 60 fps: a run's contact lasts ~0.2 s
    n = int(round(T * rate)) + 1
    tt = np.linspace(i0, i1, n)
    # heading: travel for cycles, else the hips' facing at the first frame
    hip = P[:, sk.index("Hips")]
    if o.get("mirror"):
        # left <-> right: reflect x, swap the sides' joints
        M = np.diag([-1.0, 1, 1])
        P = P @ M; R = np.einsum("ij,nbjk,kl->nbil", M, R, M)
        sw = list(range(len(sk.names)))
        for j, nm in enumerate(sk.names):
            for a, b in (("Left", "Right"), ("Right", "Left"), ("LHip", "RHip"), ("RHip", "LHip"), ("LThumb", "RThumb"), ("RThumb", "LThumb")):
                if nm.startswith(a): sw[j] = sk.names.index(b + nm[len(a):])
        P = P[:, sw]; R = R[:, sw]
        hip = P[:, sk.index("Hips")]
    if o.get("cycle"):
        d = hip[i1] - hip[i0]
    elif o.get("face") == "travel":
        d = hip[i1] - hip[i0]
    elif o.get("face") in ("feet", "crown"):
        # lying: the body's long axis, from the head to the hips (feet) or the other way
        d = P[i0, sk.index("Hips")] - P[i0, sk.index("Head")]
        if o["face"] == "crown": d = -d
    elif o.get("face") == "head":
        d = np.einsum("nij,j->ni", R[i0:i1, sk.index("Head")], [0, 0, 1.0]).mean(0)
    else:
        fwd = R[i0, sk.index("Hips")] @ np.array([0, 0, 1.0]); d = fwd
    yaw = np.arctan2(d[0], d[2]) if (o.get("cycle") or o.get("face")) else 0.0
    Ry = Rot.from_euler("y", -yaw).as_matrix()
    J = [sk.index(b) for b in MAP]
    Rw = np.einsum("ij,nbjk->nbik", Ry, R[:, J])
    Pw = np.einsum("ij,nbj->nbi", Ry, P[:, J])
    if o.get("anchor"):
        # keep that foot where it starts: every joint moves by the foot's horizontal drift, the other way
        a = list(MAP).index(o["anchor"])
        drift = Pw[:, a, :].copy(); drift -= drift[i0]; drift[:, 1] = 0
        Pw = Pw - drift[:, None, :]
    if o.get("origin"):
        # the hips, at the first frame the kicking foot is level with them going forward, are the clip's origin
        kf = list(MAP).index(o["origin"]); hp = list(MAP).index("Hips")
        ip = next((i for i in range(i0, i1 + 1) if Pw[i, kf, 2] >= Pw[i, hp, 2]), i0)
        org = Pw[ip, hp, :].copy(); org[1] = 0
        Pw = Pw - org[None, None, :]
        print(f"  {name}: origin at source frame {ip} = clip frame {(ip - i0) / (i1 - i0) * (n - 1):.1f} (30 fps)")
    # resample to 30 fps
    src_t = np.arange(len(P))
    Rs = np.zeros((n, len(J), 3, 3)); Ps = np.zeros((n, len(J), 3))
    for b in range(len(J)):
        sl = Slerp(src_t[i0:i1 + 1], Rot.from_matrix(Rw[i0:i1 + 1, b]))
        Rs[:, b] = sl(tt).as_matrix()
        for c in range(3): Ps[:, b, c] = np.interp(tt, src_t, Pw[:, b, c])
    if o.get("cycle") or o.get("loop"):
        # close the loop: spread the last frame's mismatch with the first over the cycle
        w = np.linspace(0, 1, n)
        for b in range(len(J)):
            delta = Rot.from_matrix(Rs[0, b] @ Rs[-1, b].T)
            corr = Rot.from_rotvec(np.outer(w, delta.as_rotvec())).as_matrix()
            Rs[:, b] = np.einsum("nij,njk->nik", corr, Rs[:, b])
        # heights: close the loop; horizontal: every bone keeps the travel of the hips (made in-place later)
        drift = Ps[-1] - Ps[0]
        if o.get("cycle"): drift[:, 0] -= drift[0, 0]; drift[:, 2] -= drift[0, 2]
        Ps -= np.einsum("n,bi->nbi", w, drift)
    if o.get("fix_legs"):
        fix_legs(Rs, Ps, RT[0, J], PT[0, J], o["fix_legs"], (o["fix_legs"]["hit"] - i0 / fps) * rate, name, k)
    out = {"fps": rate, "frames": n, "rest": {}, "anim": {}, "loop": bool(o.get("cycle") or o.get("loop")), "inplace": bool(o.get("cycle")),
           "open": [[o.get("open", 0.4), o.get("open", 0.4)]] * n, "src": f"CMU {s}"}
    restR = to_blender(R=RT[0:1, J]); restP = to_blender(p=PT[0, J])
    animR = to_blender(R=Rs.reshape(-1, 3, 3)).reshape(n, len(J), 3, 3); animP = Ps @ C
    for bi, b in enumerate(MAP.values()):
        q = Rot.from_matrix(restR[0, bi]).as_quat()
        out["rest"][b] = {"q": [q[3], q[0], q[1], q[2]], "p": list(restP[bi])}
        qa = Rot.from_matrix(animR[:, bi]).as_quat()
        out["anim"][b] = {"q": qa[:, [3, 0, 1, 2]].tolist(), "p": animP[:, bi].tolist()}
    json.dump(out, open(os.path.join(out_dir, name + ".json"), "w"))
    trav = (hip[i1] - hip[i0]) * k
    print(f"{name:12s} {s:7s} frames {i0}-{i1} ({T:.2f}s, {n} at {rate} fps)  travel {np.hypot(trav[0], trav[2]):.2f} m "
          f"= {np.hypot(trav[0], trav[2]) / T:.2f} m/s, cadence {2 * 60 / T if o.get('cycle') else 0:.0f} steps/min")


if __name__ == "__main__":
    data_dir, out_dir = sys.argv[1], sys.argv[2]
    only = sys.argv[3:]
    os.makedirs(out_dir, exist_ok=True)
    for name, o in SPEC.items():
        if only and name not in only: continue
        build(name, o, data_dir, out_dir)
