using System.Collections.Generic;
using UnityEngine;

namespace Reachoreo.Levels
{
    /// <summary>
    /// The levels' coach: when the selected song is one of the registry's levels, a Mixamo character dances that
    /// level's choreography in time with the music; for any other song the usual coach stays.
    ///   - stands on the coach's spot and turns with the coach's facing (back to you or facing you, with the
    ///     choreography's mirrored moves when it faces you, as the usual coach mirrors);
    ///   - the usual capsule coach keeps running unseen: it's posed from the same moves (baked into the dance
    ///     file), so scoring compares you with exactly what this coach dances;
    ///   - a twin of it dances in the mirror (the mirror copies only solid objects, not animated characters).
    /// Lives on every place's PlaceRig ("Level coaches"), so levels work in every place.
    /// </summary>
    [DefaultExecutionOrder(940)]
    public class MixamoCoach : MonoBehaviour
    {
        public LevelRegistry registry;
        [Tooltip("One level only (when there's no registry).")]
        public MixamoChoreo choreo;
        public MixamoChoreo mirroredChoreo;
        [Tooltip("Played in the menus while a level is selected: dance time loops over its first bars.")]
        public float idleLoopSeconds = 6f;

        PerformanceDirector director;
        DanceCoach capsule;
        Transform spot;
        MixamoChoreo current, currentMirrored;
        GameObject body, twin, bodyPrefab;
        MixamoTimeline timeline;
        readonly List<(Transform src, Transform dst)> twinBones = new List<(Transform, Transform)>();
        bool active, capsuleHidden, twinTried;
        Color tinted = Color.clear;
        readonly List<Material> made = new List<Material>();

        /// <summary>This level's coach colours: its own copies of the materials, so other levels keep theirs.</summary>
        void Tint(GameObject go, MixamoChoreo c)
        {
            tinted = c.tint ? c.bodyColor : Color.clear;
            if (!c.tint) return;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.materials;   // instances
                foreach (var m in mats)
                {
                    made.Add(m);
                    var col = m.name.IndexOf("Joint", System.StringComparison.OrdinalIgnoreCase) >= 0 ? c.jointColor : c.bodyColor;
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
                    if (m.HasProperty("_Color")) m.SetColor("_Color", col);
                }
                r.materials = mats;
            }
        }
        float idleT;

        void Start()
        {
            director = FindFirstObjectByType<PerformanceDirector>();
            capsule = FindFirstObjectByType<DanceCoach>(FindObjectsInactive.Include);
            var place = GetComponentInParent<PlaceRig>(); if (place == null) place = FindFirstObjectByType<PlaceRig>();
            spot = place != null && place.coach != null ? place.coach : (capsule != null ? capsule.transform.parent : transform);
        }

        (MixamoChoreo, MixamoChoreo) LevelFor(DanceInfo song)
        {
            if (song == null) return (null, null);
            if (registry != null) { var e = registry.Find(song.id); if (e != null) return (e.choreo, e.mirrored); }
            if (choreo != null && choreo.danceId == song.id) return (choreo, mirroredChoreo);
            return (null, null);
        }

        void Use(MixamoChoreo c, MixamoChoreo m)
        {
            if (c == current && m == currentMirrored) return;
            current = c; currentMirrored = m;
            if (c == null || c.character == null) { SetActive(false); return; }
            if (body == null || bodyPrefab != c.character || tinted != (c.tint ? c.bodyColor : Color.clear))
            {
                Clear();
                bodyPrefab = c.character;
                body = Instantiate(c.character, spot);
                body.name = "Level Coach";
                body.transform.localPosition = Vector3.zero; body.transform.localRotation = Quaternion.identity;
                var animator = body.GetComponentInChildren<Animator>();
                if (animator == null) animator = body.AddComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                Tint(body, c);
                body.SetActive(false);
                twinTried = false;
            }
            // One graph per character: two graphs on one Animator fight each other (jerky, too-fast motion).
            timeline?.Destroy();
            var anim = body.GetComponentInChildren<Animator>();
            timeline = new MixamoTimeline(anim, c);
            idleT = 0f;
            Debug.Log($"Reachoreo: level coach ready for {c.title}");
        }

