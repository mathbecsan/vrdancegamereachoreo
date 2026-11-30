using UnityEngine;

namespace Reachoreo.Levels
{
    /// <summary>
    /// The Reachys' expressions on the song's key moments (the choreography's cue list): the Reachys in the game and
    /// a connected real Reachy play each one, with its sound, timed so it's seen on the beat. A real robot's daemon
    /// needs a moment to start a recorded move, so its cue is sent that much early.
    /// Follows the music clock: pausing, restarting or jumping to a section never replays or skips a wrong cue.
    /// </summary>
    [DefaultExecutionOrder(970)]
    public class LevelCues : MonoBehaviour
    {
        public LevelRegistry registry;
        [Tooltip("One level only (when there's no registry).")]
        public MixamoChoreo choreo;
        [Tooltip("Seconds early, so the robot is seen moving on the beat (the real robot's start-up time).")]
        public float lead = 0.35f;

        PerformanceDirector director;
        ExpressionPlayer player;
        int next;
        MixamoChoreo current;
        float lastT = -999f;

        void Start()
        {
            director = FindFirstObjectByType<PerformanceDirector>();
            player = director != null ? director.GetComponent<ExpressionPlayer>() : null;
        }

        void Update()
        {
            if (director == null || player == null) return;
            var e = registry != null && director.song != null ? registry.Find(director.song.id) : null;
            var level = e != null ? e.choreo : choreo != null && director.song != null && director.song.id == choreo.danceId ? choreo : null;
            if (level != current) { current = level; lastT = -999f; }
            if (level == null || director.state != PerformanceDirector.State.Playing) { lastT = -999f; return; }
            float t = director.DanceTime + lead;
            if (t < lastT - 0.5f || lastT < -100f)          // started, restarted or jumped back: find our place
            {
                next = 0;
                while (next < level.cues.Count && level.cues[next].time < t - lead - 0.6f) next++;   // keep the cue right at the start
            }
            lastT = t;
            while (next < level.cues.Count && level.cues[next].time <= t)
            {
                var c = level.cues[next++];
                if (System.Array.IndexOf(ExpressionLibrary.Moods, c.expression) >= 0) player.PlayMood(c.expression, c.robots, true, 5f);
                else player.Play(c.expression, c.robots);
                Debug.Log($"Reachoreo: level cue at {c.time:0.0} s ({c.why}): {c.expression} on {c.robots}");
            }
        }
    }
}
