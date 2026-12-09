#!/usr/bin/env python3
"""Build Assets/Reachoreo/Robots/Companions/Mirokai/mirokai.glb: Enchanted Tools' Mirokai, modelled from simple shapes.

Reachoreo's own model (no CAD or files from Enchanted Tools): shapes, proportions and colours were matched by eye
to photos of the real robot (1.23 m tall): an orange shell; a helmet head with a glowing face screen, a black sensor
bar and two big leaf-shaped ears; a silver neck; a rounded chest on a slim waist column; arms with orange shoulder
caps, silver elbow and wrist joints, orange forearm sleeves, five-fingered hands and black cables over the shoulders;
a finned hood with a camera bar and light strips over a big black ball (it's a ball-bot); a floor ring around it.
The face on the screen is a simple cartoon fox face drawn for Reachoreo, not Enchanted Tools' character art.

Every part is a rigid link whose node origin is its joint (no skinning), so MirokaiRig.cs turns joints directly.
Frame: glTF, +Y up, +Z forward (Mirokai's face), +X = Mirokai's left.

Tree:
  Mirokai > ring (the floor ring, fixed)
          > ball [rolls]
          > body [lean pitch, roll about the ball's centre; turn] > head [neck yaw, pitch, roll] > ear_l, ear_r [ear]
                                                                  > upperarm_l/r [shoulder pitch, roll] > forearm_l/r [elbow]
                                                                    > hand_l/r [wrist]

Usage: python3 Tools/build_mirokai_glb.py   (needs numpy)
"""
import json
import struct
from pathlib import Path

import numpy as np

OUT = Path(__file__).resolve().parent.parent / "Assets/Reachoreo/Robots/Companions/Mirokai/mirokai.glb"

# Proportions measured on a front photo of the real robot (1.23 m tall), in metres.
BALL_R = 0.125
BALL_C = np.array([0.0, BALL_R, 0.0])
NECK = np.array([0.0, 0.975, 0.0])            # head joint
SHOULDER = np.array([0.156, 0.877, -0.005])
UPPER, FORE = 0.165, 0.19
EAR = np.array([0.1, 0.185, -0.025])          # ear joint, relative to the head joint

MATS = {   # name: (base colour, emissive, metallic, roughness)
    "orange": ((1.0, 0.36, 0.04), (0.10, 0.03, 0.0), 0.0, 0.6),
    "metal": ((0.85, 0.86, 0.88), (0.08, 0.08, 0.09), 0.45, 0.3),
    "black": ((0.04, 0.04, 0.05), (0, 0, 0), 0.1, 0.4),
    "ball": ((0.07, 0.07, 0.08), (0, 0, 0), 0.0, 0.8),
    "screen": ((1.0, 1.0, 1.0), (0.8, 0.8, 0.8), 0.0, 0.25),   # textured with the face
    "tuft": ((0.93, 0.30, 0.08), (0.08, 0.02, 0.0), 0.0, 0.6),
    "lens": ((0.18, 0.2, 0.24), (0, 0, 0), 0.6, 0.15),
    "fur": ((0.93, 0.58, 0.28), (0.40, 0.24, 0.10), 0.0, 0.3),
    "muzzle": ((1.0, 1.0, 1.0), (0.6, 0.6, 0.6), 0.0, 0.3),
    "iris": ((0.22, 0.58, 0.88), (0.10, 0.30, 0.50), 0.0, 0.2),
    "pupil": ((0.03, 0.04, 0.08), (0, 0, 0), 0.0, 0.2),
    "glint": ((1.0, 1.0, 1.0), (1.0, 1.0, 1.0), 0.0, 0.2),
    "inner": ((0.98, 0.82, 0.72), (0, 0, 0), 0.0, 0.5),
    "light": ((1.0, 0.93, 0.78), (0.9, 0.8, 0.6), 0.0, 0.3),
}


