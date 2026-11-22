"""Builds the app's built-in 3D heads, assets/face/head-female.glb and head-male.glb, from MakeHuman's CC0 assets.

Run with Blender (headless) and the MPFB 2 extension installed:

    blender -b --python tools/head-asset/build_head.py -- \
        --system-assets makehuman_system_assets_cc0.zip --faceunits faceunits01.zip \
        --variant female --out assets/face/head-female.glb
    (and again with --variant male --out assets/face/head-male.glb)

What it does:
  1. installs the two MakeHuman asset packs into MPFB's user data folder, if they are not there yet;
  2. makes an adult woman or man (MPFB, --variant), with skin, eyes, eyebrows, eyelashes, teeth, tongue and hair, and the default
     MakeHuman rig (which has head, neck and eye bones), using the simple "game engine" materials;
  3. loads MakeHuman's ARKit face units (faceunits01, CC0) and copies them to the eyes, brows, lashes, teeth and hair;
  4. mixes them into the shape keys the app uses: aa, ih, ou, ee, oh, fv, blink, lookUp, lookDown, lookLeft,
     lookRight, and removes the rest;
  5. removes MakeHuman's helper geometry and the body hidden under the top, cuts everything at the upper chest
     (a bust: head, neck, shoulders and a clothed upper chest), recolours the hair, scales textures to at most 1024 px;
  6. exports a glTF binary with shape keys and skin, then sets the materials' alpha modes (skin, teeth, tongue and top
     opaque, hair cut out, brows, lashes and eyes blended), tints skin and top, and writes title, author and licence
     into asset.extras.

Both heads are original MakeHuman characters: only generic choices (hair, colours, eyebrows, age) are made here, with
no photo or face reference of any real person.

Everything used is CC0 (MakeHuman system assets and faceunits01), so the result can be bundled with the app.
Blender and MPFB are needed only to rebuild the file; the app only reads it.
"""

import argparse
import json
import os
import struct
import sys

import addon_utils
import bmesh
import bpy

MPFB = "bl_ext.user_default.mpfb"

# The two humans. Values are MakeHuman's macro sliders (0–1); body parts, skin and clothes from the CC0 system assets.
# Colours are linear RGB multipliers. hair_tint maps the hair texture's brightness onto a colour from root to tip.
VARIANTS = {
    "female": {
        "title": "Tête intégrée (femme)",
        "phenotype": {
            "gender": 0.0, "age": 0.45, "muscle": 0.5, "weight": 0.42, "proportions": 0.6, "height": 0.5,
            "cupsize": 0.5, "firmness": 0.5, "race": {"asian": 0.2, "caucasian": 0.6, "african": 0.2},
        },
        "eyebrows": "eyebrow006/eyebrow006.mhclo",
        "hair": "long01/long01.mhclo",
        "hair_tint": {"root": (0.16, 0.085, 0.045), "tip": (0.50, 0.30, 0.15)},
        "skin": "young_caucasian_female/young_caucasian_female.mhmat",
        "skin_tint": (1.0, 0.90, 0.80),
        "eyes_material": None,                       # the eyes' default, brown
        "top": "female_elegantsuit01/female_elegantsuit01.mhclo",
        "top_tint": (1.0, 1.0, 1.0),
    },
    "male": {
        "title": "Tête intégrée (homme)",
        "phenotype": {
            "gender": 1.0, "age": 0.45, "muscle": 0.55, "weight": 0.48, "proportions": 0.6, "height": 0.5,
            "cupsize": 0.5, "firmness": 0.5, "race": {"asian": 0.2, "caucasian": 0.6, "african": 0.2},
        },
        "eyebrows": "eyebrow010/eyebrow010.mhclo",
        "hair": "short02/short02.mhclo",
        "hair_tint": {"root": (0.07, 0.04, 0.025), "tip": (0.09, 0.055, 0.035)},
        "skin": "young_caucasian_male/young_caucasian_male.mhmat",
        "skin_tint": (1.0, 0.95, 0.90),
        "eyes_material": "materials/grey.mhmat",
        "top": "male_casualsuit01/male_casualsuit01.mhclo",
        "top_tint": (0.35, 0.38, 0.55),
    },
}
EYES_UUID = "2c12f43b-1303-432c-b7ce-d78346baf2e6"   # high-poly eyes, for an alternative eye material
COMMON_PARTS = {
    "eyes": "high-poly/high-poly.mhclo",
    "eyelashes": "eyelashes01/eyelashes01.mhclo",
    "teeth": "teeth_base/teeth_base.mhclo",
    "tongue": "tongue01/tongue01.mhclo",
}
RIG = "default_no_toes"

