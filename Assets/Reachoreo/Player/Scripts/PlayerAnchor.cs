using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// Puts you on the dance mark, facing the mirror, whatever spot of your play area you're standing on.
    /// It moves the XR Origin, not the room, so the menus, the coach, the Reachys and the mirror all end up where
    /// they were designed: menu about 1 m ahead, coach 1.8 m ahead, Reachys at your sides.
    /// Runs once tracking starts, and again whenever you recenter (hold the Meta button).
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class PlayerAnchor : MonoBehaviour
    {
        Transform head, origin, mark;
        bool aligned;
        float waitUntil;
        int framesTracked;

        void Awake()
        {
            var cam = Camera.main;
            if (cam != null) { head = cam.transform; origin = head.parent != null ? head.parent.parent : null; }
            var place = GetComponentInParent<PlaceRig>();
            mark = place != null && place.danceMark != null ? place.danceMark : (place != null ? place.transform : null);
            waitUntil = Time.unscaledTime + 0.3f;

            // Floor-level tracking, no extra height: the template rig asks for "any" mode with a 1.36 m camera
            // offset, and on Quest that offset was added on top of your real height (you floated ~1.4 m up).
            // In the editor without a headset the offset stays, so editor previews keep an eye-level camera.
            var xr = origin != null ? origin.GetComponent<Unity.XR.CoreUtils.XROrigin>() : null;
            if (xr != null && !Application.isEditor)
            {
                xr.RequestedTrackingOriginMode = Unity.XR.CoreUtils.XROrigin.TrackingOriginMode.Floor;
                xr.CameraYOffset = 0f;
            }
        }

        bool subscribed;

        void OnEnable() { OVRManager.HMDMounted += OnRecentered; }
        void OnDisable()
        {
            OVRManager.HMDMounted -= OnRecentered;
            if (subscribed && OVRManager.display != null) OVRManager.display.RecenteredPose -= OnRecentered;
            subscribed = false;
        }

        // The game pauses while the headset is off your head; line up again when you come back to it.
        void OnApplicationFocus(bool focus) { if (focus) OnRecentered(); }
        void OnApplicationPause(bool paused) { if (!paused) OnRecentered(); }

        void OnRecentered() { aligned = false; framesTracked = 0; waitUntil = Time.unscaledTime + 0.2f; }

        /// <summary>Line you up again now (also used by the menu).</summary>
        public void Realign() => OnRecentered();

        void LateUpdate()
        {
            // OVRManager.display exists only once OVRManager has started.
            if (!subscribed && OVRManager.display != null) { OVRManager.display.RecenteredPose += OnRecentered; subscribed = true; }
            if (aligned || head == null || origin == null || mark == null || Time.unscaledTime < waitUntil) return;
            // Wait for a few frames of real head tracking (the head leaves the origin's zero).
            if (head.localPosition.sqrMagnitude < 1e-4f) { framesTracked = 0; return; }
            if (++framesTracked < 5) return;
            Align();
            aligned = true;
        }

        void Align()
        {
            // Turn: your head's heading in tracking space should become the mark's heading.
            Vector3 fwdInOrigin = Quaternion.Inverse(origin.rotation) * head.forward;
            float headYaw = Mathf.Atan2(fwdInOrigin.x, fwdInOrigin.z) * Mathf.Rad2Deg;
            float markYaw = mark.eulerAngles.y;
            origin.rotation = Quaternion.Euler(0f, markYaw - headYaw, 0f);
            // Move: your head right above the mark, and your play area's floor on the room's floor (anything that
            // lifted the rig, like the template's jump, is undone here).
            Vector3 off = head.position - origin.position;
            origin.position = new Vector3(mark.position.x - off.x, mark.position.y, mark.position.z - off.z);
            Debug.Log($"Reachoreo: lined you up on the dance mark (turned {Mathf.DeltaAngle(0f, markYaw - headYaw):0} deg, moved to {origin.position:F2}); eye height {head.position.y - mark.position.y:0.00} m, camera offset {head.parent.localPosition.y:0.00} m");
        }
    }
}
