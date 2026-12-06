using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

public static class WindowsCiBuild
{
    public static void Build() => BuildPlayer(false);

    public static void BuildLocalPortable() => BuildPlayer(true);

    private static void BuildPlayer(bool localOnly)
    {
        PlayerSettings.bundleVersion = System.DateTime.UtcNow.ToString("yyyy.MM.dd", System.Globalization.CultureInfo.InvariantCulture);
        string folder = localOnly ? "Build/WindowsLocalPortable" : "Build/Windows";
        Directory.CreateDirectory(folder);
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/_Scenes/Startup.unity", "Assets/_Scenes/ArcEditor.unity" },
            locationPathName = Path.Combine(folder, "AffdataEdit.exe"),
            extraScriptingDefines = localOnly ? new[] { "AFFDATA_LOCAL_ONLY" } : System.Array.Empty<string>(),
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.StrictMode | BuildOptions.CompressWithLz4HC
        });
        if (report.summary.result != BuildResult.Succeeded || report.summary.totalWarnings != 0)
            throw new BuildFailedException($"Windows build: {report.summary.result}, " +
                $"{report.summary.totalErrors} errors, {report.summary.totalWarnings} warnings.");
        File.Copy("Assets/Editor/WindowsTitleBar.ico.bytes",
            Path.Combine(folder, "AffdataEdit_Data", "WindowsTitleBar.ico"), true);
        foreach (string backup in Directory.GetDirectories(folder, "*_BackUpThisFolder_ButDontShipItWithYourGame"))
            Directory.Delete(backup, true);
    }
}