# Shape keys the app uses, as mixes of ARKit face units (weights 0–1).
EXPRESSIONS = {
    "aa": {"jawOpen": 0.55, "mouthLowerDownLeft": 0.25, "mouthLowerDownRight": 0.25,
           "mouthUpperUpLeft": 0.1, "mouthUpperUpRight": 0.1},
    "ih": {"jawOpen": 0.12, "mouthStretchLeft": 0.45, "mouthStretchRight": 0.45, "mouthSmileLeft": 0.35,
           "mouthSmileRight": 0.35, "mouthUpperUpLeft": 0.15, "mouthUpperUpRight": 0.15},
    "ee": {"jawOpen": 0.3, "mouthStretchLeft": 0.35, "mouthStretchRight": 0.35, "mouthLowerDownLeft": 0.25,
           "mouthLowerDownRight": 0.25, "mouthSmileLeft": 0.1, "mouthSmileRight": 0.1},
    "oh": {"jawOpen": 0.4, "mouthFunnel": 0.65, "mouthPucker": 0.15},
    "ou": {"jawOpen": 0.12, "mouthPucker": 0.85, "mouthFunnel": 0.3},
    "fv": {"jawOpen": 0.05, "mouthRollLower": 0.7, "mouthUpperUpLeft": 0.25, "mouthUpperUpRight": 0.25,
           "mouthPressLeft": 0.2, "mouthPressRight": 0.2},
    "blink": {"eyeBlinkLeft": 1.0, "eyeBlinkRight": 1.0},
    "lookUp": {"eyeLookUpLeft": 1.0, "eyeLookUpRight": 1.0},
    "lookDown": {"eyeLookDownLeft": 1.0, "eyeLookDownRight": 1.0},
    "lookLeft": {"eyeLookOutLeft": 1.0, "eyeLookInRight": 1.0},
    "lookRight": {"eyeLookInLeft": 1.0, "eyeLookOutRight": 1.0},
}

