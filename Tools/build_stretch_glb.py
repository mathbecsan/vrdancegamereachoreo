#!/usr/bin/env python3
"""Build Assets/Reachoreo/Robots/Companions/Stretch/stretch3.glb from Hello Robot's official Stretch 3 URDF.

Source: https://github.com/hello-robot/stretch_urdf (Clear BSD License), file
stretch_urdf/SE3/stretch_description_SE3_eoa_wrist_dw3_tool_sg3.urdf (Stretch 3, DexWrist 3, SG3 gripper).

The glb keeps the URDF's kinematic tree: one node per link, named exactly like the link, placed at its
joint origin, so StretchRig.cs can move each joint about its URDF axis. Each link's mesh sits on a child
node "<link>__visual" (the URDF visual origin). Meshes are decimated for Quest; colors are flat
materials picked to match the real robot (the URDF gives every part the same light blue).

Changes from the source: meshes decimated (about 265k -> 50k triangles); camera/frame links with no
mesh kept as empty nodes; the head camera (d435.dae, COLLADA) replaced by a plain box of its size.

Usage:
  python3 -m venv .venv && .venv/bin/pip install numpy fast-simplification
  git clone --depth 1 https://github.com/hello-robot/stretch_urdf.git /some/dir/stretch_urdf
  .venv/bin/python Tools/build_stretch_glb.py /some/dir/stretch_urdf
"""
import json
import math
import struct
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

import numpy as np
import fast_simplification

URDF_REL = "stretch_urdf/SE3/stretch_description_SE3_eoa_wrist_dw3_tool_sg3.urdf"
OUT = Path(__file__).resolve().parent.parent / "Assets/Reachoreo/Robots/Companions/Stretch/stretch3.glb"

MAX_TRIS = 2000                       # per mesh, after decimation
MAX_TRIS_OVERRIDE = {"omni_wheel_m": 800, "link_head_tilt": 3000, "base_link": 5000, "link_lift": 2500}

# Flat colors (linear-ish sRGB factors) matched to photos of Stretch 3.
GREY = (0.40, 0.40, 0.41)
BLACK = (0.06, 0.06, 0.065)
DARK = (0.13, 0.13, 0.14)
RUBBER = (0.20, 0.20, 0.21)
WHITE = (0.85, 0.85, 0.85)
LINK_COLOR = {
    "base_link": GREY, "link_left_wheel": RUBBER, "link_right_wheel": RUBBER, "caster_link": DARK,
    "laser": DARK, "base_imu": DARK, "respeaker_base": BLACK,
    "link_aruco_right_base": WHITE, "link_aruco_left_base": WHITE, "link_aruco_shoulder": WHITE,
    "link_aruco_top_wrist": WHITE, "link_aruco_inner_wrist": WHITE, "link_aruco_d405": WHITE,
    "link_aruco_fingertip_left": WHITE, "link_aruco_fingertip_right": WHITE,
    "link_gripper_fingertip_left": RUBBER, "link_gripper_fingertip_right": RUBBER,
    "camera_link": DARK, "gripper_camera_link": DARK, "link_head_nav_cam": DARK,
}
DEFAULT_COLOR = BLACK   # mast, lift, arm, wrist, head, gripper

# URDF (x forward, y left, z up) -> glTF (+Z forward, +X left, +Y up). glTFast then mirrors X for Unity.
URDF_TO_GLTF = np.array([[0, 1, 0, 0],
                         [0, 0, 1, 0],
                         [1, 0, 0, 0],
                         [0, 0, 0, 1]], dtype=np.float64)


def rpy_matrix(r, p, y):
    cr, sr, cp, sp, cy, sy = math.cos(r), math.sin(r), math.cos(p), math.sin(p), math.cos(y), math.sin(y)
    rx = np.array([[1, 0, 0], [0, cr, -sr], [0, sr, cr]])
    ry = np.array([[cp, 0, sp], [0, 1, 0], [-sp, 0, cp]])
    rz = np.array([[cy, -sy, 0], [sy, cy, 0], [0, 0, 1]])
    return rz @ ry @ rx


