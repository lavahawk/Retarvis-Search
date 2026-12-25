using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.DependencyInjection;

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

        /// <summary>The theme's capitals for headings and filters.</summary>
        public static bool Caps { get; private set; }

        /// <summary>How the theme marks the picked row: "fill", "bar" or "outline".</summary>
        public static string Picked { get; private set; } = "fill";

        /// <summary>Frames of the theme's orb, drawn by Retarvis; empty for the ones that come with this app.</summary>
        public static string OrbFile { get; private set; } = "";

        /// <summary>How those frames are laid out.</summary>
        public static Orb.Sheet OrbSheet { get; private set; }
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

        /// <summary>The same colours for a small window of our own.</summary>
        public static void Dress(FrameworkElement root) => root.Resources.MergedDictionaries.Add(Colors);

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
                "TabForegroundHover"
            );
            Brush(
                muted,
                "RetarvisMuted",
                "TabForeground",
                "TextBoxWatermarkForeground",
                "TextBoxWatermarkForegroundHover",
                "TextBoxWatermarkForegroundActive",
                "TabBarButtonForeground",
                "SearchResultPath",
                "SearchResultDateModified",
                "SearchResultFileSize"
            );
            // Matches are text: a pale accent on a light theme is deepened until it can be read.
            var readable = Accent;
            for (var i = 0; i < 12 && Contrast(readable, surface) < 3; i++)
                readable = Mix(readable, text, 0.12);
            Brush(readable, "RetarvisAccent", "AccentColor");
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
            SetShapes(t, line);
        }

        private static void SetShapes(JsonObject t, Color line)
        {
            Caps = t["caps"] is JsonValue c && c.TryGetValue(out bool caps) && caps;
            Picked = Text(t, "hover", "fill");
            OrbFile = Text(t, "orb", "");
            var frames = t["orb_frames"] as JsonObject ?? new JsonObject();
            OrbSheet = new Orb.Sheet(
                (int)Number(frames, "cols", 5),
                (int)Number(frames, "rows", 4),
                (int)Number(frames, "size", 176),
                Math.Max(1, Number(frames, "seconds", 1.7))
            );

            // E is drawn with Magnetic Ink's corners: 16 for panels gives its 26.
            var card = Math.Clamp(Number(t, "radius", 16) * 1.625, 0, 32);
            Colors["RetarvisCardRadius"] = new CornerRadius(card);
            Colors["RetarvisPatternMargin"] = new Thickness(card / 3, 1, card / 3, 1); // clear of round corners
            Colors["ListViewItemCornerRadius"] = new CornerRadius(Math.Clamp(Number(t, "row_radius", 10), 0, 14));
            Colors["RetarvisPillRadius"] = new CornerRadius(Math.Clamp(Number(t, "button_radius", 15), 0, 15));
            Colors["TabBarButtonCornerRadius"] = Colors["RetarvisPillRadius"];

            var names = new List<string>();
            if (t["font"] is JsonArray fonts)
                foreach (var f in fonts)
                    if (f is JsonValue v && v.TryGetValue(out string? name))
                        names.Add(name);
            if (names.Count == 0)
                names.Add("Geist");
            // The theme's font from this app's own copies, then as installed, then Windows's.
            Colors["RetarvisFont"] = new FontFamily(
                new Uri("pack://application:,,,/EverythingToolbar;component/Retarvis/Assets/Fonts/"),
                "./#" + names[0] + ", " + string.Join(", ", names) + ", Segoe UI"
            );
            Colors["RetarvisPattern"] = Pattern(Text(t, "sig", "none"), line);
        }

        /// <summary>The theme's texture, behind the header.</summary>
        private static Brush Pattern(string name, Color line)
        {
            var ink = new SolidColorBrush(line);
            Drawing? mark = name switch
            {
                "dotgrid" => new GeometryDrawing(ink, null, new EllipseGeometry(new Point(5, 5), 0.9, 0.9)),
                "scan" => new GeometryDrawing(ink, null, new RectangleGeometry(new Rect(0, 0, 3, 1))),
                "grid" => new GeometryDrawing(
                    ink,
                    null,
                    new GeometryGroup
                    {
                        Children =
                        {
                            new RectangleGeometry(new Rect(0, 0, 22, 1)),
                            new RectangleGeometry(new Rect(0, 1, 1, 21)),
                        },
                    }
                ),
                _ => null,
            };
            if (mark == null)
                return Brushes.Transparent;
            var size = name switch
            {
                "dotgrid" => new Rect(0, 0, 10, 10),
                "scan" => new Rect(0, 0, 3, 3),
                _ => new Rect(0, 0, 22, 22),
            };
            var brush = new DrawingBrush(mark)
            {
                TileMode = TileMode.Tile,
                Viewport = size,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = size,
                ViewboxUnits = BrushMappingMode.Absolute,
                Opacity = name == "scan" ? 0.45 : 0.6,
            };
            brush.Freeze();
            return brush;
        }

        private static string Text(JsonObject t, string key, string fallback) =>
            t[key] is JsonValue v && v.TryGetValue(out string? s) ? s : fallback;

        private static double Number(JsonObject t, string key, double fallback) =>
            t[key] is JsonValue v && v.TryGetValue(out double n) ? n : fallback;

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

        private static double Contrast(Color a, Color b)
        {
            static double Lum(Color c) => 0.2126 * c.ScR + 0.7152 * c.ScG + 0.0722 * c.ScB; // Sc: already linear
            double x = Lum(a),
                y = Lum(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        private static Color Mix(Color a, Color b, double t) =>
            Color.FromRgb(
                (byte)(a.R + (b.R - a.R) * t),
                (byte)(a.G + (b.G - a.G) * t),
                (byte)(a.B + (b.B - a.B) * t)
            );
    }

    /// <summary>Capitals when the theme writes its labels that way.</summary>
    public sealed class Caps : System.Windows.Data.IValueConverter
    {
        public static readonly Caps Converter = new();

        public static string Of(string text) => Look.Caps ? text.ToUpper() : text;

        public object Convert(object? value, Type type, object? parameter, System.Globalization.CultureInfo culture) =>
            Of(value as string ?? "");

        public object ConvertBack(object? value, Type type, object? parameter, System.Globalization.CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
