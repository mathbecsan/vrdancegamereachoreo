using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Reachoreo
{
    /// <summary>
    /// The colourful feedback around the coach while you dance (with the coach or freestyle):
    ///   - each count's rating (Excellent, Great, Nice, OK, Miss) pops up beside the coach's head and shoulders,
    ///     left and right in turn, then floats up and fades;
    ///   - the combo, big, beside the coach, with the Fever bar filling to x2 points;
    ///   - the score above the coach, counting up;
    ///   - the song timer at the coach's feet: time and a bar that fills to the end of the song.
    /// Everything stands in the room near the coach (not stuck to your view) and faces you.
    /// Reachoreo's own look: rounded badges in bright gradients; genre mechanics only.
    /// </summary>
    [DefaultExecutionOrder(1200)]
    public class DanceFeedback : MonoBehaviour
    {
        PerformanceDirector director;
        Transform room, spot;
        Canvas scoreC, comboC, timerC;
        TextMeshProUGUI scoreT, comboT, comboLabel, feverT, timeT, titleT;
        RectTransform feverFill, timeFill;
        Image feverImg, timeImg;
        float shownPoints, comboPulse;
        int side;
        bool built;

        class Pop { public Canvas c; public RectTransform root; public float t; public Vector3 basePos; public CanvasGroup g; }
        readonly List<Pop> pops = new List<Pop>();

        static readonly Dictionary<string, (Color top, Color bottom)> Colors = new Dictionary<string, (Color, Color)>
        {
            { "Excellent", (new Color(1f, 0.86f, 0.22f), new Color(1f, 0.36f, 0.62f)) },
            { "Great", (new Color(0.98f, 0.36f, 0.88f), new Color(0.56f, 0.36f, 1f)) },
            { "Nice", (new Color(0.25f, 0.92f, 1f), new Color(0.3f, 0.56f, 1f)) },
            { "OK", (new Color(0.66f, 1f, 0.36f), new Color(0.24f, 0.8f, 0.46f)) },
            { "Miss", (new Color(0.8f, 0.8f, 0.86f), new Color(0.55f, 0.55f, 0.62f)) },
        };

        void Start()
        {
            director = GetComponent<PerformanceDirector>();
            var place = GetComponentInParent<PlaceRig>(); if (place == null) place = FindFirstObjectByType<PlaceRig>();
            if (director == null || place == null || place.coach == null) { enabled = false; return; }
            room = place.transform; spot = place.coach;
            director.Judged += OnJudged;
        }

        void OnDestroy() { if (director != null) director.Judged -= OnJudged; }

        // Positions around the coach, in the room's space (you stand at the origin facing +Z; the coach is ahead).
        Vector3 Around(float right, float up, float toward = 0f)
        {
            Vector3 p = room.InverseTransformPoint(spot.position);
            return p + new Vector3(right, up, -toward);
        }
        Quaternion FacingYou(Vector3 local, float tilt = 0f)
        {
            var flat = new Vector3(local.x, 0f, local.z);
            return Quaternion.LookRotation(flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.forward, Vector3.up) * Quaternion.Euler(tilt, 0f, 0f);
        }

        void Build()
        {
            built = true;
            // Score, above the coach.
            var sp = Around(0f, 2.25f);
            scoreC = UiKit.WorldCanvas(room, "Score", new Vector2(800, 150), sp, FacingYou(sp));
            var sb = UiKit.Box(scoreC.transform, "Score"); UiKit.Stretch(sb);
            scoreT = UiKit.Text(sb, "0", 96, Color.white, true, TextAlignmentOptions.Center); UiKit.Stretch((RectTransform)scoreT.transform);
            Gradient(scoreT, new Color(1f, 0.95f, 0.55f), new Color(1f, 0.55f, 0.3f)); Outline(scoreT, 0.22f);

            // Combo and fever, to the coach's side.
            var cp = Around(0.95f, 1.0f);
            comboC = UiKit.WorldCanvas(room, "Combo", new Vector2(420, 460), cp, FacingYou(cp));
            var col = UiKit.VStack(comboC.transform, "Combo", 0, 0, TextAnchor.MiddleCenter); UiKit.Stretch(col);
            comboT = UiKit.Text(col, "", 190, Color.white, true, TextAlignmentOptions.Center); UiKit.Size(comboT, h: 220);
            Outline(comboT, 0.25f);
            comboLabel = UiKit.Text(col, "COMBO", 54, Color.white, true, TextAlignmentOptions.Center); UiKit.Size(comboLabel, h: 70);
            Outline(comboLabel, 0.25f);
            var bar = UiKit.Box(col, "Fever"); UiKit.Size(bar, 340, 30);
            UiKit.Fill(bar, new Color(0.1f, 0.08f, 0.16f, 0.85f));
            feverFill = UiKit.Box(bar, "Fill"); feverFill.anchorMin = Vector2.zero; feverFill.anchorMax = new Vector2(0f, 1f); feverFill.offsetMin = feverFill.offsetMax = Vector2.zero;
            feverImg = UiKit.Fill(feverFill, new Color(1f, 0.4f, 0.7f));
            feverT = UiKit.Text(col, "", 40, Color.white, true, TextAlignmentOptions.Center); UiKit.Size(feverT, h: 56);
            Outline(feverT, 0.25f);

            // Song timer, at the coach's feet, tilted up toward you.
            var tp = Around(0f, 0.18f, 0.55f);
            timerC = UiKit.WorldCanvas(room, "Timer", new Vector2(1300, 150), tp, FacingYou(tp, 55f));
            var tcol = UiKit.VStack(timerC.transform, "Timer", 6, 0, TextAnchor.MiddleCenter); UiKit.Stretch(tcol);
            var trow = UiKit.HStack(tcol, "Text", 10, 0, TextAnchor.MiddleCenter); UiKit.Size(trow, h: 60, flexW: 1);
            titleT = UiKit.Text(trow, "", 40, Color.white, true, TextAlignmentOptions.MidlineLeft); UiKit.Size(titleT, flexW: 1, h: 60); Outline(titleT, 0.2f);
            timeT = UiKit.Text(trow, "", 44, Color.white, true, TextAlignmentOptions.MidlineRight); UiKit.Size(timeT, 300, 60); Outline(timeT, 0.2f);
            var track = UiKit.Box(tcol, "Track"); UiKit.Size(track, 1240, 36);
            UiKit.Fill(track, new Color(0.1f, 0.08f, 0.16f, 0.85f));
            timeFill = UiKit.Box(track, "Fill"); timeFill.anchorMin = Vector2.zero; timeFill.anchorMax = new Vector2(0f, 1f); timeFill.offsetMin = timeFill.offsetMax = Vector2.zero;
            timeImg = UiKit.Fill(timeFill, new Color(0.3f, 0.9f, 1f));
        }

        static void Gradient(TextMeshProUGUI t, Color top, Color bottom)
        {
            t.enableVertexGradient = true; t.color = Color.white;
            t.colorGradient = new VertexGradient(top, top, bottom, bottom);
        }

        static void Outline(TextMeshProUGUI t, float width)
        {
            t.outlineWidth = width; t.outlineColor = new Color32(30, 12, 48, 255);
        }

        void OnJudged(string rating, int combo, int gained)
        {
            if (!built) Build();
            comboPulse = 1f;
            side ^= 1;
            var basePos = Around(side == 0 ? -0.62f : 0.62f, 1.72f + Random.Range(-0.1f, 0.12f));
            var c = UiKit.WorldCanvas(room, "Rating " + rating, new Vector2(560, 170), basePos, FacingYou(basePos) * Quaternion.Euler(0f, 0f, Random.Range(-8f, 8f)));
            var root = (RectTransform)c.transform;
            var g = c.gameObject.AddComponent<CanvasGroup>();
            var (top, bottom) = Colors.TryGetValue(rating, out var cc) ? cc : Colors["OK"];
            var border = UiKit.Box(c.transform, "Border"); UiKit.Stretch(border); UiKit.Fill(border, Color.Lerp(top, bottom, 0.5f));
            var badge = UiKit.Box(c.transform, "Badge"); UiKit.Stretch(badge, 8); UiKit.Fill(badge, new Color(0.08f, 0.05f, 0.14f, 0.9f));
            string word = rating == "OK" ? "OK" : rating.ToUpperInvariant() + (rating == "Miss" ? "" : "!");
            var t = UiKit.Text(badge, word, rating == "Excellent" ? 92 : 100, Color.white, true, TextAlignmentOptions.Center); UiKit.Stretch((RectTransform)t.transform);
            t.enableAutoSizing = true; t.fontSizeMin = 40; t.fontSizeMax = 104;
            Gradient(t, top, bottom); Outline(t, 0.18f);
            if (gained > 0)
            {
                var pts = UiKit.Text(c.transform, "+" + gained, 46, Color.white, true, TextAlignmentOptions.Center);
                var prt = (RectTransform)pts.transform; prt.anchorMin = new Vector2(0f, 0f); prt.anchorMax = new Vector2(1f, 0f); prt.sizeDelta = new Vector2(0f, 60f); prt.anchoredPosition = new Vector2(0f, -40f);
                Gradient(pts, Color.white, top); Outline(pts, 0.25f);
            }
            pops.Add(new Pop { c = c, root = root, t = 0f, basePos = basePos, g = g });
            while (pops.Count > 6) { Destroy(pops[0].c.gameObject); pops.RemoveAt(0); }
        }

        void Update()
        {
            if (director == null) return;
            var st = director.state;
            bool show = director.section != null && (st == PerformanceDirector.State.Playing || st == PerformanceDirector.State.Paused || st == PerformanceDirector.State.CountIn);
            if (show && !built) Build();
            if (!built) return;
            scoreC.gameObject.SetActive(show); comboC.gameObject.SetActive(show); timerC.gameObject.SetActive(show);
            for (int i = pops.Count - 1; i >= 0; i--)
            {
                var p = pops[i];
                p.t += Time.deltaTime;
                float s = p.t < 0.12f ? Mathf.Lerp(0.3f, 1.25f, p.t / 0.12f) : p.t < 0.24f ? Mathf.Lerp(1.25f, 1f, (p.t - 0.12f) / 0.12f) : 1f;
                p.root.localScale = Vector3.one * 0.001f * s;
                p.root.localPosition = p.basePos + Vector3.up * (0.3f * Mathf.Min(p.t, 1f));
                p.g.alpha = p.t > 0.65f ? Mathf.Clamp01(1f - (p.t - 0.65f) / 0.35f) : 1f;
                if (p.t > 1f || !show) { Destroy(p.c.gameObject); pops.RemoveAt(i); }
            }
            if (!show) return;

            // Score counts up.
            shownPoints = Mathf.MoveTowards(shownPoints, director.Points, Mathf.Max(500f, (director.Points - shownPoints) * 6f) * Time.deltaTime);
            if (director.Points < shownPoints) shownPoints = director.Points;
            scoreT.text = Mathf.RoundToInt(shownPoints).ToString("N0");

            // Combo: pulses on every count; rainbow in Fever.
            int combo = director.Streak;
            comboT.text = combo >= 2 ? combo.ToString() : "";
            comboLabel.text = combo >= 2 ? "COMBO" : "";
            comboPulse = Mathf.MoveTowards(comboPulse, 0f, Time.deltaTime * 5f);
            comboT.transform.localScale = Vector3.one * (1f + 0.25f * comboPulse);
            float hue = Mathf.Repeat(Time.time * 0.35f, 1f);
            if (director.Fever)
            {
                Gradient(comboT, Color.HSVToRGB(hue, 0.7f, 1f), Color.HSVToRGB(Mathf.Repeat(hue + 0.15f, 1f), 0.9f, 1f));
                feverT.text = "FEVER x2"; Gradient(feverT, Color.HSVToRGB(Mathf.Repeat(hue + 0.5f, 1f), 0.6f, 1f), Color.white);
                feverImg.color = Color.HSVToRGB(hue, 0.75f, 1f);
            }
            else
            {
                Gradient(comboT, new Color(1f, 0.9f, 0.4f), new Color(1f, 0.42f, 0.55f));
                feverT.text = combo >= 4 ? $"Fever in {PerformanceDirector.FeverAt - combo}" : "";
                feverImg.color = new Color(1f, 0.42f, 0.7f);
            }
            Gradient(comboLabel, Color.white, new Color(1f, 0.6f, 0.8f));
            feverFill.anchorMax = new Vector2(Mathf.Clamp01(combo / (float)PerformanceDirector.FeverAt), 1f);

            // Song timer.
            float len = director.SongLength, t = director.SongTime;
            timeT.text = $"{Clock(t)} / {Clock(len)}";
            string problem = director.MusicProblem;
            titleT.text = problem ?? (director.Freestyle ? "Freestyle  ·  " : "") + (director.song != null ? director.song.title : "");
            titleT.color = problem != null ? new Color(1f, 0.75f, 0.35f) : Color.white;
            timeFill.anchorMax = new Vector2(len > 0f ? Mathf.Clamp01(t / len) : 0f, 1f);
            timeImg.color = Color.HSVToRGB(Mathf.Repeat(0.52f + 0.4f * (len > 0f ? t / len : 0f), 1f), 0.7f, 1f);
        }

        static string Clock(float s) { s = Mathf.Max(0f, s); return $"{(int)(s / 60)}:{(int)(s % 60):00}"; }
    }
}