MAX_TRIANGLES = 45_000
HAIR_NAMES = ("ponytail", "bob", "short", "long", "braid", "afro")
HAIR_CUTOFF = 0.35
EYE_NAMES = ("high-poly", "low-poly")
MAX_TEXTURE = 1024
CUT_BELOW_NECK = 0.32   # metres below the neck's base: under the upper chest, below the app's bust framing


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--system-assets", required=True)
    p.add_argument("--faceunits", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--variant", choices=sorted(VARIANTS), default="female")
    p.add_argument("--hair", help="override the variant's hair (.mhclo path under hair/), to compare cuts")
    return p.parse_args(argv)


def log(*a):
    print("[build_head]", *a, flush=True)


def mpfb(module):
    return __import__(f"{MPFB}.services.{module}", fromlist=["*"])


def install_packs(args):
    location = mpfb("locationservice").LocationService
    assets = mpfb("assetservice").AssetService
    data = location.get_user_data()
    for zip_path, probe in ((args.system_assets, os.path.join("skins", "young_caucasian_female")),
                            (args.faceunits, os.path.join("targets", "faceunits", "jawOpen.target"))):
        if os.path.exists(os.path.join(data, probe)):
            log("already installed:", os.path.basename(zip_path))
            continue
        log("installing", zip_path, "into", data)
        error = assets.fix_and_extract_asset_pack_zip(os.path.abspath(zip_path), data)
        if error:
            raise SystemExit(f"could not install {zip_path}: {error}")
    assets.update_all_asset_lists()


def make_human(variant):
    human = mpfb("humanservice").HumanService
    info = human._create_default_human_info_dict()
    info["phenotype"] = variant["phenotype"]
    info["rig"] = RIG
    info.update(COMMON_PARTS)
    info["eyebrows"] = variant["eyebrows"]
    info["hair"] = variant["hair"]
    info["skin_mhmat"] = variant["skin"]
    info["skin_material_type"] = "GAMEENGINE"
    info["eyes_material_type"] = "GAMEENGINE"
    info["clothes_material_type"] = "GAMEENGINE"
    info["clothes"] = [variant["top"]]
    info["alternative_materials"] = {EYES_UUID: variant["eyes_material"]} if variant["eyes_material"] else {}
    settings = human.get_default_deserialization_settings()
    settings["subdiv_levels"] = 0
    settings["load_clothes"] = True
    settings["mask_helpers"] = True
    basemesh = human.deserialize_from_dict(info, settings)
    if basemesh is None:
        raise SystemExit("MPFB did not create the human")
    return basemesh


def children_meshes(basemesh):
    root = basemesh.parent or basemesh
    out = []
    stack = list(root.children)
    while stack:
        o = stack.pop()
        if o.type == 'MESH':
            out.append(o)
        stack.extend(o.children)
    return out


def add_face_units(basemesh):
    face = mpfb("faceservice").FaceService
    targets = mpfb("targetservice").TargetService
    targets.bake_targets(basemesh)              # the phenotype becomes the mesh itself
    face.load_targets(basemesh, load_microsoft_visemes=False, load_meta_visemes=False, load_arkit_faceunits=True)
    face.interpolate_targets(basemesh)          # to eyes, brows, lashes, teeth, tongue, hair
    keys = basemesh.data.shape_keys.key_blocks
    missing = sorted({u for mix in EXPRESSIONS.values() for u in mix} - set(keys.keys()))
    if missing:
        raise SystemExit(f"face units missing after loading faceunits01: {missing}")


def remove_helpers(basemesh):
    export = mpfb("exportservice").ExportService
    bpy.context.view_layer.objects.active = basemesh
    # Masks baked: MakeHuman's helpers and the body under the top (the clothes' delete groups) go away.
    export.bake_modifiers_remove_helpers(basemesh, bake_masks=True, bake_subdiv=False, remove_helpers=True, also_proxy=False)


def mix_expressions(obj):
    sk = obj.data.shape_keys
    if sk is None:
        return
    keys = sk.key_blocks
    units = [k for k in keys if k.name != "Basis"]
    for name, mix in EXPRESSIONS.items():
        # Every key, the mixes already made included (a new key starts at 1): only this mix's units count.
        for k in keys:
            k.value = 0.0
        present = False
        for unit, w in mix.items():
            if unit in keys:
                keys[unit].slider_max = max(keys[unit].slider_max, 1.0)
                keys[unit].value = w
                present = True
        if present:
            obj.shape_key_add(name=name, from_mix=True).value = 0.0
    for k in units:
        obj.shape_key_remove(k)
    for k in obj.data.shape_keys.key_blocks:
        k.value = 0.0


def neck_base_z(armature):
    bone = armature.data.bones.get("neck01")
    if bone is None:
        raise SystemExit("the rig has no neck01 bone")
    return (armature.matrix_world @ bone.head_local).z


def cut_below(obj, z):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    mw = obj.matrix_world
    doomed = [v for v in bm.verts if (mw @ v.co).z < z]
    bmesh.ops.delete(bm, geom=doomed, context='VERTS')
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()


def triangle_count(objs):
    return sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in objs)


def shrink_textures():
    for img in bpy.data.images:
        w, h = img.size
        if max(w, h) > MAX_TEXTURE:
            s = MAX_TEXTURE / max(w, h)
            log("scaling", img.name, f"{w}x{h} ->", int(w * s), int(h * s))
            img.scale(max(1, int(w * s)), max(1, int(h * s)))


def recolor_hair(meshes, tint):
    """Maps the hair texture's brightness onto a colour from root (top of the texture) to tip (bottom): MakeHuman's
    hair cards run root to tip along V. The alpha (the strands' cut-out) is kept."""
    import numpy as np
    images = set()
    for m in meshes:
        if not any(h in m.name.lower() for h in HAIR_NAMES):
            continue
        for slot in m.material_slots:
            if slot.material and slot.material.node_tree:
                for node in slot.material.node_tree.nodes:
                    if node.type == 'TEX_IMAGE' and node.image is not None:
                        images.add(node.image)
    for img in images:
        w, h = img.size
        if w == 0 or h == 0:
            continue
        px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
        lum = px[..., :3] @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
        visible = px[..., 3] > 0.1
        mean = float(lum[visible].mean()) if visible.any() else 0.5
        shade = np.clip(lum / max(mean, 1e-3), 0.0, 2.0)[..., None]
        v = np.linspace(0.0, 1.0, h, dtype=np.float32)[:, None, None]      # Blender rows go bottom (tip) to top (root)
        tip, root = np.array(tint["tip"], dtype=np.float32), np.array(tint["root"], dtype=np.float32)
        t = np.clip((v - 0.15) / 0.6, 0.0, 1.0)                              # lengths lighten over the lower part
        colour = tip + (root - tip) * t
        px[..., :3] = np.clip(colour * shade, 0.0, 1.0)
        img.pixels[:] = px.ravel()
        img.update()
        img.pack()
        log("recoloured hair texture", img.name, f"{w}x{h}")


