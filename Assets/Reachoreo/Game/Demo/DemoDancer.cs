using System.Collections.Generic;
using Reachoreo.Levels;
using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// A stand-in player for demos and recordings without a headset (the Unity simulator): a character where you'd
    /// stand, dancing the level's moves a moment behind the coach, the way a person follows (sometimes late, sometimes
    /// right on it). Its joints feed the game exactly like body tracking does, so the ratings, combo, freestyle score
    /// and Follow me all react to it for real. Off unless something calls Begin (the presentation capture does).
    /// It can also carry the camera on its head, to see the game through the player's eyes.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class DemoDancer : MonoBehaviour
    {
        public static DemoDancer Active { get; private set; }

        public bool visible = true;
        public bool firstPerson;
        public bool driveHead = true;     // the headset camera rides on its head (Follow me and freestyle read the head from it)
        public float lag = 0.16f;          // how far behind the coach (seconds)
        public float sloppiness = 0.35f;   // extra lateness that comes and goes (lower ratings now and then)
        public Color skin = new Color(0.23f, 0.45f, 0.82f);

        PerformanceDirector director;
        MixamoCoach levelCoach;
        Transform room;
        GameObject avatar, avatarPrefab;
        Animator anim;
        MixamoTimeline timeline;
        readonly Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
        float freeT;

        public static DemoDancer Begin(PerformanceDirector d)
        {
            if (Active != null) return Active;
            var go = new GameObject("Demo Dancer (simulated player)");
            Active = go.AddComponent<DemoDancer>();
            Active.director = d;
            return Active;
        }

        public static void End() { if (Active != null) Destroy(Active.gameObject); Active = null; }

        void Start()
        {
            var place = director.GetComponentInParent<PlaceRig>(); if (place == null) place = FindFirstObjectByType<PlaceRig>();
            room = place != null ? place.transform : null;
            levelCoach = FindFirstObjectByType<MixamoCoach>();
        }

        void OnDestroy()
        {
            timeline?.Destroy();
            if (avatar != null) Destroy(avatar);
            if (Active == this) Active = null;
        }

        /// <summary>The joint the game asks body tracking for, on the stand-in (same names as the headset's).</summary>
        public Transform Bone(string id)
        {
            if (anim == null) return null;
            if (bones.TryGetValue(id, out var t)) return t;
            HumanBodyBones? b = id switch
            {
                "FullBody_Hips" => HumanBodyBones.Hips,
                "FullBody_Chest" => HumanBodyBones.Chest,
                "FullBody_Neck" => HumanBodyBones.Neck,
                "FullBody_Head" => HumanBodyBones.Head,
                "FullBody_LeftShoulder" => HumanBodyBones.LeftShoulder,
                "FullBody_LeftArmUpper" => HumanBodyBones.LeftUpperArm,
                "FullBody_LeftArmLower" => HumanBodyBones.LeftLowerArm,
                "FullBody_LeftHandWrist" => HumanBodyBones.LeftHand,
                "FullBody_LeftHandIndexMetacarpal" => HumanBodyBones.LeftIndexProximal,
                "FullBody_LeftHandIndexTip" => HumanBodyBones.LeftIndexDistal,
                "FullBody_RightShoulder" => HumanBodyBones.RightShoulder,
                "FullBody_RightArmUpper" => HumanBodyBones.RightUpperArm,
                "FullBody_RightArmLower" => HumanBodyBones.RightLowerArm,
                "FullBody_RightHandWrist" => HumanBodyBones.RightHand,
                "FullBody_RightHandIndexMetacarpal" => HumanBodyBones.RightIndexProximal,
                "FullBody_RightHandIndexTip" => HumanBodyBones.RightIndexDistal,
                _ => null,
            };
            t = b.HasValue ? anim.GetBoneTransform(b.Value) : null;
            bones[id] = t;
            return t;
        }

        MixamoChoreo ChoreoNow()
        {
            var reg = levelCoach != null ? levelCoach.registry : null;
            if (reg == null || reg.levels.Count == 0) return null;
            var song = director.song;
            var e = song != null ? reg.Find(song.id) : null;
            if (e != null && e.choreo != null) return e.choreo;
            // A song without a level coach, free dance or Follow me: improvise with another level's moves.
            var pick = reg.Find("vicious-hip-hop") ?? reg.levels[0];
            return pick.choreo;
        }

        void Build(MixamoChoreo ch)
        {
            timeline?.Destroy(); timeline = null;
            if (avatar != null) Destroy(avatar);
            bones.Clear();
            avatarPrefab = ch.character;
            avatar = Instantiate(ch.character, room, false);
            avatar.name = "Simulated player";
            avatar.transform.localPosition = Vector3.zero; avatar.transform.localRotation = Quaternion.identity;
            anim = avatar.GetComponentInChildren<Animator>();
            anim.applyRootMotion = false;
            timeline = new MixamoTimeline(anim, ch);
            var mpb = new MaterialPropertyBlock();
            foreach (var r in avatar.GetComponentsInChildren<Renderer>())
            {
                r.GetPropertyBlock(mpb); mpb.SetColor("_BaseColor", skin); mpb.SetColor("_Color", skin); r.SetPropertyBlock(mpb);
            }
        }

        void LateUpdate()
        {
            if (director == null || room == null) return;
            var ch = ChoreoNow();
            if (ch == null) return;
            if (avatar == null || ch.character != avatarPrefab) Build(ch);
            else if (timeline.Choreo != ch) timeline.SetChoreo(ch);

            var st = director.state;
            float t;
            if (st == PerformanceDirector.State.FollowMe || st == PerformanceDirector.State.Menu) { freeT += Time.deltaTime; t = freeT; }
            else t = director.DanceTime;
            // A person follows a little behind, and now and then drifts further behind.
            float late = lag + sloppiness * Mathf.Max(0f, Mathf.PerlinNoise(Time.time * 0.13f, 3.7f) - 0.45f) * 2f;
            if (st == PerformanceDirector.State.Playing || st == PerformanceDirector.State.CountIn) t -= late;
            timeline.Evaluate(Mathf.Max(0f, t));

            foreach (var r in avatar.GetComponentsInChildren<Renderer>()) r.forceRenderingOff = !visible || firstPerson;

            if (firstPerson || driveHead)
            {
                var cam = Camera.main; var head = anim.GetBoneTransform(HumanBodyBones.Head);
                if (cam != null && head != null)
                {
                    var fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up); if (fwd.sqrMagnitude < 1e-4f) fwd = room.forward;
                    var pos = head.position + Vector3.up * 0.08f + fwd.normalized * 0.06f;
                    var rot = Quaternion.LookRotation(Vector3.Slerp(room.forward, fwd.normalized, 0.35f), Vector3.up) * Quaternion.Euler(6f, 0f, 0f);
                    cam.transform.SetPositionAndRotation(Vector3.Lerp(cam.transform.position, pos, 0.35f), Quaternion.Slerp(cam.transform.rotation, rot, 0.15f));
                }
            }
        }
    }
}
