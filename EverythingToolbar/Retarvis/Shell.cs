using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using CommunityToolkit.Mvvm.DependencyInjection;
using EverythingToolbar.Controls;
using EverythingToolbar.Converters;
using EverythingToolbar.Core.Data;

namespace EverythingToolbar.Retarvis
{
    /// <summary>
    /// Turns upstream's search window into design E: a rounded card in the middle of the screen, the orb and the
    /// search text on top, the results below, as tall as they need. It rearranges upstream's own controls, so what
    /// they gain in an update is gained here.
    /// </summary>
    internal sealed class Shell
    {
        private const double Shadow = 28;
        private const string Prompt = "Search or ask, / for filters";

        private static Shell? _shown;

        private readonly SearchWindow _window;
        private readonly SearchSession _session = Ioc.Default.GetRequiredService<SearchSession>();
        private readonly SearchState _state = Ioc.Default.GetRequiredService<SearchState>();
        private readonly ISettings _settings = Ioc.Default.GetRequiredService<ISettings>();
        private readonly Grid _content;
        private readonly Grid _results;
        private readonly TextBox _box;
        private readonly ListView _list;
        private readonly FrameworkElement _filters;
        private readonly FilterBar _bar;
        private readonly ChatView _chat;
        private readonly TextBlock _hint = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        private string _termBeforeChat = "";
        private RowInfo? _hinted;
        private EventHandler? _appearing;

        /// <summary>Our rows take the place of upstream's standard template; its other views can still be chosen.</summary>
        public static bool UsesOurRows => Ioc.Default.GetRequiredService<ISettings>().ItemTemplate == "Normal";

        // Class handlers run before upstream's own, which would take Esc and Enter first.
        static Shell() =>
            EventManager.RegisterClassHandler(
                typeof(SearchWindow),
                UIElement.PreviewKeyDownEvent,
                new KeyEventHandler((_, e) => _shown?.OnKey(e))
            );

        public static void Attach(SearchWindow window, Grid content, Grid results) =>
            _shown = new Shell(window, content, results);

        private Shell(SearchWindow window, Grid content, Grid results)
        {
            _window = window;
            _content = content;
            _results = results;
            _box = window.SearchBox.TextBox;
            _list = window.SearchResultsView.SearchResultsListView;
            _filters = (FrameworkElement)window.FilterSelector.Parent;
            _bar = new FilterBar(_state);
            _chat = new ChatView(CloseChat, id => Finish(RetarvisLink.OpenChatAsync(id)));

            Look.MatchLightOrDark();
            MakeCard();
            MakeHeader();
            MakeResults();

            _window.PreviewMouseLeftButtonUp += OnClick;
            _window.Showing += (_, _) => OnShowing();
            _window.Hidden += (_, _) => CloseChat();
            _window.SourceInitialized += (_, _) => { Cloak(true); NoFrame(); };
            _window.Hiding += (_, _) => Disappear();
            _session.PropertyChanged += OnSessionChanged;
            _settings.PropertyChanged += OnSettingsChanged;
            Look.Changed += Redraw;
        }

        private void MakeCard()
        {
            _window.WindowStyle = WindowStyle.None;
            _window.AllowsTransparency = true;
            _window.IsAcrylicEnabled = false;
            _window.ShowAccentBorder = false;
            _window.SetResourceReference(Control.FontFamilyProperty, "RetarvisFont");
            TextOptions.SetTextFormattingMode(_window, TextFormattingMode.Ideal);
            WindowChrome.SetWindowChrome(
                _window,
                new WindowChrome
                {
                    GlassFrameThickness = new Thickness(0),
                    CaptionHeight = 0,
                    CornerRadius = new CornerRadius(0),
                    ResizeBorderThickness = new Thickness(Shadow + 3),
                }
            );

            var upstream = (Border)_window.Content;
            _window.Content = null;
            upstream.Margin = new Thickness(0, 0, 0, 12);

            // The shadow is a card of its own underneath: an effect on the content would redraw it with every key.
            var shadow = new Border
            {
                Effect = new DropShadowEffect
                {
                    BlurRadius = 26,
                    ShadowDepth = 6,
                    Direction = 270,
                    Opacity = 0.32,
                },
            };
            shadow.SetResourceReference(Border.BackgroundProperty, "RetarvisSurface");
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                Child = upstream,
            };
            card.SetResourceReference(Border.BackgroundProperty, "RetarvisSurface");
            card.SetResourceReference(Border.CornerRadiusProperty, "RetarvisCardRadius");
            shadow.SetResourceReference(Border.CornerRadiusProperty, "RetarvisCardRadius");
            card.SetResourceReference(Border.BorderBrushProperty, "RetarvisLine");
            _window.Content = new Grid
            {
                Margin = new Thickness(Shadow),
                Opacity = 0,
                VerticalAlignment = VerticalAlignment.Top,
                Children = { shadow, card },
            };
        }

