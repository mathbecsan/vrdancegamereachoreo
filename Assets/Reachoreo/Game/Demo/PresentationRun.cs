#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Reachoreo
{
    /// <summary>
    /// Editor only: plays the game like a person would, for the presentation videos. A simulated player (DemoDancer)
    /// dances where you'd stand; a pointer laser presses the menu buttons (so their motion and sounds show); the shot
    /// list visits every level, freestyle, free dance, Follow me, the Reachy moods, pause, the summary and the places.
    /// A presentation camera cuts between angles; first-person shots look through the player's eyes. The editor
    /// script (PresentationCapture) records each clip with the game's audio and saves screenshots.
    /// </summary>
    public class PresentationRun : MonoBehaviour
    {
        public static Action<string> StartClip;
        public static Action StopClip;
        public static string OutDir;
        public static bool Running;
        public static string Only;   // optional: just one shot (by its file name start), for tests

        MenuFlow mf;
        PerformanceDirector d;
        Transform room;
        Camera spec;
        LineRenderer laser;
        Transform cursor;
        DemoDancer dd;
        int shotNo;
        readonly BindingFlags bf = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;

        public static void Go()
        {
            if (Running) return;
            var go = new GameObject("Presentation Run");
            DontDestroyOnLoad(go);
            go.AddComponent<PresentationRun>();
        }

        // ---------- helpers ----------

        IEnumerator Wait(float s) { float t0 = Time.unscaledTime; while (Time.unscaledTime - t0 < s) yield return null; }

        object Call(string method, params object[] args)
        {
            var m = typeof(MenuFlow).GetMethod(method, bf);
            return m.Invoke(mf, args);
        }

        void SetField(string f, object v) => typeof(MenuFlow).GetField(f, bf).SetValue(mf, v);

        void Find()
        {
            mf = FindFirstObjectByType<MenuFlow>();
            d = FindFirstObjectByType<PerformanceDirector>();
            var place = FindFirstObjectByType<PlaceRig>();
            room = place != null ? place.transform : null;
            if (dd == null || DemoDancer.Active == null) dd = DemoDancer.Begin(d);
        }

        Vector3 R(Vector3 local) => room != null ? room.TransformPoint(local) : local;

        /// <summary>Presentation camera at a room position, looking at a room point.</summary>
        void SpecAt(Vector3 pos, Vector3 look, float fov = 58f)
        {
            spec.enabled = true; spec.fieldOfView = fov;
            var p = R(pos); spec.transform.SetPositionAndRotation(p, Quaternion.LookRotation(R(look) - p, Vector3.up));
            dd.visible = true; dd.firstPerson = false;
        }

        /// <summary>Through the player's eyes (the headset view).</summary>
        void FirstPerson() { spec.enabled = false; dd.visible = true; dd.firstPerson = true; }

        /// <summary>Standing in front of the menu, as in the headset.</summary>
        void MenuView()
        {
            var menu = mf.transform.root.GetComponentsInChildren<Canvas>(true).FirstOrDefault(c => c.name == "Menu");
            var target = menu != null ? menu.transform.position : R(new Vector3(0, 1.32f, 1.05f));
            spec.enabled = true; spec.fieldOfView = 52f;
            var p = target - (menu != null ? menu.transform.forward : room.forward) * 0.98f + Vector3.up * 0.08f;
            spec.transform.SetPositionAndRotation(p, Quaternion.LookRotation(target - p, Vector3.up));
            dd.visible = false; dd.firstPerson = false;
        }

        Transform Robot(bool a) => d.robots != null ? (a ? d.robots.reachyA : d.robots.reachyB)?.transform : null;

        Vector3 RoomOf(Transform t) => room.InverseTransformPoint(t.position);

        IEnumerator Clip(string name, Func<IEnumerator> body)
        {
            shotNo++;
            string file = $"{shotNo:00} {name}";
            if (!string.IsNullOrEmpty(Only) && !Only.Split('|').Any(o => file.Contains(o))) yield break;
            Debug.Log("REACHOREO_CLIP " + file);
            StartClip?.Invoke(file);
            yield return Wait(0.3f);
            yield return body();
            StopClip?.Invoke();
            yield return Wait(0.5f);
        }

        void Shot(string name)
        {
            var dir = Path.Combine(OutDir, "Screenshots");
            Directory.CreateDirectory(dir);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"{shotNo:00} {name}.png"));
        }

        // ---------- the pointer (a laser from the player's right hand, like a Touch controller) ----------

        Button FindButton(string label)
        {
            var canvases = FindObjectsByType<Canvas>(FindObjectsSortMode.None);
            foreach (var c in canvases)
                foreach (var b in c.GetComponentsInChildren<Button>(false))
                {
                    var t = b.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
                    if (t != null && t.text.StartsWith(label)) return b;
                }
            return null;
        }

        IEnumerator Point(Button b, bool click = true, float hover = 0.7f)
        {
            if (b == null) yield break;
            var es = EventSystem.current;
            var data = new PointerEventData(es);
            var rt = (RectTransform)b.transform;
            Vector3 end = rt.TransformPoint(rt.rect.center);
            Vector3 start = spec.transform.TransformPoint(new Vector3(0.22f, -0.32f, 0.25f));
            // Sweep the laser from where it was to the button.
            Vector3 from = laser.enabled ? laser.GetPosition(1) : end + Vector3.down * 0.2f;
            laser.enabled = true; cursor.gameObject.SetActive(true);
            for (float t = 0; t < 0.35f; t += Time.unscaledDeltaTime)
            {
                var p = Vector3.Lerp(from, end, UiAnim.OutCubic(t / 0.35f));
                laser.SetPosition(0, start); laser.SetPosition(1, p); cursor.position = p - rt.forward * 0.004f; cursor.rotation = rt.rotation;
                yield return null;
            }
            laser.SetPosition(1, end); cursor.position = end - rt.forward * 0.004f;
            ExecuteEvents.Execute(b.gameObject, data, ExecuteEvents.pointerEnterHandler);
            yield return Wait(hover);
            if (click)
            {
                ExecuteEvents.Execute(b.gameObject, data, ExecuteEvents.pointerDownHandler);
                cursor.localScale = Vector3.one * 0.7f;
                yield return Wait(0.1f);
                ExecuteEvents.Execute(b.gameObject, data, ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(b.gameObject, data, ExecuteEvents.pointerClickHandler);
                cursor.localScale = Vector3.one;
            }
            ExecuteEvents.Execute(b.gameObject, data, ExecuteEvents.pointerExitHandler);
            yield return Wait(0.25f);
        }

        IEnumerator PointAt(string label, bool click = true, float hover = 0.7f) { yield return Point(FindButton(label), click, hover); }

        void LaserOff() { laser.enabled = false; cursor.gameObject.SetActive(false); }

        // ---------- the shots ----------

        IEnumerator Start()
        {
            Running = true;
            yield return Wait(2f);
            Find();
            var camGo = new GameObject("Presentation Camera"); DontDestroyOnLoad(camGo);
            spec = camGo.AddComponent<Camera>(); spec.depth = 50; spec.nearClipPlane = 0.03f;
            var lgo = new GameObject("Pointer laser"); DontDestroyOnLoad(lgo);
            laser = lgo.AddComponent<LineRenderer>(); laser.positionCount = 2; laser.startWidth = 0.006f; laser.endWidth = 0.003f;
            laser.material = new Material(Shader.Find("Sprites/Default")); laser.startColor = new Color(1f, 1f, 1f, 0.9f); laser.endColor = new Color(0.98f, 0.79f, 0.2f, 0.9f);
            var cur = GameObject.CreatePrimitive(PrimitiveType.Sphere); Destroy(cur.GetComponent<Collider>()); DontDestroyOnLoad(cur);
            cur.transform.localScale = Vector3.one * 0.016f; cursor = cur.transform; cursor.parent = null;
            cur.GetComponent<Renderer>().material = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.98f, 0.79f, 0.2f) };
            LaserOff();

            yield return Clip("Main menu, modes and settings", MenuTour);
            yield return Clip("Choosing a song by genre, favorites", SongTour);
            foreach (var id in new[] { "notanico-merengue", "lagoa-samba", "la-vida-es-un-carnaval-salsa", "vicious-hip-hop",
                                       "disco-con-tutti", "zazie-swing", "will-power-electronic-ballet", "blondie-one-way-or-another-mixamo" })
            {
                var song = DanceLibrary.All.FirstOrDefault(x => x.id == id);
                if (song == null) continue;
                yield return Clip("Level - " + song.title + " (dance with the coach)", () => Level(song));
            }
            yield return Clip("Freestyle with Reachy - Encendido", Freestyle);
            yield return Clip("Free dance", FreeDance);
            yield return Clip("Follow me - the Reachys copy the player", FollowMe);
            yield return Clip("Reachy moods and sounds", Moods);
            yield return Clip("Pause, volume and 3-2-1 resume", PauseResume);
            yield return Clip("Results summary", Summary);
            yield return Clip("Places at Stanford", PlacesTour);

            LaserOff();
            Destroy(spec.gameObject); Destroy(laser.gameObject); Destroy(cursor.gameObject);
            DemoDancer.End();
            Running = false;
            Debug.Log("REACHOREO_PRESENTATION_DONE");
            Destroy(gameObject);
        }

        IEnumerator ToMain()
        {
            d.ToMenu();
            Call("Home");
            yield return Wait(1.0f);
        }

        IEnumerator MenuTour()
        {
            yield return ToMain();
            MenuView();
            yield return Wait(2.2f);
            Shot("Main menu");
            yield return PointAt("Dance with the coach", false, 0.9f);
            yield return PointAt("Freestyle with Reachy");
            yield return Wait(1.6f);
            Shot("Freestyle modes");
            yield return PointAt("Choose a song", false, 0.6f);
            yield return PointAt("Free dance", false, 0.6f);
            yield return PointAt("Follow me", false, 0.6f);
            yield return PointAt("Back");
            yield return Wait(1.0f);
            yield return PointAt("Settings");
            yield return Wait(1.6f);
            Shot("Settings");
            yield return PointAt("Places", false, 0.6f);
            yield return PointAt("Reachy moods", false, 0.6f);
            yield return PointAt("Back");
            yield return Wait(1.0f);
            yield return PointAt("How to play");
            yield return Wait(2.0f);
            Shot("How to play");
            yield return PointAt("Back");
            yield return Wait(0.8f);
            LaserOff();
        }

        IEnumerator SongTour()
        {
            yield return ToMain();
            MenuView();
            yield return Wait(0.8f);
            yield return PointAt("Dance with the coach");
            yield return Wait(1.4f);
            Shot("Song selection");
            foreach (var g in new[] { "Latin", "Electronic", "Hip-hop", "Swing & jazz" }) { yield return PointAt(g, true, 0.4f); yield return Wait(0.9f); }
            Shot("Latin songs");
            yield return PointAt("All songs", true, 0.4f);
            yield return Wait(0.8f);
            // Hearts: find the heart buttons on the visible cards (buttons with an empty label inside a song card).
            var hearts = FindObjectsByType<HeartIcon>(FindObjectsSortMode.None).Select(h => h.GetComponentInParent<Button>()).Where(b => b != null && b.transform.parent != null && b.transform.parent.name == "Art").Take(2).ToList();
            foreach (var h in hearts) { yield return Point(h, true, 0.4f); yield return Wait(0.5f); }
            yield return PointAt("Favorites", true, 0.4f);
            yield return Wait(1.2f);
            Shot("Favorites");
            yield return PointAt("All songs", true, 0.4f);
            yield return Wait(0.6f);
            yield return PointAt("Next", true, 0.4f);
            yield return Wait(1.2f);
            yield return PointAt("Previous", true, 0.4f);
            yield return Wait(0.8f);
            var carnaval = DanceLibrary.All.FirstOrDefault(x => x.id == "la-vida-es-un-carnaval-salsa");
            if (carnaval != null) { GameSession.Song = carnaval; d.Preview(carnaval); Call("Refresh"); }
            yield return Wait(2.5f);
            Shot("Song details");
            yield return PointAt("Dance with the coach", false, 1.0f);
            LaserOff();
            // Un-favorite what we hearted, so the player's favorites stay as they were.
            foreach (var x in DanceLibrary.All) GameSession.SetFavorite(x, false);
        }

        IEnumerator Level(DanceInfo song)
        {
            yield return ToMain();
            GameSession.Song = song;
            GameSession.Section = Mathf.Min(2, song.sections.Count - 1);
            Call("StartPerformance");
            var a = Robot(true); var b = Robot(false);
            Vector3 coach = room.InverseTransformPoint(FindFirstObjectByType<PlaceRig>().coach.position);
            // Wide, from behind the player: the coach, both Reachys, the ratings.
            SpecAt(new Vector3(1.25f, 1.75f, -1.55f), new Vector3(0f, 1.15f, coach.z * 0.6f), 60f);
            yield return Wait(11f);
            Shot(song.title + " - wide");
            yield return Wait(5f);
            // Through the player's eyes.
            FirstPerson();
            yield return Wait(6f);
            Shot(song.title + " - first person");
            yield return Wait(6f);
            // From the front corner: the player dancing, the Reachys beside.
            SpecAt(new Vector3(-2.3f, 1.6f, coach.z * 0.45f), new Vector3(0.15f, 1.0f, coach.z * 0.45f), 56f);
            yield return Wait(7f);
            Shot(song.title + " - player and Reachys");
            yield return Wait(7f);
        }

        IEnumerator Freestyle()
        {
            yield return ToMain();
            var song = DanceLibrary.All.FirstOrDefault(x => x.id == "encendido") ?? DanceLibrary.All[0];
            GameSession.Song = song; SetField("playMode", "freestyle");
            Call("StartFromSong", true);
            SpecAt(new Vector3(-1.2f, 1.7f, -1.5f), new Vector3(0f, 1.15f, 1.1f), 60f);
            yield return Wait(14f);
            Shot("Freestyle - wide");
            FirstPerson();
            yield return Wait(8f);
            SpecAt(new Vector3(1.5f, 1.4f, 2.2f), new Vector3(0f, 1.0f, 0.2f), 58f);
            yield return Wait(10f);
            Shot("Freestyle - player");
        }

        IEnumerator FreeDance()
        {
            yield return ToMain();
            Call("StartFreeDance");
            SpecAt(new Vector3(1.6f, 1.5f, -1.2f), new Vector3(0f, 1.0f, 0.8f), 60f);
            yield return Wait(10f);
            Shot("Free dance");
            SpecAt(new Vector3(0f, 1.3f, 2.6f), new Vector3(0f, 1.0f, 0f), 55f);
            yield return Wait(10f);
        }

        IEnumerator FollowMe()
        {
            yield return ToMain();
            Call("StartFollowMe");
            var a = Robot(true); var b = Robot(false);
            Vector3 mid = a != null && b != null ? (RoomOf(a) + RoomOf(b)) * 0.5f : new Vector3(0, 0.9f, 1f);
            // From where the coach would stand: the player in the middle, a Reachy on each side copying.
            SpecAt(new Vector3(0f, 1.5f, 2.9f), new Vector3(0f, 0.95f, 0.2f), 60f);
            yield return Wait(10f);
            Shot("Follow me - wide");
            // Close on each Reachy from its far side, the player dancing behind it.
            foreach (var rb in new[] { b, a })
            {
                if (rb == null) continue;
                var pr = RoomOf(rb); var away = new Vector3(pr.x, 0f, pr.z).normalized;
                SpecAt(pr + away * 0.75f + new Vector3(0f, 0.32f, 0.35f), pr + Vector3.up * 0.12f, 52f);
                yield return Wait(9f);
                Shot("Follow me - Reachy close " + rb.name);
            }
        }

        IEnumerator Moods()
        {
            yield return ToMain();
            Call("Go", "expressions");
            MenuView();
            yield return Wait(2.5f);
            Shot("Reachy moods screen");
            var player = d.GetComponent<ExpressionPlayer>() ?? FindFirstObjectByType<ExpressionPlayer>();
            var a = Robot(true); var b = Robot(false);
            Vector3 mid = a != null && b != null ? (RoomOf(a) + RoomOf(b)) * 0.5f : new Vector3(0, 0.9f, 1f);
            int k = 0;
            foreach (var mood in new[] { "Happy", "Surprised", "Dance", "Calm", "Sad", "Grumpy" })
            {
                // Close on one Reachy at a time (the framing used for Follow me), the player out of the way.
                var rb = k++ % 2 == 0 ? b : a;
                if (rb != null)
                {
                    var pr = RoomOf(rb); var away = new Vector3(pr.x, 0f, pr.z).normalized;
                    SpecAt(pr + away * 0.75f + new Vector3(0f, 0.32f, 0.35f), pr + Vector3.up * 0.12f, 50f);
                }
                dd.visible = false;
                if (player != null) player.PlayMood(mood, ExpressionPlayer.Target.Both, false, 4.5f);
                yield return Wait(4.6f);
                if (mood == "Happy" || mood == "Dance" || mood == "Surprised") Shot("Reachy " + mood.ToLowerInvariant());
            }
            if (player != null) player.StopAll();
        }

        IEnumerator PauseResume()
        {
            yield return ToMain();
            var song = DanceLibrary.All.FirstOrDefault(x => x.id == "la-vida-es-un-carnaval-salsa") ?? DanceLibrary.All[0];
            GameSession.Song = song; GameSession.Section = Mathf.Min(1, song.sections.Count - 1);
            Call("StartPerformance");
            SpecAt(new Vector3(1.25f, 1.75f, -1.55f), new Vector3(0f, 1.15f, 1.0f), 60f);
            yield return Wait(6f);
            Call("PauseGame");
            MenuView();
            yield return Wait(1.5f);
            Shot("Pause screen");
            yield return PointAt("Resume");
            LaserOff();
            // The 3-2-1 on the panel at your waist, through the player's eyes looking down a little.
            SpecAt(new Vector3(0f, 1.5f, 0.12f), new Vector3(0f, 0.95f, 0.85f), 64f);
            dd.visible = false;
            yield return Wait(1.0f);
            Shot("Resume countdown");
            yield return Wait(3.5f);
            SpecAt(new Vector3(1.25f, 1.75f, -1.55f), new Vector3(0f, 1.15f, 1.0f), 60f);
            yield return Wait(5f);
        }

        IEnumerator Summary()
        {
            yield return ToMain();
            var song = DanceLibrary.All.FirstOrDefault(x => x.id == "vicious-hip-hop") ?? DanceLibrary.All[0];
            GameSession.Song = song; GameSession.Section = Mathf.Min(1, song.sections.Count - 1);
            Call("StartPerformance");
            SpecAt(new Vector3(1.25f, 1.75f, -1.55f), new Vector3(0f, 1.15f, 1.0f), 60f);
            yield return Wait(14f);
            d.Finish();
            MenuView();
            yield return Wait(2.5f);
            Shot("Results summary");
            yield return PointAt("Replay", false, 1.0f);
            yield return PointAt("Choose another song", false, 0.8f);
            yield return PointAt("Main menu", false, 0.8f);
            LaserOff();
            yield return Wait(1f);
        }

        IEnumerator PlacesTour()
        {
            foreach (var p in Places.All.Where(x => x.ready))
            {
                if (Places.Current == null || Places.Current.id != p.id)
                {
                    Places.Travel(p.id, "main");
                    yield return Wait(4f);
                    Find();
                }
                yield return ToMain();
                SpecAt(new Vector3(1.9f, 1.9f, -2.2f), new Vector3(0f, 1.1f, 1.2f), 66f);
                yield return Wait(3f);
                Shot("Place - " + p.name);
                SpecAt(new Vector3(-1.7f, 1.7f, -1.9f), new Vector3(0.2f, 1.1f, 1.4f), 64f);
                yield return Wait(3f);
            }
            if (Places.Current != null && Places.Current.id != "studio") { Places.Travel("studio", "main"); yield return Wait(4f); Find(); }
        }
    }
}
#endif