        void Clear()
        {
            timeline?.Destroy(); timeline = null;
            if (body != null) Destroy(body);
            if (twin != null) Destroy(twin);
            body = twin = null; twinBones.Clear(); active = false;
        }

        void BuildTwin()
        {
            var mw = FindFirstObjectByType<MirrorWorld>();
            if (mw == null || mw.World == null || body == null) return;
            twinTried = true;
            twin = Instantiate(bodyPrefab, mw.World);
            twin.name = "Level Coach (mirror)";
            if (current != null) Tint(twin, current);
            var ta = twin.GetComponentInChildren<Animator>(); if (ta != null) ta.enabled = false;
            foreach (var r in twin.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var src = new Dictionary<string, Transform>();
            foreach (var t in body.GetComponentsInChildren<Transform>(true)) src[PathOf(t, body.transform)] = t;
            foreach (var t in twin.GetComponentsInChildren<Transform>(true))
                if (t != twin.transform && src.TryGetValue(PathOf(t, twin.transform), out var s)) twinBones.Add((s, t));
            twin.SetActive(active);
        }

        static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var x = t; x != null && x != root; x = x.parent) parts.Add(x.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        void SetActive(bool on)
        {
            if (active == on) return;
            active = on;
            if (body != null) body.SetActive(on);
            if (twin != null) twin.SetActive(on);
            HideCapsule(on);
            Debug.Log($"Reachoreo: level coach {(on ? "dancing" : "off")}");
        }

        // The capsule coach stays active (scoring reads its arms) but nobody sees it, here or in the mirror.
        void HideCapsule(bool hide)
        {
            if (capsule == null || capsuleHidden == hide) return;
            capsuleHidden = hide;
            foreach (var r in capsule.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = hide;
            var mw = FindFirstObjectByType<MirrorWorld>();
            if (mw != null && mw.World != null)
            {
                var copy = FindDeep(mw.World, capsule.name);
                if (copy != null) foreach (var r in copy.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = hide;
            }
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var f = FindDeep(c, name); if (f != null) return f; }
            return null;
        }

        void LateUpdate()
        {
            if (director == null) return;
            var (c, m) = LevelFor(director.song);
            Use(c, m);
            if (body == null || current == null) { SetActive(false); return; }
            if (!twinTried) BuildTwin();

            var st = director.state;
            bool dancing = st == PerformanceDirector.State.Playing || st == PerformanceDirector.State.CountIn ||
                           st == PerformanceDirector.State.Preview || st == PerformanceDirector.State.Paused || st == PerformanceDirector.State.Finished;
            bool show = dancing || st == PerformanceDirector.State.Menu || st == PerformanceDirector.State.Loading;
            SetActive(show);
            if (!show) return;

            float t;
            if (dancing) t = director.DanceTime;
            else { idleT += Time.deltaTime; t = Mathf.Repeat(idleT, Mathf.Max(1f, idleLoopSeconds)); }

            bool facingYou = capsule != null && capsule.facing == DanceCoach.Facing.FacingYou;
            body.transform.localRotation = Quaternion.Euler(0f, facingYou ? 180f : 0f, 0f);
            var want = facingYou && currentMirrored != null ? currentMirrored : current;
            if (timeline != null) { if (timeline.Choreo != want) timeline.SetChoreo(want); timeline.Evaluate(t); }

            if (twin != null)
            {
                twin.transform.localPosition = body.transform.position; twin.transform.localRotation = body.transform.rotation; twin.transform.localScale = body.transform.lossyScale;
                foreach (var (s, d) in twinBones) { d.localPosition = s.localPosition; d.localRotation = s.localRotation; }
            }
        }

        void OnDestroy() { timeline?.Destroy(); foreach (var m in made) if (m != null) Destroy(m); }
    }
}
