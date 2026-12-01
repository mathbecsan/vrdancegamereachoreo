using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// Makes a Stretch 3 dance on the beat, using only what the real robot can do: its lift, telescoping arm,
    /// three-axis wrist, gripper, pan/tilt head and two-wheel base.
    ///
    /// Each 8-beat phrase is one move. Every move is planned to be physically possible at the song's tempo:
    /// a wiggle's size is cut to what the joint can reach with its real top speed and acceleration at that
    /// frequency (the lift, for example, is slow, so it rises over a phrase instead of bouncing on every beat).
    /// StretchRig then enforces the limits again, so nothing here can make it move faster than the real robot.
    ///
    /// Timing: the game's dance clock when a PerformanceDirector is dancing, otherwise its own clock
    /// (Play Standalone) or a calm idle.
    /// </summary>
    [RequireComponent(typeof(StretchRig))]
    public class StretchDancer : MonoBehaviour
    {
        public enum Move { Groove, Reach, Spin, Wave, Clap, Step }

        [Tooltip("The moves, one per 8-beat phrase, in order (then repeat).")]
        public Move[] routine = { Move.Groove, Move.Reach, Move.Wave, Move.Clap, Move.Groove, Move.Step, Move.Spin, Move.Clap };
        [Tooltip("Start this many phrases into the routine, so two Stretches don't mirror each other exactly.")]
        public int phraseOffset;

        [Header("Without the game")]
        public bool playStandalone;
        public float standaloneBpm = 110f;

        [Header("Feel")]
        [Tooltip("Goals are read this far ahead, since the real joints need time to get there.")]
        public float leadSec = 0.12f;
        [Tooltip("Home height of the arm (lift, metres).")]
        [Range(0.2f, 1.1f)] public float homeLift = 0.8f;
        [Tooltip("Optional: the head turns toward this (the player) between moves.")]
        public Transform lookAt;

        StretchRig rig;
        PerformanceDirector director;
        float standaloneTime, idleTime;
        int lastPhrase = int.MinValue;
        float phraseHeading;                 // base heading at the start of the phrase
        float followHeading0;                // base heading when it started following

        void Awake()
        {
            rig = GetComponent<StretchRig>();
            followHeading0 = 0f;
            director = FindFirstObjectByType<PerformanceDirector>();
        }

        void Update()
        {
            if (rig == null || !rig.IsReady || rig.driveFromInspector) return;
            bool dancing = TryGetBeat(out float beat, out float bpm, out bool held);
            if (held) return;                                       // paused: hold the pose
            if (CompanionCrew.TryFollow(out var f)) Follow(f, dancing ? beat : -1f);
            else if (dancing) Dance(beat, bpm);
            else Idle();
        }

        bool TryGetBeat(out float beat, out float bpm, out bool held)
        {
            // The game's beat, the same one the Reachys dance to (it follows the song's tracked counts).
            if (CompanionCrew.TryBeat(leadSec, out beat, out bpm, out held)) return true;
            if (held) return false;
            if (CompanionCrew.Active == null && director != null && director.RobotBeat(leadSec, out beat, out bpm, out held)) return true;
            if (playStandalone && standaloneBpm > 0f)
            {
                standaloneTime += Time.deltaTime;
                bpm = standaloneBpm;
                beat = (standaloneTime + leadSec) * bpm / 60f;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Follow a dancer (the level's coach, or you in Freestyle) with Stretch's own body: hands going up raise the
        /// lift, reaching out extends the arm, a clap closes the gripper, a twist rolls the wrist, turning turns the
        /// base (spins included, as fast as the wheels allow), and the head nods on the beat. StretchRig keeps it all
        /// within the real robot's speeds, so the slow lift follows the phrase rather than every beat.
        /// </summary>
        void Follow(DanceFeatures f, float beat)
        {
            float onBeat = beat >= 0f ? Pulse(beat - Mathf.Floor(beat / 8f) * 8f) : 0f;
            float lift = Mathf.Lerp(0.55f, 1.05f, f.up01);
            float arm = 0.02f + 0.42f * f.reach01;
            float yaw = Mathf.Clamp(1.2f * (f.lPitch - f.rPitch) * 0.5f + 1.5f * f.wide01 - 0.4f, -1.2f, 2.5f);
            float pitch = Mathf.Lerp(-0.7f, 0.45f, f.up01);
            float roll = Mathf.Clamp(3.5f * f.twist, -2.5f, 2.5f);
            float grip = Mathf.Lerp(0.95f, 0f, f.together01);
            float pan = Mathf.Clamp(LookPan() + 0.5f * f.neckYaw, StretchRig.HeadPan.lo, StretchRig.HeadPan.hi);
            float tilt = -0.15f - 0.3f * onBeat * Mathf.Clamp01(0.3f + f.energy / 2f) + 0.25f * (f.up01 - 0.5f);
            rig.SetGoals(lift, arm, yaw, pitch, roll, grip, pan, tilt);
            rig.SetBaseGoal(0f, 0f, followHeading0 + f.heading);   // turns and spins; it stays on its spot
        }

        // ------------------------------------------------------------------ moves

        void Dance(float beat, float bpm)
        {
            const int PhraseBeats = 8;
            int phrase = Mathf.FloorToInt(beat / PhraseBeats);
            float p = beat - phrase * PhraseBeats;                 // 0..8 inside the phrase
            float phraseSec = PhraseBeats * 60f / bpm;
            float beatHz = bpm / 60f;
            if (phrase != lastPhrase) { lastPhrase = phrase; phraseHeading = rig.BasePose.z; }
            var move = routine.Length == 0 ? Move.Groove : routine[Mod(phrase + phraseOffset, routine.Length)];
            var P = rig.profile;

            // Home pose: arm up at chest height, gripper out to the side, head toward the player.
            float lift = homeLift, arm = 0.08f, yaw = 0f, pitch = -0.2f, roll = 0f, grip = 0.3f;
            float pan = LookPan(), tilt = -0.15f;
            Vector3 b = new Vector3(0f, 0f, 0f);
            float onBeat = Pulse(p);                                // 1 on each beat, falls off before the next

            switch (move)
            {
                case Move.Groove:
                    tilt += -Fit(0.3f, beatHz, StretchRig.HeadTilt, P) * onBeat;                       // nod on the beat
                    roll = Fit(0.9f, beatHz * 0.5f, StretchRig.WristRoll, P) * Mathf.Sin(Mathf.PI * p);  // wrist rocks over two beats
                    lift += Fit(0.05f, beatHz * 0.5f, StretchRig.Lift, P) * Mathf.Sin(Mathf.PI * p);     // as much bounce as the lift can do
                    break;

                case Move.Reach:
                {
                    float outIn = Smooth(Mathf.Clamp01(p / 3f)) - Smooth(Mathf.Clamp01((p - 5f) / 3f));   // out 0-3, hold, in 5-8
                    float reach = Mathf.Min(0.4f, StretchRig.Arm.Vel(P) * phraseSec * 3f / 8f / 1.5f);    // reachable in three beats
                    arm += reach * outIn;
                    lift += Mathf.Min(0.15f, StretchRig.Lift.Vel(P) * phraseSec * 3f / 8f / 1.5f) * outIn;
                    grip = 0.3f + 0.7f * outIn;
                    pan = Mathf.Lerp(pan, -1.3f, outIn);            // look along the arm (it reaches to the robot's right)
                    tilt = Mathf.Lerp(tilt, -0.35f, outIn);
                    break;
                }

                case Move.Wave:
                    yaw = Fit(0.9f, beatHz * 0.5f, StretchRig.WristYaw, P) * Mathf.Sin(Mathf.PI * p);
                    pitch = 0.3f;
                    lift = Mathf.Min(1.05f, homeLift + 0.15f);
                    pan += 0.5f * Fit(0.6f, beatHz * 0.5f, StretchRig.HeadPan, P) * Mathf.Sin(Mathf.PI * p);
                    break;

                case Move.Clap:
                    grip = 0.05f + 0.85f * (1f - onBeat) * Mathf.Clamp01(Fit(1f, beatHz, StretchRig.Gripper, P));   // snaps shut on the beat
                    tilt += -Fit(0.2f, beatHz, StretchRig.HeadTilt, P) * Pulse(p + 0.5f);                  // head on the off-beat
                    b.z = phraseHeading + 0.25f * Mathf.Sin(Mathf.PI * p / 2f);                             // base sways every two beats
                    break;

                case Move.Step:
                {
                    float fwd = Smooth(Mathf.Clamp01(p / 3f)) - Smooth(Mathf.Clamp01((p - 4f) / 3f));
                    float dist = Mathf.Min(0.15f, StretchRig.Wheel.Vel(P) * phraseSec * 3f / 8f / 1.5f);
                    b.x = dist * fwd;
                    tilt += -Fit(0.25f, beatHz, StretchRig.HeadTilt, P) * onBeat;
                    break;
                }

                case Move.Spin:
                {
                    // One full turn if the wheels can do it within the phrase, otherwise turn out and back.
                    float wmax = 2f * StretchRig.Wheel.Vel(P) / StretchRig.WheelTrack;
                    float turn = Mathf.Min(2f * Mathf.PI, 0.6f * wmax * phraseSec / 1.5f);
                    float s = turn >= 2f * Mathf.PI - 0.01f ? Smooth(p / 8f)
                                                            : Smooth(Mathf.Clamp01(p / 4f)) - Smooth(Mathf.Clamp01((p - 4f) / 4f));
                    b.z = phraseHeading + turn * s;
                    roll = Mathf.Lerp(-3f, 3f, Smooth(p / 8f));
                    pan = 0f;
                    break;
                }
            }

            rig.SetGoals(lift, arm, yaw, pitch, roll, grip, pan, tilt);
            rig.SetBaseGoal(b.x, 0f, move == Move.Spin || move == Move.Clap ? b.z : Mathf.Round(phraseHeading / (2f * Mathf.PI)) * 2f * Mathf.PI);
        }

        void Idle()
        {
            idleTime += Time.deltaTime;
            float t = idleTime;
            rig.SetGoals(0.6f + 0.02f * Mathf.Sin(t * 0.9f), 0.05f, 0f, -0.3f, 0f, 0.2f,
                         LookPan() + 0.25f * Mathf.Sin(t * 0.37f), -0.2f + 0.08f * Mathf.Sin(t * 0.53f));
            rig.SetBaseGoal(0f, 0f, Mathf.Round(rig.BasePose.z / (2f * Mathf.PI)) * 2f * Mathf.PI);
        }

        /// <summary>Head pan that faces the lookAt target, within the real pan range.</summary>
        float LookPan()
        {
            if (lookAt == null || rig.model == null) return 0f;
            Vector3 d = rig.model.InverseTransformPoint(lookAt.position);   // +Z forward, -X left
            float pan = Mathf.Atan2(-d.x, d.z);                              // + = left, like the real head
            return Mathf.Clamp(pan, StretchRig.HeadPan.lo, StretchRig.HeadPan.hi);
        }

        /// <summary>The biggest swing (up to amp) a joint can follow at this frequency, with its real top speed
        /// (amp * 2 pi f) and acceleration (amp * (2 pi f)^2).</summary>
        public static float Fit(float amp, float hz, StretchRig.Limits l, StretchRig.Profile p)
        {
            float w = 2f * Mathf.PI * Mathf.Max(0.01f, hz);
            return Mathf.Min(amp, l.Vel(p) / w, l.Acc(p) / (w * w));
        }

        static float Pulse(float beatPos) { float f = beatPos - Mathf.Floor(beatPos); return Mathf.Exp(-6f * f); }
        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
        static int Mod(int a, int n) => ((a % n) + n) % n;
    }
}
