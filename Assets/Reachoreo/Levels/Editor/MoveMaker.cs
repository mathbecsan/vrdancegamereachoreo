using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Reachoreo.Levels.EditorTools
{
    /// <summary>
    /// Makes Reachoreo's own dance moves as Humanoid animation clips, in the avatar's muscle space, timed to a song's beat.
    /// A move is a base groove (a Mixamo clip, time-warped so its cycle lasts a whole number of beats; for merengue
    /// that's Rumba's hip sway and weight shift, the "abstract" the moves are built on) plus layers of our own: a dip
    /// on every beat, arm positions and arm patterns, shoulder shimmies, hip circles, turns and side steps.
    /// Each layer is a function of the beat phase, so every accent lands exactly on the song's beats.
    /// Clips go to the level's Moves.generated folder (rebuilt by the level tools; kept out of git because the base
    /// groove comes from a Mixamo clip).
    /// </summary>
    public static class MoveMaker
    {
        public delegate void Layer(float beat, float[] m, ref Vector3 bodyPos, ref Quaternion bodyRot);

        public class Move
        {
            public string name;
            public int beats = 4;
            public float energy = 0.5f;         // for the choreography builder: which sections suit it
            public bool accentStart;            // a one-off (a turn): placed at the end of a phrase, not looped
            public List<Layer> layers = new List<Layer>();
        }

        static int M(string muscle) => Array.IndexOf(HumanTrait.MuscleName, muscle);
        static void Add(float[] m, string muscle, float v) { int i = M(muscle); if (i >= 0) m[i] += v; }
        static void Set(float[] m, string muscle, float v) { int i = M(muscle); if (i >= 0) m[i] = v; }
        // Beat curves: smooth (no jumps), peaking exactly on the beats.
        /// <summary>1 on every beat, 0 halfway between (cos^2), sharpened by 'sharp' (1 = gentle).</summary>
        static float OnBeat(float beat, float sharp = 1f) { float c = Mathf.Cos(Mathf.PI * beat); return Mathf.Pow(c * c, sharp); }
        /// <summary>+1 on beats 1 and 3, -1 on beats 2 and 4, gliding between (cos).</summary>
        static float Alternate(float beat) => Mathf.Cos(Mathf.PI * beat);
        static float Sin(float beat, float cyclesPerBeat, float phase = 0f) => Mathf.Sin(2f * Mathf.PI * (beat * cyclesPerBeat + phase));

        // ---------------------------------------------------------------- layers

        /// <summary>The marcha: on every beat the body dips and the stepping knee bends, hips drop on that side.</summary>
        public static Layer Marcha(float dip = 0.035f, float knee = 0.18f, float hip = 0.25f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            float a = Alternate(b), left = Mathf.Max(0f, a), right = Mathf.Max(0f, -a);
            p.y -= dip * OnBeat(b, 1.5f);
            Add(m, "Left Lower Leg Stretch", -knee * left * left); Add(m, "Right Lower Leg Stretch", -knee * right * right);
            Add(m, "Left Upper Leg Front-Back", -0.08f * left * left); Add(m, "Right Upper Leg Front-Back", -0.08f * right * right);
            Add(m, "Spine Left-Right", hip * 0.5f * a);
        };

        /// <summary>Arms held in a partner frame: elbows out and bent, hands at chest height.</summary>
        public static Layer Frame(float amount = 1f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            foreach (var side in new[] { "Left", "Right" })
            {
                Blend(m, side + " Arm Down-Up", 0.05f, amount); Blend(m, side + " Arm Front-Back", 0.2f, amount);
                Blend(m, side + " Forearm Stretch", -0.25f, amount); Blend(m, side + " Shoulder Down-Up", 0f, amount);
            }
        };

        /// <summary>Elbows pump forward and back, opposite arms, one pump per beat.</summary>
        public static Layer Codos(float amount = 0.45f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            float s = Alternate(b);
            Add(m, "Left Arm Front-Back", amount * s); Add(m, "Right Arm Front-Back", -amount * s);
        };

        /// <summary>Hands up, waving side to side on the beat.</summary>
        public static Layer ManosArriba() => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            float w = Sin(b, 0.5f);
            foreach (var side in new[] { "Left", "Right" })
            {
                Set(m, side + " Arm Down-Up", 0.85f); Set(m, side + " Forearm Stretch", 0.35f); Set(m, side + " Arm Front-Back", 0.15f + 0.25f * w);
                Set(m, side + " Shoulder Down-Up", 0.3f);
            }
            Add(m, "Spine Left-Right", -0.15f * w);
        };

        /// <summary>Shoulders shimmy, alternating, twice per beat.</summary>
        public static Layer Hombros(float amount = 0.7f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            float s = Sin(b, 2f);
            Add(m, "Left Shoulder Down-Up", amount * Mathf.Max(0, s)); Add(m, "Right Shoulder Down-Up", amount * Mathf.Max(0, -s));
            Add(m, "Spine Twist Left-Right", 0.12f * s);
        };

        /// <summary>A hip circle over two beats.</summary>
        public static Layer Cadera(float amount = 0.35f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            Add(m, "Spine Left-Right", amount * Sin(b, 0.5f)); Add(m, "Spine Front-Back", 0.5f * amount * Sin(b, 0.5f, 0.25f));
            q = q * Quaternion.Euler(0f, 0f, 6f * Sin(b, 0.5f));
        };

        /// <summary>The torso twists on each beat, arms swinging the other way.</summary>
        public static Layer Paseo(float amount = 0.35f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            float s = Alternate(b);
            Add(m, "Spine Twist Left-Right", amount * s); Add(m, "Chest Twist Left-Right", 0.5f * amount * s);
            Add(m, "Left Arm Front-Back", -0.3f * s); Add(m, "Right Arm Front-Back", 0.3f * s);
        };

        /// <summary>A full turn over the move's beats (one way), easing in and out.</summary>
        public static Layer Vuelta(int beats = 4, float dir = 1f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            float u = Mathf.Clamp01(b / beats); u = u * u * (3f - 2f * u);
            q = Quaternion.Euler(0f, dir * 360f * u, 0f) * q;
        };

        /// <summary>Side step: two steps to the right, two back to the left (in place over four beats).</summary>
        public static Layer PasoLateral(float step = 0.12f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            float x = step * Mathf.Sin(Mathf.PI * b / 2f);   // 0 -> +step -> 0 -> -step over 4 beats
            p.x += x;
            Add(m, "Left Upper Leg In-Out", 0.25f * Mathf.Max(0, Mathf.Cos(Mathf.PI * b / 2f)));
            Add(m, "Right Upper Leg In-Out", 0.25f * Mathf.Max(0, -Mathf.Cos(Mathf.PI * b / 2f)));
        };

        // Hip-hop
        /// <summary>The bounce: knees give on every beat, chest and head follow a little later.</summary>
        public static Layer Bounce(float dip = 0.05f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            float pulse = OnBeat(b, 1.5f);
            p.y -= dip * pulse;
            Add(m, "Left Lower Leg Stretch", -0.2f * pulse); Add(m, "Right Lower Leg Stretch", -0.2f * pulse);
            Add(m, "Left Upper Leg Front-Back", -0.12f * pulse); Add(m, "Right Upper Leg Front-Back", -0.12f * pulse);
            Add(m, "Spine Front-Back", 0.15f * OnBeat(b - 0.12f)); Add(m, "Head Nod Down-Up", -0.3f * OnBeat(b - 0.15f));
        };

        /// <summary>Rock back and forth with the chest, once per two beats.</summary>
        public static Layer Rock(float amount = 0.3f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            Add(m, "Spine Front-Back", amount * Sin(b, 0.5f)); Add(m, "Chest Front-Back", 0.5f * amount * Sin(b, 0.5f));
        };

        /// <summary>Two-step: step out to one side and back, alternating sides each two beats.</summary>
        public static Layer TwoStep(float step = 0.1f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            int bar2 = Mathf.FloorToInt(b / 2f) % 2; float f = (b % 2f) / 2f;
            p.x += (bar2 == 0 ? 1f : -1f) * step * Mathf.Sin(Mathf.PI * f);
            Add(m, bar2 == 0 ? "Right Upper Leg In-Out" : "Left Upper Leg In-Out", 0.3f * Mathf.Sin(Mathf.PI * f));
        };

        /// <summary>Point up with one arm on beat one, the other on beat three.</summary>
        public static Layer Point() => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            // One arm points up over two beats (up on the second), then the other: each starts and ends down,
            // so the switch is seamless.
            int which = Mathf.FloorToInt(b / 2f) % 2; float sn = Mathf.Sin(Mathf.PI * (b % 2f) / 2f); float up = sn * sn;
            string s = which == 0 ? "Right" : "Left";
            Set(m, s + " Arm Down-Up", Mathf.Lerp(-0.2f, 0.95f, up)); Set(m, s + " Forearm Stretch", Mathf.Lerp(0.1f, 0.9f, up)); Set(m, s + " Arm Front-Back", 0.3f);
            Add(m, "Head Turn Left-Right", (which == 0 ? -0.25f : 0.25f) * up);
        };

        /// <summary>Arms swing across the body and open, one swing per beat.</summary>
        public static Layer ArmSwing(float amount = 0.5f) => (float b, float[] m, ref Vector3 p, ref Quaternion q) =>
        {
            float s = Sin(b, 0.5f);
            foreach (var side in new[] { "Left", "Right" }) { Set(m, side + " Arm Down-Up", -0.2f); Set(m, side + " Arm Front-Back", 0.3f + amount * s); Set(m, side + " Forearm Stretch", 0.1f); }
        };

        static void Blend(float[] m, string muscle, float target, float amount) { int i = M(muscle); if (i >= 0) m[i] = Mathf.Lerp(m[i], target, amount); }

        // ---------------------------------------------------------------- the move sets

        public static List<Move> Merengue() => new List<Move>
        {
            new Move { name = "Marcha", beats = 4, energy = 0.4f, layers = { Frame(), Marcha() } },
            new Move { name = "Marcha con codos", beats = 4, energy = 0.55f, layers = { Frame(), Codos(), Marcha() } },
            new Move { name = "Paso lateral", beats = 4, energy = 0.5f, layers = { Frame(0.7f), PasoLateral(), Marcha(0.03f) } },
            new Move { name = "Paseo", beats = 4, energy = 0.6f, layers = { Frame(0.6f), Paseo(), Marcha() } },
            new Move { name = "Hombros", beats = 4, energy = 0.7f, layers = { Frame(), Hombros(), Marcha(0.025f) } },
            new Move { name = "Manos arriba", beats = 4, energy = 0.85f, layers = { ManosArriba(), Marcha() } },
            new Move { name = "Cadera", beats = 4, energy = 0.75f, layers = { ManosArriba(), Cadera(), Marcha(0.02f, 0.1f) } },
            new Move { name = "Vuelta", beats = 4, energy = 0.8f, accentStart = true, layers = { Frame(), Marcha(0.025f), Vuelta(4) } },
        };

        public static List<Move> HipHop() => new List<Move>
        {
            new Move { name = "Bounce", beats = 4, energy = 0.4f, layers = { ArmSwing(0.2f), Bounce() } },
            new Move { name = "Rock", beats = 4, energy = 0.5f, layers = { ArmSwing(0.35f), Rock(), Bounce(0.035f) } },
            new Move { name = "Two-step", beats = 4, energy = 0.6f, layers = { ArmSwing(0.5f), TwoStep(), Bounce(0.04f) } },
            new Move { name = "Point it", beats = 4, energy = 0.75f, layers = { ArmSwing(0.2f), Point(), Bounce(0.045f) } },
            new Move { name = "Shoulder pop", beats = 4, energy = 0.7f, layers = { ArmSwing(0.15f), Hombros(0.9f), Bounce(0.03f) } },
            new Move { name = "Spin", beats = 4, energy = 0.8f, accentStart = true, layers = { ArmSwing(0.3f), Bounce(0.03f), Vuelta(4, -1f) } },
        };

        // ---------------------------------------------------------------- making clips

        /// <summary>Bake moves into clips at a song's tempo, on a base groove: one step cycle of the groove clip
        /// ('baseCycle' seconds, measured by the level tools; the whole clip if 0) time-warped to last 'baseBeats' beats.</summary>
        public static List<(Move move, AnimationClip clip, AnimationClip mirror)> Make(GameObject character, AnimationClip baseGroove, int baseBeats,
                                                                                       List<Move> moves, float bpm, string folder, float baseWeight = 1f,
                                                                                       float baseCycle = 0f)
        {
            if (!AssetDatabase.IsValidFolder(folder)) { var parent = System.IO.Path.GetDirectoryName(folder).Replace('\\', '/'); AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(folder)); }
            var result = new List<(Move, AnimationClip, AnimationClip)>();
            var go = (GameObject)PrefabUtility.InstantiatePrefab(character); go.hideFlags = HideFlags.HideAndDontSave;
            AnimationMode.StartAnimationMode();
            try
            {
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var anim = go.GetComponentInChildren<Animator>();
                var handler = new HumanPoseHandler(anim.avatar, anim.transform);
                float beatSec = 60f / bpm;
                const float fps = 30f;

                // The base groove: ONE of its step cycles (not the whole clip: a 26 s clip squeezed into two beats
                // would play 25 times too fast), starting on its lowest point (the weight landing) so that lands on
                // beat one, time-warped to 'baseBeats' beats, sampled once per frame of that cycle.
                var basePose = new List<HumanPose>();
                int baseFrames = Mathf.Max(2, Mathf.RoundToInt(baseBeats * beatSec * fps));
                if (baseGroove != null)
                {
                    float cycle = baseCycle > 0.2f ? Mathf.Min(baseCycle, baseGroove.length) : baseGroove.length;
                    // Where in the clip the cycle starts: its lowest point within the first cycle after the start.
                    var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                    float start = 0f, lowY = 1e9f, from = Mathf.Min(0.3f, baseGroove.length * 0.1f);
                    for (float tt = from; tt < Mathf.Min(baseGroove.length - cycle, from + cycle) + 1e-3f; tt += 1f / 60f)
                    {
                        AnimationMode.BeginSampling(); AnimationMode.SampleAnimationClip(go, baseGroove, tt); AnimationMode.EndSampling();
                        if (hips.position.y < lowY) { lowY = hips.position.y; start = tt; }
                    }
                    float warp = cycle / (baseBeats * beatSec);
                    for (int f = 0; f < baseFrames; f++)
                    {
                        AnimationMode.BeginSampling();
                        AnimationMode.SampleAnimationClip(go, baseGroove, Mathf.Min(baseGroove.length, start + (f / (float)baseFrames) * cycle));
                        AnimationMode.EndSampling();
                        var hp = new HumanPose(); handler.GetHumanPose(ref hp);
                        basePose.Add(hp);
                    }
                    // A real cycle never ends exactly where it began: blend its last fifth into its first frame, so the
                    // loop is seamless.
                    int blend = Mathf.Max(1, baseFrames / 5);
                    for (int k = 0; k < blend; k++)
                    {
                        int f = baseFrames - blend + k; float w = Mathf.SmoothStep(0f, 1f, (k + 1) / (float)(blend + 1));
                        var a = basePose[f]; var b0 = basePose[0];
                        for (int i = 0; i < a.muscles.Length; i++) a.muscles[i] = Mathf.Lerp(a.muscles[i], b0.muscles[i], w);
                        a.bodyPosition = Vector3.Lerp(a.bodyPosition, b0.bodyPosition, w);
                        a.bodyRotation = Quaternion.Slerp(a.bodyRotation, b0.bodyRotation, w);
                        basePose[f] = a;
                    }
                    Debug.Log($"Reachoreo moves: {baseGroove.name} groove: one {cycle:0.00} s cycle from {start:0.00} s, played x{warp:0.00} to last {baseBeats} beats");
                }
                else
                {
                    var hp = new HumanPose(); handler.GetHumanPose(ref hp);
                    for (int f = 0; f < baseFrames; f++) basePose.Add(hp);
                }
                // Keep the groove's sway but not its travel: centre its body position on the mean.
                Vector3 mean = Vector3.zero; foreach (var hp in basePose) mean += hp.bodyPosition; mean /= basePose.Count;

                foreach (var move in moves)
                {
                    foreach (bool mirrored in new[] { false, true })
                    {
                        var clip = new AnimationClip { name = move.name + (mirrored ? " (mirror)" : ""), frameRate = fps };
                        int frames = Mathf.RoundToInt(move.beats * beatSec * fps) + 1;
                        var curves = new AnimationCurve[HumanTrait.MuscleCount];
                        for (int i = 0; i < curves.Length; i++) curves[i] = new AnimationCurve();
                        var root = new AnimationCurve[7]; for (int i = 0; i < 7; i++) root[i] = new AnimationCurve();
                        Quaternion lastQ = Quaternion.identity; bool haveQ = false;
                        for (int f = 0; f < frames; f++)
                        {
                            float t = f / fps, beat = t / beatSec;
                            var b = basePose[f % basePose.Count];
                            var m = (float[])b.muscles.Clone();
                            for (int i = 0; i < m.Length; i++) m[i] *= baseWeight;
                            Vector3 p = new Vector3(mean.x, b.bodyPosition.y, mean.z) + new Vector3(b.bodyPosition.x - mean.x, 0f, b.bodyPosition.z - mean.z) * 0.3f;
                            Quaternion q = b.bodyRotation;
                            foreach (var layer in move.layers) layer(beat, m, ref p, ref q);
                            if (mirrored) Mirror(m, ref p, ref q, mean);
                            var hp = new HumanPose { muscles = m, bodyPosition = p, bodyRotation = q };
                            handler.SetHumanPose(ref hp);
                            handler.GetHumanPose(ref hp);   // clamped to the muscle limits
                            // Keep the rotation's sign continuous (q and -q are the same turn, but the curves would
                            // interpolate through a wild spin between them, e.g. halfway through a turn).
                            var qq = hp.bodyRotation;
                            if (haveQ && Quaternion.Dot(qq, lastQ) < 0f) qq = new Quaternion(-qq.x, -qq.y, -qq.z, -qq.w);
                            hp.bodyRotation = qq; lastQ = qq; haveQ = true;
                            for (int i = 0; i < hp.muscles.Length; i++) curves[i].AddKey(t, hp.muscles[i]);
                            root[0].AddKey(t, hp.bodyPosition.x); root[1].AddKey(t, hp.bodyPosition.y); root[2].AddKey(t, hp.bodyPosition.z);
                            root[3].AddKey(t, hp.bodyRotation.x); root[4].AddKey(t, hp.bodyRotation.y); root[5].AddKey(t, hp.bodyRotation.z); root[6].AddKey(t, hp.bodyRotation.w);
                        }
                        for (int i = 0; i < curves.Length; i++)
                            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), HumanTrait.MuscleName[i]), curves[i]);
                        string[] rn = { "RootT.x", "RootT.y", "RootT.z", "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
                        for (int i = 0; i < 7; i++) AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), rn[i]), root[i]);
                        var settings = AnimationUtility.GetAnimationClipSettings(clip);
                        settings.loopTime = !move.accentStart; settings.keepOriginalOrientation = true; settings.keepOriginalPositionY = true; settings.keepOriginalPositionXZ = true;
                        settings.loopBlendOrientation = true; settings.loopBlendPositionY = true; settings.loopBlendPositionXZ = true;
                        AnimationUtility.SetAnimationClipSettings(clip, settings);
                        string path = $"{folder}/{clip.name}.anim";
                        var old = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                        if (old != null) { EditorUtility.CopySerialized(clip, old); clip = old; } else AssetDatabase.CreateAsset(clip, path);
                        if (!mirrored) result.Add((move, clip, null)); else { var r = result[result.Count - 1]; result[result.Count - 1] = (r.Item1, r.Item2, clip); }
                    }
                }
                handler.Dispose();
                AssetDatabase.SaveAssets();
            }
            finally { AnimationMode.StopAnimationMode(); UnityEngine.Object.DestroyImmediate(go); }
            return result;
        }

        /// <summary>Left and right swapped: muscles exchanged between sides, sideways and twisting ones negated.</summary>
        static void Mirror(float[] m, ref Vector3 p, ref Quaternion q, Vector3 centre)
        {
            var names = HumanTrait.MuscleName;
            var copy = (float[])m.Clone();
            for (int i = 0; i < names.Length; i++)
            {
                string n = names[i];
                string other = n.StartsWith("Left ") ? "Right " + n.Substring(5) : n.StartsWith("Right ") ? "Left " + n.Substring(6) : null;
                if (other != null) { int j = Array.IndexOf(names, other); if (j >= 0) m[i] = copy[j]; }
                else if (n.Contains("Left-Right")) m[i] = -copy[i];   // spine, chest, neck, head sideways and twists
            }
            p.x = 2f * centre.x - p.x;
            var e = q.eulerAngles; q = Quaternion.Euler(e.x, -e.y, -e.z);
        }
    }
}
