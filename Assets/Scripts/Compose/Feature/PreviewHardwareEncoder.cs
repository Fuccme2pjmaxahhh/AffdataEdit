using System;
using System.IO;
using System.Runtime.InteropServices;
using Unity.Collections;

namespace Arcade.Compose.Feature
{
    internal sealed class PreviewHardwareEncoder : IDisposable
    {
#if UNITY_EDITOR_OSX || (UNITY_STANDALONE_OSX && !UNITY_EDITOR)
        private const string Library = "AffPreviewVideoToolbox";
#else
        private const string Library = "AffPreviewNvenc";
#endif
        private IntPtr handle;

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ae_preview_open_quality([MarshalAs(UnmanagedType.LPUTF8Str)] string path,
            int width, int height, int fps, int backend, int qualityValue, out IntPtr writer);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ae_preview_write(IntPtr writer, ref byte first, int size);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ae_preview_finish(IntPtr writer);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern void ae_preview_close(IntPtr writer);

        private PreviewHardwareEncoder(IntPtr handle) => this.handle = handle;

        internal static PreviewHardwareEncoder TryOpen(int backend, int qualityValue, string path, int width, int height, int fps)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            try
            {
                return ae_preview_open_quality(path, width, height, fps, backend, qualityValue, out var writer) == 0 ? new PreviewHardwareEncoder(writer) : null;
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException || e is BadImageFormatException)
            {
                return null;
            }
#else
            return null;
#endif
        }

        internal static bool CanOpen(int backend, int qualityValue, int width, int height, int fps)
        {
            string path = Path.Combine(Path.GetTempPath(), "affdata-probe-" + Guid.NewGuid().ToString("N") + ".mp4");
            try
            {
                using (var writer = TryOpen(backend, qualityValue, path, width, height, fps))
                {
                    if (writer == null) return false;
                    var sample = new byte[checked(width * height * 3 / 2)];
                    Check(ae_preview_write(writer.handle, ref sample[0], sample.Length));
                    writer.Finish();
                    return true;
                }
            }
            catch (IOException) { return false; }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        internal void Write(NativeArray<byte> data)
        {
            var span = data.AsSpan();
            Check(ae_preview_write(handle, ref MemoryMarshal.GetReference(span), span.Length));
        }

        internal void Finish() => Check(ae_preview_finish(handle));

        private static void Check(int result)
        {
            if (result < 0) throw new IOException($"硬件视频编码失败（{result}）。");
        }

        public void Dispose()
        {
            if (handle == IntPtr.Zero) return;
            ae_preview_close(handle);
            handle = IntPtr.Zero;
        }
    }
}

