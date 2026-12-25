using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace EverythingToolbar.Retarvis
{
    /// <summary>
    /// Retarvis's orb, from frames of the real one, moving only while it can be seen: one seamless loop of drops
    /// that circle it, come home and bud off again. It grows under the mouse, hurries while an answer is looked
    /// up, and a click makes Retarvis listen.
    /// </summary>
    internal sealed class Orb : Image
    {
        private readonly ScaleTransform _scale = new(1, 1);
        private readonly System.Action _click;
        private List<ImageSource> _frames = [];
        private double _seconds = 12;
        private double _at; // 0..1 of the loop
        private double _pace = 1;
        private TimeSpan _last;
        private int _shown = -1;
        private int _load;
        private bool _running;

        public Orb(System.Action click)
        {
            _click = click;
            Width = Height = 104;
            Cursor = Cursors.Hand;
            ToolTip = "Talk to Retarvis";
            AutomationProperties.SetName(this, "Talk to Retarvis");
            RenderTransform = _scale;
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            IsVisibleChanged += (_, _) => Run();
            MouseEnter += (_, _) => Grow(1.08, 180);
            MouseLeave += (_, _) => Grow(1, 240);
            MouseLeftButtonDown += (_, e) =>
            {
                Grow(0.94, 80);
                CaptureMouse();
                e.Handled = true;
            };
            MouseLeftButtonUp += OnUp;
            Look.Changed += Load;
            Load();
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured)
                return;
            ReleaseMouseCapture();
            e.Handled = true;
            var over = new Rect(RenderSize).Contains(e.GetPosition(this));
            Grow(over ? 1.08 : 1, 160);
            if (over)
                _click();
        }

        private void Grow(double to, int ms)
        {
            if (!SystemParameters.ClientAreaAnimation)
                return;
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        private void Run()
        {
            var run = IsVisible && SystemParameters.ClientAreaAnimation;
            if (run == _running)
                return;
            _running = run;
            _last = TimeSpan.Zero;
            if (run)
                CompositionTarget.Rendering += Next;
            else
                CompositionTarget.Rendering -= Next;
        }

        private void Next(object? sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            var passed = _last == TimeSpan.Zero ? 0 : Math.Min(0.1, (now - _last).TotalSeconds);
            _last = now;
            _pace += ((Answers.Busy ? 2.6 : IsMouseOver ? 1.5 : 1) - _pace) * Math.Min(1, passed * 4);
            _at = (_at + passed * _pace / _seconds) % 1;
            Show((int)(_at * _frames.Count));
        }

        private void Show(int frame)
        {
            if (frame == _shown || frame >= _frames.Count)
                return;
            _shown = frame;
            Source = _frames[frame];
        }

        /// <summary>Frames in a sheet, side by side: columns, rows, the side of one and how long they last.</summary>
        public readonly record struct Sheet(int Columns, int Rows, int Side, double Seconds);

        private async void Load()
        {
            // Reading a sheet takes a few tenths of a second: the one before moves on until then.
            var load = ++_load;
            var (file, theirs, light, accent) = (Look.OrbFile, Look.OrbSheet, Look.Light, Look.Accent);
            var own = new Sheet(18, 16, 176, 12);
            var (frames, seconds) = await Task.Run(() =>
                Read(file, theirs) is { } drawn
                    ? (Cut(drawn, theirs), theirs.Seconds)
                    : (Cut(Own(light, accent), own), own.Seconds)
            );
            // Before the app's message loop runs, the wait above ends on another thread.
            await Dispatcher.InvokeAsync(() =>
            {
                if (load != _load)
                    return;
                _frames = frames;
                _seconds = seconds;
                _shown = -1;
                Show((int)(_at * _frames.Count));
            });
        }

        private static List<ImageSource> Cut(BitmapSource sheet, Sheet s)
        {
            var frames = new List<ImageSource>();
            for (var i = 0; i < s.Columns * s.Rows; i++)
            {
                var at = new Int32Rect(i % s.Columns * s.Side, i / s.Columns * s.Side, s.Side, s.Side);
                var frame = new CroppedBitmap(sheet, at);
                frame.Freeze();
                frames.Add(frame);
            }

            return frames;
        }

        private static BitmapSource Open(Uri from)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // Retarvis replaces the file
            image.UriSource = from;
            image.EndInit();
            image.Freeze();
            // The form the screen uses, so nothing is converted with every frame.
            var ready = new CachedBitmap(
                new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0),
                BitmapCreateOptions.None,
                BitmapCacheOption.OnLoad
            );
            ready.Freeze();
            return ready;
        }

        /// <summary>The frames Retarvis drew for its theme, or null when there are none to use.</summary>
        private static BitmapSource? Read(string file, Sheet s)
        {
            if (s.Side <= 0 || !File.Exists(file))
                return null;
            try
            {
                var image = Open(new Uri(file));
                return image.PixelWidth == s.Columns * s.Side && image.PixelHeight == s.Rows * s.Side ? image : null;
            }
            catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or FileFormatException)
            {
                return null;
            }
        }

        /// <summary>The two orbs that come with this app are Emerald's and Magnetic Ink's; others are recoloured.</summary>
        private static BitmapSource Own(bool light, Color accent)
        {
            var name = light ? "orb-light" : "orb-dark";
            var sheet = Open(new Uri($"pack://application:,,,/EverythingToolbar;component/Retarvis/Assets/{name}.png"));
            var made = light ? Color.FromRgb(17, 19, 18) : Color.FromRgb(63, 207, 142);
            if (Math.Abs(accent.R - made.R) + Math.Abs(accent.G - made.G) + Math.Abs(accent.B - made.B) < 40)
                return sheet;

            int width = sheet.PixelWidth,
                height = sheet.PixelHeight;
            var pixels = new byte[width * height * 4];
            sheet.CopyPixels(pixels, width * 4, 0);
            double sum = 0,
                weight = 0;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                sum += Lum(pixels, i) * 255; // the pixels carry their alpha already
                weight += pixels[i + 3];
            }

            var mean = Math.Max(1, sum / Math.Max(1, weight));
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var alpha = pixels[i + 3];
                if (alpha == 0)
                    continue;
                var k = Math.Clamp(Lum(pixels, i) * 255 / alpha / mean, 0.4, 1.8);
                pixels[i] = Shade(accent.B, k, alpha);
                pixels[i + 1] = Shade(accent.G, k, alpha);
                pixels[i + 2] = Shade(accent.R, k, alpha);
            }

            var tinted = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
            tinted.Freeze();
            return tinted;
        }

        private static double Lum(byte[] p, int i) => 0.114 * p[i] + 0.587 * p[i + 1] + 0.299 * p[i + 2];

        private static byte Shade(byte c, double k, byte alpha) =>
            (byte)((k <= 1 ? c * k : c + (255 - c) * Math.Min(1, (k - 1) * 0.8)) * alpha / 255);
    }
}
