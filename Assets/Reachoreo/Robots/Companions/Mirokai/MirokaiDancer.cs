using UnityEngine;
using static Reachoreo.MirokaiRig;

namespace Reachoreo
{
    /// <summary>
    /// Makes Mirokai dance on the game's beat with only its real joints: it copies the coach's (or your) arms and head,
    /// sways and bounces by leaning on its ball, and flicks its ears on the beat. Without anyone to follow it runs its
    /// own 8-beat moves. Timing works like the other companions (the Reachys' beat, read a little ahead).
    /// </summary>
    [RequireComponent(typeof(MirokaiRig))]
    public class MirokaiDancer : MonoBehaviour
    {
        public enum Move { Bounce, Wave, Sway, Clap, Ears, Raise, Bow }
        public Move[] routine = { Move.Bounce, Move.Wave, Move.Sway, Move.Clap, Move.Ears, Move.Raise, Move.Bounce, Move.Bow };
        public int phraseOffset;
        public bool playStandalone;
        public float standaloneBpm = 110f;
        public float leadSec = 0.1f;

        MirokaiRig rig;
        PerformanceDirector director;
        float own, idle;

        void Awake() { rig = GetComponent<MirokaiRig>(); director = FindFirstObjectByType<PerformanceDirector>(); }

        void Update()
        {
            if (rig == null || !rig.IsReady) return;
            bool dancing = TryBeat(out float beat, out bool held);
            if (held) return;                                       // paused: hold the pose
            if (CompanionCrew.TryFollow(out var f)) Follow(f, dancing ? beat : -1f);
            else if (dancing) Dance(beat);
            else Idle();
        }

        bool TryBeat(out float beat, out bool held)
        {
            if (CompanionCrew.TryBeat(leadSec, out beat, out _, out held)) return true;
            if (held) return false;
            if (CompanionCrew.Active == null && director != null && director.RobotBeat(leadSec, out beat, out _, out held)) return true;
            if (!playStandalone) return false;
            own += Time.deltaTime;
            beat = (own + leadSec) * standaloneBpm / 60f;
            return true;
        }

        /// <summary>Arms and head copy the dancer; the hips' bob and sideways sway become leans on the ball; the
        /// ears flick on every beat and perk up when the hands go high.</summary>
        void Follow(DanceFeatures f, float beat)
        {
            float onBeat = beat >= 0f ? Mathf.Exp(-6f * (beat - Mathf.Floor(beat))) : 0f;
            Rest();
            rig.SetGoal(J.LShoulderPitch, f.lPitch); rig.SetGoal(J.LShoulderRoll, f.lRoll); rig.SetGoal(J.LElbow, f.lElbow);
            rig.SetGoal(J.RShoulderPitch, f.rPitch); rig.SetGoal(J.RShoulderRoll, f.rRoll); rig.SetGoal(J.RElbow, f.rElbow);
            rig.SetGoal(J.Lean, 0.4f * f.waist + Mathf.Clamp(f.bob, 0f, 0.3f) * 0.5f + 0.04f * onBeat);
            rig.SetGoal(J.LeanRoll, Mathf.Clamp(f.side * 0.8f, -0.15f, 0.15f));
            rig.SetGoal(J.Turn, Mathf.Clamp(f.twist, -0.6f, 0.6f));
            rig.SetGoal(J.NeckYaw, f.neckYaw);
            rig.SetGoal(J.NeckPitch, f.neckPitch * 0.5f + 0.1f * onBeat);
            float ears = 0.1f + 0.35f * onBeat - 0.3f * f.up01;
            rig.SetGoal(J.LEar, ears); rig.SetGoal(J.REar, ears);
        }

