using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace EverythingToolbar.Retarvis
{
    /// <summary>
    /// One more row, right under a program's right-click menu while text is selected there: pointed at, it opens to
    /// searching for the text and to what Retarvis can do with it. Windows tells when a menu opens. That something is
    /// selected shows in the menu itself, where Copy can be picked; the text is only read once a line is clicked.
    /// </summary>
    internal sealed class MenuRow : Window
    {
        // Programs whose menus Windows doesn't announce as menus: these windows are theirs.
        private static readonly string[] MenuWindows = ["MozillaDropShadowWindowClass", "Net UI Tool Window", "Xaml_WindowedPopupClass"];

        // Explorer has the entry itself, and its other menus (taskbar, desktop icons) hold no text.
        private static readonly string[] NotIn = ["explorer", "Retarvis", "RetarvisSearch", "StartMenuExperienceHost", "SearchHost", "ShellExperienceHost"];

        private static Thread? _watching;
        private static Dispatcher? _watcher;
        private static MenuRow? _row;
        private static readonly EventProc OnEvent = Saw; // kept: Windows calls it for as long as we watch

        private readonly DispatcherTimer _menuGone = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly StackPanel _lines = new();
        private readonly Border _card;
        private IntPtr _menu;
        private (int X, int Y, int Width, int Height) _closed;
        private double _scale = 1;
        private bool _above;
        private int _screenTop, _screenBottom;

        public static void Watch(bool on)
        {
            if (on == (_watching != null))
                return;
            if (!on)
            {
                _watcher?.InvokeShutdown();
                (_watching, _watcher) = (null, null);
                return;
            }

            _watching = new Thread(() =>
            {
                _watcher = Dispatcher.CurrentDispatcher;
                // Menus open (4-7 are Windows' menu events, 6 a menu's window), and windows appear.
                var menus = SetWinEventHook(6, 6, IntPtr.Zero, OnEvent, 0, 0, 2);
                var windows = SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, OnEvent, 0, 0, 2);
                Dispatcher.Run();
                UnhookWinEvent(menus);
                UnhookWinEvent(windows);
            })
            {
                IsBackground = true,
                Name = "Menus",
            };
            _watching.SetApartmentState(ApartmentState.STA);
            _watching.Start();
        }

        private static void Saw(IntPtr hook, uint what, IntPtr window, int part, int child, uint thread, uint time)
        {
            if (window == IntPtr.Zero || (what == 0x8002 && (part != 0 || !MenuWindows.Contains(ClassOf(window)))))
                return;
            // Down now, or pressed since the last time anybody asked. Always asked, so an old press doesn't stay.
            var right = GetAsyncKeyState(2) != 0;
            var left = GetAsyncKeyState(1) < 0;
            if (!right || left || !GetWindowRect(window, out var at) || !GetCursorPos(out var mouse))
                return;
            if (!IsMenuAt(at.Left, at.Top, at.Right, at.Bottom, mouse.X, mouse.Y, what == 6) || OnTaskbar(mouse))
                return;
            GetWindowThreadProcessId(window, out var pid);
            try
            {
                using var program = Process.GetProcessById((int)pid);
                if (NotIn.Contains(program.ProcessName, StringComparer.OrdinalIgnoreCase))
                    return;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                return;
            }

            // Asking a menu for its lines can take a moment, or for ever in a program that hangs: never on this thread,
            // and one at a time.
            if (Interlocked.Exchange(ref _asking, 1) == 1)
                return;
            _ = Task.Run(async () =>
            {
                try
                {
                    // Firefox has no lines to show until a moment after it was first asked.
                    var copy = MenuLines.Copy(window);
                    for (var i = 0; i < 6 && copy == null && IsWindowVisible(window); i++)
                    {
                        await Task.Delay(100);
                        copy = MenuLines.Copy(window);
                    }

                    if (copy == true)
                        Application.Current?.Dispatcher.BeginInvoke(() => (_row ??= new MenuRow()).Beside(window, at, mouse));
                }
                finally
                {
                    Interlocked.Exchange(ref _asking, 0);
                }
            });
        }

        private static int _asking;

        /// <summary>A menu's size, opened where the mouse is: a tooltip or a panel elsewhere is not one.</summary>
        public static bool IsMenuAt(int left, int top, int right, int bottom, int x, int y, bool surely)
        {
            if (right - left < 80 || bottom - top < 50)
                return false;
            const int near = 60;
            if (x < left - near || x > right + near || y < top - near || y > bottom + near)
                return false;
            return surely
                || (Math.Min(Math.Abs(x - left), Math.Abs(x - right)) <= near && Math.Min(Math.Abs(y - top), Math.Abs(y - bottom)) <= near);
        }

        private static bool OnTaskbar(Point32 mouse) =>
            new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland" }.Any(name =>
            {
                for (var w = FindWindowEx(IntPtr.Zero, IntPtr.Zero, name, null); w != IntPtr.Zero; w = FindWindowEx(IntPtr.Zero, w, name, null))
                    if (IsWindowVisible(w) && GetWindowRect(w, out var r) && mouse.X >= r.Left && mouse.X < r.Right && mouse.Y >= r.Top && mouse.Y < r.Bottom)
                        return true;
                return false;
            });

        private MenuRow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Left = Top = -10000;
            Look.Dress(this);
            SetResourceReference(FontFamilyProperty, "RetarvisFont");

            _card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Child = _lines,
            };
            _card.SetResourceReference(Border.BackgroundProperty, "RetarvisSurface");
            _card.SetResourceReference(Border.BorderBrushProperty, "RetarvisLine");
            Content = _card;
            _card.MouseEnter += (_, _) => Open();
            // On the press: some menus close with it, and this row with them.
            PreviewMouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (_lines.Children.OfType<Border>().FirstOrDefault(l => l.IsMouseOver)?.Tag is string action)
                    Take(action);
                else
                    Open();
            };
            _menuGone.Tick += (_, _) =>
            {
                if (!IsWindowVisible(_menu))
                    Away();
            };
            SourceInitialized += (_, _) =>
            {
                var me = new WindowInteropHelper(this).Handle;
                SetWindowLong(me, -20, GetWindowLong(me, -20) | 0x08000000 | 0x80); // never active, not in Alt+Tab
                HwndSource.FromHwnd(me)?.AddHook(
                    (IntPtr _, int message, IntPtr _, IntPtr _, ref bool handled) =>
                    {
                        if (message != 0x21) // WM_MOUSEACTIVATE
                            return IntPtr.Zero;
                        handled = true;
                        return 3; // MA_NOACTIVATE: the menu and the selection stay as they are
                    }
                );
            };
        }

        private const int LineHeight = 32;

        private static readonly (string Action, string Label, string Glyph)[] Actions =
        [
            ("search", "Search", "\uE721"),
            ("ask", "Ask Retarvis", "\uE8F2"),
            ("summarize", "Summarize", "\uE8FD"),
            ("explain", "Explain", "\uE897"),
            ("translate", "Translate", "\uF2B7"),
            ("proofread", "Proofread", "\uE8FB"),
        ];

        private void Fill(params (string Action, string Label, string Glyph)[] lines)
        {
            _lines.Children.Clear();
            foreach (var (action, label, glyph) in lines)
            {
                var icon = new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 13,
                    Margin = new Thickness(11, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                icon.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisAccent");
                var text = new TextBlock
                {
                    Text = label,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                text.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisText");
                var line = new Border
                {
                    Height = LineHeight,
                    Background = Brushes.Transparent,
                    CornerRadius = new CornerRadius(5),
                    Tag = action.Length > 0 ? action : null,
                    Child = new DockPanel { Children = { icon, text } },
                };
                line.MouseEnter += (_, _) => line.SetResourceReference(Border.BackgroundProperty, "RetarvisHover");
                line.MouseLeave += (_, _) => line.Background = Brushes.Transparent;
                _lines.Children.Add(line);
            }
        }

        /// <summary>From one row to all there is to do, away from the menu it is beside.</summary>
        private void Open()
        {
            if (_lines.Children.Count > 1 || _lines.Children is [Border { Tag: string }])
                return;
            Fill(Actions);
            var height = (int)((Actions.Length * LineHeight + 2) * _scale);
            var (x, y, width, closed) = _closed;
            if (_above)
                y = Math.Max(_screenTop, y + closed - height);
            else if (y + height > _screenBottom)
                y = _screenBottom - height;
            SetWindowPos(new WindowInteropHelper(this).Handle, -1, x, y, width, height, 0x10);
        }

        private void Beside(IntPtr menu, Rect32 at, Point32 mouse)
        {
            if (_menu != IntPtr.Zero && _menu != menu && IsWindowVisible(_menu))
                return; // a submenu of the one it is beside
            if (!IsWindowVisible(menu))
                return;
            _menu = menu;
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(mouse.X, mouse.Y)).WorkingArea;
            var scale = GetDpiForWindow(menu) is var dpi and > 0 ? dpi / 96.0 : 1;
            var (x, y, width, height) = Place(
                (at.Left, at.Top, at.Right, at.Bottom),
                Margins(ClassOf(menu), scale),
                (screen.Left, screen.Top, screen.Right, screen.Bottom),
                scale
            );
            (_closed, _scale, _above) = ((x, y, width, height), scale, y < at.Top + (at.Bottom - at.Top) / 2);
            (_screenTop, _screenBottom) = (screen.Top, screen.Bottom);
            // Without Retarvis on this PC searching is all there is.
            if (RetarvisLink.CanAsk)
                Fill(("", "Retarvis", "\uE8F2"));
            else
                Fill(("search", RightClick.Name, "\uE721"));
            var me = new WindowInteropHelper(this).EnsureHandle();
            SetWindowPos(me, -1, x, y, width, height, 0x10); // to that screen first, so its scale is right
            Show();
            SetWindowPos(me, -1, x, y, width, height, 0x10);
            _menuGone.Start();
            ToolbarLogger.GetLogger("MenuRow").Info($"Beside {ClassOf(menu)} {at.Left},{at.Top} {at.Right},{at.Bottom}, mouse {mouse.X},{mouse.Y}, row {x},{y} {width}x{height}.");
        }

        /// <summary>See-through edge a menu's window has around it for its shadow: sides, top, bottom.</summary>
        private static (int Side, int Top, int Bottom) Margins(string name, double scale) =>
            name.StartsWith("Chrome_", StringComparison.Ordinal)
                ? ((int)(24 * scale), (int)(11 * scale), (int)(36 * scale))
                : (0, 0, 0);

        /// <summary>Under the menu and as wide; above it when there is no room below.</summary>
        public static (int X, int Y, int Width, int Height) Place(
            (int Left, int Top, int Right, int Bottom) menu,
            (int Side, int Top, int Bottom) margin,
            (int Left, int Top, int Right, int Bottom) screen,
            double scale
        )
        {
            var height = (int)((LineHeight + 2) * scale);
            var gap = (int)(4 * scale);
            var width = Math.Max((int)(190 * scale), menu.Right - menu.Left - 2 * margin.Side);
            var x = Math.Max(screen.Left, Math.Min(menu.Left + margin.Side, screen.Right - width));
            var y = menu.Bottom - margin.Bottom + gap;
            if (y + height > screen.Bottom)
                y = Math.Max(screen.Top, menu.Top + margin.Top - gap - height);
            return (x, y, width, height);
        }

        private void Away()
        {
            _menuGone.Stop();
            _menu = IntPtr.Zero;
            Hide();
        }

        private async void Take(string action)
        {
            var menu = _menu;
            _menuGone.Stop();
            Hide();
            try
            {
                // The menu has the keyboard until it closes.
                for (var i = 0; i < 2 && IsWindowVisible(menu); i++)
                {
                    Press(0x1B);
                    await Until(() => !IsWindowVisible(menu), 400);
                }

                var text = IsWindowVisible(menu) ? "" : await CopyAsync();
                ToolbarLogger.GetLogger("MenuRow").Info($"Taken for {action}: {text.Length} characters, menu closed: {!IsWindowVisible(menu)}.");
                if (action == "search")
                    RightClick.Open(text);
                else if (text.Trim().Length > 0)
                    Shell.Report(RetarvisLink.SendTextAsync(action, text.Trim()));
            }
            catch (Exception e) when (e is ExternalException or IOException or InvalidOperationException)
            {
                ToolbarLogger.GetLogger("MenuRow").Error(e, "Could not take the selected text.");
            }
            finally
            {
                _menu = IntPtr.Zero;
            }
        }

        /// <summary>The selected text, with the clipboard put back after.</summary>
        private static async Task<string> CopyAsync()
        {
            var kept = Keep();
            var before = GetClipboardSequenceNumber();
            Press(0x11, 0x2D); // Ctrl+Insert copies everywhere; Ctrl+C would stop what runs in a terminal
            if (!await Until(() => GetClipboardSequenceNumber() != before, 600))
                return "";
            await Task.Delay(60); // programs put several formats there one after another
            var text = "";
            for (var i = 0; i < 5; i++)
            {
                try
                {
                    text = Clipboard.ContainsText() ? Clipboard.GetText()
                        : Clipboard.ContainsFileDropList() ? Clipboard.GetFileDropList()[0] ?? ""
                        : "";
                    if (kept != null)
                        Clipboard.SetDataObject(kept, true);
                    break;
                }
                catch (ExternalException)
                {
                    await Task.Delay(50); // another program is looking at the clipboard
                }
            }

            return text;
        }

        private static DataObject? Keep()
        {
            try
            {
                if (Clipboard.GetDataObject() is not { } now)
                    return null;
                var kept = new DataObject();
                foreach (var format in now.GetFormats(false))
                {
                    try
                    {
                        if (now.GetData(format, false) is { } data)
                            kept.SetData(format, data, false);
                    }
                    catch (Exception e) when (e is ExternalException or OutOfMemoryException or NotSupportedException or IOException)
                    {
                        // one format less
                    }
                }

                if (kept.GetFormats(false).Length == 0)
                    return null;
                // It is there already: not once more in Windows' clipboard history.
                kept.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]), false);
                return kept;
            }
            catch (ExternalException)
            {
                return null;
            }
        }

        private static async Task<bool> Until(Func<bool> done, int milliseconds)
        {
            for (var end = Environment.TickCount64 + milliseconds; Environment.TickCount64 < end; await Task.Delay(15))
                if (done())
                    return true;
            return done();
        }

        private static void Press(params ushort[] keys)
        {
            var all = new List<Input>();
            foreach (var up in new[] { false, true })
            foreach (var key in up ? keys.Reverse() : keys)
                all.Add(new Input { Type = 1, Key = key, Flags = (up ? 2u : 0) | (key == 0x2D ? 1u : 0) });
            _ = SendInput((uint)all.Count, all.ToArray(), Marshal.SizeOf<Input>());
        }

        private static string ClassOf(IntPtr window)
        {
            var name = new StringBuilder(128);
            _ = GetClassName(window, name, name.Capacity);
            return name.ToString();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect32
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point32
        {
            public int X, Y;
        }

        // INPUT with its keyboard part, on 64-bit Windows.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        private struct Input
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public ushort Key;
            [FieldOffset(12)] public uint Flags;
        }

        private delegate void EventProc(IntPtr hook, uint what, IntPtr window, int part, int child, uint thread, uint time);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, EventProc call, uint process, uint thread, uint flags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string? title);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Rect32 rect);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out Point32 at);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count, Input[] inputs, int size);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr window, int index, int value);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
