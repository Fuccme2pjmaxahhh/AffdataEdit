using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Arcade.Compose
{
    // Called after local installation and when the updater starts the new player.
    public static class AdeWindowsShellIcon
    {
        private const string CacheKey = @"HKEY_CURRENT_USER\Software\AffdataEdit\ShellIcons";

        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern void SHChangeNotify(int change, uint flags, IntPtr first, IntPtr second);

        public static void Refresh(string executable)
        {
            string fingerprint;
            try
            {
                using (var file = File.OpenRead(executable))
                using (var sha = SHA256.Create())
                    fingerprint = Convert.ToBase64String(sha.ComputeHash(file));
                if (string.Equals(Registry.GetValue(CacheKey, executable, null) as string,
                    fingerprint, StringComparison.Ordinal)) return;

                // A file-change notification alone leaves existing Explorer views and pins cached.
                const int associationsChanged = 0x08000000;
                const uint idListFlushNoWait = 0x3000;
                SHChangeNotify(associationsChanged, idListFlushNoWait, IntPtr.Zero, IntPtr.Zero);
                Registry.SetValue(CacheKey, executable, fingerprint, RegistryValueKind.String);
            }
            // Cache maintenance is optional on restricted installations.
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            catch (IOException) { }
        }
    }
}