        private void MakeHeader()
        {
            _window.SearchBox.Height = 44;
            _box.FontSize = 20;
            _box.Tag = Prompt;
            // Upstream greys the text whenever the box isn't focused.
            _box.SetResourceReference(Control.ForegroundProperty, "RetarvisText");

            var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
            line.SetResourceReference(Border.BackgroundProperty, "RetarvisLine");
            var orb = new Orb(() => Finish(RetarvisLink.ListenAsync()))
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(20, 2, 0, 0),
            };

            _hint.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisMuted");
            var mic = new Button { Content = "\uE720", ToolTip = "Talk to Retarvis", Margin = new Thickness(10, 0, 0, 0) };
            mic.SetResourceReference(FrameworkElement.StyleProperty, "RetarvisIconButton");
            mic.Click += (_, _) => Finish(RetarvisLink.ListenAsync());
            var right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 20, 0),
                Children = { _hint, mic },
            };

            var pattern = new Border
            {
                OpacityMask = new LinearGradientBrush(Colors.Black, Colors.Transparent, 90),
            };
            pattern.SetResourceReference(Border.BackgroundProperty, "RetarvisPattern");
            pattern.SetResourceReference(FrameworkElement.MarginProperty, "RetarvisPatternMargin");

            var header = new Grid { Children = { pattern, line, orb, right } };
            header.SetResourceReference(Grid.RowProperty, "SearchBoxGridRow");
            // Gone with the search box, when that sits in the taskbar instead.
            header.SetBinding(
                UIElement.VisibilityProperty,
                new Binding(nameof(UIElement.Visibility)) { Source = _window.SearchBox }
            );
            _content.Children.Insert(0, header);
        }

        private void MakeResults()
        {
            _results.Margin = new Thickness(0, 2, 0, 0);
            _chat.SetResourceReference(Grid.RowProperty, "SearchResultsViewGridRow");
            _content.Children.Add(_chat);
            UseRows();
            // Ours takes several at once; upstream's keeps the chosen one in step behind it.
            _window.FilterSelector.Content = _bar;
            _window.FilterSelector.OpacityMask = null;
            foreach (UIElement part in ((Grid)_filters).Children)
                part.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            var menu = (ContextMenu)_window.SearchResultsView.Resources["ListViewItemContextMenu"];
            var ask = new MenuItem { Header = "Ask Retarvis about this", Icon = "\uE8F2" };
            ask.Click += (_, _) =>
            {
                if (_session.SelectedResult is { } row && !RetarvisClient.IsPseudo(row.FullPathAndFileName))
                    Finish(RetarvisLink.AttachAsync(row.FullPathAndFileName));
            };
            menu.Items.Insert(1, ask);
            menu.Opened += (_, _) =>
                ask.Visibility = RetarvisLink.CanAsk ? Visibility.Visible : Visibility.Collapsed;
            // The menu is about files.
            _list.ContextMenuOpening += (_, e) =>
            {
                if (_session.SelectedResult is not { } row || !RetarvisClient.IsPseudo(row.FullPathAndFileName))
                    return;
                e.Handled = true;
                if (RetarvisClient.InfoFor(row) is { Kind: RowKind.Chat } chat)
                    ChatMenu(chat).IsOpen = true;
            };
        }

        /// <summary>Right-click on a chat.</summary>
        private ContextMenu ChatMenu(RowInfo chat)
        {
            MenuItem Item(string name, string icon, Action act)
            {
                var item = new MenuItem { Header = name, Icon = icon };
                item.Click += (_, e) =>
                {
                    e.Handled = true; // a click in the menu under Delete is not one on Delete
                    act();
                };
                return item;
            }

            var menu = new ContextMenu { PlacementTarget = _list };
            menu.Items.Add(Item("Open in Retarvis", "\uE8A7", () => Finish(RetarvisLink.OpenChatAsync(chat.Id))));
            if (!RetarvisLink.EditsChats)
                return menu;
            menu.Items.Add(Item("Hide", "\uE738", () => Change(RetarvisLink.HideChatAsync(chat.Id), "Not hidden")));
            var delete = new MenuItem { Header = "Delete", Icon = "\uE74D" };
            // The second click is the "are you sure": a message box would close the search window.
            delete.Items.Add(Item("Delete for good", "\uE74D", () => Change(RetarvisLink.DeleteChatAsync(chat.Id), "Not deleted")));
            menu.Items.Add(delete);
            return menu;
        }

        private async void Change(Task<bool> changing, string failed)
        {
            if (await changing)
                _session.Start(); // the list without it
            else
                Report(changing, failed);
        }

        private void UseRows()
        {
            if (UsesOurRows)
                _list.ItemTemplate = (DataTemplate)_window.FindResource("RetarvisRow");
            else
                _list.SetBinding(
                    ItemsControl.ItemTemplateProperty,
                    new Binding(nameof(ISettings.ItemTemplate))
                    {
                        Source = _settings,
                        Converter = new ItemTemplateConverter(),
                    }
                );
            Look.Highlight(UsesOurRows);
        }

        // Labels in capitals and the picked row's shape are set when a row is made.
        private void Redraw()
        {
            _list.Items.Refresh();
            _bar.Fill();
        }

        private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ISettings.ItemTemplate))
                UseRows();
        }

        private void OnShowing()
        {
            AppCatalog.Refresh();
            Appear();
        }

        // The card grows the last few percent into place while it fades in: most of the way in the first frames, then
        // it settles. Windows shows a see-through window's last picture until there is a new one, so the card leaves an
        // empty one behind when it closes, and the window stays cloaked for the first frame.
        private void Appear()
        {
            const double grow = 200;
            const double fade = 110;
            var card = (FrameworkElement)_window.Content;
            var moves = SystemParameters.ClientAreaAnimation;
            var scale = new ScaleTransform();
            var slide = new TranslateTransform();
            card.RenderTransformOrigin = new Point(0.5, 0.3);
            card.RenderTransform = new TransformGroup { Children = { scale, slide } };

            StopAppearing();
            var at = 0.0;
            var last = TimeSpan.Zero;
            var frames = 0;
            _appearing = (_, e) =>
            {
                var now = ((RenderingEventArgs)e).RenderingTime;
                if (now == last)
                    return;
                var first = last == TimeSpan.Zero;
                // A slow frame, as the first one is, makes it longer instead of skipping its start.
                at = moves ? at + (first ? 16 : Math.Min((now - last).TotalMilliseconds, 20)) : grow;
                last = now;
                var rest = Math.Pow(1 - Math.Min(at / grow, 1), 4);
                scale.ScaleX = scale.ScaleY = 1 - 0.035 * rest;
                slide.Y = 6 * rest;
                card.Opacity = Math.Min(at / fade, 1);
                if (++frames == 2)
                {
                    Cloak(false);
                    // Asked for before the window could be seen; make sure it has the keyboard.
                    if (_window.ShowActivated && !_window.IsActive)
                        NativeMethods.ForciblySetForegroundWindow(new WindowInteropHelper(_window).Handle);
                }

                if (at < grow || frames < 2)
                    return;
                StopAppearing();
                _ = Refresh(); // not before: filling the list would hold up the frames
            };
            CompositionTarget.Rendering += _appearing;
        }

        /// <summary>Finishes closing when the empty picture has been shown; until then the window is only cloaked.</summary>
        public static void OnceEmpty(Action hide)
        {
            if (_shown == null)
                return;
            var frames = 0;
            var last = TimeSpan.Zero;
            _shown.StopAppearing();
            _shown._appearing = (_, e) =>
            {
                var now = ((RenderingEventArgs)e).RenderingTime;
                if (now == last || ++frames < 4)
                {
                    last = now;
                    return;
                }

                _shown.StopAppearing(); // opening it again before this does the same
                hide();
            };
            CompositionTarget.Rendering += _shown._appearing;
        }

        private void Disappear()
        {
            _bar.IsOpen = false;
            StopAppearing();
            Cloak(true);
            ((UIElement)_window.Content).Opacity = 0;
        }

        private void StopAppearing()
        {
            CompositionTarget.Rendering -= _appearing;
            _appearing = null;
        }

        /// <summary>A cloaked window is there for Windows and takes keys, but isn't on the screen.</summary>
        private void Cloak(bool on)
        {
            var value = on ? 1 : 0;
            _ = DwmSetWindowAttribute(new WindowInteropHelper(_window).Handle, 13, ref value, sizeof(int));
        }

        // Upstream asks Windows 11 for rounded corners, which come with a line around the window. Ours is larger than
        // the card, for its shadow, so that line showed as a box around it. Runs after upstream's own handler.
        private void NoFrame()
        {
            if (Environment.OSVersion.Version.Build < 22000)
                return;
            var window = new WindowInteropHelper(_window).Handle;
            var square = 1; // DWMWCP_DONOTROUND
            var none = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
            var corner = DwmSetWindowAttribute(window, 33, ref square, sizeof(int));
            var border = DwmSetWindowAttribute(window, 34, ref none, sizeof(int));
            ToolbarLogger.GetLogger<Shell>().Info($"No window frame: corners 0x{corner:X8}, border 0x{border:X8}");
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        // The list was filled when the window last closed: ask again for what may have changed since.
        private async Task Refresh()
        {
            await RetarvisLink.CheckAsync(force: true);
            if (_window.IsVisible && _state.SearchTerm.Length == 0)
                _session.Start();
        }

        private bool ChatShows => _chat.Visibility == Visibility.Visible;

        private void OnKey(KeyEventArgs e)
        {
            if (e.Key == Key.Escape && _bar.IsOpen)
            {
                _bar.IsOpen = false;
                e.Handled = true;
                return;
            }

            if (ChatShows)
            {
                switch (e.Key)
                {
                    case Key.Escape:
                        CloseChat();
                        break;
                    case Key.Enter when _box.Text.Trim().Length > 0:
                        Finish(RetarvisLink.SayAsync(_box.Text.Trim(), _chat.Id));
                        break;
                    case Key.Enter:
                        Finish(RetarvisLink.OpenChatAsync(_chat.Id));
                        break;
                    case Key.Up
                    or Key.Down
                    or Key.PageUp
                    or Key.PageDown:
                        _chat.Scroll(e.Key);
                        break;
                    case Key.Tab:
                        break;
                    default:
                        return;
                }

                e.Handled = true;
                return;
            }

            if (Keyboard.Modifiers != ModifierKeys.None)
                return;
            var row = _session.SelectedResult;
            e.Handled = e.Key switch
            {
                Key.Enter => OpenChat(row) || UseFilter(row),
                // Tab goes through the filters above; while one is being typed it finishes it.
                Key.Tab => UseFilter(row),
                Key.Left => Browse(row, -1),
                Key.Right => Browse(row, 1),
                _ => false,
            };
        }

        private void OnClick(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is not DependencyObject source || Above<RowView>(source) is not { } view)
                return;
            var row = view.DataContext as SearchResult;
            if (view.IsHeading(source) || !view.PickAt(source) || OpenChat(row) || UseFilter(row))
                e.Handled = true;
        }

        /// <summary>Along a shelf of games, once the text has no more letters that way.</summary>
        private bool Browse(SearchResult? row, int by)
        {
            if (row == null || RetarvisClient.InfoFor(row) is not { Kind: RowKind.Shelf } shelf)
                return false;
            if (_box.IsKeyboardFocused && (_box.SelectionLength > 0 || _box.CaretIndex < _box.Text.Length))
                return false;
            if (shelf.At + by < 0 || shelf.At + by >= shelf.Games.Count)
                return by > 0; // past the first one, Left is the text's again
            shelf.Pick(shelf.At + by);
            return true;
        }

        /// <summary>Puts a filter picked from the list into the text, ready for the rest.</summary>
        private bool UseFilter(SearchResult? row)
        {
            if (row == null || RetarvisClient.InfoFor(row) is not { Kind: RowKind.Filter } info)
                return false;
            var typed = _state.SearchTerm;
            _box.Text = typed[..(typed.LastIndexOf('/') is var at and >= 0 ? at : typed.Length)] + info.Text + " ";
            _box.CaretIndex = _box.Text.Length;
            _box.Focus();
            return true;
        }

        private static T? Above<T>(DependencyObject? from)
            where T : DependencyObject
        {
            while (from != null && from is not T)
                from = from is Visual ? VisualTreeHelper.GetParent(from) : LogicalTreeHelper.GetParent(from);
            return from as T;
        }

        private bool OpenChat(SearchResult? row)
        {
            if (row == null || RetarvisClient.InfoFor(row) is not { Kind: RowKind.Chat } info)
                return false;
            _termBeforeChat = _state.SearchTerm;
            _results.Visibility = _filters.Visibility = Visibility.Collapsed;
            _chat.Show(info.Id, info.Text);
            _box.Tag = "Reply";
            _box.Text = "";
            _box.Focus();
            ShowHint();
            return true;
        }

        private void CloseChat()
        {
            if (!ChatShows)
                return;
            _chat.Visibility = Visibility.Collapsed;
            _results.Visibility = _filters.Visibility = Visibility.Visible;
            _box.Tag = Prompt;
            _box.Text = _termBeforeChat;
            _box.CaretIndex = _box.Text.Length;
            _box.Focus();
            ShowHint();
        }

        private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SearchSession.SelectedResult))
                ShowHint();
        }

        private void OnAnswer() => _window.Dispatcher.BeginInvoke(ShowHint);

        private void ShowHint()
        {
            var row = _session.SelectedResult;
            if (_hinted != null)
                _hinted.Changed -= OnAnswer;
            _hinted = row == null ? null : RetarvisClient.InfoFor(row);
            if (_hinted is { Kind: RowKind.Answer })
                _hinted.Changed += OnAnswer;
            else
                _hinted = null;
            if (_hinted is { Gone: true } && _session.SelectedIndex >= 0)
            {
                _session.SelectedIndex++; // no answer came: on to the row that asks Retarvis
                return;
            }

            _hint.Text =
                ChatShows ? "Enter to send"
                : row == null ? ""
                : RetarvisClient.InfoFor(row).Kind switch
                {
                    RowKind.Ask => "Enter to ask",
                    RowKind.Chat => "Enter to read",
                    RowKind.Answer => RetarvisClient.InfoFor(row).Answered ? "Enter to copy" : "Enter to ask",
                    RowKind.Shelf => "Enter to play",
                    RowKind.Filter => "Enter to use",
                    _ => "Enter to open",
                };
        }

        private void Finish(Task<bool> sending)
        {
            CloseChat();
            Ioc.Default.GetRequiredService<SearchWindowController>().Hide();
            Report(sending);
        }

        /// <summary>Opens the window with this in the search box, or puts it there when the window is open.</summary>
        public static void Open(string text)
        {
            Ioc.Default.GetRequiredService<SearchWindowController>().ShowStandalone();
            if (_shown is not { } shell)
                return;
            shell.CloseChat();
            shell._box.Text = text;
            shell._box.CaretIndex = text.Length;
        }

        /// <summary>Says so when Retarvis didn't take it; otherwise Retarvis's own window shows the rest.</summary>
        public static async void Report(Task<bool> sending, string title = "Not sent")
        {
            if (await sending)
                return;
            await FluentMessageBox
                .CreateError("Retarvis is closed or still answering. Try again in a moment.", title)
                .ShowDialogAsync();
        }

        /// <summary>Middle of the screen, above centre, in physical pixels.</summary>
        public static System.Drawing.Point Place(System.Drawing.Rectangle area, int width, double pixelsPerDip) =>
            new(
                area.Left + (area.Width - width) / 2,
                area.Top + Math.Max(0, (int)(area.Height * 0.14 - Shadow * pixelsPerDip))
            );
    }
}
