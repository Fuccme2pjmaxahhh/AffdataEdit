using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Arcade.Compose.Feature
{
    internal sealed class PreviewEncoder : IDisposable
    {
        private readonly Process process;
        private readonly StringBuilder error = new StringBuilder();
        internal Stream Frames => process.StandardInput.BaseStream;

        internal static string Find()
        {
            bool windows = Path.DirectorySeparatorChar == '\\';
            string name = windows ? "ffmpeg.exe" : "ffmpeg";
            var dirs = new System.Collections.Generic.List<string> {
                Path.Combine(UnityEngine.Application.streamingAssetsPath, "PreviewTools", windows ? "Win64" : "macOS"),
#if UNITY_EDITOR
                Path.Combine(UnityEngine.Application.dataPath, "Editor", "PreviewTools"),
#endif
                UnityEngine.Application.streamingAssetsPath,
                Path.GetDirectoryName(UnityEngine.Application.dataPath)
            };
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
            if (windows)
            {
                dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ffmpeg", "bin"));
            }
            else { dirs.Add("/opt/homebrew/bin"); dirs.Add("/usr/local/bin"); }
            foreach (string directory in dirs)
            {
                if (string.IsNullOrWhiteSpace(directory)) continue;
                string path = Path.Combine(directory.Trim('"'), name);
                if (File.Exists(path)) return path;
            }
            throw new FileNotFoundException("找不到 FFmpeg。请将 ffmpeg 放在 AE 程序旁，或将其 bin 目录加入 PATH。");
        }

        internal static string Quote(string path) => "\"" + path.Replace("\"", "\\\"") + "\"";

        internal PreviewEncoder(string executable, string args, bool pipe)
        {
            process = new Process { StartInfo = new ProcessStartInfo {
                FileName = executable, Arguments = "-hide_banner -loglevel error -nostdin -y " + args,
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = pipe,
                RedirectStandardError = true
            } };
            process.ErrorDataReceived += (_, e) => {
                if (!string.IsNullOrEmpty(e.Data)) lock (error)
                {
                    if (error.Length > 4096) error.Clear();
                    error.AppendLine(e.Data);
                }
            };
            try { process.Start(); process.BeginErrorReadLine(); }
            catch { process.Dispose(); throw; }
        }

        internal const string Software = "-c:v libx264 -preset veryfast -crf 18 -pix_fmt yuv420p";

        internal sealed class Choice
        {
            internal readonly string Name, Arguments;
            // Shared with preview_encoder.c. Zero has no native entry point.
            internal readonly int NativeId;
            internal Choice(string name, string arguments = null, int nativeId = 0)
            {
                Name = name;
                Arguments = arguments;
                NativeId = nativeId;
            }
        }

        internal static readonly Choice Auto = new Choice("自动选择");
        internal static readonly Choice Cpu = new Choice("CPU · x264", Software);
        private static readonly Choice Nvenc = new Choice("NVIDIA NVENC", "-c:v h264_nvenc -preset p4 -rc vbr -cq 18 -b:v 0", 1);
        private static readonly Choice QuickSync = new Choice("Intel Quick Sync", "-c:v h264_qsv -global_quality 18", 2);
        internal static readonly Choice[] Choices = PlatformChoices();

        private static Choice[] PlatformChoices()
        {
            if (Path.DirectorySeparatorChar == '\\')
                return new[] { Auto, Nvenc, QuickSync,
                    new Choice("AMD AMF", "-c:v h264_amf -rc cqp -qp_i 18 -qp_p 20", 3),
                    new Choice("Windows Media Foundation", "-c:v h264_mf -hw_encoding 1 -rate_control quality -quality 90"), Cpu };
            if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.OSX))
                return new[] { Auto, new Choice("Apple VideoToolbox", "-c:v h264_videotoolbox -b:v 16M -allow_sw 0", 4), Cpu };
            return new[] { Auto, Nvenc, QuickSync, Cpu };
        }

        // An explicit vendor gets its native and pipe paths first. Auto tries all native sessions before any pipes.
        internal static System.Collections.Generic.IEnumerable<(Choice Codec, bool Native)> Routes(Choice preferred)
        {
            if (preferred != Auto)
            {
                if (preferred.NativeId != 0) yield return (preferred, true);
                yield return (preferred, false);
                if (preferred == Cpu) yield break;
            }
            foreach (var codec in Choices)
                if (codec != preferred && codec.NativeId != 0) yield return (codec, true);
            foreach (var codec in Choices)
                if (codec != Auto && codec != preferred) yield return (codec, false);
        }

        internal static bool CanEncode(string exe, Choice choice, int width, int height, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                Run(exe, $"-f lavfi -i color=s={width}x{height}:r=60,format=nv12 -frames:v 1 {choice.Arguments} -f null -", token);
                return true;
            }
            catch (IOException) { return false; }
        }

        internal void Abort()
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) when (process.HasExited) { }
        }

        internal void Finish(CancellationToken token)
        {
            if (process.StartInfo.RedirectStandardInput) process.StandardInput.Close();
            while (!process.WaitForExit(100)) token.ThrowIfCancellationRequested();
            process.WaitForExit();
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new IOException("FFmpeg 编码失败。\n" + error);
        }

        internal static void Run(string exe, string args, CancellationToken token)
        {
            using (var command = new PreviewEncoder(exe, args, false)) command.Finish(token);
        }

        internal static void Mux(string exe, string video, PreviewAudioMix mix, string destination, long samples, CancellationToken token)
        {
            string gain = mix.MusicGain.ToString("R", CultureInfo.InvariantCulture);
            if (mix.FadeAt.HasValue)
            {
                string at = (mix.FadeAt.Value / 1000.0).ToString("R", CultureInfo.InvariantCulture);
                gain = $"'{gain}*clip(1-(t-{at})/2,0,1)':eval=frame";
            }
            string filter = $"[1:a:0]aresample=48000,volume={gain},adelay={Math.Max(0, mix.MusicAt)}:all=1[m];" +
                $"[2:a][m]amix=inputs=2:duration=first:normalize=0,atrim=end_sample={Math.Min(samples, mix.SampleLimit)}[audio]";
            string seek = mix.MusicAt < 0 ? " -ss " + (-mix.MusicAt / 1000.0).ToString("R", CultureInfo.InvariantCulture) : "";
            string args = "-i " + Quote(video) + seek + " -i " + Quote(mix.Music)
                + " -f f32le -ar 48000 -ac 2 -i pipe:0 -filter_complex " + Quote(filter)
                + " -map 0:v:0 -map \"[audio]\" -c:v copy -c:a aac -ar 48000 -ac 2 -b:a 192k -movflags +faststart "
                + Quote(destination);
            using (var mux = new PreviewEncoder(exe, args, true))
            using (token.Register(mux.Abort))
            {
                mix.WriteHits(mux.Frames, samples, exe, token);
                mux.Finish(token);
            }
        }

        public void Dispose()
        {
            try { Abort(); process.WaitForExit(); }
            finally { process.Dispose(); }
        }
    }
}
