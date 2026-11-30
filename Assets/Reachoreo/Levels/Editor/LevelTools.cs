using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Reachoreo.Levels.EditorTools
{
    /// <summary>
    /// Reachoreo > Levels: makes the levels described by LevelSpec assets (one per level folder).
    ///   Import Mixamo files from Downloads: copies Mixamo FBX files into Levels/Mixamo (kept out of git: Mixamo's
    ///     terms don't allow sharing them); they import as Humanoid, in place, each with a mirrored copy.
    ///   Make all levels: for each level, from its song and song map (Tools/analyze_song.py):
    ///     1. the coach's moves: Reachoreo's own moves for the level's style (MoveMaker), made at the song's tempo on
    ///        a base groove, and/or Mixamo clips time-stretched and phase-aligned to the beat;
    ///     2. the choreography: a move per few bars, chosen by each phrase's energy (calm intro, building verses,
    ///        the most energetic moves for the choruses, the same chorus moves each time so you learn them, a turn
    ///        to close a chorus); and the Reachys' expressions on the song's moments, in the level's style;
    ///     3. the bake: the coach sampled at 20 fps into the game's dance file (scoring target and the capsule coach's
    ///        moves) and the Reachys' dance from the coach's head, chest, hips and arms (Reachy B mirrors A);
    ///     4. install: free songs ship with the game (StreamingAssets/Dances); personal ones go to the headset;
    ///     5. the level registry, read by the "Level coaches" object every place's PlaceRig has.
    /// </summary>
    public static class LevelTools
    {
        const string LevelsDir = "Assets/Reachoreo/Levels";
        const string MixamoDir = LevelsDir + "/Mixamo";
        const string RegistryPath = LevelsDir + "/LevelRegistry.asset";
        const string PlaceRigPath = "Assets/Reachoreo/Places/PlaceRig.prefab";
        const string Adb = "/Applications/Unity/Hub/Editor/6000.3.28f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb";
        const float Fps = 20f;
        static string ProjectDir => Path.GetDirectoryName(Application.dataPath);
        static string Local(LevelSpec s) => Path.Combine(ProjectDir, "Levels.local", s.localFolder);

        // ============================================================ Mixamo import

        [MenuItem("Reachoreo/Levels/Import Mixamo files from Downloads")]
        public static void ImportFromDownloads()
        {
            string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            var files = Directory.GetFiles(dl, "*.fbx").Concat(Directory.Exists(Path.Combine(dl, "Mixamo")) ? Directory.GetFiles(Path.Combine(dl, "Mixamo"), "*.fbx") : new string[0])
                                 .Where(IsMixamo).ToArray();   // only Mixamo's files: their skeleton is named "mixamorig"
            Directory.CreateDirectory(Path.Combine(ProjectDir, MixamoDir));
            int n = 0;
            foreach (var f in files)
            {
                string dst = Path.Combine(ProjectDir, MixamoDir, Path.GetFileName(f));
                if (File.Exists(dst) && new FileInfo(dst).Length == new FileInfo(f).Length) continue;
                File.Copy(f, dst, true); n++;
            }
            AssetDatabase.Refresh();
            Debug.Log($"Reachoreo levels: {n} Mixamo file(s) imported ({files.Length} found in Downloads). Character: {(FindCharacter() != null ? FindCharacter().name : "none yet")}; clips: {string.Join(", ", FindClips(false).Select(c => c.name))}");
        }

        static bool IsMixamo(string path)
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                var key = Encoding.ASCII.GetBytes("mixamorig");
                for (int i = 0, n = Math.Min(bytes.Length, 4 << 20) - key.Length; i < n; i++)
                {
                    int k = 0; while (k < key.Length && bytes[i + k] == key[k]) k++;
                    if (k == key.Length) return true;
                }
            }
            catch (IOException) { }
            return false;
        }

        public static GameObject FindCharacter()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:GameObject", new[] { MixamoDir }))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (go != null && go.GetComponentInChildren<SkinnedMeshRenderer>() != null) return go;
            }
            return null;
        }

        public static List<AnimationClip> FindClips(bool mirrored)
        {
            var list = new List<AnimationClip>();
            foreach (var guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { MixamoDir }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                foreach (var a in AssetDatabase.LoadAllAssetsAtPath(p))
                    if (a is AnimationClip c && !c.name.StartsWith("__preview") && c.name.EndsWith(" (mirror)") == mirrored && !list.Contains(c)) list.Add(c);
            }
            list.Sort((x, y) => string.CompareOrdinal(x.name, y.name));
            return list;
        }

        public static AnimationClip MirrorOf(AnimationClip c) => c == null ? null :
            AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(c)).OfType<AnimationClip>().FirstOrDefault(x => x.name == c.name + " (mirror)");

        // ============================================================ Make levels

        [Serializable] public class SongMap { public float bpm, firstDownbeat, duration; public float[] beats, bars; public Section[] sections; }
        [Serializable] public class Section { public string label; public float start, end; public int startBar, bars; public float energy; }

        class Candidate { public string name; public AnimationClip clip, mirror; public float energy, speed = 1f, offset, arms = 0.5f; public bool accent, pose; }

        [MenuItem("Reachoreo/Levels/Make all levels")]
        public static void MakeAll()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:LevelSpec", new[] { LevelsDir }))
                Make(AssetDatabase.LoadAssetAtPath<LevelSpec>(AssetDatabase.GUIDToAssetPath(guid)));
            EnsurePlaceRig();
        }

        public static void Make(LevelSpec spec)
        {
            var character = spec.character != null ? spec.character : FindCharacter();
            if (character == null) { Debug.LogError("Reachoreo levels: import a Mixamo character first"); return; }
            string local = Local(spec);
            Directory.CreateDirectory(local);
            string song = Path.Combine(local, "song.ogg");
            if (!File.Exists(song))
            {
                if (string.IsNullOrEmpty(spec.songSource) || !File.Exists(spec.songSource)) { Debug.LogError($"Reachoreo levels: {spec.title}: no song (put song.ogg in {local} or set its source)"); return; }
                Run("/opt/homebrew/bin/ffmpeg", $"-v error -y -i \"{spec.songSource}\" -vn -c:a vorbis -strict -2 -ac 2 -ar 44100 -b:a 160k \"{song}\"");
            }
            string mapPath = Path.Combine(local, "song_map.json");
            if (!File.Exists(mapPath)) { Debug.LogError($"Reachoreo levels: {spec.title}: make its song map first (Tools/analyze_song.py)"); return; }
            var map = JsonUtility.FromJson<SongMap>(File.ReadAllText(mapPath));
            float beat = 60f / map.bpm;
            float[] counts = ReadBaseCounts(local) ?? Enumerable.Range(0, Mathf.FloorToInt((map.duration - map.firstDownbeat) / (2f * beat)) + 1).Select(i => i * 2f * beat).ToArray();
            string dir = Path.GetDirectoryName(AssetDatabase.GetAssetPath(spec)).Replace('\\', '/');

            // 1. Moves
            var cands = new List<Candidate>();
            var moves = spec.moveSet == LevelSpec.MoveSet.Merengue ? MoveMaker.Merengue() : spec.moveSet == LevelSpec.MoveSet.HipHop ? MoveMaker.HipHop() : null;
            if (moves != null)
            {
                // The groove's own step cycle (its strongest repeat), so only one cycle is stretched to the beat.
                float cycle = 0f;
                if (spec.baseGroove != null)
                {
                    Measure(character, spec.baseGroove, out _, out float grooveBpm, out _, out _);
                    cycle = grooveBpm > 1f ? 60f / grooveBpm : 0f;
                    // A cycle shorter than half the move's base is the half-step: use two of them.
                    float wantBase = spec.baseGrooveBeats * 60f / map.bpm;
                    while (cycle > 0f && cycle < wantBase * 0.6f) cycle *= 2f;
                }
                foreach (var (mv, clip, mirror) in MoveMaker.Make(character, spec.baseGroove, spec.baseGrooveBeats, moves, map.bpm, dir + "/Moves.generated", spec.baseGrooveWeight, cycle))
                {
                    // How arm-led the made move really is, measured like the Mixamo clips (so verses and choruses choose fairly).
                    Measure(character, clip, out _, out _, out _, out float genArms);
                    cands.Add(new Candidate { name = mv.name, clip = clip, mirror = mirror, energy = mv.energy, accent = mv.accentStart, arms = genArms });
                }
            }
            foreach (var c in spec.mixamoClips.Where(c => c != null))
            {
                Measure(character, c, out float energy, out float clipBpm, out float low, out float arms);
                float speed = SpeedFor(clipBpm, map.bpm);
                // A clip that hardly moves is a held shape (Mixamo's dance poses: an arabesque, up on the toes): it isn't
                // danced for whole phrases but struck at the end of one, on its last bar.
                bool pose = energy < 0.05f;
                cands.Add(new Candidate { name = c.name, clip = c, mirror = MirrorOf(c), energy = Mathf.Clamp01(energy / 2.2f), speed = pose ? 1f : speed, offset = pose ? 0f : low, arms = arms, pose = pose });
                Debug.Log($"Reachoreo levels: clip '{c.name}': energy {energy:0.00} m/s, arms {arms:0.00}, steps at about {clipBpm:0} BPM, x{speed:0.00}, accent at {low:0.00} s");
            }
            if (cands.Count == 0) { Debug.LogError($"Reachoreo levels: {spec.title}: no moves"); return; }

            // 2. Choreography and cues
            var choreo = Asset<MixamoChoreo>($"{dir}/{spec.name}_Choreo.asset");
            var mirrored = Asset<MixamoChoreo>($"{dir}/{spec.name}_Choreo_Mirrored.asset");
            foreach (var ch in new[] { choreo, mirrored })
            {
                ch.danceId = spec.danceId; ch.title = spec.title; ch.character = character; ch.bpm = map.bpm; ch.firstDownbeat = map.firstDownbeat;
                ch.tint = spec.tintCoach; ch.bodyColor = spec.coachColor; ch.jointColor = spec.coachJointColor;
                ch.crossfade = 0.45f;
                ch.segments.Clear(); ch.cues.Clear();
            }
            Lay(spec, map, cands, choreo, mirrored);
            Cues(spec, map, choreo);
            mirrored.cues = new List<MixamoChoreo.Cue>(choreo.cues);
            EditorUtility.SetDirty(choreo); EditorUtility.SetDirty(mirrored); AssetDatabase.SaveAssets();

            // 3. Bake and 4. install
            var dance = Bake(spec, map, counts, choreo);
            Install(spec, dance, song);

            // 5. Registry
            var reg = Asset<LevelRegistry>(RegistryPath);
            var entry = reg.Find(spec.danceId);
            if (entry == null) reg.levels.Add(entry = new LevelRegistry.Entry());
            entry.choreo = choreo; entry.mirrored = mirrored;
            EditorUtility.SetDirty(reg); AssetDatabase.SaveAssets();
            Debug.Log($"Reachoreo levels: {spec.title} made: {choreo.segments.Count} stretches ({string.Join(", ", choreo.segments.Select(s => s.clip.name).Distinct())}), {choreo.cues.Count} Reachy cues");
        }

        static T Asset<T>(string path) where T : ScriptableObject
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a == null) { a = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(a, path); }
            return a;
        }

        static float[] ReadBaseCounts(string local)
        {
            string p = Path.Combine(local, "base_dance.json");
            return File.Exists(p) ? JsonUtility.FromJson<DanceFile>(File.ReadAllText(p)).counts : null;
        }

        static float Want(string label) => label switch
        {
            "intro" => 0.4f, "outro" => 0.45f, "break" => 0.45f, "verse" => 0.55f, "bridge" => 0.6f, "chorus" => 0.85f, "finale" => 0.85f, _ => 0.55f,
        };

        /// <summary>How arm-led a phrase's moves should be (0 = all legs, 1 = all arms): verses and bridges are told
        /// with the arms (pointing, waving, gestures you can copy while singing along); choruses dance with the whole body.</summary>
        static float WantArms(string label) => label switch
        {
            "intro" => 0.55f, "verse" => 0.68f, "bridge" => 0.72f, "break" => 0.62f, "chorus" => 0.42f, "finale" => 0.42f, "outro" => 0.5f, _ => 0.55f,
        };

        /// <summary>A move every few bars, by each phrase's energy; choruses dance the same moves every time and close on a turn.</summary>
        static void Lay(LevelSpec spec, SongMap map, List<Candidate> cands, MixamoChoreo choreo, MixamoChoreo mirrored)
        {
            float beat = 60f / map.bpm, bar = 4f * beat, db = map.firstDownbeat;
            var loops = cands.Where(c => !c.accent && !c.pose).ToList(); if (loops.Count == 0) loops = cands;
            var accents = cands.Where(c => c.accent).ToList();
            var poses = cands.Where(c => c.pose).ToList(); int poseN = 0;
            var chorusMoves = new List<Candidate>();
            var used = new Dictionary<Candidate, int>();
            Candidate lastPick = null;
            void AddSeg(Candidate c, string label, float a, float b)
            {
                choreo.segments.Add(new MixamoChoreo.Segment { section = label, clip = c.clip, start = a, end = b, clipOffset = c.offset, speed = c.speed });
                mirrored.segments.Add(new MixamoChoreo.Segment { section = label, clip = c.mirror != null ? c.mirror : c.clip, start = a, end = b, clipOffset = c.offset, speed = c.speed, mirrored = c.mirror != null });
            }
            Candidate PickFor(string label, int k, ICollection<Candidate> avoid = null)
            {
                float want = Want(label);
                float wantArms = WantArms(label);
                var ranked = loops.OrderBy(c => Mathf.Abs(c.energy - want) + 0.9f * Mathf.Abs(c.arms - wantArms) + 0.08f * (used.TryGetValue(c, out int u) ? u : 0)).ToList();
                // Not the move just before (or, in a chorus, one of its other halves) when there's another choice.
                var pick = ranked.FirstOrDefault(c => (avoid == null || !avoid.Contains(c)) && c != lastPick) ?? ranked[0];
                lastPick = pick;
                used[pick] = (used.TryGetValue(pick, out int n) ? n : 0) + 1;
                return pick;
            }
            foreach (var s in map.sections)
            {
                float a = Mathf.Max(0f, s.start - db), b = s.end - db;
                bool hook = s.label == "chorus" || s.label == "finale";
                // With many moves to choose from, verses and bridges change move every half phrase (4 bars), so the
                // lines of the song get their own gestures; choruses keep their long, repeated moves.
                int bars = !hook && loops.Count >= 5 ? Mathf.Max(4, spec.barsPerMove / 2) : spec.barsPerMove;
                int chunks = Mathf.Max(1, Mathf.RoundToInt((b - a) / (bars * bar)));
                for (int k = 0; k < chunks; k++)
                {
                    float ps = a + (b - a) * k / chunks, pe = a + (b - a) * (k + 1) / chunks;
                    Candidate c;
                    if (hook)
                    {
                        if (chorusMoves.Count <= k) chorusMoves.Add(PickFor(s.label, k, chorusMoves));
                        c = chorusMoves[k]; lastPick = c;
                    }
                    else c = PickFor(s.label, k);
                    // A chorus closes on a turn: its last bar.
                    bool last = k == chunks - 1;
                    if (hook && last && accents.Count > 0 && pe - ps > 1.5f * bar)
                    {
                        AddSeg(c, s.label, ps, pe - bar);
                        AddSeg(accents[0], s.label, pe - bar, pe);
                    }
                    // Levels with poses: every phrase (but the intro and outro) ends by striking one, a different one each time.
                    else if (last && poses.Count > 0 && s.label != "intro" && s.label != "outro" && pe - ps > 1.5f * bar)
                    {
                        AddSeg(c, s.label, ps, pe - bar);
                        AddSeg(poses[poseN++ % poses.Count], s.label, pe - bar, pe);
                    }
                    else AddSeg(c, s.label, ps, pe);
                }
            }
            if (choreo.segments.Count > 0) { choreo.segments[choreo.segments.Count - 1].end = 9999f; mirrored.segments[mirrored.segments.Count - 1].end = 9999f; }
        }

        /// <summary>The Reachys' expressions at the start of phrases, in the level's style; the first chorus and the
        /// last phrase get the biggest ones.</summary>
        static void Cues(LevelSpec spec, SongMap map, MixamoChoreo ch)
        {
            float db = map.firstDownbeat, bar = 4f * 60f / map.bpm;
            string[] Table(string label) => spec.cueStyle switch
            {
                LevelSpec.CueStyle.Latin => label switch
                {
                    "intro" => new[] { "welcoming1", "attentive1" },
                    "verse" => new[] { "cheerful1", "curious1", "yes1", "grateful1" },
                    "chorus" => new[] { "enthusiastic1", "laughing1", "enthusiastic2", "electric1" },
                    "break" => new[] { "attentive2", "serenity1" },
                    "outro" => new[] { "success1", "proud1" },
                    _ => new[] { "cheerful1" },
                },
                LevelSpec.CueStyle.HipHop => label switch
                {
                    "intro" => new[] { "attentive1", "yes1" },
                    "verse" => new[] { "yes1", "inquiring1", "proud1", "attentive2" },
                    "chorus" => new[] { "electric1", "proud2", "enthusiastic2", "laughing2" },
                    "break" => new[] { "thoughtful1", "serenity1" },
                    "outro" => new[] { "proud3", "success2" },
                    _ => new[] { "yes1" },
                },
                _ => label switch
                {
                    "intro" => new[] { "curious1", "attentive1" },
                    "verse" => new[] { "inquiring1", "inquiring2", "curious1" },
                    "chorus" => new[] { "enthusiastic1", "electric1", "laughing1", "cheerful1" },
                    "bridge" => new[] { "surprised1", "oops1" },
                    "finale" => new[] { "enthusiastic2", "laughing2", "proud2" },
                    "outro" => new[] { "success1" },
                    _ => new[] { "cheerful1" },
                },
            };
            var count = new Dictionary<string, int>();
            int phrase = 0;
            foreach (var s in map.sections)
            {
                float a = Mathf.Max(0f, s.start - db);
                var options = Table(s.label);
                int n = count.TryGetValue(s.label, out int c) ? c : 0; count[s.label] = n + 1;
                string e1 = options[(2 * n) % options.Length], e2 = options[(2 * n + 1) % options.Length];
                bool big = s.label == "chorus" || s.label == "finale" || s.label == "outro";
                var who = big ? ExpressionPlayer.Target.Both : (phrase % 2 == 0 ? ExpressionPlayer.Target.A : ExpressionPlayer.Target.B);
                ch.cues.Add(new MixamoChoreo.Cue { time = a, robots = who, expression = e1, why = $"{s.label} {n + 1}" });
                // Long phrases: the other robot answers halfway through.
                if (s.end - s.start >= 6 * bar && s.label != "outro")
                    ch.cues.Add(new MixamoChoreo.Cue { time = a + Mathf.Round((s.end - s.start) / 2f / bar) * bar, robots = who == ExpressionPlayer.Target.A ? ExpressionPlayer.Target.B : ExpressionPlayer.Target.A, expression = e2, why = $"{s.label} {n + 1}, answer" });
                phrase++;
            }
        }

        // ============================================================ Measure Mixamo clips

        /// <summary>Clip seconds per song second, so the clip's steps fall on the song's beats (or every other beat).</summary>
        static float SpeedFor(float clipBpm, float songBpm)
        {
            if (clipBpm <= 1f) return 1f;
            float best = 1f, err = 99f;
            // Steps on every beat, every other beat (how dancers move to a fast song) or every fourth; never faster
            // than 1.45x (it looks rushed) or slower than 0.7x.
            foreach (float m in new[] { 0.25f, 0.5f, 1f, 2f })
            {
                float s = songBpm * m / clipBpm, e = Mathf.Abs(Mathf.Log(s));
                if (s >= 0.7f && s <= 1.45f && e < err) { err = e; best = s; }
            }
            return best;
        }

        /// <summary>How much a clip moves (mean speed of wrists and ankles), its step tempo (the strongest repeat in
        /// that movement), and its accent: when its hips are lowest (the weight landing), so it can start on a beat.</summary>
        static void Measure(GameObject character, AnimationClip clip, out float energy, out float bpm, out float lowTime, out float arms)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(character); go.hideFlags = HideFlags.HideAndDontSave;
            energy = 0f; bpm = 0f; lowTime = 0f; arms = 0.5f;
            AnimationMode.StartAnimationMode();   // the editor applies animation only in its preview mode
            try
            {
                var anim = go.GetComponentInChildren<Animator>();
                var tmp = ScriptableObject.CreateInstance<MixamoChoreo>();
                tmp.segments.Add(new MixamoChoreo.Segment { clip = clip, start = 0, end = 9999, speed = 1 });
                tmp.crossfade = 0f;
                var tl = new MixamoTimeline(anim, tmp);
                var ends = new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot }.Select(anim.GetBoneTransform).ToArray();
                var hipsT = anim.GetBoneTransform(HumanBodyBones.Hips);
                float dt = 1f / 60f; int n = Mathf.Max(8, Mathf.FloorToInt(clip.length / dt));
                var prev = new Vector3[4]; var rel = new Vector3[4]; var speed = new float[n]; var hips = new float[n];
                double handRel = 0, footRel = 0;
                for (int i = 0; i < n; i++)
                {
                    tl.Evaluate(i * dt);
                    float s = 0f;
                    for (int k = 0; k < 4; k++)
                    {
                        var p = ends[k] != null ? ends[k].position : Vector3.zero;
                        var q = p - hipsT.position;   // against the hips: travelling with the whole body is not arm work
                        if (i > 0) { s += (p - prev[k]).magnitude / dt; float d = (q - rel[k]).magnitude; if (k < 2) handRel += d; else footRel += d; }
                        prev[k] = p; rel[k] = q;
                    }
                    speed[i] = s / 4f; hips[i] = hipsT.position.y;
                }
                arms = (float)(handRel / (handRel + footRel + 1e-6));
                tl.Destroy();
                UnityEngine.Object.DestroyImmediate(tmp);
                energy = speed.Skip(1).Average();
                float mean = speed.Average(); var x = speed.Select(v => v - mean).ToArray();
                int lo = Mathf.RoundToInt(0.3f / dt), hi = Mathf.Min(n / 2, Mathf.RoundToInt(1.5f / dt));
                float bestR = -1f; int bestLag = 0;
                for (int lag = lo; lag <= hi; lag++)
                {
                    double r = 0, aa = 0, bb = 0;
                    for (int i = 0; i + lag < n; i++) { r += x[i] * x[i + lag]; aa += x[i] * x[i]; bb += x[i + lag] * x[i + lag]; }
                    float rr = (float)(r / Math.Sqrt(aa * bb + 1e-9));
                    if (rr > bestR) { bestR = rr; bestLag = lag; }
                }
                bpm = bestLag > 0 ? 60f / (bestLag * dt) : 0f;
                // The accent: the lowest hips within the first cycle (skipping the clip's very start).
                int a0 = Mathf.Min(n - 1, Mathf.RoundToInt(0.2f / dt)), a1 = Mathf.Min(n, a0 + Mathf.Max(bestLag, 10));
                int low = a0; for (int i = a0; i < a1; i++) if (hips[i] < hips[low]) low = i;
                lowTime = low * dt;
            }
            finally { AnimationMode.StopAnimationMode(); UnityEngine.Object.DestroyImmediate(go); }
        }

        // ============================================================ Bake

        static readonly string[] Joints = { "pelvis", "spine1", "spine2", "neck1", "neck2", "head", "L_hip", "L_knee", "L_foot", "L_toe",
            "L_shoulder", "L_elbow", "L_wrist", "L_hand", "R_hip", "R_knee", "R_foot", "R_toe", "R_shoulder", "R_elbow", "R_wrist", "R_hand" };

        static string Bake(LevelSpec spec, SongMap map, float[] counts, MixamoChoreo choreo)
        {
            float duration = map.duration - choreo.firstDownbeat;
            int frames = Mathf.FloorToInt(duration * Fps) + 1;
            var dancer = new float[frames * Joints.Length * 3];
            var robotA = new float[frames * 8]; var robotB = new float[frames * 8];

            var go = (GameObject)PrefabUtility.InstantiatePrefab(choreo.character); go.hideFlags = HideFlags.HideAndDontSave;
            AnimationMode.StartAnimationMode();   // the editor applies animation only in its preview mode
            try
            {
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);   // faces +Z, toward the audience
                var anim = go.GetComponentInChildren<Animator>();
                Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);
                var head = B(HumanBodyBones.Head);
                // Which local axes of the head point forward and up, in the avatar's neutral pose (every muscle at 0:
                // looking ahead, facing +Z), not the file's first frame.
                var handler = new HumanPoseHandler(anim.avatar, anim.transform);
                var neutral = new HumanPose(); handler.GetHumanPose(ref neutral);
                for (int m = 0; m < neutral.muscles.Length; m++) neutral.muscles[m] = 0f;
                neutral.bodyRotation = Quaternion.identity;
                handler.SetHumanPose(ref neutral);
                Vector3 headFwdLocal = Quaternion.Inverse(head.rotation) * Vector3.forward, headUpLocal = Quaternion.Inverse(head.rotation) * Vector3.up;
                handler.Dispose();
                var tl = new MixamoTimeline(anim, choreo);
                var hipsY = new List<float>();
                var raw = new List<float[]>();   // per frame: headYawRel, pitch, roll, bodyYaw (deg), hipsY, armL, armR (deg)
                for (int f = 0; f < frames; f++)
                {
                    tl.Evaluate(f / Fps);
                    Vector3 hips = B(HumanBodyBones.Hips).position;
                    Vector3 hip0 = new Vector3(hips.x, 0f, hips.z);
                    Vector3 hUp = head.rotation * headUpLocal, hFwd = head.rotation * headFwdLocal;
                    Vector3 P(HumanBodyBones b, Vector3 fallback) { var tr = B(b); return tr != null ? tr.position : fallback; }
                    Vector3 lHand = P(HumanBodyBones.LeftHand, Vector3.zero), rHand = P(HumanBodyBones.RightHand, Vector3.zero);
                    Vector3 lEl = P(HumanBodyBones.LeftLowerArm, lHand), rEl = P(HumanBodyBones.RightLowerArm, rHand);
                    Vector3 lFoot = P(HumanBodyBones.LeftFoot, Vector3.zero), rFoot = P(HumanBodyBones.RightFoot, Vector3.zero);
                    Vector3 fwd = go.transform.forward;
                    Vector3 neck = P(HumanBodyBones.Neck, head.position);
                    Vector3 chest = P(HumanBodyBones.Chest, P(HumanBodyBones.Spine, hips));
                    // The file's L_ joints are on the audience's left: the dancer's RIGHT side.
                    var pos = new[]
                    {
                        hips, P(HumanBodyBones.Spine, hips), chest, neck, Vector3.Lerp(neck, head.position, 0.5f), head.position + hUp * 0.09f,
                        P(HumanBodyBones.RightUpperLeg, hips), P(HumanBodyBones.RightLowerLeg, hips), rFoot, P(HumanBodyBones.RightToes, rFoot + fwd * 0.12f),
                        P(HumanBodyBones.RightUpperArm, chest), rEl, rHand, P(HumanBodyBones.RightMiddleProximal, rHand + (rHand - rEl).normalized * 0.08f),
                        P(HumanBodyBones.LeftUpperLeg, hips), P(HumanBodyBones.LeftLowerLeg, hips), lFoot, P(HumanBodyBones.LeftToes, lFoot + fwd * 0.12f),
                        P(HumanBodyBones.LeftUpperArm, chest), lEl, lHand, P(HumanBodyBones.LeftMiddleProximal, lHand + (lHand - lEl).normalized * 0.08f),
                    };
                    for (int j = 0; j < Joints.Length; j++)
                    {
                        Vector3 p = pos[j] - hip0;
                        int k = (f * Joints.Length + j) * 3;
                        dancer[k] = -p.x; dancer[k + 1] = p.y; dancer[k + 2] = p.z;   // x = audience's right
                    }
                    // For the Reachys: chest facing (from the shoulders), head relative to it, hips' bounce, arms raised.
                    Vector3 sl = P(HumanBodyBones.LeftUpperArm, chest), sr = P(HumanBodyBones.RightUpperArm, chest);
                    Vector3 across = sr - sl; across.y = 0f;
                    Vector3 chestFwd = across.sqrMagnitude > 1e-6f ? Vector3.Cross(across.normalized, Vector3.up) : Vector3.forward;
                    float bodyYaw = Mathf.Atan2(chestFwd.x, chestFwd.z) * Mathf.Rad2Deg;                    // + = to the right
                    Vector3 hf = new Vector3(hFwd.x, 0f, hFwd.z);
                    float headYaw = hf.sqrMagnitude > 1e-6f ? Mathf.DeltaAngle(bodyYaw, Mathf.Atan2(hf.x, hf.z) * Mathf.Rad2Deg) : 0f;
                    float pitchDown = Mathf.Asin(Mathf.Clamp(-hFwd.y, -1f, 1f)) * Mathf.Rad2Deg;
                    Vector3 hRight = Vector3.Cross(hUp, hFwd);
                    float rollRightDown = Mathf.Asin(Mathf.Clamp(-hRight.y, -1f, 1f)) * Mathf.Rad2Deg;
                    float ArmUp(Vector3 shoulder, Vector3 elbow) => Vector3.Angle(Vector3.down, elbow - shoulder);   // 0 hanging, 90 out, 180 up
                    raw.Add(new[] { headYaw, pitchDown, rollRightDown, bodyYaw, hips.y, ArmUp(sl, lEl), ArmUp(sr, rEl) });
                    hipsY.Add(hips.y);
                }
                tl.Destroy();

                // Reachy moves: smoothed (about 8 Hz), scaled for the little robot, with a dip on every beat. The
                // Reachys face the mirror like the coach (back to you), so they copy its own turns. Angles here are
                // "to the right" (Unity's sign); WriteRobot flips them to the robot's "+ = to its left".
                float midY = hipsY.OrderBy(v => v).ElementAt(hipsY.Count / 2);
                var sm = new float[7]; bool first = true;
                float k8 = 1f - Mathf.Exp(-8f * 2f * Mathf.PI / Fps / 2f);
                for (int f = 0; f < frames; f++)
                {
                    var r = raw[f];
                    if (first) { Array.Copy(r, sm, 7); first = false; }
                    for (int c = 0; c < 7; c++)
                    {
                        // Turns (a vuelta) wrap around: follow the shortest way.
                        float target = c == 3 ? sm[c] + Mathf.DeltaAngle(sm[c], r[c]) : r[c];
                        sm[c] = Mathf.Lerp(sm[c], target, k8);
                    }
                    float beatPulse = BeatPulse(counts, f / Fps);
                    float bodyDeg = Mathf.Clamp(Mathf.DeltaAngle(0f, sm[3]) * 0.7f, -60f, 60f);
                    float headRel = Mathf.Clamp(sm[0] * 0.9f, -45f, 45f);
                    float pitch = Mathf.Clamp(sm[1] * 0.8f, -22f, 22f);
                    float roll = Mathf.Clamp(sm[2] * 0.8f, -22f, 22f);
                    float zMm = Mathf.Clamp((sm[4] - midY) * 80f, -8f, 8f) - 3f * beatPulse;
                    float outL = Mathf.Clamp01((sm[5] - 25f) / 120f) * 1.3f, outR = Mathf.Clamp01((sm[6] - 25f) / 120f) * 1.3f;
                    WriteRobot(robotA, f, bodyDeg, headRel, pitch, roll, zMm, outL, outR);
                    WriteRobot(robotB, f, -bodyDeg, -headRel, pitch, -roll, zMm, outR, outL);   // B mirrors A
                }
            }
            finally { AnimationMode.StopAnimationMode(); UnityEngine.Object.DestroyImmediate(go); }
            return WriteDance(spec, choreo, map, counts, frames, dancer, robotA, robotB);
        }

        /// <summary>1 on each beat, fading over a quarter of the beat.</summary>
        static float BeatPulse(float[] counts, float t)
        {
            if (counts == null || counts.Length < 2) return 0f;
            int lo = 0, hi = counts.Length - 1;
            if (t < counts[0] || t > counts[hi]) return 0f;
            while (hi - lo > 1) { int m = (lo + hi) >> 1; if (counts[m] <= t) lo = m; else hi = m; }
            float half = (counts[hi] - counts[lo]) * 0.5f;   // a count is 2 beats
            float since = (t - counts[lo]) % Mathf.Max(0.05f, half);
            return Mathf.Clamp01(1f - since / (half * 0.25f));
        }

        /// <summary>SDK-unit pose -> the dance file's robot units (the inverse of EncendidoRobotPlayer.ToSdk with its
        /// default calibration: yaw 40, body 30, pitch 25 deg per unit, 0.5 mm per unit of bob, antennas in radians
        /// as seen from the front: antL is the robot's right antenna).</summary>
        static void WriteRobot(float[] a, int f, float bodyDegRight, float headRelRight, float pitchDown, float rollRightDown, float zMm, float outLeft, float outRight)
        {
            int k = f * 8;
            a[k + 0] = -headRelRight / 40f;            // yaw (+ = to its left)
            a[k + 1] = -pitchDown / 25f;               // pitch
            a[k + 2] = rollRightDown * Mathf.Deg2Rad;  // roll
            a[k + 3] = -bodyDegRight / 30f;            // body
            a[k + 4] = 0f;                             // turn
            a[k + 5] = outRight;                       // antL = the robot's right antenna (seen from the front)
            a[k + 6] = outLeft;                        // antR = its left antenna
            a[k + 7] = -zMm / 0.5f;                    // bob
        }

        static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        static string Arr(float[] a) { var sb = new StringBuilder(a.Length * 7).Append('['); for (int i = 0; i < a.Length; i++) { if (i > 0) sb.Append(','); sb.Append(F(a[i])); } return sb.Append(']').ToString(); }
        static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        static string WriteDance(LevelSpec spec, MixamoChoreo ch, SongMap map, float[] counts, int frames, float[] dancer, float[] robotA, float[] robotB)
        {
            var phrases = new StringBuilder("[");
            for (int i = 0; i < ch.segments.Count; i++)
            {
                var s = ch.segments[i];
                float end = Mathf.Min(s.end, map.duration - ch.firstDownbeat);
                string label = char.ToUpperInvariant(s.section[0]) + s.section.Substring(1);
                if (i > 0) phrases.Append(',');
                phrases.Append($"{{\"n\":{i + 1},\"name\":\"{Esc(s.clip != null ? s.clip.name : "move")}\",\"act\":\"{label}\",\"start\":{F(s.start)},\"end\":{F(end)},\"pieces\":[]}}");
            }
            phrases.Append(']');
            string license = string.IsNullOrEmpty(spec.licenseName) ? "null" : $"{{\"name\":\"{Esc(spec.licenseName)}\",\"url\":\"{Esc(spec.licenseUrl)}\",\"credit\":\"{Esc(spec.licenseCredit)}\"}}";
            var sb = new StringBuilder();
            sb.Append("{\"schema\":\"reachoreo.dance/1\",");
            sb.Append($"\"id\":\"{Esc(spec.danceId)}\",\"title\":\"{Esc(spec.title)}\",\"artist\":\"{Esc(spec.artist)}\",\"style\":\"{Esc(spec.style)}\",\"tags\":[\"new level\",\"coach\"],");
            sb.Append($"\"difficulty\":{spec.difficulty},\"license\":{license},");
            sb.Append($"\"song\":{{\"file\":\"song.ogg\",\"bpm\":{F(map.bpm)},\"firstDownbeat\":{F(map.firstDownbeat)},\"duration\":{F(map.duration)}}},");
            sb.Append($"\"countBpm\":{F(map.bpm / 2f)},\"beatsPerCount\":2,\"duration\":{F((frames - 1) / Fps)},");
            sb.Append($"\"counts\":{Arr(counts)},\"phrases\":{phrases},");
            sb.Append($"\"frameRate\":{F(Fps)},\"frames\":{frames},\"robotKeys\":[\"yaw\",\"pitch\",\"roll\",\"body\",\"turn\",\"antL\",\"antR\",\"bob\"],");
            sb.Append($"\"robotA\":{Arr(robotA)},\"robotB\":{Arr(robotB)},");
            sb.Append("\"dancerFrame\":\"metres; x = audience's right, y = up from the floor, z = toward the audience; L_ joints are on the audience's left (the dancer's right side)\",");
            sb.Append("\"dancerJoints\":[" + string.Join(",", Joints.Select(j => "\"" + j + "\"")) + "],");
            sb.Append($"\"dancer\":{Arr(dancer)},\"dancerRootKeys\":[\"x_m\",\"depth\",\"face_rad\"],\"dancerRoot\":{Arr(new float[frames * 3])},");
            sb.Append($"\"source\":{{\"app\":\"Reachoreo level tools\",\"level\":\"{Esc(AssetDatabase.GetAssetPath(spec))}\",\"baked\":\"{DateTime.Now:yyyy-MM-dd HH:mm}\"}}}}");
            return sb.ToString();
        }

        // ============================================================ Install

        static void Install(LevelSpec spec, string danceJson, string song)
        {
            string outDir = Path.Combine(Local(spec), spec.danceId);
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "dance.json"), danceJson);
            File.Copy(song, Path.Combine(outDir, "song.ogg"), true);
            // The editor's own copy, so the level plays in Unity too.
            string editorDances = Path.Combine(Application.persistentDataPath, "Dances", spec.danceId);
            if (spec.shipWithGame)
            {
                string ship = Path.Combine(Application.streamingAssetsPath, "Dances", spec.danceId);
                Directory.CreateDirectory(ship);
                File.WriteAllText(Path.Combine(ship, "dance.json"), danceJson);
                File.Copy(song, Path.Combine(ship, "song.ogg"), true);
                string idx = Path.Combine(Application.streamingAssetsPath, "Dances", "index.json");
                var ids = File.Exists(idx) ? JsonUtility.FromJson<Index>(File.ReadAllText(idx)).dances.ToList() : new List<string>();
                if (!ids.Contains(spec.danceId)) ids.Add(spec.danceId);
                File.WriteAllText(idx, "{\"dances\":[" + string.Join(",", ids.Select(i => "\"" + i + "\"")) + "]}");
                if (Directory.Exists(editorDances)) Directory.Delete(editorDances, true);   // the shipped copy is enough
                AssetDatabase.Refresh();
                Debug.Log($"Reachoreo levels: {spec.title} ships with the game ({ship})");
            }
            else
            {
                Directory.CreateDirectory(editorDances);
                File.Copy(Path.Combine(outDir, "dance.json"), Path.Combine(editorDances, "dance.json"), true);
                File.Copy(song, Path.Combine(editorDances, "song.ogg"), true);
                Push(outDir, spec.danceId);
            }
        }

        [Serializable] class Index { public string[] dances; }

        static void Push(string dir, string id)
        {
            if (!File.Exists(Adb)) { Debug.LogWarning("Reachoreo levels: adb not found, copy the folder to the headset by hand"); return; }
            string target = "/sdcard/Android/data/com.reachoreo.vr/files/Dances/" + id;
            Run(Adb, $"shell mkdir -p \"{target}\"");
            foreach (var f in Directory.GetFiles(dir)) Run(Adb, $"push \"{f}\" \"{target}/\"");
            Debug.Log($"Reachoreo levels: sent to the headset ({target})");
        }

        static void Run(string exe, string args)
        {
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
            p.WaitForExit(180000);
            string err = p.StandardError.ReadToEnd();
            if (p.ExitCode != 0) Debug.LogWarning($"Reachoreo levels: {Path.GetFileName(exe)} {args}: {err}");
        }

        // ============================================================ Every place

        /// <summary>Gives the PlaceRig prefab (every place) a "Level coaches" object reading the level registry.</summary>
        [MenuItem("Reachoreo/Levels/Add the level coaches to every place")]
        public static void EnsurePlaceRig()
        {
            var reg = Asset<LevelRegistry>(RegistryPath);
            var root = PrefabUtility.LoadPrefabContents(PlaceRigPath);
            try
            {
                var t = root.transform.Find("Level coaches");
                var go = t != null ? t.gameObject : new GameObject("Level coaches");
                go.transform.SetParent(root.transform, false);
                var coach = go.GetComponent<MixamoCoach>(); if (coach == null) coach = go.AddComponent<MixamoCoach>();   // (no ?? on Unity objects)
                coach.registry = reg; coach.choreo = null; coach.mirroredChoreo = null;
                var cues = go.GetComponent<LevelCues>(); if (cues == null) cues = go.AddComponent<LevelCues>();
                cues.registry = reg; cues.choreo = null;
                PrefabUtility.SaveAsPrefabAsset(root, PlaceRigPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            Debug.Log("Reachoreo levels: every place has the level coaches");
        }
    }

    /// <summary>Mixamo files in Levels/Mixamo import as Humanoid, in place, each clip with a mirrored copy.</summary>
    class MixamoImport : AssetPostprocessor
    {
        bool Ours => assetPath.Replace('\\', '/').Contains("/Levels/") && assetPath.Replace('\\', '/').Contains("/Mixamo/") && assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);

        void OnPreprocessModel()
        {
            if (!Ours) return;
            var mi = (ModelImporter)assetImporter;
            mi.animationType = ModelImporterAnimationType.Human;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        }

        void OnPreprocessAnimation()
        {
            if (!Ours) return;
            var mi = (ModelImporter)assetImporter;
            var src = mi.defaultClipAnimations;
            if (src == null || src.Length == 0) return;
            string name = Path.GetFileNameWithoutExtension(assetPath);
            var clips = new List<ModelImporterClipAnimation>();
            foreach (var mirror in new[] { false, true })
            {
                var c = src[0];
                clips.Add(new ModelImporterClipAnimation
                {
                    name = mirror ? name + " (mirror)" : name, takeName = c.takeName, firstFrame = c.firstFrame, lastFrame = c.lastFrame,
                    loopTime = false, mirror = mirror,
                    lockRootRotation = true, keepOriginalOrientation = true,          // root turns baked into the pose
                    lockRootHeightY = true, keepOriginalPositionY = true,             // feet stay on the floor
                    lockRootPositionXZ = true, keepOriginalPositionXZ = true,         // dances in place
                });
            }
            mi.clipAnimations = clips.ToArray();
        }
    }
}
