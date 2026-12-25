using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace EverythingToolbar.Retarvis
{
    public sealed record AppEntry(string Name, string Path, string Right = "")
    {
        /// <summary>Other names it goes by, between bars: the folder a game is in, what its shortcut calls it.</summary>
        public string Also { get; init; } = "";

        /// <summary>File whose icon it wears, when its path has none.</summary>
        public string Icon { get; init; } = "";

        /// <summary>Steam's number for it, when it is a Steam game.</summary>
        public string Game { get; init; } = "";

        /// <summary>When it was last played, in Unix seconds.</summary>
        public long Played { get; init; }
    }

    /// <summary>Installed apps and games (the shell's own list, the game launchers' and the desktop's) and Windows settings pages.</summary>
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
                Narrow.ReadDrives();
                var games = Games.Steam();
                games.AddRange(Games.Epic());
                if (_apps.Length == 0)
                    _apps = Merge([], Shortcuts(games), games); // quick to read: there while the shell still counts
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type == null)
                    return;
                dynamic shell = Activator.CreateInstance(type)!;
                var found = new List<AppEntry>();
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
                {
                    string name = item.Name;
                    string id = item.Path;
                    if (!IsClutter(name, id) && !IsNameOf(games, id, name))
                        found.Add(new AppEntry(name, AppPrefix + id));
                }

                var shortcuts = Shortcuts(games);
                _apps = Merge(games, found, shortcuts);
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

        /// <summary>One entry per name; the first list that has it wins.</summary>
        private static AppEntry[] Merge(params IEnumerable<AppEntry>[] lists) =>
            lists.SelectMany(l => l).DistinctBy(a => Letters(a.Name)).ToArray();

        /// <summary>
        /// A shortcut to a game already listed adds only its name: games get renamed, and people search the old one.
        /// </summary>
        private static bool IsNameOf(List<AppEntry> games, string link, string name)
        {
            var at = games.FindIndex(g => g.Path == link);
            if (at < 0)
                return false;
            if (Letters(name) != Letters(games[at].Name))
                games[at] = games[at] with { Also = games[at].Also + "|" + name };
            return true;
        }

        // Many programs and most games put a shortcut on the desktop only, which Windows' app list leaves out.
        private static List<AppEntry> Shortcuts(List<AppEntry> games)
        {
            var found = new List<AppEntry>();
            var how = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true };
            foreach (var desktop in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            {
                var folder = Environment.GetFolderPath(desktop);
                if (!Directory.Exists(folder))
                    continue;
                foreach (var file in Directory.EnumerateFiles(folder, "*.*", how))
                {
                    var type = Path.GetExtension(file).ToLowerInvariant();
                    if (type is not (".lnk" or ".url"))
                        continue;
                    var name = Plain(Path.GetFileNameWithoutExtension(file));
                    if (IsClutter(name, ""))
                        continue;
                    string right = "",
                        icon = "";
                    if (type == ".url" && SteamLink(file) is { } link)
                    {
                        if (IsNameOf(games, link, name))
                            continue;
                        right = "Steam, not installed";
                        icon = Games.IconFile(link[Games.SteamPrefix.Length..]);
                    }

                    found.Add(new AppEntry(name, file, right) { Icon = icon });
                }
            }

            return found.OrderBy(a => a.Right.Length).ToList();
        }

        /// <summary>A shortcut's name without what Windows adds to it.</summary>
        public static string Plain(string name) => Regex.Replace(name, @"(\.exe)?( - (Copy|Shortcut)( \(\d+\))?)+$", "");

        private static string? SteamLink(string file)
        {
            try
            {
                var link = File.ReadLines(file).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase));
                return link != null && link[4..].StartsWith(Games.SteamPrefix) ? link[4..].Trim() : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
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

        public static List<AppEntry> GamesOnly(string text, int limit) =>
            text.Length > 0
                ? Find(_apps.Where(IsGame).ToArray(), text, limit)
                : _apps.Where(IsGame).OrderByDescending(a => a.Played).ThenBy(a => a.Name).Take(limit).ToList();

        public static string? NameOf(string path) => _apps.Concat(Pages).FirstOrDefault(a => a.Path == path)?.Name;

        public static bool IsGame(AppEntry a) => a.Game.Length > 0;

        public static List<AppEntry> Settings(string text, int limit) => Find(Pages, text, limit);

        /// <summary>The apps opened most from here, for before anything is typed.</summary>
        public static List<AppEntry> Usual(int limit) =>
            _apps.Where(a => Uses(a.Path) > 0).OrderByDescending(a => Uses(a.Path)).Take(limit).ToList();

        private static List<AppEntry> Find(AppEntry[] from, string text, int limit)
        {
            var found = Matches(from, text, Rank);
            // Nothing by that name: allow a slip of the finger.
            if (found.Count == 0 && Letters(text) is { Length: >= 5 } typed)
                found = Matches(from, text, (a, _) => IsSlip(Letters(a.Name), typed) ? 10 : 0);
            return found.Take(limit).ToList();
        }

        private static List<AppEntry> Matches(AppEntry[] from, string text, Func<AppEntry, string, double> rank) =>
            from.Select(a => (App: a, Rank: rank(a, text)))
                .Where(x => x.Rank > 0)
                .OrderByDescending(x => x.Rank + Math.Min(Uses(x.App.Path), 20) + Picks.Bonus(text, x.App.Path))
                .ThenBy(x => x.App.Name.Length)
                .Select(x => x.App)
                .ToList();

        /// <summary>The name's score, with what tells likely apps from unlikely ones when names tie.</summary>
        public static double Rank(AppEntry app, string text)
        {
            double score = Score(app.Name, text);
            foreach (var other in app.Also.Split('|', StringSplitOptions.RemoveEmptyEntries))
                score = Math.Max(score, Score(other, text) - 5);
            if (score <= 0)
                return 0;
            if (app.Played > 0) // up to 8 for a game played today, half of it a month later
                score += 8 / (1 + Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - app.Played) / 2_600_000.0);
            if (app.Path.EndsWith(".msc", StringComparison.OrdinalIgnoreCase) || app.Right == "Steam, not installed")
                score -= 9; // Windows' admin tools, and games that would have to be downloaded
            return Math.Max(1, score);
        }

        private static string Letters(string name) =>
            string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();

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

            char[] gaps = [' ', '-', '_', '.', '(', ')', ':', '&', '+', '/', '\u2122', '\u00ae', '\u2014'];
            var words = name.Split(gaps, StringSplitOptions.RemoveEmptyEntries);
            var wanted = text.Split(gaps, StringSplitOptions.RemoveEmptyEntries);
            if (wanted.Length == 0)
                return 0;
            if (Letters(name) == Letters(text)) // counter-strike 2, counterstrike2
                return 95;
            if (wanted.All(w => words.Any(n => n.StartsWith(w, StringComparison.OrdinalIgnoreCase))))
                return words[0].StartsWith(wanted[0], StringComparison.OrdinalIgnoreCase) ? 65 : 60;
            if (Letters(text) is { Length: > 2 } typed && Letters(name).StartsWith(typed))
                return 58;
            if (HasInitials(words, wanted))
                return 45;
            return text.Length > 2 && name.Contains(text, StringComparison.OrdinalIgnoreCase) ? 20 : 0;
        }

        /// <summary>"vsc" for Visual Studio Code; "cs 2" too, the initials first and then words.</summary>
        private static bool HasInitials(string[] words, string[] wanted)
        {
            var first = wanted[0];
            if (first.Length < 2 || !string.Concat(words.Select(w => w[0])).StartsWith(first, StringComparison.OrdinalIgnoreCase))
                return false;
            var rest = words.Skip(first.Length).ToArray();
            return wanted.Skip(1).All(w => rest.Any(n => n.StartsWith(w, StringComparison.OrdinalIgnoreCase)));
        }

        /// <summary>One wrong, missing, extra or swapped letter, two in a long word, as far as was typed.</summary>
        public static bool IsSlip(string name, string typed)
        {
            var allowed = typed.Length >= 9 ? 2 : 1;
            if (name.Length < typed.Length - allowed || name[0] != typed[0])
                return false;
            name = name[..Math.Min(name.Length, typed.Length + allowed)];
            var d = new int[typed.Length + 1, name.Length + 1];
            for (var i = 0; i <= typed.Length; i++)
                d[i, 0] = i;
            for (var j = 0; j <= name.Length; j++)
                d[0, j] = j;
            for (var i = 1; i <= typed.Length; i++)
            for (var j = 1; j <= name.Length; j++)
            {
                var cost = typed[i - 1] == name[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && typed[i - 1] == name[j - 2] && typed[i - 2] == name[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }

            return Enumerable.Range(0, name.Length + 1).Min(j => d[typed.Length, j]) <= allowed; // the rest isn't typed yet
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
