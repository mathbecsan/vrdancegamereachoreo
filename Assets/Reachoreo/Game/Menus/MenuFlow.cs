using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;
using UnityEngine.UI;

namespace Reachoreo
{
    /// <summary>
    /// The game's screens, built from code on a panel in front of you:
    /// 01 Main menu, 02 Song selection, 03 Dance configuration, 04 Pre-performance,
    /// 05 Live dance (a small panel at waist height), 06 Performance summary,
    /// plus How to play, Settings and Exit.
    /// Every screen has the same bar: Back, Home, Settings, Continue. Your choices live in
    /// GameSession, so nothing is lost when you move between screens.
    /// </summary>
    public class MenuFlow : MonoBehaviour
    {
        public PerformanceDirector director;

        [Header("Placement (in the PlaceRig's space; you stand at the origin facing +Z)")]
        public Vector3 menuPosition = new Vector3(0f, 1.32f, 1.05f);
        public Vector3 hudPosition = new Vector3(0f, 0.92f, 0.72f);
        public float hudTilt = 35f;

        class Screen
        {
            public string id, title;
            public RectTransform root;
            public readonly List<Action> refresh = new List<Action>();
            public bool back = true, home = true, settings = true, live;
            public string continueLabel;            // null: no Continue button
            public Func<bool> canContinue;
            public Action onContinue;
        }

        readonly Dictionary<string, Screen> screens = new Dictionary<string, Screen>();
        readonly Stack<string> history = new Stack<string>();
        string current;

        Canvas menu, hud;
        RectTransform menuRoot, content, titleBar, exitDialog;
        MenuDecor decor;
        int navDir;                 // +1 forward (Go), -1 back (Back, Home): which way screens slide
        Coroutine screenAnim, menuAnim, resumeRoutine;
        RectTransform animOut;
        bool menuClosing;
        int resumeCount;            // 3, 2, 1 after Resume (0: not counting)
        TextMeshProUGUI headerTitle;
        Button navBack, navHome, navSettings, navContinue;
        RectTransform exitConfirm;
        float liveTimer;

        // Song screen state
        string filter = "All songs";
        RectTransform songGrid; TextMeshProUGUI songEmpty;
        readonly List<(Button card, DanceInfo song)> songCards = new List<(Button, DanceInfo)>();

        // HUD
        TextMeshProUGUI hudPhrase, hudTime, hudBig, hudSmall;
        RectTransform hudFill, hudPlayRow, hudPauseRow, hudMeter, hudRoot, hudHead; Image hudMeterImg;
        Button hudEnd;

        void Awake()
        {
            if (director == null) director = GetComponent<PerformanceDirector>() ?? FindFirstObjectByType<PerformanceDirector>();
        }

        System.Collections.IEnumerator Start()
        {
            GameSession.Load();
            if (!DanceLibrary.Loaded) yield return DanceLibrary.LoadAll();
            if (GameSession.Song == null && DanceLibrary.All.Count > 0) GameSession.Song = DanceLibrary.All[0];
            var oldPanel = transform.parent != null ? transform.parent.Find("Coach_View_Panel") : null;
            if (oldPanel != null) oldPanel.gameObject.SetActive(false);   // the coach view now lives in Settings and Configuration

            var place = GetComponentInParent<PlaceRig>();
            var anchor = place != null ? place.transform : transform;
            BuildMenu(anchor);
            BuildHud(anchor);
            director.Finished += OnDanceFinished;
            GameSession.PlaceId = Places.Current.id;
            string resume = GameSession.ResumeScreen; GameSession.ResumeScreen = null;
            if (!string.IsNullOrEmpty(resume) && screens.ContainsKey(resume))
            {
                history.Push("main");
                if (resume == "config") history.Push("songs");
                Show(resume);
            }
            else if (!GameSession.Calibrated) { history.Push("main"); StartCalibration("main"); }
            else Show("main");
        }

        // ================= Navigation =================

        void Go(string id) { if (current != null) history.Push(current); navDir = 1; Show(id); }

        void Back() { navDir = -1; if (history.Count > 0) Show(history.Pop()); else Show("main"); }

        void Home() { CancelResume(); history.Clear(); director.ToMenu(); navDir = -1; Show("main"); }

        void Show(string id)
        {
            string prevId = current;
            bool wasHidden = !menu.gameObject.activeSelf || menuClosing;
            current = id;
            if (menuClosing) { StopCoroutine(menuAnim); menuClosing = false; ResetMenuRoot(); }
            menu.gameObject.SetActive(true); hud.gameObject.SetActive(false);
            exitConfirm.gameObject.SetActive(false);
            var from = !wasHidden && prevId != null && prevId != id && screens.ContainsKey(prevId) ? screens[prevId].root : null;
            foreach (var s in screens.Values) s.root.gameObject.SetActive(s.id == id || s.root == from);
            var sc = screens[id];
            headerTitle.text = sc.title;
            Transition(from, sc.root, navDir == 0 ? 1 : navDir, id);
            if (wasHidden) OpenMenu();
            navDir = 0;
            NavShow(navBack, sc.back && history.Count > 0);
            NavShow(navHome, sc.home);
            NavShow(navSettings, sc.settings && id != "settings");
            NavShow(navContinue, sc.continueLabel != null);
            if (sc.continueLabel != null) UiKit.SetLabel(navContinue, sc.continueLabel);
            Refresh();

            // What the Reachys do behind the menu
            if (id == "main") director.ToMenu();
            else if ((id == "songs" || id == "config" || id == "pre") && GameSession.Song != null &&
                     (director.state != PerformanceDirector.State.Preview || director.song != GameSession.Song))
                director.Preview(GameSession.Song);
        }

        /// <summary>A nav button that wasn't there pops in, rather than appearing at once.</summary>
        static void NavShow(Button b, bool on)
        {
            bool was = b.gameObject.activeSelf;
            b.gameObject.SetActive(on);
            if (on && !was) b.GetComponent<ButtonFx>()?.Appear(0.12f);
        }

        void Refresh()
        {
            if (current == null) return;
            var sc = screens[current];
            foreach (var r in sc.refresh) r();
            navContinue.interactable = sc.canContinue == null || sc.canContinue();
        }

        void Update()
        {
            if (menu != null && menu.gameObject.activeSelf && current != null && screens[current].live)
            {
                liveTimer += Time.unscaledDeltaTime;
                if (liveTimer > 0.25f) { liveTimer = 0f; Refresh(); }
            }
            if (hud != null && hud.gameObject.activeSelf) UpdateHud();
            if (MenuButtonPressed()) TogglePause();
            if (current == "calibrate" && menu.gameObject.activeSelf) CalibrationTick(Time.unscaledDeltaTime);
        }

        // ================= Menu panel =================

        void BuildMenu(Transform anchor)
        {
            menu = UiKit.WorldCanvas(anchor, "Menu", new Vector2(1120, 700), menuPosition, Quaternion.identity);
            UiSounds.Attach(menu.transform);
            // Everything sits in one root, so the whole panel can grow in and shrink away.
            menuRoot = UiKit.Box(menu.transform, "Root"); UiKit.Stretch(menuRoot);
            var bg = UiKit.Box(menuRoot, "Background"); UiKit.Stretch(bg); UiKit.Fill(bg, UiKit.Bg);

            // Bauhaus shapes behind the screens: they drift, and glide to a new arrangement on every screen.
            var deco = UiKit.Box(menuRoot, "Decor"); UiKit.Stretch(deco, 6); deco.gameObject.AddComponent<RectMask2D>();
            decor = deco.gameObject.AddComponent<MenuDecor>();
            Color A(Color c, float a) => new Color(c.r, c.g, c.b, a);
            decor.Add(UiKit.Deco(deco, UiKit.Circle, A(UiKit.Coral, 0.07f), new Vector2(560, 560), new Vector2(480, 230)).rectTransform, 0f);
            decor.Add(UiKit.Deco(deco, UiKit.Circle, A(UiKit.Teal, 0.10f), new Vector2(330, 330), new Vector2(-520, -330)).rectTransform, 0f);
            decor.Add(UiKit.Deco(deco, UiKit.Triangle, A(UiKit.Warn, 0.06f), new Vector2(230, 200), new Vector2(-250, 290), 14f).rectTransform, 2f);
            decor.Add(UiKit.Deco(deco, null, A(UiKit.Cream, 0.035f), new Vector2(150, 150), new Vector2(400, -300), 20f).rectTransform, -1.5f);
            decor.Add(UiKit.Deco(deco, null, A(UiKit.Warn, 0.22f), new Vector2(240, 7), new Vector2(-200, -318), 0f).rectTransform, 0f);

            var col = UiKit.VStack(menuRoot, "Layout", 14, 28); UiKit.Stretch(col);

            var header = UiKit.HStack(col, "Header", 12); UiKit.Size(header, h: 48);
            headerTitle = UiKit.Text(header, "", 30, UiKit.Ink, true, TextAlignmentOptions.MidlineLeft); UiKit.Size(headerTitle, flexW: 1, h: 48);
            // A red bar that draws itself under each screen's title.
            titleBar = UiKit.Box(header, "Title Bar"); titleBar.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            titleBar.anchorMin = titleBar.anchorMax = new Vector2(0f, 0f); titleBar.pivot = new Vector2(0f, 0.5f);
            titleBar.anchoredPosition = new Vector2(0f, -2f); titleBar.sizeDelta = new Vector2(0f, 5f);
            titleBar.gameObject.AddComponent<Image>().color = UiKit.Coral;
            // The mark: a circle, a square and a triangle in the three primaries, then the name.
            var shapes = UiKit.HStack(header, "Mark shapes", 6, 0, TextAnchor.MiddleRight); UiKit.Size(shapes, 74, 48);
            foreach (var (sp, c) in new[] { (UiKit.Circle, UiKit.Coral), ((Sprite)null, UiKit.Warn), (UiKit.Triangle, UiKit.Teal) })
            {
                var d = UiKit.Box(shapes, "Shape"); UiKit.Size(d, 18, 18);
                var img = d.gameObject.AddComponent<Image>(); img.sprite = sp; img.color = c; img.raycastTarget = false;
            }
            var mark = UiKit.Text(header, "REACHOREO", 20, UiKit.Ink, true, TextAlignmentOptions.MidlineRight); UiKit.Size(mark, 150, 48);

            content = UiKit.Box(col, "Content"); UiKit.Size(content, flexW: 1, flexH: 1);

            var nav = UiKit.HStack(col, "Nav", 12); UiKit.Size(nav, h: 64);
            navBack = UiKit.Button(nav, "Back", Back, UiKit.Style.Secondary, 150);
            navBack.GetComponent<ButtonFx>().clickSound = UiSounds.Kind.Back;
            navHome = UiKit.Button(nav, "Home", Home, UiKit.Style.Secondary, 150);
            navHome.GetComponent<ButtonFx>().clickSound = UiSounds.Kind.Back;
            navSettings = UiKit.Button(nav, "Settings", () => Go("settings"), UiKit.Style.Secondary, 170);
            UiKit.Spacer(nav);
            navContinue = UiKit.Button(nav, "Continue", () => { var s = screens[current]; s.onContinue?.Invoke(); }, UiKit.Style.Primary, 260);

            BuildMain(); BuildFreestyle(); BuildExpressions(); BuildSongs(); BuildConfig(); BuildPre(); BuildHowTo(); BuildSettings(); BuildSummary(); BuildPlaces(); BuildCalibration(); BuildPause();
            BuildExitConfirm();
        }