def write_extras(path, title, variant):
    with open(path, "rb") as f:
        data = bytearray(f.read())
    json_len = struct.unpack_from("<I", data, 12)[0]
    doc = json.loads(data[20:20 + json_len].decode("utf-8"))
    # MPFB's game-engine materials all export as alpha-blended and double-sided. Skin, teeth and tongue are opaque
    # surfaces; hair is cut out (sharp strands, depth written); brows, lashes and eyes (their cornea) stay blended.
    for m in doc.get("materials", []):
        name = m.get("name", "").lower()
        if any(part in name for part in ("eyebrow", "eyelash")):
            m["alphaMode"] = "BLEND"
            m["doubleSided"] = True
        elif any(eye in name for eye in EYE_NAMES):
            m["alphaMode"] = "BLEND"           # the cornea is a transparent shell over the iris
            m["doubleSided"] = False
        elif any(hair in name for hair in HAIR_NAMES) and "suit" not in name:
            m["alphaMode"] = "MASK"
            m["alphaCutoff"] = HAIR_CUTOFF
            m["doubleSided"] = True
        else:
            m.pop("alphaMode", None)
            m.pop("alphaCutoff", None)
            m["doubleSided"] = False
        # Tints: the skin a little warmer, the top its colour (multiplied with the texture).
        tint = None
        if name.endswith(".body") or name == "body":     # MPFB names materials "<human>.<part>"
            tint = variant["skin_tint"]
        elif os.path.basename(os.path.dirname(variant["top"])).lower() in name:
            tint = variant["top_tint"]
        if tint is not None:
            pbr = m.setdefault("pbrMetallicRoughness", {})
            pbr["baseColorFactor"] = [tint[0], tint[1], tint[2], pbr.get("baseColorFactor", [1, 1, 1, 1])[3]]
        log("material", m.get("name"), m.get("alphaMode", "OPAQUE"), "tint" if tint else "")
    doc.setdefault("asset", {})["extras"] = {
        "title": title,
        "author": "MakeHuman (assets CC0), assemblée par tools/head-asset/build_head.py",
        "license": "CC0 1.0",
    }
    js = json.dumps(doc, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    js += b" " * ((4 - len(js) % 4) % 4)
    rest = data[20 + json_len:]
    out = bytearray(struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(js) + len(rest)))
    out += struct.pack("<II", len(js), 0x4E4F534A) + js + rest
    with open(path, "wb") as f:
        f.write(out)


def main():
    args = parse_args()
    addon_utils.enable(MPFB, default_set=True, persistent=False)
    install_packs(args)

    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)

    variant = dict(VARIANTS[args.variant])
    if args.hair:
        variant["hair"] = args.hair
    log("variant:", args.variant)
    basemesh = make_human(variant)
    armature = basemesh.parent if basemesh.parent and basemesh.parent.type == 'ARMATURE' else None
    if armature is None:
        raise SystemExit("the human has no rig")
    log("human created:", basemesh.name, "rig:", armature.name)

    add_face_units(basemesh)
    remove_helpers(basemesh)
    meshes = [basemesh] + [m for m in children_meshes(basemesh) if m != basemesh]
    for m in meshes:
        mix_expressions(m)
        log("shape keys on", m.name, ":", [k.name for k in m.data.shape_keys.key_blocks] if m.data.shape_keys else [])

    cut = neck_base_z(armature) - CUT_BELOW_NECK
    for m in meshes:
        cut_below(m, cut)
    meshes = [m for m in meshes if len(m.data.polygons) > 0]
    tris = triangle_count(meshes)
    log("triangles:", tris)
    if tris > MAX_TRIANGLES:
        raise SystemExit(f"{tris} triangles, more than {MAX_TRIANGLES}")

    recolor_hair(meshes, variant["hair_tint"])
    shrink_textures()

    for o in bpy.data.objects:
        o.select_set(o == armature or o in meshes)
    out = os.path.abspath(args.out)
    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.export_scene.gltf(
        filepath=out, export_format='GLB', use_selection=True,
        export_morph=True, export_morph_normal=True, export_skins=True, export_animations=False,
        export_apply=False, export_yup=True, export_texcoords=True, export_normals=True,
        export_materials='EXPORT', export_image_format='AUTO', export_extras=False)
    write_extras(out, variant["title"], variant)
    log("written", out, os.path.getsize(out), "bytes")


main()
