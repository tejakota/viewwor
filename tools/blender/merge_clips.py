"""Adds the clips of one .lbc (and its .json events) to another, replacing clips of the same name.

    python3 tools/blender/merge_clips.py assets/clips.lbc assets/clips.json /tmp/cmu.lbc /tmp/cmu.json
"""
import sys, struct, json


def read(path):
    out = []
    with open(path, "rb") as f:
        assert f.read(4) == b"LBC1"
        n, slots = struct.unpack("<ii", f.read(8))
        for _ in range(n):
            ln = f.read(1)[0]; name = f.read(ln).decode()
            fps, frames, loop = struct.unpack("<fii", f.read(12))
            body = f.read(frames * (slots * 16 + 12 + 8))
            out.append((name, fps, frames, loop, body))
    return out, slots


dst, dstj, src, srcj = sys.argv[1:5]
a, slots = read(dst); b, s2 = read(src)
assert slots == s2
names = {c[0] for c in b}
clips = [c for c in a if c[0] not in names] + b
with open(dst, "wb") as f:
    f.write(b"LBC1"); f.write(struct.pack("<ii", len(clips), slots))
    for name, fps, frames, loop, body in clips:
        nb = name.encode(); f.write(struct.pack("<B", len(nb))); f.write(nb)
        f.write(struct.pack("<fii", fps, frames, loop)); f.write(body)
meta = json.load(open(dstj)); meta.update(json.load(open(srcj)))
json.dump(meta, open(dstj, "w"), indent=1)
print(f"{dst}: {len(clips)} clips ({', '.join(c[0] for c in b)} added or replaced)")
