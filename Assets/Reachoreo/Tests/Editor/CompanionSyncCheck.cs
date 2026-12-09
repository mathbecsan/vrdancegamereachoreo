using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Reachoreo.EditorTools
{
    /// <summary>
    /// Reachoreo > Test > Companion sync check (Play mode): plays a stretch of every song with Stretch 3, Sprout, Mirokai and
    /// gitamini joined, with the simulated player, and reports for each robot whether it follows the level's coach,
    /// how much it moves, and how strongly its motion pulses with the music's beat (motion binned by beat phase).
    /// Also reports how far a plain-BPM clock would drift from the song's tracked beats.
    /// </summary>
    static class CompanionSyncCheck
    {
        const float SampleSeconds = 14f;
        static readonly string[] Ids = { "stretch", "sprout", "gita", "mirokai" };

        class Track
        {
            public string name; public Transform root; public Transform[] parts;
            public Vector3[] lastP; public Quaternion[] lastR;
            public readonly float[] bins = new float[8]; public readonly int[] counts = new int[8];
            public float total; public int frames;
            public readonly List<float> series = new List<float>();
        }

        static PerformanceDirector d;
        static List<DanceInfo> songs;
        static int index;
        static float t0;
        static bool started, freestyleRound;
        static List<Track> tracks; static Track coach; static readonly List<float> times = new List<float>();
        static int followFrames, playFrames;
        static float maxOldDrift;
        static StringBuilder report;
        public static string ReportPath;

        [MenuItem("Reachoreo/Test/Companion sync check")]
        public static void Run()
        {
            if (!EditorApplication.isPlaying) { Debug.LogWarning("Companion sync check: enter Play mode first."); return; }
            d = Object.FindFirstObjectByType<PerformanceDirector>();
            songs = DanceLibrary.All.ToList();
            foreach (var s in songs) foreach (var id in Ids) GameSession.SetCompanion(s.id, id, true);
            DemoDancer.Begin(d);
            index = -1; report = new StringBuilder();
            report.AppendLine("song | robot | following coach % | motion | beat pulse (peak/mean) | peak phase");
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
            Next();
        }

        static void Next()
        {
            index++;
            freestyleRound = index >= songs.Count;
            if (index > songs.Count)
            {
                EditorApplication.update -= Tick;
                d.ToMenu();
                Debug.Log("COMPANION_CHECK_DONE\n" + report);
                if (!string.IsNullOrEmpty(ReportPath)) File.WriteAllText(ReportPath, report.ToString());
                return;
            }
            var song = freestyleRound ? (songs.Find(x => x.id == "vicious-hip-hop") ?? songs[0]) : songs[index];
            if (freestyleRound) d.StartFreestyle(song);
            else d.StartDance(song, Mathf.Min(1, song.sections.Count - 1));
            started = false; tracks = null; followFrames = playFrames = 0; maxOldDrift = 0f;
        }

        static Track Make(string name, Transform root)
        {
            var parts = root.GetComponentsInChildren<Transform>(true).Where(x => x.GetComponent<Renderer>() != null || x.childCount > 0).ToArray();
            return new Track { name = name, root = root, parts = parts, lastP = parts.Select(p => p.position).ToArray(), lastR = parts.Select(p => p.rotation).ToArray() };
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || d == null) { EditorApplication.update -= Tick; return; }
            if (d.state != PerformanceDirector.State.Playing) { if (started) Finish(); return; }
            if (!started)
            {
                started = true; t0 = Time.realtimeSinceStartup;
                tracks = new List<Track>();
                var crew = CompanionCrew.Active;
                foreach (var go in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(x => x.name.EndsWith("(companion)")))
                    if (go.gameObject.activeInHierarchy) tracks.Add(Make(go.name.Replace(" (companion)", ""), go));
                if (d.robots != null && d.robots.reachyA != null && d.robots.reachyA.isActiveAndEnabled) tracks.Add(Make("Reachy A (reference)", d.robots.reachyA.transform));
                var place = Object.FindFirstObjectByType<PlaceRig>();
                var coachAnim = place != null && place.coach != null ? place.coach.GetComponentsInChildren<Animator>(false).FirstOrDefault(a => a.isActiveAndEnabled) : null;
                coach = coachAnim != null ? Make("coach", coachAnim.transform) : null;
                times.Clear();
            }
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            playFrames++;
            if (CompanionCrew.TryFollow(out _)) followFrames++;
            float beat = d.BeatAt(d.DanceTime, out _);
            if (d.song != null && d.song.bpm > 0f) maxOldDrift = Mathf.Max(maxOldDrift, Mathf.Abs(d.DanceTime * d.song.bpm / 60f - beat));
            int bin = Mathf.Clamp((int)((beat - Mathf.Floor(beat)) * 8f), 0, 7);
            times.Add(Time.realtimeSinceStartup);
            foreach (var tr in coach != null ? tracks.Append(coach) : tracks)
            {
                float m = 0f;
                for (int i = 0; i < tr.parts.Length; i++)
                {
                    var p = tr.parts[i];
                    m += (p.position - tr.lastP[i]).magnitude * 10f + Quaternion.Angle(p.rotation, tr.lastR[i]) / 30f;
                    tr.lastP[i] = p.position; tr.lastR[i] = p.rotation;
                }
                m /= Mathf.Max(1, tr.parts.Length) * dt;
                tr.bins[bin] += m; tr.counts[bin]++; tr.total += m; tr.frames++; tr.series.Add(m);
            }
            if (Time.realtimeSinceStartup - t0 > SampleSeconds) Finish();
        }

        static void Finish()
        {
            var song = freestyleRound ? (songs.Find(x => x.id == "vicious-hip-hop") ?? songs[0]) : songs[index];
            string label = (freestyleRound ? "FREESTYLE " : "") + song.title;
            string src = CompanionCrew.Active != null ? CompanionCrew.Active.Following.ToString() : "?";
            report.AppendLine($"{label} | old-clock drift {maxOldDrift:0.00} beats | following {src} {(playFrames > 0 ? 100f * followFrames / playFrames : 0f):0}%");
            foreach (var tr in tracks ?? new List<Track>())
            {
                var avg = Enumerable.Range(0, 8).Select(i => tr.counts[i] > 0 ? tr.bins[i] / tr.counts[i] : 0f).ToArray();
                float mean = avg.Average(), peak = avg.Max();
                int at = System.Array.IndexOf(avg, peak);
                string lag = coach != null ? Lag(coach.series, tr.series) : "no coach";
                report.AppendLine($"    {tr.name} | {lag} | motion {(tr.frames > 0 ? tr.total / tr.frames : 0f):0.00} | pulse {(mean > 1e-4f ? peak / mean : 0f):0.00} | peak at {at}/8 of the beat");
            }
            started = false;
            Next();
        }

        static List<float> Smooth(List<float> x, int n, int w)
        {
            var o = new List<float>(n); float sum = 0f;
            for (int i = 0; i < n; i++) { sum += x[i]; if (i >= w) sum -= x[i - w]; o.Add(sum / Mathf.Min(i + 1, w)); }
            return o;
        }

        /// <summary>When the robot's motion best matches the coach's: the delay (+ = the robot is later) and how well.</summary>
        static string Lag(List<float> a, List<float> b)
        {
            int n = Mathf.Min(a.Count, b.Count);
            if (n < 60 || times.Count < n) return "too short";
            float dt = (times[n - 1] - times[0]) / (n - 1);
            int maxK = Mathf.RoundToInt(0.6f / dt);
            // Smooth over ~0.25 s: per-frame motion jitters with the audio clock, and that would dominate.
            int w = Mathf.Max(1, Mathf.RoundToInt(0.25f / dt));
            a = Smooth(a, n, w); b = Smooth(b, n, w);
            float ma = 0, mb = 0; for (int i = 0; i < n; i++) { ma += a[i]; mb += b[i]; } ma /= n; mb /= n;
            float best = -2f; int bestK = 0;
            for (int k = -maxK; k <= maxK; k++)
            {
                float sab = 0, saa = 0, sbb = 0;
                for (int i = Mathf.Max(0, -k); i < n && i + k < n; i++)
                {
                    if (i + k < 0) continue;
                    float x = a[i] - ma, y = b[i + k] - mb; sab += x * y; saa += x * x; sbb += y * y;
                }
                float r = saa > 0 && sbb > 0 ? sab / Mathf.Sqrt(saa * sbb) : 0f;
                if (r > best) { best = r; bestK = k; }
            }
            return $"vs coach: lag {bestK * dt:+0.00;-0.00} s, match {best:0.00}";
        }
    }
}
