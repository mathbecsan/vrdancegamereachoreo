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
    /// Reachoreo's own Bauhaus look: primary-colour shapes, black slabs, cream type; genre mechanics only.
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
        RectTransform timeHead, scoreBar;
        Image[] feverBlocks;
        float shownPoints, comboPulse;
        int side, beatFlip;
        bool built;

        class Pop { public Canvas c; public RectTransform root, shape, slab; public float t, spin; public Vector3 basePos; public CanvasGroup g; }
        readonly List<Pop> pops = new List<Pop>();

        // Bauhaus: each rating is a shape in a primary colour beside a black slab with the word.
        static Color Ink => UiKit.Cream;
        static readonly Color Black = new Color(0.05f, 0.05f, 0.06f, 0.94f);
        enum Form { Circle, Square, Triangle, Bar, Small }
        static readonly Dictionary<string, (Color color, Form form)> Looks = new Dictionary<string, (Color, Form)>
        {
            { "Excellent", (UiKit.Warn, Form.Circle) },
            { "Great", (UiKit.Coral, Form.Square) },
            { "Nice", (UiKit.Teal, Form.Triangle) },
            { "OK", (UiKit.Cream, Form.Bar) },
            { "Miss", (new Color(0.55f, 0.55f, 0.58f), Form.Small) },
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
            // Score, above the coach: cream digits on a red bar.
            var sp = Around(0f, 2.25f);
            scoreC = UiKit.WorldCanvas(room, "Score", new Vector2(800, 170), sp, FacingYou(sp));
            var sb = UiKit.Box(scoreC.transform, "Score"); UiKit.Stretch(sb);
            scoreT = UiKit.Text(sb, "0", 96, Ink, true, TextAlignmentOptions.Center); UiKit.Stretch((RectTransform)scoreT.transform);
            Outline(scoreT, 0.24f);
            scoreBar = Rect(sb, UiKit.Coral, new Vector2(260, 12), new Vector2(0, -70));
            Rect(sb, UiKit.Warn, new Vector2(24, 24), new Vector2(-150, -70));

            // Combo and fever, to the coach's side: a yellow number, "COMBO" on a red slab, Fever as blocks.
            var cp = Around(0.95f, 1.0f);
            comboC = UiKit.WorldCanvas(room, "Combo", new Vector2(420, 480), cp, FacingYou(cp));
            var col = UiKit.VStack(comboC.transform, "Combo", 8, 0, TextAnchor.MiddleCenter); UiKit.Stretch(col);
            col.GetComponent<VerticalLayoutGroup>().childForceExpandWidth = false;
            comboT = UiKit.Text(col, "", 190, UiKit.Warn, true, TextAlignmentOptions.Center); UiKit.Size(comboT, 420, 210);
            Outline(comboT, 0.28f);
            var slab = UiKit.Box(col, "Combo slab"); UiKit.Size(slab, 300, 66); UiKit.Fill(slab, UiKit.Coral, false);
            comboLabel = UiKit.Text(slab, "COMBO", 50, Ink, true, TextAlignmentOptions.Center); UiKit.Stretch((RectTransform)comboLabel.transform);
            var bar = UiKit.Box(col, "Fever"); UiKit.Size(bar, 340, 30);
            UiKit.Fill(bar, Black, false);
            feverFill = UiKit.Box(bar, "Fill"); feverFill.anchorMin = Vector2.zero; feverFill.anchorMax = new Vector2(0f, 1f); feverFill.offsetMin = feverFill.offsetMax = Vector2.zero;
            feverImg = UiKit.Fill(feverFill, UiKit.Coral, false);
            // In Fever the bar becomes three primary blocks that trade places on every count.
            var blocks = UiKit.HStack(feverFill, "Blocks", 0); UiKit.Stretch(blocks);
            blocks.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = true;
            feverBlocks = new Image[3];
            for (int i = 0; i < 3; i++) { var bl = UiKit.Box(blocks, "Block"); UiKit.Size(bl, flexW: 1, flexH: 1); feverBlocks[i] = UiKit.Fill(bl, UiKit.Coral, false); }
            blocks.gameObject.SetActive(false);
            feverT = UiKit.Text(col, "", 40, Ink, true, TextAlignmentOptions.Center); UiKit.Size(feverT, 420, 56);
            Outline(feverT, 0.25f);

            // Song timer, at the coach's feet, tilted up toward you: a blue bar with a yellow disc riding its edge.
            var tp = Around(0f, 0.18f, 0.55f);
            timerC = UiKit.WorldCanvas(room, "Timer", new Vector2(1300, 160), tp, FacingYou(tp, 55f));
            var tcol = UiKit.VStack(timerC.transform, "Timer", 8, 0, TextAnchor.MiddleCenter); UiKit.Stretch(tcol);
            var trow = UiKit.HStack(tcol, "Text", 10, 0, TextAnchor.MiddleCenter); UiKit.Size(trow, h: 60, flexW: 1);
            titleT = UiKit.Text(trow, "", 40, Ink, true, TextAlignmentOptions.MidlineLeft); UiKit.Size(titleT, flexW: 1, h: 60); Outline(titleT, 0.2f);
            timeT = UiKit.Text(trow, "", 44, Ink, true, TextAlignmentOptions.MidlineRight); UiKit.Size(timeT, 300, 60); Outline(timeT, 0.2f);
            var track = UiKit.Box(tcol, "Track"); UiKit.Size(track, 1240, 30);
            UiKit.Fill(track, Black, false);
            timeFill = UiKit.Box(track, "Fill"); timeFill.anchorMin = Vector2.zero; timeFill.anchorMax = new Vector2(0f, 1f); timeFill.offsetMin = timeFill.offsetMax = Vector2.zero;
            timeImg = UiKit.Fill(timeFill, UiKit.Teal, false);
            timeHead = UiKit.Deco(track, UiKit.Circle, UiKit.Warn, new Vector2(52, 52), Vector2.zero).rectTransform;
            timeHead.anchorMin = timeHead.anchorMax = new Vector2(0f, 0.5f);
        }

        static void Outline(TextMeshProUGUI t, float width)
        {
            t.outlineWidth = width; t.outlineColor = new Color32(12, 12, 14, 255);
        }

        /// <summary>A plain rectangle (sharp corners) of a size and colour, placed by its centre.</summary>
        static RectTransform Rect(Transform parent, Color c, Vector2 size, Vector2 pos)
        {
            var img = UiKit.Deco(parent, null, c, size, pos);
            return img.rectTransform;
        }

        static RectTransform ShapeFor(Transform parent, Form f, Color c)
        {
            switch (f)
            {
                case Form.Circle: return UiKit.Deco(parent, UiKit.Circle, c, new Vector2(150, 150), Vector2.zero).rectTransform;
                case Form.Triangle: return UiKit.Deco(parent, UiKit.Triangle, c, new Vector2(160, 145), new Vector2(0, 6)).rectTransform;
                case Form.Bar: return UiKit.Deco(parent, null, c, new Vector2(150, 54), Vector2.zero).rectTransform;
                case Form.Small: return UiKit.Deco(parent, null, c, new Vector2(70, 70), Vector2.zero).rectTransform;
                default: return UiKit.Deco(parent, null, c, new Vector2(132, 132), Vector2.zero).rectTransform;
            }
        }

        void OnJudged(string rating, int combo, int gained)
        {
            if (!built) Build();
            comboPulse = 1f;
            beatFlip++;
            side ^= 1;
            var basePos = Around(side == 0 ? -0.62f : 0.62f, 1.72f + Random.Range(-0.1f, 0.12f));
            var c = UiKit.WorldCanvas(room, "Rating " + rating, new Vector2(640, 190), basePos, FacingYou(basePos) * Quaternion.Euler(0f, 0f, Random.Range(-6f, 6f)));
            var root = (RectTransform)c.transform;
            var g = c.gameObject.AddComponent<CanvasGroup>();
            var (color, form) = Looks.TryGetValue(rating, out var look) ? look : Looks["OK"];
            // The black slab with the word, and the shape overlapping its left end.
            var slab = UiKit.Box(c.transform, "Slab");
            slab.anchorMin = new Vector2(0.2f, 0.12f); slab.anchorMax = new Vector2(1f, 0.88f); slab.offsetMin = slab.offsetMax = Vector2.zero;
            UiKit.Fill(slab, Black, false);
            slab.pivot = new Vector2(0f, 0.5f);   // it slides out of the shape, to the right
            var strip = Rect(slab, color, Vector2.zero, Vector2.zero); strip.anchorMin = new Vector2(0f, 0f); strip.anchorMax = new Vector2(1f, 0f); strip.sizeDelta = new Vector2(0f, 10f); strip.anchoredPosition = new Vector2(0f, 5f);
            string word = rating == "OK" ? "OK" : rating.ToUpperInvariant() + (rating == "Miss" ? "" : "!");
            var t = UiKit.Text(slab, word, 92, rating == "Miss" ? new Color(0.7f, 0.7f, 0.72f) : Ink, true, TextAlignmentOptions.Center);
            var trt = (RectTransform)t.transform; UiKit.Stretch(trt); trt.offsetMin = new Vector2(70f, 8f); trt.offsetMax = new Vector2(-16f, -4f);
            t.enableAutoSizing = true; t.fontSizeMin = 40; t.fontSizeMax = 96;
            var holder = UiKit.Box(c.transform, "Shape"); holder.anchorMin = holder.anchorMax = new Vector2(0.17f, 0.5f); holder.sizeDelta = new Vector2(170, 170);
            var shape = ShapeFor(holder, form, color);
            if (gained > 0)
            {
                var pts = UiKit.Text(c.transform, "+" + gained, 46, color == UiKit.Cream ? Ink : color, true, TextAlignmentOptions.Center);
                var prt = (RectTransform)pts.transform; prt.anchorMin = new Vector2(0.2f, 0f); prt.anchorMax = new Vector2(1f, 0f); prt.sizeDelta = new Vector2(0f, 60f); prt.anchoredPosition = new Vector2(0f, -36f);
                Outline(pts, 0.3f);
            }
            pops.Add(new Pop { c = c, root = root, shape = holder, slab = slab, t = 0f, basePos = basePos, g = g, spin = side == 0 ? -1f : 1f });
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
                float k = Mathf.Clamp01(p.t / 0.22f);
                p.shape.localRotation = Quaternion.Euler(0f, 0f, p.spin * 90f * (1f - UiAnim.OutBack(k)));
                p.slab.localScale = new Vector3(Mathf.Lerp(0.2f, 1f, UiAnim.OutCubic(Mathf.Clamp01((p.t - 0.03f) / 0.2f))), 1f, 1f);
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
            comboPulse = Mathf.MoveTowards(comboPulse, 0f, Time.deltaTime * 5f);
            comboT.transform.localScale = Vector3.one * (1f + 0.25f * comboPulse);
            var prim = new[] { UiKit.Coral, UiKit.Warn, UiKit.Teal };
            bool fever = director.Fever;
            feverBlocks[0].transform.parent.gameObject.SetActive(fever);
            if (fever)
            {
                // Fever: the number and the blocks take turns in the three primaries, one step per count.
                comboT.color = prim[beatFlip % 3];
                for (int i = 0; i < 3; i++) feverBlocks[i].color = prim[(i + beatFlip) % 3];
                feverT.text = "FEVER x2"; feverT.color = prim[(beatFlip + 1) % 3];
            }
            else
            {
                comboT.color = UiKit.Warn;
                feverT.text = combo >= 4 ? $"Fever in {PerformanceDirector.FeverAt - combo}" : ""; feverT.color = Ink;
                feverImg.color = UiKit.Coral;
            }
            comboLabel.transform.parent.gameObject.SetActive(combo >= 2);
            feverFill.anchorMax = new Vector2(Mathf.Clamp01(combo / (float)PerformanceDirector.FeverAt), 1f);

            // Song timer.
            float len = director.SongLength, t = director.SongTime;
            timeT.text = $"{Clock(t)} / {Clock(len)}";
            string problem = director.MusicProblem;
            titleT.text = problem ?? (director.Freestyle ? "Freestyle  ·  " : "") + (director.song != null ? director.song.title : "");
            titleT.color = problem != null ? UiKit.Warn : Ink;
            float f01 = len > 0f ? Mathf.Clamp01(t / len) : 0f;
            timeFill.anchorMax = new Vector2(f01, 1f);
            timeHead.anchorMin = timeHead.anchorMax = new Vector2(f01, 0.5f);
            scoreBar.sizeDelta = new Vector2(260f + 120f * comboPulse, 12f);
        }

        static string Clock(float s) { s = Mathf.Max(0f, s); return $"{(int)(s / 60)}:{(int)(s % 60):00}"; }
    }
}
