using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// One Hello Robot Stretch 3 (Robots/Stretch/stretch3.glb, built from the official URDF by
    /// Tools/build_stretch_glb.py). Driven in the same units as the real robot's stretch_body API:
    /// lift and arm in metres, wrist and head in radians, the base by its two wheels.
    ///
    /// You set goals; every joint moves toward its goal with the real robot's joint range, top speed and
    /// acceleration (stretch_body robot_params_SE3.py motion profiles), so a move that is too fast for the
    /// real Stretch is too fast here too. The base is a differential drive: it can only roll forward/back
    /// and turn, never slide sideways, and each wheel is held to its own speed and acceleration.
    ///
    /// Put this on an empty object at the robot's spot; the glb goes in as a child. The robot faces +Z.
    /// </summary>
    public class StretchRig : MonoBehaviour
    {
        public enum Profile { Default, Fast, Max }

        [Tooltip("The imported stretch3.glb instance (a child of this object).")]
        public Transform model;

        [Tooltip("stretch_body motion profile used as the speed limit. Max is the real robot's ceiling.")]
        public Profile profile = Profile.Fast;

        [Header("Goals (stretch_body units), used when 'Drive From Inspector' is on")]
        public bool driveFromInspector;
        [Range(0f, 1.1f)] public float liftM = 0.6f;
        [Range(0f, 0.52f)] public float armM = 0.1f;
        [Range(-1.75f, 4.0f)] public float wristYawRad;
        [Range(-1.57f, 0.56f)] public float wristPitchRad;
        [Range(-3.14f, 3.14f)] public float wristRollRad;
        [Range(-0.1f, 1f)] public float gripper = 0.3f;
        [Range(-3.9f, 1.5f)] public float headPanRad;
        [Range(-1.53f, 0.79f)] public float headTiltRad;
        [Tooltip("Base goal in this object's space: metres forward, metres left, heading (rad, + = turned left).")]
        public Vector3 baseGoal;

        // Wheels (URDF): radius = wheel joint height, track = distance between the wheels.
        public const float WheelRadius = 0.0508f;
        public const float WheelTrack = 0.3407f;

        /// <summary>A joint's range and motion profile (Default, Fast, Max), from stretch_body.</summary>
        public struct Limits
        {
            public float lo, hi;
            public Vector3 vel, acc;         // x = Default, y = Fast, z = Max
            public float Vel(Profile p) => p == Profile.Default ? vel.x : p == Profile.Fast ? vel.y : vel.z;
            public float Acc(Profile p) => p == Profile.Default ? acc.x : p == Profile.Fast ? acc.y : acc.z;
        }

        // Ranges: URDF stretch_description_SE3_eoa_wrist_dw3_tool_sg3. Speeds: robot_params_SE3.py.
        public static readonly Limits Lift       = new Limits { lo = 0f,    hi = 1.1f,  vel = new Vector3(0.11f, 0.13f, 0.15f), acc = new Vector3(0.2f, 0.25f, 0.3f) };
        public static readonly Limits Arm        = new Limits { lo = 0f,    hi = 0.52f, vel = new Vector3(0.14f, 0.3f, 0.4f),   acc = new Vector3(0.14f, 0.3f, 0.4f) };
        public static readonly Limits WristYaw   = new Limits { lo = -1.75f, hi = 4.0f, vel = new Vector3(2f, 2.5f, 6f),        acc = new Vector3(3f, 5f, 10f) };
        public static readonly Limits WristPitch = new Limits { lo = -1.57f, hi = 0.56f, vel = new Vector3(2f, 2f, 3f),         acc = new Vector3(6f, 8f, 10f) };
        public static readonly Limits WristRoll  = new Limits { lo = -3.14f, hi = 3.14f, vel = new Vector3(2f, 3f, 4.5f),       acc = new Vector3(8f, 10f, 12f) };
        public static readonly Limits HeadPan    = new Limits { lo = -3.9f, hi = 1.5f,  vel = new Vector3(3f, 5f, 7f),          acc = new Vector3(8f, 10f, 14f) };
        public static readonly Limits HeadTilt   = new Limits { lo = -1.53f, hi = 0.79f, vel = new Vector3(3f, 5f, 7f),         acc = new Vector3(8f, 10f, 14f) };
        /// <summary>Gripper as aperture: 0 = closed, 1 = fully open (90 mm), below 0 = squeezing.
        /// The URDF fixes the fingers, so the finger swing (FingerOpenRad) and speed are estimates.</summary>
        public static readonly Limits Gripper    = new Limits { lo = -0.1f, hi = 1f,    vel = new Vector3(2f, 3f, 4f),          acc = new Vector3(10f, 15f, 20f) };
        /// <summary>Each wheel's rim speed (m/s) and acceleration.</summary>
        public static readonly Limits Wheel      = new Limits { lo = -1f,   hi = 1f,    vel = new Vector3(0.12f, 0.25f, 0.3f),  acc = new Vector3(0.12f, 0.25f, 0.3f) };
        const float FingerOpenRad = 0.55f;   // estimate

        /// <summary>One moving joint: a glb node turned or slid about its URDF axis.</summary>
        class Joint
        {
            public Transform node;
            public Vector3 axis;             // Unity local axis (URDF axis mirrored by glTFast)
            public bool prismatic;
            public float sign = 1f;
            public Vector3 restPos;
            public Quaternion restRot;
            public float x, v;               // current value and speed

            public void Apply(float value)
            {
                if (node == null) return;
                value *= sign;
                if (prismatic) node.localPosition = restPos + restRot * (axis * value);
                else node.localRotation = restRot * Quaternion.AngleAxis(-value * Mathf.Rad2Deg, axis);  // mirror flips the turn
            }
        }

        Joint lift, wristYaw, wristPitch, wristRoll, headPan, headTilt, fingerL, fingerR, wheelL, wheelR;
        readonly Joint[] arm = new Joint[4];
        float armX, armV, gripX, gripV;
        float wheelVL, wheelVR, wheelAngL, wheelAngR;
        Vector3 basePose;                    // x = metres forward, y = metres left, z = heading rad, in this object's space
        Vector3 modelRestPos;
        Quaternion modelRestRot = Quaternion.identity;
        bool ready;

        // Goals (what the next frame moves toward).
        float gLift, gArm, gYaw, gPitch, gRoll, gGrip, gPan, gTilt;
        Vector3 gBase;
        bool baseByVelocity;
        float cmdV, cmdW;

        public bool IsReady => ready;
        public Vector3 BasePose => basePose;
        public float LiftM => lift?.x ?? 0f;
        public float ArmM => armX;
        /// <summary>The head camera link, for "look at" use.</summary>
        public Transform Head => headTilt?.node;

        void Awake() { Setup(); }

        public void Setup()
        {
            if (ready) return;
            if (model == null && transform.childCount > 0) model = transform.GetChild(0);
            if (model == null) { Debug.LogError($"{name}: StretchRig has no model"); return; }
            modelRestPos = model.localPosition;
            modelRestRot = model.localRotation;
            lift = Make("link_lift", new Vector3(0, 0, 1), true);
            arm[0] = Make("link_arm_l3", new Vector3(0, 0, 1), true);
            arm[1] = Make("link_arm_l2", new Vector3(0, 0, 1), true);
            arm[2] = Make("link_arm_l1", new Vector3(0, 0, 1), true);
            arm[3] = Make("link_arm_l0", new Vector3(0, 0, 1), true);
            wristYaw = Make("link_wrist_yaw", new Vector3(0, 0, -1), false);
            wristPitch = Make("link_wrist_pitch", new Vector3(0, 0, -1), false);
            wristRoll = Make("link_wrist_roll", new Vector3(0, 0, 1), false);
            headPan = Make("link_head_pan", new Vector3(0, 0, 1), false);
            headTilt = Make("link_head_tilt", new Vector3(0, 0, 1), false);
            fingerR = Make("link_gripper_finger_right", new Vector3(0, 0, 1), false);
            fingerL = Make("link_gripper_finger_left", new Vector3(0, 0, -1), false);
            wheelL = Make("link_left_wheel", new Vector3(0, 0, 1), false);
            wheelR = Make("link_right_wheel", new Vector3(0, 0, 1), false);
            if (lift == null || arm[3] == null || headTilt == null || wristRoll == null)
            {
                Debug.LogError($"{name}: Stretch links missing from the model (expected URDF link names)");
                return;
            }
            ready = true;
            SetGoals(liftM, armM, wristYawRad, wristPitchRad, wristRollRad, gripper, headPanRad, headTiltRad);
            SnapToGoals();
        }

        Joint Make(string link, Vector3 urdfAxis, bool prismatic)
        {
            Transform t = null;
            foreach (var c in model.GetComponentsInChildren<Transform>(true))
                if (c.name == link) { t = c; break; }
            if (t == null) return null;
            return new Joint
            {
                node = t, prismatic = prismatic,
                axis = new Vector3(-urdfAxis.x, urdfAxis.y, urdfAxis.z),    // glTF (right-handed) -> Unity mirrors X
                restPos = t.localPosition, restRot = t.localRotation,
            };
        }

        // ---------------------------------------------------------------- goals

        /// <summary>Set every arm/head goal at once (stretch_body units). Values outside the real range are clamped.</summary>
        public void SetGoals(float liftM, float armM, float wristYaw, float wristPitch, float wristRoll,
                             float gripper, float headPan, float headTilt)
        {
            gLift = Mathf.Clamp(liftM, Lift.lo, Lift.hi);
            gArm = Mathf.Clamp(armM, Arm.lo, Arm.hi);
            gYaw = Mathf.Clamp(wristYaw, WristYaw.lo, WristYaw.hi);
            gPitch = Mathf.Clamp(wristPitch, WristPitch.lo, WristPitch.hi);
            gRoll = Mathf.Clamp(wristRoll, WristRoll.lo, WristRoll.hi);
            gGrip = Mathf.Clamp(gripper, Gripper.lo, Gripper.hi);
            gPan = Mathf.Clamp(headPan, HeadPan.lo, HeadPan.hi);
            gTilt = Mathf.Clamp(headTilt, HeadTilt.lo, HeadTilt.hi);
        }

        /// <summary>Drive the base to a pose in this object's space (metres forward, metres left, heading rad).
        /// It turns toward the spot, rolls there (forward or backward, whichever turns less), then turns to the heading.</summary>
        public void SetBaseGoal(float forwardM, float leftM, float headingRad)
        {
            gBase = new Vector3(forwardM, leftM, headingRad);
            baseByVelocity = false;
        }

        /// <summary>Drive the base by speed: v (m/s, + = forward) and w (rad/s, + = turn left), like stretch_body's
        /// base.set_velocity. Held to the wheels' limits.</summary>
        public void SetBaseVelocity(float v, float w)
        {
            cmdV = v; cmdW = w;
            baseByVelocity = true;
        }

        /// <summary>Jump straight to the goals (no motion): for setup and when the game teleports the robot.</summary>
        public void SnapToGoals()
        {
            lift.x = gLift; lift.v = 0; armX = gArm; armV = 0;
            wristYaw.x = gYaw; wristPitch.x = gPitch; wristRoll.x = gRoll; headPan.x = gPan; headTilt.x = gTilt;
            wristYaw.v = wristPitch.v = wristRoll.v = headPan.v = headTilt.v = 0;
            gripX = gGrip; gripV = 0;
            basePose = baseByVelocity ? basePose : gBase; wheelVL = wheelVR = 0;
            ApplyAll();
        }

        // ---------------------------------------------------------------- motion

        void Update()
        {
            if (!ready) return;
            if (driveFromInspector)
            {
                SetGoals(liftM, armM, wristYawRad, wristPitchRad, wristRollRad, gripper, headPanRad, headTiltRad);
                SetBaseGoal(baseGoal.x, baseGoal.y, baseGoal.z);
            }
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Track(ref lift.x, ref lift.v, gLift, Lift, dt);
            Track(ref armX, ref armV, gArm, Arm, dt);
            Track(ref wristYaw.x, ref wristYaw.v, gYaw, WristYaw, dt);
            Track(ref wristPitch.x, ref wristPitch.v, gPitch, WristPitch, dt);
            Track(ref wristRoll.x, ref wristRoll.v, gRoll, WristRoll, dt);
            Track(ref headPan.x, ref headPan.v, gPan, HeadPan, dt);
            Track(ref headTilt.x, ref headTilt.v, gTilt, HeadTilt, dt);
            Track(ref gripX, ref gripV, gGrip, Gripper, dt);
            DriveBase(dt);
            ApplyAll();
        }

        /// <summary>Trapezoidal motion toward a goal: speed up at the joint's acceleration, cruise at its top speed,
        /// and brake in time to stop on the goal, like the real robot's motion profile.</summary>
        void Track(ref float x, ref float v, float goal, Limits l, float dt)
        {
            float vmax = l.Vel(profile), amax = l.Acc(profile);
            float d = goal - x;
            float vWant = Mathf.Sign(d) * Mathf.Min(vmax, Mathf.Sqrt(2f * amax * Mathf.Abs(d)));
            v = Mathf.MoveTowards(v, vWant, amax * dt);
            float step = v * dt;
            if (Mathf.Abs(step) >= Mathf.Abs(d) && Mathf.Sign(step) == Mathf.Sign(d)) { x = goal; v = 0f; }
            else x += step;
            if (x <= l.lo) { x = l.lo; if (v < 0) v = 0; }
            if (x >= l.hi) { x = l.hi; if (v > 0) v = 0; }
        }

        void DriveBase(float dt)
        {
            float vmax = Wheel.Vel(profile), amax = Wheel.Acc(profile);
            float v, w;
            if (baseByVelocity) { v = cmdV; w = cmdW; }
            else BaseController(vmax, amax, out v, out w);

            // Wheel rim speeds for this (v, w), scaled together so neither wheel is over its top speed.
            float wantL = v - w * WheelTrack * 0.5f, wantR = v + w * WheelTrack * 0.5f;
            float over = Mathf.Max(1f, Mathf.Max(Mathf.Abs(wantL), Mathf.Abs(wantR)) / vmax);
            wantL /= over; wantR /= over;
            wheelVL = Mathf.MoveTowards(wheelVL, wantL, amax * dt);
            wheelVR = Mathf.MoveTowards(wheelVR, wantR, amax * dt);

            // Odometry from what the wheels actually did.
            float vv = 0.5f * (wheelVL + wheelVR), ww = (wheelVR - wheelVL) / WheelTrack;
            float h = basePose.z + 0.5f * ww * dt;
            basePose.x += vv * Mathf.Cos(h) * dt;
            basePose.y += vv * Mathf.Sin(h) * dt;
            basePose.z += ww * dt;
            wheelAngL += wheelVL * dt / WheelRadius;
            wheelAngR += wheelVR * dt / WheelRadius;
        }

        /// <summary>Turn toward the goal, roll to it, turn to the final heading. Speeds are chosen so the robot can
        /// still brake to a stop on the goal with the wheels' acceleration.</summary>
        void BaseController(float vmax, float amax, out float v, out float w)
        {
            Vector2 to = new Vector2(gBase.x - basePose.x, gBase.y - basePose.y);
            float dist = to.magnitude;
            float wmax = 2f * vmax / WheelTrack, amaxW = 2f * amax / WheelTrack;   // spinning in place
            v = 0f;
            if (dist > 0.02f)
            {
                float bearing = Mathf.Atan2(to.y, to.x);
                float err = Wrap(bearing - basePose.z);
                float dir = 1f;
                if (Mathf.Abs(err) > Mathf.PI * 0.5f) { err = Wrap(err + Mathf.PI); dir = -1f; }   // back up instead
                w = Brake(err, wmax, amaxW);
                if (Mathf.Abs(err) < 0.35f) v = dir * Brake(dist, vmax, amax) * Mathf.Cos(err);
            }
            else w = Brake(Wrap(gBase.z - basePose.z), wmax, amaxW);
        }

        static float Brake(float error, float vmax, float amax) =>
            Mathf.Sign(error) * Mathf.Min(vmax, Mathf.Sqrt(2f * amax * Mathf.Abs(error)) * 0.9f);

        static float Wrap(float a) { while (a > Mathf.PI) a -= 2f * Mathf.PI; while (a < -Mathf.PI) a += 2f * Mathf.PI; return a; }

        void ApplyAll()
        {
            lift.Apply(lift.x);
            float each = armX / 4f;                      // the four telescoping sections share the extension
            foreach (var j in arm) j?.Apply(each);
            wristYaw.Apply(wristYaw.x);
            wristPitch.Apply(wristPitch.x);
            wristRoll.Apply(wristRoll.x);
            headPan.Apply(headPan.x);
            headTilt.Apply(headTilt.x);
            fingerL?.Apply(gripX * FingerOpenRad);
            fingerR?.Apply(gripX * FingerOpenRad);
            wheelL?.Apply(wheelAngL);
            wheelR?.Apply(wheelAngR);
            // Robot frame (x forward, y left) -> this object's space (+Z forward, -X left); + heading turns left.
            // (glTFast puts the glb's Z-up -> Y-up turn on the model's own root, so the base pose goes on top of it.)
            var turn = Quaternion.Euler(0f, -basePose.z * Mathf.Rad2Deg, 0f);
            model.localPosition = new Vector3(-basePose.y, 0f, basePose.x) + turn * modelRestPos;
            model.localRotation = turn * modelRestRot;
        }

        void OnDrawGizmosSelected()
        {
            if (!ready || baseByVelocity) return;
            Gizmos.color = new Color(0.2f, 0.8f, 1f);
            Vector3 g = transform.TransformPoint(new Vector3(-gBase.y, 0.01f, gBase.x));
            Gizmos.DrawWireSphere(g, 0.05f);
            Gizmos.DrawLine(g, g + transform.TransformDirection(new Vector3(-Mathf.Sin(gBase.z), 0, Mathf.Cos(gBase.z))) * 0.3f);
        }
    }
}