def quat_from_matrix(r):
    """Rotation matrix -> unit quaternion [x, y, z, w] (glTF order)."""
    u, _, vt = np.linalg.svd(r)          # re-orthonormalise (URDF rpy values are rounded)
    r = u @ vt
    tr = np.trace(r)
    if tr > 0:
        s = math.sqrt(tr + 1.0) * 2
        q = [(r[2, 1] - r[1, 2]) / s, (r[0, 2] - r[2, 0]) / s, (r[1, 0] - r[0, 1]) / s, 0.25 * s]
    elif r[0, 0] > r[1, 1] and r[0, 0] > r[2, 2]:
        s = math.sqrt(1.0 + r[0, 0] - r[1, 1] - r[2, 2]) * 2
        q = [0.25 * s, (r[0, 1] + r[1, 0]) / s, (r[0, 2] + r[2, 0]) / s, (r[2, 1] - r[1, 2]) / s]
    elif r[1, 1] > r[2, 2]:
        s = math.sqrt(1.0 + r[1, 1] - r[0, 0] - r[2, 2]) * 2
        q = [(r[0, 1] + r[1, 0]) / s, 0.25 * s, (r[1, 2] + r[2, 1]) / s, (r[0, 2] - r[2, 0]) / s]
    else:
        s = math.sqrt(1.0 + r[2, 2] - r[0, 0] - r[1, 1]) * 2
        q = [(r[0, 2] + r[2, 0]) / s, (r[1, 2] + r[2, 1]) / s, 0.25 * s, (r[1, 0] - r[0, 1]) / s]
    q = np.array(q)
    return q / np.linalg.norm(q)


def origin_matrix(el):
    m = np.eye(4)
    if el is None:
        return m
    xyz = [float(v) for v in el.get("xyz", "0 0 0").split()]
    rpy = [float(v) for v in el.get("rpy", "0 0 0").split()]
    m[:3, :3] = rpy_matrix(*rpy)
    m[:3, 3] = xyz
    return m


def load_stl(path):
    data = path.read_bytes()
    if data[:5] == b"solid" and b"facet" in data[:400] and b"\x00" not in data[80:200]:
        verts = []
        for line in data.decode("ascii", "ignore").splitlines():
            parts = line.split()
            if parts and parts[0] == "vertex":
                verts.append([float(v) for v in parts[1:4]])
        tri = np.array(verts, dtype=np.float64).reshape(-1, 3, 3)
    else:
        n = struct.unpack_from("<I", data, 80)[0]
        rec = np.frombuffer(data, dtype=np.dtype([("n", "<f4", 3), ("v", "<f4", (3, 3)), ("a", "<u2")]),
                            count=n, offset=84)
        tri = rec["v"].astype(np.float64)
    # weld identical vertices so decimation can collapse edges
    flat = tri.reshape(-1, 3)
    uniq, inv = np.unique(np.round(flat, 6), axis=0, return_inverse=True)
    faces = inv.reshape(-1, 3)
    good = (faces[:, 0] != faces[:, 1]) & (faces[:, 1] != faces[:, 2]) & (faces[:, 0] != faces[:, 2])
    return uniq, faces[good]


def box_mesh(sx, sy, sz):
    x, y, z = sx / 2, sy / 2, sz / 2
    v = np.array([[-x, -y, -z], [x, -y, -z], [x, y, -z], [-x, y, -z],
                  [-x, -y, z], [x, -y, z], [x, y, z], [-x, y, z]], dtype=np.float64)
    f = np.array([[0, 2, 1], [0, 3, 2], [4, 5, 6], [4, 6, 7], [0, 1, 5], [0, 5, 4],
                  [1, 2, 6], [1, 6, 5], [2, 3, 7], [2, 7, 6], [3, 0, 4], [3, 4, 7]])
    return v, f


def decimate(v, f, target):
    if len(f) <= target:
        return v, f
    v2, f2 = fast_simplification.simplify(v.astype(np.float32), f.astype(np.int32), 1.0 - target / len(f))
    return v2.astype(np.float64), f2


def flat_shaded(v, f):
    """Unweld: three vertices per triangle with the face normal, so CAD edges stay crisp."""
    tri = v[f]                                   # (n,3,3)
    nrm = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
    ln = np.linalg.norm(nrm, axis=1, keepdims=True)
    keep = ln[:, 0] > 1e-12
    tri, nrm, ln = tri[keep], nrm[keep], ln[keep]
    nrm = nrm / ln
    pos = tri.reshape(-1, 3).astype(np.float32)
    nor = np.repeat(nrm, 3, axis=0).astype(np.float32)
    return pos, nor


