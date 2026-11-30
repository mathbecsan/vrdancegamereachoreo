using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace Reachoreo
{
    /// <summary>
    /// Hands and Touch controllers, interchangeable: pick up a controller and its ray clicks the menus with the
    /// trigger; put it down and your hand takes over (pinch to click). XRI's XRInputModalityManager does the
    /// switching per hand, instantly; this keeps it on, tells the game which one you're using, and logs each
    /// switch and each menu click to the headset log (so problems can be seen with adb logcat).
    /// A / X also click the button the controller points at, like the trigger.
    /// The template's jump, gravity and stick movement are turned off: in a dance game you move with your body,
    /// and a button press must never lift or slide you.
    /// </summary>
    [DefaultExecutionOrder(-60)]
    public class InputModes : MonoBehaviour
    {
        public enum Mode { None, Hands, Controllers }

        public static Mode Left { get; private set; }
        /// <summary>True on a frame where A or X clicked a menu button (so A doesn't also turn the coach).</summary>
        public static bool ButtonClickedUi { get; private set; }
        public static Mode Right { get; private set; }

        /// <summary>Plain words for the menus: "Controllers", "Hands", "Left controller, right hand"...</summary>
        public static string Describe()
        {
            if (Left == Right) return Left == Mode.None ? "Nothing seen yet" : Left.ToString();
            string W(Mode m) => m == Mode.Controllers ? "controller" : m == Mode.Hands ? "hand" : "nothing";
            return $"Left {W(Left)}, right {W(Right)}";
        }

        XRInputModalityManager modality;
        XRUIInputModule ui;
        NearFarInteractor leftRay, rightRay;

        void Awake()
        {
            var cam = Camera.main;
            var origin = cam != null && cam.transform.parent != null ? cam.transform.parent.parent : null;
            modality = origin != null ? origin.GetComponent<XRInputModalityManager>() : FindFirstObjectByType<XRInputModalityManager>();
            if (origin != null)
            {
                var loco = origin.Find("Locomotion");
                if (loco != null) loco.gameObject.SetActive(false);
                var cc = origin.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
            }
            if (modality == null) { Debug.LogWarning("Reachoreo: no XRInputModalityManager, hands/controllers won't switch"); return; }
            if (modality.leftController != null) leftRay = modality.leftController.GetComponentInChildren<NearFarInteractor>(true);
            if (modality.rightController != null) rightRay = modality.rightController.GetComponentInChildren<NearFarInteractor>(true);
            modality.enabled = true;
            modality.trackedHandModeStarted.AddListener(() => Set("hands"));
            modality.motionControllerModeStarted.AddListener(() => Set("controllers"));
            modality.trackedHandModeEnded.AddListener(() => Set("hands ended"));
            modality.motionControllerModeEnded.AddListener(() => Set("controllers ended"));
            Read();
        }

        void Start()
        {
            ui = FindFirstObjectByType<XRUIInputModule>();
            if (ui != null)
            {
                ui.enableXRInput = true;
                ui.pointerClick += OnClick;
            }
            else Debug.LogWarning("Reachoreo: no XRUIInputModule, the menus can't be clicked in VR");
        }

        void OnDestroy() { if (ui != null) ui.pointerClick -= OnClick; }

        void Update()
        {
            ButtonClickedUi = false;
            if (modality == null) return;
            Read();
            if (Left == Mode.Controllers) ButtonClick(UnityEngine.InputSystem.CommonUsages.LeftHand, leftRay, "left controller (X)");
            if (Right == Mode.Controllers) ButtonClick(UnityEngine.InputSystem.CommonUsages.RightHand, rightRay, "right controller (A)");
        }

        void ButtonClick(InternedString side, NearFarInteractor ray, string who)
        {
            var dev = InputSystem.GetDevice<XRController>(side);
            var b = dev != null ? dev.TryGetChildControl<ButtonControl>("primaryButton") : null;
            if (b == null || !b.wasPressedThisFrame || ray == null || !ray.isActiveAndEnabled) return;
            if (!ray.TryGetCurrentUIRaycastResult(out var hit) || hit.gameObject == null) return;
            var es = EventSystem.current;
            if (es == null) return;
            var data = new PointerEventData(es) { pointerCurrentRaycast = hit, pointerPressRaycast = hit, position = hit.screenPosition };
            var target = ExecuteEvents.ExecuteHierarchy(hit.gameObject, data, ExecuteEvents.pointerClickHandler);
            ButtonClickedUi = target != null;
            Debug.Log($"Reachoreo: menu click on '{(target != null ? target.name : hit.gameObject.name)}' by {who}");
        }

        void Read()
        {
            Left = Of(modality.leftController, modality.leftHand);
            Right = Of(modality.rightController, modality.rightHand);
        }

        static Mode Of(GameObject ctrl, GameObject hand)
        {
            if (ctrl != null && ctrl.activeInHierarchy) return Mode.Controllers;
            if (hand != null && hand.activeInHierarchy) return Mode.Hands;
            return Mode.None;
        }

        void Set(string what)
        {
            Read();
            Debug.Log($"Reachoreo: input -> {what} (now: {Describe()})");
        }

        void OnClick(GameObject target, PointerEventData data)
        {
            string by = data is TrackedDeviceEventData td && td.interactor is Component c ? c.transform.parent.name : "?";
            Debug.Log($"Reachoreo: menu click on '{(target != null ? target.name : "nothing")}' by {by}");
        }
    }
}