        Screen NewScreen(string id, string title)
        {
            var root = UiKit.Box(content, "Screen " + id); UiKit.Stretch(root);
            root.gameObject.AddComponent<CanvasGroup>();
            var s = new Screen { id = id, title = title, root = root };
            screens[id] = s;
            return s;
        }

        static TextMeshProUGUI Heading(Transform parent, string text)
        {
            var t = UiKit.Text(parent, text.ToUpperInvariant(), 17, UiKit.Mute, true);
            UiKit.Size(t, h: 26);
            return t;
        }

        // ---------- 01 Main menu ----------
        void BuildMain()
        {
            var s = NewScreen("main", "");
            s.back = false; s.home = false; s.settings = false;
            var row = UiKit.HStack(s.root, "Main", 40); UiKit.Stretch(row);
            var left = UiKit.VStack(row, "Title", 10, 10, TextAnchor.MiddleLeft); UiKit.Size(left, 430, flexH: 1);
            var bigTitle = UiKit.Text(left, "Reachoreo", 92, UiKit.Ink, true); UiKit.Size(bigTitle, h: 110);
            mainTitle = bigTitle;
            UiKit.Size(UiKit.Text(left, "Dance with two Reachy Minis, in real places at Stanford.", 26, UiKit.Mute), h: 70);
            UiKit.Size(UiKit.Text(left, "Dance with the coach, or freestyle: keep moving, invent your own moves, and make the Reachys dance with you.", 21, UiKit.Mute), h: 80);
            // A real Reachy that needs attention (no motor power, software not running) shows here, not only in Settings.
            var robotAlert = UiKit.Text(left, "", 19, UiKit.Warn); UiKit.Size(robotAlert, h: 84);
            robotAlert.enableAutoSizing = true; robotAlert.fontSizeMin = 13; robotAlert.fontSizeMax = 19;
            s.refresh.Add(() =>
            {
                var p = director.link != null ? director.link.Problem() : null;
#if UNITY_EDITOR
                if (PresentationRun.Running) p = null;   // recording the presentation without the robots plugged in
#endif
                robotAlert.text = p == null ? "" : "Robot check. " + p;
            });

            // Two big ways to play; How to play and Settings below; Line me up and Exit as icons.
            var buttons = UiKit.VStack(row, "Buttons", 14, 10, TextAnchor.MiddleCenter); UiKit.Size(buttons, flexW: 1, flexH: 1);
            void ToSongs(string mode) { playMode = mode; filter = "All songs"; songPage = 0; if (GameSession.Calibrated) Go("songs"); else { history.Push("main"); StartCalibration("songs"); } }
            UiKit.Button(buttons, "Dance with the coach", () => ToSongs("coach"), UiKit.Style.Primary, -1, 92, 30);
            UiKit.Button(buttons, "Freestyle with Reachy", () => Go("freestyle"), UiKit.Style.Primary, -1, 92, 30);
            var two = UiKit.HStack(buttons, "How to and settings", 12, 0, TextAnchor.MiddleCenter); UiKit.Size(two, h: 58, flexW: 1);
            UiKit.Button(two, "How to play", () => Go("howto"), UiKit.Style.Secondary, -1, 58, 22);
            UiKit.Button(two, "Settings", () => Go("settings"), UiKit.Style.Secondary, -1, 58, 22);
            var icons = UiKit.HStack(buttons, "Icons", 18, 0, TextAnchor.MiddleRight); UiKit.Size(icons, h: 96, flexW: 1);
            UiKit.Spacer(icons, false);
            UiKit.IconButton(icons, UiKit.Icon.Target, "Line me up", () => { var a = director.GetComponent<PlayerAnchor>(); if (a != null) a.Realign(); });
            UiKit.IconButton(icons, UiKit.Icon.Exit, "Exit", ShowExitConfirm);
        }

        // ---------- Freestyle with Reachy: its three modes ----------
        void BuildFreestyle()
        {
            var s = NewScreen("freestyle", "Freestyle with Reachy");
            var row = UiKit.HStack(s.root, "Modes", 18, 0, TextAnchor.MiddleCenter); UiKit.Stretch(row);
            void Mode(string title, string what, string button, Action go, bool main)
            {
                var p = UiKit.Panel(row, title, main ? UiKit.Card : UiKit.CardDim, 22, 10); UiKit.Size(p, 330, flexW: 0, flexH: 1);
                UiKit.Size(UiKit.Text(p, title, 30, main ? UiKit.Coral : UiKit.Ink, true), h: 44);
                UiKit.Size(UiKit.Text(p, what, 19, UiKit.Mute), h: 190);
                UiKit.Spacer(p, true);
                UiKit.Button(p, button, go, main ? UiKit.Style.Primary : UiKit.Style.Secondary, -1, 64, 23);
            }
            Mode("To a song", "Improvise to a song while the coach dances for ideas. Keep moving, try new moves, go big, hit the beat and make the Reachys dance: every two beats you're rated, and your combo grows as long as you move.",
                 "Choose a song", () => { playMode = "freestyle"; filter = "All songs"; songPage = 0; if (GameSession.Calibrated) Go("songs"); else { history.Push("freestyle"); StartCalibration("songs"); } }, true);
            Mode("Free dance", "Music and the Reachys dancing with you, no score. Just dance.", "Free dance", StartFreeDance, false);
            Mode("Follow me", "The Reachys copy you: your head, shoulders and hands. Flick the sticks or press A, B, X, Y for their expressions.", "Follow me", StartFollowMe, false);
        }


        // ---------- Reachy expressions (Pollen emotions library) ----------
        string playMode = "coach";   // which start button the song card puts first: "coach" or "freestyle"
        string exprMood = "Happy";
        int exprTarget = 2;   // 0 A, 1 B, 2 Both
        RectTransform exprGrid;
        string exprMoodBuilt;
        int exprCount;

        void BuildExpressions()
        {
            var s = NewScreen("expressions", "Reachy expressions");
            var row = UiKit.HStack(s.root, "Expressions", 18); UiKit.Stretch(row);
            row.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperLeft;

            var moods = UiKit.VStack(row, "Moods", 8); UiKit.Size(moods, 190, flexW: 0, flexH: 1);
            var moodButtons = new List<(Button, string)>();
            foreach (var m in new[] { "Happy", "Calm", "Sad", "Surprised", "Grumpy", "Dance", "Sleep" })
            {
                var mood = m;
                moodButtons.Add((UiKit.Button(moods, m, () => { exprMood = mood; Refresh(); }, UiKit.Style.Secondary, -1, 50, 21), m));
            }
            s.refresh.Add(() => { foreach (var (b, m) in moodButtons) UiKit.SetSelected(b, m == exprMood); });

            var middle = UiKit.Box(row, "Grid Area"); UiKit.Size(middle, flexW: 1, flexH: 1);
            exprGrid = UiKit.Box(middle, "Grid"); UiKit.Stretch(exprGrid);
            var grid = exprGrid.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(172, 46); grid.spacing = new Vector2(10, 9);

            var info = UiKit.Panel(row, "Info", UiKit.CardDim, 18, 8); UiKit.Size(info, 300, flexW: 0, flexH: 1);
            var title = UiKit.Text(info, "Pick an expression", 26, UiKit.Ink, true); UiKit.Size(title, h: 40);
            var facts = UiKit.Text(info, "", 18, UiKit.Mute); UiKit.Size(facts, h: 28);
            var desc = UiKit.Text(info, "Each one is a recorded move with its own sound, from Pollen Robotics' emotions library. A real Reachy that's connected plays it too.", 18, UiKit.Ink); UiKit.Size(desc, h: 150);
            UiKit.Spacer(info, true);
            Choice(s, info, "On", new[] { "A", "B", "Both" }, () => exprTarget, v => exprTarget = v, 44);
            UiKit.Button(info, "Stop", () => director.GetComponent<ExpressionPlayer>()?.StopAll(), UiKit.Style.Quiet, -1, 50, 20);
            s.refresh.Add(() =>
            {
                var e = ExpressionPlayer.Last;
                if (e == null) return;
                title.text = e.title; facts.text = $"{e.mood} · {e.duration:0.0} s" + (e.sound ? " · with sound" : "");
                desc.text = e.description;
            });
            s.refresh.Add(RefreshExpressionGrid);
            ExpressionPlayer.Started += OnExpressionStarted;
        }

        void OnExpressionStarted(ExpressionInfo _) { if (this != null && current == "expressions") Refresh(); }
        void OnDestroy() { ExpressionPlayer.Started -= OnExpressionStarted; }

        void RefreshExpressionGrid()
        {
            if (exprGrid == null || !ExpressionLibrary.Loaded) return;
            if (exprMoodBuilt == exprMood && exprCount == ExpressionLibrary.All.Count) return;
            exprMoodBuilt = exprMood; exprCount = ExpressionLibrary.All.Count;
            for (int i = exprGrid.childCount - 1; i >= 0; i--) Destroy(exprGrid.GetChild(i).gameObject);
            foreach (var e in ExpressionLibrary.InMood(exprMood))
            {
                var name = e.name;
                UiKit.Button(exprGrid, e.title, () =>
                {
                    var p = director.GetComponent<ExpressionPlayer>();
                    if (p != null) p.Play(name, (ExpressionPlayer.Target)exprTarget);
                }, UiKit.Style.Secondary, -1, 46, 17);
            }
        }

