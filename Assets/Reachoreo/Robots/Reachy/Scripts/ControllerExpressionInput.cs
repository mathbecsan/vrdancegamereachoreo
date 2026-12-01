using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;

namespace Reachoreo
{
    /// <summary>
    /// The Touch controllers make the Reachys react (the idea follows HRI-EU's reachy-vr-quest, MIT). Each press or
    /// flick plays a random expression of that mood from Pollen's emotions library (Apache-2.0), with its own sound,
    /// on the Reachys in the game and on the real Reachy that's connected:
    ///   A = happy, B = surprised, X = calm, Y = dance        (in Follow me and Free dance; on a menu, A / X click)
    ///   right thumbstick flick: up = happy, down = sad, left = surprised, right = calm
    ///   left thumbstick flick:  up = "yes", down = "no", left = grumpy, right = dance
    ///   press the right thumbstick in: show / hide what the Reachy sees (ReachyCameraWindow).
    /// A new press replaces the expression that's playing. Not while a scored dance plays.
    /// </summary>
    [DefaultExecutionOrder(960)]
    public class ControllerExpressionInput : MonoBehaviour
    {
        [Serializable]
        public struct Four { public string up, down, left, right; }

        [Tooltip("A mood name (Happy, Calm, Sad, Surprised, Grumpy, Dance, Sleep) plays a random one; anything else is one expression's name.")]
        public Four rightStick = new Four { up = "Happy", down = "Sad", left = "Surprised", right = "Calm" };
        public Four leftStick = new Four { up = "yes1", down = "no1", left = "Grumpy", right = "Dance" };
        [Tooltip("Face buttons, same rule: a mood plays a random one of it.")]
        public string buttonA = "Happy", buttonB = "Surprised", buttonX = "Calm", buttonY = "Dance";
        [Tooltip("Flicks pick moods' shorter expressions (seconds); dances keep their full length.")]
        public float flickMaxSeconds = 8f;
        public float flick = 0.75f, release = 0.3f, cooldown = 1.2f;

        /// <summary>The last thing the robots were asked to do, for the robot view's caption.</summary>
        public static string LastAction { get; private set; } = "";
        public static float LastActionTime { get; private set; } = -10f;

        PerformanceDirector director;
        ReachyCameraWindow view;
        ExpressionPlayer player;
        readonly bool[] armed = { true, true };
        float readyAt;

        void Awake()
        {
            director = GetComponent<PerformanceDirector>();
            view = GetComponent<ReachyCameraWindow>();
            player = GetComponent<ExpressionPlayer>();
            ExpressionPlayer.Started += OnStarted;
        }

        void OnDestroy() { ExpressionPlayer.Started -= OnStarted; }
        static void OnStarted(ExpressionInfo e) => Say($"Reachy: {e.title.ToLowerInvariant()}");

        bool Moving => director != null && (director.Following || director.state == PerformanceDirector.State.FreeDance);
        bool Allowed => Moving || (director != null && director.state == PerformanceDirector.State.Menu);

        void Update()
        {
            if (director == null) return;
            var left = InputSystem.GetDevice<XRController>(UnityEngine.InputSystem.CommonUsages.LeftHand);
            var right = InputSystem.GetDevice<XRController>(UnityEngine.InputSystem.CommonUsages.RightHand);

            // Press the right stick in: the robot's view.
            if ((Pressed(right, "thumbstickClicked") || Pressed(right, "primary2DAxisClick")) && view != null) view.Toggle();

            if (!Allowed) return;
            // Face buttons while you dance (in the menus they click: A / X on a button never plays an expression).
            if (Moving && !InputModes.ButtonClickedUi)
            {
                if (Pressed(right, "primaryButton")) Expression(buttonA);
                else if (Pressed(right, "secondaryButton")) Expression(buttonB);
                else if (Pressed(left, "primaryButton")) Expression(buttonX);
                else if (Pressed(left, "secondaryButton")) Expression(buttonY);
            }
            Stick(0, right, dir => Expression(Pick(rightStick, dir)));
            Stick(1, left, dir => Expression(Pick(leftStick, dir)));
        }

        static bool Pressed(XRController c, string button)
        {
            var b = c != null ? c.TryGetChildControl<ButtonControl>(button) : null;
            return b != null && b.wasPressedThisFrame;
        }

        /// <summary>Fires once per flick: the stick has to come back near the middle before the next one.</summary>
        void Stick(int i, XRController c, Action<int> fire)
        {
            var axis = c != null ? (c.TryGetChildControl<Vector2Control>("thumbstick") ?? c.TryGetChildControl<Vector2Control>("primary2DAxis")) : null;
            if (axis == null) return;
            Vector2 v = axis.ReadValue();
            if (v.magnitude < release) { armed[i] = true; return; }
            if (!armed[i] || v.magnitude < flick || Time.unscaledTime < readyAt) return;
            armed[i] = false; readyAt = Time.unscaledTime + cooldown;
            int dir = Mathf.Abs(v.y) >= Mathf.Abs(v.x) ? (v.y > 0 ? 0 : 1) : (v.x < 0 ? 2 : 3);
            fire(dir);
        }

        static string Pick(Four f, int dir) => dir == 0 ? f.up : dir == 1 ? f.down : dir == 2 ? f.left : f.right;

        void Expression(string moodOrName)
        {
            if (string.IsNullOrEmpty(moodOrName) || player == null) return;
            if (Array.IndexOf(ExpressionLibrary.Moods, moodOrName) >= 0)
                player.PlayMood(moodOrName, ExpressionPlayer.Target.Both, true, moodOrName == "Dance" ? 999f : flickMaxSeconds);
            else player.Play(moodOrName);
            director.BuzzBoth(0.3f, 0.08f);
        }

        static void Say(string what) { LastAction = what; LastActionTime = Time.unscaledTime; Debug.Log("Reachoreo: " + what); }

    }
}
