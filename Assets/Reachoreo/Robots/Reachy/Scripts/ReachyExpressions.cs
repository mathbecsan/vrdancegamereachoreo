using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

namespace Reachoreo
{
    [Serializable]
    public class ExpressionInfo
    {
        public string name, title, mood, description;
        public float duration;
        public bool sound;
    }

    [Serializable]
    class ExpressionIndex { public string[] moods; public ExpressionInfo[] expressions; }

    [Serializable]
    class ExpressionFile { public string name; public int fps, frameSize; public float duration; public float[] frames; }

    /// <summary>One expression, ready to play: motion in SDK units at a fixed rate, and its sound.</summary>
    public class ExpressionClip
    {
        public ExpressionInfo info;
        public int fps;
        public float[] frames;        // frameSize 7: roll, pitch, yaw (deg), z (mm), body yaw, antenna right, antenna left (rad)
        public AudioClip audio;
        public float Duration => frames.Length / 7 > 1 ? (frames.Length / 7 - 1) / (float)fps : 0f;

        public SdkCommand Sample(float t)
        {
            int n = frames.Length / 7;
            float f = Mathf.Clamp(t * fps, 0f, n - 1);
            int i = Mathf.Min((int)f, n - 2); float k = f - i;
            if (n < 2) { i = 0; k = 0f; }
            float V(int ch) => n < 2 ? frames[ch] : Mathf.Lerp(frames[i * 7 + ch], frames[(i + 1) * 7 + ch], k);
            return new SdkCommand
            {
                headRollDeg = V(0), headPitchDeg = V(1), headYawDeg = V(2), headZmm = V(3),
                bodyYawRad = V(4), antennaRightRad = V(5), antennaLeftRad = V(6),
            };
        }
    }

    /// <summary>
    /// Pollen Robotics' Reachy Mini Emotions Library (Apache-2.0), exported for the game by Tools/export_emotions.py
    /// into StreamingAssets/Expressions: 85 recorded expressions in seven moods, each with its own sound.
    /// </summary>
    public static class ExpressionLibrary
    {
        public const string Dataset = "pollen-robotics/reachy-mini-emotions-library";
        public static readonly List<ExpressionInfo> All = new List<ExpressionInfo>();
        public static string[] Moods { get; private set; } = new string[0];
        public static bool Loaded { get; private set; }
        static readonly Dictionary<string, ExpressionClip> clips = new Dictionary<string, ExpressionClip>();
        static readonly System.Random rng = new System.Random();
        static string lastPicked;

        static string BaseUrl
        {
            get { var p = Application.streamingAssetsPath + "/Expressions"; return p.Contains("://") ? p : "file://" + p; }
        }

        public static IEnumerator Load()
        {
            if (Loaded) yield break;
            using (var req = UnityWebRequest.Get(BaseUrl + "/index.json"))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { Debug.LogWarning("Reachoreo: expressions index missing: " + req.error); yield break; }
                var idx = JsonUtility.FromJson<ExpressionIndex>(req.downloadHandler.text);
                All.Clear(); All.AddRange(idx.expressions); Moods = idx.moods;
            }
            Loaded = true;
            Debug.Log($"Reachoreo: {All.Count} Reachy expressions loaded ({string.Join(", ", Moods)})");
        }

        public static ExpressionInfo Find(string name) => All.Find(e => e.name == name);

        public static List<ExpressionInfo> InMood(string mood) => All.FindAll(e => e.mood == mood);

        /// <summary>A random expression of that mood, not the same one twice in a row; short ones only if asked.</summary>
        public static ExpressionInfo Pick(string mood, float maxSeconds = 999f)
        {
            var list = All.FindAll(e => e.mood == mood && e.duration <= maxSeconds);
            if (list.Count == 0) list = InMood(mood);
            if (list.Count == 0) return null;
            if (list.Count > 1) list.RemoveAll(e => e.name == lastPicked);
            var e2 = list[rng.Next(list.Count)];
            lastPicked = e2.name;
            return e2;
        }