        // ---------- 02 Song selection ----------
        void BuildSongs()
        {
            var s = NewScreen("songs", "Choose a song");
            s.live = true;
            s.continueLabel = null;   // the song card starts the dance itself
            var row = UiKit.HStack(s.root, "Songs", 18); UiKit.Stretch(row);
            row.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperLeft;

            // Left: All, Favorites, then one filter per genre that has songs.
            var filters = UiKit.VStack(row, "Filters", 6); UiKit.Size(filters, 196, flexW: 0, flexH: 1);
            var filterButtons = new List<(Button, string)>();
            var labels = new List<string> { "All songs", "Favorites" };
            foreach (var (label, _) in DanceLibrary.Groups)
                if (DanceLibrary.All.Exists(d => d.StyleGroup == label)) labels.Add(label);
            if (DanceLibrary.All.Exists(d => d.StyleGroup == "Other")) labels.Add("Other");
            Heading(filters, "Genres");
            foreach (var f in labels)
            {
                var name = f;
                int n = name == "All songs" ? DanceLibrary.All.Count : name == "Favorites" ? -1 : DanceLibrary.All.FindAll(d => d.StyleGroup == name).Count;
                var b = UiKit.Button(filters, n >= 0 ? $"{f}  <color=#9a9890>{n}</color>" : f, () => { filter = name; songPage = 0; Refresh(); }, UiKit.Style.Secondary, -1, 38, 17);
                var lbl = b.transform.Find("Label").GetComponent<TextMeshProUGUI>(); lbl.alignment = TextAlignmentOptions.MidlineLeft;
                ((RectTransform)lbl.transform).offsetMin = new Vector2(name == "Favorites" ? 40 : 16, 0);
                if (name == "Favorites")
                {
                    var h = HeartIcon.Make(b.transform, 20); var hr = (RectTransform)h.transform;
                    hr.anchorMin = hr.anchorMax = new Vector2(0f, 0.5f); hr.anchoredPosition = new Vector2(22, 0);
                    h.Set(true);
                }
                filterButtons.Add((b, f));
            }
            // A yellow marker glides to the chosen filter.
            var marker = UiKit.Box(filters, "Marker"); marker.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            marker.anchorMin = marker.anchorMax = new Vector2(0.5f, 0.5f); marker.sizeDelta = new Vector2(6, 26);
            marker.gameObject.AddComponent<Image>().color = UiKit.Warn;
            var mk = marker.gameObject.AddComponent<UiMarker>(); mk.offset = new Vector2(-104, 0);
            s.refresh.Add(() =>
            {
                foreach (var (b, f) in filterButtons)
                {
                    UiKit.SetSelected(b, f == filter, new Color(0.30f, 0.20f, 0.18f, 1f));
                    if (f == filter) mk.target = (RectTransform)b.transform;
                }
            });

            // Middle: the songs, six at a time (a VR pointer pages more surely than it scrolls).
            var middleCol = UiKit.VStack(row, "Grid Column", 8); UiKit.Size(middleCol, flexW: 1, flexH: 1);
            var middle = UiKit.Box(middleCol, "Grid Area"); UiKit.Size(middle, flexW: 1, flexH: 1);
            songGrid = UiKit.Box(middle, "Grid"); UiKit.Stretch(songGrid);
            var grid = songGrid.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(170, 214); grid.spacing = new Vector2(10, 12);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount; grid.constraintCount = 3;
            songEmpty = UiKit.Text(middle, "", 22, UiKit.Mute, false, TextAlignmentOptions.Center); UiKit.Stretch((RectTransform)songEmpty.transform, 30);
            var pager = UiKit.HStack(middleCol, "Pages", 10, 0, TextAnchor.MiddleCenter); UiKit.Size(pager, h: 40, flexW: 1);
            var prev = UiKit.Button(pager, "< Previous", () => { songPage = Mathf.Max(0, songPage - 1); Refresh(); }, UiKit.Style.Secondary, 140, 38, 17);
            songPageText = UiKit.Text(pager, "", 16, UiKit.Mute, false, TextAlignmentOptions.Center); UiKit.Size(songPageText, flexW: 1, h: 38);
            var next = UiKit.Button(pager, "Next >", () => { songPage++; Refresh(); }, UiKit.Style.Secondary, 140, 38, 17);
            s.refresh.Add(() =>
            {
                prev.interactable = songPage > 0; next.interactable = songPage < songPages - 1;
                prev.gameObject.SetActive(songPages > 1); next.gameObject.SetActive(songPages > 1);
            });
            foreach (var d in DanceLibrary.All) songCards.Add((SongCard(songGrid, d), d));
            s.refresh.Add(RefreshSongGrid);

            // Right: the chosen song, and how to dance it.
            var info = UiKit.Panel(row, "Info", UiKit.CardDim, 18, 6); UiKit.Size(info, 280, flexW: 0, flexH: 1);
            var titleRow = UiKit.HStack(info, "Title row", 8); UiKit.Size(titleRow, h: 64);
            var title = UiKit.Text(titleRow, "", 26, UiKit.Ink, true, TextAlignmentOptions.TopLeft); UiKit.Size(title, flexW: 1, h: 64);
            title.enableAutoSizing = true; title.fontSizeMin = 18; title.fontSizeMax = 26;
            var favBtn = UiKit.Button(titleRow, "", () => { var d = GameSession.Song; GameSession.SetFavorite(d, !GameSession.IsFavorite(d)); Refresh(); }, UiKit.Style.Quiet, 44, 44);
            favBtn.GetComponent<ButtonFx>().accent = false;
            var favHeart = HeartIcon.Make(favBtn.transform, 26); ((RectTransform)favHeart.transform).anchoredPosition = Vector2.zero;
            ((RectTransform)favHeart.transform).anchorMin = ((RectTransform)favHeart.transform).anchorMax = new Vector2(0.5f, 0.5f);
            var artist = UiKit.Text(info, "", 19, UiKit.Mute); UiKit.Size(artist, h: 26);
            artist.textWrappingMode = TextWrappingModes.NoWrap; artist.overflowMode = TextOverflowModes.Ellipsis;
            var tags = UiKit.HStack(info, "Tags", 6); UiKit.Size(tags, h: 26);
            var genreTag = Tag(tags, "", UiKit.Teal); var levelTag = Tag(tags, "", UiKit.Coral);
            var facts = UiKit.Text(info, "", 16, UiKit.Ink); UiKit.Size(facts, h: 66);
            facts.textWrappingMode = TextWrappingModes.NoWrap; facts.overflowMode = TextOverflowModes.Ellipsis;
            var preview = UiKit.Text(info, "", 16, UiKit.Mute); UiKit.Size(preview, h: 78);
            preview.enableAutoSizing = true; preview.fontSizeMin = 12; preview.fontSizeMax = 16;
            UiKit.Spacer(info, true);
            // Start right from the song (with the last options): one press, no more screens.
            var playCoach = UiKit.Button(info, "Dance with the coach", () => StartFromSong(false), UiKit.Style.Primary, -1, 56, 20);
            var playFree = UiKit.Button(info, "Freestyle with Reachy", () => StartFromSong(true), UiKit.Style.Primary, -1, 56, 20);
            UiKit.Button(info, "Options", () => Go("config"), UiKit.Style.Quiet, -1, 40, 17);
            s.refresh.Add(() =>
            {
                // The way you came in goes first.
                bool free = playMode == "freestyle";
                int i0 = Mathf.Min(playCoach.transform.GetSiblingIndex(), playFree.transform.GetSiblingIndex());
                (free ? playFree : playCoach).transform.SetSiblingIndex(i0);
                (free ? playCoach : playFree).transform.SetSiblingIndex(i0 + 1);
            });
            DanceInfo shownSong = null;
            s.refresh.Add(() =>
            {
                var d = GameSession.Song;
                info.gameObject.SetActive(d != null);
                if (d == null) return;
                if (d != shownSong)
                {
                    // A new song: the panel's contents fade and settle in.
                    if (shownSong != null) StartCoroutine(UiAnim.PopIn(info, 0.22f, 0.97f));
                    shownSong = d;
                }
                title.text = d.title; artist.text = d.artist;
                SetTag(genreTag, d.StyleGroup == "Other" ? d.styleLabel : d.StyleGroup);
                SetTag(levelTag, d.personal ? "Your song" : IsLevel(d) ? "Coach level" : "");
                facts.text = $"{d.styleLabel}\n{d.bpm:0} BPM  ·  {Clock(d.durationSec)}\nDifficulty: {d.DifficultyLabel} {Dots(d.difficulty)}";
                preview.text = "The Reachys and the coach are previewing the choreography (" + d.PhraseAt(d.previewStart) + ")." +
                               (!d.hasMusicFile ? "\nMusic: click track at the dance's tempo." : d.songLoading ? "\nLoading the song..." : "") +
                               (d.personal ? "\nYour song: it stays on this device." : d.Credit != null ? "\nMusic: " + d.Credit : "");
                favHeart.Set(GameSession.IsFavorite(d));
            });
        }

        static bool IsLevel(DanceInfo d) => d.data != null && d.data.tags != null && System.Array.IndexOf(d.data.tags, "new level") >= 0;

        /// <summary>A small coloured label (genre, "Your song").</summary>
        static TextMeshProUGUI Tag(Transform parent, string text, Color c)
        {
            var box = UiKit.Box(parent, "Tag"); UiKit.Fill(box, c, false);
            var fit = box.gameObject.AddComponent<HorizontalLayoutGroup>(); fit.padding = new RectOffset(8, 8, 2, 2);
            fit.childControlWidth = fit.childControlHeight = true; fit.childForceExpandWidth = fit.childForceExpandHeight = false;
            var t = UiKit.Text(box, text.ToUpperInvariant(), 13, UiKit.Ink, true, TextAlignmentOptions.Center);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            UiKit.Size(box, h: 24);
            return t;
        }

        static void SetTag(TextMeshProUGUI t, string text)
        {
            t.text = text.ToUpperInvariant();
            t.transform.parent.gameObject.SetActive(!string.IsNullOrEmpty(text));
        }

        Button SongCard(Transform parent, DanceInfo d)
        {
            Button card = null;
            card = UiKit.Button(parent, "", () => { GameSession.Song = d; GameSession.Section = 0; director.Preview(d); Refresh(); });
            card.transform.Find("Label").gameObject.SetActive(false);
            card.GetComponent<ButtonFx>().hoverScale = 1.03f;
            var col = UiKit.VStack(card.transform, "Card", 4, 10); UiKit.Stretch(col);
            // The art: the song's colour, its initial, a Bauhaus shape for its genre, its style.
            var tile = UiKit.Box(col, "Art"); UiKit.Size(tile, h: 104); UiKit.Fill(tile, d.color);
            var tileMask = tile.gameObject.AddComponent<RectMask2D>();
            var shape = d.StyleGroup == "Latin" ? UiKit.Circle : d.StyleGroup == "Electronic" || d.StyleGroup == "Hip-hop" ? UiKit.Triangle : null;
            UiKit.Deco(tile, shape, new Color(1, 1, 1, 0.13f), new Vector2(120, 120), new Vector2(46, -22), shape == null ? 18f : 0f);
            var initial = UiKit.Text(tile, d.title.Substring(0, 1), 58, new Color(1, 1, 1, 0.9f), true, TextAlignmentOptions.Center); UiKit.Stretch((RectTransform)initial.transform);
            var tag = UiKit.Text(tile, d.styleLabel.ToUpperInvariant(), 11, new Color(1, 1, 1, 0.85f), true, TextAlignmentOptions.BottomLeft); UiKit.Stretch((RectTransform)tag.transform, 8);
            tag.textWrappingMode = TextWrappingModes.NoWrap; tag.overflowMode = TextOverflowModes.Ellipsis;
            ((RectTransform)tag.transform).offsetMax = new Vector2(-40, -8);
            if (d.personal)
            {
                var mine = UiKit.Text(tile, "YOURS", 11, UiKit.Ink, true, TextAlignmentOptions.TopLeft); UiKit.Stretch((RectTransform)mine.transform, 8);
            }
            // The heart: one press to keep it in Favorites (it doesn't select the card).
            var heartBtn = UiKit.Button(tile, "", () => { GameSession.SetFavorite(d, !GameSession.IsFavorite(d)); Refresh(); }, UiKit.Style.Quiet, 40, 40);
            var hb = (RectTransform)heartBtn.transform; heartBtn.GetComponent<LayoutElement>().ignoreLayout = true;
            hb.anchorMin = hb.anchorMax = new Vector2(1f, 0f); hb.pivot = new Vector2(1f, 0f); hb.anchoredPosition = new Vector2(-4, 4); hb.sizeDelta = new Vector2(40, 40);
            ((Image)heartBtn.targetGraphic).color = new Color(0, 0, 0, 0.25f);
            heartBtn.GetComponent<ButtonFx>().accent = false; heartBtn.GetComponent<ButtonFx>().hoverScale = 1.15f;
            var heart = HeartIcon.Make(heartBtn.transform, 22); var hr = (RectTransform)heart.transform;
            hr.anchorMin = hr.anchorMax = new Vector2(0.5f, 0.5f); hr.anchoredPosition = Vector2.zero;
            cardHearts[card] = heart;

            var cardTitle = UiKit.Text(col, d.title, 19, UiKit.Ink, true); UiKit.Size(cardTitle, h: 26);
            cardTitle.textWrappingMode = TextWrappingModes.NoWrap; cardTitle.overflowMode = TextOverflowModes.Ellipsis;
            var who = UiKit.Text(col, d.artist, 15, UiKit.Mute); UiKit.Size(who, h: 20);
            who.textWrappingMode = TextWrappingModes.NoWrap; who.overflowMode = TextOverflowModes.Ellipsis;
            var meta = UiKit.Text(col, $"{d.bpm:0} BPM · {Clock(d.durationSec)} · {d.DifficultyLabel}", 13, UiKit.Mute); UiKit.Size(meta, h: 18);
            meta.textWrappingMode = TextWrappingModes.NoWrap; meta.overflowMode = TextOverflowModes.Ellipsis;
            return card;
        }

