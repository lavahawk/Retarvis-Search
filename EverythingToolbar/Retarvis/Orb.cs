using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EverythingToolbar.Retarvis
{
    /// <summary>
    /// Retarvis's orb, from frames of the real one, moving only while it can be seen. The frames keep clear
    /// space round the glow and the satellites, so nothing touches an edge.
    /// </summary>
    internal sealed class Orb : Image
    {
        private const int Frame = 176;
        private const int Columns = 5;
        private const int Count = 20;

        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(85) };
        private List<ImageSource> _frames = [];
        private int _at;
        private int _step = 1;

        public Orb()
        {
            Width = Height = 104;
            IsHitTestVisible = false;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            _timer.Tick += (_, _) => Next();
            IsVisibleChanged += (_, _) => Run();
            Look.Changed += Load;
            Load();
        }

        private void Run()
        {
            if (IsVisible && SystemParameters.ClientAreaAnimation)
                _timer.Start();
            else
                _timer.Stop();
        }

        // Back and forth: the frames are one stretch of motion, not a loop.
        private void Next()
        {
            if (_at + _step < 0 || _at + _step >= Count)
                _step = -_step;
            _at += _step;
            Source = _frames[_at];
        }

        private void Load()
        {
            var theirs = Read(Look.OrbFile);
            var name = Look.Light ? "orb-light" : "orb-dark";
            var sheet = new FormatConvertedBitmap(
                theirs
                    ?? new BitmapImage(
                        new Uri($"pack://application:,,,/EverythingToolbar;component/Retarvis/Assets/{name}.png")
                    ),
                PixelFormats.Bgra32,
                null,
                0
            );
            int width = sheet.PixelWidth,
                height = sheet.PixelHeight;
            var pixels = new byte[width * height * 4];
            sheet.CopyPixels(pixels, width * 4, 0);
            if (theirs == null)
                Tint(pixels, Look.Accent, Look.Light);
            var tinted = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            tinted.Freeze();

            _frames = [];
            for (var i = 0; i < Count; i++)
            {
                var frame = new CroppedBitmap(tinted, new Int32Rect(i % Columns * Frame, i / Columns * Frame, Frame, Frame));
                frame.Freeze();
                _frames.Add(frame);
            }

            Source = _frames[_at];
        }

        /// <summary>The frames Retarvis drew for its theme, or null when there are none to use.</summary>
        private static BitmapImage? Read(string file)
        {
            if (!File.Exists(file))
                return null;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad; // Retarvis replaces the file
                image.UriSource = new Uri(file);
                image.EndInit();
                return image.PixelWidth == Columns * Frame && image.PixelHeight == Count / Columns * Frame ? image : null;
            }
            catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>The two rendered orbs are Emerald's and Magnetic Ink's; other themes get theirs recoloured.</summary>
        private static void Tint(byte[] bgra, Color accent, bool light)
        {
            var made = light ? Color.FromRgb(17, 19, 18) : Color.FromRgb(63, 207, 142);
            if (Math.Abs(accent.R - made.R) + Math.Abs(accent.G - made.G) + Math.Abs(accent.B - made.B) < 40)
                return;

            double sum = 0,
                weight = 0;
            for (var i = 0; i < bgra.Length; i += 4)
            {
                sum += Lum(bgra, i) * bgra[i + 3];
                weight += bgra[i + 3];
            }

            var mean = Math.Max(1, sum / Math.Max(1, weight));
            for (var i = 0; i < bgra.Length; i += 4)
            {
                if (bgra[i + 3] == 0)
                    continue;
                var k = Math.Clamp(Lum(bgra, i) / mean, 0.4, 1.8);
                bgra[i] = Shade(accent.B, k);
                bgra[i + 1] = Shade(accent.G, k);
                bgra[i + 2] = Shade(accent.R, k);
            }
        }

        private static double Lum(byte[] p, int i) => 0.114 * p[i] + 0.587 * p[i + 1] + 0.299 * p[i + 2];

        private static byte Shade(byte c, double k) => (byte)(k <= 1 ? c * k : c + (255 - c) * Math.Min(1, (k - 1) * 0.8));
    }
}
