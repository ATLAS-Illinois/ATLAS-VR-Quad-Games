#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>Explicit private Android validation build; does not change shared build settings.</summary>
public static class QuadIntegrationBuild
{
    public static void BuildAndroid()
    {
        string output = Environment.GetEnvironmentVariable("QUAD_VALIDATION_APK");
        if (string.IsNullOrWhiteSpace(output))
            throw new InvalidOperationException("Set QUAD_VALIDATION_APK to a private local APK path before running this check.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Scenes/QuadProjectAlexanderLau.unity" },
            locationPathName = output,
            target = BuildTarget.Android,
            options = BuildOptions.None
        });
        var s = report.summary;
        string directory = Path.Combine(Application.dataPath, "../Diagnostics/2026-12-06-QuadIntegration");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "android-build.txt"),
            $"Result: {s.result}\nErrors: {s.totalErrors}\nWarnings: {s.totalWarnings}\nBytes: {s.totalSize}\nDuration: {s.totalTime}\n" +
            "Scene: Assets/Scenes/QuadProjectAlexanderLau.unity\nDevice validation: not performed\n");
        Debug.Log($"[QuadIntegrationBuild] {s.result}; errors={s.totalErrors}; warnings={s.totalWarnings}");
        EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
    }
}
#endif
