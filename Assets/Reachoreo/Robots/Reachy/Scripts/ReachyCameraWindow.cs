using UnityEngine;
using UnityEngine.UI;

namespace Reachoreo
{
    /// <summary>
    /// "What the Reachy sees": a camera in the virtual Reachy's head (it moves with the head, so in Follow me it
    /// looks where you look), shown on a floating window to your front-left. Pressing the right thumbstick in shows / hides it.
    /// It follows the real Reachy that's connected (B first, as it's the one you dance with), else Reachy A.
    /// The window stays in the room rather than on your face, which is easier on the eyes; it renders at 30 fps.
    /// </summary>
    [DefaultExecutionOrder(980)]
    public class ReachyCameraWindow : MonoBehaviour
    {
        public Vector2Int resolution = new Vector2Int(640, 400);
        public float fieldOfView = 70f;
        [Tooltip("Window position in the room (you stand at the origin facing +Z).")]
        public Vector3 windowPosition = new Vector3(-0.85f, 1.55f, 1.25f);

        public bool Visible { get; private set; }

        PerformanceDirector director;
        Camera cam;
        RenderTexture rt;
        Canvas window;
        TMPro.TextMeshProUGUI caption;
        ReachyRig following;
        Transform eye;
        int frame;

        void Awake() { director = GetComponent<PerformanceDirector>(); }

        public void Toggle() => SetVisible(!Visible);

        public void SetVisible(bool on)
        {
            if (on && window == null) Build();
            Visible = on;
            if (window != null) window.gameObject.SetActive(on);
            if (cam != null) cam.enabled = false;   // rendered by hand in LateUpdate
            Debug.Log($"Reachoreo: robot view {(on ? "on" : "off")}");
        }

        void Build()
        {
            rt = new RenderTexture(resolution.x, resolution.y, 24) { name = "Reachy view" };
            var go = new GameObject("Reachy Eye Camera");
            cam = go.AddComponent<Camera>();
            cam.targetTexture = rt; cam.fieldOfView = fieldOfView; cam.nearClipPlane = 0.03f; cam.farClipPlane = 60f;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.enabled = false;
            int ui = LayerMask.NameToLayer("UI");
            if (ui >= 0) cam.cullingMask &= ~(1 << ui);

            var place = GetComponentInParent<PlaceRig>();
            Transform anchor = place != null ? place.transform : transform;
            var rot = Quaternion.LookRotation(new Vector3(windowPosition.x, 0f, windowPosition.z).normalized, Vector3.up);
            window = UiKit.WorldCanvas(anchor, "Reachy View", new Vector2(700, 520), windowPosition, rot);
            var panel = UiKit.Panel(window.transform, "Frame", UiKit.Bg, 14, 8); UiKit.Stretch(panel);
            var head = UiKit.HStack(panel, "Title", 10); UiKit.Size(head, h: 34);
            foreach (var (sp, c) in new[] { (UiKit.Circle, UiKit.Coral), ((Sprite)null, UiKit.Warn), (UiKit.Triangle, UiKit.Teal) })
            {
                var d = UiKit.Box(head, "Shape"); UiKit.Size(d, 16, 16);
                var im = d.gameObject.AddComponent<Image>(); im.sprite = sp; im.color = c; im.raycastTarget = false;
            }
            UiKit.Size(UiKit.Text(head, "What the Reachy sees", 26, UiKit.Ink, true), flexW: 1, h: 34);
            UiKit.Deco(panel, null, UiKit.Coral, new Vector2(0, 6), Vector2.zero).rectTransform.SetTopStrip();
            var imgGo = new GameObject("Image", typeof(RectTransform)); imgGo.transform.SetParent(panel, false);
            var img = imgGo.AddComponent<RawImage>(); img.texture = rt; img.raycastTarget = false;
            UiKit.Size(img, h: 400, flexW: 1);
            caption = UiKit.Text(panel, "", 20, UiKit.Mute); UiKit.Size(caption, h: 30);
        }

        ReachyRig Pick()
        {
            var robots = director != null ? director.robots : null;
            if (robots == null) return null;
            var link = director.link;
            bool realB = link != null && ReachyLink.Enabled && link.b.connected, realA = link != null && ReachyLink.Enabled && link.a.connected;
            if (realB && robots.reachyB != null && robots.reachyB.isActiveAndEnabled) return robots.reachyB;
            if (realA && robots.reachyA != null && robots.reachyA.isActiveAndEnabled) return robots.reachyA;
            if (robots.reachyB != null && robots.reachyB.isActiveAndEnabled) return robots.reachyB;
            return robots.reachyA != null && robots.reachyA.isActiveAndEnabled ? robots.reachyA : null;
        }

        void LateUpdate()
        {
            if (!Visible || cam == null) return;
            var rig = Pick();
            if (rig != following) { following = rig; eye = rig != null ? rig.HeadBone : null; }
            if (rig == null || eye == null || !rig.IsReady) { caption.text = "No Reachy here"; return; }

            // The robot faces its root's +Z; the head's turn, nod and tilt are the bone's rotation since rest.
            Quaternion headTurn = eye.rotation * Quaternion.Inverse(rig.HeadRestRotation);
            Vector3 fwd = headTurn * rig.transform.forward, up = headTurn * rig.transform.up;
            float scale = rig.transform.lossyScale.y;
            cam.transform.SetPositionAndRotation(eye.position + up * (0.10f * scale) + fwd * (0.09f * scale), Quaternion.LookRotation(fwd, up));

            string who = rig == director.robots.reachyB ? "Reachy B" : "Reachy A";
            string act = Time.unscaledTime - ControllerExpressionInput.LastActionTime < 4f ? "  ·  " + ControllerExpressionInput.LastAction : "";
            caption.text = who + act + "   (press the right stick to close)";

            if ((frame++ & 1) == 0) cam.Render();   // 30 fps is plenty for a window
        }

        void OnDestroy() { if (rt != null) rt.Release(); }
    }
}
