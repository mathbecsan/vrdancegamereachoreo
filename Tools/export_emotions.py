#!/usr/bin/env python3
"""Export Pollen Robotics' Reachy Mini Emotions Library (Apache-2.0) for the game.

Reads the library from the Hugging Face cache (the reachy daemon downloads it there), and writes
Assets/StreamingAssets/Expressions/:
  index.json          every expression: name, title, mood, duration, description
  <name>.json         motion at 25 fps, in the game's SDK units, 7 numbers per frame, frames one after another:
                      roll deg, pitch deg, yaw deg, head z mm, body yaw rad, antenna right rad, antenna left rad
  <name>.ogg          its sound, re-encoded Opus -> Vorbis (Unity can't decode Opus), 2 channels (the ffmpeg Vorbis encoder needs 2), 24 kHz
  LICENSE.txt         Apache-2.0 notice and source

The head pose in the library is a 4x4 matrix in the robot's base frame (x forward, y left, z up, metres);
it's turned into R.from_euler("xyz", [roll, pitch, yaw]) angles, the same convention the daemon uses for
the XYZRPY target the game sends (ReachyLink). The small x/y head shifts are dropped (the game's head only
rises and sinks).

Usage:  python3 -I Tools/export_emotions.py   (needs ffmpeg)
"""
import glob, json, math, os, shutil, subprocess, sys

FPS = 25
SRC_GLOB = os.path.expanduser("~/.cache/huggingface/hub/datasets--pollen-robotics--reachy-mini-emotions-library/snapshots/*/")
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Assets", "StreamingAssets", "Expressions")

# Moods for the game's menus and controller sticks. Every move lands in exactly one.
MOODS = {
    "Happy":     ["cheerful", "enthusiastic", "laughing", "proud", "success", "loving", "grateful", "welcoming",
                  "amazed", "electric", "relief", "yes"],
    "Calm":      ["serenity", "calming", "attentive", "thoughtful", "understanding", "curious", "inquiring",
                  "waiting", "shy", "helpful", "come"],
    "Sad":       ["sad", "downcast", "lonely", "resigned", "tired", "exhausted", "boredom", "yes_sad", "no_sad",
                  "dying", "lost"],
    "Surprised": ["surprised", "scared", "fear", "oops", "confused", "uncertain", "incomprehensible", "anxiety"],
    "Grumpy":    ["irritated", "frustrated", "furious", "rage", "displeased", "impatient", "contempt", "disgusted",
                  "reprimand", "go_away", "indifferent", "uncomfortable", "no_excited", "no"],
    "Dance":     ["dance", "toc-toc-toc"],
    "Sleep":     ["sleep", "mini-deep-sleep", "wake-mini-up"],
}


def mood_of(name):
    base = name.rstrip("0123456789")
    for mood, keys in MOODS.items():
        if base in keys or name in keys:
            return mood
    return "Calm"


def title_of(name):
    base = name.rstrip("0123456789").replace("_", " ").replace("-", " ")
    num = name[len(name.rstrip("0123456789")):]
    return base.capitalize() + (f" {num}" if num and num != "1" else "")


def rpy(m):
    """R = Rz(yaw) Ry(pitch) Rx(roll) -> degrees."""
    pitch = math.asin(max(-1.0, min(1.0, -m[2][0])))
    roll = math.atan2(m[2][1], m[2][2])
    yaw = math.atan2(m[1][0], m[0][0])
    return [math.degrees(roll), math.degrees(pitch), math.degrees(yaw)]


def sample(times, frames, t):
    """Frame at time t, linearly between recorded samples (angles don't wrap here: small ranges)."""
    if t <= times[0]:
        return frames[0]
    if t >= times[-1]:
        return frames[-1]
    lo, hi = 0, len(times) - 1
    while hi - lo > 1:
        mid = (lo + hi) // 2
        if times[mid] <= t:
            lo = mid
        else:
            hi = mid
    k = (t - times[lo]) / max(1e-6, times[hi] - times[lo])
    a, b = frames[lo], frames[hi]
    return [a[i] + (b[i] - a[i]) * k for i in range(len(a))]


