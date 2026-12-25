using System;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.DependencyInjection;
using Microsoft.Win32;

namespace EverythingToolbar.Retarvis
{
    /// <summary>
    /// "Search with Retarvis" on right-click: an entry of Explorer's own menu for files, folders and drives, and
    /// for selected text a row beside other programs' menus (<see cref="MenuRow"/>), which nobody can add to.
    /// </summary>
    public static class RightClick
    {
        public const string Name = "Search with Retarvis";
        private const string Key = "RetarvisSearch";
        private const string Classes = @"Software\Classes\";

        // What was clicked: %1 the file or folder, %V the folder whose empty space it was.
        private static readonly (string Place, string What)[] Places =
        [
            (@"*\shell\", "%1"),
            (@"Directory\shell\", "%1"),
            (@"Drive\shell\", "%1"),
            (@"Directory\Background\shell\", "%V"),
        ];

        private static string OffFile => Path.Combine(ConfigPaths.GetConfigDirectory(), "right-click.off");

        public static bool IsOn
        {
            get => !File.Exists(OffFile);
            set
            {
                if (value)
                    File.Delete(OffFile);
                else
                    File.WriteAllText(OffFile, "");
                Apply();
            }
        }

        /// <summary>Only the installed program: a trial with settings of its own leaves the user's menus alone.</summary>
        private static bool IsReal =>
            Environment.GetEnvironmentVariable("RETARVIS_SEARCH_DATA") is not { Length: > 0 }
            && Path.GetFileName(Environment.ProcessPath) == "RetarvisSearch.exe";

        public static void Apply()
        {
            MenuRow.Watch(IsOn);
            if (!IsReal)
                return;
            try
            {
                foreach (var (place, what) in Places)
                {
                    if (!IsOn)
                    {
                        Registry.CurrentUser.DeleteSubKeyTree(Classes + place + Key, false);
                        continue;
                    }

                    using var entry = Registry.CurrentUser.CreateSubKey(Classes + place + Key);
                    entry.SetValue("MUIVerb", Name);
                    entry.SetValue("Icon", $"\"{Environment.ProcessPath}\"");
                    entry.SetValue("MultiSelectModel", "Single");
                    using var command = entry.CreateSubKey("command");
                    command.SetValue("", $"\"{Environment.ProcessPath}\" --search \"{what}\"");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                ToolbarLogger.GetLogger("RightClick").Error(e, "Could not write Explorer's menu.");
            }
        }

        /// <summary>
        /// What to put in the search box: a file's name, a folder to look inside, or the text itself on one line.
        /// </summary>
        public static string Term(string clicked)
        {
            clicked = clicked.Trim();
            if (clicked.EndsWith('"') && clicked.IndexOf('"') == clicked.Length - 1 && clicked.Length == 3)
                clicked = clicked[..2] + "\\"; // "D:\" reaches a program as D:"
            if (clicked.Length > 2 && (clicked[1] == ':' || clicked.StartsWith(@"\\")) && clicked.IndexOf('\n') < 0)
            {
                if (Directory.Exists(clicked))
                    return $"\"{clicked.TrimEnd('\\')}\\\" ";
                if (File.Exists(clicked))
                {
                    var name = Path.GetFileNameWithoutExtension(clicked);
                    // "!" means "not" to Everything, and a leading "/" or "." could be a filter.
                    return name.Contains('!') || name.StartsWith('.') ? $"\"{name}\"" : name;
                }
            }

            var line = string.Join(' ', clicked.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return line.Length <= 200 ? line : line[..(line.LastIndexOf(' ', 200) is var at and > 0 ? at : 200)];
        }

        /// <summary>Opens the window with it. On the window's thread.</summary>
        public static void Open(string clicked) => Shell.Open(Term(clicked));
    }
}
