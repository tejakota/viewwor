"""make_game_glb.py <character.glb> <out.glb>
Slims a CharacterKit GLB down to what the game's kit-character loader (src/Fighters/KitChar.cs) reads:
  - every primitive with POSITION, NORMAL, TEXCOORD_0, JOINTS_0, WEIGHTS_0 (tangents are derived in the shader)
  - the skin (joints, inverse bind matrices) and its nodes, untouched
  - only the face shapes the game drives (blink, brows, jaw, mouth), positions only
  - colour / normal / occlusion-roughness textures re-encoded small (JPEG; PNG where there is alpha)
Any GLB that follows the same standard (Mixamo-named skeleton, T-pose, +Y up, facing +Z, metres) goes through it."""
import sys, json, struct, io
import numpy as np
from PIL import Image
SRC, DST = sys.argv[1:3]
FACE = ["eyeBlinkLeft", "eyeBlinkRight", "jawOpen", "browDownLeft", "browDownRight", "browInnerUp", "eyeWideLeft", "eyeWideRight",
        "eyeSquintLeft", "eyeSquintRight", "mouthFrownLeft", "mouthFrownRight", "mouthStretchLeft", "mouthStretchRight",
        "noseSneerLeft", "noseSneerRight", "mouthSmileLeft", "mouthSmileRight", "mouthPressLeft", "mouthPressRight"]
CT = {5120: ('b', 1), 5121: ('B', 1), 5122: ('h', 2), 5123: ('H', 2), 5125: ('I', 4), 5126: ('f', 4)}
NC = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}
f = open(SRC, 'rb'); f.read(12); n, = struct.unpack('<I', f.read(4)); f.read(4); J = json.loads(f.read(n)); bl, = struct.unpack('<I', f.read(4)); f.read(4); BIN = f.read(bl)

def view(i): bv = J['bufferViews'][i]; return BIN[bv.get('byteOffset', 0):bv.get('byteOffset', 0) + bv['byteLength']], bv.get('byteStride')
def read(ai):
    a = J['accessors'][ai]; ch, sz = CT[a['componentType']]; nc = NC[a['type']]; cnt = a['count']
    if 'bufferView' in a:
        raw, stride = view(a['bufferView']); off = a.get('byteOffset', 0)
        if stride and stride != sz * nc:
            arr = np.array([np.frombuffer(raw, dtype='<' + ch, count=nc, offset=off + i * stride) for i in range(cnt)])
        else: arr = np.frombuffer(raw, dtype='<' + ch, count=cnt * nc, offset=off).reshape(cnt, nc).copy()
    else: arr = np.zeros((cnt, nc), dtype='<' + ch)
    if 'sparse' in a:
        s = a['sparse']; ich, isz = CT[s['indices']['componentType']]; raw, _ = view(s['indices']['bufferView'])
        idx = np.frombuffer(raw, dtype='<' + ich, count=s['count'], offset=s['indices'].get('byteOffset', 0))
        raw, _ = view(s['values']['bufferView']); val = np.frombuffer(raw, dtype='<' + ch, count=s['count'] * nc, offset=s['values'].get('byteOffset', 0)).reshape(-1, nc)
        arr[idx] = val
    return arr, a

out = bytearray(); views = []; accs = []
def put_view(b, target=None):
    while len(out) % 4: out.append(0)
    v = {"buffer": 0, "byteOffset": len(out), "byteLength": len(b)}
    if target: v["target"] = target
    out.extend(b); views.append(v); return len(views) - 1
def put_acc(arr, typ, ctype, target=None, minmax=False):
    arr = np.ascontiguousarray(arr, dtype='<' + CT[ctype][0]); a = {"bufferView": put_view(arr.tobytes(), target), "componentType": ctype, "count": len(arr), "type": typ}
    if minmax: a["min"] = [float(x) for x in arr.min(0)]; a["max"] = [float(x) for x in arr.max(0)]
    accs.append(a); return len(accs) - 1

