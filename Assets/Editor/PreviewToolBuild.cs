using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

internal sealed class PreviewToolBuild : BuildPlayerProcessor, IPostprocessBuildWithReport
{
    private sealed class FileEntry
    {
        public string Source { get; set; }
        public string Path { get; set; }
    }

    private const string Manifest = "Assets/Editor/PreviewTools/bundle.json";
    private static FileEntry[] Files(bool mac)
    {
        var platforms = JsonConvert.DeserializeObject<System.Collections.Generic.Dictionary<string, FileEntry[]>>(File.ReadAllText(Manifest));
        return platforms[mac ? "macos" : "windows"];
    }

    public override int callbackOrder => 0;

    public override void PrepareForBuild(BuildPlayerContext context)
    {
        var target = context.BuildPlayerOptions.target;
        if (target != BuildTarget.StandaloneOSX && target != BuildTarget.StandaloneWindows64) return;
        var tool = Files(target == BuildTarget.StandaloneOSX).Single(f => f.Source.StartsWith("Editor/", StringComparison.Ordinal));
        const string marker = "/StreamingAssets/";
        context.AddAdditionalPathToStreamingAssets("Assets/" + tool.Source,
            tool.Path.Substring(tool.Path.IndexOf(marker, StringComparison.Ordinal) + marker.Length));
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int chmod(string path, uint mode);

    public void OnPostprocessBuild(BuildReport report)
    {
        var target = report.summary.platform;
        if (target != BuildTarget.StandaloneOSX && target != BuildTarget.StandaloneWindows64) return;
        bool mac = target == BuildTarget.StandaloneOSX;
        string player = report.summary.outputPath;
        string data = mac ? player : Path.Combine(Path.GetDirectoryName(player), Path.GetFileNameWithoutExtension(player) + "_Data");
        using var sha = SHA256.Create();
        foreach (var entry in Files(mac))
        {
            string path = Path.Combine(data, entry.Path.Substring(entry.Path.IndexOf('/') + 1));
            if (!File.Exists(path)) throw new BuildFailedException($"Missing preview encoder file: {path}");
            using var source = File.OpenRead("Assets/" + entry.Source);
            using var output = File.OpenRead(path);
            if (!sha.ComputeHash(source).SequenceEqual(sha.ComputeHash(output)))
                throw new BuildFailedException($"Preview encoder file differs from {entry.Source}: {path}");
            if (mac && Path.DirectorySeparatorChar != '\\' && chmod(path, 0x1ed) != 0)
                throw new BuildFailedException($"Could not chmod 0755: {path} (errno {Marshal.GetLastWin32Error()})");
        }
    }
}
