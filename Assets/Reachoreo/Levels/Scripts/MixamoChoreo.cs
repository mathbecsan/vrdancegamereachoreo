using System;
using System.Collections.Generic;
using UnityEngine;

namespace Reachoreo.Levels
{
    /// <summary>
    /// A level's choreography made of Mixamo dance clips: which clip the coach dances in each stretch of the song,
    /// how fast (so its steps land on the song's beat), and the Reachys' expressions on the song's key moments.
    /// Times are dance time (0 = the song's first downbeat), the same clock PerformanceDirector uses.
    /// Built by Reachoreo > One Way or Another level > 2. Build the choreography, then fine-tuned by hand if you like.
    /// </summary>
    [CreateAssetMenu(menuName = "Reachoreo/Mixamo choreography")]
    public class MixamoChoreo : ScriptableObject
    {
        [Serializable]
        public class Segment
        {
            public string section;          // intro, verse, chorus, bridge, finale, outro
            public AnimationClip clip;
            public float start, end;        // dance time, seconds
            public float clipOffset;        // where in the clip the segment starts
            public float speed = 1f;        // clip seconds per song second
            public bool mirrored;           // the clip's mirrored copy (left and right swapped)
        }

        [Serializable]
        public class Cue
        {
            public float time;              // dance time when the expression should be seen
            public ExpressionPlayer.Target robots = ExpressionPlayer.Target.Both;
            public string expression;       // a name from the emotions library, or a mood (Happy, Calm, ...)
            public string why;              // for people reading the asset: "chorus 1", "bridge"...
        }

        [Header("Level")]
        public string danceId = "blondie-one-way-or-another-mixamo";
        public string title = "One Way or Another (new)";
        public GameObject character;        // the Mixamo character (FBX imported as Humanoid)
        [Tooltip("This level's coach colours (on materials named ...Joints... the joint colour, on the rest the body colour).")]
        public bool tint;
        public Color bodyColor = Color.white, jointColor = Color.black;
        public float bpm = 162.33f, firstDownbeat = 0.595f;
        public float crossfade = 0.3f;

        [Header("Choreography")]
        public List<Segment> segments = new List<Segment>();
        public List<Cue> cues = new List<Cue>();

        public float Beat => 60f / bpm;

        public int IndexAt(float t)
        {
            for (int i = 0; i < segments.Count; i++) if (t < segments[i].end) return i;
            return segments.Count - 1;
        }
    }
}
