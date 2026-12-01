using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Reachoreo.EditorTools
{
    /// <summary>
    /// Builds the Quest APK without opening the editor window:
    /// Unity -batchmode -quit -projectPath . -buildTarget Android -executeMethod Reachoreo.EditorTools.CommandLineBuild.Android
    /// </summary>
    static class CommandLineBuild
    {
        public static void Android()
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = "Builds/Reachoreo.apk",
                target = BuildTarget.Android,
                options = BuildOptions.None,
            });
            Debug.Log($"Reachoreo build: {report.summary.result}, {report.summary.totalSize / 1048576} MB, {report.summary.totalErrors} errors");
            if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }
    }
}
