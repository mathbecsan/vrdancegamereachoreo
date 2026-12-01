using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Reachoreo
{
    /// <summary>
    /// The menu's sounds, synthesized at start (no audio files): a soft tick when you point at something, a click when
    /// you press it, a rising chime to confirm or start, a falling one to go back, an airy sweep between screens.
    /// They play from the menu panel, at the "Menu sounds" volume.
    /// </summary>
    public static class UiSounds
    {
        public enum Kind { Hover, Click, Confirm, Back, Whoosh, Open, Close, Tick, Go }

        const int Rate = 44100;
        static AudioSource src;
        static readonly Dictionary<Kind, AudioClip> clips = new Dictionary<Kind, AudioClip>();
        static float lastHover, lastAny;

        public static void Attach(Transform at)
        {
            if (src != null) return;
            var go = new GameObject("Menu Sounds");
            go.transform.SetParent(at, false);
            src = go.AddComponent<AudioSource>();
            src.playOnAwake = false; src.spatialBlend = 0.35f; src.dopplerLevel = 0f; src.ignoreListenerPause = true;
        }

        public static void Play(Kind k, float volume = 1f)
        {
            if (src == null || !src.isActiveAndEnabled) return;
            float now = Time.unscaledTime;
            if (k == Kind.Hover || k == Kind.Tick) { if (now - lastHover < 0.06f || now - lastAny < 0.04f) return; lastHover = now; }
            else lastAny = now;
            src.PlayOneShot(Clip(k), volume * GameSession.UiVolume);
        }

        static AudioClip Clip(Kind k)
        {
            if (clips.TryGetValue(k, out var c) && c != null) return c;
            float[] d = k switch
            {
                Kind.Hover => Tone(0.045f, 0.16f, (t, i) => Sin(1760f, t) + 0.35f * Sin(2640f, t), 0.002f, 70f),
                Kind.Click => Mix(Tone(0.09f, 0.32f, (t, i) => Sin(880f, t) + 0.6f * Sin(1320f, t), 0.001f, 45f), Noise(0.006f, 0.25f)),
                Kind.Confirm => Mix(Note(660f, 0f, 0.12f, 0.24f), Note(880f, 0.055f, 0.12f, 0.24f), Note(1320f, 0.11f, 0.18f, 0.22f)),
                Kind.Back => Mix(Note(990f, 0f, 0.1f, 0.22f), Note(660f, 0.06f, 0.16f, 0.22f)),
                Kind.Whoosh => Sweep(0.26f, 0.22f, 300f, 2600f),
                Kind.Open => Tone(0.2f, 0.2f, (t, i) => Sin(420f + 900f * t, t), 0.02f, 14f),
                Kind.Close => Tone(0.18f, 0.18f, (t, i) => Sin(1100f - 900f * t, t), 0.01f, 16f),
                Kind.Tick => Tone(0.03f, 0.3f, (t, i) => Sin(2400f, t), 0.001f, 120f),
                _ => Mix(Note(523f, 0f, 0.45f, 0.18f), Note(659f, 0.04f, 0.45f, 0.18f), Note(784f, 0.08f, 0.5f, 0.18f), Note(1046f, 0.14f, 0.5f, 0.14f)),
            };
            c = AudioClip.Create("ui " + k, d.Length, 1, Rate, false);
            c.SetData(d, 0);
            clips[k] = c;
            return c;
        }

        static float Sin(float hz, float t) => Mathf.Sin(2f * Mathf.PI * hz * t);

        // A sound of 'len' seconds: f(t) shaped by a quick attack and an exponential decay.
        static float[] Tone(float len, float amp, System.Func<float, int, float> f, float attack, float decay)
        {
            int n = Mathf.CeilToInt(len * Rate); var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float env = Mathf.Clamp01(t / Mathf.Max(attack, 1e-4f)) * Mathf.Exp(-decay * t) * Mathf.Clamp01((len - t) / 0.01f);
                d[i] = amp * env * f(t, i);
            }
            return d;
        }

        // A soft bell (sine plus a little triangle) starting at 'at' seconds.
        static float[] Note(float hz, float at, float len, float amp)
        {
            int off = Mathf.CeilToInt(at * Rate);
            var tone = Tone(len, amp, (t, i) => 0.8f * Sin(hz, t) + 0.2f * (2f * Mathf.Abs(2f * Mathf.Repeat(hz * t, 1f) - 1f) - 1f), 0.003f, 9f / len);
            var d = new float[off + tone.Length];
            System.Array.Copy(tone, 0, d, off, tone.Length);
            return d;
        }

        static float[] Noise(float len, float amp)
        {
            var r = new System.Random(7); int n = Mathf.CeilToInt(len * Rate); var d = new float[n];
            for (int i = 0; i < n; i++) d[i] = amp * (float)(r.NextDouble() * 2 - 1) * (1f - i / (float)n);
            return d;
        }

        // Air through a filter that opens and closes: the "page turning" between screens.
        static float[] Sweep(float len, float amp, float f0, float f1)
        {
            var r = new System.Random(3); int n = Mathf.CeilToInt(len * Rate); var d = new float[n];
            float y = 0f;
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n, fc = Mathf.Lerp(f0, f1, Mathf.Sin(Mathf.PI * u));
                float a = 1f - Mathf.Exp(-2f * Mathf.PI * fc / Rate);
                y += a * ((float)(r.NextDouble() * 2 - 1) - y);
                d[i] = amp * Mathf.Sin(Mathf.PI * u) * y * 2.2f;
            }
            return d;
        }

        static float[] Mix(params float[][] parts)
        {
            int n = 0; foreach (var p in parts) n = Mathf.Max(n, p.Length);
            var d = new float[n];
            foreach (var p in parts) for (int i = 0; i < p.Length; i++) d[i] += p[i];
            return d;
        }
    }

    /// <summary>
    /// Makes a button feel alive: it grows a little and a yellow bar slides in on its left edge when you point at it
    /// (with a soft tick and a light buzz in the controller), dips when you press, and pops in when its screen opens.
    /// Runs on unscaled time, so it works while the dance is paused.
    /// </summary>
    public class ButtonFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
    {
        public UiSounds.Kind clickSound = UiSounds.Kind.Click;
        public float hoverScale = 1.035f;
        public bool accent = true;

        Selectable sel;
        RectTransform bar;
        CanvasGroup group;
        bool hover, down;
        float scale = 1f, punch, barW, appearT = -1f, appearDelay;

        public static readonly Color Accent = new Color(0.98f, 0.79f, 0.20f, 1f);

        void Awake()
        {
            sel = GetComponent<Selectable>();
            if (accent)
            {
                bar = UiKit.Box(transform, "Hover Bar");
                bar.anchorMin = new Vector2(0f, 0.14f); bar.anchorMax = new Vector2(0f, 0.86f); bar.pivot = new Vector2(0f, 0.5f);
                bar.anchoredPosition = new Vector2(4f, 0f); bar.sizeDelta = new Vector2(0f, 0f);
                var img = bar.gameObject.AddComponent<Image>(); img.color = Accent; img.raycastTarget = false;
                bar.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            }
        }

        bool Live => sel == null || sel.IsInteractable();

        Image tintImg; Color tintTarget; bool tinting;

        /// <summary>Glide the button's colour to 'c' (selected / not selected) instead of snapping.</summary>
        public void Tint(Color c)
        {
            if (tintImg == null) tintImg = sel != null ? sel.targetGraphic as Image : GetComponent<Image>();
            if (tintImg == null) return;
            if (!isActiveAndEnabled) { tintImg.color = c; tinting = false; return; }
            tintTarget = c; tinting = true;
        }

        public void OnPointerEnter(PointerEventData e)
        {
            if (!Live) return;
            hover = true;
            UiSounds.Play(UiSounds.Kind.Hover);
            Buzz(e, 0.12f, 0.02f);
        }

        public void OnPointerExit(PointerEventData e) { hover = false; down = false; }
        public void OnPointerDown(PointerEventData e) { if (Live) down = true; }
        public void OnPointerUp(PointerEventData e) { down = false; }

        public void OnPointerClick(PointerEventData e)
        {
            if (!Live) return;
            punch = 1f;
            UiSounds.Play(clickSound);
            Buzz(e, 0.3f, 0.04f);
        }

        static void Buzz(PointerEventData e, float amp, float dur)
        {
            if (e is UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceEventData td &&
                td.interactor is UnityEngine.XR.Interaction.Toolkit.Interactors.XRBaseInputInteractor x)
                x.SendHapticImpulse(amp, dur);
        }

        /// <summary>Pop in after 'delay' seconds (when the screen it's on opens).</summary>
        public void Appear(float delay)
        {
            if (group == null) group = UiAnim.Group(this);
            appearT = 0f; appearDelay = delay; group.alpha = 0f;
            transform.localScale = Vector3.one * 0.88f;
        }

        void OnDisable()
        {
            hover = down = false; scale = 1f; punch = 0f; barW = 0f;
            if (appearT >= 0f) { appearT = -1f; if (group != null) group.alpha = 1f; }
            transform.localScale = Vector3.one;
            if (bar != null) bar.sizeDelta = new Vector2(0f, 0f);
        }

        void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            bool live = Live;
            if (!live) hover = down = false;
            float target = down ? 0.965f : hover ? hoverScale : 1f;
            scale = Mathf.Lerp(scale, target, 1f - Mathf.Exp(-dt * 20f));
            punch = Mathf.Max(0f, punch - dt * 6f);
            float s = scale * (1f + 0.04f * Mathf.Sin(punch * Mathf.PI) * punch);

            if (appearT >= 0f)
            {
                appearT += dt;
                float k = Mathf.Clamp01((appearT - appearDelay) / 0.3f);
                s *= Mathf.LerpUnclamped(0.88f, 1f, UiAnim.OutBack(k));
                if (group != null) group.alpha = Mathf.Clamp01(k * 1.8f);
                if (k >= 1f) { appearT = -1f; if (group != null) group.alpha = 1f; }
            }
            transform.localScale = new Vector3(s, s, 1f);

            if (tinting && tintImg != null)
            {
                tintImg.color = Color.Lerp(tintImg.color, tintTarget, 1f - Mathf.Exp(-dt * 14f));
                if (Mathf.Abs(tintImg.color.r - tintTarget.r) + Mathf.Abs(tintImg.color.g - tintTarget.g) + Mathf.Abs(tintImg.color.b - tintTarget.b) < 0.004f) { tintImg.color = tintTarget; tinting = false; }
            }

            if (bar != null)
            {
                barW = Mathf.Lerp(barW, hover ? 9f : 0f, 1f - Mathf.Exp(-dt * 22f));
                bar.sizeDelta = new Vector2(barW, 0f);
            }
        }
    }

    /// <summary>Easing curves and small coroutines for moving and fading panels (all on unscaled time).</summary>
    public static class UiAnim
    {
        public static float OutCubic(float k) { k = 1f - Mathf.Clamp01(k); return 1f - k * k * k; }
        public static float InCubic(float k) { k = Mathf.Clamp01(k); return k * k * k; }
        public static float OutBack(float k) { k = Mathf.Clamp01(k); const float c = 1.7f; float x = k - 1f; return 1f + (c + 1f) * x * x * x + c * x * x; }

        public static CanvasGroup Group(Component c) { var g = c.GetComponent<CanvasGroup>(); return g != null ? g : c.gameObject.AddComponent<CanvasGroup>(); }

        /// <summary>Scale from 'from' and fade in over 'time'.</summary>
        public static IEnumerator PopIn(Transform t, float time = 0.24f, float from = 0.9f)
        {
            var g = Group(t);
            for (float e = 0f; e < time; e += Time.unscaledDeltaTime)
            {
                float k = e / time;
                g.alpha = OutCubic(k);
                t.localScale = Vector3.one * Mathf.LerpUnclamped(from, 1f, OutBack(k));
                yield return null;
            }
            g.alpha = 1f; t.localScale = Vector3.one;
        }
    }

    /// <summary>
    /// Bauhaus-style shapes behind the menu: a big circle, a half disc, a square and a bar in the primary colours,
    /// drifting slowly; on every new screen they glide to a new arrangement, so moving between screens feels like
    /// one continuous space.
    /// </summary>
    public class MenuDecor : MonoBehaviour
    {
        class Shape { public RectTransform rt; public Vector2 home, target, cur; public float rotSpeed, phase, rot, targetRot; }
        readonly List<Shape> shapes = new List<Shape>();

        public void Add(RectTransform rt, float rotSpeed)
        {
            var s = new Shape { rt = rt, home = rt.anchoredPosition, rotSpeed = rotSpeed, phase = Random.value * 10f };
            s.target = s.cur = s.home;
            shapes.Add(s);
        }

        /// <summary>A new screen: each shape moves to its own place for that screen (same screen, same layout).</summary>
        public void SetScreen(string id)
        {
            var r = new System.Random(id.GetHashCode());
            foreach (var s in shapes)
            {
                s.target = s.home + new Vector2((float)(r.NextDouble() * 2 - 1) * 90f, (float)(r.NextDouble() * 2 - 1) * 60f);
                s.targetRot = (float)(r.NextDouble() * 2 - 1) * 25f;
            }
        }

        void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f), t = Time.unscaledTime;
            foreach (var s in shapes)
            {
                s.cur = Vector2.Lerp(s.cur, s.target, 1f - Mathf.Exp(-dt * 3.5f));
                s.rot = Mathf.Lerp(s.rot, s.targetRot, 1f - Mathf.Exp(-dt * 3.5f));
                s.rt.anchoredPosition = s.cur + new Vector2(Mathf.Sin(t * 0.21f + s.phase) * 8f, Mathf.Cos(t * 0.17f + s.phase) * 6f);
                s.rt.localRotation = Quaternion.Euler(0f, 0f, s.rot + t * s.rotSpeed);
            }
        }
    }

    /// <summary>A heart drawn from two circles and a turned square; red when on, a faint outline-grey when off,
    /// with a little pop when it changes.</summary>
    public class HeartIcon : MonoBehaviour
    {
        Image[] parts;
        bool on, first = true;
        float pop;
        public Color onColor = new Color(0.90f, 0.29f, 0.22f, 1f), offColor = new Color(0.96f, 0.93f, 0.86f, 0.28f);

        public static HeartIcon Make(Transform parent, float size)
        {
            var root = UiKit.Box(parent, "Heart"); root.sizeDelta = new Vector2(size, size);
            var h = root.gameObject.AddComponent<HeartIcon>();
            Image Part(Sprite sp, Vector2 sz, Vector2 pos, float angle)
            {
                var r = UiKit.Box(root, "Part"); r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
                r.sizeDelta = sz; r.anchoredPosition = pos; r.localRotation = Quaternion.Euler(0, 0, angle);
                var i = r.gameObject.AddComponent<Image>(); i.sprite = sp; i.raycastTarget = false;
                return i;
            }
            float c = size * 0.56f;
            h.parts = new[]
            {
                Part(null, new Vector2(c, c), new Vector2(0f, -size * 0.12f), 45f),
                Part(UiKit.Circle, new Vector2(c, c), new Vector2(-size * 0.2f, size * 0.08f), 0f),
                Part(UiKit.Circle, new Vector2(c, c), new Vector2(size * 0.2f, size * 0.08f), 0f),
            };
            h.Set(false);
            return h;
        }

        public void Set(bool value)
        {
            if (!first && value != on) pop = 1f;
            first = false; on = value;
            foreach (var p in parts) p.color = on ? onColor : offColor;
        }

        void Update()
        {
            if (pop <= 0f) return;
            pop = Mathf.Max(0f, pop - Time.unscaledDeltaTime * 4f);
            transform.localScale = Vector3.one * (1f + 0.45f * Mathf.Sin(pop * Mathf.PI) * pop);
        }
    }

    /// <summary>Glides to sit beside a target (the selected filter, the chosen tab): a marker that moves, never jumps.</summary>
    public class UiMarker : MonoBehaviour
    {
        public RectTransform target;
        public Vector2 offset;
        RectTransform rt;
        bool placed;

        void Awake() { rt = (RectTransform)transform; }

        void LateUpdate()
        {
            if (target == null || !target.gameObject.activeInHierarchy) return;
            var parent = (RectTransform)rt.parent;
            Vector3 local = parent.InverseTransformPoint(target.TransformPoint(target.rect.center));
            var want = new Vector2(local.x, local.y) + offset;
            float h = target.rect.height * 0.7f;
            if (!placed) { rt.anchoredPosition = want; rt.sizeDelta = new Vector2(rt.sizeDelta.x, h); placed = true; return; }
            float k = 1f - Mathf.Exp(-Mathf.Min(Time.unscaledDeltaTime, 0.05f) * 16f);
            rt.anchoredPosition = Vector2.Lerp(rt.anchoredPosition, want, k);
            rt.sizeDelta = new Vector2(rt.sizeDelta.x, Mathf.Lerp(rt.sizeDelta.y, h, k));
        }
    }
}
