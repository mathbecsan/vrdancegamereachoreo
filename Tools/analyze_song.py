#!/usr/bin/env python3
"""Map a song for a level: beats, bars and sections (intro / verse / chorus / bridge / outro), numpy only.

  python3 Tools/analyze_song.py SONG.(ogg|mp3|wav) --bpm 162.33 --downbeat 0.595 --out song_map.json

How it works (no machine-learning model, nothing downloaded):
  - ffmpeg decodes the song to mono 22.05 kHz; a short-time FFT gives, per bar of 4 beats, the loudness (RMS),
    the brightness (spectral centroid) and a 12-note chroma (which notes sound);
  - bars that sound alike (chroma + loudness) are compared all against all; a novelty curve (a checkerboard
    kernel along that similarity matrix) peaks where the music changes, snapped to 4-bar phrases;
  - sections are grouped by how alike they sound; the loudest group that comes back is the chorus, the other
    repeated group the verse, a one-off in the middle the bridge, quiet ends intro and outro.
It's a good first map, to be checked by ear: the level editor lets you move any boundary.
"""
import argparse, json, subprocess, sys
import numpy as np

SR = 22050


def decode(path):
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", path, "-ac", "1", "-ar", str(SR), "-f", "f32le", "-"],
                         check=True, capture_output=True).stdout
    return np.frombuffer(raw, dtype=np.float32)