        void Rest()
        {
            for (int i = 0; i < Count; i++) rig.SetGoal((J)i, 0f);
            rig.SetGoal(J.LShoulderRoll, 0.15f); rig.SetGoal(J.RShoulderRoll, 0.15f);
            rig.SetGoal(J.LElbow, 0.35f); rig.SetGoal(J.RElbow, 0.35f);
            rig.SetGoal(J.LEar, 0.1f); rig.SetGoal(J.REar, 0.1f);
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
                    rig.SetGoal(J.Lean, 0.03f + 0.07f * onBeat);
                    rig.SetGoal(J.LShoulderPitch, 0.5f * two); rig.SetGoal(J.RShoulderPitch, -0.5f * two);
                    rig.SetGoal(J.LElbow, 0.9f); rig.SetGoal(J.RElbow, 0.9f);
                    rig.SetGoal(J.NeckPitch, 0.15f * onBeat);
                    rig.SetGoal(J.LEar, 0.1f + 0.4f * onBeat); rig.SetGoal(J.REar, 0.1f + 0.4f * onBeat);
                    break;
                case Move.Wave:
                    rig.SetGoal(J.RShoulderRoll, 2.3f); rig.SetGoal(J.RElbow, 0.6f + 0.5f * two);
                    rig.SetGoal(J.NeckRoll, -0.2f); rig.SetGoal(J.NeckYaw, -0.3f);
                    rig.SetGoal(J.REar, -0.3f); rig.SetGoal(J.LEar, 0.5f * onBeat);
                    break;
                case Move.Sway:
                    float s = Mathf.Sin(Mathf.PI * p / 2f);            // side to side over two beats each way
                    rig.SetGoal(J.LeanRoll, 0.13f * s); rig.SetGoal(J.NeckRoll, -0.2f * s);
                    rig.SetGoal(J.LShoulderRoll, 0.6f + 0.4f * s); rig.SetGoal(J.RShoulderRoll, 0.6f - 0.4f * s);
                    rig.SetGoal(J.LElbow, 0.6f); rig.SetGoal(J.RElbow, 0.6f);
                    break;
                case Move.Clap:
                    rig.SetGoal(J.LShoulderPitch, 1.2f); rig.SetGoal(J.RShoulderPitch, 1.2f);
                    rig.SetGoal(J.LShoulderRoll, 0.35f * (1f - onBeat)); rig.SetGoal(J.RShoulderRoll, 0.35f * (1f - onBeat));
                    rig.SetGoal(J.LElbow, 0.8f); rig.SetGoal(J.RElbow, 0.8f);
                    rig.SetGoal(J.NeckPitch, 0.2f);
                    rig.SetGoal(J.LEar, 0.6f * onBeat); rig.SetGoal(J.REar, 0.6f * onBeat);
                    break;
                case Move.Ears:
                    bool left = Mathf.Floor(p) % 2 == 0;
                    rig.SetGoal(left ? J.LEar : J.REar, 0.85f * onBeat); rig.SetGoal(left ? J.REar : J.LEar, -0.3f);
                    rig.SetGoal(J.NeckRoll, (left ? 0.25f : -0.25f) * onBeat);
                    rig.SetGoal(J.LShoulderPitch, 0.8f); rig.SetGoal(J.RShoulderPitch, 0.8f);
                    rig.SetGoal(J.LElbow, 1.6f); rig.SetGoal(J.RElbow, 1.6f);
                    rig.SetGoal(J.Lean, 0.05f * onBeat);
                    break;
                case Move.Raise:
                    float up = Mathf.Floor(p) % 2 == 0 ? 1f : 0f;
                    rig.SetGoal(J.LShoulderPitch, 0.3f + 2.4f * up); rig.SetGoal(J.RShoulderPitch, 0.3f + 2.4f * up);
                    rig.SetGoal(J.LElbow, 0.4f); rig.SetGoal(J.RElbow, 0.4f);
                    rig.SetGoal(J.Lean, -0.08f * up); rig.SetGoal(J.NeckPitch, -0.3f * up);
                    rig.SetGoal(J.LEar, -0.3f * up); rig.SetGoal(J.REar, -0.3f * up);
                    break;
                case Move.Bow:
                    float b = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(p / 2f)) - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((p - 5f) / 2f));
                    rig.SetGoal(J.Lean, 0.18f * b); rig.SetGoal(J.NeckPitch, 0.4f * b);
                    rig.SetGoal(J.LShoulderPitch, 0.5f * b); rig.SetGoal(J.RShoulderRoll, 0.15f + 1.0f * b);
                    rig.SetGoal(J.LEar, 0.1f + 0.6f * b); rig.SetGoal(J.REar, 0.1f + 0.6f * b);
                    break;
            }
        }

        void Idle()
        {
            idle += Time.deltaTime;
            Rest();
            rig.SetGoal(J.Lean, 0.02f * Mathf.Sin(idle * 1.1f));
            rig.SetGoal(J.NeckYaw, 0.35f * Mathf.Sin(idle * 0.37f));
            rig.SetGoal(J.NeckPitch, 0.08f * Mathf.Sin(idle * 0.53f));
            float twitch = Mathf.Repeat(idle, 4.3f) < 0.25f ? 0.5f : 0.1f;   // an ear flick now and then
            rig.SetGoal(J.LEar, twitch); rig.SetGoal(J.REar, 0.1f);
        }
    }
}