class Glb:
    def __init__(self):
        self.bin = bytearray()
        self.g = {"asset": {"version": "2.0", "generator": "Reachoreo build_stretch_glb.py"},
                  "scene": 0, "scenes": [{"nodes": [0]}], "nodes": [], "meshes": [], "materials": [],
                  "accessors": [], "bufferViews": [], "buffers": []}
        self.mat_index = {}

    def material(self, rgb):
        if rgb not in self.mat_index:
            self.mat_index[rgb] = len(self.g["materials"])
            self.g["materials"].append({"name": "Stretch_%02x%02x%02x" % tuple(int(c * 255) for c in rgb),
                                        "pbrMetallicRoughness": {"baseColorFactor": [*rgb, 1.0],
                                                                 "metallicFactor": 0.0, "roughnessFactor": 0.55}})
        return self.mat_index[rgb]

    def view(self, arr, target):
        while len(self.bin) % 4:
            self.bin.append(0)
        off = len(self.bin)
        self.bin += arr.tobytes()
        self.g["bufferViews"].append({"buffer": 0, "byteOffset": off, "byteLength": arr.nbytes, "target": target})
        return len(self.g["bufferViews"]) - 1

    def mesh(self, name, pos, nor, rgb):
        pv = self.view(pos, 34962)
        nv = self.view(nor, 34962)
        acc = self.g["accessors"]
        acc.append({"bufferView": pv, "componentType": 5126, "count": len(pos), "type": "VEC3",
                    "min": pos.min(0).tolist(), "max": pos.max(0).tolist()})
        acc.append({"bufferView": nv, "componentType": 5126, "count": len(nor), "type": "VEC3"})
        self.g["meshes"].append({"name": name, "primitives": [{
            "attributes": {"POSITION": len(acc) - 2, "NORMAL": len(acc) - 1}, "material": self.material(rgb)}]})
        return len(self.g["meshes"]) - 1

    def node(self, name, matrix=None, mesh=None):
        n = {"name": name}
        if matrix is not None and not np.allclose(matrix, np.eye(4)):
            # translation + rotation, not "matrix": glTFast's matrix decomposition dropped the root rotation
            t = matrix[:3, 3]
            if not np.allclose(t, 0):
                n["translation"] = t.tolist()
            q = quat_from_matrix(matrix[:3, :3])
            if not np.allclose(q, [0, 0, 0, 1]):
                n["rotation"] = q.tolist()
        if mesh is not None:
            n["mesh"] = mesh
        self.g["nodes"].append(n)
        return len(self.g["nodes"]) - 1

    def child(self, parent, child):
        self.g["nodes"][parent].setdefault("children", []).append(child)

    def write(self, path):
        while len(self.bin) % 4:
            self.bin.append(0)
        self.g["buffers"] = [{"byteLength": len(self.bin)}]
        js = json.dumps(self.g, separators=(",", ":")).encode()
        js += b" " * ((4 - len(js) % 4) % 4)
        out = struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(js) + 8 + len(self.bin))
        out += struct.pack("<II", len(js), 0x4E4F534A) + js
        out += struct.pack("<II", len(self.bin), 0x004E4942) + bytes(self.bin)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(out)


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    repo = Path(sys.argv[1])
    urdf = repo / URDF_REL
    root = ET.parse(urdf).getroot()
    links = {l.get("name"): l for l in root.findall("link")}
    children = {}
    has_parent = set()
    for j in root.findall("joint"):
        p, c = j.find("parent").get("link"), j.find("child").get("link")
        children.setdefault(p, []).append((c, origin_matrix(j.find("origin"))))
        has_parent.add(c)
    base = next(n for n in links if n not in has_parent)

    glb = Glb()
    top = glb.node("Stretch3", URDF_TO_GLTF)
    total = 0

    def add_link(name, matrix, parent):
        nonlocal total
        idx = glb.node(name, matrix)
        glb.child(parent, idx)
        vis = links[name].find("visual")
        mesh_el = vis.find("geometry/mesh") if vis is not None else None
        if mesh_el is not None:
            fn = mesh_el.get("filename")
            stem = Path(fn).stem
            if fn.endswith(".dae"):
                v, f = box_mesh(0.025, 0.09, 0.025)            # D435 camera, 90 x 25 x 25 mm
                v[:, 0] -= 0.0125                              # body behind the lens frame
            else:
                v, f = load_stl(urdf.parent / fn)
                scale = mesh_el.get("scale")
                if scale:
                    v = v * np.array([float(s) for s in scale.split()])
                v, f = decimate(v, f, MAX_TRIS_OVERRIDE.get(stem, MAX_TRIS))
            pos, nor = flat_shaded(v, f)
            total += len(pos) // 3
            m = glb.mesh(name, pos, nor, LINK_COLOR.get(name, DEFAULT_COLOR))
            glb.child(idx, glb.node(name + "__visual", origin_matrix(vis.find("origin")), m))
        for c, om in children.get(name, []):
            add_link(c, om, idx)

    add_link(base, np.eye(4), top)
    glb.write(OUT)
    print(f"{OUT}: {total} triangles, {OUT.stat().st_size / 1e6:.1f} MB")


if __name__ == "__main__":
    main()
