#!/usr/bin/env python3
"""Build Assets/Reachoreo/Robots/Companions/Sprout/sprout.glb: Fauna Robotics' Sprout as rigid links on a joint tree.

Input: a single-mesh Sprout glb (here: TRELLIS image-to-3D from Fauna's own front and side views,
References/Robots/sprout_front.png + sprout_side.png, CC BY 4.0, arXiv:2601.18963 Fig. 2).

Sprout is a robot, so every limb segment is one rigid piece: the mesh is cut into links at the joints and each
link becomes a glb node whose origin is its joint (no skinning). Joint places were found on the mesh from the lime
joint caps (ankles, knees, wrists, elbows, shoulders); hips, waist and neck from where the body narrows.
Each joint cap goes to the link below it, so a cap stays whole when the joint turns.

Scale: 1.07 m tall (Fauna spec). Frame: glTF, +Y up, +Z forward (Sprout's face), +X = Sprout's left.

Tree (joints in brackets, Fauna's layout: 2 DoF neck, 6 DoF arms + 1 DoF gripper, 5 DoF legs; one waist joint and
two eyebrows make up the 29):
  Sprout > pelvis > torso [waist pitch] > head [neck yaw, pitch]
                                       > upperarm_l/r [shoulder pitch, roll, yaw] > forearm_l/r [elbow]
                                         > hand_l/r [wrist yaw, pitch] (gripper)
                  > thigh_l/r [hip yaw, roll, pitch] > shin_l/r [knee] > foot_l/r [ankle pitch]

Usage: .venv/bin/python Tools/build_sprout_glb.py <sprout.glb from TRELLIS>
"""
import io
import json
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image

OUT = Path(__file__).resolve().parent.parent / "Assets/Reachoreo/Robots/Companions/Sprout/sprout.glb"
HEIGHT = 1.07

# Joint places (metres, Sprout's frame, x for its left side; the right side mirrors x). From the lime caps.
J = {
    "pelvis": (0.0, 0.550, 0.0),
    "torso": (0.0, 0.600, 0.0),
    "head": (0.0, 0.955, -0.010),
    "upperarm": (0.150, 0.905, -0.010),
    "forearm": (0.195, 0.715, 0.005),
    "hand": (0.190, 0.545, 0.050),
    "thigh": (0.090, 0.500, 0.000),
    "shin": (0.104, 0.296, 0.010),
    "foot": (0.100, 0.082, 0.010),
}
PARENT = {"pelvis": None, "torso": "pelvis", "head": "torso", "upperarm": "torso", "forearm": "upperarm",
          "hand": "forearm", "thigh": "pelvis", "shin": "thigh", "foot": "shin"}
CAP_RADIUS = {"forearm": 0.05, "hand": 0.035, "shin": 0.05, "foot": 0.04}   # caps that belong to the link below


