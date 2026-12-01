using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// One Piaggio Fast Forward gitamini (Robots/Gita/gitamini.glb: a photo scan made with KIRI Engine, built by
    /// Tools/build_gita_glb.py), driven the way the real robot moves:
    ///   - two wheels, each driven on its own; it turns only by running them at different speeds (zero turning
    ///     radius, never sideways), and neither wheel may pass the top speed (6 mph);
    ///   - self-balancing: the body tilts about the axle, leaning forward just before it speeds up and back just
    ///     before it stops (PFF's own description), then settles with a small balancing wobble;
    ///   - wheels spin by the distance each one rolls.
    /// Behaviours: Idle, Follow (keeps a gap behind a leader, like the real follow mode), Drive (you set speed and
    /// turn rate), Dance (beat-synced sways, rocks and spins, from the game's dance clock when there is one).
    ///
    /// Put this on an empty object at Gita's spot; the glb goes in as a child. Gita faces +Z.
    /// </summary>
    public class GitaRig : MonoBehaviour
    {
        public enum Behaviour { Idle, Follow, Drive, Dance }

        [Tooltip("The imported gitamini.glb instance (a child of this object).")]
        public Transform model;
        public Behaviour behaviour = Behaviour.Follow;

        [Header("Follow")]
        [Tooltip("Who Gita follows. Empty = the main camera (the player's head).")]
        public Transform leader;
        [Tooltip("Metres Gita keeps behind its leader.")]
        public float followGap = 1.2f;
        [Tooltip("Stay within this many metres of the spot it started on (keeps it in the play area).")]
        public float leash = 4f;

        [Header("Drive (when behaviour = Drive)")]
        public float driveSpeed;      // m/s, + = forward
        public float driveTurn;       // rad/s, + = turn left

        [Header("Dance")]
        public float standaloneBpm = 110f;
        [Tooltip("Dance to its own clock when no song is playing (off when it dances with the game).")]
        public bool playStandalone = true;

        // gitamini, real numbers. Spec (PFF): 17.9 x 16.5 x 18.9 in, 28 lb, top speed 6 mph.
        // Measured on the scan: wheels 0.378 m across, 0.246 m apart (centre to centre).
        public const float TopSpeed = 2.68f;     // m/s (6 mph), spec
        public const float WheelRadius = 0.189f; // m, scan
        public const float WheelTrack = 0.246f;  // m, scan
        // Estimates (not published): acceleration, turn rate, turn acceleration, largest lean.
        public const float MaxAccel = 1.2f, MaxTurn = 3.0f, MaxTurnAccel = 6f, MaxLean = 0.2f;

        Transform body, wheelL, wheelR;
        Vector3 bodyRestPos, axle; Quaternion bodyRestRot, wheelLRest, wheelRRest;
        Vector3 start; float startYaw;
        float v, w, aCmd, aAct, pitch, pitchVel, spinL, spinR, danceT;
        PerformanceDirector director;
        bool ready;

        // ---- Pair/Park button (the real gitamini's one button, on top at the front) ----
        // Touch it while Gita is following: it stops and sits down (Park mode), and the button light turns blue.
        // Touch it again: it stands up, balances and follows again (PFF's gitamini setup guide).
        public enum Mode { Active, Stopping, Sitting, Parked, Standing }
        public Mode mode { get; private set; } = Mode.Active;
        [Header("Pair/Park button")]
        public bool startParked;
        public Color followLight = new Color(0.85f, 0.95f, 1f), parkLight = new Color(0.15f, 0.45f, 1f);
        float minPitch = -0.035f;            // how far back the body can tilt before its rear edge meets the floor
        float modeTime;
        Material lightMat;

        public float Speed => v;
        public float TurnRate => w;
        public float LeanRad => pitch;
        public bool Parked => mode == Mode.Parked || mode == Mode.Sitting;

        void Awake()
        {
            Setup();
            director = FindFirstObjectByType<PerformanceDirector>();
            if (startParked) { mode = Mode.Parked; pitch = minPitch; Apply(); SetLight(parkLight); }
        }

        /// <summary>Press the Pair/Park button: stop and sit down if it's moving, stand up and go if it's parked.</summary>
        [ContextMenu("Press Pair/Park button")]
        public void Press()
        {
            if (!ready) return;
            if (mode == Mode.Active || mode == Mode.Standing) { mode = Mode.Stopping; modeTime = 0f; }
            else if (mode == Mode.Parked || mode == Mode.Sitting) { mode = Mode.Standing; modeTime = 0f; SetLight(followLight); }
        }

        public void Setup()
        {
            if (ready) return;
            if (model == null && transform.childCount > 0) model = transform.GetChild(0);
            if (model == null) { Debug.LogError($"{name}: GitaRig has no model"); return; }
            body = Find("gita_body"); wheelL = Find("wheel_left"); wheelR = Find("wheel_right");
            if (body == null || wheelL == null || wheelR == null) { Debug.LogError($"{name}: gitamini parts missing"); return; }
            bodyRestPos = body.localPosition; bodyRestRot = body.localRotation;
            wheelLRest = wheelL.localRotation; wheelRRest = wheelR.localRotation;
            // the body tilts about the axle: the line through both wheel centres, in the body's parent space
            axle = (wheelL.localPosition + wheelR.localPosition) * 0.5f; axle.x = 0f;
            start = model.localPosition; startYaw = 0f;
            minPitch = FloorContactPitch();
            BuildButton();
            ready = true;
        }

        /// <summary>The backward tilt (negative, radians) at which the body's lowest point reaches the floor.</summary>
        float FloorContactPitch()
        {
            var mf = body.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) return -0.035f;
            var verts = mf.sharedMesh.vertices;
            for (float deg = 0f; deg >= -15f; deg -= 0.25f)
            {
                var tilt = Quaternion.AngleAxis(deg, Vector3.right);
                float lowest = float.MaxValue;
                for (int i = 0; i < verts.Length; i += 3)
                {
                    Vector3 p = body.localPosition + body.localRotation * Vector3.Scale(verts[i], body.localScale); // body's parent space
                    p = axle + tilt * (p - axle);
                    if (p.y < lowest) lowest = p.y;
                }
                if (lowest <= 0.001f) return deg * Mathf.Deg2Rad;
            }
            return -15f * Mathf.Deg2Rad;
        }

        /// <summary>The button: a ring light at the pair_button spot, and something hands and controllers can press.</summary>
        void BuildButton()
        {
            var spot = Find("pair_button");
            if (spot == null) return;
            var ring = new GameObject("PairPark_Light").transform;
            ring.SetParent(spot, false);
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            lightMat = new Material(shader);
            for (int i = 0; i < 12; i++)                       // ring of 12 LEDs, 3 cm across
            {
                var led = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                if (Application.isPlaying) Destroy(led.GetComponent<Collider>()); else DestroyImmediate(led.GetComponent<Collider>());
                led.transform.SetParent(ring, false);
                float a = i * Mathf.PI * 2f / 12f;
                led.transform.localPosition = new Vector3(Mathf.Cos(a) * 0.015f, 0.002f, Mathf.Sin(a) * 0.015f);
                led.transform.localScale = Vector3.one * 0.005f;
                led.GetComponent<MeshRenderer>().sharedMaterial = lightMat;
            }
            SetLight(followLight);
            var col = spot.gameObject.AddComponent<SphereCollider>();
            col.radius = 0.05f;                                  // generous: the whole top-front of the lid
            var hit = spot.gameObject.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable>();
            hit.selectEntered.AddListener(_ => Press());
        }

        void SetLight(Color c)
        {
            if (lightMat == null) return;
            if (lightMat.HasProperty("_BaseColor")) lightMat.SetColor("_BaseColor", c);
            if (lightMat.HasProperty("_Color")) lightMat.SetColor("_Color", c);
        }

        Transform Find(string n)
        {
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t;
            return null;
        }

        void Update()
        {
            if (!ready) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            modeTime += dt;
            float vd = 0f, wd = 0f;
            if (mode == Mode.Active) Command(dt, out vd, out wd);
            else if (mode == Mode.Standing && modeTime > 0.9f) mode = Mode.Active;   // balanced again: back to work
            if (mode == Mode.Stopping && Mathf.Abs(v) < 0.03f && Mathf.Abs(w) < 0.1f) { mode = Mode.Sitting; modeTime = 0f; SetLight(parkLight); }

            // the balance controller leans first; the wheels follow about 0.15 s later
            aCmd = Mathf.Clamp((vd - v) / 0.35f, -MaxAccel, MaxAccel);
            aAct += (aCmd - aAct) * Mathf.Min(1f, dt / 0.15f);
            v += aAct * dt;
            w += Mathf.Clamp(wd - w, -MaxTurnAccel * dt, MaxTurnAccel * dt);

            // neither wheel may pass the top speed
            float vl = v - w * WheelTrack * 0.5f, vr = v + w * WheelTrack * 0.5f;
            float over = Mathf.Max(Mathf.Abs(vl), Mathf.Abs(vr)) / TopSpeed;
            if (over > 1f) { v /= over; w /= over; vl /= over; vr /= over; }

            // move: + w turns left (toward -X in this object's space), forward is the model's +Z
            float yaw = -w * dt * Mathf.Rad2Deg;
            model.localRotation = Quaternion.Euler(0f, yaw, 0f) * model.localRotation;
            model.localPosition += model.localRotation * Vector3.forward * (v * dt);
            spinL += vl * dt / WheelRadius; spinR += vr * dt / WheelRadius;

            // lean: an inverted pendulum tilts toward the commanded acceleration
            float target = Mathf.Clamp(Mathf.Atan(aCmd / 9.81f) * 1.6f, -MaxLean, MaxLean);
            float stiff = 55f, damp = 7f;
            if (mode == Mode.Sitting || mode == Mode.Parked)
            {
                // balancing off: the body settles back onto its rear edge
                target = minPitch - 0.02f; stiff = 30f; damp = 4f;
                if (mode == Mode.Sitting && modeTime > 1.2f) mode = Mode.Parked;
            }
            else if (mode == Mode.Standing) { target = 0.04f; stiff = 40f; damp = 5f; }   // pushes up, overshoots, settles
            pitchVel += (stiff * (target - pitch) - damp * pitchVel) * dt;
            pitch += pitchVel * dt;
            // the body can't go through the floor: it lands on its rear edge with a small bump
            if (pitch < minPitch) { pitch = minPitch; if (pitchVel < 0f) pitchVel *= -0.25f; }

            Apply();
        }

        void Apply()
        {
            var tilt = Quaternion.AngleAxis(pitch * Mathf.Rad2Deg, Vector3.right);     // + tips the top forward
            body.localPosition = axle + tilt * (bodyRestPos - axle);
            body.localRotation = tilt * bodyRestRot;
            wheelL.localRotation = wheelLRest * Quaternion.AngleAxis(spinL * Mathf.Rad2Deg, Vector3.right);
            wheelR.localRotation = wheelRRest * Quaternion.AngleAxis(spinR * Mathf.Rad2Deg, Vector3.right);
        }

        // ------------------------------------------------------------------ behaviours

        void Command(float dt, out float vd, out float wd)
        {
            vd = 0f; wd = 0f;
            switch (behaviour)
            {
                case Behaviour.Follow:
                {
                    var who = leader != null ? leader : (Camera.main != null ? Camera.main.transform : null);
                    if (who == null) return;
                    Vector3 goal = transform.InverseTransformPoint(who.position);
                    Vector3 home = start;
                    Vector3 off = goal - home; off.y = 0f;
                    if (off.magnitude > leash) goal = home + off.normalized * leash;   // stay in the play area
                    Steer(goal, followGap, out vd, out wd);
                    break;
                }
                case Behaviour.Drive:
                    vd = Mathf.Clamp(driveSpeed, -TopSpeed, TopSpeed); wd = Mathf.Clamp(driveTurn, -MaxTurn, MaxTurn);
                    break;
                case Behaviour.Dance:
                {
                    float beat = Beat(dt, out bool dancing, out bool held);
                    if (held) { vd = v; wd = w; break; }   // paused: keep still (time is stopped anyway)
                    float heading = -model.localEulerAngles.y * Mathf.Deg2Rad;
                    Vector3 p = model.localPosition - start;
                    float s = p.z, yawD, sD;
                    if (CompanionCrew.TryFollow(out var f))
                    {
                        // Follow the dance: turn when the dancer turns (spins too), twist with their hips,
                        // roll toward and away as they travel and bounce, and sway on the beat.
                        yawD = f.heading + 0.6f * f.twist + (dancing ? 0.15f * Mathf.Sin(Mathf.PI * beat / 2f) : 0f);
                        sD = Mathf.Clamp(0.5f * f.forward + 0.8f * f.bob, -0.3f, 0.3f) + (dancing ? 0.06f * Mathf.Sin(Mathf.PI * beat) : 0f);
                    }
                    else if (dancing)
                    {
                        // sway every two beats, rock forward and back every four, a full spin every 16
                        yawD = 0.45f * Mathf.Sin(Mathf.PI * beat / 2f);
                        if (Mathf.FloorToInt(beat / 16f) % 2 == 1) yawD += 2f * Mathf.PI * Smooth((beat % 16f) / 4f);
                        sD = 0.2f * Mathf.Sin(Mathf.PI * beat / 4f);
                    }
                    else { yawD = 0f; sD = 0f; }
                    vd = Mathf.Clamp(3f * (sD - s), -1f, 1f);
                    wd = Mathf.Clamp(5f * Wrap(yawD - (heading - startYaw)), -MaxTurn, MaxTurn);
                    break;
                }
            }
        }

        /// <summary>Head for a point (this object's space) and stop "gap" metres short of it; slows to turn.</summary>
        void Steer(Vector3 goal, float gap, out float vd, out float wd)
        {
            Vector3 to = goal - model.localPosition; to.y = 0f;
            float d = to.magnitude;
            Vector3 f = model.localRotation * Vector3.forward;
            float err = Vector3.SignedAngle(f, to, Vector3.up) * -Mathf.Deg2Rad;          // + = goal is to the left
            float ahead = Mathf.Max(0f, d - gap);
            vd = ahead < 0.03f ? 0f : Mathf.Min(TopSpeed, Mathf.Sqrt(2f * MaxAccel * 0.8f * ahead)) * Mathf.Max(0f, Mathf.Cos(err));
            wd = d < gap * 0.6f ? 0f : Mathf.Clamp(3.5f * err, -MaxTurn, MaxTurn);
        }

        /// <summary>The game's beat (the same clock as the Reachys) when a song plays, else its own clock if it
        /// plays standalone.</summary>
        float Beat(float dt, out bool dancing, out bool held)
        {
            if (CompanionCrew.TryBeat(0.1f, out float beat, out _, out held)) { dancing = true; return beat; }
            if (held || CompanionCrew.Active != null || !playStandalone) { dancing = false; return 0f; }
            dancing = true;
            danceT += dt;
            return danceT * standaloneBpm / 60f;
        }

        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
        static float Wrap(float a) { while (a > Mathf.PI) a -= 2f * Mathf.PI; while (a < -Mathf.PI) a += 2f * Mathf.PI; return a; }
    }
}