        readonly Dictionary<Button, HeartIcon> cardHearts = new Dictionary<Button, HeartIcon>();

        int songPage, songPages = 1;
        const int SongsPerPage = 6;
        TextMeshProUGUI songPageText;
        string songGridKey;

        void RefreshSongGrid()
        {
            int shown = 0, index = 0, total = 0;
            foreach (var (_, d) in songCards) if (SongMatches(d)) total++;
            songPages = Mathf.Max(1, Mathf.CeilToInt(total / (float)SongsPerPage));
            songPage = Mathf.Clamp(songPage, 0, songPages - 1);
            if (songPageText != null) songPageText.text = songPages > 1 ? $"Page {songPage + 1} of {songPages}" : total == 1 ? "1 song" : $"{total} songs";
            foreach (var (card, d) in songCards)
            {
                bool match = SongMatches(d);
                bool onPage = match && index / SongsPerPage == songPage;
                if (match) index++;
                card.gameObject.SetActive(onPage);
                UiKit.SetSelected(card, d == GameSession.Song, new Color(0.30f, 0.20f, 0.18f, 1f));
                if (cardHearts.TryGetValue(card, out var h)) h.Set(GameSession.IsFavorite(d));
                if (onPage) shown++;
            }
            // A new page or filter: its cards pop in one after another.
            string key = filter + "/" + songPage;
            if (key != songGridKey)
            {
                if (songGridKey != null && menu.gameObject.activeSelf) UiSounds.Play(UiSounds.Kind.Whoosh, 0.4f);
                songGridKey = key;
                int i = 0;
                foreach (var (card, _) in songCards) if (card.gameObject.activeSelf) card.GetComponent<ButtonFx>()?.Appear(0.02f + 0.045f * i++);
            }
            songEmpty.text = shown > 0 ? "" : filter == "Favorites"
                ? "No favorites yet.\nPress the heart on a song to keep it here."
                : "No " + filter.ToLowerInvariant() + " dances yet.\nMore songs are coming to the library.";
        }

        bool SongMatches(DanceInfo d) =>
            filter == "All songs" || (filter == "Favorites" && GameSession.IsFavorite(d)) || d.StyleGroup == filter;

        // ---------- 03 Dance configuration ----------
        void BuildConfig()
        {
            var s = NewScreen("config", "Set up your dance");
            s.continueLabel = "Continue"; s.onContinue = () => Go("pre");
            var row = UiKit.HStack(s.root, "Columns", 22); UiKit.Stretch(row);
            row.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperLeft;

            // Column 1: choreography and place
            var c1 = UiKit.VStack(row, "Col1", 8); UiKit.Size(c1, 340, flexW: 0, flexH: 1);
            Heading(c1, "Choreography");
            var sectionButtons = new List<Button>();
            for (int i = 0; i < 4; i++)
            {
                int k = i;
                var b = UiKit.Button(c1, "", () => { GameSession.Section = k; Refresh(); }, UiKit.Style.Secondary, -1, 46, 18);
                sectionButtons.Add(b);
            }
            s.refresh.Add(() =>
            {
                var d = GameSession.Song;
                for (int i = 0; i < sectionButtons.Count; i++)
                {
                    bool has = d != null && i < d.sections.Count;
                    sectionButtons[i].gameObject.SetActive(has);
                    if (!has) continue;
                    var sec = d.sections[i];
                    UiKit.SetLabel(sectionButtons[i], $"{sec.name}  ({Clock(sec.end - sec.start)})");
                    UiKit.SetSelected(sectionButtons[i], GameSession.Section == i);
                }
            });
            Heading(c1, "Place");
            var placeGrid = UiKit.Box(c1, "Places"); UiKit.Size(placeGrid, h: 112);
            var pg = placeGrid.gameObject.AddComponent<GridLayoutGroup>(); pg.cellSize = new Vector2(166, 52); pg.spacing = new Vector2(8, 8);
            foreach (var place in Places.All)
            {
                if (!place.ready) continue;
                var pid = place.id;
                var b = UiKit.Button(placeGrid, place.name, () => { if (pid != Places.Current.id) Places.Travel(pid, "config"); }, UiKit.Style.Secondary, -1, 52, 16);
                s.refresh.Add(() => UiKit.SetSelected(b, GameSession.PlaceId == pid));
            }

            // Column 2: Reachys and tracking
            var c2 = UiKit.VStack(row, "Col2", 8); UiKit.Size(c2, 340, flexW: 0, flexH: 1);
            Heading(c2, "Reachys");
            Toggle(s, c2, "Left Reachy", () => GameSession.LeftReachy, v => GameSession.LeftReachy = v);
            Toggle(s, c2, "Right Reachy", () => GameSession.RightReachy, v => GameSession.RightReachy = v);
            Toggle(s, c2, "Both in sync", () => GameSession.ReachysInSync, v => GameSession.ReachysInSync = v);
            UiKit.Size(UiKit.Text(c2, "In sync: both dance the same part.", 15, UiKit.Faint), h: 22);
            var crew = CompanionCatalog.Load();
            if (crew != null && crew.robots.Count > 0)
            {
                Heading(c2, "More robots (this song)");
                var crewRow = UiKit.HStack(c2, "Crew", 8); UiKit.Size(crewRow, h: 48);
                foreach (var r in crew.robots)
                {
                    var rid = r.id;
                    Button rb = null;
                    rb = UiKit.Button(crewRow, r.displayName, () =>
                    {
                        if (GameSession.Song == null) return;
                        GameSession.SetCompanion(GameSession.Song.id, rid, !GameSession.CompanionOn(GameSession.Song.id, rid)); Refresh();
                    }, UiKit.Style.Secondary, -1, 48, 16);
                    s.refresh.Add(() => UiKit.SetSelected(rb, GameSession.Song != null && GameSession.CompanionOn(GameSession.Song.id, rid)));
                }
                UiKit.Size(UiKit.Text(c2, "They follow the coach, their own way.", 15, UiKit.Faint), h: 22);
            }
            Heading(c2, "Tracking");
            Choice(s, c2, "Body", new[] { "Standing", "Seated" }, () => GameSession.SeatedUpperBody ? 1 : 0, v => GameSession.SeatedUpperBody = v == 1);
            UiKit.Size(UiKit.Text(c2, "Seated: only your upper body counts.", 15, UiKit.Faint), h: 22);

            // Column 3: guides and audio
            var c3 = UiKit.VStack(row, "Col3", 8); UiKit.Size(c3, 340, flexW: 0, flexH: 1);
            Heading(c3, "Guides");
            Toggle(s, c3, "Coach", () => GameSession.ShowCoach, v => GameSession.ShowCoach = v);
            Choice(s, c3, "View", new[] { "Back to you", "Facing you" }, () => director.coach != null && director.coach.facing == DanceCoach.Facing.FacingYou ? 1 : 0,
                   v => { if (director.coach != null) director.coach.SetFacing(v == 1 ? DanceCoach.Facing.FacingYou : DanceCoach.Facing.BackToYou); });
            Toggle(s, c3, "Count-in", () => GameSession.CountIn, v => GameSession.CountIn = v);
            Heading(c3, "Audio");
            VolumeRow(c3, "Music", () => GameSession.MusicVolume, v => { GameSession.MusicVolume = v; director.ApplySettings(); });
            VolumeRow(c3, "Reachy sounds", () => GameSession.RobotVolume, v => GameSession.RobotVolume = v);
        }

        void Toggle(Screen s, Transform parent, string label, Func<bool> get, Action<bool> set)
        {
            var row = UiKit.Row(parent, label, 150);
            Button b = null;
            b = UiKit.Button(row, "", () => { set(!get()); Refresh(); }, UiKit.Style.Secondary, -1, 48, 20);
            s.refresh.Add(() => { UiKit.SetLabel(b, get() ? "On" : "Off"); UiKit.SetSelected(b, get()); });
        }

        void Choice(Screen s, Transform parent, string label, string[] options, Func<int> get, Action<int> set, float labelWidth = 90)
        {
            var row = UiKit.Row(parent, label, labelWidth);
            var buttons = new List<Button>();
            for (int i = 0; i < options.Length; i++)
            {
                int k = i;
                buttons.Add(UiKit.Button(row, options[i], () => { set(k); Refresh(); }, UiKit.Style.Secondary, -1, 48, 18));
            }
            s.refresh.Add(() => { for (int i = 0; i < buttons.Count; i++) UiKit.SetSelected(buttons[i], get() == i); });
        }

        void VolumeRow(Transform parent, string label, Func<float> get, Action<float> set)
        {
            var row = UiKit.Row(parent, label, 150);
            UiKit.Slider(row, get(), v => { set(v); GameSession.Save(); });
        }

        // ---------- 04 Pre-performance ----------
        void BuildPre()
        {
            var s = NewScreen("pre", "Ready to dance?");
            s.live = true;
            s.continueLabel = "Start performance"; s.onContinue = StartPerformance;
            var row = UiKit.HStack(s.root, "Columns", 22); UiKit.Stretch(row);
            row.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperLeft;

            var left = UiKit.Panel(row, "Your dance", UiKit.CardDim, 22, 10); UiKit.Size(left, flexW: 1, flexH: 1);
            Heading(left, "Your dance");
            var summary = UiKit.Text(left, "", 22, UiKit.Ink); UiKit.Size(summary, h: 260);
            s.refresh.Add(() =>
            {
                var d = GameSession.Song; if (d == null) { summary.text = ""; return; }
                var sec = d.sections[Mathf.Clamp(GameSession.Section, 0, d.sections.Count - 1)];
                string robots = GameSession.LeftReachy && GameSession.RightReachy ? "Both Reachys" : GameSession.LeftReachy ? "Left Reachy only" : GameSession.RightReachy ? "Right Reachy only" : "No Reachys";
                var crewCat = CompanionCatalog.Load();
                var joined = new List<string>();
                if (crewCat != null) foreach (var r in crewCat.robots) if (GameSession.CompanionOn(d.id, r.id)) joined.Add(r.displayName);
                if (joined.Count > 0) robots += " + " + string.Join(", ", joined);
                summary.text = $"<b>{d.title}</b>  ·  {d.artist}\n{sec.name}, {Clock(sec.end - sec.start)}\n{Places.Current.name}\n{robots}{(GameSession.ReachysInSync ? ", in sync" : "")}\n" +
                               $"Coach: {(GameSession.ShowCoach ? (director.coach != null && director.coach.facing == DanceCoach.Facing.FacingYou ? "facing you" : "back to you") : "hidden")}\n" +
                               $"{(GameSession.SeatedUpperBody ? "Seated" : "Standing")}, count-in {(GameSession.CountIn ? "on" : "off")}";
            });

            var right = UiKit.Panel(row, "Checks", UiKit.CardDim, 22, 12); UiKit.Size(right, flexW: 1, flexH: 1);
            Heading(right, "Ready check");
            Check(s, right, () =>
                director.BodyTracked ? (UiKit.Good, "Body tracking: tracking you") : (UiKit.Warn, "Body tracking: " + director.TrackingStatus));
            Check(s, right, () => (UiKit.Good, "Reachys: virtual Reachys ready"));
            Check(s, right, () => (UiKit.Faint, "Real robots: not connected (comes with the Reachoreo app link)"));
            Check(s, right, () => (UiKit.Good, GameSession.Song != null && GameSession.Song.hasMusicFile
                ? "Sync: coach and Reachys follow the song's tracked counts" : $"Sync: coach and Reachys follow the same {(GameSession.Song != null ? GameSession.Song.bpm : 120):0} BPM clock"));
            Check(s, right, () => GameSession.Song == null ? (UiKit.Faint, "Audio: no song selected")
                : !GameSession.Song.hasMusicFile ? (UiKit.Warn, "Audio: click track at the dance's tempo (this dance has no song file)")
                : GameSession.Song.songClip != null ? (UiKit.Good, "Audio: song ready, the dance follows its real beats")
                : (UiKit.Warn, "Audio: loading the song..."));
            UiKit.Spacer(right, true);
            UiKit.Size(UiKit.Text(right, "Give yourself about 2 x 2 m of clear space. You stay on your mark the whole dance.", 17, UiKit.Faint), h: 50);
        }

