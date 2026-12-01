using UnityEngine;
using static Reachoreo.SproutRig;

namespace Reachoreo
{
    /// <summary>
    /// Makes Sprout dance on the beat with only its real joints. Each 8-beat phrase is one move; SproutRig holds every
    /// joint to its range and speed, so goals here are read a little ahead of the beat to land on it.
    /// Timing: the game's dance clock when a PerformanceDirector is dancing, otherwise its own (Play Standalone),
    /// otherwise a calm idle (breathing, looking around).
    /// </summary>
    [RequireComponent(typeof(SproutRig))]
    public class SproutDancer : MonoBehaviour
    {
        public enum Move { Bounce, Wave, Pump, Clap, Twist, March, Bow }
        public Move[] routine = { Move.Bounce, Move.Wave, Move.Pump, Move.Clap, Move.Twist, Move.March, Move.Bounce, Move.Bow };
        public int phraseOffset;
        public bool playStandalone;
        public float standaloneBpm = 110f;
        public float leadSec = 0.1f;

        SproutRig rig;
        PerformanceDirector director;
        float own, idle;

        void Awake() { rig = GetComponent<SproutRig>(); director = FindFirstObjectByType<PerformanceDirector>(); }

        void Update()
        {
            if (rig == null || !rig.IsReady) return;
            if (TryBeat(out float beat)) Dance(beat); else Idle();
        }

        bool TryBeat(out float beat)
        {
            beat = 0f;
            if (director != null && director.song != null && director.song.bpm > 0f &&
                (director.state == PerformanceDirector.State.Playing || director.state == PerformanceDirector.State.Preview ||
                 director.state == PerformanceDirector.State.FreeDance))
            {
                beat = (director.DanceTime + leadSec) * director.song.bpm / 60f;
                return beat >= 0f;
            }
            if (!playStandalone) return false;
            own += Time.deltaTime;
            beat = (own + leadSec) * standaloneBpm / 60f;
            return true;
        }

        void Rest()
        {
            for (int i = 0; i < Count; i++) rig.SetGoal((J)i, 0f);
            rig.SetGoal(J.LShoulderRoll, 0.12f); rig.SetGoal(J.RShoulderRoll, 0.12f);
            rig.SetGoal(J.LElbow, 0.25f); rig.SetGoal(J.RElbow, 0.25f);
            rig.pelvisYawGoal = 0f;
        }

        void Squat(float a)
        {
            // thighs forward, shins back, feet flat: the rig drops the pelvis so the feet stay on the floor
            rig.SetGoal(J.LHipPitch, a); rig.SetGoal(J.LKnee, 2f * a); rig.SetGoal(J.LAnkle, a);
            rig.SetGoal(J.RHipPitch, a); rig.SetGoal(J.RKnee, 2f * a); rig.SetGoal(J.RAnkle, a);
        }

        void Dance(float beat)
        {
            int phrase = Mathf.FloorToInt(beat / 8f);
            float p = beat - phrase * 8f, f = p - Mathf.Floor(p);
            float onBeat = Mathf.Exp(-6f * f);                     // 1 on the beat, fading before the next
            float two = Mathf.Sin(Mathf.PI * p);                   // one swing every two beats
            var move = routine.Length == 0 ? Move.Bounce : routine[((phrase + phraseOffset) % routine.Length + routine.Length) % routine.Length];
            Rest();
            switch (move)
            {
                case Move.Bounce:
                    Squat(0.1f + 0.15f * onBeat);
                    rig.SetGoal(J.LShoulderPitch, 0.4f * two); rig.SetGoal(J.RShoulderPitch, -0.4f * two);
                    rig.SetGoal(J.LElbow, 0.6f); rig.SetGoal(J.RElbow, 0.6f);
                    rig.SetGoal(J.NeckPitch, 0.15f * onBeat);
                    break;
                case Move.Wave:
                    rig.SetGoal(J.RShoulderRoll, 2.3f); rig.SetGoal(J.RElbow, 0.7f + 0.5f * two);
                    rig.SetGoal(J.NeckYaw, -0.4f); rig.SetGoal(J.NeckPitch, -0.1f);
                    Squat(0.06f + 0.06f * onBeat);
                    break;
                case Move.Pump:
                    float up = Mathf.Floor(p) % 2 == 0 ? 1f : 0f;
                    rig.SetGoal(J.LShoulderPitch, 0.4f + 1.4f * up); rig.SetGoal(J.RShoulderPitch, 0.4f + 1.4f * up);
                    rig.SetGoal(J.LElbow, 1.6f); rig.SetGoal(J.RElbow, 1.6f);
                    rig.SetGoal(J.LGripper, 0f); rig.SetGoal(J.RGripper, 0f);
                    Squat(0.18f * (1f - up));
                    break;
                case Move.Clap:
                    rig.SetGoal(J.LShoulderPitch, 1.2f); rig.SetGoal(J.RShoulderPitch, 1.2f);
                    rig.SetGoal(J.LShoulderYaw, 0.6f * onBeat); rig.SetGoal(J.RShoulderYaw, 0.6f * onBeat);
                    rig.SetGoal(J.LElbow, 0.7f); rig.SetGoal(J.RElbow, 0.7f);
                    rig.SetGoal(J.LGripper, onBeat); rig.SetGoal(J.RGripper, onBeat);
                    rig.SetGoal(J.NeckPitch, 0.2f);
                    break;
                case Move.Twist:
                    rig.pelvisYawGoal = 0.35f * Mathf.Sin(Mathf.PI * p / 2f);
                    rig.SetGoal(J.LShoulderPitch, -0.5f * Mathf.Sin(Mathf.PI * p / 2f)); rig.SetGoal(J.RShoulderPitch, 0.5f * Mathf.Sin(Mathf.PI * p / 2f));
                    rig.SetGoal(J.LElbow, 1.2f); rig.SetGoal(J.RElbow, 1.2f);
                    Squat(0.12f);
                    break;
                case Move.March:
                    bool leftUp = Mathf.Floor(p) % 2 == 0;
                    float lift = Mathf.Sin(Mathf.PI * f);
                    rig.SetGoal(leftUp ? J.LHipPitch : J.RHipPitch, 0.9f * lift);
                    rig.SetGoal(leftUp ? J.LKnee : J.RKnee, 1.3f * lift);
                    rig.SetGoal(leftUp ? J.LAnkle : J.RAnkle, 0.3f * lift);
                    rig.SetGoal(leftUp ? J.RShoulderPitch : J.LShoulderPitch, 0.6f * lift);
                    rig.SetGoal(J.LElbow, 1.0f); rig.SetGoal(J.RElbow, 1.0f);
                    break;
                case Move.Bow:
                    float b = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(p / 2f)) - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((p - 5f) / 2f));
                    rig.SetGoal(J.Waist, 0.55f * b); rig.SetGoal(J.NeckPitch, 0.3f * b);
                    rig.SetGoal(J.LShoulderRoll, 0.12f + 0.9f * b); rig.SetGoal(J.RShoulderRoll, 0.12f + 0.9f * b);
                    break;
            }
        }

        void Idle()
        {
            idle += Time.deltaTime;
            Rest();
            Squat(0.04f + 0.02f * Mathf.Sin(idle * 1.1f));
            rig.SetGoal(J.NeckYaw, 0.35f * Mathf.Sin(idle * 0.37f));
            rig.SetGoal(J.NeckPitch, 0.08f * Mathf.Sin(idle * 0.53f));
        }
    }
}