def read_glb(path):
    d = Path(path).read_bytes()
    jl = struct.unpack_from("<I", d, 12)[0]
    g = json.loads(d[20:20 + jl])
    b = d[20 + jl + 8:]

    def view(i):
        v = g["bufferViews"][i]
        return b[v.get("byteOffset", 0):v.get("byteOffset", 0) + v["byteLength"]]

    def acc(i, dt, n):
        a = g["accessors"][i]
        return np.frombuffer(view(a["bufferView"]), dt, a["count"] * n, a.get("byteOffset", 0)).reshape(-1, n)

    p = g["meshes"][0]["primitives"][0]
    V = acc(p["attributes"]["POSITION"], np.float32, 3).astype(float)
    UV = acc(p["attributes"]["TEXCOORD_0"], np.float32, 2).astype(np.float32)
    ct = g["accessors"][p["indices"]]["componentType"]
    F = acc(p["indices"], {5125: np.uint32, 5123: np.uint16}[ct], 1).reshape(-1, 3).astype(int)
    img = Image.open(io.BytesIO(view(g["images"][0]["bufferView"]))).convert("RGB")
    return V, UV, F, img


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    V, UV, F, img = read_glb(sys.argv[1])
    s = HEIGHT / np.ptp(V[:, 1])
    V = (V - [0, V[:, 1].min(), 0]) * s
    C = V[F].mean(1)
    x, y, z = C[:, 0], C[:, 1], C[:, 2]
    ax = np.abs(x)
    side = np.where(x >= 0, "l", "r")

    arm = ((ax > 0.118) & (y >= 0.56) & (y < 0.955)) | ((ax > 0.165) & (y > 0.36) & (y < 0.56))
    head = (y >= 0.955) & ~arm
    leg = (y < 0.50) & ~arm
    link = np.where(y >= 0.60, "torso", "pelvis").astype(object)
    link[head] = "head"
    link[arm] = np.where(y[arm] > J["forearm"][1], "upperarm", np.where(y[arm] > J["hand"][1], "forearm", "hand"))
    link[leg] = np.where(y[leg] > J["shin"][1], "thigh", np.where(y[leg] > J["foot"][1], "shin", "foot"))
    # joint caps go to the link below the joint
    for name, r in CAP_RADIUS.items():
        jx, jy, jz = J[name]
        near = (np.hypot(y - jy, z - jz) < r) & (np.abs(ax - jx) < 0.06) & (arm if name in ("forearm", "hand") else leg)
        link[near] = name
    full = np.array([n if n in ("pelvis", "torso", "head") else f"{n}_{sd}" for n, sd in zip(link, side)])

    def pivot(name):
        base = name.split("_")[0]
        px, py, pz = J[base]
        if name.endswith("_r"):
            px = -px
        return np.array([px, py, pz])

    def parent(name):
        base, *sd = name.split("_")
        p = PARENT[base]
        if p is None:
            return None
        return p if p in ("pelvis", "torso", "head") else f"{p}_{sd[0]}"

    names = ["pelvis", "torso", "head"] + [f"{b}_{sd}" for sd in ("l", "r")
                                           for b in ("upperarm", "forearm", "hand", "thigh", "shin", "foot")]
    for n in names:
        print(f"{n:12s} {int((full == n).sum()):5d} triangles, joint at {np.round(pivot(n), 3)}")

    # ---- glb ----
    binbuf = bytearray()
    g = {"asset": {"version": "2.0", "generator": "Reachoreo build_sprout_glb.py"}, "scene": 0,
         "scenes": [{"nodes": [0]}], "nodes": [{"name": "Sprout", "children": []}], "meshes": [], "accessors": [],
         "bufferViews": [], "buffers": [], "materials": [{"name": "Sprout", "pbrMetallicRoughness": {
             "baseColorTexture": {"index": 0}, "metallicFactor": 0.0, "roughnessFactor": 0.6}}],
         "textures": [{"source": 0, "sampler": 0}], "samplers": [{"magFilter": 9729, "minFilter": 9987}], "images": []}

    def view(data, target=None):
        while len(binbuf) % 4:
            binbuf.append(0)
        off = len(binbuf)
        binbuf.extend(data)
        bv = {"buffer": 0, "byteOffset": off, "byteLength": len(data)}
        if target:
            bv["target"] = target
        g["bufferViews"].append(bv)
        return len(g["bufferViews"]) - 1

    def mesh_for(name, origin):
        f = F[full == name]
        used, inv = np.unique(f, return_inverse=True)
        pos = (V[used] - origin).astype(np.float32)
        tc = UV[used]
        idx = inv.reshape(-1).astype(np.uint32)
        nrm = np.zeros((len(used), 3))
        ff = inv.reshape(-1, 3)
        fn = np.cross(pos[ff[:, 1]] - pos[ff[:, 0]], pos[ff[:, 2]] - pos[ff[:, 0]])
        for k in range(3):
            np.add.at(nrm, ff[:, k], fn)
        nrm = (nrm / (np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-12)).astype(np.float32)
        acc = g["accessors"]
        acc.append({"bufferView": view(pos.tobytes(), 34962), "componentType": 5126, "count": len(pos), "type": "VEC3",
                    "min": pos.min(0).tolist(), "max": pos.max(0).tolist()})
        acc.append({"bufferView": view(nrm.tobytes(), 34962), "componentType": 5126, "count": len(nrm), "type": "VEC3"})
        acc.append({"bufferView": view(tc.tobytes(), 34962), "componentType": 5126, "count": len(tc), "type": "VEC2"})
        acc.append({"bufferView": view(idx.tobytes(), 34963), "componentType": 5125, "count": idx.size, "type": "SCALAR"})
        n0 = len(acc) - 4
        g["meshes"].append({"name": name, "primitives": [{"attributes": {"POSITION": n0, "NORMAL": n0 + 1,
                            "TEXCOORD_0": n0 + 2}, "indices": n0 + 3, "material": 0}]})
        return len(g["meshes"]) - 1

    index = {}
    for n in names:
        index[n] = len(g["nodes"])
        g["nodes"].append({"name": n})
    for n in names:
        p = parent(n)
        node = g["nodes"][index[n]]
        rel = pivot(n) - (pivot(p) if p else np.zeros(3))
        node["translation"] = rel.tolist()
        if (full == n).any():
            node["mesh"] = mesh_for(n, pivot(n))
        (g["nodes"][index[p]] if p else g["nodes"][0]).setdefault("children", []).append(index[n])

    png = io.BytesIO()
    img.save(png, "PNG")
    g["images"].append({"bufferView": view(png.getvalue()), "mimeType": "image/png"})
    while len(binbuf) % 4:
        binbuf.append(0)
    g["buffers"] = [{"byteLength": len(binbuf)}]
    js = json.dumps(g, separators=(",", ":")).encode()
    js += b" " * ((4 - len(js) % 4) % 4)
    out = struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(js) + 8 + len(binbuf))
    out += struct.pack("<II", len(js), 0x4E4F534A) + js + struct.pack("<II", len(binbuf), 0x004E4942) + bytes(binbuf)
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_bytes(out)
    print(f"{OUT}: {OUT.stat().st_size / 1e6:.1f} MB, {len(F)} triangles, {len(names)} links")


if __name__ == "__main__":
    main()
