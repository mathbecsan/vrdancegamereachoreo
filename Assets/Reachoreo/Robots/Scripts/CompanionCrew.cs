using System.Collections.Generic;
using Reachoreo.Levels;
using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// The other robots that can dance with you and the Reachys: Stretch 3, Sprout and gitamini. Reachy stays the
    /// star; these join per song (chosen on the song's setup screen, remembered for each song).
    ///
    /// They all dance on the same beat as the Reachys (PerformanceDirector.BeatAt, the song's tracked counts) and
    /// follow the level's scripted choreography: a hidden copy of the Mixamo coach is played a moment ahead
    /// (their motors need time to get there) and read as DanceFeatures, which each robot turns into moves its own
    /// body can do. In Freestyle and Follow me they read you instead, the way the Reachys copy you.
    /// A song without a coach level gets each robot's own beat routine.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class CompanionCrew : MonoBehaviour
    {
        public static CompanionCrew Active { get; private set; }

        [Tooltip("The hidden coach plays this far ahead of the music, so the robots land on the beat.")]
        public float lead = 0.15f;

        PerformanceDirector director;
        Transform mark;
        readonly Dictionary<string, GameObject> spawned = new Dictionary<string, GameObject>();

        // The scripted source: a hidden copy of the level's coach.
        MixamoChoreo shadowChoreo;
        GameObject shadow; Animator shadowAnim; MixamoTimeline shadowTimeline;
        DanceSense coachSense, playerSense;
        DanceSense current;
        int lastFeatureFrame = -1;

        public enum Source { None, Coach, Player }
        public Source Following { get; private set; }

        void Awake() { Active = this; director = GetComponent<PerformanceDirector>(); }
        void OnDestroy() { if (Active == this) Active = null; ClearShadow(); }

        void Start()
        {
            var place = GetComponentInParent<PlaceRig>(); if (place == null) place = FindFirstObjectByType<PlaceRig>();
            mark = place != null ? (place.danceMark != null ? place.danceMark : place.transform) : transform;
            playerSense = new DanceSense(DanceSense.FromPlayer(director), () => mark) { mirror = true };
        }

        /// <summary>The move the robots should be doing now, when there is one to follow.</summary>
        public static bool TryFollow(out DanceFeatures f)
        {
            f = default;
            var c = Active;
            if (c == null || c.current == null || !c.current.Valid || c.lastFeatureFrame != Time.frameCount) return false;
            f = c.current.Now; return true;
        }

        /// <summary>The robot's dance beat (the same clock as the Reachys). False in menus and Follow me.</summary>
        public static bool TryBeat(float lead, out float beat, out float bpm, out bool held)
        {
            beat = bpm = 0f; held = false;
            var c = Active;
            return c != null && c.director != null && c.director.RobotBeat(lead, out beat, out bpm, out held);
        }

        public bool IsOut(string id) => spawned.TryGetValue(id, out var go) && go != null && go.activeSelf;

        void Update()
        {
            if (director == null) return;
            var cat = CompanionCatalog.Load();
            var song = director.song ?? GameSession.Song;
            if (cat != null)
                foreach (var r in cat.robots)
                {
                    bool want = song != null && GameSession.CompanionOn(song.id, r.id);
                    if (want && !spawned.ContainsKey(r.id)) Spawn(r);
                    if (spawned.TryGetValue(r.id, out var go) && go != null && go.activeSelf != want) go.SetActive(want);
                }

            // Who to follow: you in Freestyle and Follow me, the level's coach while a scripted dance plays.
            var st = director.state;
            bool dancing = st == PerformanceDirector.State.Playing || st == PerformanceDirector.State.Preview ||
                           st == PerformanceDirector.State.FreeDance || st == PerformanceDirector.State.CountIn;
            Source want2 = director.Following || (director.Freestyle && dancing) ? Source.Player : dancing ? Source.Coach : Source.None;
            if (want2 == Source.Coach && !PrepareShadow(director.song)) want2 = Source.None;
            if (want2 != Following) { coachSense?.Reset(); playerSense?.Reset(); Following = want2; }

            current = null;
            if (st == PerformanceDirector.State.Paused) return;   // hold the pose
            if (Following == Source.Coach)
            {
                shadowTimeline.Evaluate(Mathf.Max(0f, director.DanceTime + lead));
                if (coachSense.Sample(Time.deltaTime)) current = coachSense;
            }
            else if (Following == Source.Player)
            {
                if (playerSense.Sample(Time.deltaTime)) current = playerSense;
            }
            if (current != null) lastFeatureFrame = Time.frameCount;
        }

        void Spawn(CompanionCatalog.Robot r)
        {
            if (r.prefab == null) return;
            Vector3 pos = mark.TransformPoint(r.spot);
            Vector3 toPlayer = Vector3.ProjectOnPlane(mark.position - pos, Vector3.up);
            var rot = toPlayer.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toPlayer, Vector3.up) : mark.rotation;
            var go = Instantiate(r.prefab, pos, rot, mark.parent);
            go.name = r.displayName + " (companion)";
            var gita = go.GetComponent<GitaRig>();
            if (gita != null) { gita.behaviour = GitaRig.Behaviour.Dance; gita.playStandalone = false; }
            var stretch = go.GetComponent<StretchDancer>();
            if (stretch != null) { stretch.playStandalone = false; if (Camera.main != null) stretch.lookAt = Camera.main.transform; }
            var sprout = go.GetComponent<SproutDancer>();
            if (sprout != null) sprout.playStandalone = false;
            spawned[r.id] = go;
        }

        // ------------------------------------------------------------------ the hidden coach

        bool PrepareShadow(DanceInfo song)
        {
            if (song == null) return false;
            var coach = FindFirstObjectByType<MixamoCoach>();
            var e = coach != null && coach.registry != null ? coach.registry.Find(song.id) : null;
            if (e == null || e.choreo == null || e.choreo.character == null) { ClearShadow(); return false; }
            // Facing the player, the robots dance the coach's mirrored part (as the coach does when it faces you).
            var want = e.mirrored != null ? e.mirrored : e.choreo;
            if (shadow != null && shadowChoreo == want) return true;
            ClearShadow();
            shadowChoreo = want;
            var spot = coach.transform;
            shadow = Instantiate(want.character, spot.position, Quaternion.LookRotation(-mark.forward, Vector3.up));
            shadow.name = "Companion guide (hidden coach)";
            shadow.hideFlags = HideFlags.DontSave;
            foreach (var rend in shadow.GetComponentsInChildren<Renderer>(true)) rend.forceRenderingOff = true;
            shadowAnim = shadow.GetComponentInChildren<Animator>();
            if (shadowAnim == null) { ClearShadow(); return false; }
            shadowAnim.applyRootMotion = false;
            shadowAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            shadowTimeline = new MixamoTimeline(shadowAnim, want);
            var root = shadow.transform;
            coachSense = new DanceSense(DanceSense.FromAnimator(shadowAnim), () => root) { mirror = e.mirrored == null };
            return true;
        }

        void ClearShadow()
        {
            shadowTimeline?.Destroy(); shadowTimeline = null;
            if (shadow != null) Destroy(shadow);
            shadow = null; shadowAnim = null; shadowChoreo = null; coachSense = null;
        }
    }
}
