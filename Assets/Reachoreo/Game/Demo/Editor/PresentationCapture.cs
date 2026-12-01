using System;
using System.IO;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEngine;

namespace Reachoreo.EditorTools
{
    /// <summary>
    /// Reachoreo > Presentation > Capture everything: enters Play mode and runs PresentationRun, recording each clip
    /// (1920x1080, 30 fps, H.264 with the game's own audio) into ~/Downloads/Final Project Robots and Arts Presentation.
    /// Only Unity's Game view is recorded, never the rest of the screen.
    /// </summary>
    [InitializeOnLoad]
    static class PresentationCapture
    {
        static RecorderController rc;
        const string Pending = "Reachoreo.PresentationPending", OnlyKey = "Reachoreo.PresentationOnly";

        public static string OutDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Final Project Robots and Arts Presentation");

        static PresentationCapture()
        {
            PresentationRun.StartClip = StartClip;
            PresentationRun.StopClip = StopClip;
            PresentationRun.OutDir = OutDir;
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Pending, false))
                {
                    SessionState.SetBool(Pending, false);
                    PresentationRun.Only = SessionState.GetString(OnlyKey, "");   // statics are reset entering Play mode
                    PresentationRun.Go();
                }
                if (s == PlayModeStateChange.ExitingPlayMode) StopClip();
            };
        }

        [MenuItem("Reachoreo/Presentation/Capture everything")]
        public static void CaptureAll() { PresentationRun.Only = null; SessionState.SetString(OnlyKey, ""); Begin(); }

        public static void CaptureOne(string only) { PresentationRun.Only = only; SessionState.SetString(OnlyKey, only); Begin(); }

        static void Begin()
        {
            Directory.CreateDirectory(Path.Combine(OutDir, "Videos"));
            Directory.CreateDirectory(Path.Combine(OutDir, "Screenshots"));
            PresentationRun.OutDir = OutDir;
            if (EditorApplication.isPlaying) PresentationRun.Go();
            else { SessionState.SetBool(Pending, true); EditorApplication.isPlaying = true; }
        }

        static void StartClip(string file)
        {
            StopClip();
            var cs = ScriptableObject.CreateInstance<RecorderControllerSettings>();
            var m = ScriptableObject.CreateInstance<MovieRecorderSettings>();
            m.name = file; m.Enabled = true;
            m.EncoderSettings = new CoreEncoderSettings { Codec = CoreEncoderSettings.OutputCodec.MP4, EncodingQuality = CoreEncoderSettings.VideoEncodingQuality.High };
            m.ImageInputSettings = new GameViewInputSettings { OutputWidth = 1920, OutputHeight = 1080 };
            m.CaptureAudio = true;
            m.OutputFile = Path.Combine(OutDir, "Videos", file);
            cs.AddRecorderSettings(m);
            cs.SetRecordModeToManual();
            cs.FrameRate = 30f;
            rc = new RecorderController(cs);
            rc.PrepareRecording();
            rc.StartRecording();
        }

        static void StopClip()
        {
            if (rc != null && rc.IsRecording()) rc.StopRecording();
            rc = null;
        }
    }
}
