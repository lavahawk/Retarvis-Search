using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace EverythingToolbar.Retarvis
{
    /// <summary>One filter to type: its word, what it finds, and Everything's way to say it ("" for our own lists).</summary>
    public sealed record TypedFilter(string Word, string Finds, string Query);

    /// <summary>
    /// Filters typed with the search, in any order: a drive (z:), a file type (.pdf), a size (&gt;100mb) or a word
    /// after a slash (/video, /week). Everything's own syntax keeps working beside them.
    /// </summary>
    public sealed class Narrow
    {
        public static readonly TypedFilter[] All =
        [
            new("/app", "Apps", ""),
            new("/game", "Games", ""),
            new("/chat", "Chats with Retarvis", ""),
            new("/folder", "Folders", "folder:"),
            new("/doc", "Documents", RetarvisClient.DocumentTypes),
            new("/pic", "Pictures", "ext:jpg;jpeg;png;gif;webp;bmp;heic;svg;tif;tiff;psd;raw;cr2;nef;arw;dng"),
            new("/video", "Videos", "ext:mp4;mkv;mov;avi;webm;wmv;m4v;mpg;mpeg;ts;flv"),
            new("/music", "Music and sound", "ext:mp3;flac;wav;m4a;ogg;opus;aac;wma;aiff"),
            new("/zip", "Archives", "ext:zip;7z;rar;tar;gz;xz;iso"),
            new("/today", "Changed today", "dm:today"),
            new("/week", "Changed in the last 7 days", "dm:last7days"),
            new("/month", "Changed in the last 30 days", "dm:last30days"),
        ];

        private static readonly Dictionary<string, string> Same = new()
        {
            ["/apps"] = "/app",
            ["/games"] = "/game",
            ["/chats"] = "/chat",
            ["/folders"] = "/folder",
            ["/docs"] = "/doc",
            ["/document"] = "/doc",
            ["/documents"] = "/doc",
            ["/pics"] = "/pic",
            ["/photo"] = "/pic",
            ["/photos"] = "/pic",
            ["/image"] = "/pic",
            ["/images"] = "/pic",
            ["/picture"] = "/pic",
            ["/pictures"] = "/pic",
            ["/videos"] = "/video",
            ["/audio"] = "/music",
        };

        // Quoted text is left as it is.
        private static readonly Regex Token = new("\"[^\"]*\"|\\S+", RegexOptions.Compiled);
        private static readonly Regex Drive = new("^[a-z]:\\\\?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Type = new(@"^\.[a-z0-9]{1,5}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Size = new(@"^([<>])(\d+(?:\.\d+)?)(kb|mb|gb)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>What is left to look for.</summary>
        public string Text { get; private init; } = "";

        /// <summary>Everything's words for the filters; empty when there are none.</summary>
        public string Query { get; private init; } = "";

        /// <summary>One of our own lists: "/app", "/game", "/chat", or "".</summary>
        public string List { get; private init; } = "";

        /// <summary>A slash word still being typed, or null.</summary>
        public string? Typing { get; private init; }

        public static Narrow Read(string typed)
        {
            var words = new List<string>();
            var drives = new List<string>();
            var types = new List<string>();
            var query = new List<string>();
            var kinds = new List<string>();
            var list = "";
            string? typing = null;
            var tokens = Token.Matches(typed).Select(m => m.Value).ToList();
            for (var i = 0; i < tokens.Count; i++)
            {
                var t = tokens[i];
                var word = t.ToLowerInvariant();
                word = Same.GetValueOrDefault(word, word);
                if (Drive.IsMatch(t))
                    drives.Add($"\"{char.ToLowerInvariant(t[0])}:\\\"");
                else if (Type.IsMatch(t))
                    types.Add(word[1..]);
                else if (Size.Match(word) is { Success: true } size)
                    query.Add($"size:{size.Value}");
                else if (All.FirstOrDefault(f => f.Word == word) is { } filter)
                {
                    if (filter.Query.Length == 0)
                        list = filter.Word;
                    else if (filter.Query.StartsWith("dm:"))
                        query.Add(filter.Query);
                    else
                        kinds.Add(filter.Query);
                }
                else if (i == tokens.Count - 1 && Regex.IsMatch(word, "^/[a-z]*$") && !typed.EndsWith(' ') && Matching(word).Any())
                    typing = word;
                else
                    words.Add(t);
            }

            if (types.Count > 0)
                kinds.Insert(0, "ext:" + string.Join(';', types));
            // Several kinds add up: "/pic /video" is both.
            if (kinds.Count > 0)
                query.Insert(0, kinds.Count == 1 ? kinds[0] : "<" + string.Join('|', kinds) + ">");
            if (drives.Count > 0)
                query.Insert(0, drives.Count == 1 ? drives[0] : "<" + string.Join('|', drives) + ">");
            return new Narrow
            {
                Text = string.Join(' ', words),
                Query = string.Join(' ', query),
                List = list,
                Typing = typing,
            };
        }

        public static IEnumerable<TypedFilter> Matching(string word) =>
            All.Where(f => f.Word.StartsWith(word) || Same.Any(s => s.Value == f.Word && s.Key.StartsWith(word)));

        // Asking a sleeping or missing network drive takes seconds, so never while typing.
        private static (string Letter, string Name, string Free)[] _drives = [];

        public static IReadOnlyList<(string Letter, string Name, string Free)> Drives => _drives;

        public static void ReadDrives() =>
            _drives = DriveInfo
                .GetDrives()
                .Select(d =>
                {
                    try
                    {
                        return d.IsReady
                            ? (d.Name[..2], d.VolumeLabel, Bytes(d.AvailableFreeSpace) + " free")
                            : ("", "", "");
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        return ("", "", "");
                    }
                })
                .Where(d => d.Item1.Length > 0)
                .ToArray();

        private static string Bytes(long n) => n >= 1L << 40 ? $"{n / (double)(1L << 40):0.0} TB" : $"{n >> 30} GB";
    }
}