# ---------- shapes (each returns positions, None, triangles) ----------
def lathe(profile, n=40, sx=1.0, sz=1.0, c=(0, 0, 0)):
    """Revolve a (radius, height) profile, bottom to top, about Y."""
    prof = np.asarray(profile, float)
    a = np.linspace(0, 2 * np.pi, n + 1)[:-1]
    P = np.array([[r * np.sin(t) * sx, y, r * np.cos(t) * sz] for r, y in prof for t in a]) + np.asarray(c, float)
    m = len(prof)
    T = []
    for i in range(m - 1):
        for j in range(n):
            a0, a1 = i * n + j, i * n + (j + 1) % n
            T += [(a0, a0 + n, a1), (a1, a0 + n, a1 + n)]
    return P, None, np.array(T)


def ellipsoid(c, r, R=None, nu=28, nv=16):
    prof = [(np.sin(t), -np.cos(t)) for t in np.linspace(0, np.pi, nv)]
    P, _, T = lathe(prof, nu)
    P = P * np.asarray(r, float)
    if R is not None: P = P @ np.asarray(R).T
    return P + np.asarray(c, float), None, T


def frame(d, up=(0, 0, 1.0)):
    """Rotation whose Y axis is d and whose Z axis is as close to 'up' as possible."""
    y = np.asarray(d, float); y /= np.linalg.norm(y)
    z = np.asarray(up, float) - y * (y @ up); z /= np.linalg.norm(z)
    x = np.cross(y, z)
    return np.column_stack([x, y, z])


def capsule(a, b, r, n=18, flat=1.0, up=(0, 0, 1.0)):
    """A capsule from a to b; flat < 1 squashes it along the axis closest to 'up'."""
    a, b = np.asarray(a, float), np.asarray(b, float)
    L = np.linalg.norm(b - a)
    prof = [(r * np.sin(t), -r * np.cos(t)) for t in np.linspace(0, np.pi / 2, 6)]
    prof += [(r * np.cos(t), L + r * np.sin(t)) for t in np.linspace(0, np.pi / 2, 6)]
    P, _, T = lathe(prof, n, 1.0, flat)
    return P @ frame(b - a, up).T + a, None, T


def leaf(base, d, length, width, thick, n=20, m=14, up=(0, 0, 1.0)):
    """A flat pointed leaf from 'base' along d: widest a third of the way, pointed tip."""
    t = np.linspace(0, 1, m)
    prof = [(width * np.sin(np.pi * ti) ** 0.7 * (1.15 - 0.6 * ti) / 1.15 + 1e-4, length * ti) for ti in t]
    P, _, T = lathe(prof, n, 1.0, thick / width)
    return P @ frame(d, up).T + np.asarray(base, float), None, T


def chain(points, r, n=10):
    return [capsule(points[i], points[i + 1], r, n) for i in range(len(points) - 1)]


def torus(c, R, r, nu=56, nv=12):
    u = np.linspace(0, 2 * np.pi, nu + 1)[:-1]; v = np.linspace(0, 2 * np.pi, nv + 1)[:-1]
    P = np.array([[(R + r * np.cos(b)) * np.sin(a), r * np.sin(b), (R + r * np.cos(b)) * np.cos(a)] for a in u for b in v]) + c
    T = []
    for i in range(nu):
        for j in range(nv):
            a0 = i * nv + j; a1 = i * nv + (j + 1) % nv; b0 = ((i + 1) % nu) * nv + j; b1 = ((i + 1) % nu) * nv + (j + 1) % nv
            T += [(a0, a1, b0), (a1, b1, b0)]
    return P, None, np.array(T)


def normals(P, T):
    N = np.zeros_like(P)
    f = np.cross(P[T[:, 1]] - P[T[:, 0]], P[T[:, 2]] - P[T[:, 0]])
    for k in range(3):
        np.add.at(N, T[:, k], f)
    l = np.linalg.norm(N, axis=1, keepdims=True); l[l == 0] = 1
    return N / l


def merge(parts):
    Ps, Ts, UVs, off = [], [], [], 0
    for sh in parts:
        P, T = sh[0], sh[2]
        Ps.append(P); Ts.append(T + off); off += len(P)
        if len(sh) > 3: UVs.append(sh[3])
    P = np.vstack(Ps); T = np.vstack(Ts)
    return P, normals(P, T), T, (np.vstack(UVs) if UVs else None)


def add(d, mat, *shapes):
    d.setdefault(mat, []).extend(shapes)
    return d


