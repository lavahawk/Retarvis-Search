using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace EverythingToolbar.Retarvis
{
    public sealed record AppEntry(string Name, string Path, string Right = "");

    /// <summary>Installed apps (Start menu and Store, from the shell's own list) and Windows settings pages.</summary>
    public static class AppCatalog
    {
        public const string AppPrefix = @"shell:AppsFolder\";

        private static AppEntry[] _apps = [];
        private static DateTime _read = DateTime.MinValue;
        private static int _reading;
        private static Dictionary<string, int>? _uses;
        private static readonly object UsesLock = new();

        private static string UsesFile => Path.Combine(ConfigPaths.GetConfigDirectory(), "app-uses.json");

        /// <summary>Reads the list again when it's old. Returns at once.</summary>
        public static void Refresh()
        {
            if (DateTime.UtcNow - _read < TimeSpan.FromMinutes(10) || Interlocked.Exchange(ref _reading, 1) == 1)
                return;

            var thread = new Thread(Read) { IsBackground = true, Name = "App list" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        private static void Read()
        {
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type == null)
                    return;
                dynamic shell = Activator.CreateInstance(type)!;
                var found = new List<AppEntry>();
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
                {
                    string name = item.Name;
                    string id = item.Path;
                    if (!IsClutter(name, id))
                        found.Add(new AppEntry(name, AppPrefix + id));
                }

                _apps = found.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToArray();
                _read = DateTime.UtcNow;
            }
            catch (Exception e)
            {
                ToolbarLogger.GetLogger("AppCatalog").Error(e, "Could not list apps.");
            }
            finally
            {
                Interlocked.Exchange(ref _reading, 0);
            }
        }

        private static bool IsClutter(string name, string id)
        {
            if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return true;
            string[] ends = [".txt", ".html", ".htm", ".chm", ".pdf", ".url", ".rtf"];
            if (ends.Any(x => id.EndsWith(x, StringComparison.OrdinalIgnoreCase)))
                return true;
            return name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("readme", StringComparison.OrdinalIgnoreCase);
        }

        public static List<AppEntry> Apps(string text, int limit) => Find(_apps, text, limit);

        public static List<AppEntry> Settings(string text, int limit) => Find(Pages, text, limit);

        /// <summary>The apps opened most from here, for before anything is typed.</summary>
        public static List<AppEntry> Usual(int limit) =>
            _apps.Where(a => Uses(a.Path) > 0).OrderByDescending(a => Uses(a.Path)).Take(limit).ToList();

        private static List<AppEntry> Find(AppEntry[] from, string text, int limit) =>
            from.Select(a => (App: a, Score: Score(a.Name, text)))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score + Math.Min(Uses(x.App.Path), 20))
                .ThenBy(x => x.App.Name.Length)
                .Take(limit)
                .Select(x => x.App)
                .ToList();

        /// <summary>0 for no match; whole name, then its start, then a word's start, initials, and inside.</summary>
        public static int Score(string name, string text)
        {
            text = text.Trim();
            if (text.Length == 0)
                return 0;
            if (name.Equals(text, StringComparison.OrdinalIgnoreCase))
                return 100;
            if (name.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                return 80;

            var words = name.Split([' ', '-', '_', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
            var wanted = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (wanted.All(w => words.Any(n => n.StartsWith(w, StringComparison.OrdinalIgnoreCase))))
                return 60;
            if (text.Length > 1 && string.Concat(words.Select(w => w[0])).StartsWith(text, StringComparison.OrdinalIgnoreCase))
                return 45;
            return text.Length > 2 && name.Contains(text, StringComparison.OrdinalIgnoreCase) ? 20 : 0;
        }

        public static void Used(string path)
        {
            lock (UsesLock)
            {
                Uses(path);
                _uses![path] = _uses.GetValueOrDefault(path) + 1;
                try
                {
                    Directory.CreateDirectory(ConfigPaths.GetConfigDirectory());
                    File.WriteAllText(UsesFile, JsonSerializer.Serialize(_uses));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    ToolbarLogger.GetLogger("AppCatalog").Warn(e, "Could not save app uses.");
                }
            }
        }

        private static int Uses(string path)
        {
            lock (UsesLock)
            {
                if (_uses == null)
                {
                    try
                    {
                        _uses = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(UsesFile));
                    }
                    catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
                    {
                        // Nothing saved yet, or unreadable: start counting again.
                    }

                    _uses ??= new Dictionary<string, int>();
                }

                return _uses.GetValueOrDefault(path);
            }
        }

        private static readonly AppEntry[] Pages = new[]
        {
            ("Display", "display"),
            ("Night light", "nightlight"),
            ("Sound", "sound"),
            ("Notifications", "notifications"),
            ("Focus assist", "quiethours"),
            ("Power & sleep", "powersleep"),
            ("Battery saver", "batterysaver"),
            ("Storage", "storagesense"),
            ("Multitasking", "multitasking"),
            ("Remote Desktop", "remotedesktop"),
            ("Clipboard", "clipboard"),
            ("About this PC", "about"),
            ("Bluetooth & devices", "bluetooth"),
            ("Printers & scanners", "printers"),
            ("Mouse", "mousetouchpad"),
            ("Touchpad", "devices-touchpad"),
            ("Typing", "typing"),
            ("Autoplay", "autoplay"),
            ("USB", "usb"),
            ("Network status", "network-status"),
            ("Wi-Fi", "network-wifi"),
            ("Ethernet", "network-ethernet"),
            ("VPN", "network-vpn"),
            ("Airplane mode", "network-airplanemode"),
            ("Mobile hotspot", "network-mobilehotspot"),
            ("Proxy", "network-proxy"),
            ("Wallpaper", "personalization-background"),
            ("Colors and dark mode", "colors"),
            ("Lock screen", "lockscreen"),
            ("Themes", "themes"),
            ("Fonts", "fonts"),
            ("Start menu", "personalization-start"),
            ("Taskbar", "taskbar"),
            ("Apps & features (uninstall)", "appsfeatures"),
            ("Default apps", "defaultapps"),
            ("Startup apps", "startupapps"),
            ("Optional features", "optionalfeatures"),
            ("Your account", "yourinfo"),
            ("Sign-in options", "signinoptions"),
            ("Date & time", "dateandtime"),
            ("Region", "regionformatting"),
            ("Language", "regionlanguage"),
            ("Game Mode", "gaming-gamemode"),
            ("Magnifier", "easeofaccess-magnifier"),
            ("Microphone privacy", "privacy-microphone"),
            ("Camera privacy", "privacy-webcam"),
            ("Location privacy", "privacy-location"),
            ("Windows Update", "windowsupdate"),
            ("Windows Security", "windowsdefender"),
            ("Backup", "backup"),
            ("Troubleshoot", "troubleshoot"),
            ("Recovery", "recovery"),
            ("Activation", "activation"),
        }
            .Select(p => new AppEntry(p.Item1, "ms-settings:" + p.Item2, "Windows settings"))
            .ToArray();
    }
}
