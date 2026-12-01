#!/usr/bin/env python3
"""Build Assets/Reachoreo/Robots/Companions/Gita/gitamini.glb from a KIRI Engine photo scan of a gitamini.

Input: the folder KIRI exports (3DModel.obj, 3DModel.mtl, 3DModel.jpg). The scan is metric (phone AR scale).

Steps:
  1. Cut the robot out of the scan: keep what stands inside the robot's footprint and above the floor,
     then the largest connected piece (drops the floor patch and anything else caught in the scan).
  2. Stand it up straight in Gita's own frame: the axle (the line through both wheels) becomes X, the side
     with the sensor lenses becomes the front (+Z), the floor becomes y = 0.
  3. Split off the two wheels (grey, inside the wheel discs, between the body and the side panels) so they
     can spin. Each wheel is its own node with its origin on the axle.
  4. Write a glb: nodes "Gita" (root) > "gita_body", "wheel_left", "wheel_right". +X is Gita's left
     (right-handed glTF, +Y up, +Z forward); glTFast mirrors X for Unity, so in Unity +X is Gita's right.
     The texture is resized to 2048 px.

Usage:
  python3 -m venv .venv && .venv/bin/pip install numpy pillow scipy fast-simplification
  .venv/bin/python Tools/build_gita_glb.py ~/Downloads/<kiri export folder>
"""
import io
import json
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage as nd
import fast_simplification

OUT = Path(__file__).resolve().parent.parent / "Assets/Reachoreo/Robots/Companions/Gita/gitamini.glb"
TEX_SIZE = 2048
FLIP_FRONT = False        # set True if the built model faces backwards (sensor bump must be at +Z)
WHEEL_WIDTH = 0.05       # metres; the scan shows about 5 cm of tyre between body and side panel
TREAD = (0.30, 0.30, 0.30)  # rubber tyre (sneaker-sole material, PFF)
TYRE = (0.62, 0.62, 0.60)   # moulded wheel face, light grey in the scan
DIMPLE = (0.48, 0.49, 0.48)
LINING = (0.09, 0.09, 0.085)   # shadowed interior
PATCH_HOLES = False            # small closed holes on this scan are the real wheel-slot openings: leave them to the lining


def wheel_geometry(radius, width, outer_sign, segs=64):
    """A wheel on the X axle, centred on the origin: tyre, two faces, and 8 round dimples on the outer face
    (the ring of dimples the real wheel has, which also makes the spin visible). Returns two parts."""
    def ring(r, x):
        a = np.linspace(0, 2 * np.pi, segs, endpoint=False)
        return np.c_[np.full(segs, x), r * np.sin(a), r * np.cos(a)]
    hw = width / 2
    o, i = ring(radius, outer_sign * hw), ring(radius, -outer_sign * hw)
    oc, ic = np.r_[outer_sign * hw, 0, 0], np.r_[-outer_sign * hw, 0, 0]
    P, F = [], []
    def add(pts, faces):
        base = sum(len(p) for p in P)
        P.append(pts)
        F.append(np.asarray(faces) + base)
    k = np.arange(segs); k1 = (k + 1) % segs
    add(np.vstack([o, i]), np.r_[np.c_[k, k1, segs + k], np.c_[k1, segs + k1, segs + k]])   # tread
    add(np.vstack([oc, o]), np.c_[np.zeros(segs, int), 1 + k, 1 + k1])                        # outer face
    add(np.vstack([ic, i]), np.c_[np.zeros(segs, int), 1 + k1, 1 + k])                        # inner face
    tyre_P, tyre_F = np.vstack(P), np.vstack(F)
    # make every face point outward
    c = tyre_P[tyre_F].mean(1); n = np.cross(tyre_P[tyre_F[:, 1]] - tyre_P[tyre_F[:, 0]], tyre_P[tyre_F[:, 2]] - tyre_P[tyre_F[:, 0]])
    flip = (n * c).sum(1) < 0
    tyre_F[flip] = tyre_F[flip][:, ::-1]
    # dimples: shallow discs just proud of the outer face, on a ring at 0.62 r
    dP, dF = [], []
    for j in range(8):
        a = 2 * np.pi * j / 8
        cy, cz, dr = 0.62 * radius * np.sin(a), 0.62 * radius * np.cos(a), 0.2 * radius
        b = np.linspace(0, 2 * np.pi, 20, endpoint=False)
        x = outer_sign * (hw + 0.0015)
        pts = np.vstack([[x, cy, cz], np.c_[np.full(20, x), cy + dr * np.sin(b), cz + dr * np.cos(b)]])
        kk = np.arange(20)
        f = np.c_[np.zeros(20, int), 1 + kk, 1 + (kk + 1) % 20]
        n = np.cross(pts[f[0, 1]] - pts[f[0, 0]], pts[f[0, 2]] - pts[f[0, 0]])
        if n[0] * outer_sign < 0:                      # face outward, away from the body
            f = f[:, ::-1]
        dF.append(f + sum(len(p) for p in dP))
        dP.append(pts)
    return (tyre_P, tyre_F[:2 * segs]), (tyre_P, tyre_F[2 * segs:]), (np.vstack(dP), np.vstack(dF))