        void Check(Screen s, Transform parent, Func<(Color, string)> get)
        {
            var row = UiKit.HStack(parent, "Check", 12); UiKit.Size(row, h: 54);
            var dot = UiKit.Dot(row, UiKit.Good, 18);
            var t = UiKit.Text(row, "", 19, UiKit.Ink, false, TextAlignmentOptions.MidlineLeft); UiKit.Size(t, flexW: 1, h: 54);
            s.refresh.Add(() => { var (c, text) = get(); dot.color = c; t.text = text; });
        }

        // ---------- How to play ----------
        void BuildHowTo()
        {
            var s = NewScreen("howto", "How to play");
            var grid = UiKit.Box(s.root, "Tips"); UiKit.Stretch(grid);
            var g = grid.gameObject.AddComponent<GridLayoutGroup>(); g.cellSize = new Vector2(344, 250); g.spacing = new Vector2(16, 16);
            Tip(grid, "Hands or controllers", "Use either, and switch any time: pick up the Touch controllers or put them down. Poke a button, or point the ray at it and pull the trigger (or pinch).");
            Tip(grid, "Stay on your mark", "Stand on the orange cross with about 2 x 2 m of clear space. During a dance you never move artificially.");
            Tip(grid, "Follow the coach", "Copy the coral coach in front of you. \"Back to you\": copy directly. \"Facing you\": they are your mirror image. A on the right controller switches.");
            Tip(grid, "See yourself", "Your tracked body is the blue-teal figure in the mirror. Reachy A dances on your left, Reachy B on your right.");
            Tip(grid, "Your score", "Every count, your upper arms and forearms are compared with the coach's (a short delay is fine), and you must move when the coach moves. Standing still is a Miss. When the coach rests, nothing is rated.");
            Tip(grid, "Pause anytime", "The small panel at your waist shows the time and your rating. Press Pause to resume, restart or quit.");
        }

        void Tip(Transform parent, string title, string text)
        {
            var p = UiKit.Panel(parent, title, UiKit.CardDim, 20, 8);
            UiKit.Size(UiKit.Text(p, title, 24, UiKit.Coral, true), h: 32);
            UiKit.Size(UiKit.Text(p, text, 19, UiKit.Ink), h: 170);
        }

        // ---------- Settings ----------
        void BuildSettings()
        {
            var s = NewScreen("settings", "Settings");
            var row = UiKit.HStack(s.root, "Columns", 26); UiKit.Stretch(row);
            row.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperLeft;
            var c1 = UiKit.VStack(row, "Col1", 8); UiKit.Size(c1, 620, flexW: 0, flexH: 1);
            var go = UiKit.HStack(c1, "Places and moods", 12); UiKit.Size(go, h: 52, flexW: 1);
            UiKit.Button(go, "Places", () => Go("places"), UiKit.Style.Secondary, -1, 52, 20);
            UiKit.Button(go, "Reachy moods", () => Go("expressions"), UiKit.Style.Secondary, -1, 52, 20);
            Heading(c1, "Audio");
            VolumeRow(c1, "Music", () => GameSession.MusicVolume, v => { GameSession.MusicVolume = v; director.ApplySettings(); });
            VolumeRow(c1, "Reachy sounds", () => GameSession.RobotVolume, v => GameSession.RobotVolume = v);
            VolumeRow(c1, "Menu sounds", () => GameSession.UiVolume, v => GameSession.UiVolume = v);
            Heading(c1, "Movement");
            Choice(s, c1, "Sync tolerance", new[] { "Relaxed", "Normal", "Strict" }, () => (int)GameSession.Tolerance, v => { GameSession.Tolerance = (SyncTolerance)v; GameSession.Save(); }, 200);
            Choice(s, c1, "Coach view", new[] { "Back to you", "Facing you" }, () => director.coach != null && director.coach.facing == DanceCoach.Facing.FacingYou ? 1 : 0,
                   v => { if (director.coach != null) director.coach.SetFacing(v == 1 ? DanceCoach.Facing.FacingYou : DanceCoach.Facing.BackToYou); }, 200);
            Heading(c1, "Body");
            var calRow = UiKit.Row(c1, "Calibration", 150);
            var calBtn = UiKit.Button(calRow, "Calibrate again", () => { history.Push(current); StartCalibration("settings"); }, UiKit.Style.Secondary, -1, 48, 19);
            s.refresh.Add(() => UiKit.SetLabel(calBtn, GameSession.Calibrated ? $"Calibrate again ({GameSession.Height:0.00} m)" : "Calibrate now"));
            Heading(c1, "Visuals");
            Choice(s, c1, "My body (looking down)", new[] { "Off", "Arms", "Full" }, () => GameSession.BodyView,
                   v => { GameSession.BodyView = v; GameSession.Save(); director.ApplySettings(); }, 200);

            var c2 = UiKit.Panel(row, "Robots", UiKit.CardDim, 20, 8); UiKit.Size(c2, 418, flexW: 0, flexH: 1);
            Heading(c2, "Real Reachy Minis");
            Toggle(s, c2, "Send moves", () => ReachyLink.Enabled, v => ReachyLink.Enabled = v);
            Choice(s, c2, "Follow me", new[] { "A", "B", "Both" }, () => GameSession.Leader, v => { GameSession.Leader = v; GameSession.Save(); }, 120);
            var robotStatus = UiKit.Text(c2, "", 15, UiKit.Ink); UiKit.Size(robotStatus, h: 78);
            robotStatus.enableAutoSizing = true; robotStatus.fontSizeMin = 11; robotStatus.fontSizeMax = 15;
            s.refresh.Add(() =>
            {
                var l = director.link;
                string Line(ReachyLink.Robot r) => r.name + ": " + (r.connected ? (string.IsNullOrEmpty(r.health) ? "connected" : r.health) : r.status);
                robotStatus.text = l == null ? "" : !ReachyLink.Enabled ? "Off. Turn on to make your real Reachys move with the game." :
                    $"{Line(l.a)}\n{Line(l.b)}\nPlug the headset into the Mac and run Tools/reachy_link.sh.";
            });
            // Each robot: wake up, rest, or restart its software (after a power cut it looks for its motors again).
            foreach (var side in new[] { 0, 1 })
            {
                int k = side;
                var row2 = UiKit.Row(c2, k == 0 ? "Reachy A" : "Reachy B", 84);
                ReachyLink.Robot R() => k == 0 ? director.link.a : director.link.b;
                UiKit.Button(row2, "Wake up", () => { if (director.link != null) director.link.Wake(R()); }, UiKit.Style.Secondary, -1, 42, 16);
                UiKit.Button(row2, "Sleep", () => { if (director.link != null) director.link.Sleep(R()); }, UiKit.Style.Secondary, -1, 42, 16);
                UiKit.Button(row2, "Restart", () => { if (director.link != null) director.link.Restart(R()); }, UiKit.Style.Quiet, -1, 42, 16);
            }
            s.live = true;
            Heading(c2, "About");
            UiKit.Size(UiKit.Text(c2,
                "Reachoreo VR, early build.\n\n" +
                "Reachy Mini 3D model and rig by Clement Plays, published by Pollen Robotics (Apache-2.0).\n\n" +
                "Coach, avatar and rooms: made for Reachoreo.\n" + MusicCredits(), 13, UiKit.Ink), h: 96);
        }

        // ---------- Calibration (required before dancing) ----------
        int calStep; float calHold, calNoTrack; string calThen = "main";
        float calHeight, calShoulders, calSpan;
        TextMeshProUGUI calTitle, calText, calStatus, calSteps; Image calDot; RectTransform calBar; Button calSkip;

        void StartCalibration(string then) { calThen = then; calStep = 0; calHold = 0; calNoTrack = 0; Show("calibrate"); }

        void BuildCalibration()
        {
            var s = NewScreen("calibrate", "Set up your body");
            s.home = false; s.settings = false;
            s.continueLabel = "Continue"; s.canContinue = () => calStep == 0 || calStep == 3;
            s.onContinue = () => { if (calStep == 0) { calStep = 1; calHold = 0; } else if (calStep == 3) FinishCalibration(); Refresh(); };
            var col = UiKit.Panel(s.root, "Calibration", UiKit.CardDim, 28, 14); UiKit.Stretch(col);
            calSteps = UiKit.Text(col, "", 18, UiKit.Mute, true); UiKit.Size(calSteps, h: 26);
            calTitle = UiKit.Text(col, "", 34, UiKit.Ink, true); UiKit.Size(calTitle, h: 46);
            calText = UiKit.Text(col, "", 22, UiKit.Ink); UiKit.Size(calText, h: 190);
            var row = UiKit.HStack(col, "Status", 12); UiKit.Size(row, h: 40);
            calDot = UiKit.Dot(row, UiKit.Warn, 20);
            calStatus = UiKit.Text(row, "", 20, UiKit.Ink, false, TextAlignmentOptions.MidlineLeft); UiKit.Size(calStatus, flexW: 1, h: 40);
            var track = UiKit.Box(col, "Hold"); UiKit.Size(track, h: 14); UiKit.Fill(track, UiKit.Card);
            calBar = UiKit.Box(track, "Fill"); calBar.anchorMin = Vector2.zero; calBar.anchorMax = new Vector2(0, 1); calBar.offsetMin = calBar.offsetMax = Vector2.zero;
            UiKit.Fill(calBar, UiKit.Teal);
            UiKit.Spacer(col, true);
            calSkip = UiKit.Button(col, "Continue without calibration (scores less accurate)", () => { GameSession.Calibrated = false; Leave(); }, UiKit.Style.Quiet, -1, 52, 18);
            s.refresh.Add(RefreshCalibration);
        }

