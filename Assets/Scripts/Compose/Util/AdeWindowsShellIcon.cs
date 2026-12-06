using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security;
using System.Text;

namespace Arcade.Compose
{
    // Shared by the Windows player at startup and the local Windows installer.
    public static class AdeWindowsShellIcon
    {
        private const int UpdateItem = 0x2000; // SHCNE_UPDATEITEM
        private const uint UnicodePathFlushNoWait = 0x3005; // SHCNF_PATHW | SHCNF_FLUSHNOWAIT

        [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(int change, uint flags, string path, IntPtr unused);

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            [PreserveSig]
            int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, IntPtr findData, uint flags);
        }

        public static void Refresh(string executable)
        {
            SHChangeNotify(UpdateItem, UnicodePathFlushNoWait, executable, IntPtr.Zero);
            string pins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            try
            {
                if (!Directory.Exists(pins)) return;
                foreach (string shortcut in Directory.GetFiles(pins, "*.lnk"))
                {
                    if (TargetsExecutable(shortcut, executable))
                        SHChangeNotify(UpdateItem, UnicodePathFlushNoWait, shortcut, IntPtr.Zero);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            catch (IOException) { }
        }

        private static bool TargetsExecutable(string shortcut, string executable)
        {
            // Inspect the saved target without resolving links, launching the target or writing the pin.
            object link = null;
            try
            {
                link = new ShellLink();
                ((IPersistFile)link).Load(shortcut, 0);
                var path = new StringBuilder(32768);
                return ((IShellLinkW)link).GetPath(path, path.Capacity, IntPtr.Zero, 0) == 0
                    && string.Equals(path.ToString(), executable, StringComparison.OrdinalIgnoreCase);
            }
            catch (COMException) { return false; }
            finally { if (link != null) Marshal.ReleaseComObject(link); }
        }
    }
}
