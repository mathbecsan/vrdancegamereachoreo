using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// A stylized Mirokai (Enchanted Tools' character robot; Robots/Companions/Mirokai/mirokai.glb, rigid links built
    /// by Tools/build_mirokai_glb.py), moved joint by joint: each joint turns only about its own axis, within a range,
    /// no faster than a top speed and acceleration.
    ///
    /// Mirokai balances on a ball instead of legs, so its body leans about the ball's centre (forward, back, to the
    /// sides) and turns on the ball. On top: a 3 DoF neck, two ears, and arms with shoulder pitch and roll, an elbow
    /// and a wrist. Enchanted Tools doesn't publish joint ranges or speeds, so these are estimates.
    ///
    /// Angles are radians, with the same meaning on both sides:
    ///   turn + = to its left, lean + = forward, lean roll + = to its left,
    ///   neck yaw + = look to its left, neck pitch + = nod down, neck roll + = tilt to its left,
    ///   ear + = flop out, shoulder pitch + = arm forward/up, shoulder roll + = arm out, elbow + = bend, wrist + = hand up.
    /// Put this on an empty object; the glb goes in as a child. Mirokai faces +Z.
    /// </summary>
    public class MirokaiRig : MonoBehaviour
    {
        public enum J
        {
            Turn, Lean, LeanRoll, NeckYaw, NeckPitch, NeckRoll, LEar, REar,
            LShoulderPitch, LShoulderRoll, LElbow, LWrist,
            RShoulderPitch, RShoulderRoll, RElbow, RWrist,
        }
        public const int Count = 16;

        public Transform model;

        public static readonly Vector2[] Range =
        {
            new(-1.0f, 1.0f), new(-0.1f, 0.12f), new(-0.1f, 0.1f), new(-1.2f, 1.2f), new(-0.4f, 0.5f), new(-0.35f, 0.35f), new(-0.4f, 0.9f), new(-0.4f, 0.9f),
            new(-0.8f, 3.0f), new(-0.1f, 2.6f), new(0f, 2.2f), new(-1.0f, 1.0f),
            new(-0.8f, 3.0f), new(-0.1f, 2.6f), new(0f, 2.2f), new(-1.0f, 1.0f),
        };
        // The body leans slowly (it must keep its balance on the ball); arms, neck and ears are quick.
        public const float MaxSpeed = 5f, MaxAccel = 25f, LeanSpeed = 0.8f, LeanAccel = 4f;

        readonly float[] goal = new float[Count], q = new float[Count], qd = new float[Count];
        Transform ball, body, head, earL, earR, uaL, faL, hdL, uaR, faR, hdR;
        Quaternion[] rest; Transform[] links;
        bool ready;

        public bool IsReady => ready;
        public float Get(J j) => q[(int)j];
        public void SetGoal(J j, float v) { var r = Range[(int)j]; goal[(int)j] = Mathf.Clamp(v, r.x, r.y); }
        public void SnapToGoals() { for (int i = 0; i < Count; i++) { q[i] = goal[i]; qd[i] = 0f; } Apply(); }

        void Awake() { Setup(); }

        public void Setup()
        {
            if (ready) return;
            if (model == null && transform.childCount > 0) model = transform.GetChild(0);
            if (model == null) { Debug.LogError($"{name}: MirokaiRig has no model"); return; }
            ball = F("ball"); body = F("body"); head = F("head"); earL = F("ear_l"); earR = F("ear_r");
            uaL = F("upperarm_l"); faL = F("forearm_l"); hdL = F("hand_l");
            uaR = F("upperarm_r"); faR = F("forearm_r"); hdR = F("hand_r");
            links = new[] { ball, body, head, earL, earR, uaL, faL, hdL, uaR, faR, hdR };
            foreach (var l in links) if (l == null) { Debug.LogError($"{name}: Mirokai links missing"); return; }
            rest = new Quaternion[links.Length];
            for (int i = 0; i < links.Length; i++) rest[i] = links[i].localRotation;
            ready = true;
            Apply();
        }

        Transform F(string n) { foreach (var t in model.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t; return null; }

        void Update()
        {
            if (!ready) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            for (int i = 0; i < Count; i++)
            {
                bool lean = i == (int)J.Lean || i == (int)J.LeanRoll;
                Track(ref q[i], ref qd[i], goal[i], Range[i], dt, lean ? LeanSpeed : MaxSpeed, lean ? LeanAccel : MaxAccel);
            }
            Apply();
        }

        /// <summary>Trapezoidal motion to the goal: accelerate, cruise at the top speed, brake to stop on it.</summary>
        static void Track(ref float x, ref float v, float g, Vector2 range, float dt, float vmax, float amax)
        {
            float d = g - x;
            float want = Mathf.Sign(d) * Mathf.Min(vmax, Mathf.Sqrt(2f * amax * Mathf.Abs(d)));
            v = Mathf.MoveTowards(v, want, amax * dt);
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
            // the ball turns with the body (it's what Mirokai turns on); the body turns, then leans about the ball's centre
            ball.localRotation = rest[0] * Y(Q(J.Turn));
            body.localRotation = rest[1] * Y(Q(J.Turn)) * X(Q(J.Lean)) * Z(-Q(J.LeanRoll));
            head.localRotation = rest[2] * Y(Q(J.NeckYaw)) * X(Q(J.NeckPitch)) * Z(-Q(J.NeckRoll));
            earL.localRotation = rest[3] * Z(-Q(J.LEar));
            earR.localRotation = rest[4] * Z(Q(J.REar));
            // left side is +X in glTF; the right side mirrors roll
            uaL.localRotation = rest[5] * X(-Q(J.LShoulderPitch)) * Z(Q(J.LShoulderRoll));
            faL.localRotation = rest[6] * X(-Q(J.LElbow));
            hdL.localRotation = rest[7] * X(-Q(J.LWrist));
            uaR.localRotation = rest[8] * X(-Q(J.RShoulderPitch)) * Z(-Q(J.RShoulderRoll));
            faR.localRotation = rest[9] * X(-Q(J.RElbow));
            hdR.localRotation = rest[10] * X(-Q(J.RWrist));
        }
    }
}