        void RefreshCalibration()
        {
            if (calTitle == null) return;
            calSteps.text = $"STEP {calStep + 1} OF 4";
            calBar.parent.gameObject.SetActive(calStep == 1 || calStep == 2);
            calBar.anchorMax = new Vector2(Mathf.Clamp01(calHold / (calStep == 1 ? 2f : 1.5f)), 1);
            calSkip.gameObject.SetActive(calStep > 0 && calNoTrack > 15f);
            switch (calStep)
            {
                case 0:
                    calTitle.text = "Hands or controllers";
                    calText.text = "You can play with your hands or with the Touch controllers, and switch any time.\n\n" +
                                   "<b>To use the controllers:</b> press the Meta button (the round one) on each controller until it lights up. " +
                                   "The game switches to them as soon as you pick them up: point the ray at a button and pull the trigger.\n" +
                                   "If they don't wake up: check the AA batteries, or pair them in the Meta Horizon app (Devices > your headset > Controllers).";
                    var mode = UnityEngine.XR.Interaction.Toolkit.Inputs.XRInputModalityManager.currentInputMode.Value;
                    bool hands = mode == UnityEngine.XR.Interaction.Toolkit.Inputs.XRInputModalityManager.InputMode.TrackedHand;
                    bool ctrl = mode == UnityEngine.XR.Interaction.Toolkit.Inputs.XRInputModalityManager.InputMode.MotionController;
                    calDot.color = hands || ctrl ? UiKit.Good : UiKit.Warn;
                    calStatus.text = ctrl ? "Using: Touch controllers" : hands ? "Using: your hands (pick up a controller to switch)" : "No hands or controllers seen yet";
                    break;
                case 1:
                    calTitle.text = "Stand still";
                    calText.text = "Stand on the orange cross, facing the mirror. Stand tall, arms relaxed at your sides, and hold still for 2 seconds.\nThis measures your height and shoulders.";
                    break;
                case 2:
                    calTitle.text = "Make a T";
                    calText.text = "Stretch both arms straight out to the sides, level with your shoulders, palms down. Hold for 1.5 seconds.\nThis measures your arm span, so the score fits your body.";
                    break;
                default:
                    calTitle.text = "All set";
                    calText.text = $"Height: about {calHeight:0.00} m\nArm span: {calSpan:0.00} m\nArm length: {Mathf.Max(0.3f, (calSpan - calShoulders) / 2f):0.00} m\n\nYou can redo this any time in Settings.";
                    calDot.color = UiKit.Good; calStatus.text = "Calibrated";
                    break;
            }
        }

        void CalibrationTick(float dt)
        {
            if (calStep == 0 || calStep == 3) { liveTimer += 0f; if (Time.frameCount % 15 == 0) RefreshCalibration(); return; }
            if (!director.BodyTracked)
            {
                calNoTrack += dt; calHold = 0;
                calDot.color = UiKit.Warn; calStatus.text = "Body tracking: " + director.TrackingStatus;
                RefreshCalibration(); return;
            }
            calNoTrack = 0;
            Transform head = director.Bone("FullBody_Head"), sl = director.Bone("FullBody_LeftArmUpper"), sr = director.Bone("FullBody_RightArmUpper");
            Transform el = director.Bone("FullBody_LeftArmLower"), er = director.Bone("FullBody_RightArmLower");
            Transform wl = director.Bone("FullBody_LeftHandWrist"), wr = director.Bone("FullBody_RightHandWrist");
            Transform pl = director.Bone("FullBody_LeftHandPalm"), pr = director.Bone("FullBody_RightHandPalm");
            if (head == null || sl == null || sr == null || el == null || er == null || wl == null || wr == null) return;
            Vector3 ual = (el.position - sl.position).normalized, uar = (er.position - sr.position).normalized;
            Vector3 fal = (wl.position - el.position).normalized, far = (wr.position - er.position).normalized;
            bool ok;
            if (calStep == 1)
            {
                ok = Vector3.Dot(ual, Vector3.down) > 0.8f && Vector3.Dot(uar, Vector3.down) > 0.8f;
                calStatus.text = ok ? "Hold still..." : "Let your arms hang at your sides";
                if (ok) { calHeight = Mathf.Lerp(calHeight > 0 ? calHeight : head.position.y + 0.11f, head.position.y + 0.11f, 0.1f); calShoulders = (sr.position - sl.position).magnitude; }
            }
            else
            {
                // Two ways to pass, so it works with hands and with controllers (with controllers in your hands the
                // headset only estimates your elbows, so "straight elbows" alone can fail on a perfectly good T):
                //  1. arm segments: upper arms level and opposite, elbows fairly straight;
                //  2. hands: both near shoulder height and far apart (at least 80 % of your height, or 1.1 m).
                bool level = Mathf.Abs(ual.y) < 0.45f && Mathf.Abs(uar.y) < 0.45f;
                bool straight = Vector3.Dot(ual, fal) > 0.7f && Vector3.Dot(uar, far) > 0.7f;
                bool apart = Vector3.Dot(ual, uar) < -0.5f;
                float shoulderY = (sl.position.y + sr.position.y) * 0.5f;
                Vector3 across = wr.position - wl.position; across.y = 0f;
                bool handsLevel = Mathf.Abs(wl.position.y - shoulderY) < 0.25f && Mathf.Abs(wr.position.y - shoulderY) < 0.25f;
                bool handsWide = across.magnitude > (calHeight > 1f ? 0.8f * calHeight : 1.1f);
                ok = (level && straight && apart) || (handsLevel && handsWide);
                calStatus.text = ok ? "Hold it..."
                               : !handsLevel && !level ? "Lift both arms to shoulder height"
                               : !handsWide && !apart ? "Stretch your arms out wide, to the sides"
                               : "Straighten your arms";
                if (Time.frameCount % 90 == 0) Debug.Log($"Reachoreo: T-pose check: arms level {level} straight {straight} apart {apart}; hands level {handsLevel} wide {handsWide} ({across.magnitude:0.00} m)");
                if (ok) calSpan = ((pl != null ? pl.position : wl.position) - (pr != null ? pr.position : wr.position)).magnitude + (pl != null ? 0.12f : 0.2f);
            }
            calDot.color = ok ? UiKit.Good : UiKit.Warn;
            calHold = ok ? calHold + dt : 0f;
            if (calHold >= (calStep == 1 ? 2f : 1.5f)) { calStep++; calHold = 0; director.BuzzBoth(0.4f, 0.1f); }
            RefreshCalibration();
            navContinue.interactable = calStep == 0 || calStep == 3;
        }

        void FinishCalibration()
        {
            GameSession.Calibrated = true;
            GameSession.Height = calHeight; GameSession.ShoulderWidth = calShoulders; GameSession.ArmSpan = calSpan;
            GameSession.ArmLength = Mathf.Max(0.3f, (calSpan - calShoulders) / 2f);
            GameSession.Save();
            Leave();
        }

        void Leave()
        {
            if (calThen == "songs") Go("songs");
            else if (calThen == "settings") Back();
            else { history.Clear(); Show("main"); }
        }

        // ---------- Places ----------
        void BuildPlaces()
        {
            var s = NewScreen("places", "Choose a place");
            var grid = UiKit.Box(s.root, "Places"); UiKit.Stretch(grid);
            var g = grid.gameObject.AddComponent<GridLayoutGroup>(); g.cellSize = new Vector2(344, 250); g.spacing = new Vector2(16, 16);
            foreach (var place in Places.All)
            {
                var p = place;
                Button card = UiKit.Button(grid, "", () => { if (p.ready && p.id != Places.Current.id) Places.Travel(p.id, "main"); });
                card.transform.Find("Label").gameObject.SetActive(false);
                card.interactable = p.ready;
                var col = UiKit.VStack(card.transform, "Card", 8, 14); UiKit.Stretch(col);
                var tile = UiKit.Box(col, "Art"); UiKit.Size(tile, h: 120); UiKit.Fill(tile, p.color);
                UiKit.Size(UiKit.Text(col, p.name, 24, UiKit.Ink, true), h: 30);
                var sub = UiKit.Text(col, p.blurb, 17, UiKit.Mute); UiKit.Size(sub, h: 44);
                s.refresh.Add(() => { bool here = p.id == Places.Current.id; UiKit.SetSelected(card, here, new Color(0.34f, 0.22f, 0.19f, 1f)); sub.text = here ? "You are here." : p.blurb; });
            }
        }

        // ---------- 06 Summary ----------
        void BuildSummary()
        {
            var s = NewScreen("summary", "Your performance");
            s.back = false; s.settings = false;
            var col = UiKit.VStack(s.root, "Summary", 16); UiKit.Stretch(col);
            var headline = UiKit.Text(col, "", 40, UiKit.Ink, true); UiKit.Size(headline, h: 54);
            var grid = UiKit.Box(col, "Stats"); UiKit.Size(grid, h: 300);
            var g = grid.gameObject.AddComponent<GridLayoutGroup>(); g.cellSize = new Vector2(339, 140); g.spacing = new Vector2(14, 14);
            var stats = new List<(TextMeshProUGUI value, Func<string> get)>();
            void Stat(string label, Func<string> get)
            {
                var p = UiKit.Panel(grid, label, UiKit.CardDim, 18, 4);
                UiKit.Size(UiKit.Text(p, label.ToUpperInvariant(), 16, UiKit.Mute, true), h: 22);
                var v = UiKit.Text(p, "", 38, UiKit.Ink, true); UiKit.Size(v, h: 80);
                stats.Add((v, get));
            }
            var f = director.free;
            float Avg(float sum) => f.Counts > 0 ? 100f * sum / f.Counts : 0f;
            Stat("Points", () => director.Points.ToString("N0"));
            Stat("Best combo", () => $"{director.BestStreak}" + (director.BestStreak >= PerformanceDirector.FeverAt ? "  (Fever!)" : ""));
            Stat("Ratings", () => $"<size=24>{director.Excellent} Excellent · {director.Great} Great\n{director.Nice} Nice · {director.Ok} OK · {director.Miss} Miss</size>");
            Stat("In motion / Sync", () => director.Freestyle ? $"{(f.Counts > 0 ? 100f * f.Moving / f.Counts : 0f):0}% of the time" : director.Perfect + director.GoodCount + director.Ok + director.Miss > 0 ? $"{director.SyncPercent:0}% in sync" : "No score");
            Stat("Your dancing", () => director.Freestyle ? $"<size=24>Energy {Avg(f.EnergySum):0}% · Variety {Avg(f.VarietySum):0}%\nSize {Avg(f.SizeSum):0}% · On the beat {Avg(f.BeatSum):0}%</size>" : $"Body tracked {director.TrackedPercent:0}%");
            Stat("Reachy", () => director.Freestyle ? $"<size=26>Danced with you\n{f.ReachyMoments} big moments ({Avg(f.ReachySum):0}%)</size>" : $"Completed {director.Progress01 * 100f:0}% · {Clock(director.Elapsed)}");
            var buttons = UiKit.HStack(col, "Buttons", 14); UiKit.Size(buttons, h: 76);
            UiKit.Button(buttons, "Replay", () => { HideMenuForDance(); director.Restart(); }, UiKit.Style.Primary, 300, 72, 26);
            UiKit.Button(buttons, "Choose another song", () => { history.Clear(); history.Push("main"); Show("songs"); }, UiKit.Style.Secondary, 360, 72, 24);
            UiKit.Button(buttons, "Main menu", Home, UiKit.Style.Secondary, 260, 72, 24);
            s.refresh.Add(() =>
            {
                float sync = director.SyncPercent;
                bool scored = director.Perfect + director.GoodCount + director.Ok + director.Miss > 0;
                float moving = director.free.Counts > 0 ? 100f * director.free.Moving / director.free.Counts : 0f;
                headline.text = director.Progress01 < 0.99f ? "Dance ended early"
                              : director.Freestyle ? (moving >= 90 ? "Unstoppable! You never stopped dancing" : moving >= 70 ? "Great freestyle!" : moving >= 45 ? "Nice moves, keep them coming" : "Good start: keep moving all the way")
                              : !scored ? "Dance complete" : sync >= 85 ? "In perfect sync!" : sync >= 70 ? "Great dancing!" : sync >= 50 ? "Nice work, keep going" : "Good start, try again";
                foreach (var (v, get) in stats) v.text = get();
            });
        }