# ---------- the robot ----------
def body_parts():
    """Hood, waist column and chest; positions relative to the ball's centre (the body's joint)."""
    o = -BALL_C[1]
    d = {}
    # Hood over the ball: a dome, four fins reaching down around the ball, a front plate with a camera bar.
    hood = [(0.0, 0.40), (0.07, 0.405), (0.09, 0.39), (0.12, 0.36), (0.155, 0.315), (0.17, 0.28), (0.165, 0.255), (0.13, 0.25), (0.0, 0.25)]
    add(d, "orange", lathe([(r, y + o) for r, y in hood], 48, 1.0, 0.9))
    for az in (50, -50, 130, -130):
        a = np.radians(az); dirn = np.array([np.sin(a), 0, np.cos(a)])
        top = dirn * 0.155 + [0, 0.28 + o, 0]; mid = dirn * 0.152 + [0, 0.16 + o, 0]; bot = dirn * 0.135 + [0, 0.06 + o, 0]
        add(d, "orange", capsule(top, mid, 0.062, 16, 0.22, dirn), capsule(mid, bot, 0.052, 16, 0.22, dirn))
        side = np.cross([0, 1, 0], dirn)
        add(d, "light", capsule(dirn * 0.168 + [0, 0.272 + o, 0] - side * 0.035, dirn * 0.168 + [0, 0.272 + o, 0] + side * 0.035, 0.008, 8))
    add(d, "orange", capsule((0, 0.31 + o, 0.14), (0, 0.21 + o, 0.135), 0.042, 14, 0.4, (0, 0, 1)))
    add(d, "black", capsule((-0.03, 0.33 + o, 0.148), (0.03, 0.33 + o, 0.148), 0.011, 10))
    # Waist column, a little fuller in the middle, with a speaker grille.
    col = [(0.075, 0.38), (0.06, 0.42), (0.058, 0.47), (0.063, 0.55), (0.06, 0.62), (0.058, 0.66)]
    add(d, "orange", lathe([(r, y + o) for r, y in col], 32, 1.0, 0.95))
    add(d, "black", ellipsoid((0, 0.53 + o, 0.058), (0.02, 0.02, 0.004)))
    # Chest: a rounded belly widening to the shoulders, a little flatter front to back, with a chest grille.
    chest = [(0.0, 0.64), (0.06, 0.645), (0.095, 0.67), (0.112, 0.71), (0.118, 0.78), (0.118, 0.85), (0.11, 0.89),
             (0.09, 0.915), (0.05, 0.928), (0.0, 0.932)]
    add(d, "orange", lathe([(r, y + o) for r, y in chest], 48, 1.0, 0.75))
    add(d, "black", ellipsoid((0, 0.86 + o, 0.085), (0.035, 0.011, 0.004)))
    # Silver neck mechanism.
    add(d, "metal", capsule((0, 0.91 + o, 0), (0, NECK[1] + o, 0), 0.026, 14),
        ellipsoid((0, 0.95 + o, 0.0), (0.04, 0.012, 0.035)))
    return d


HEAD_C = np.array([0.0, 0.135, -0.005])      # helmet centre and radii, relative to the head joint
HEAD_R = np.array([0.115, 0.13, 0.12])
SCREEN_C, SCREEN_A, SCREEN_B = 0.108, 0.08, 0.09  # face screen: centre height, half width, half height (an egg)


def shell_z(x, y):
    """The helmet's front surface (z) at (x, y)."""
    q = 1 - (x / HEAD_R[0]) ** 2 - ((y - HEAD_C[1]) / HEAD_R[1]) ** 2
    return HEAD_C[2] + HEAD_R[2] * np.sqrt(np.clip(q, 0.0, None))


def screen_xy(X, Y):
    """Unit-disc face coordinates (X right on the robot's left, Y up) -> head coordinates: an egg, wider at the brow."""
    return X * SCREEN_A * (1 + 0.14 * Y), SCREEN_C + Y * SCREEN_B


