using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Reachoreo
{
    /// <summary>
    /// Sends the Reachys' moves to the real Reachy Minis, 30 times a second, through each robot's daemon
    /// (reachy-mini-daemon, WebSocket /api/move/ws/set_target: head pose in the robot's base frame in metres and
    /// radians, two antennas [right, left], body yaw). The same message the HRI-EU reachy-vr-quest teleop sends.
    ///
    /// Your Reachys are the USB "Lite" version, so their daemons run on the Mac (ports 8000 and 8001). With the
    /// headset plugged into the Mac, `adb reverse` makes the headset's localhost reach them (Tools/reachy_link.sh).
    /// Over Wi-Fi, put the Mac's address in persistentDataPath/reachy_link.json: {"hostA":"10.0.0.5","hostB":"10.0.0.5"}.
    ///
    /// Safety: every value is clamped to the robot's limits and speed-limited, and nothing is sent unless you
    /// turn "Real robots" on.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    public class ReachyLink : MonoBehaviour
    {
        [Serializable]
        public class Robot
        {
            public string name = "Reachy A";
            public string host = "127.0.0.1";   // with adb reverse, the headset reaches the Mac through the USB cable
            public int port = 8000;
            [Tooltip("Send moves this much early (s): the robot's motor delay (reachy-dance show.yaml latency_s).")]
            public float latency = 0.16f;
            [NonSerialized] public ReachyRig rig;
            [NonSerialized] public ClientWebSocket ws;
            [NonSerialized] public volatile string status = "off";
            [NonSerialized] public volatile bool connected, connecting;
            [NonSerialized] public SdkCommand sent; [NonSerialized] public bool haveSent;
            [NonSerialized] public readonly ConcurrentQueue<string> outbox = new ConcurrentQueue<string>();
            [NonSerialized] public float retryAt;
            [NonSerialized] public volatile bool warned;
            [NonSerialized] public float holdUntil;      // an expression is playing: don't stream poses until then
            [NonSerialized] public bool expressionPlaying;
            [NonSerialized] public string moveUuid;      // the daemon's id for the expression playing, to stop it
            [NonSerialized] public int expressionSerial;
            public string ApiBase => $"http://{host}:{port}/api";
            [NonSerialized] public string health = "";   // the robot software's own state, in plain words
            [NonSerialized] public bool motorsOk, simulated, noPower, reachable;
            [NonSerialized] public float nextAutoRestart;
            [NonSerialized] public float nextHealth;
        }

        public Robot a = new Robot { name = "Reachy A", port = 8000, latency = 0.16f };
        public Robot b = new Robot { name = "Reachy B", port = 8001, latency = 0.22f };
        public float sendRate = 30f;

        /// <summary>Optional: gives the pose to send for a robot (0 = A, 1 = B) and how early to send it.
        /// Set by the dance director while a dance plays; otherwise the virtual Reachy's current pose is sent.</summary>
        public Func<int, float, SdkCommand?> poseSource;

        public static bool Enabled { get => GameSession.RealRobots; set { GameSession.RealRobots = value; GameSession.Save(); } }
        public Robot[] Robots => new[] { a, b };

        float timer;
        CancellationTokenSource cts;

        [Serializable] class HostFile { public string hostA, hostB; public int portA, portB; }

        void Awake()
        {
            var place = GetComponentInParent<PlaceRig>();
            if (place != null)
            {
                a.rig = place.reachyA != null ? place.reachyA.GetComponentInChildren<ReachyRig>(true) : null;
                b.rig = place.reachyB != null ? place.reachyB.GetComponentInChildren<ReachyRig>(true) : null;
            }
            try
            {
                var f = Path.Combine(Application.persistentDataPath, "reachy_link.json");
                if (File.Exists(f))
                {
                    var h = JsonUtility.FromJson<HostFile>(File.ReadAllText(f));
                    if (!string.IsNullOrEmpty(h.hostA)) a.host = h.hostA;
                    if (!string.IsNullOrEmpty(h.hostB)) b.host = h.hostB;
                    if (h.portA > 0) a.port = h.portA;
                    if (h.portB > 0) b.port = h.portB;
                }
            }
            catch (Exception e) { Debug.LogWarning("Reachoreo: reachy_link.json: " + e.Message); }
            cts = new CancellationTokenSource();
        }

        void OnDestroy() { cts?.Cancel(); foreach (var r in Robots) Close(r); }
        void OnApplicationPause(bool paused) { if (paused) foreach (var r in Robots) Close(r); }

        void LateUpdate()
        {
            // The robots' health is checked even with "Send moves" off, so Settings and the main menu can show it.
            foreach (var r in Robots)
                if (Time.unscaledTime >= r.nextHealth) { r.nextHealth = Time.unscaledTime + 3f; StartCoroutine(Health(r)); }
            if (!Enabled)
            {
                foreach (var r in Robots) if (r.ws != null) { Close(r); r.status = "off"; }
                return;
            }
            foreach (var r in Robots)
            {
                if (!r.connected && !r.connecting && Time.unscaledTime >= r.retryAt && r.rig != null && r.rig.isActiveAndEnabled) Connect(r);
            }

            timer += Time.unscaledDeltaTime;
            if (timer < 1f / sendRate) return;
            float dt = timer; timer = 0f;
            for (int i = 0; i < 2; i++)
            {
                var r = i == 0 ? a : b;
                if (!r.connected || r.rig == null || !r.rig.isActiveAndEnabled) continue;
                // Let the expression play. Recorded moves end near the neutral pose, so the speed limit ramps
                // from neutral back to you afterwards instead of jumping.
                if (r.expressionPlaying || Time.unscaledTime < r.holdUntil) { r.sent = default; r.haveSent = true; continue; }
                var want = (poseSource != null ? poseSource(i, r.latency) : null) ?? r.rig.LastCommand;
                var c = Limit(want, r.haveSent ? r.sent : want, dt);
                r.sent = c; r.haveSent = true;
                if (r.outbox.Count < 3) r.outbox.Enqueue(Json(c));
            }
        }

        // ---------- Wake up, sleep, restart (the daemon's own REST API) ----------

        /// <summary>The robot stands up, looks around and is ready (the daemon's wake-up move).</summary>
        public void Wake(Robot r) { r.holdUntil = Time.unscaledTime + 3.5f; StartCoroutine(Post(r, "/move/play/wake_up", "", "wake up", null)); }

        /// <summary>The robot lowers its head and rests (the daemon's sleep move).</summary>
        public void Sleep(Robot r) { r.holdUntil = Time.unscaledTime + 3.5f; StartCoroutine(Post(r, "/move/play/goto_sleep", "", "go to sleep", null)); }

        /// <summary>Restart the robot's software: it looks for its motors again (after a power cut) and wakes up.</summary>
        public void Restart(Robot r)
        {
            r.health = "restarting...";
            r.holdUntil = Time.unscaledTime + 8f;
            StartCoroutine(Post(r, "/daemon/restart", "", "restart", (ok, _) => { if (!ok) StartCoroutine(Post(r, "/daemon/start?wake_up=true", "", "start", null)); r.nextHealth = Time.unscaledTime + 4f; }));
        }

        [Serializable] class DaemonStatus { public string state, error; public bool simulation_enabled, mockup_sim_enabled; }

        [Tooltip("When a real robot's motors lose power, restart its software every this many seconds, so it wakes up by itself once the power is back.")]
        public float autoRestartEvery = 20f;

        /// <summary>A real Reachy (not a simulator) with a problem the player should see on the main menu, or null.</summary>
        public string Problem()
        {
            if (!Enabled) return null;
            foreach (var r in Robots)
                if (r.reachable && !r.simulated && !r.motorsOk) return $"{r.name}: {r.health}";
            return null;
        }

        /// <summary>Every few seconds: is the robot's software running, and does it reach its motors?</summary>
        System.Collections.IEnumerator Health(Robot r)
        {
            using (var req = UnityWebRequest.Get(r.ApiBase + "/daemon/status"))
            {
                req.timeout = 2;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { r.health = "its software isn't running on the Mac (run Start Reachoreo on the Mac)"; r.motorsOk = false; r.reachable = false; yield break; }
                var st = JsonUtility.FromJson<DaemonStatus>(req.downloadHandler.text);
                string err = st != null ? st.error ?? "" : "";
                r.reachable = true;
                r.simulated = st != null && (st.simulation_enabled || st.mockup_sim_enabled);
                r.motorsOk = st != null && st.state == "running";
                r.noPower = !r.motorsOk && (err.Contains("motor", StringComparison.OrdinalIgnoreCase) || err.Contains("power", StringComparison.OrdinalIgnoreCase));
                r.health = r.simulated ? (r.motorsOk ? "a simulated robot on the Mac (not a real Reachy)" : "the simulator isn't running")
                         : r.motorsOk ? "awake and ready"
                         : r.noPower ? "its motors have no power: check its power adapter (it restarts by itself when the power is back)"
                         : st != null && st.state == "stopped" ? "asleep (software stopped): press Restart"
                         : st != null ? $"{st.state}{(string.IsNullOrEmpty(err) ? "" : ": " + err)}" : "unknown";
                // Power cut: keep restarting its software (it looks for its motors again), so it wakes up by itself
                // once the adapter is back on.
                if (Enabled && r.noPower && !r.simulated && autoRestartEvery > 0f && Time.unscaledTime >= r.nextAutoRestart)
                {
                    r.nextAutoRestart = Time.unscaledTime + autoRestartEvery;
                    Debug.Log($"Reachoreo: {r.name} has no motor power, restarting its software to look for them again");
                    Restart(r);
                }
            }
        }

        // ---------- Sounds and expressions (reachy-mini-daemon REST API, as reachy-vr-quest) ----------

        /// <summary>Play one of the robot's built-in sounds (wake_up.wav, go_sleep.wav, impatient1.wav, confused1.wav,
        /// count.wav, dance1.wav) on its speaker. Needs the daemon started with media (Tools/reachy_link.sh does).</summary>
        public void PlaySound(Robot r, string file) =>
            StartCoroutine(Post(r, "/media/play_sound", "{\"file\":\"" + file + "\"}", "sound " + file, null));

        /// <summary>Play a recorded expression from Pollen's emotions library (Apache-2.0, with its own sound).
        /// Follow me pauses for that robot until the move ends, then picks up again smoothly.</summary>
        public void PlayExpression(Robot r, string move, string dataset = "pollen-robotics/reachy-mini-emotions-library")
        {
            if (r.expressionPlaying) StopExpression(r);   // a new one replaces the one playing
            r.expressionPlaying = true;
            int serial = ++r.expressionSerial;
            StartCoroutine(Post(r, $"/move/play/recorded-move-dataset/{dataset}/{move}", "", "expression " + move,
                (ok, body) =>
                {
                    if (serial != r.expressionSerial) return;   // replaced meanwhile
                    if (!ok) { r.expressionPlaying = false; return; }
                    var m = JsonUtility.FromJson<MoveId>(body ?? "{}");
                    r.moveUuid = m != null ? m.uuid : null;
                    StartCoroutine(WaitForMoveEnd(r, serial));
                }));
        }

        /// <summary>Stop the expression a real Reachy is playing (Follow me then takes over again).</summary>
        public void StopExpression(Robot r)
        {
            r.expressionSerial++;
            if (!string.IsNullOrEmpty(r.moveUuid)) StartCoroutine(Post(r, "/move/stop", "{\"uuid\":\"" + r.moveUuid + "\"}", "stop expression", null));
            r.moveUuid = null; r.expressionPlaying = false; r.holdUntil = Time.unscaledTime + 0.1f;
        }

        [Serializable] class MoveId { public string uuid; }

        System.Collections.IEnumerator Post(Robot r, string path, string json, string what, Action<bool, string> done)
        {
            using (var req = new UnityWebRequest(r.ApiBase + path, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(string.IsNullOrEmpty(json) ? "{}" : json));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 5;
                yield return req.SendWebRequest();
                bool ok = req.result == UnityWebRequest.Result.Success;
                if (ok) Debug.Log($"Reachoreo: {r.name} {what}");
                else Debug.LogWarning($"Reachoreo: {r.name} {what} failed: {req.responseCode} {req.error} {req.downloadHandler?.text}");
                done?.Invoke(ok, req.downloadHandler?.text);
            }
        }

        System.Collections.IEnumerator WaitForMoveEnd(Robot r, int serial)
        {
            float giveUp = Time.unscaledTime + 25f;   // the longest recording is about 20 s
            yield return new WaitForSecondsRealtime(0.5f);
            while (Time.unscaledTime < giveUp && serial == r.expressionSerial)
            {
                using (var req = UnityWebRequest.Get(r.ApiBase + "/move/running"))
                {
                    req.timeout = 2;
                    yield return req.SendWebRequest();
                    // An empty list means no move is running any more.
                    if (req.result == UnityWebRequest.Result.Success && req.downloadHandler.text.Trim().Replace(" ", "") == "[]") break;
                }
                yield return new WaitForSecondsRealtime(0.3f);
            }
            if (serial != r.expressionSerial) yield break;   // replaced or stopped meanwhile
            r.expressionPlaying = false; r.moveUuid = null;
            r.holdUntil = Time.unscaledTime + 0.1f;
        }

        // ---------- Safety ----------

        static float Toward(float from, float to, float maxStep) => from + Mathf.Clamp(to - from, -maxStep, maxStep);

        /// <summary>Clamp to the robot's limits (as reachy_dance/pose.py) and limit speed, so a jump never reaches the motors.</summary>
        static SdkCommand Limit(SdkCommand w, SdkCommand prev, float dt)
        {
            float degStep = 400f * dt, radStep = 7f * dt, mmStep = 60f * dt;
            w.headRollDeg = Mathf.Clamp(w.headRollDeg, -35f, 35f);
            w.headPitchDeg = Mathf.Clamp(w.headPitchDeg, -35f, 35f);
            w.bodyYawRad = Mathf.Clamp(w.bodyYawRad, -155f * Mathf.Deg2Rad, 155f * Mathf.Deg2Rad);
            float bodyDeg = w.bodyYawRad * Mathf.Rad2Deg;
            w.headYawDeg = Mathf.Clamp(w.headYawDeg, bodyDeg - 60f, bodyDeg + 60f);
            w.headZmm = Mathf.Clamp(w.headZmm, -12f, 12f);
            // Out up to 1.45 rad; back down to the sleep pose (3.05 rad, as reachy_mini's SLEEP_ANTENNAS_JOINT_POSITIONS).
            w.antennaRightRad = Mathf.Clamp(w.antennaRightRad, -3.05f, 1.45f);
            w.antennaLeftRad = Mathf.Clamp(w.antennaLeftRad, -1.45f, 3.05f);
            return new SdkCommand
            {
                headRollDeg = Toward(prev.headRollDeg, w.headRollDeg, degStep),
                headPitchDeg = Toward(prev.headPitchDeg, w.headPitchDeg, degStep),
                headYawDeg = Toward(prev.headYawDeg, w.headYawDeg, degStep),
                headZmm = Toward(prev.headZmm, w.headZmm, mmStep),
                bodyYawRad = Toward(prev.bodyYawRad, w.bodyYawRad, radStep * 0.6f),
                antennaRightRad = Toward(prev.antennaRightRad, w.antennaRightRad, radStep),
                antennaLeftRad = Toward(prev.antennaLeftRad, w.antennaLeftRad, radStep),
            };
        }

        static string F(float x) => x.ToString("0.#####", CultureInfo.InvariantCulture);

        /// <summary>FullBodyTarget: head as XYZRPYPose (metres, radians, R.from_euler("xyz", [roll, pitch, yaw])).</summary>
        static string Json(SdkCommand c) =>
            "{\"target_head_pose\":{\"x\":0,\"y\":0,\"z\":" + F(c.headZmm / 1000f) +
            ",\"roll\":" + F(c.headRollDeg * Mathf.Deg2Rad) + ",\"pitch\":" + F(c.headPitchDeg * Mathf.Deg2Rad) + ",\"yaw\":" + F(c.headYawDeg * Mathf.Deg2Rad) +
            "},\"target_antennas\":[" + F(c.antennaRightRad) + "," + F(c.antennaLeftRad) + "],\"target_body_yaw\":" + F(c.bodyYawRad) + "}";

        // ---------- Connection ----------

        void Connect(Robot r)
        {
            r.connecting = true; r.status = "connecting...";
            var token = cts.Token;
            Task.Run(async () =>
            {
                var ws = new ClientWebSocket();
                try
                {
                    var uri = new Uri($"ws://{r.host}:{r.port}/api/move/ws/set_target");
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        timeout.CancelAfter(3000);
                        await ws.ConnectAsync(uri, timeout.Token);
                    }
                    r.ws = ws; r.connected = true; r.haveSent = false; r.status = $"connected ({r.host}:{r.port})";
                    r.warned = false; Debug.Log($"Reachoreo: {r.name} connected at {r.host}:{r.port}");
                    _ = Task.Run(() => Drain(ws, token));
                    while (!token.IsCancellationRequested && ws.State == WebSocketState.Open)
                    {
                        if (r.outbox.TryDequeue(out var msg))
                            await ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(msg)), WebSocketMessageType.Text, true, token);
                        else await Task.Delay(5, token);
                    }
                    r.status = "disconnected";
                }
                catch (Exception e)
                {
                    r.status = e is OperationCanceledException ? $"not found at {r.host}:{r.port}" : $"not reachable at {r.host}:{r.port}";
                    if (!r.warned) { r.warned = true; Debug.LogWarning($"Reachoreo: {r.name} link failed ({r.host}:{r.port}): {e.GetType().Name}: {e.Message}"); }
                }
                finally
                {
                    r.connected = false; r.connecting = false;
                    if (r.ws == ws) r.ws = null;
                    try { ws.Dispose(); } catch { }
                }
            }, token);
            r.retryAt = Time.unscaledTime + 3f;
        }

        /// <summary>Read and drop the daemon's replies (errors are logged once).</summary>
        static async Task Drain(ClientWebSocket ws, CancellationToken token)
        {
            var buf = new byte[2048]; bool warned = false;
            try
            {
                while (ws.State == WebSocketState.Open && !token.IsCancellationRequested)
                {
                    var res = await ws.ReceiveAsync(new ArraySegment<byte>(buf), token);
                    if (res.MessageType == WebSocketMessageType.Close) break;
                    if (!warned) { warned = true; Debug.LogWarning("Reachoreo: robot replied: " + Encoding.UTF8.GetString(buf, 0, res.Count)); }
                }
            }
            catch { }
        }

        static void Close(Robot r)
        {
            var ws = r.ws; r.ws = null; r.connected = false;
            while (r.outbox.TryDequeue(out _)) { }
            if (ws == null) return;
            try { ws.Abort(); ws.Dispose(); } catch { }
        }
    }
}
