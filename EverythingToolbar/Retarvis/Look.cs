using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.DependencyInjection;
using EverythingToolbar.Core.Platform;

namespace EverythingToolbar.Retarvis
{
    /// <summary>
    /// Retarvis's colours laid over upstream's theme. The last ones received are kept, so the window looks the
    /// same while Retarvis is closed.
    /// </summary>
    internal static class Look
    {
        // One dictionary for every window: changing a colour in it repaints them all.
        private static readonly ResourceDictionary Colors = new();
        private static ResourceDictionary? _shapes;

        public static Color Accent { get; private set; }
        public static bool Light { get; private set; }
        public static event Action? Changed;

        private static string ThemeFile => Path.Combine(ConfigPaths.GetConfigDirectory(), "theme.json");

        static Look()
        {
            Set(ReadSaved() ?? new JsonObject());
            RetarvisLink.ThemeReceived += theme => Application.Current?.Dispatcher.BeginInvoke(() => Take(theme));
        }

        /// <summary>Called by ThemeService after its own layers.</summary>
        public static void Apply(List<ResourceDictionary> added, FrameworkElement root)
        {
            if (root is not SearchWindow)
                return;
            _shapes ??= new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/EverythingToolbar;component/Retarvis/Look.xaml"),
            };
            foreach (var dictionary in new[] { _shapes, Colors })
            {
                root.Resources.MergedDictionaries.Add(dictionary);
                added.Add(dictionary);
            }
        }

        public static void MatchLightOrDark()
        {
            // Menus, scroll bars and the settings window are upstream's; keep them on the same side.
            var settings = Ioc.Default.GetRequiredService<ISettings>();
            var wanted = Light ? "light" : "dark";
            if (settings.ThemeOverride != wanted)
                settings.ThemeOverride = wanted;
        }

        private static JsonObject? ReadSaved()
        {
            try
            {
                return JsonNode.Parse(File.ReadAllText(ThemeFile)) as JsonObject;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static string _last = "";

        private static void Take(JsonObject theme)
        {
            var text = theme.ToJsonString();
            if (text == _last)
                return;
            _last = text;
            Set(theme);
            MatchLightOrDark();
            Changed?.Invoke();
            try
            {
                Directory.CreateDirectory(ConfigPaths.GetConfigDirectory());
                File.WriteAllText(ThemeFile, text);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ToolbarLogger.GetLogger("Look").Warn(e, "Could not save the theme.");
            }
        }

        private static void Set(JsonObject t)
        {
            Light = t["light"] is JsonValue v && v.TryGetValue(out bool light) && light;
            var surface = Read(t, "surface", "#151917");
            var raised = Read(t, "raised", "#1c211f");
            var line = Read(t, "line", "#2b312e");
            var text = Read(t, "text", "#e6eae8");
            var muted = Read(t, "muted", "#8a938e");
            var hover = Read(t, "hover", "#1f2422");
            Accent = Read(t, "accent", "#3fcf8e");
            // E's picked row: the surface, a little toward the text, with a touch of the accent on dark themes.
            var picked = Mix(Mix(surface, text, Light ? 0.07 : 0.06), Accent, Light ? 0 : 0.05);
            var clear = System.Windows.Media.Colors.Transparent;

            void Brush(Color c, params string[] keys)
            {
                var brush = new SolidColorBrush(c);
                brush.Freeze();
                foreach (var key in keys)
                    Colors[key] = brush;
            }

            Brush(surface, "RetarvisSurface", "SearchResultsViewHeader");
            Brush(raised, "RetarvisRaised", "ContextMenuBackground");
            Brush(line, "RetarvisLine", "ContextMenuBorder", "ContextMenuSeparator");
            Brush(text, "RetarvisText", "TextBoxForeground", "TextBoxForegroundHover", "TextBoxForegroundActive");
            Brush(
                text,
                "SearchResultFileName",
                "SearchResultsViewSpinner",
                "TabBarButtonForegroundHover",
                "TabBarButtonForegroundActive",
                "ContextMenuItemForeground",
                "ContextMenuItemForegroundHover",
                "ContextMenuItemForegroundActive",
                "TabForeground",
                "TabForegroundHover"
            );
            Brush(
                muted,
                "RetarvisMuted",
                "TextBoxWatermarkForeground",
                "TextBoxWatermarkForegroundHover",
                "TextBoxWatermarkForegroundActive",
                "TabBarButtonForeground",
                "SearchResultPath",
                "SearchResultDateModified",
                "SearchResultFileSize"
            );
            Brush(Accent, "RetarvisAccent", "AccentColor");
            Brush(
                hover,
                "RetarvisHover",
                "TabBarButtonBackgroundHover",
                "TabBarButtonBackgroundActive",
                "ContextMenuItemBackgroundHover",
                "ContextMenuItemBackgroundActive",
                "PreviewActionButtonBackgroundHover"
            );
            Brush(picked, "RetarvisPicked", "PreviewActionButtonBackgroundActive");
            Brush(
                clear,
                "SearchWindowBackground",
                "TabBarBottomBorder",
                "TextBoxBackground",
                "TextBoxBackgroundHover",
                "TextBoxBackgroundActive",
                "TextBoxBorder",
                "TextBoxBorderHover",
                "TextBoxBorderActive"
            );
            Highlight(Shell.UsesOurRows);
        }

        /// <summary>Our rows paint their own highlight, below their heading; upstream's templates need the list's.</summary>
        public static void Highlight(bool ourRows)
        {
            Colors["SearchResultBackgroundHover"] = ourRows ? Brushes.Transparent : Colors["RetarvisHover"];
            Colors["SearchResultBackgroundActive"] = ourRows ? Brushes.Transparent : Colors["RetarvisPicked"];
        }

        private static Color Read(JsonObject t, string key, string fallback)
        {
            try
            {
                return (Color)ColorConverter.ConvertFromString((string?)t[key] ?? fallback);
            }
            catch (Exception e) when (e is FormatException or InvalidOperationException)
            {
                return (Color)ColorConverter.ConvertFromString(fallback);
            }
        }

        private static Color Mix(Color a, Color b, double t) =>
            Color.FromRgb(
                (byte)(a.R + (b.R - a.R) * t),
                (byte)(a.G + (b.G - a.G) * t),
                (byte)(a.B + (b.B - a.B) * t)
            );
    }
}
