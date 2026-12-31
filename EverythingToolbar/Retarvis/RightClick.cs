using System;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.DependencyInjection;
using Microsoft.Win32;

namespace EverythingToolbar.Retarvis
{
    /// <summary>
    /// Search on right-click: in Explorer for a file, folder or drive, as the first entry of Retarvis's own menu when
    /// that is there, else an entry by itself; and for selected text a row beside other programs' menus
    /// (<see cref="MenuRow"/>), which nobody can add to.
    /// </summary>
    public static class RightClick
    {
        public const string Name = "Search with Retarvis";
        private const string Key = "RetarvisSearch";
        private const string Classes = @"Software\Classes\";
        private static readonly string[] Places = [@"*\shell\", @"Directory\shell\", @"Drive\shell\"];

        // Retarvis's menu (its context_menu.py), from the version that has a place for search on.
        private const string Menu = "RetarvisMenu";
        private const string InMenu = Menu + @"\shell\00_search";
        private const int MenuWithSearch = 3;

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
                using var classes = Registry.CurrentUser.CreateSubKey(Classes);
                Write(classes, Environment.ProcessPath!, IsOn);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                ToolbarLogger.GetLogger("RightClick").Error(e, "Could not write Explorer's menu.");
            }
        }

        public static void Write(RegistryKey classes, string exe, bool on)
        {
            // An empty place in a folder is nothing to search for; earlier versions had an entry there.
            classes.DeleteSubKeyTree(@"Directory\Background\shell\" + Key, false);
            foreach (var place in Places)
            {
                bool inMenu;
                using (var menu = classes.OpenSubKey(place + Menu))
                    inMenu = int.TryParse(menu?.GetValue("RetarvisVersion") as string, out var version) && version >= MenuWithSearch;
                if (!on || inMenu)
                    classes.DeleteSubKeyTree(place + Key, false);
                if (!on && inMenu)
                    classes.DeleteSubKeyTree(place + InMenu, false);
                if (!on)
                    continue;

                using var entry = classes.CreateSubKey(place + (inMenu ? InMenu : Key));
                entry.SetValue("MUIVerb", inMenu ? "Search" : Name);
                if (!inMenu)
                    entry.SetValue("Icon", $"\"{exe}\"");
                entry.SetValue("MultiSelectModel", "Single");
                using var command = entry.CreateSubKey("command");
                command.SetValue("", $"\"{exe}\" --search \"%1\"");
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