def screen_mesh(nr=26, nt=72):
    """The face screen: a curved egg lying on the helmet, with UVs (the face texture), and its dark bezel."""
    P, UV, T = [], [], []
    for i in range(nr + 1):
        r = i / nr
        for j in range(nt):
            t = 2 * np.pi * j / nt
            X, Y = r * np.cos(t), r * np.sin(t)
            x, y = screen_xy(X, Y)
            P.append((x, y, shell_z(x, y) + 0.007)); UV.append(((X + 1) / 2, (1 - Y) / 2))
    for i in range(nr):
        for j in range(nt):
            a0, a1 = i * nt + j, i * nt + (j + 1) % nt
            T += [(a0, a0 + nt, a1), (a1, a0 + nt, a1 + nt)]
    face = (np.array(P), None, np.array(T), np.array(UV))
    # bezel: a thin dark lip from the screen's edge back into the helmet
    B, BT = [], []
    for j in range(nt):
        t = 2 * np.pi * j / nt
        x, y = screen_xy(np.cos(t) * 1.02, np.sin(t) * 1.02)
        z = shell_z(x, y)
        B += [(x, y, z + 0.008), (x, y, z - 0.012)]
    for j in range(nt):
        a, b = 2 * j, 2 * ((j + 1) % nt)
        BT += [(a, a + 1, b), (b, a + 1, b + 1)]
    return face, (np.array(B), None, np.array(BT))


def face_texture(n=512):
    """Reachoreo's own drawing of a Mirokai-style face, in the screen's unit-disc coordinates: warm fur fading to a
    white muzzle, big glossy eyes with dark lids, a small round nose and a soft smile."""
    v = (np.arange(n) + 0.5) / n
    X, Y = np.meshgrid(v * 2 - 1, 1 - v * 2)
    aa = 2.5 / n
    img = np.zeros((n, n, 3))

    def cov(sd, soft=0.0): return np.clip(0.5 - sd / (aa + soft), 0, 1)
    def ell(cx, cy, rx, ry): return (np.sqrt(((X - cx) / rx) ** 2 + ((Y - cy) / ry) ** 2) - 1) * min(rx, ry)
    def seg(ax, ay, bx, by, w):
        px, py, dx, dy = X - ax, Y - ay, bx - ax, by - ay
        h = np.clip((px * dx + py * dy) / (dx * dx + dy * dy), 0, 1)
        return np.hypot(px - dx * h, py - dy * h) - w / 2
    def paint(col, a):
        a = a[..., None]; img[:] = img * (1 - a) + np.asarray(col) * a

    # fur: warm orange on the brow, peach on the cheeks, a white muzzle and chin, a light blaze down the nose
    t = np.clip((Y + 0.2) / 1.0, 0, 1)[..., None]
    img[:] = (1 - t) * np.array([0.99, 0.80, 0.62]) + t * np.array([0.96, 0.62, 0.34])
    paint((1.0, 0.98, 0.95), cov(ell(0, -0.52, 0.66, 0.5), 0.22))
    paint((1.0, 0.97, 0.92), 0.7 * cov(ell(0, 0.0, 0.11, 0.5), 0.16))
    rng = np.random.default_rng(3)
    for k in range(26):                                   # fur strokes on the brow
        x0 = rng.uniform(-0.75, 0.75); y0 = 0.98 - abs(x0) * 0.25
        x1 = x0 * 0.85 + rng.uniform(-0.05, 0.05); y1 = y0 - rng.uniform(0.18, 0.32)
        paint((0.88, 0.48, 0.22), 0.35 * cov(seg(x0, y0, x1, y1, 0.014), 0.01))
    for s in (1, -1):
        cx = s * 0.4
        paint((0.98, 0.62, 0.58), 0.4 * cov(ell(s * 0.6, -0.3, 0.17, 0.1), 0.12))          # blush
        paint((0.93, 0.62, 0.50), 0.5 * cov(ell(cx, 0.08, 0.35, 0.37), 0.08))             # soft shade around the eye
        paint((0.97, 0.72, 0.5), 0.5 * cov(seg(cx - s * 0.16, 0.45, cx + s * 0.1, 0.48, 0.028), 0.01))  # brow
        eye = ell(cx, 0.0, 0.27, 0.31)
        paint((1.0, 1.0, 1.0), cov(eye))
        # iris: deep blue at the top to sky blue at the bottom, with a darker rim, clipped to the eye
        ir = np.hypot(X - cx * 0.97, Y + 0.03) - 0.24
        g = np.clip((0.18 - Y) / 0.45, 0, 1)[..., None]
        iris_col = (1 - g) * np.array([0.10, 0.22, 0.52]) + g * np.array([0.52, 0.80, 1.0])
        a = (cov(ir) * cov(eye))[..., None]
        img[:] = img * (1 - a) + iris_col * a
        paint((0.08, 0.14, 0.36), cov(np.abs(ir + 0.01) - 0.012) * cov(eye))
        paint((0.04, 0.05, 0.14), cov(np.hypot(X - cx * 0.97, Y + 0.04) - 0.1) * cov(eye))   # pupil
        paint((1, 1, 1), cov(ell(cx + s * 0.07, 0.08, 0.08, 0.07)))                       # big glint
        paint((1, 1, 1), 0.85 * cov(ell(cx - s * 0.09, -0.14, 0.04, 0.032)))                  # small glint
        # upper lid: a thick dark line over the top of the eye, with a flick at the outer corner
        lid = np.abs(ell(cx, 0.0, 0.27, 0.31)) - 0.024
        paint((0.26, 0.15, 0.12), cov(lid) * (Y > 0.04))
        paint((0.26, 0.15, 0.12), cov(seg(cx + s * 0.24, 0.13, cx + s * 0.29, 0.17, 0.026)))
        paint((0.80, 0.55, 0.45), 0.6 * cov(np.abs(ell(cx, 0.0, 0.27, 0.31)) - 0.008) * (Y < -0.15))  # lower lid
    # nose: a small rounded triangle with a highlight; mouth: a short line and a soft smile
    nose = np.minimum(ell(0, -0.34, 0.12, 0.065), ell(0, -0.385, 0.06, 0.05))
    paint((0.43, 0.27, 0.27), cov(nose))
    paint((1, 1, 1), 0.55 * cov(ell(-0.02, -0.315, 0.045, 0.017)))
    paint((0.55, 0.35, 0.34), cov(seg(0, -0.42, 0, -0.5, 0.014)))
    smile = np.abs(ell(0, -0.44, 0.17, 0.1)) - 0.008
    paint((0.55, 0.35, 0.34), cov(smile) * (Y < -0.5))
    # screen edge: a soft darker rim and a thin black border
    r = np.hypot(X, Y)
    paint((0.45, 0.28, 0.2), 0.3 * np.clip((r - 0.9) / 0.08, 0, 1))
    paint((0.05, 0.05, 0.06), np.clip((r - 0.965) / 0.02, 0, 1))
    return np.clip(img, 0, 1)


