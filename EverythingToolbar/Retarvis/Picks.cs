using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace EverythingToolbar.Retarvis
{
    /// <summary>What was opened after typing what: the next time it comes first. Kept on this computer only.</summary>
    internal static class Picks
    {
        private const int Kept = 400;
        private static readonly object Lock = new();
        private static List<Pick>? _all; // the newest last

        private sealed record Pick(string Text, string Path, int Times);

        private static string File => System.IO.Path.Combine(ConfigPaths.GetConfigDirectory(), "picks.json");

        private static List<Pick> All()
        {
            if (_all != null)
                return _all;
            try
            {
                _all = JsonSerializer.Deserialize<List<Pick>>(System.IO.File.ReadAllText(File));
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                // Nothing saved yet, or unreadable: start again.
            }

            return _all ??= [];
        }

        private static string Clean(string text) => text.Trim().ToLowerInvariant();

        public static void Add(string text, string path)
        {
            text = Clean(text);
            if (text.Length == 0)
                return;
            lock (Lock)
            {
                var all = All();
                var before = all.FirstOrDefault(p => p.Text == text && p.Path == path);
                if (before != null)
                    all.Remove(before);
                all.Add(new Pick(text, path, (before?.Times ?? 0) + 1));
                if (all.Count > Kept)
                    all.RemoveAt(0);
                try
                {
                    Directory.CreateDirectory(ConfigPaths.GetConfigDirectory());
                    System.IO.File.WriteAllText(File, JsonSerializer.Serialize(all));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    ToolbarLogger.GetLogger("Picks").Warn(e, "Could not save what was opened.");
                }
            }
        }

        /// <summary>Added to an app's score: most for the same text, a little while still typing it.</summary>
        public static int Bonus(string text, string path)
        {
            text = Clean(text);
            lock (Lock)
            {
                var best = 0;
                foreach (var p in All())
                    if (p.Path == path && p.Text.StartsWith(text, StringComparison.Ordinal))
                        best = Math.Max(best, p.Text == text ? 25 + 10 * Math.Min(p.Times, 5) : 12);
                return best;
            }
        }

        /// <summary>Files and folders opened after typing this, the most opened first.</summary>
        public static List<string> Files(string text)
        {
            text = Clean(text);
            if (text.Length < 2)
                return [];
            lock (Lock)
                return All()
                    .Where(p => p.Text.StartsWith(text, StringComparison.Ordinal) && !RetarvisClient.IsPseudo(p.Path))
                    .Reverse()
                    .OrderByDescending(p => p.Text == text)
                    .ThenByDescending(p => p.Times)
                    .Select(p => p.Path)
                    .Distinct()
                    .Take(6)
                    .ToList();
        }
    }
}