        void BuildExitConfirm()
        {
            exitConfirm = UiKit.Box(menuRoot, "Exit Confirm"); UiKit.Stretch(exitConfirm);
            UiKit.Fill(exitConfirm, new Color(0, 0, 0, 0.6f), false);
            var p = UiKit.Panel(exitConfirm, "Dialog", UiKit.Card, 30, 18);
            exitDialog = p;
            p.anchorMin = p.anchorMax = new Vector2(0.5f, 0.5f); p.sizeDelta = new Vector2(520, 250);
            UiKit.Size(UiKit.Text(p, "Leave Reachoreo?", 32, UiKit.Ink, true, TextAlignmentOptions.Center), h: 50);
            UiKit.Size(UiKit.Text(p, "Your settings and favorites are saved.", 20, UiKit.Mute, false, TextAlignmentOptions.Center), h: 30);
            var b = UiKit.HStack(p, "Buttons", 14, 0, TextAnchor.MiddleCenter); UiKit.Size(b, h: 70);
            var stay = UiKit.Button(b, "Stay", () => exitConfirm.gameObject.SetActive(false), UiKit.Style.Secondary, 200, 64);
            stay.GetComponent<ButtonFx>().clickSound = UiSounds.Kind.Back;
            UiKit.Button(b, "Exit", () => { GameSession.Save(); Application.Quit(); }, UiKit.Style.Primary, 200, 64);
            exitConfirm.gameObject.SetActive(false);
        }

        // ================= 05 Live dance (HUD) =================

        void BuildHud(Transform anchor)
        {
            hud = UiKit.WorldCanvas(anchor, "Dance HUD", new Vector2(640, 250), hudPosition, Quaternion.Euler(hudTilt, 0, 0));
            hudRoot = UiKit.Box(hud.transform, "Root"); UiKit.Stretch(hudRoot);
            var bg = UiKit.Box(hudRoot, "Background"); UiKit.Stretch(bg); UiKit.Fill(bg, new Color(0.075f, 0.075f, 0.085f, 0.86f));
            UiKit.Deco(hudRoot, null, UiKit.Coral, Vector2.zero, Vector2.zero).rectTransform.SetTopStrip(6f, 16f);
            var col = UiKit.VStack(hudRoot, "Layout", 8, 18); UiKit.Stretch(col);
            var top = UiKit.HStack(col, "Top", 10); UiKit.Size(top, h: 30);
            hudPhrase = UiKit.Text(top, "", 19, UiKit.Mute, false, TextAlignmentOptions.MidlineLeft); UiKit.Size(hudPhrase, flexW: 1, h: 30);
            hudPhrase.enableAutoSizing = true; hudPhrase.fontSizeMin = 13; hudPhrase.fontSizeMax = 19;
            hudTime = UiKit.Text(top, "", 19, UiKit.Mute, false, TextAlignmentOptions.MidlineRight); UiKit.Size(hudTime, 160, 30);
            var track = UiKit.Box(col, "Progress"); UiKit.Size(track, h: 10); UiKit.Fill(track, UiKit.CardDim);
            hudFill = UiKit.Box(track, "Fill"); hudFill.anchorMin = Vector2.zero; hudFill.anchorMax = new Vector2(0, 1); hudFill.offsetMin = hudFill.offsetMax = Vector2.zero;
            UiKit.Fill(hudFill, UiKit.Coral, false);
            hudHead = UiKit.Deco(track, UiKit.Circle, UiKit.Warn, new Vector2(20, 20), Vector2.zero).rectTransform;
            hudHead.anchorMin = hudHead.anchorMax = new Vector2(0f, 0.5f);
            var mid = UiKit.HStack(col, "Mid", 10); UiKit.Size(mid, h: 80);
            hudBig = UiKit.Text(mid, "", 52, UiKit.Ink, true, TextAlignmentOptions.MidlineLeft); UiKit.Size(hudBig, flexW: 1, h: 80);
            hudSmall = UiKit.Text(mid, "", 20, UiKit.Mute, false, TextAlignmentOptions.MidlineRight); UiKit.Size(hudSmall, 200, 80);
            var meter = UiKit.HStack(col, "Meter", 10); UiKit.Size(meter, h: 18);
            UiKit.Size(UiKit.Text(meter, "ARM MATCH", 14, UiKit.Mute, true, TextAlignmentOptions.MidlineLeft), 110, 18);
            var mtrack = UiKit.Box(meter, "Track"); UiKit.Size(mtrack, flexW: 1, h: 10); UiKit.Fill(mtrack, UiKit.CardDim);
            hudMeter = UiKit.Box(mtrack, "Fill"); hudMeter.anchorMin = Vector2.zero; hudMeter.anchorMax = new Vector2(0, 1); hudMeter.offsetMin = hudMeter.offsetMax = Vector2.zero;
            hudMeterImg = UiKit.Fill(hudMeter, UiKit.Teal, false);

            hudPlayRow = UiKit.HStack(col, "Play Row", 10); UiKit.Size(hudPlayRow, h: 60);
            UiKit.Button(hudPlayRow, "Pause", PauseGame, UiKit.Style.Secondary, 180, 56);
            UiKit.Spacer(hudPlayRow);
            hudEnd = UiKit.Button(hudPlayRow, "End free dance", Home, UiKit.Style.Secondary, 240, 56);

            hudPauseRow = UiKit.HStack(col, "Pause Row", 10); UiKit.Size(hudPauseRow, h: 60);
            UiKit.Button(hudPauseRow, "Resume", ResumeGame, UiKit.Style.Primary, 180, 56);
            UiKit.Button(hudPauseRow, "Restart", () => director.Restart(), UiKit.Style.Secondary, 180, 56);
            UiKit.Button(hudPauseRow, "Quit to menu", Home, UiKit.Style.Secondary, 220, 56);
            hud.gameObject.SetActive(false);
        }

        public void HideForDance() { history.Clear(); history.Push("main"); HideMenuForDance(); }

        void ShowHud()
        {
            if (hud.gameObject.activeSelf) return;
            hud.gameObject.SetActive(true);
            StartCoroutine(UiAnim.PopIn(hudRoot, 0.28f, 0.9f));
        }

        void HideMenuForDance()
        {
            ShowHud();
            UiSounds.Play(UiSounds.Kind.Go, 0.8f);
            CloseMenu();
        }

        void StartPerformance()
        {
            if (GameSession.Song == null) return;
            HideMenuForDance();
            director.StartDance(GameSession.Song, GameSession.Section);
        }

        /// <summary>From the song card: the whole song, with the coach or freestyle with Reachy.</summary>
        void StartFromSong(bool freestyle)
        {
            var d = GameSession.Song;
            if (d == null) return;
            history.Clear(); history.Push("main");
            HideMenuForDance();
            if (freestyle) director.StartFreestyle(d);
            else director.StartDance(d, 0);
        }

        void StartFollowMe()
        {
            history.Clear(); history.Push("main");
            HideMenuForDance();
            director.StartFollowMe();
        }

        void StartFreeDance()
        {
            history.Clear(); history.Push("main");
            HideMenuForDance();
            director.StartFreeDance();
        }

        void OnDanceFinished()
        {
            history.Clear(); history.Push("main");
            Show("summary");
        }

        void UpdateHud()
        {
            var st = director.state;
            bool paused = st == PerformanceDirector.State.Paused;
            bool free = director.section == null;
            hudPlayRow.gameObject.SetActive(!paused);
            hudPauseRow.gameObject.SetActive(false);   // paused: the pause screen opens in front of you instead
            if (resumeCount > 0)
            {
                hudBig.text = resumeCount.ToString(); hudBig.fontSize = 60; hudBig.color = UiKit.Coral;
                hudSmall.text = "Back in"; hudPhrase.text = director.song != null ? director.song.title : "";
                return;
            }
            hudEnd.gameObject.SetActive(free);
            UiKit.SetLabel(hudEnd, director.Following ? "End follow me" : "End free dance");

            if (free)
            {
                bool justActed = Time.unscaledTime - ControllerExpressionInput.LastActionTime < 3f;
                string buttons = "A happy · B surprised · X calm · Y dance · right stick in: Reachy's eyes";
                hudPhrase.text = justActed ? ControllerExpressionInput.LastAction
                               : director.Following ? (Time.unscaledTime % 12f < 4f ? "Follow me: the Reachys copy you" + (ReachyLink.Enabled ? " (real robots too)" : "") : buttons)
                               : (Time.unscaledTime % 12f < 4f ? "Free dance: " + (director.song != null ? director.song.title : "") + " · move however you like" : buttons);
                hudTime.text = Clock(director.Elapsed);
                hudFill.anchorMax = new Vector2(0, 1);
                hudHead.anchorMin = hudHead.anchorMax = new Vector2(0f, 0.5f);
                hudBig.text = paused ? "Paused" : "";
                hudSmall.text = "";
                if (director.Following && director.link != null)
                {
                    hudBig.fontSize = 22; hudBig.color = UiKit.Mute;
                    hudBig.text = paused ? "Paused" : "Real Reachy A: " + director.link.a.status + "\nReal Reachy B: " + director.link.b.status;
                }
                return;
            }
            var song = director.song; var sec = director.section;
            hudPhrase.text = song.PhraseAt(director.DanceTime);
            hudTime.text = Clock(director.DanceTime - sec.start) + " / " + Clock(sec.end - sec.start);
            hudFill.anchorMax = new Vector2(director.Progress01, 1);
            hudHead.anchorMin = hudHead.anchorMax = new Vector2(director.Progress01, 0.5f);
            if (paused) { hudBig.text = "Paused"; hudBig.color = UiKit.Ink; hudSmall.text = ""; return; }
            if (st == PerformanceDirector.State.Loading) { hudBig.text = "Loading song"; hudBig.color = UiKit.Mute; hudSmall.text = ""; return; }
            if (st == PerformanceDirector.State.CountIn)
            {
                int n = Mathf.CeilToInt(director.CountInLeft * song.bpm / 60f);
                hudBig.text = n.ToString(); hudBig.color = UiKit.Coral; hudSmall.text = "Get ready";
                return;
            }
            hudMeter.anchorMax = new Vector2(director.BodyTracked ? director.LiveMatch : 0f, 1);
            hudMeterImg.color = director.LiveMatch > 0.75f ? UiKit.Coral : UiKit.Teal;
            // Ratings, combo and score show by the coach (DanceFeedback); here only the hints ("keep moving").
            string j = director.LastJudgementAge < 0.9f && director.LastJudgement.StartsWith("Miss:") ? director.LastJudgement.Substring(6) : "";
            hudBig.text = j; hudBig.fontSize = 34;
            hudBig.color = j == "Perfect" ? UiKit.Coral : j == "Good" ? UiKit.Teal : j == "Miss" || j == "Not tracked" ? UiKit.Faint : UiKit.Ink;
            hudSmall.text = director.Freestyle ? "Freestyle: keep moving, try new moves, make Reachy dance" : director.CoachResting ? "Rest, get ready" : "";
        }

        // ================= Motion: screens, panel, dialogs =================

        /// <summary>The new screen slides in from the side you're heading (right going forward, left going back) and
        /// fades up while the old one slides away; its buttons pop in one after another.</summary>
        void Transition(RectTransform from, RectTransform to, int dir, string id)
        {
            if (screenAnim != null)
            {
                StopCoroutine(screenAnim); screenAnim = null;
                if (animOut != null && animOut != to && animOut != from) { animOut.gameObject.SetActive(false); ResetScreen(animOut); }
            }
            ResetScreen(to);
            animOut = from;
            screenAnim = StartCoroutine(DoTransition(from, to, dir));
            if (decor != null) decor.SetScreen(id);
            if (id == "main" && mainTitle != null) StartCoroutine(TypeIn(mainTitle, 0.05f));
            if (from != null) UiSounds.Play(UiSounds.Kind.Whoosh, 0.6f);
            int i = 0;
            foreach (var fx in to.GetComponentsInChildren<ButtonFx>(false)) fx.Appear(0.07f + Mathf.Min(i++, 14) * 0.024f);
        }