def png_bytes(img):
    import zlib
    h, w, _ = img.shape
    raw = b"".join(b"\x00" + (img[y] * 255 + 0.5).astype(np.uint8).tobytes() for y in range(h))
    def chunk(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")


def head_parts():
    """Relative to the neck joint: the helmet with a hair tuft, the face screen (textured) with its bezel, the
    sensor bar on the brow, and fur tufts on the cheeks below the ears."""
    d = {}
    add(d, "orange", ellipsoid(HEAD_C, HEAD_R, nu=44, nv=24))
    # hair tuft: a swoop rising from the forehead over the top, curling back
    add(d, "tuft", *[ellipsoid(c, r, frame(dv, (0, 0, 1.0))) for c, r, dv in (
        ((0, 0.245, 0.0), (0.06, 0.05, 0.075), (0, 1, 0.3)),
        ((0, 0.255, -0.06), (0.055, 0.045, 0.07), (0, 1, -0.5)),
        ((0, 0.22, -0.11), (0.05, 0.04, 0.06), (0, 0.4, -1)))])
    face, bezel = screen_mesh()
    add(d, "screen", face)
    add(d, "black", bezel)
    # sensor bar across the top edge of the screen, with three lenses
    zb = float(shell_z(0, SCREEN_C + SCREEN_B * 0.93)) + 0.012
    add(d, "black", capsule((-0.042, SCREEN_C + SCREEN_B * 0.93, zb), (0.042, SCREEN_C + SCREEN_B * 0.93, zb), 0.016, 14, 0.55, (0, 1, 0)))
    for x in (-0.026, 0.0, 0.026):
        add(d, "lens", ellipsoid((x, SCREEN_C + SCREEN_B * 0.93, zb + 0.007), (0.006, 0.006, 0.003)))
    # fur tufts on the side of the head, below each ear, pointing back
    for s in (1, -1):
        for k, (y, dy, L) in enumerate(((0.12, 0.1, 0.07), (0.085, -0.15, 0.065), (0.055, -0.45, 0.05))):
            base = (s * 0.105, y, -0.035)
            add(d, "orange", leaf(base, (s * 0.55, dy, -0.8), L, 0.022, 0.008, up=(s * 1.0, 0, 0)))
    return d


def ear_parts(side):
    """Relative to the ear joint: a long pointed ear rising up and out from the side of the head, cream inside."""
    dirn = np.array([side * 0.42, 0.9, -0.1]); dirn /= np.linalg.norm(dirn)
    R = frame(dirn, (0, 0, 1.0))
    d = {}
    add(d, "orange", leaf((0, 0, 0), dirn, 0.23, 0.052, 0.014), ellipsoid((0, 0, 0), (0.028, 0.032, 0.032)))
    add(d, "inner", leaf(dirn * 0.03 + R[:, 2] * 0.008, dirn, 0.17, 0.033, 0.006))
    return d


def upperarm_parts(side):
    d = {}
    add(d, "orange", ellipsoid((side * 0.008, -0.005, 0), (0.055, 0.06, 0.055)), capsule((0, -0.03, 0), (0, -0.13, 0), 0.041, 18))
    add(d, "metal", capsule((-0.03, -UPPER, 0), (0.03, -UPPER, 0), 0.034, 16))   # elbow
    # black cable from behind the shoulder, over the top and down the back of the arm
    add(d, "black", *chain([(-side * 0.07, -0.02, -0.06), (-side * 0.03, 0.06, -0.065), (side * 0.03, 0.065, -0.06),
                            (side * 0.06, 0.0, -0.05), (side * 0.05, -0.11, -0.045)], 0.009))
    return d


def forearm_parts(side):
    d = {}
    add(d, "metal", capsule((0, -0.01, 0), (0, -0.055, 0), 0.031, 16), capsule((0, -0.14, 0), (0, -0.185, 0), 0.026, 16))
    add(d, "orange", capsule((0, -0.06, 0), (0, -0.13, 0), 0.037, 18))
    return d


def hand_parts(side):
    """An orange five-fingered hand, palm facing the body, fingers a little curled."""
    d = {}
    inward = -side
    add(d, "metal", ellipsoid((0, -0.008, 0), (0.024, 0.016, 0.024)))
    add(d, "orange", ellipsoid((0, -0.05, 0.004), (0.017, 0.042, 0.036)))
    for k, z in enumerate((-0.024, -0.008, 0.008, 0.024)):
        L = 0.05 if k in (1, 2) else 0.044
        add(d, "orange", *chain([(0, -0.085, z), (inward * 0.006, -0.085 - L * 0.6, z), (inward * 0.018, -0.085 - L, z)], 0.0085, 8))
    add(d, "orange", *chain([(inward * 0.006, -0.045, 0.034), (inward * 0.016, -0.075, 0.046), (inward * 0.024, -0.098, 0.044)], 0.009, 8))
    return d


def ball_parts():
    return {"ball": [ellipsoid((0, 0, 0), (BALL_R, BALL_R, BALL_R), nu=40, nv=22)]}


def ring_parts():
    d = {}
    add(d, "orange", torus(np.array([0, 0.032, 0]), 0.26, 0.02))
    add(d, "black", torus(np.array([0, 0.012, 0]), 0.26, 0.012))
    return d


# ---------- glb writer ----------
class Glb:
    def __init__(self):
        self.bin = bytearray(); self.views = []; self.acc = []; self.meshes = []; self.nodes = []
        self.mats = list(MATS)

    def _add(self, arr, comp, typ, target, minmax=False):
        data = arr.tobytes()
        while len(self.bin) % 4: self.bin.append(0)
        self.views.append({"buffer": 0, "byteOffset": len(self.bin), "byteLength": len(data), "target": target})
        self.bin += data
        a = {"bufferView": len(self.views) - 1, "componentType": comp, "count": len(arr), "type": typ}
        if minmax: a["min"] = arr.min(0).tolist(); a["max"] = arr.max(0).tolist()
        self.acc.append(a)
        return len(self.acc) - 1

    def mesh(self, name, parts):
        prims = []
        for mat, shapes in parts.items():
            P, N, T, UV = merge(shapes)
            p = self._add(P.astype(np.float32), 5126, "VEC3", 34962, True)
            n = self._add(N.astype(np.float32), 5126, "VEC3", 34962)
            attrs = {"POSITION": p, "NORMAL": n}
            if UV is not None: attrs["TEXCOORD_0"] = self._add(UV.astype(np.float32), 5126, "VEC2", 34962)
            i = self._add(T.astype(np.uint32).reshape(-1), 5125, "SCALAR", 34963)
            prims.append({"attributes": attrs, "indices": i, "material": self.mats.index(mat)})
        self.meshes.append({"name": name, "primitives": prims})
        return len(self.meshes) - 1

    def node(self, name, t, parts=None, children=()):
        n = {"name": name, "translation": [float(x) for x in t]}
        if parts: n["mesh"] = self.mesh(name, parts)
        if children: n["children"] = list(children)
        self.nodes.append(n)
        return len(self.nodes) - 1

    def write(self, path, root):
        mats = [{"name": k, "pbrMetallicRoughness": {"baseColorFactor": list(c) + [1.0], "metallicFactor": m, "roughnessFactor": r},
                 "emissiveFactor": list(e)} for k, (c, e, m, r) in MATS.items()]
        # the face texture, on the screen's colour and glow
        png = png_bytes(face_texture())
        while len(self.bin) % 4: self.bin.append(0)
        self.views.append({"buffer": 0, "byteOffset": len(self.bin), "byteLength": len(png)})
        self.bin += png
        scr = mats[self.mats.index("screen")]
        scr["pbrMetallicRoughness"]["baseColorTexture"] = {"index": 0}
        scr["emissiveTexture"] = {"index": 0}
        gl = {"asset": {"version": "2.0", "generator": "Reachoreo build_mirokai_glb.py"}, "scene": 0,
              "images": [{"bufferView": len(self.views) - 1, "mimeType": "image/png", "name": "mirokai_face"}],
              "samplers": [{"magFilter": 9729, "minFilter": 9987, "wrapS": 33071, "wrapT": 33071}],
              "textures": [{"sampler": 0, "source": 0}],
              "scenes": [{"nodes": [root]}], "nodes": self.nodes, "meshes": self.meshes, "materials": mats,
              "accessors": self.acc, "bufferViews": self.views, "buffers": [{"byteLength": len(self.bin)}]}
        js = json.dumps(gl, separators=(",", ":")).encode()
        js += b" " * (-len(js) % 4)
        while len(self.bin) % 4: self.bin.append(0)
        out = struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(js) + 8 + len(self.bin))
        out += struct.pack("<II", len(js), 0x4E4F534A) + js + struct.pack("<II", len(self.bin), 0x004E4942) + bytes(self.bin)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(out)


def main():
    g = Glb()
    ear_l = g.node("ear_l", EAR * [1, 1, 1], ear_parts(1))
    ear_r = g.node("ear_r", EAR * [-1, 1, 1], ear_parts(-1))
    head = g.node("head", NECK - BALL_C, head_parts(), [ear_l, ear_r])
    arms = []
    for s, sfx in ((1, "l"), (-1, "r")):
        hand = g.node(f"hand_{sfx}", (0, -FORE, 0), hand_parts(s))
        fore = g.node(f"forearm_{sfx}", (0, -UPPER, 0), forearm_parts(s), [hand])
        arms.append(g.node(f"upperarm_{sfx}", SHOULDER * [s, 1, 1] - BALL_C, upperarm_parts(s), [fore]))
    body = g.node("body", BALL_C, body_parts(), [head] + arms)
    ball = g.node("ball", BALL_C, ball_parts())
    ring = g.node("ring", (0, 0, 0), ring_parts())
    root = g.node("Mirokai", (0, 0, 0), None, [ring, ball, body])
    g.write(OUT, root)
    print(f"wrote {OUT} ({OUT.stat().st_size // 1024} KB, {len(g.meshes)} meshes)")


if __name__ == "__main__":
    main()