def stft_mag(y, n_fft=4096, hop=1024):
    win = np.hanning(n_fft).astype(np.float32)
    n = 1 + max(0, (len(y) - n_fft) // hop)
    frames = np.lib.stride_tricks.as_strided(y, shape=(n, n_fft), strides=(y.strides[0] * hop, y.strides[0]))
    return np.abs(np.fft.rfft(frames * win, axis=1)), hop


def chroma_matrix(n_fft):
    freqs = np.fft.rfftfreq(n_fft, 1.0 / SR)
    m = np.zeros((12, len(freqs)), dtype=np.float32)
    ok = (freqs > 55) & (freqs < 5000)
    pc = (np.round(12 * np.log2(freqs[ok] / 440.0)) + 9) % 12   # pitch class, A = 9
    m[pc.astype(int), np.nonzero(ok)[0]] = 1.0
    return m


def novelty(S, k):
    """Checkerboard kernel along the diagonal of a similarity matrix."""
    n = len(S)
    g = np.outer(np.hanning(2 * k), np.hanning(2 * k))
    sign = np.ones((2 * k, 2 * k)); sign[:k, k:] = -1; sign[k:, :k] = -1
    K = g * sign
    pad = np.pad(S, k, mode="edge")
    return np.array([np.sum(pad[i:i + 2 * k, i:i + 2 * k] * K) for i in range(n)])


def find_beat(y, bpm_guess, beats_per_bar=4):
    """Tempo and first downbeat: the beat grid (tempo within +-3 % of the guess, any phase) that lands on the most
    onsets (spectral flux, 5.8 ms frames); then the beat of the bar where the low end (kick drum, bass) hits
    hardest is the downbeat. Assumes a steady tempo, as studio-made songs have."""
    mag, hop = stft_mag(y, n_fft=1024, hop=128)
    fr = SR / hop
    freqs = np.fft.rfftfreq(1024, 1.0 / SR)
    flux = np.r_[0, np.maximum(0, np.diff(np.log1p(mag), axis=0)).sum(axis=1)]
    low = np.r_[0, np.maximum(0, np.diff(np.log1p(mag[:, freqs < 150]), axis=0)).sum(axis=1)]
    flux = (flux - flux.mean()) / (flux.std() + 1e-9)
    n = len(flux)
    best = (-1e9, bpm_guess, 0.0)
    for bpm in np.arange(bpm_guess * 0.97, bpm_guess * 1.03, bpm_guess * 0.0005):
        period = 60.0 / bpm * fr
        for ph in np.arange(0, period, 1.0):
            idx = np.round(np.arange(ph, n - 1, period)).astype(int)
            sc = flux[idx].mean()
            if sc > best[0]: best = (sc, bpm, ph)
    _, bpm, ph = best
    period = 60.0 / bpm * fr
    idx = np.round(np.arange(ph, n - 1, period)).astype(int)
    strength = [low[idx[k::beats_per_bar]].mean() for k in range(beats_per_bar)]
    k = int(np.argmax(strength))
    return float(bpm), float((ph + k * period) / fr)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("song"); ap.add_argument("--bpm", type=float, required=True,
                    help="the tempo, or a close guess (refined within +-3 %% when --downbeat is auto)")
    ap.add_argument("--downbeat", default="auto", help="first downbeat in seconds, or auto"); ap.add_argument("--out", required=True)
    ap.add_argument("--beats-per-bar", type=int, default=4)
    ap.add_argument("--by-energy", action="store_true",
                    help="for instrumentals: 8-bar phrases labelled by energy (peaks = chorus, dips = break)")
    a = ap.parse_args()

    y = decode(a.song)
    dur = len(y) / SR
    if a.downbeat == "auto":
        a.bpm, a.downbeat = find_beat(y, a.bpm, a.beats_per_bar)
        print(f"beat: {a.bpm:.2f} BPM, first downbeat at {a.downbeat:.3f} s")
    else:
        a.downbeat = float(a.downbeat)
    beat = 60.0 / a.bpm
    beats = [a.downbeat + i * beat for i in range(int((dur - a.downbeat) / beat) + 1)]
    bar_len = beat * a.beats_per_bar
    bars = [a.downbeat + i * bar_len for i in range(int((dur - a.downbeat) / bar_len))]

    mag, hop = stft_mag(y)
    n_fft = 4096
    t = (np.arange(len(mag)) * hop + n_fft / 2) / SR
    freqs = np.fft.rfftfreq(n_fft, 1.0 / SR)
    power = mag ** 2
    rms = np.sqrt(power.mean(axis=1))
    centroid = (power * freqs).sum(axis=1) / (power.sum(axis=1) + 1e-9)
    chroma = chroma_matrix(n_fft) @ power.T                   # 12 x frames
    flux = np.r_[0, np.maximum(0, np.diff(mag, axis=0)).sum(axis=1)]

    feats, loud, bright, busy = [], [], [], []
    for b in bars:
        sel = (t >= b) & (t < b + bar_len)
        if not sel.any():
            sel = np.abs(t - b) == np.abs(t - b).min()
        c = chroma[:, sel].mean(axis=1); c = c / (np.linalg.norm(c) + 1e-9)
        feats.append(c); loud.append(rms[sel].mean()); bright.append(centroid[sel].mean()); busy.append(flux[sel].mean())
    feats = np.array(feats); loud = np.array(loud); bright = np.array(bright); busy = np.array(busy)
    ln = (loud - loud.min()) / (np.ptp(loud) + 1e-9)
    bn = (bright - bright.min()) / (np.ptp(bright) + 1e-9)
    fn = (busy - busy.min()) / (np.ptp(busy) + 1e-9)
    energy = 0.6 * ln + 0.2 * bn + 0.2 * fn

    # Similarity of bars: chroma (cosine) with a little loudness, so a loud chorus differs from a quiet verse.
    X = np.c_[feats, 0.5 * ln[:, None]]
    X = X / (np.linalg.norm(X, axis=1, keepdims=True) + 1e-9)
    S = X @ X.T
    nov = novelty(S, 4)
    nov = (nov - nov.min()) / (np.ptp(nov) + 1e-9)

    # Boundaries: novelty peaks, on 4-bar phrases, at least 8 bars apart, clearly above the song's usual change.
    # A bar where the loudness jumps (a quiet intro or a drop) counts too.
    jump = np.r_[0, np.abs(np.diff(np.convolve(ln, np.ones(4) / 4, mode="same")))]
    score = nov + 2.0 * jump / (jump.max() + 1e-9)
    thr = score.mean() + 0.25 * score.std()
    cands = [i for i in range(4, len(bars) - 2, 4)]
    peak = {i: max(score[max(0, i - 1):i + 2]) for i in cands}
    cands.sort(key=lambda i: -peak[i])
    picked = []
    for i in cands:
        if peak[i] < thr: break
        if all(abs(i - j) >= 8 for j in picked): picked.append(i)
    bounds = [0] + sorted(picked) + [len(bars)]

    segs = []
    for s, e in zip(bounds[:-1], bounds[1:]):
        segs.append({"startBar": s, "endBar": e, "energy": float(energy[s:e].mean()),
                     "chroma": feats[s:e].mean(axis=0)})
    # Group segments that sound alike.
    groups = []
    for i, sg in enumerate(segs):
        for g in groups:
            ref = segs[g[0]]["chroma"]
            if float(np.dot(ref, sg["chroma"]) / (np.linalg.norm(ref) * np.linalg.norm(sg["chroma"]) + 1e-9)) > 0.97:
                g.append(i); break
        else:
            groups.append([i])
    repeated = [g for g in groups if len(g) > 1]
    chorus = max(repeated, key=lambda g: np.mean([segs[i]["energy"] for i in g]), default=None)
    verse = max([g for g in repeated if g is not chorus], key=len, default=None)
    labels = []
    for i, sg in enumerate(segs):
        if chorus and i in chorus: lab = "chorus"
        elif verse and i in verse: lab = "verse"
        elif i == 0 and sg["energy"] < np.median(energy): lab = "intro"
        elif i == len(segs) - 1: lab = "outro"
        elif 0 < i < len(segs) - 1: lab = "bridge" if len(segs) > 4 and sg["energy"] < 0.5 else "verse"
        else: lab = "verse"
        labels.append(lab)

    # The bridge: the middle section that sounds least like any other (not a chorus); the finale: a long last
    # section before the outro.
    def sim(i, j):
        a_, b_ = segs[i]["chroma"], segs[j]["chroma"]
        return float(np.dot(a_, b_) / (np.linalg.norm(a_) * np.linalg.norm(b_) + 1e-9))
    mids = [i for i in range(1, len(segs) - 1) if labels[i] != "chorus" and segs[i]["startBar"] > len(bars) * 0.35]
    if mids:
        uniq = min(mids, key=lambda i: max(sim(i, j) for j in range(len(segs)) if j != i))
        labels[uniq] = "bridge"
    last = len(segs) - 2 if labels[-1] == "outro" else len(segs) - 1
    if last > 0 and labels[last] == "verse" and segs[last]["endBar"] - segs[last]["startBar"] >= 16:
        labels[last] = "finale"

    if a.by_energy:
        # Instrumentals change by energy more than by harmony: one section per 8-bar phrase.
        ph = list(range(0, len(bars), 8))
        pe = [float(energy[i:i + 8].mean()) for i in ph]
        hi, lo = np.percentile(pe, 70), np.percentile(pe, 25)
        segs, labels = [], []
        for k, i in enumerate(ph):
            j = min(len(bars), i + 8)
            lab = "chorus" if pe[k] >= hi else "break" if pe[k] <= lo else "verse"
            if k == 0 and pe[k] < np.median(pe): lab = "intro"
            if k == len(ph) - 1 and (pe[k] < lo or j - i < 6): lab = "outro"
            segs.append({"startBar": i, "endBar": j, "energy": pe[k]}); labels.append(lab)

    out = {"format": "reachoreo.songmap/1", "bpm": a.bpm, "beatsPerBar": a.beats_per_bar, "firstDownbeat": a.downbeat,
           "duration": round(dur, 3), "beats": [round(b, 4) for b in beats], "bars": [round(b, 4) for b in bars],
           "barEnergy": [round(float(e), 3) for e in energy],
           "sections": [{"label": labels[i], "start": round(bars[s["startBar"]], 3),
                         "end": round(bars[s["endBar"]] if s["endBar"] < len(bars) else dur, 3),
                         "startBar": s["startBar"], "bars": s["endBar"] - s["startBar"], "energy": round(s["energy"], 3)}
                        for i, s in enumerate(segs)]}
    json.dump(out, open(a.out, "w"), indent=1)
    for s in out["sections"]:
        print(f'{s["label"]:7s} {s["start"]:6.1f}-{s["end"]:6.1f} s  bars {s["startBar"]:3d}+{s["bars"]:2d}  energy {s["energy"]:.2f}')


if __name__ == "__main__":
    sys.exit(main())
