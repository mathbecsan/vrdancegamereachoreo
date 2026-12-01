using System.Collections.Generic;
using System.IO;
using System.Linq;
using Reachoreo.Levels;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Reachoreo.EditorTools
{
    /// <summary>
    /// Reachoreo > Test > Project checks: fast checks that need no headset and no Play mode, for after moving files
    /// around or on a fresh checkout. Also runs headless:
    ///   Unity -batchmode -quit -projectPath . -executeMethod Reachoreo.EditorTools.ProjectChecks.RunFromCommandLine -logFile -
    /// Fails (exit code 1) on: a scene or prefab whose script is missing, a build scene that doesn't exist, a companion
    /// robot without its prefab, a built-in dance whose dance.json is missing or unreadable.
    /// Warns (doesn't fail) on what a fresh checkout is expected to lack: song audio and the Mixamo coach clips,
    /// which are kept out of git (see docs/TROUBLESHOOTING.md).
    /// </summary>
    public static class ProjectChecks
    {
        [MenuItem("Reachoreo/Test/Project checks")]
        public static void RunFromMenu()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("Project checks: leave Play mode first."); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;   // it opens each build scene
            var (errors, warnings, report) = Run();
            Debug.Log(report);
            EditorUtility.DisplayDialog("Reachoreo project checks",
                errors == 0 ? $"All checks passed ({warnings} warnings, see the Console)." : $"{errors} problems found, see the Console.", "OK");
        }

        public static void RunFromCommandLine()
        {
            var (errors, _, report) = Run();
            Debug.Log(report);
            EditorApplication.Exit(errors == 0 ? 0 : 1);
        }

        public static (int errors, int warnings, string report) Run()
        {
            var errs = new List<string>();
            var warns = new List<string>();

            // 1. Build scenes exist and every object in them finds its scripts.
            var openScene = EditorSceneManager.GetActiveScene().path;
            foreach (var s in EditorBuildSettings.scenes.Where(s => s.enabled))
            {
                if (!File.Exists(s.path)) { errs.Add($"Build scene missing: {s.path}"); continue; }
                var scene = EditorSceneManager.OpenScene(s.path, OpenSceneMode.Single);
                int missing = 0;
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var t in root.GetComponentsInChildren<Transform>(true))
                        missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (missing > 0) errs.Add($"{s.path}: {missing} missing script(s)");
            }
            if (!string.IsNullOrEmpty(openScene) && File.Exists(openScene)) EditorSceneManager.OpenScene(openScene, OpenSceneMode.Single);

            // 2. Reachoreo's prefabs find their scripts.
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Reachoreo" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null) { errs.Add($"Prefab can't load: {path}"); continue; }
                int missing = go.GetComponentsInChildren<Transform>(true).Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));
                if (missing > 0) errs.Add($"{path}: {missing} missing script(s)");
            }

            // 3. Companion robots (Resources/CompanionRobots.asset).
            var crew = Resources.Load<CompanionCatalog>("CompanionRobots");
            if (crew == null) errs.Add("Resources/CompanionRobots.asset is missing");
            else foreach (var r in crew.robots) if (r.prefab == null) errs.Add($"Companion robot '{r.id}' has no prefab");

            // 4. Built-in dances (StreamingAssets/Dances).
            var dances = Path.Combine(Application.streamingAssetsPath, "Dances");
            var indexPath = Path.Combine(dances, "index.json");
            if (!File.Exists(indexPath)) errs.Add("StreamingAssets/Dances/index.json is missing");
            else
            {
                var ids = JsonUtility.FromJson<DanceIndex>(File.ReadAllText(indexPath)).dances ?? new string[0];
                foreach (var id in ids)
                {
                    var f = Path.Combine(dances, id, "dance.json");
                    if (!File.Exists(f)) { errs.Add($"Dance '{id}': dance.json missing"); continue; }
                    DanceFile d = null;
                    try { d = JsonUtility.FromJson<DanceFile>(File.ReadAllText(f)); } catch (System.Exception e) { errs.Add($"Dance '{id}': {e.Message}"); continue; }
                    if (d == null || d.frames <= 0 || d.counts == null || d.counts.Length < 2) errs.Add($"Dance '{id}': no robot frames or counts");
                    if (d != null && d.HasSong && !File.Exists(Path.Combine(dances, id, d.song.file)))
                        warns.Add($"Dance '{id}': song file '{d.song.file}' isn't here (songs are kept out of git; it plays a click track)");
                }
            }

            // 5. Coach levels (Levels/LevelRegistry.asset): the Mixamo clips are kept out of git.
            var reg = AssetDatabase.LoadAssetAtPath<LevelRegistry>("Assets/Reachoreo/Levels/LevelRegistry.asset");
            if (reg == null) errs.Add("Levels/LevelRegistry.asset is missing");
            else foreach (var e in reg.levels)
            {
                if (e.choreo == null) { errs.Add("A level in LevelRegistry has no choreography"); continue; }
                int clips = e.choreo.segments.Count(s => s.clip != null);
                if (e.choreo.character == null || clips < e.choreo.segments.Count)
                    warns.Add($"Level '{e.choreo.danceId}': {e.choreo.segments.Count - clips}/{e.choreo.segments.Count} coach clips missing" +
                              (e.choreo.character == null ? ", no coach character" : "") + " (Mixamo files are kept out of git; see docs/TROUBLESHOOTING.md)");
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"REACHOREO_CHECKS {(errs.Count == 0 ? "PASSED" : "FAILED")}: {errs.Count} errors, {warns.Count} warnings");
            foreach (var e in errs) sb.AppendLine("  ERROR   " + e);
            foreach (var w in warns) sb.AppendLine("  warning " + w);
            return (errs.Count, warns.Count, sb.ToString());
        }

        [System.Serializable] class DanceIndex { public string[] dances; }
    }
}
