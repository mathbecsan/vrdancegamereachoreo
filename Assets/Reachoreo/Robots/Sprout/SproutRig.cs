using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// Fauna Robotics' Sprout (Robots/Sprout/sprout.glb, rigid links on a joint tree built by
    /// Tools/build_sprout_glb.py), moved joint by joint the way the real robot moves: each joint turns only about
    /// its own axes, within a range, and no faster than a top speed and acceleration.
    ///
    /// Joint layout is Fauna's: 2 DoF neck, 6 DoF arms (shoulder pitch, roll, yaw; elbow; wrist yaw, pitch) with a
    /// 1 DoF gripper, 5 DoF legs (hip yaw, roll, pitch; knee; ankle pitch), one waist joint (2 eyebrows make 29).
    /// Fauna doesn't publish joint ranges or speeds (they ship with the SDK), so the ranges and speeds here are
    /// estimates for a 1.07 m, 22.7 kg robot and are marked as such.
    ///
    /// Feet stay on the floor: after posing the legs, the pelvis is moved down so the lower foot rests on the
    /// ground (bend both knees and Sprout squats; lift one knee and it stands on the other leg).
    ///
    /// Angles are in radians with a meaning that is the same on both sides:
    ///   neck yaw + = look to its left, neck pitch + = nod down, waist + = bow forward,
    ///   shoulder pitch + = arm forward/up, shoulder roll + = arm out to the side, shoulder yaw + = turn arm inward,
    ///   elbow + = bend, wrist pitch + = hand up, hip pitch + = leg forward, hip roll + = leg out,
    ///   hip yaw + = toes out, knee + = bend, ankle + = toes up.
    /// Put this on an empty object; the glb goes in as a child. Sprout faces +Z.
    /// </summary>
    public class SproutRig : MonoBehaviour
    {
        public enum J
        {
            NeckYaw, NeckPitch, Waist,
            LShoulderPitch, LShoulderRoll, LShoulderYaw, LElbow, LWristYaw, LWristPitch, LGripper,
            RShoulderPitch, RShoulderRoll, RShoulderYaw, RElbow, RWristYaw, RWristPitch, RGripper,
            LHipYaw, LHipRoll, LHipPitch, LKnee, LAnkle,
            RHipYaw, RHipRoll, RHipPitch, RKnee, RAnkle,
        }
        public const int Count = 27;

        public Transform model;
        [Tooltip("Pelvis turn about the vertical (radians, + = to its left); the feet stay put.")]
        public float pelvisYawGoal;

        // Estimated ranges (radians) and one speed/acceleration for all joints (not published by Fauna).
        public static readonly Vector2[] Range =
        {
            new(-1.3f, 1.3f), new(-0.6f, 0.5f), new(-0.3f, 0.6f),
            new(-1.0f, 3.0f), new(-0.2f, 2.8f), new(-1.3f, 1.3f), new(0f, 2.4f), new(-1.5f, 1.5f), new(-1.0f, 1.0f), new(0f, 1f),
            new(-1.0f, 3.0f), new(-0.2f, 2.8f), new(-1.3f, 1.3f), new(0f, 2.4f), new(-1.5f, 1.5f), new(-1.0f, 1.0f), new(0f, 1f),
            new(-0.4f, 0.6f), new(-0.25f, 0.6f), new(-0.6f, 1.8f), new(0f, 2.2f), new(-0.7f, 0.7f),
            new(-0.4f, 0.6f), new(-0.25f, 0.6f), new(-0.6f, 1.8f), new(0f, 2.2f), new(-0.7f, 0.7f),
        };
        public const float MaxSpeed = 5f, MaxAccel = 25f;     // rad/s, rad/s²: estimates

        readonly float[] goal = new float[Count], q = new float[Count], qd = new float[Count];
        Transform pelvis, torso, head, uaL, faL, hdL, uaR, faR, hdR, thL, shL, ftL, thR, shR, ftR;
        Quaternion[] rest; Transform[] links;
        Vector3 pelvisRest; float ankleRestY, pelvisYaw, pelvisYawVel;
        bool ready;

        public bool IsReady => ready;
        public float Get(J j) => q[(int)j];
        public void SetGoal(J j, float v) { var r = Range[(int)j]; goal[(int)j] = Mathf.Clamp(v, r.x, r.y); }
        public void SnapToGoals() { for (int i = 0; i < Count; i++) { q[i] = goal[i]; qd[i] = 0f; } pelvisYaw = pelvisYawGoal; Apply(); }

        void Awake() { Setup(); }

        public void Setup()
        {
            if (ready) return;
            if (model == null && transform.childCount > 0) model = transform.GetChild(0);
            if (model == null) { Debug.LogError($"{name}: SproutRig has no model"); return; }
            pelvis = F("pelvis"); torso = F("torso"); head = F("head");
            uaL = F("upperarm_l"); faL = F("forearm_l"); hdL = F("hand_l");
            uaR = F("upperarm_r"); faR = F("forearm_r"); hdR = F("hand_r");
            thL = F("thigh_l"); shL = F("shin_l"); ftL = F("foot_l");
            thR = F("thigh_r"); shR = F("shin_r"); ftR = F("foot_r");
            links = new[] { pelvis, torso, head, uaL, faL, hdL, uaR, faR, hdR, thL, shL, ftL, thR, shR, ftR };
            foreach (var l in links) if (l == null) { Debug.LogError($"{name}: Sprout links missing"); return; }
            rest = new Quaternion[links.Length];
            for (int i = 0; i < links.Length; i++) rest[i] = links[i].localRotation;
            pelvisRest = pelvis.localPosition;
            ankleRestY = Mathf.Min(model.InverseTransformPoint(ftL.position).y, model.InverseTransformPoint(ftR.position).y);
            ready = true;
            Apply();
        }

        Transform F(string n) { foreach (var t in model.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t; return null; }

        void Update()
        {
            if (!ready) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            for (int i = 0; i < Count; i++) Track(ref q[i], ref qd[i], goal[i], Range[i], dt);
            float py = pelvisYaw; Track(ref py, ref pelvisYawVel, pelvisYawGoal, new Vector2(-0.6f, 0.6f), dt); pelvisYaw = py;
            Apply();
        }

        /// <summary>Trapezoidal motion to the goal: accelerate, cruise at the top speed, brake to stop on it.</summary>
        static void Track(ref float x, ref float v, float g, Vector2 range, float dt)
        {
            float d = g - x;
            float want = Mathf.Sign(d) * Mathf.Min(MaxSpeed, Mathf.Sqrt(2f * MaxAccel * Mathf.Abs(d)));
            v = Mathf.MoveTowards(v, want, MaxAccel * dt);
            float step = v * dt;
            if (Mathf.Abs(step) >= Mathf.Abs(d) && Mathf.Sign(step) == Mathf.Sign(d)) { x = g; v = 0f; } else x += step;
            x = Mathf.Clamp(x, range.x, range.y);
        }

        // glTF is right-handed and glTFast mirrors X for Unity: a turn about X keeps its sign, about Y or Z flips.
        static Quaternion X(float a) => Quaternion.AngleAxis(a * Mathf.Rad2Deg, Vector3.right);
        static Quaternion Y(float a) => Quaternion.AngleAxis(-a * Mathf.Rad2Deg, Vector3.up);
        static Quaternion Z(float a) => Quaternion.AngleAxis(-a * Mathf.Rad2Deg, Vector3.forward);

        void Apply()
        {
            float Q(J j) => q[(int)j];
            // pelvis turn; the hips turn the other way so the feet stay where they are
            pelvis.localRotation = rest[0] * Y(pelvisYaw);
            torso.localRotation = rest[1] * X(Q(J.Waist));
            head.localRotation = rest[2] * Y(Q(J.NeckYaw)) * X(Q(J.NeckPitch));
            // left side is +X in glTF; the right side mirrors roll and yaw
            uaL.localRotation = rest[3] * X(-Q(J.LShoulderPitch)) * Z(Q(J.LShoulderRoll)) * Y(-Q(J.LShoulderYaw));
            faL.localRotation = rest[4] * X(-Q(J.LElbow));
            hdL.localRotation = rest[5] * Y(-Q(J.LWristYaw)) * X(-Q(J.LWristPitch));
            uaR.localRotation = rest[6] * X(-Q(J.RShoulderPitch)) * Z(-Q(J.RShoulderRoll)) * Y(Q(J.RShoulderYaw));
            faR.localRotation = rest[7] * X(-Q(J.RElbow));
            hdR.localRotation = rest[8] * Y(Q(J.RWristYaw)) * X(-Q(J.RWristPitch));
            thL.localRotation = rest[9] * Y(Q(J.LHipYaw) - pelvisYaw) * Z(Q(J.LHipRoll)) * X(-Q(J.LHipPitch));
            shL.localRotation = rest[10] * X(Q(J.LKnee));
            ftL.localRotation = rest[11] * X(-Q(J.LAnkle));
            thR.localRotation = rest[12] * Y(-Q(J.RHipYaw) - pelvisYaw) * Z(-Q(J.RHipRoll)) * X(-Q(J.RHipPitch));
            shR.localRotation = rest[13] * X(Q(J.RKnee));
            ftR.localRotation = rest[14] * X(-Q(J.RAnkle));
            // keep the lower foot on the floor
            pelvis.localPosition = pelvisRest;
            float low = Mathf.Min(model.InverseTransformPoint(ftL.position).y, model.InverseTransformPoint(ftR.position).y);
            pelvis.localPosition = pelvisRest + Vector3.up * (ankleRestY - low);
        }
    }
}