images = []; img_map = {}
def put_image(tex_index, kind, big):
    if tex_index is None: return None
    src = J['textures'][tex_index]['source']; key = (src, kind)
    if key in img_map: return img_map[key]
    im = J['images'][src]; raw, _ = view(im['bufferView']); pil = Image.open(io.BytesIO(raw)); lim = big if kind != 'orm' else max(256, big // 2)
    alpha = kind == 'alpha'; pil = pil.convert('RGBA' if alpha else 'RGB')
    if max(pil.size) > lim: s = lim / max(pil.size); pil = pil.resize((max(1, round(pil.width * s)), max(1, round(pil.height * s))), Image.LANCZOS)
    bio = io.BytesIO()
    if alpha: pil.save(bio, 'PNG'); mime = 'image/png'
    else: pil.save(bio, 'JPEG', quality=92 if kind == 'normal' else 88, subsampling=0 if kind == 'normal' else 2); mime = 'image/jpeg'
    images.append({"bufferView": put_view(bio.getvalue()), "mimeType": mime, "name": f"{im.get('name', 'img')}_{kind}"}); img_map[key] = len(images) - 1; return img_map[key]

mats = []
for m in J.get('materials', []):
    pbr = m.get('pbrMetallicRoughness', {}); name = m['name']; big = 1024 if name in ('Skin', 'HairLocks') else 512
    alpha = m.get('alphaMode') in ('MASK', 'BLEND') or name == 'Lashes'
    o = {"name": name, "pbrMetallicRoughness": {"baseColorFactor": pbr.get('baseColorFactor', [1, 1, 1, 1]), "metallicFactor": 0.0, "roughnessFactor": pbr.get('roughnessFactor', 0.7)}}
    t = put_image(pbr.get('baseColorTexture', {}).get('index'), 'alpha' if alpha else 'color', 256 if alpha else big)
    if t is not None: o["pbrMetallicRoughness"]["baseColorTexture"] = {"index": t}
    t = put_image(m.get('normalTexture', {}).get('index'), 'normal', big)
    if t is not None: o["normalTexture"] = {"index": t}
    t = put_image(pbr.get('metallicRoughnessTexture', {}).get('index'), 'orm', big)
    if t is not None: o["pbrMetallicRoughness"]["metallicRoughnessTexture"] = {"index": t}
    if alpha: o["alphaMode"] = "MASK"; o["alphaCutoff"] = 0.4
    mats.append(o)

meshes = []; nt = 0
for m in J['meshes']:
    names = m.get('extras', {}).get('targetNames', []); keep = [(names.index(k), k) for k in FACE if k in names]; prims = []
    for p in m['primitives']:
        at = p['attributes']; pos, _ = read(at['POSITION']); q = {"attributes": {}, "mode": p.get('mode', 4)}
        q["attributes"]["POSITION"] = put_acc(pos, "VEC3", 5126, 34962, True)
        q["attributes"]["NORMAL"] = put_acc(read(at['NORMAL'])[0], "VEC3", 5126, 34962)
        q["attributes"]["TEXCOORD_0"] = put_acc(read(at['TEXCOORD_0'])[0].astype('<f4'), "VEC2", 5126, 34962)
        q["attributes"]["JOINTS_0"] = put_acc(read(at['JOINTS_0'])[0], "VEC4", 5121, 34962)
        w = read(at['WEIGHTS_0'])[0].astype('<f4'); w /= np.maximum(w.sum(1, keepdims=True), 1e-8); q["attributes"]["WEIGHTS_0"] = put_acc(w, "VEC4", 5126, 34962)
        idx = read(p['indices'])[0].ravel(); assert len(pos) < 65536, "a primitive over 65535 vertices needs splitting"
        q["indices"] = put_acc(idx.reshape(-1, 1), "SCALAR", 5123, 34963)
        if 'material' in p: q["material"] = p['material']
        if keep and 'targets' in p:
            q["targets"] = []
            for ti, _ in keep:
                d = read(p['targets'][ti]['POSITION'])[0].astype('<f4'); q["targets"].append({"POSITION": put_acc(d, "VEC3", 5126, None, True)}); nt += 1
        prims.append(q)
    mo = {"name": m['name'], "primitives": prims}
    if keep: mo["extras"] = {"targetNames": [k for _, k in keep]}; mo["weights"] = [0.0] * len(keep)
    meshes.append(mo)
skins = []
for s in J['skins']:
    ibm = read(s['inverseBindMatrices'])[0]; skins.append({"joints": s['joints'], "inverseBindMatrices": put_acc(ibm, "MAT4", 5126), "name": s.get('name', 'skin')})
    if 'skeleton' in s: skins[-1]['skeleton'] = s['skeleton']
G = {"asset": {"version": "2.0", "generator": "CharacterKit make_game_glb"}, "scene": J.get('scene', 0), "scenes": J['scenes'], "nodes": J['nodes'], "meshes": meshes, "skins": skins,
     "materials": mats, "textures": [{"source": i} for i in range(len(images))], "images": images, "accessors": accs, "bufferViews": views, "buffers": [{"byteLength": len(out)}]}
js = json.dumps(G, separators=(',', ':')).encode(); js += b' ' * (-len(js) % 4)
while len(out) % 4: out.append(0)
with open(DST, 'wb') as o:
    o.write(struct.pack('<4sII', b'glTF', 2, 12 + 8 + len(js) + 8 + len(out))); o.write(struct.pack('<I4s', len(js), b'JSON')); o.write(js); o.write(struct.pack('<I4s', len(out), b'BIN\0')); o.write(out)
tris = sum(a['count'] for m in meshes for p in m['primitives'] for a in [accs[p['indices']]]) // 3
print(f"{DST}: {len(out) // 1024} KB, {tris} triangles, {len(images)} textures, {nt} face-shape tracks, {len(skins[0]['joints'])} joints")
