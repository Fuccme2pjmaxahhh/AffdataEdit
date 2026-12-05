using System;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Arcade.Compose.Feature
{
    internal static class PreviewGraphics
    {
        private const string Key = "PreviewExport.Graphics";
        private const string Pending = "PreviewExport.GraphicsStarting";
        private const string Child = "-ae-preview-graphics";

        internal static int Preference
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(Key), 0, 2);
            set { PlayerPrefs.SetInt(Key, value); PlayerPrefs.Save(); }
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        private static void ApplyAtStartup()
        {
            int wanted = Preference;
            if (wanted == 0) return;
            var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
            var api = wanted == 1 ? GraphicsDeviceType.Direct3D11 : GraphicsDeviceType.Direct3D12;
            bool matches = SystemInfo.graphicsDeviceType == api;
            bool child = args.Contains(Child);
            if (child || PlayerPrefs.HasKey(Pending))
            {
                // A child that could not initialize graphics must not be relaunched on every startup.
                PlayerPrefs.DeleteKey(Pending);
                if (!child || !matches) Preference = 0;
                PlayerPrefs.Save();
                return;
            }
            if (matches || Application.isBatchMode || args.Any(arg =>
                    arg.StartsWith("-force-d3d", StringComparison.OrdinalIgnoreCase)
                    || arg.StartsWith("-force-gl", StringComparison.OrdinalIgnoreCase)
                    || arg.Equals("-force-vulkan", StringComparison.OrdinalIgnoreCase)
                    || arg.Equals("-nographics", StringComparison.OrdinalIgnoreCase))) return;
            try
            {
                // Keep the original raw Windows argument tail (including quoted chart paths).
                string command = Environment.CommandLine.TrimStart();
                int end = command.StartsWith("\"") ? command.IndexOf('"', 1) + 1 : command.IndexOf(' ');
                string tail = end > 0 ? command.Substring(end) : "";
                var start = new ProcessStartInfo {
                    FileName = Process.GetCurrentProcess().MainModule.FileName,
                    Arguments = (wanted == 1 ? "-force-d3d11 " : "-force-d3d12 ") + Child + " " + tail,
                    WorkingDirectory = Environment.CurrentDirectory,
                    UseShellExecute = false
                };
                PlayerPrefs.SetInt(Pending, wanted);
                PlayerPrefs.Save();
                using (Process.Start(start)) { }
                Application.Quit();
            }
            catch (Exception e)
            {
                PlayerPrefs.DeleteKey(Pending);
                Preference = 0;
                UnityEngine.Debug.LogWarning("无法切换图形后端：" + e.Message);
            }
        }
#endif
    }
}

