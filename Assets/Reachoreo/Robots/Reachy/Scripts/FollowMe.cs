using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// "Follow me": the Reachys copy your body. The mapping follows HRI-EU's reachy-vr-quest teleop
    /// (MIT, https://github.com/HRI-EU/reachy-vr-quest):
    ///   - your shoulder line turns the robot's body;
    ///   - your head, measured relative to your shoulders, turns, nods and tilts the robot's head on top of that body;
    ///   - the way you tilt each hand (index finger direction against your head) moves the antenna on that side.
    /// Added for dancing: crouching lowers the robot's head, and the pose is zeroed when you start, so the robot
    /// begins facing forward whichever way you stand. The Reachys stand beside you facing the same way you do, so
    /// your left is their left. Without body tracking it falls back to the headset and the Touch controllers.
    /// ReachyLink sends the result to the real robots (clamped and speed-limited there).
    /// </summary>
    [DefaultExecutionOrder(950)]
    public class FollowMe : MonoBehaviour
    {
        public enum Who { ReachyA, ReachyB, Both }

        public bool active;
        public Who who = Who.Both;

        [Header("Body mapping (reachy-vr-quest defaults, wider body turn for dancing)")]
        public float bodyYawLimitDeg = 150f;
        [Tooltip("Hand tilt (deg) that gives a full antenna swing.")]
        public float handTiltRangeDeg = 70f;
        public float antennaMaxRad = 1.45f;
        [Tooltip("Hands down by your hips: the antennas hang down, as when the Reachy sleeps (its sleep pose is 3.05 rad).")]
        public bool antennasDroopWithHands = true;
        public float antennaDownRad = 3.05f;

        [Header("Reachable head poses (the daemon refuses poses outside these)")]
        [Tooltip("Nod and side tilt together, in degrees.")]
        public float maxTiltDeg = 22f;
        [Tooltip("Head turn beyond the body, in degrees.")]
        public float maxHeadTurnDeg = 50f;
        public float maxZmm = 8f;

        PerformanceDirector director;
        Transform head, origin, leftCtrl, rightCtrl;
        float standHeight;
        SdkCommand smooth; bool haveSmooth;
        float zeroYaw; bool zeroed, zeroFromShoulders;
        string raw = "";   // what was measured, for the headset log

        // Body joints, looked up once.
        Transform lShoulder, rShoulder, lIndexBase, lIndexTip, rIndexBase, rIndexTip, lWrist, rWrist, hipsBone;
        bool bonesLooked;

        /// <summary>What the robots follow right now, for the HUD and the log.</summary>
        public string Source { get; private set; } = "";

        void Awake()
        {
            director = GetComponent<PerformanceDirector>();
            var cam = Camera.main;
            if (cam != null) head = cam.transform;
            // Directions are measured in the room (the Reachys face its +Z), not in the XR Origin, which PlayerAnchor turns.
            var place = GetComponentInParent<PlaceRig>();
            origin = place != null ? place.transform : (head != null && head.parent != null ? head.parent.parent : null);
            if (head != null && head.parent != null)
            {
                leftCtrl = head.parent.Find("Left Controller");
                rightCtrl = head.parent.Find("Right Controller");
            }
        }

        float logTimer;

        public void Begin(Who w)
        {
            Debug.Log($"Reachoreo: Follow me started ({w}); head={(head != null ? head.name : "none")}");
            who = w; active = true; haveSmooth = false; zeroed = false; bonesLooked = false;
            standHeight = GameSession.Calibrated && GameSession.Height > 1f ? GameSession.Height - 0.11f : (head != null ? head.position.y : 1.6f);
        }

        public void End() { active = false; }

        void Update()
        {
            if (!active || head == null || director == null || director.robots == null) return;
            var c = Measure();
            if (!haveSmooth) { smooth = c; haveSmooth = true; }
            float k = 1f - Mathf.Exp(-12f * Time.deltaTime);   // ~12 Hz low-pass: steady, still quick
            smooth = Lerp(smooth, c, k);
            var robots = director.robots;
            logTimer += Time.deltaTime;
            if (logTimer > 3f) { logTimer = 0f; Debug.Log($"Reachoreo: Follow me ({Source}; {raw}) -> head yaw {smooth.headYawDeg:0} pitch {smooth.headPitchDeg:0} roll {smooth.headRollDeg:0}, body {smooth.bodyYawRad * Mathf.Rad2Deg:0}, antennas L {smooth.antennaLeftRad:0.00} R {smooth.antennaRightRad:0.00}"); }
            // A real Reachy that's connected always follows you, whatever robot the setting names.
            var link = director.link;
            bool realA = link != null && ReachyLink.Enabled && link.a.connected, realB = link != null && ReachyLink.Enabled && link.b.connected;
            bool doA = who != Who.ReachyB || realA, doB = who != Who.ReachyA || realB;
            robots.externalA = doA; robots.externalB = doB;
            if (doA && robots.reachyA != null && robots.reachyA.isActiveAndEnabled) robots.reachyA.SetPose(smooth);
            if (doB && robots.reachyB != null && robots.reachyB.isActiveAndEnabled) robots.reachyB.SetPose(smooth);
        }

        void LookUpBones()
        {
            if (bonesLooked || !director.BodyTracked) return;
            lShoulder = director.Bone("FullBody_LeftShoulder") ?? director.Bone("FullBody_LeftArmUpper");
            rShoulder = director.Bone("FullBody_RightShoulder") ?? director.Bone("FullBody_RightArmUpper");
            lIndexBase = director.Bone("FullBody_LeftHandIndexMetacarpal"); lIndexTip = director.Bone("FullBody_LeftHandIndexTip");
            rIndexBase = director.Bone("FullBody_RightHandIndexMetacarpal"); rIndexTip = director.Bone("FullBody_RightHandIndexTip");
            lWrist = director.Bone("FullBody_LeftHandWrist"); rWrist = director.Bone("FullBody_RightHandWrist"); hipsBone = director.Bone("FullBody_Hips");
            bonesLooked = lShoulder != null && rShoulder != null;
        }

        SdkCommand Measure()
        {
            LookUpBones();
            Quaternion toRig = Quaternion.Inverse(origin != null ? origin.rotation : Quaternion.identity);
            Quaternion headRot = toRig * head.rotation;
            bool body = director.BodyTracked && bonesLooked;

            // Shoulder frame: right = left->right shoulder, forward = right x up (reachy-vr-quest TryComputeShoulderRotation).
            Quaternion shoulderRot;
            if (!body || !ShoulderRotation(toRig * lShoulder.position, toRig * rShoulder.position, out shoulderRot))
            {
                // No body: the body follows half your head turn.
                float hy = Mathf.DeltaAngle(0f, (headRot * Vector3.forward).Yaw());
                shoulderRot = Quaternion.Euler(0f, hy * 0.5f, 0f);
                body = false;
            }

            // Zero when you start, so the robot starts facing forward. Redo it once the shoulders show up.
            float shoulderYaw = (shoulderRot * Vector3.forward).Yaw();
            if (!zeroed || (body && !zeroFromShoulders)) { zeroYaw = shoulderYaw; zeroed = true; zeroFromShoulders = body; }
            Quaternion unzero = Quaternion.Euler(0f, -zeroYaw, 0f);
            shoulderRot = unzero * shoulderRot; headRot = unzero * headRot;

            // Body yaw: your shoulders' facing. Unity + yaw is to the right; the robot's + yaw is to its left.
            float bodyDeg = Mathf.Clamp(-Mathf.DeltaAngle(0f, (shoulderRot * Vector3.forward).Yaw()), -bodyYawLimitDeg, bodyYawLimitDeg);

            // Head: relative to the shoulders, in the robot's frame (x forward, y left, z up), then carried by the body yaw.
            Quaternion rel = Quaternion.Inverse(shoulderRot) * headRot;
            Matrix4x4 world = RobotYaw(bodyDeg * Mathf.Deg2Rad) * UnityToRobot(rel);
            // The daemon's head pose is R.from_euler("xyz", [roll, pitch, yaw]) = Rz(yaw) Ry(pitch) Rx(roll).
            float pitch = Mathf.Asin(Mathf.Clamp(-world[2, 0], -1f, 1f)) * Mathf.Rad2Deg;
            float roll = Mathf.Atan2(world[2, 1], world[2, 2]) * Mathf.Rad2Deg;
            float yaw = Mathf.Atan2(world[1, 0], world[0, 0]) * Mathf.Rad2Deg;

            // Antennas: each hand's tilt sideways, against your head's left-right axis (reachy-vr-quest).
            // Tilting a hand outward swings that antenna out; fingers straight up or down keep it upright.
            Vector3 headRight = head.right;
            float AntennaOut(Vector3? dir, float outward)
            {
                if (!dir.HasValue || dir.Value.sqrMagnitude < 1e-6f) return 0f;
                float tilt = Mathf.Asin(Mathf.Clamp(Vector3.Dot(dir.Value.normalized, headRight * outward), -1f, 1f)) * Mathf.Rad2Deg;
                return Mathf.Clamp(tilt / handTiltRangeDeg, -1f, 1f) * antennaMaxRad;
            }
            Vector3? lDir = HandDirection(true, body), rDir = HandDirection(false, body);
            // Hand height: down by your hips the antenna hangs down (the sleep pose), at chest height and above it
            // stands up and follows the hand's tilt.
            float shoulderY = body ? (lShoulder.position.y + rShoulder.position.y) * 0.5f : head.position.y - 0.25f;
            float hipY = body && hipsBone != null ? hipsBone.position.y : head.position.y - 0.8f;
            float Up(Vector3? hand) => !antennasDroopWithHands || !hand.HasValue ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(hipY + 0.05f, shoulderY - 0.2f, hand.Value.y));
            float upL = Up(HandPosition(true, body)), upR = Up(HandPosition(false, body));
            Vector3 he = headRot.eulerAngles;
            raw = $"you: head {Mathf.DeltaAngle(0, he.y):0}/{Mathf.DeltaAngle(0, he.x):0}/{Mathf.DeltaAngle(0, he.z):0}, shoulders {Mathf.DeltaAngle(0, (shoulderRot * Vector3.forward).Yaw()):0}, zero {zeroYaw:0}, eyes {head.position.y:0.00} m";
            Source = body ? "your body" : (lDir.HasValue || rDir.HasValue ? "headset and controllers" : "headset");

            // Keep the head inside what the Stewart platform can reach: the daemon rejects a pose it can't solve
            // ("IK error ... head pose not achievable") and the robot then doesn't move at all. Nod and tilt share
            // one budget, and the head rises or sinks less while it's tilted.
            float tilt = Mathf.Sqrt(pitch * pitch + roll * roll);
            float k = tilt > maxTiltDeg ? maxTiltDeg / tilt : 1f;
            pitch *= k; roll *= k;
            float zMm = Mathf.Clamp((head.position.y - standHeight) * 40f, -maxZmm, maxZmm) * (1f - 0.6f * Mathf.Min(tilt, maxTiltDeg) / maxTiltDeg);

            return new SdkCommand
            {
                bodyYawRad = bodyDeg * Mathf.Deg2Rad,
                headYawDeg = bodyDeg + Mathf.Clamp(Mathf.DeltaAngle(bodyDeg, yaw), -maxHeadTurnDeg, maxHeadTurnDeg),
                headPitchDeg = pitch,
                headRollDeg = roll,
                headZmm = zMm,
                // On the robot, + right / - left is "out"; hanging down (sleep) is right -3.05, left +3.05.
                antennaRightRad = Mathf.Lerp(-antennaDownRad, AntennaOut(rDir, 1f), upR),
                antennaLeftRad = Mathf.Lerp(antennaDownRad, -AntennaOut(lDir, -1f), upL),
            };
        }

        /// <summary>Where the hand is (body tracking), else where the controller is.</summary>
        Vector3? HandPosition(bool left, bool body)
        {
            var w = left ? lWrist : rWrist;
            if (body && w != null) return w.position;
            var ctrl = left ? leftCtrl : rightCtrl;
            if (ctrl != null && ctrl.gameObject.activeInHierarchy) return ctrl.position;
            return null;
        }

        /// <summary>Where the index finger points (body tracking), else where the controller points.</summary>
        Vector3? HandDirection(bool left, bool body)
        {
            if (body)
            {
                Transform a = left ? lIndexBase : rIndexBase, b = left ? lIndexTip : rIndexTip;
                if (a != null && b != null) return b.position - a.position;
            }
            var ctrl = left ? leftCtrl : rightCtrl;
            if (ctrl != null && ctrl.gameObject.activeInHierarchy) return ctrl.forward;
            return null;
        }

        static bool ShoulderRotation(Vector3 l, Vector3 r, out Quaternion rot)
        {
            rot = Quaternion.identity;
            Vector3 right = r - l; right.y = 0f;            // keep it level: the robot's body only turns
            if (right.sqrMagnitude < 1e-4f) return false;
            right.Normalize();
            Vector3 forward = Vector3.Cross(right, Vector3.up);
            if (forward.sqrMagnitude < 1e-6f) return false;
            rot = Quaternion.LookRotation(forward.normalized, Vector3.up);
            return true;
        }

        // Unity (x right, y up, z forward; left-handed) -> robot (x forward, y left, z up; right-handed).
        static readonly Matrix4x4 U2R = new Matrix4x4(
            new Vector4(0f, -1f, 0f, 0f), new Vector4(0f, 0f, 1f, 0f), new Vector4(1f, 0f, 0f, 0f), new Vector4(0f, 0f, 0f, 1f));

        static Matrix4x4 UnityToRobot(Quaternion q) => U2R * Matrix4x4.Rotate(q) * U2R.transpose;

        static Matrix4x4 RobotYaw(float rad)
        {
            float c = Mathf.Cos(rad), s = Mathf.Sin(rad);
            var m = Matrix4x4.identity; m[0, 0] = c; m[0, 1] = -s; m[1, 0] = s; m[1, 1] = c;
            return m;
        }

        static SdkCommand Lerp(SdkCommand a, SdkCommand b, float k) => new SdkCommand
        {
            headRollDeg = Mathf.Lerp(a.headRollDeg, b.headRollDeg, k), headPitchDeg = Mathf.Lerp(a.headPitchDeg, b.headPitchDeg, k),
            headYawDeg = Mathf.Lerp(a.headYawDeg, b.headYawDeg, k), headZmm = Mathf.Lerp(a.headZmm, b.headZmm, k),
            bodyYawRad = Mathf.Lerp(a.bodyYawRad, b.bodyYawRad, k),
            antennaRightRad = Mathf.Lerp(a.antennaRightRad, b.antennaRightRad, k), antennaLeftRad = Mathf.Lerp(a.antennaLeftRad, b.antennaLeftRad, k),
        };
    }

    static class YawExt
    {
        /// <summary>Compass heading of a direction in degrees (0 = +z, + = to the right).</summary>
        public static float Yaw(this Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
    }
}
