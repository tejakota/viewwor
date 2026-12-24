"""Minimal BVH reader with forward kinematics (numpy). Used to bring CMU motion capture (cgspeed's 2010 BVH
release: frame 0 is a T-pose, 120 fps, Y up, units of 1/0.45 cm) into the motion pipeline.

    from bvh import load
    sk = load("09_01.bvh")          # sk.names, sk.parent, sk.fps
    P, R = sk.fk()                  # P (frames, joints, 3) world positions, R (frames, joints, 3, 3) world rotations
"""
import numpy as np


def _rot(axis, deg):
    a = np.radians(deg); c, s = np.cos(a), np.sin(a)
    n = a.shape[0]
    R = np.zeros((n, 3, 3)); R[:, 0, 0] = R[:, 1, 1] = R[:, 2, 2] = 1
    i, j = {"X": (1, 2), "Y": (2, 0), "Z": (0, 1)}[axis]
    R[:, i, i] = c; R[:, j, j] = c; R[:, i, j] = -s; R[:, j, i] = s
    return R


class Skeleton:
    def __init__(self):
        self.names, self.parent, self.offset, self.channels = [], [], [], []
        self.fps = 120.0
        self.motion = None

    def index(self, name): return self.names.index(name)

    def fk(self, frames=None):
        M = self.motion if frames is None else self.motion[frames]
        n = M.shape[0]; J = len(self.names)
        P = np.zeros((n, J, 3)); R = np.zeros((n, J, 3, 3))
        col = 0
        for j in range(J):
            loc = np.tile(np.eye(3), (n, 1, 1)); pos = np.tile(np.array(self.offset[j], float), (n, 1))
            for ch in self.channels[j]:
                v = M[:, col]; col += 1
                if ch.endswith("position"): pos[:, "XYZ".index(ch[0])] = v + (self.offset[j]["XYZ".index(ch[0])] if False else 0)
                else: loc = loc @ _rot(ch[0], v)
            p = self.parent[j]
            if p < 0:
                R[:, j] = loc; P[:, j] = pos
            else:
                R[:, j] = R[:, p] @ loc
                P[:, j] = P[:, p] + np.einsum("nij,nj->ni", R[:, p], pos)
        return P, R


def load(path):
    sk = Skeleton()
    lines = open(path).read().split("\n")
    stack = []; i = 0; ends = 0
    while i < len(lines):
        t = lines[i].strip().split()
        i += 1
        if not t: continue
        if t[0] in ("ROOT", "JOINT"):
            sk.names.append(t[1]); sk.parent.append(stack[-1] if stack else -1)
            sk.offset.append([0, 0, 0]); sk.channels.append([])
            stack.append(len(sk.names) - 1)
        elif t[0] == "End":
            # end sites: skip their block
            depth = 0
            while True:
                s = lines[i].strip(); i += 1
                if s == "{": depth += 1
                elif s == "}":
                    depth -= 1
                    if depth == 0: break
        elif t[0] == "OFFSET":
            sk.offset[stack[-1]] = [float(x) for x in t[1:4]]
        elif t[0] == "CHANNELS":
            sk.channels[stack[-1]] = t[2:]
        elif t[0] == "}":
            stack.pop()
        elif t[0] == "MOTION":
            n = int(lines[i].split()[1]); ft = float(lines[i + 1].split()[2]); i += 2
            sk.fps = round(1.0 / ft)
            sk.motion = np.array([[float(x) for x in l.split()] for l in lines[i:i + n] if l.strip()])
            break
    return sk
