using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace EverythingToolbar.Retarvis
{
    /// <summary>
    /// Installed games. Windows only lists the ones with a Start menu shortcut, so these are read from the
    /// launchers' own records: every library Steam lists, on any drive, the games people added to Steam themselves, and
    /// Epic's manifests.
    /// </summary>
    public static class Games
    {
        public const string SteamPrefix = "steam://rungameid/";
        public const string EpicPrefix = "com.epicgames.launcher://";

        private static string? _steam;

        public static string SteamFolder =>
            _steam ??= (
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string
                ?? ""
            ).Replace('/', '\\');

        public static List<AppEntry> Steam() => Steam(SteamFolder);

        public static List<AppEntry> Steam(string steam)
        {
            var games = new List<AppEntry>();
            if (steam.Length == 0)
                return games;
            var libraries = new List<string> { steam };
            var list = Text(Path.Combine(steam, "steamapps", "libraryfolders.vdf"));
            libraries.AddRange(
                Regex.Matches(list, "\"path\"\\s+\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\"))
            );

            foreach (var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string[] files;
                try
                {
                    files = Directory.GetFiles(Path.Combine(library, "steamapps"), "appmanifest_*.acf");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    continue; // a drive that isn't plugged in
                }

                foreach (var file in files)
                {
                    var manifest = Text(file);
                    string Value(string key) => Regex.Match(manifest, $"\"{key}\"\\s+\"([^\"]*)\"").Groups[1].Value;
                    string id = Value("appid"),
                        name = Value("name");
                    // 4 = installed, whatever else is going on (an update waiting is 6)
                    if (name.Length == 0 || !int.TryParse(Value("StateFlags"), out var state) || (state & 4) == 0)
                        continue;
                    if (id == "228980" || name.StartsWith("Proton ") || name.StartsWith("Steam Linux Runtime"))
                        continue;
                    _ = long.TryParse(Value("LastPlayed"), out var played);
                    games.Add(new AppEntry(name, SteamPrefix + id, "Steam")
                    {
                        Also = Value("installdir"),
                        Game = id,
                        Played = played,
                    });
                }
            }

            games.AddRange(Added(steam));
            return games.DistinctBy(g => g.Path).ToList();
        }

        /// <summary>Games from elsewhere that were added to Steam ("Add a non-Steam game").</summary>
        private static List<AppEntry> Added(string steam)
        {
            var games = new List<AppEntry>();
            try
            {
                var users = Path.Combine(steam, "userdata");
                if (!Directory.Exists(users))
                    return games;
                // Each account has its own, and Steam only starts those of the one signed in.
                var active = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", 0) as int? ?? 0;
                var file = Directory
                    .GetDirectories(users)
                    .Select(u => new FileInfo(Path.Combine(u, "config", "shortcuts.vdf")))
                    .Where(f => f.Exists)
                    .OrderByDescending(f => active != 0 && f.Directory!.Parent!.Name == ((uint)active).ToString())
                    .ThenByDescending(f => f.LastWriteTimeUtc)
                    .FirstOrDefault();
                if (file == null)
                    return games;
                foreach (var one in Shortcuts(File.ReadAllBytes(file.FullName)))
                {
                    string Value(string key) => one.TryGetValue(key, out var v) ? v : "";
                    var exe = Value("exe").Trim().Trim('"');
                    var name = AppCatalog.Plain(Regex.Replace(Value("appname"), @"\.(exe|lnk|url)(?=$| - )", "", RegexOptions.IgnoreCase)).Trim();
                    if (name.Length == 0 || !uint.TryParse(Value("appid"), out var id) || id == 0 || Value("ishidden") == "1")
                        continue;
                    if (Path.IsPathRooted(exe) && !File.Exists(exe))
                        continue; // deleted since, or on a drive that isn't plugged in
                    _ = long.TryParse(Value("lastplaytime"), out var played);
                    var icon = Value("icon").Trim('"');
                    games.Add(new AppEntry(name, SteamPrefix + (((ulong)id << 32) | 0x02000000), "Steam")
                    {
                        Also = Path.GetFileNameWithoutExtension(exe),
                        Icon = File.Exists(icon) ? icon : exe,
                        Game = id.ToString(),
                        Played = played,
                    });
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // being written, or of a form not known here: the others are listed all the same
            }

            return games;
        }

        /// <summary>
        /// Steam's binary list: a type byte, a name, a value. 0 opens a group, 1 is text, 2 a number, 7 a long one,
        /// 8 closes the group. Names come in lower case: Steam has written them both ways.
        /// </summary>
        private static List<Dictionary<string, string>> Shortcuts(byte[] data)
        {
            var found = new List<Dictionary<string, string>>();
            int at = 0,
                depth = 0;
            string Next()
            {
                var end = Array.IndexOf(data, (byte)0, at);
                if (end < 0)
                    throw new ArgumentException("cut short");
                var text = System.Text.Encoding.UTF8.GetString(data, at, end - at);
                at = end + 1;
                return text;
            }

            while (at < data.Length)
            {
                var type = data[at++];
                if (type == 8)
                {
                    depth--;
                    continue;
                }

                var name = Next().ToLowerInvariant();
                var value = "";
                switch (type)
                {
                    case 0:
                        if (++depth == 2) // the list itself is the first group
                            found.Add([]);
                        continue;
                    case 1:
                        value = Next();
                        break;
                    case 2:
                        value = BitConverter.ToUInt32(data, at).ToString();
                        at += 4;
                        break;
                    case 7:
                        value = BitConverter.ToUInt64(data, at).ToString();
                        at += 8;
                        break;
                    default:
                        throw new ArgumentException("unknown type");
                }

                if (depth == 2)
                    found[^1][name] = value;
            }

            return found;
        }

        public static List<AppEntry> Epic()
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Epic\EpicGamesLauncher\Data\Manifests"
            );
            var games = new List<AppEntry>();
            if (!Directory.Exists(folder))
                return games;
            foreach (var file in Directory.GetFiles(folder, "*.item"))
            {
                try
                {
                    using var item = JsonDocument.Parse(File.ReadAllText(file));
                    string Value(string key) =>
                        item.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                            ? v.GetString()!
                            : "";
                    if (Value("DisplayName") is not { Length: > 0 } name || Value("LaunchExecutable").Length == 0)
                        continue;
                    var id = Uri.EscapeDataString($"{Value("CatalogNamespace")}:{Value("CatalogItemId")}:{Value("AppName")}");
                    games.Add(new AppEntry(name, $"{EpicPrefix}apps/{id}?action=launch&silent=true", "Epic Games")
                    {
                        Icon = Path.Combine(Value("InstallLocation"), Value("LaunchExecutable")),
                        Game = "epic-" + Regex.Replace(Value("AppName"), @"\W", ""),
                    });
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
                {
                    // half written or of another version: skip it
                }
            }

            return games;
        }

        private static string Text(string file)
        {
            try
            {
                return File.ReadAllText(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return "";
            }
        }

        // ── Pictures ──────────────────────────────────────────────────────────

        /// <summary>Steam's small square icon of a game, or "".</summary>
        public static string IconFile(string id) =>
            Art(id).FirstOrDefault(f => Regex.IsMatch(Path.GetFileName(f), "^[0-9a-f]{40}\\.jpg$")) ?? "";

        /// <summary>
        /// A game's cover: the one chosen for it in Steam (where SteamGridDB's tools put theirs), then Steam's own.
        /// </summary>
        public static string CoverFile(string id)
        {
            try
            {
                var users = Path.Combine(SteamFolder, "userdata");
                if (Directory.Exists(users))
                    foreach (var user in Directory.GetDirectories(users))
                    foreach (var type in new[] { "png", "jpg", "jpeg", "webp" })
                        if (Path.Combine(user, "config", "grid", $"{id}p.{type}") is var own && File.Exists(own))
                            return own;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

            return Art(id).FirstOrDefault(f => Path.GetFileName(f) is "library_600x900.jpg" or "library_capsule.jpg")
                ?? (File.Exists(Fetched(id)) ? Fetched(id) : "");
        }

        private static string[] Art(string id)
        {
            try
            {
                var folder = Path.Combine(SteamFolder, "appcache", "librarycache", id);
                return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.jpg", SearchOption.AllDirectories) : [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }

        private static string Fetched(string id) => Path.Combine(ConfigPaths.GetConfigDirectory(), "covers", id + ".jpg");

        private const int CoverWidth = 200; // sharp at 200 % too
        private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Covers = new();
        private static readonly Lazy<HttpClient> Web = new(() => new HttpClient { Timeout = TimeSpan.FromSeconds(10) });

        public static Task<ImageSource?> CoverAsync(string id) => Covers.GetOrAdd(id, i => Task.Run(() => LoadCover(i)));

        private static async Task<ImageSource?> LoadCover(string id)
        {
            var file = CoverFile(id);
            if (file.Length == 0)
            {
                // Added games have ids from 2^31 up, and Epic's aren't numbers: Steam has no art of either.
                if (!int.TryParse(id, out _))
                    return null;
                // Not opened in Steam on this computer yet: Steam's public art, kept for next time.
                try
                {
                    var bytes = await Web.Value.GetByteArrayAsync(
                        $"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{id}/library_600x900.jpg"
                    );
                    Directory.CreateDirectory(Path.GetDirectoryName(Fetched(id))!);
                    await File.WriteAllBytesAsync(file = Fetched(id), bytes);
                }
                catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException)
                {
                    return null;
                }
            }

            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = CoverWidth;
                image.UriSource = new Uri(file);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