        TextMeshProUGUI mainTitle;

        /// <summary>Letters appear one by one (a typed-in title).</summary>
        static System.Collections.IEnumerator TypeIn(TextMeshProUGUI t, float perLetter)
        {
            t.ForceMeshUpdate();
            int n = t.textInfo.characterCount;
            for (int i = 0; i <= n; i++) { t.maxVisibleCharacters = i; yield return new WaitForSecondsRealtime(perLetter); }
            t.maxVisibleCharacters = 99999;
        }

        static void ResetScreen(RectTransform r)
        {
            var g = UiAnim.Group(r); g.alpha = 1f; g.blocksRaycasts = true; g.interactable = true;
            r.anchoredPosition = Vector2.zero; r.localScale = Vector3.one;
        }

        System.Collections.IEnumerator DoTransition(RectTransform from, RectTransform to, int dir)
        {
            var gt = UiAnim.Group(to); var gf = from != null ? UiAnim.Group(from) : null;
            if (gf != null) { gf.blocksRaycasts = false; gf.interactable = false; }
            const float T = 0.32f;
            float titleW = Mathf.Min(headerTitle.preferredWidth, 760f);
            for (float e = 0f; e < T; e += Time.unscaledDeltaTime)
            {
                float k = e / T;
                gt.alpha = UiAnim.OutCubic(k * 1.25f);
                to.anchoredPosition = new Vector2(dir * 80f * (1f - UiAnim.OutCubic(k)), 0f);
                to.localScale = Vector3.one * Mathf.Lerp(0.985f, 1f, UiAnim.OutCubic(k));
                if (from != null)
                {
                    float ko = Mathf.Clamp01(k / 0.6f);
                    gf.alpha = 1f - ko;
                    from.anchoredPosition = new Vector2(-dir * 60f * UiAnim.InCubic(ko), 0f);
                }
                headerTitle.alpha = UiAnim.OutCubic(k * 1.5f);
                titleBar.sizeDelta = new Vector2(titleW * UiAnim.OutCubic(Mathf.Clamp01((k - 0.15f) / 0.85f)), 5f);
                yield return null;
            }
            ResetScreen(to); headerTitle.alpha = 1f; titleBar.sizeDelta = new Vector2(titleW, 5f);
            if (from != null) { from.gameObject.SetActive(false); ResetScreen(from); }
            animOut = null; screenAnim = null;
        }

        void ResetMenuRoot()
        {
            var g = UiAnim.Group(menuRoot); g.alpha = 1f; g.blocksRaycasts = true; menuRoot.localScale = Vector3.one;
        }

        /// <summary>The menu panel grows in (from 92 %) and fades up.</summary>
        void OpenMenu()
        {
            if (menuAnim != null) StopCoroutine(menuAnim);
            menuClosing = false; ResetMenuRoot();
            UiSounds.Play(UiSounds.Kind.Open, 0.7f);
            menuAnim = StartCoroutine(UiAnim.PopIn(menuRoot, 0.3f, 0.92f));
        }

        /// <summary>The menu panel shrinks away and fades out, then hides.</summary>
        void CloseMenu()
        {
            if (!menu.gameObject.activeSelf) return;
            if (menuAnim != null) StopCoroutine(menuAnim);
            menuClosing = true;
            menuAnim = StartCoroutine(CloseRoutine());
        }

        System.Collections.IEnumerator CloseRoutine()
        {
            var g = UiAnim.Group(menuRoot); g.blocksRaycasts = false;
            const float T = 0.2f;
            for (float e = 0f; e < T; e += Time.unscaledDeltaTime)
            {
                float k = e / T;
                g.alpha = 1f - UiAnim.OutCubic(k);
                menuRoot.localScale = Vector3.one * Mathf.Lerp(1f, 0.93f, UiAnim.OutCubic(k));
                yield return null;
            }
            menu.gameObject.SetActive(false);
            ResetMenuRoot();
            menuClosing = false; menuAnim = null;
        }

        void ShowExitConfirm()
        {
            exitConfirm.gameObject.SetActive(true);
            UiSounds.Play(UiSounds.Kind.Open, 0.8f);
            StartCoroutine(UiAnim.PopIn(exitDialog, 0.26f, 0.85f));
        }

        // ================= Pause =================

        /// <summary>Paused: a full panel in front of you (not the small one at your waist): resume with a 3-2-1,
        /// restart, change the volume, another song, or the main menu.</summary>
        void BuildPause()
        {
            var s = NewScreen("pause", "Paused");
            s.back = false; s.home = false; s.settings = true;
            var row = UiKit.HStack(s.root, "Pause", 26); UiKit.Stretch(row);
            row.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperLeft;

            var left = UiKit.Panel(row, "Now playing", UiKit.CardDim, 24, 10); UiKit.Size(left, 500, flexW: 0, flexH: 1);
            Heading(left, "Now playing");
            var title = UiKit.Text(left, "", 34, UiKit.Ink, true); UiKit.Size(title, h: 46);
            title.textWrappingMode = TextWrappingModes.NoWrap; title.overflowMode = TextOverflowModes.Ellipsis;
            var mode = UiKit.Text(left, "", 19, UiKit.Mute); UiKit.Size(mode, h: 26);
            var track = UiKit.Box(left, "Progress"); UiKit.Size(track, h: 10); UiKit.Fill(track, UiKit.Card);
            var fill = UiKit.Box(track, "Fill"); fill.anchorMin = Vector2.zero; fill.anchorMax = new Vector2(0, 1); fill.offsetMin = fill.offsetMax = Vector2.zero;
            UiKit.Fill(fill, UiKit.Coral);
            var stats = UiKit.Text(left, "", 20, UiKit.Ink); UiKit.Size(stats, h: 56);
            Heading(left, "Volume");
            VolumeRow(left, "Music", () => GameSession.MusicVolume, v => { GameSession.MusicVolume = v; director.ApplySettings(); });
            VolumeRow(left, "Reachy sounds", () => GameSession.RobotVolume, v => GameSession.RobotVolume = v);
            VolumeRow(left, "Menu sounds", () => GameSession.UiVolume, v => GameSession.UiVolume = v);
            s.refresh.Add(() =>
            {
                var d = director.song; var sec = director.section;
                title.text = director.Following ? "Follow me" : d != null ? d.title : "Free dance";
                mode.text = director.Following ? "The Reachys copy you" : sec == null ? "Free dance, no score" : director.Freestyle ? "Freestyle with Reachy" : "Dance with the coach";
                float p = sec != null ? director.Progress01 : 0f;
                fill.anchorMax = new Vector2(p, 1);
                stats.text = sec == null ? $"Dancing for {Clock(director.Elapsed)}"
                           : $"{Clock(director.DanceTime - sec.start)} of {Clock(sec.end - sec.start)}   ·   {director.Points:N0} points   ·   combo {director.Streak}";
            });

            var right = UiKit.VStack(row, "Buttons", 14, 6, TextAnchor.MiddleCenter); UiKit.Size(right, flexW: 1, flexH: 1);
            UiKit.Spacer(right, true);
            UiKit.Button(right, "Resume", ResumeGame, UiKit.Style.Primary, -1, 100, 34);
            UiKit.Button(right, "Restart", () => { CancelResume(); HideMenuForDance(); director.Restart(); }, UiKit.Style.Secondary, -1, 70, 24);
            var other = UiKit.Button(right, "Choose another song", () =>
            {
                bool free = director.section == null;
                CancelResume(); director.ToMenu(); history.Clear(); history.Push("main"); navDir = -1;
                if (free) Show("freestyle"); else { songPage = 0; Show("songs"); }
            }, UiKit.Style.Secondary, -1, 70, 24);
            s.refresh.Add(() => UiKit.SetLabel(other, director.section == null ? "Other freestyle modes" : "Choose another song"));
            var quit = UiKit.Button(right, "Quit to menu", Home, UiKit.Style.Quiet, -1, 60, 22);
            quit.GetComponent<ButtonFx>().clickSound = UiSounds.Kind.Back;
            var hint = UiKit.Text(right, "Menu button on the left controller: pause and resume", 16, UiKit.Faint, false, TextAlignmentOptions.Center);
            UiKit.Size(hint, h: 26);
            UiKit.Spacer(right, true);
        }

        bool Dancing => director.state == PerformanceDirector.State.Playing || director.state == PerformanceDirector.State.CountIn ||
                        director.state == PerformanceDirector.State.FreeDance || director.state == PerformanceDirector.State.FollowMe;

        void PauseGame()
        {
            if (resumeRoutine != null) { CancelResume(); history.Clear(); Show("pause"); return; }   // paused again during 3-2-1
            if (!Dancing) return;
            director.Pause();
            if (director.state != PerformanceDirector.State.Paused) return;
            history.Clear(); navDir = 0;
            Show("pause");
        }

        void ResumeGame()
        {
            if (director.state != PerformanceDirector.State.Paused) return;
            CancelResume();
            ShowHud();
            CloseMenu();
            // Dancing to a song: count 3-2-1 so you're ready on the beat. Free dance and Follow me go straight on.
            if (director.section == null) { UiSounds.Play(UiSounds.Kind.Go, 0.8f); director.Resume(); return; }
            resumeRoutine = StartCoroutine(ResumeCountdown());
        }

        System.Collections.IEnumerator ResumeCountdown()
        {
            for (int n = 3; n >= 1; n--)
            {
                resumeCount = n;
                UiSounds.Play(UiSounds.Kind.Tick, 1f);
                yield return new WaitForSecondsRealtime(0.6f);
            }
            resumeCount = 0; resumeRoutine = null;
            UiSounds.Play(UiSounds.Kind.Go, 0.8f);
            director.Resume();
        }

        void CancelResume()
        {
            if (resumeRoutine != null) StopCoroutine(resumeRoutine);
            resumeRoutine = null; resumeCount = 0;
        }

        void TogglePause()
        {
            if (director.state == PerformanceDirector.State.Paused && resumeRoutine == null)
            {
                if (current == "pause" && menu.gameObject.activeSelf && !menuClosing) ResumeGame();
            }
            else PauseGame();
        }

        // The headset's system menu or taking the headset off pauses the dance.
        // (Headset only: in the Unity editor, clicking another window isn't taking the headset off.)
#if !UNITY_EDITOR
        void OnApplicationPause(bool paused) { if (paused && director != null && Dancing) PauseGame(); }
        void OnApplicationFocus(bool focus) { if (!focus && director != null && Dancing) PauseGame(); }
#endif

        static ButtonControl MenuButton()
        {
            var d = InputSystem.GetDevice<XRController>(UnityEngine.InputSystem.CommonUsages.LeftHand);
            if (d == null) return null;
            return d.TryGetChildControl<ButtonControl>("menu") ?? d.TryGetChildControl<ButtonControl>("menuButton") ?? d.TryGetChildControl<ButtonControl>("start");
        }

        static bool MenuButtonPressed() { var b = MenuButton(); return b != null && b.wasPressedThisFrame; }

        // ================= Helpers =================

        static string Clock(float seconds)
        {
            seconds = Mathf.Max(0f, seconds);
            return $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}";
        }

        static string MusicCredits()
        {
            var lines = new List<string>();
            foreach (var d in DanceLibrary.All) if (d.Credit != null) lines.Add("\u2022 " + d.Credit);
            return lines.Count > 0 ? "Music:\n" + string.Join("\n", lines) : "Music: Encendido uses a click track. Your own songs stay on this headset.";
        }

        static string Dots(int n) => new string('●', Mathf.Clamp(n, 0, 3)) + new string('○', 3 - Mathf.Clamp(n, 0, 3));
    }
}
