using System.Collections.Generic;
using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// "Freestyle with Reachy": you're not copying anyone; you're judged on dancing. Every count (2 beats) gets a score
    /// from 0 to 1 made of:
    ///   - movement (40 %): how far your hands, head and hips travel, for the count's length (standing still = Miss);
    ///   - variety (20 %): how different this count's shape is from your last eight (the same move over and over
    ///     scores less; something new scores more);
    ///   - size (15 %): how much space your hands cover (high, low, wide);
    ///   - on the beat (10 %): your fastest moment landing on a beat;
    ///   - Reachy (15 %): how much the Reachys move because of you (they copy you: head, body, antennas).
    /// Works with body tracking, or with the headset and Touch controllers (then hands are the controllers).
    /// </summary>
    public class FreestyleScore
    {
        public float wMove = 0.4f, wVariety = 0.2f, wSize = 0.15f, wBeat = 0.1f, wReachy = 0.15f;

        // This count so far
        float handPath, headPath, hipPath, peakSpeed, peakT, reachyPath; int frames;
        Vector3 lMin, lMax, rMin, rMax, featSum; int featN;
        Vector3? lPrev, rPrev, headPrev, hipPrev;
        SdkCommand? aPrev, bPrev;
        readonly List<float[]> recent = new List<float[]>();

        // Whole dance, for the summary
        public int Counts, Moving;
        public float EnergySum, VarietySum, SizeSum, ReachySum, BeatSum;
        public int ReachyMoments;
        public float LastMove, LastVariety, LastSize, LastBeat, LastReachy;

        public void Reset()
        {
            Counts = Moving = ReachyMoments = 0; EnergySum = VarietySum = SizeSum = ReachySum = BeatSum = 0f;
            recent.Clear(); ResetCount(); lPrev = rPrev = headPrev = hipPrev = null; aPrev = bPrev = null;
        }

        void ResetCount()
        {
            handPath = headPath = hipPath = peakSpeed = reachyPath = 0f; peakT = 0f; frames = 0; featN = 0; featSum = Vector3.zero;
            lMin = rMin = Vector3.one * 99f; lMax = rMax = Vector3.one * -99f;
        }

        /// <summary>One frame: where your head, hands and hips are (world), and what the Reachys were told to do.</summary>
        public void Sample(float dt, float tInCount, Vector3 head, Quaternion room, Vector3? lHand, Vector3? rHand, Vector3? hips, SdkCommand? a, SdkCommand? b)
        {
            if (dt <= 0f) return;
            frames++;
            Quaternion inv = Quaternion.Inverse(room);
            float speed = 0f;
            if (lHand.HasValue) { if (lPrev.HasValue) { float d = (lHand.Value - lPrev.Value).magnitude; handPath += d; speed += d / dt; } lPrev = lHand; var l = inv * (lHand.Value - head); lMin = Vector3.Min(lMin, l); lMax = Vector3.Max(lMax, l); featSum += l; featN++; }
            if (rHand.HasValue) { if (rPrev.HasValue) { float d = (rHand.Value - rPrev.Value).magnitude; handPath += d; speed += d / dt; } rPrev = rHand; var r = inv * (rHand.Value - head); rMin = Vector3.Min(rMin, r); rMax = Vector3.Max(rMax, r); featSum += new Vector3(-r.x, r.y, r.z) * 0.7f; }
            if (headPrev.HasValue) { float d = (head - headPrev.Value).magnitude; headPath += d; speed += 0.5f * d / dt; }
            headPrev = head;
            if (hips.HasValue) { if (hipPrev.HasValue) hipPath += (hips.Value - hipPrev.Value).magnitude; hipPrev = hips; }
            if (speed > peakSpeed) { peakSpeed = speed; peakT = tInCount; }
            reachyPath += Delta(a, ref aPrev) + Delta(b, ref bPrev);
        }

        static float Delta(SdkCommand? c, ref SdkCommand? prev)
        {
            if (!c.HasValue) return 0f;
            float d = 0f;
            if (prev.HasValue)
            {
                var p = prev.Value; var v = c.Value;
                d = Mathf.Abs(v.headYawDeg - p.headYawDeg) + Mathf.Abs(v.headPitchDeg - p.headPitchDeg) + Mathf.Abs(v.headRollDeg - p.headRollDeg)
                  + Mathf.Abs(v.bodyYawRad - p.bodyYawRad) * Mathf.Rad2Deg + 20f * (Mathf.Abs(v.antennaLeftRad - p.antennaLeftRad) + Mathf.Abs(v.antennaRightRad - p.antennaRightRad));
            }
            prev = c;
            return d;
        }

        /// <summary>The count is over (it lasted 'seconds', two beats): its score, 0..1.</summary>
        public float Judge(float seconds)
        {
            seconds = Mathf.Max(0.2f, seconds);
            if (frames < 3) { ResetCount(); return 0f; }
            float move = Mathf.Clamp01((handPath + 0.6f * headPath + 0.6f * hipPath) / (1.3f * seconds));
            float size = 0f;
            if (lMax.x > -90f) size += (lMax - lMin).magnitude;
            if (rMax.x > -90f) size += (rMax - rMin).magnitude;
            size = Mathf.Clamp01(size / 1.1f);
            // On the beat: the fastest moment's distance to the nearest beat (a count is two beats).
            float beatLen = seconds / 2f, off = Mathf.Abs(Mathf.Repeat(peakT + beatLen / 2f, beatLen) - beatLen / 2f);
            float onBeat = peakSpeed > 0.4f ? 1f - Mathf.Clamp01(off / (0.3f * beatLen)) : 0f;
            // Variety: this count's average hand shape and how much it moves, against the last eight counts.
            Vector3 shape = featN > 0 ? featSum / featN : Vector3.zero;
            var f = new[] { shape.x, shape.y, shape.z, move * 0.6f, size * 0.5f };
            float nearest = 9f;
            foreach (var g in recent) { float d2 = 0f; for (int i = 0; i < f.Length; i++) d2 += (f[i] - g[i]) * (f[i] - g[i]); nearest = Mathf.Min(nearest, Mathf.Sqrt(d2)); }
            // Only moving counts as dancing: variety and Reachy's motion score only as much as you move (the level's
            // own Reachy expressions move them too, and standing still is never new).
            float moving = Mathf.Clamp01(move * 2.5f);
            float variety = (recent.Count == 0 ? 0.6f : Mathf.Clamp01(nearest / 0.28f)) * moving;
            recent.Add(f); if (recent.Count > 8) recent.RemoveAt(0);
            float reachy = Mathf.Clamp01(reachyPath / (70f * seconds)) * moving;

            float s = wMove * move + wVariety * variety + wSize * size + wBeat * onBeat + wReachy * reachy;
            LastMove = move; LastVariety = variety; LastSize = size; LastBeat = onBeat; LastReachy = reachy;
            Counts++; EnergySum += move; VarietySum += variety; SizeSum += size; ReachySum += reachy; BeatSum += onBeat;
            if (reachy > 0.5f) ReachyMoments++;
            ResetCount();
            return s;
        }
    }
}