def load_obj(path):
    V, T, F, FT = [], [], [], []
    for line in open(path):
        if line.startswith("v "):
            V.append(line.split()[1:4])
        elif line.startswith("vt "):
            T.append(line.split()[1:3])
        elif line.startswith("f "):
            p = [x.split("/") for x in line.split()[1:]]
            for i in range(1, len(p) - 1):
                tri = [p[0], p[i], p[i + 1]]
                F.append([int(t[0]) - 1 for t in tri])
                FT.append([int(t[1]) - 1 for t in tri])
    return np.array(V, float), np.array(T, float), np.array(F), np.array(FT)


def largest_pieces(F, nverts, keep_frac=0.02):
    parent = np.arange(nverts)

    def find(x):
        r = x
        while parent[r] != r:
            r = parent[r]
        while parent[x] != r:
            parent[x], x = r, parent[x]
        return r

    for a, b, c in F:
        ra = find(a)
        parent[find(b)] = ra
        parent[find(c)] = ra
    roots = np.array([find(f[0]) for f in F])
    u, cnt = np.unique(roots, return_counts=True)
    return np.isin(roots, u[cnt >= cnt.max() * keep_frac])


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    src = Path(sys.argv[1]).expanduser()
    V, T, F, FT = load_obj(src / "3DModel.obj")
    tex = Image.open(src / "3DModel.jpg").convert("RGB")
    img = np.asarray(tex).astype(float)
    H, W = img.shape[:2]

    # 1. cut out the robot
    hi = V[:, 1] > 0.06
    xz = V[hi][:, [0, 2]]
    cell = 0.02
    ij = np.floor((xz - xz.min(0)) / cell).astype(int)
    grid = np.zeros(ij.max(0) + 1, bool)
    grid[ij[:, 0], ij[:, 1]] = True
    lab, n = nd.label(nd.binary_closing(grid, iterations=2))
    k = np.argmax(nd.sum(grid, lab, range(1, n + 1))) + 1
    pts = xz[lab[ij[:, 0], ij[:, 1]] == k]
    lo, hi2 = pts.min(0) - 0.03, pts.max(0) + 0.03
    inbox = (V[:, 0] > lo[0]) & (V[:, 0] < hi2[0]) & (V[:, 2] > lo[1]) & (V[:, 2] < hi2[1])
    floor_y = np.percentile(V[inbox, 1], 2)
    keepf = (inbox & (V[:, 1] > floor_y + 0.006))[F].all(1)
    F, FT = F[keepf], FT[keepf]
    m = largest_pieces(F, len(V))
    F, FT = F[m], FT[m]

    # face colours, for finding the grey wheels and the dark sensor lenses
    uv = T[FT].mean(1)
    col = img[np.clip(((1 - uv[:, 1]) * H).astype(int), 0, H - 1), np.clip((uv[:, 0] * W).astype(int), 0, W - 1)]
    mx, mn = col.max(1), col.min(1)
    sat = (mx - mn) / (mx + 1)
    grey = (sat < 0.12) & (mx > 95)
    yellow = (col[:, 0] > 110) & (col[:, 2] < 0.55 * col[:, 0])
    dark = mx < 70
    C = V[F].mean(1)

    # 2. stand it up in Gita's frame
    c0 = C[:, [0, 2]].mean(0)
    g = C[grey][:, [0, 2]] - c0
    angles = np.radians(np.arange(0, 180, 0.5))
    scores = [np.abs(g @ np.array([np.cos(a), np.sin(a)])).mean() for a in angles]
    a = angles[int(np.argmax(scores))]
    axle = np.array([np.cos(a), 0, np.sin(a)])
    fwd = np.cross(axle, [0, 1, 0])
    fwd /= np.linalg.norm(fwd)
    # the front is the side with the sensor lenses (checked by eye on the renders for this scan); the back also
    # has dark marks up high (logo, power button), so for a new scan check the result and set FLIP_FRONT if needed
    origin = np.r_[c0[0], floor_y, c0[1]]
    up = C[:, 1] > np.percentile(C[:, 1], 55)
    if ((C[dark & up] - origin) @ fwd).mean() < 0:
        fwd = -fwd
    if FLIP_FRONT:
        fwd = -fwd
    left = np.cross([0, 1, 0], fwd)
    Rm = np.stack([left, [0, 1, 0], fwd])
    P = (V - origin) @ Rm.T
    Cp = (C - origin) @ Rm.T
    used = np.unique(F)
    # centre left-right and front-back on the body
    shift = np.r_[(P[used, 0].max() + P[used, 0].min()) / 2, 0, (P[used, 2].max() + P[used, 2].min()) / 2]
    P -= shift
    Cp -= shift

    # 3. wheels. The camera only sees the outer ring of each wheel, so the scanned wheels are partial and
    #    can't spin cleanly. Measure them (size and place), cut everything inside each wheel's space out of
    #    the body, and put clean wheels of the measured size back on one shared axle.
    wheels = {}
    for side, name in [(1, "wheel_left"), (-1, "wheel_right")]:
        mw = grey & (side * Cp[:, 0] > 0.1)
        z, y = Cp[mw, 2], Cp[mw, 1]
        r = (np.ptp(z) + np.ptp(y)) / 4
        wheels[name] = dict(cx=np.median(Cp[mw, 0]), cz=(z.max() + z.min()) / 2, radius=r)
    radius = np.mean([w["radius"] for w in wheels.values()])
    axle_z = np.mean([w["cz"] for w in wheels.values()])
    body_mask = np.ones(len(F), bool)
    for (name, w), side in zip(wheels.items(), (1, -1)):
        # the camera sees the wheel's outer face, so the measured x is that face; the centre is half a width in
        cx = w["cx"] - side * (WHEEL_WIDTH / 2 + 0.006)
        w["centre"] = np.r_[cx, radius, axle_z]
        rel = side * (Cp[:, 0] - w["cx"])
        band = (rel > -(WHEEL_WIDTH + 0.03)) & (rel < 0.012)
        disc = np.hypot(Cp[:, 2] - w["cz"], Cp[:, 1] - radius) < radius * 1.08
        w["cut"] = band & (disc | grey) & ~yellow      # also the grey scraps of scanned wheel up in the slot
        body_mask &= ~w["cut"]
    # Gita turns about the middle of its axle: centre everything left-right on the wheels
    mid = (wheels["wheel_left"]["centre"][0] + wheels["wheel_right"]["centre"][0]) / 2
    P[:, 0] -= mid
    Cp[:, 0] -= mid
    for w in wheels.values():
        w["centre"][0] -= mid

    size = np.ptp(P[used], 0)
    print(f"gitamini scan: W {size[0]:.3f} m, H {P[used, 1].max():.3f} m, L {size[2]:.3f} m")
    for name, w in wheels.items():
        print(f"{name}: centre {np.round(w['centre'], 3)}, radius {radius:.3f} m, cut {int(w['cut'].sum())} scanned triangles")
    track = wheels["wheel_left"]["centre"][0] - wheels["wheel_right"]["centre"][0]
    print(f"wheel track {track:.3f} m, body {int(body_mask.sum())} triangles")

    # 3b. holes. The scan leaves a few gaps where the phone couldn't see. Small closed holes are patched in the
    #     colour around them; a dark lining just inside the shell makes the open underside and the wheel slots
    #     read as shadowed interior instead of see-through.
    Fb, FTb = F[body_mask], FT[body_mask]
    E = np.sort(np.vstack([Fb[:, [0, 1]], Fb[:, [1, 2]], Fb[:, [2, 0]]]), 1)
    eu, cnt = np.unique(E, axis=0, return_counts=True)
    bnd = eu[cnt == 1]
    adj = {}
    for a_, b_ in bnd:
        adj.setdefault(a_, []).append(b_)
        adj.setdefault(b_, []).append(a_)
    loops, seen = [], set()
    for s0 in adj:
        if s0 in seen or len(adj[s0]) != 2:
            continue
        loop, prev, cur, closed = [s0], None, s0, False
        seen.add(s0)
        while True:
            nxt = [v for v in adj[cur] if v != prev and len(adj[v]) == 2]
            if nxt and nxt[0] == s0 and len(loop) > 2:
                closed = True
            if not nxt or nxt[0] == s0:
                break
            prev, cur = cur, nxt[0]
            if cur in seen:
                break
            seen.add(cur)
            loop.append(cur)
        if closed and len(loop) >= 3 and np.ptp(P[loop], 0).max() < 0.15:
            loops.append(loop)          # only small, closed holes; the big underside/wheel opening stays open
    loops.sort(key=len, reverse=True)
    vcol = {}
    for f_, ft_ in zip(Fb, FTb):
        for vi, ti in zip(f_, ft_):
            vcol.setdefault(vi, ti)
    patches = []
    for loop in (loops if PATCH_HOLES else []):
        pts = P[loop]
        ctr = pts.mean(0)
        faces = np.c_[np.zeros(len(loop), int), 1 + np.arange(len(loop)), 1 + (np.arange(len(loop)) + 1) % len(loop)]
        tri_pts = np.vstack([ctr, pts])
        tcs = np.array([T[vcol[v]] for v in loop])
        rgb = img[np.clip(((1 - tcs[:, 1]) * H).astype(int), 0, H - 1), np.clip((tcs[:, 0] * W).astype(int), 0, W - 1)].mean(0) / 255
        # face the patch outward (away from the body's middle)
        n = np.cross(tri_pts[faces[:, 1]] - tri_pts[faces[:, 0]], tri_pts[faces[:, 2]] - tri_pts[faces[:, 0]]).sum(0)
        if n @ (ctr - np.r_[0, 0.24, axle_z]) < 0:
            faces = faces[:, ::-1]
        patches.append((tri_pts, faces, tuple(np.round(rgb, 3))))
    print(f"holes: patched {len(patches)} small closed holes: " + ", ".join(f"{np.ptp(pp[1:], 0).max() * 100:.0f} cm" for pp, _, _ in patches))

    # the Pair/Park button: on top, toward the front, on the middle line
    top = (np.abs(P[used, 0]) < 0.04) & (P[used, 2] > axle_z + 0.04)
    cand = P[used][top]
    button = cand[np.argmax(cand[:, 1])] if len(cand) else np.r_[0, P[used, 1].max(), axle_z + 0.1]
    print(f"pair/park button at {np.round(button, 3)}")

    # 4. write the glb
    def part(mask, offset):
        f, ft = F[mask], FT[mask]
        keys = np.stack([f.reshape(-1), ft.reshape(-1)], 1)
        uniq, inv = np.unique(keys, axis=0, return_inverse=True)
        pos = (P[uniq[:, 0]] - offset).astype(np.float32)
        tc = T[uniq[:, 1]].copy()
        tc[:, 1] = 1 - tc[:, 1]                       # OBJ v is up, glTF v is down
        idx = inv.reshape(-1, 3).astype(np.uint32)
        # smooth normals per position (shared across UV seams)
        nrm = np.zeros((len(V), 3))
        fn = np.cross(P[f[:, 1]] - P[f[:, 0]], P[f[:, 2]] - P[f[:, 0]])
        for k in range(3):
            np.add.at(nrm, f[:, k], fn)
        nrm = nrm[uniq[:, 0]]
        nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-12
        return pos, nrm.astype(np.float32), tc.astype(np.float32), idx

    binbuf = bytearray()
    g = {"asset": {"version": "2.0", "generator": "Reachoreo build_gita_glb.py (KIRI Engine scan)"},
         "scene": 0, "scenes": [{"nodes": [0]}], "nodes": [], "meshes": [], "accessors": [], "bufferViews": [],
         "buffers": [], "materials": [{"name": "Gita_scan", "pbrMetallicRoughness": {"baseColorTexture": {"index": 0},
         "metallicFactor": 0.0, "roughnessFactor": 0.55}}], "textures": [{"source": 0, "sampler": 0}],
         "samplers": [{"magFilter": 9729, "minFilter": 9987}], "images": []}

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

    def mesh(name, mask, offset):
        pos, nrm, tc, idx = part(mask, offset)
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

    def flat_mesh(name, parts, round_tread=True, one_normal=False):
        prims = []
        for (pts, faces), rgb in parts:
            if rgb not in [tuple(m.get("pbrMetallicRoughness", {}).get("baseColorFactor", [0, 0, 0, 1])[:3]) for m in g["materials"]]:
                g["materials"].append({"name": name + "_%d" % len(g["materials"]), "pbrMetallicRoughness": {
                    "baseColorFactor": [*rgb, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.8}})
            mat = [tuple(m.get("pbrMetallicRoughness", {}).get("baseColorFactor", [0, 0, 0, 1])[:3]) for m in g["materials"]].index(rgb)
            tri = pts[faces]                                   # flat-shaded: crisp moulded edges
            fn = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
            fn /= np.linalg.norm(fn, axis=1, keepdims=True) + 1e-12
            pos = tri.reshape(-1, 3).astype(np.float32)
            nrm = np.repeat(fn, 3, 0).astype(np.float32)
            # smooth the tread so the tyre looks round
            tread = (np.abs(fn[:, 0]) < 0.5) & round_tread
            r = np.c_[np.zeros(len(pos)), pos[:, 1], pos[:, 2]]
            rn = r / (np.linalg.norm(r, axis=1, keepdims=True) + 1e-12)
            tv = np.repeat(tread, 3)
            nrm[tv] = rn[tv].astype(np.float32)
            if one_normal:                                     # a patch reads as one smooth surface
                avg = fn.mean(0); nrm[:] = (avg / (np.linalg.norm(avg) + 1e-12)).astype(np.float32)
            idx = np.arange(len(pos), dtype=np.uint32)
            acc = g["accessors"]
            acc.append({"bufferView": view(pos.tobytes(), 34962), "componentType": 5126, "count": len(pos), "type": "VEC3",
                        "min": pos.min(0).tolist(), "max": pos.max(0).tolist()})
            acc.append({"bufferView": view(nrm.tobytes(), 34962), "componentType": 5126, "count": len(nrm), "type": "VEC3"})
            acc.append({"bufferView": view(idx.tobytes(), 34963), "componentType": 5125, "count": idx.size, "type": "SCALAR"})
            prims.append({"attributes": {"POSITION": len(acc) - 3, "NORMAL": len(acc) - 2}, "indices": len(acc) - 1, "material": mat})
        g["meshes"].append({"name": name, "primitives": prims})
        return len(g["meshes"]) - 1

    g["nodes"].append({"name": "Gita", "children": [1, 2, 3]})
    g["nodes"].append({"name": "gita_body", "mesh": mesh("gita_body", body_mask, np.zeros(3)), "children": [4, 5, 6, 7]})
    for name, sign in (("wheel_left", 1), ("wheel_right", -1)):
        tread, faces, dimples = wheel_geometry(radius, WHEEL_WIDTH, sign)
        g["nodes"].append({"name": name, "translation": wheels[name]["centre"].tolist(),
                           "mesh": flat_mesh(name, [(tread, TREAD), (faces, TYRE), (dimples, DIMPLE)])})
    # dark lining 6 mm inside the shell, facing inward: what you see through the slots and underneath
    vn = np.zeros((len(V), 3))
    fnb = np.cross(P[Fb[:, 1]] - P[Fb[:, 0]], P[Fb[:, 2]] - P[Fb[:, 0]])
    for k in range(3):
        np.add.at(vn, Fb[:, k], fnb)
    vn /= np.linalg.norm(vn, axis=1, keepdims=True) + 1e-12
    lin_used, lin_inv = np.unique(Fb, return_inverse=True)
    lin_pts = P[lin_used] - vn[lin_used] * 0.006
    lin_faces = lin_inv.reshape(-1, 3)[:, ::-1]
    # it is dark and only seen through gaps, so it can be coarse
    lp, lf = fast_simplification.simplify(lin_pts.astype(np.float32), lin_faces.astype(np.int32), 1 - 4000 / len(lin_faces))
    lin_pts, lin_faces = lp.astype(float), lf
    g["nodes"].append({"name": "gita_lining", "mesh": flat_mesh("gita_lining", [((lin_pts, lin_faces), LINING)], round_tread=False)})
    g["nodes"].append({"name": "gita_patches", "mesh": flat_mesh("gita_patches", [((pp, ff), rgb) for pp, ff, rgb in patches], round_tread=False, one_normal=True)}
                      if patches else {"name": "gita_patches"})
    g["nodes"].append({"name": "pair_button", "translation": button.tolist()})
    # a solid dark core between the wheels (the lining shares the shell's holes, the core has none)
    from scipy.spatial import ConvexHull
    inner = P[used][(np.abs(P[used, 0]) < radius * 0 + 0.123 - WHEEL_WIDTH / 2 - 0.006) & (P[used, 1] > 0.01)]
    hull = ConvexHull(inner)
    ctr = inner.mean(0)
    core_pts = ctr + (inner[hull.vertices] - ctr) * np.r_[0.95, 0.86, 0.84]   # stay inside where the shell curves in
    remap = {v: i for i, v in enumerate(hull.vertices)}
    core_faces = np.array([[remap[a_], remap[b_], remap[c_]] for a_, b_, c_ in hull.simplices])
    nrm_c = np.cross(core_pts[core_faces[:, 1]] - core_pts[core_faces[:, 0]], core_pts[core_faces[:, 2]] - core_pts[core_faces[:, 0]])
    flip = (nrm_c * (core_pts[core_faces].mean(1) - ctr)).sum(1) < 0
    core_faces[flip] = core_faces[flip][:, ::-1]
    g["nodes"].append({"name": "gita_core", "mesh": flat_mesh("gita_core", [((core_pts, core_faces), LINING)], round_tread=False)})
    print(f"dark core: {len(core_faces)} triangles")

    jpg = io.BytesIO()
    tex.resize((TEX_SIZE, TEX_SIZE), Image.LANCZOS).save(jpg, "JPEG", quality=88)
    g["images"].append({"bufferView": view(jpg.getvalue()), "mimeType": "image/jpeg"})

    while len(binbuf) % 4:
        binbuf.append(0)
    g["buffers"] = [{"byteLength": len(binbuf)}]
    js = json.dumps(g, separators=(",", ":")).encode()
    js += b" " * ((4 - len(js) % 4) % 4)
    out = struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(js) + 8 + len(binbuf))
    out += struct.pack("<II", len(js), 0x4E4F534A) + js + struct.pack("<II", len(binbuf), 0x004E4942) + bytes(binbuf)
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_bytes(out)
    print(f"{OUT}: {OUT.stat().st_size / 1e6:.1f} MB")


if __name__ == "__main__":
    main()
