"""
LAST BELL - environment assets: real materials (ambientCG) and prop models (Poly Haven), both CC0.

    python3 tools/env/fetch_env.py assets/env [names...]     (names: only those materials / models)

Materials (ambientCG, https://ambientcg.com, CC0): the colour and the OpenGL normal map of each, as
    <out>/materials/<Name>/albedo_1k.jpg, albedo_512.jpg, normal_1k.jpg, normal_512.jpg
The game samples them in world space (no texture coordinates needed), scaled so each one averages to the colour
the arena already gives that surface: the scenes keep their palette and gain real detail.

Models (Poly Haven, https://polyhaven.com, CC0): the 1k glTF of each, with only its colour texture kept (the game's
shader has no use for the roughness / metal / normal maps, which would triple the download), as
    <out>/models/<id>/<id>.gltf + <id>.bin (geometry), textures/<id>_diff_1k.jpg (desktop) and _512.jpg (phones)
The glTF itself references no texture (raylib, as built for the game, can't read JPEG): the game decodes it.
The Android build packs only the 512 textures (see android/LastBell.Android.csproj).

Needs: Python 3, Pillow, network access to ambientcg.com, api.polyhaven.com and dl.polyhaven.org.
"""
import io, json, os, sys, urllib.request, zipfile
from PIL import Image

OUT = sys.argv[1] if len(sys.argv) > 1 else "assets/env"

# game surface -> ambientCG material
MATERIALS = {
    "Concrete": "Concrete031",          # warehouse / construction slab
    "Grass": "Grass004",
    "Tiles": "Tiles141",                # rooftop terrace tiles
    "Asphalt": "Asphalt031",
    "Planks": "Planks037A",
    "Dirt": "Ground054",                # school playground
    "Brick": "Bricks059",
    "Metal": "CorrugatedSteel005",      # corrugated sheet (the ridges are in the normal map)
    "Plaster": "PaintedPlaster017",     # painted building walls
    "Wood": "Wood049",                  # crates, pallets, stalls
    "Bark": "Bark014",
    # clothing, mapped onto the characters in their own (bind-pose) space so the weave moves with the body
    "Cotton": "Fabric030",              # shirts: a fine plain weave
    "Twill": "Fabric061",               # trousers
    "Leather": "Leather030",            # shoes, straps
    "Check": "Fabric080",               # checked shirts (some of the gang)
}

# prop models (Poly Haven ids)
MODELS = [
    "wooden_crate_01", "barrel_03", "cardboard_box_01", "plastic_crate_02", "painted_wooden_bench",
    "SchoolDesk_01", "SchoolChair_01", "cement_bag", "hanging_industrial_lamp", "plastic_monobloc_chair_01",
    "brass_pot_01", "propane_tank", "old_tyre",
]

UA = {"User-Agent": "LastBell-asset-fetch/1.0"}


def get(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=120) as r:
        return r.read()


def jpg(img, path, size, q=84):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    im = img.convert("RGB")
    if im.size != (size, size) and im.size[0] == im.size[1]: im = im.resize((size, size), Image.LANCZOS)
    elif im.size[0] != size: im = im.resize((size, round(im.size[1] * size / im.size[0])), Image.LANCZOS)
    im.save(path, quality=q, optimize=True)


def material(name, acg):
    z = zipfile.ZipFile(io.BytesIO(get(f"https://ambientcg.com/get?file={acg}_1K-JPG.zip")))
    pick = lambda suffix: next(n for n in z.namelist() if n.endswith(suffix))
    col = Image.open(io.BytesIO(z.read(pick("_Color.jpg"))))
    nrm = Image.open(io.BytesIO(z.read(pick("_NormalGL.jpg"))))
    d = os.path.join(OUT, "materials", name)
    jpg(col, f"{d}/albedo_1k.jpg", 1024); jpg(col, f"{d}/albedo_512.jpg", 512)
    jpg(nrm, f"{d}/normal_1k.jpg", 1024, 90); jpg(nrm, f"{d}/normal_512.jpg", 512, 90)
    print(f"material {name:9s} <- ambientCG {acg}")


def model(pid):
    files = json.loads(get(f"https://api.polyhaven.com/files/{pid}"))
    g = files["gltf"]["1k"]["gltf"]
    gl = json.loads(get(g["url"]))
    d = os.path.join(OUT, "models", pid)
    os.makedirs(f"{d}/textures", exist_ok=True)
    diff = None
    for rel, info in g["include"].items():
        if rel.endswith(".bin"):
            open(f"{d}/{os.path.basename(rel)}", "wb").write(get(info["url"]))
        elif "_diff_" in rel:
            diff = Image.open(io.BytesIO(get(info["url"])))
    # the glTF keeps no textures at all: raylib (as built for the game) can't read JPEG, so the game decodes the
    # colour texture itself (textures/<id>_diff_1k.jpg on desktop, _512 on phones) and puts it on the model
    gl.pop("images", None); gl.pop("textures", None); gl.pop("samplers", None)
    for m in gl.get("materials", []):
        for k in ("normalTexture", "occlusionTexture", "emissiveTexture"): m.pop(k, None)
        pbr = m.get("pbrMetallicRoughness", {})
        pbr.pop("metallicRoughnessTexture", None); pbr.pop("baseColorTexture", None)
    for b in gl.get("buffers", []): b["uri"] = os.path.basename(b["uri"])
    if diff is None: raise SystemExit(f"{pid}: no colour texture")
    jpg(diff, f"{d}/textures/{pid}_diff_1k.jpg", 1024); jpg(diff, f"{d}/textures/{pid}_diff_512.jpg", 512)
    json.dump(gl, open(f"{d}/{pid}.gltf", "w"), separators=(",", ":"))
    print(f"model    {pid}")


if __name__ == "__main__":
    only = sys.argv[2:]                 # optional: just these materials / models
    for name, acg in MATERIALS.items():
        if not only or name in only: material(name, acg)
    for pid in MODELS:
        if not only or pid in only: model(pid)
    with open(os.path.join(OUT, "CREDITS.txt"), "w") as f:
        f.write("Environment assets - all CC0 (public domain), credited with thanks though not required.\n\n")
        f.write("Materials from ambientCG (https://ambientcg.com):\n")
        for name, acg in MATERIALS.items(): f.write(f"  {name:9s} {acg}  https://ambientcg.com/view?id={acg}\n")
        f.write("\nModels from Poly Haven (https://polyhaven.com):\n")
        for pid in MODELS: f.write(f"  {pid}  https://polyhaven.com/a/{pid}\n")
    print("wrote", OUT)
