using System;
using System.IO;

namespace EverythingToolbar.App.Helpers
{
    public static class ConfigPaths
    {
        public static string GetConfigDirectory()
        {
            // Set to try the app without touching the user's settings.
            if (Environment.GetEnvironmentVariable("RETARVIS_SEARCH_DATA") is { Length: > 0 } other)
                return other;
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Retarvis Search"
            );
        }
    }
}