def main():
    srcs = sorted(glob.glob(SRC_GLOB))
    if not srcs:
        sys.exit("Emotions library not found in the Hugging Face cache. Start a Reachy daemon once with internet, "
                 "or: python -c \"from reachy_mini.motion.recorded_move import RecordedMoves as R; "
                 "R('pollen-robotics/reachy-mini-emotions-library')\"")
    src = srcs[-1]
    if not shutil.which("ffmpeg"):
        sys.exit("ffmpeg is needed (brew install ffmpeg)")
    os.makedirs(OUT, exist_ok=True)

    meta = {}
    mp = os.path.join(src, "metadata.jsonl")
    if os.path.exists(mp):
        for line in open(mp):
            if line.strip():
                d = json.loads(line)
                meta[d.get("title") or d["motion_file"][:-5]] = d.get("description", "")

    index = []
    for f in sorted(glob.glob(os.path.join(src, "*.json"))):
        name = os.path.basename(f)[:-5]
        d = json.load(open(f))
        times = d["time"]
        raw = []
        for s in d["set_target_data"]:
            m = s["head"]
            r, p, y = rpy(m)
            ant = s.get("antennas") or [0.0, 0.0]
            raw.append([r, p, y, m[2][3] * 1000.0, s.get("body_yaw", 0.0), ant[0], ant[1]])
        dur = times[-1] - times[0]
        n = int(round(dur * FPS)) + 1
        frames = [[round(v, 3) for v in sample(times, raw, times[0] + i / FPS)] for i in range(n)]
        has_sound = os.path.exists(os.path.join(src, name + ".ogg"))
        json.dump({"format": "reachoreo.expression/1", "name": name, "fps": FPS, "duration": round(dur, 3),
                   "channels": ["roll", "pitch", "yaw", "zMm", "bodyYaw", "antRight", "antLeft"],
                   "frameSize": 7, "frames": [v for fr in frames for v in fr]}, open(os.path.join(OUT, name + ".json"), "w"), separators=(",", ":"))
        if has_sound:
            subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", os.path.join(src, name + ".ogg"), "-ac", "2",
                            "-ar", "24000", "-c:a", "vorbis", "-strict", "-2", "-b:a", "64k",
                            os.path.join(OUT, name + ".ogg")], check=True)
        index.append({"name": name, "title": title_of(name), "mood": mood_of(name), "duration": round(dur, 2),
                      "sound": has_sound, "description": meta.get(name, d.get("description", ""))})

    moods = list(MOODS.keys())
    index.sort(key=lambda e: (moods.index(e["mood"]), e["name"]))
    json.dump({"format": "reachoreo.expressions/1", "moods": moods, "expressions": index,
               "source": "pollen-robotics/reachy-mini-emotions-library", "license": "Apache-2.0"},
              open(os.path.join(OUT, "index.json"), "w"), indent=1)
    with open(os.path.join(OUT, "LICENSE.txt"), "w") as lf:
        lf.write("Reachy Mini Emotions Library by Pollen Robotics, Apache License 2.0\n"
                 "https://huggingface.co/datasets/pollen-robotics/reachy-mini-emotions-library\n"
                 "Full licence text: LICENSE-Apache-2.0.txt (next to this file)\n\n"
                 "Changes for Reachoreo (Tools/export_emotions.py): motion resampled from 50 to 25 fps and converted\n"
                 "from 4x4 head matrices to roll/pitch/yaw/height; small sideways head shifts dropped; sounds\n"
                 "re-encoded from Opus to Vorbis (24 kHz).\n")
    lic = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Assets", "Reachoreo", "Robots", "LICENSE-Apache-2.0.txt")
    if os.path.exists(lic):
        shutil.copy(lic, os.path.join(OUT, "LICENSE-Apache-2.0.txt"))
    by = {}
    for e in index:
        by[e["mood"]] = by.get(e["mood"], 0) + 1
    print(f"{len(index)} expressions -> {os.path.normpath(OUT)}  ({', '.join(f'{k} {v}' for k, v in by.items())})")


if __name__ == "__main__":
    main()
