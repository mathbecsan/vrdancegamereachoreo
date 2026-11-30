using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Reachoreo.Levels
{
    /// <summary>
    /// Poses a Humanoid character from a MixamoChoreo at any song time: the segment's clip at its offset and speed
    /// (looping inside the segment), cross-faded into the next segment on its first beat. Evaluated by hand, so the
    /// coach is exactly where the music is (and the editor bake samples the same thing).
    /// Smooth by construction:
    ///   - one graph per character (two graphs on one Animator fight each other: jerky, too-fast motion); the
    ///     mirrored choreography is swapped in with SetChoreo;
    ///   - a clip that doesn't end in its first pose (most Mixamo dances) is cross-faded across its own loop seam
    ///     instead of snapping back to its first frame;
    ///   - segment changes cross-fade too.
    /// </summary>
    public class MixamoTimeline
    {
        MixamoChoreo choreo;
        PlayableGraph graph;
        AnimationMixerPlayable mixer;
        // 0: the current segment's clip; 1: the previous segment (segment cross-fade); 2: the current clip's previous
        // loop, held on its last frame (loop-seam cross-fade).
        readonly AnimationClipPlayable[] inputs = new AnimationClipPlayable[3];
        readonly AnimationClip[] bound = new AnimationClip[3];
        public bool Valid => graph.IsValid();
        public float loopSeam = 0.35f;   // seconds of song time to blend over at a clip's loop seam

        public MixamoTimeline(Animator animator, MixamoChoreo choreo)
        {
            this.choreo = choreo;
            animator.applyRootMotion = false;
            graph = PlayableGraph.Create("Level coach");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(graph, "Coach", animator);
            mixer = AnimationMixerPlayable.Create(graph, 3);
            output.SetSourcePlayable(mixer);
        }

        /// <summary>Dance another choreography with the same character (the mirrored one when the coach faces you).</summary>
        public void SetChoreo(MixamoChoreo c) { choreo = c; }
        public MixamoChoreo Choreo => choreo;

        void Bind(int input, AnimationClip clip)
        {
            if (bound[input] == clip && inputs[input].IsValid()) return;
            if (inputs[input].IsValid()) { graph.Disconnect(mixer, input); inputs[input].Destroy(); }
            bound[input] = clip;
            if (clip == null) return;
            var p = AnimationClipPlayable.Create(graph, clip);
            // No foot IK: our own moves have no foot targets (IK would pull the feet to zero); Mixamo clips are in place.
            p.SetApplyFootIK(false);
            p.Pause();   // times are set by hand
            graph.Connect(p, 0, mixer, input);
            inputs[input] = p;
        }

        /// <summary>Clip time for song time t, and how far past the clip's last loop seam we are (song seconds).</summary>
        static double ClipTime(MixamoChoreo.Segment s, float t, out float sinceSeam, out int loop)
        {
            sinceSeam = 999f; loop = 0;
            if (s.clip == null) return 0;
            double len = Mathf.Max(0.05f, s.clip.length);
            double x = s.clipOffset + Mathf.Max(0f, t - s.start) * s.speed;
            loop = (int)System.Math.Floor(x / len);
            double seam = loop * len;                      // the last time the clip wrapped round
            if (loop > 0 && seam > s.clipOffset) sinceSeam = (float)((x - seam) / Mathf.Max(0.01f, s.speed));
            return x - seam;
        }

        /// <summary>Pose the character for dance time t.</summary>
        public void Evaluate(float t)
        {
            if (!graph.IsValid() || choreo == null || choreo.segments.Count == 0) return;
            int i = choreo.IndexAt(t);
            var cur = choreo.segments[i];
            var prev = i > 0 ? choreo.segments[i - 1] : null;
            float fade = choreo.crossfade;
            float wSeg = prev != null && fade > 0f ? Mathf.Clamp01((t - cur.start) / fade) : 1f;

            Bind(0, cur.clip);
            double ct = ClipTime(cur, t, out float sinceSeam, out _);
            if (inputs[0].IsValid()) inputs[0].SetTime(ct);

            // Loop seam: blend from the clip's last frame into its restart, unless the move was made to loop (ours are).
            bool seamable = cur.clip != null && !cur.clip.isLooping && loopSeam > 0f;
            float wSeam = seamable && sinceSeam < loopSeam ? 1f - Mathf.SmoothStep(0f, 1f, sinceSeam / loopSeam) : 0f;
            if (wSeam > 0f)
            {
                Bind(2, cur.clip);
                if (inputs[2].IsValid()) inputs[2].SetTime(Mathf.Max(0f, cur.clip.length - 1f / 60f));
            }

            if (wSeg < 1f && prev != null && prev.clip != null)
            {
                Bind(1, prev.clip);
                if (inputs[1].IsValid()) inputs[1].SetTime(ClipTime(prev, t, out _, out _));
            }
            float w0 = wSeg * (1f - wSeam), w2 = wSeg * wSeam, w1 = 1f - wSeg;
            mixer.SetInputWeight(0, inputs[0].IsValid() ? w0 : 0f);
            mixer.SetInputWeight(1, inputs[1].IsValid() && wSeg < 1f ? w1 : 0f);
            mixer.SetInputWeight(2, inputs[2].IsValid() && wSeam > 0f ? w2 : 0f);
#if UNITY_EDITOR
            // Outside play mode Unity only applies an animation graph through its animation preview mode
            // (the level tools start it while they measure and bake).
            if (!Application.isPlaying && UnityEditor.AnimationMode.InAnimationMode())
            {
                UnityEditor.AnimationMode.BeginSampling();
                UnityEditor.AnimationMode.SamplePlayableGraph(graph, 0, 0f);
                UnityEditor.AnimationMode.EndSampling();
                return;
            }
#endif
            graph.Evaluate(0f);
        }

        public void Destroy() { if (graph.IsValid()) graph.Destroy(); }
    }
}
