using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// The Reachys react to the game with expressions from Pollen's emotions library:
    ///   - when a dance ends, by how well you kept in sync: happy above 80 %, calm and kind from 55 %,
    ///     a friendly "oops" or "surprised" below that (never sad or grumpy at you);
    ///   - when you start Follow me, a quick welcome;
    ///   - in the menus, now and then a small calm or curious move, so they feel alive (game only: the real
    ///     robots stay still while you browse, so they never move unexpectedly).
    /// </summary>
    [DefaultExecutionOrder(990)]
    public class PerformanceReactions : MonoBehaviour
    {
        public bool reactToDances = true, welcomeFollowMe = true, idleInMenus = true;
        public Vector2 idleEverySeconds = new Vector2(18f, 35f);

        PerformanceDirector director;
        ExpressionPlayer player;
        float nextIdle;
        bool wasFollowing;
        int idleSide;

        void Awake()
        {
            director = GetComponent<PerformanceDirector>();
            player = GetComponent<ExpressionPlayer>();
            if (director != null) director.Finished += OnFinished;
            nextIdle = Time.time + 8f;
        }

        void OnDestroy() { if (director != null) director.Finished -= OnFinished; }

        void OnFinished()
        {
            if (!reactToDances || player == null) return;
            float sync = director.SyncPercent;
            string mood = sync >= 80f ? "Happy" : sync >= 55f ? "Calm" : "Surprised";
            // Both Reachys react, a moment apart, so it reads as two robots rather than one copy.
            player.PlayMood(mood, ExpressionPlayer.Target.A, true, 6f);
            StartCoroutine(Later(0.6f, () => player.PlayMood(mood, ExpressionPlayer.Target.B, true, 6f)));
            Debug.Log($"Reachoreo: Reachys react to {sync:0}% sync with {mood}");
        }

        System.Collections.IEnumerator Later(float s, System.Action a) { yield return new WaitForSeconds(s); a(); }

        void Update()
        {
            if (director == null || player == null || !ExpressionLibrary.Loaded) return;

            bool following = director.Following;
            if (following && !wasFollowing && welcomeFollowMe)
            {
                var e = ExpressionLibrary.Find("welcoming1") ?? ExpressionLibrary.Pick("Happy", 3f);
                if (e != null) player.Play(e.name, ExpressionPlayer.Target.Both, true);
            }
            wasFollowing = following;

            if (idleInMenus && director.state == PerformanceDirector.State.Menu)
            {
                if (Time.time >= nextIdle && !player.AnyPlaying)
                {
                    nextIdle = Time.time + Random.Range(idleEverySeconds.x, idleEverySeconds.y);
                    idleSide ^= 1;
                    player.PlayMood("Calm", idleSide == 0 ? ExpressionPlayer.Target.A : ExpressionPlayer.Target.B, realToo: false, maxSeconds: 6f);
                }
            }
            else nextIdle = Mathf.Max(nextIdle, Time.time + 10f);
        }
    }
}