        public static IEnumerator Get(string name, Action<ExpressionClip> done)
        {
            if (clips.TryGetValue(name, out var c)) { done(c); yield break; }
            var info = Find(name);
            if (info == null) { done(null); yield break; }
            var clip = new ExpressionClip { info = info };
            using (var req = UnityWebRequest.Get(BaseUrl + "/" + name + ".json"))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { done(null); yield break; }
                var f = JsonUtility.FromJson<ExpressionFile>(req.downloadHandler.text);
                clip.fps = Mathf.Max(1, f.fps); clip.frames = f.frames;
            }
            if (info.sound)
                using (var req = UnityWebRequestMultimedia.GetAudioClip(BaseUrl + "/" + name + ".ogg", AudioType.OGGVORBIS))
                {
                    yield return req.SendWebRequest();
                    if (req.result == UnityWebRequest.Result.Success) clip.audio = DownloadHandlerAudioClip.GetContent(req);
                }
            clips[name] = clip;
            done(clip);
        }
    }

    /// <summary>
    /// Plays expressions on the Reachys: the virtual ones move through the recording (blended in and out over the
    /// pose they had) with the sound coming from the robot; a real Reachy that's connected plays the same move from
    /// its own daemon at the same moment, with the sound on its own speaker (so the game stays quiet for it).
    /// Runs after Follow me and the dance player, before ReachyLink sends.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class ExpressionPlayer : MonoBehaviour
    {
        public enum Target { A, B, Both }

        class Playing
        {
            public ReachyRig rig; public ExpressionClip clip; public float start;
            public SdkCommand under, lastOut; public bool haveOut;
            public AudioSource audio;
        }

        public float blendIn = 0.25f, blendOut = 0.35f;
        [Range(0f, 1f)] public float volume = 0.9f;

        /// <summary>The expression that started last (for captions).</summary>
        public static ExpressionInfo Last { get; private set; }
        public static float LastTime { get; private set; } = -10f;
        public static event Action<ExpressionInfo> Started;

        PerformanceDirector director;
        readonly List<Playing> playing = new List<Playing>();

        void Awake() { director = GetComponent<PerformanceDirector>(); }
        IEnumerator Start() { yield return ExpressionLibrary.Load(); }

        public static bool IsBusy(ReachyRig rig, ExpressionPlayer p) => p != null && p.playing.Exists(x => x.rig == rig);
        public bool AnyPlaying => playing.Count > 0;

        /// <summary>Play one expression by name. realToo: also on the real Reachys that are connected.</summary>
        public void Play(string name, Target who = Target.Both, bool realToo = true)
        {
            if (string.IsNullOrEmpty(name)) return;
            StartCoroutine(ExpressionLibrary.Get(name, clip =>
            {
                if (clip == null) { Debug.LogWarning("Reachoreo: no expression " + name); return; }
                var robots = director != null ? director.robots : null;
                var link = director != null ? director.link : null;
                for (int side = 0; side < 2; side++)
                {
                    if (who == Target.A && side == 1 || who == Target.B && side == 0) continue;
                    var rig = robots == null ? null : side == 0 ? robots.reachyA : robots.reachyB;
                    var real = link == null ? null : side == 0 ? link.a : link.b;
                    bool realConnected = realToo && real != null && ReachyLink.Enabled && real.connected;
                    if (realConnected) link.PlayExpression(real, name, ExpressionLibrary.Dataset);
                    if (rig != null && rig.isActiveAndEnabled) Begin(rig, clip, soundHere: !realConnected);
                }
                Last = clip.info; LastTime = Time.unscaledTime;
                Started?.Invoke(clip.info);
                Debug.Log($"Reachoreo: expression {name} ({clip.info.mood}) on {who}{(realToo ? "" : ", game only")}");
            }));
        }

        /// <summary>A random expression of that mood (short ones when maxSeconds is set).</summary>
        public void PlayMood(string mood, Target who = Target.Both, bool realToo = true, float maxSeconds = 999f)
        {
            var e = ExpressionLibrary.Pick(mood, maxSeconds);
            if (e != null) Play(e.name, who, realToo);
        }

        public void StopAll()
        {
            foreach (var p in playing) if (p.audio != null) p.audio.Stop();
            playing.Clear();
            var link = director != null ? director.link : null;
            if (link != null) foreach (var r in link.Robots) link.StopExpression(r);
        }

        void Begin(ReachyRig rig, ExpressionClip clip, bool soundHere)
        {
            var old = playing.Find(x => x.rig == rig);
            var p = old ?? new Playing { rig = rig };
            if (old == null) { p.under = rig.LastCommand; playing.Add(p); }
            p.clip = clip; p.start = Time.time;
            if (p.audio == null)
            {
                // (Unity objects can't use ??: a missing component isn't a real null in the editor.)
                p.audio = rig.gameObject.GetComponent<AudioSource>();
                if (p.audio == null) p.audio = rig.gameObject.AddComponent<AudioSource>();
                p.audio.playOnAwake = false; p.audio.spatialBlend = 0.85f; p.audio.minDistance = 0.6f; p.audio.maxDistance = 12f;
            }
            p.audio.Stop();
            if (soundHere && clip.audio != null) { p.audio.clip = clip.audio; p.audio.volume = volume * GameSession.RobotVolume; p.audio.Play(); }
        }

        static bool Same(SdkCommand a, SdkCommand b) =>
            a.headRollDeg == b.headRollDeg && a.headPitchDeg == b.headPitchDeg && a.headYawDeg == b.headYawDeg && a.headZmm == b.headZmm &&
            a.bodyYawRad == b.bodyYawRad && a.antennaRightRad == b.antennaRightRad && a.antennaLeftRad == b.antennaLeftRad;

        static SdkCommand Lerp(SdkCommand a, SdkCommand b, float k) => new SdkCommand
        {
            headRollDeg = Mathf.Lerp(a.headRollDeg, b.headRollDeg, k), headPitchDeg = Mathf.Lerp(a.headPitchDeg, b.headPitchDeg, k),
            headYawDeg = Mathf.Lerp(a.headYawDeg, b.headYawDeg, k), headZmm = Mathf.Lerp(a.headZmm, b.headZmm, k),
            bodyYawRad = Mathf.Lerp(a.bodyYawRad, b.bodyYawRad, k),
            antennaRightRad = Mathf.Lerp(a.antennaRightRad, b.antennaRightRad, k), antennaLeftRad = Mathf.Lerp(a.antennaLeftRad, b.antennaLeftRad, k),
        };

        void LateUpdate()
        {
            for (int i = playing.Count - 1; i >= 0; i--)
            {
                var p = playing[i];
                if (p.rig == null || !p.rig.isActiveAndEnabled) { playing.RemoveAt(i); continue; }
                // What the robot would be doing without the expression: whatever drove it this frame (Follow me,
                // the dance, idling); if nothing did, the last pose it had before.
                if (!p.haveOut || !Same(p.rig.LastCommand, p.lastOut)) p.under = p.rig.LastCommand;
                float t = Time.time - p.start, d = p.clip.Duration;
                if (t > d + blendOut) { p.rig.SetPose(p.under); playing.RemoveAt(i); continue; }
                float w = Mathf.SmoothStep(0f, 1f, Mathf.Min(t / blendIn, 1f)) * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((d + blendOut - t) / blendOut));
                var o = Lerp(p.under, p.clip.Sample(t), w);
                p.rig.SetPose(o);
                p.lastOut = p.rig.LastCommand; p.haveOut = true;
            }
        }
    }
}
