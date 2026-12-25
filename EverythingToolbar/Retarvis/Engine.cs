using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace EverythingToolbar.Retarvis
{
    /// <summary>Everything finds the files. It has to be running for this user, not only its Windows service.</summary>
    public static class Engine
    {
        /// <summary>Starts it in the background when it is installed and not running.</summary>
        public static void EnsureRunning()
        {
            try
            {
                if (IsRunning() || Find() is not { } exe)
                    return;
                Process.Start(new ProcessStartInfo(exe, "-startup") { UseShellExecute = true })?.Dispose();
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
            {
                // The window says so when there are no files to search.
            }
        }

        public static bool IsRunning()
        {
            using var me = Process.GetCurrentProcess();
            var all = Process.GetProcesses().Where(p => p.ProcessName is "Everything" or "Everything64").ToList();
            var here = all.Any(p => p.SessionId == me.SessionId); // its service is in session 0
            all.ForEach(p => p.Dispose());
            return here;
        }

        public static string? Find() =>
            new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine }
                .Select(Installed)
                .Append(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\Everything")
                .Where(dir => !string.IsNullOrEmpty(dir))
                .SelectMany(dir => new[] { Path.Combine(dir!, "Everything.exe"), Path.Combine(dir!, "Everything64.exe") })
                .FirstOrDefault(File.Exists);

        private static string? Installed(RegistryHive hive)
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(@"SOFTWARE\voidtools\Everything");
            return key?.GetValue("InstallLocation") as string;
        }
    }
}
