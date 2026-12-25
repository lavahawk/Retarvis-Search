using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using EverythingToolbar.Behaviors;
using EverythingToolbar.Core.Data;

namespace EverythingToolbar.Retarvis
{
    /// <summary>One result: its section's heading when it is the first, then icon, name, detail and time.</summary>
    public sealed class RowView : StackPanel
    {
        private static readonly DependencyProperty IsPickedProperty = DependencyProperty.Register(
            "IsPicked",
            typeof(bool),
            typeof(RowView),
            new PropertyMetadata(false, (d, _) => ((RowView)d).Paint())
        );

        private readonly TextBlock _header = new() { Margin = new Thickness(12, 12, 12, 6), FontSize = 12.5 };
        private readonly Border _card = new() { Padding = new Thickness(11, 0, 11, 0), BorderThickness = new Thickness(1), Height = 42 };
        private readonly Border _bar = new() { Width = 3, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Image _icon = new() { Width = 18, Height = 18 };
        private readonly TextBlock _glyph = new()
        {
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        private readonly TextBlock _name = new() { FontSize = 14.5, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _detail = new()
        {
            FontSize = 13.5,
            Margin = new Thickness(12, 1, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        private readonly TextBlock _right = new() { FontSize = 12.5, Margin = new Thickness(16, 0, 0, 0) };
        private readonly Grid _row;
        private readonly TextBlock _loading = new() { Text = "Looking it up\u2026", FontSize = 14.5 };
        private ShelfView? _shelf;
        private RowInfo? _info;

        public RowView()
        {
            foreach (var t in new[] { _name, _detail, _right, _loading })
                t.VerticalAlignment = VerticalAlignment.Center;
            _header.FontWeight = FontWeights.SemiBold;
            _header.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisMuted");
            _glyph.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisMuted");
            _name.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisText");
            _detail.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisMuted");
            _right.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisMuted");

            var texts = new NameFirstPanel { Children = { _name, _loading, _detail } };
            var icon = new Grid { Width = 18, Margin = new Thickness(0, 0, 12, 0), Children = { _icon, _glyph } };
            var line = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(icon, Dock.Left);
            DockPanel.SetDock(_right, Dock.Right);
            line.Children.Add(icon);
            line.Children.Add(_right);
            line.Children.Add(texts);
            _card.Child = line;
            Children.Add(_header);
            _card.SetResourceReference(Border.CornerRadiusProperty, "ListViewItemCornerRadius");
            _bar.SetResourceReference(Border.BackgroundProperty, "RetarvisAccent");
            _loading.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisMuted");
            _loading.Visibility = Visibility.Collapsed;
            Children.Add(_row = new Grid { Children = { _card, _bar } });

            var item = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListViewItem), 1);
            SetBinding(IsPickedProperty, new Binding(nameof(ListViewItem.IsSelected)) { RelativeSource = item });
            _card.Background = Brushes.Transparent;
            _card.MouseEnter += (_, _) => Paint();
            _card.MouseLeave += (_, _) => Paint();
            Paint();
            DataContextChanged += (_, e) => Fill(e.NewValue as SearchResult);
        }

        /// <summary>Headings are part of the row they stand above, but not clickable as it.</summary>
        public bool IsHeading(object source) => ReferenceEquals(source, _header);

        private void Paint()
        {
            var picked = (bool)GetValue(IsPickedProperty);
            _shelf?.Paint(picked);
            _bar.Visibility = picked && Look.Picked == "bar" ? Visibility.Visible : Visibility.Hidden;
            if (picked && Look.Picked == "outline")
                _card.SetResourceReference(Border.BorderBrushProperty, "RetarvisAccent");
            else
                _card.BorderBrush = Brushes.Transparent;
            if (picked && Look.Picked != "outline")
                _card.SetResourceReference(Border.BackgroundProperty, "RetarvisPicked");
            else if (_card.IsMouseOver)
                _card.SetResourceReference(Border.BackgroundProperty, "RetarvisHover");
            else
                _card.Background = Brushes.Transparent;
        }

        /// <summary>The game under the mouse becomes the shelf's picked one. True when the click may open it.</summary>
        public bool PickAt(DependencyObject source) =>
            _info?.Kind != RowKind.Shelf || _shelf is { } shelf && shelf.PickAt(source);

        private void OnChanged() => Dispatcher.BeginInvoke(() =>
        {
            if (_info?.Kind == RowKind.Shelf)
                Paint();
            else
                Fill(DataContext as SearchResult);
        });

        private void Fill(SearchResult? row)
        {
            if (_info != null)
                _info.Changed -= OnChanged;
            _info = null;
            _shelf?.Clear();
            if (_shelf != null)
                _shelf.Visibility = Visibility.Collapsed;
            _row.Visibility = Visibility.Visible;
            _loading.Visibility = Visibility.Collapsed;
            _name.TextWrapping = TextWrapping.NoWrap;
            _name.FontSize = 14.5;
            _name.FontWeight = FontWeights.Normal;
            _card.Height = 42;
            _card.MinHeight = 0;
            if (row == null)
            {
                _header.Visibility = Visibility.Collapsed;
                _name.Text = _detail.Text = _right.Text = _glyph.Text = "";
                ResultIcon.SetResult(_icon, null);
                _icon.Source = null;
                return;
            }

            var info = RetarvisClient.InfoFor(row);
            _header.Text = Caps.Of(info.Header);
            _header.Visibility = info.Header.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (info.Kind is RowKind.Answer or RowKind.Shelf)
            {
                _info = info;
                info.Changed += OnChanged;
            }

            if (info.Kind == RowKind.Shelf)
            {
                if (_shelf == null)
                    Children.Add(_shelf = new ShelfView());
                _shelf.Visibility = Visibility.Visible;
                _row.Visibility = Visibility.Collapsed;
                ResultIcon.SetResult(_icon, null);
                _shelf.Fill(info);
                Paint();
                return;
            }

            if (info.Kind == RowKind.Answer)
            {
                if (info.Gone)
                    _header.Visibility = _row.Visibility = Visibility.Collapsed;
                _loading.Visibility = info.Answered ? Visibility.Collapsed : Visibility.Visible;
                _name.Text = info.Text;
                _name.TextWrapping = TextWrapping.Wrap;
                _name.FontSize = info.Text.Length > 40 ? 15.5 : 19;
                _name.FontWeight = FontWeights.SemiBold;
                _detail.Text = "";
                _right.Text = info.Source;
                _glyph.Text = "\uE946";
                _icon.Visibility = Visibility.Hidden;
                ResultIcon.SetResult(_icon, null);
                _card.Height = double.NaN;
                _card.MinHeight = 50;
                _name.Margin = new Thickness(0, 9, 0, 9);
                return;
            }

            _name.Margin = new Thickness(0);
            Write(_name, row.HighlightedFileName);
            _glyph.Text =
                info.Kind == RowKind.Filter ? (row.FullPathAndFileName.EndsWith(':') ? "\uEDA2" : "\uE71C") :
                info.Kind == RowKind.Ask ? "\uE8F2"
                : info.Kind == RowKind.Chat ? "\uE8BD"
                : row.FullPathAndFileName.StartsWith("ms-settings:", StringComparison.Ordinal) ? "\uE713"
                : "";
            _icon.Visibility = _glyph.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            ResultIcon.SetResult(_icon, _glyph.Text.Length == 0 ? row : null);

            if (info.Kind == RowKind.File)
            {
                _detail.Text = ShortPath(row.Path);
                _right.Text = Ago(row);
                _detail.ToolTip = row.Path;
            }
            else
            {
                Write(_detail, info.Detail);
                _right.Text = info.Right;
                _detail.ToolTip = null;
            }
        }

        private static void Write(TextBlock block, string marked)
        {
            block.Inlines.Clear();
            var parts = marked.Split('*');
            for (var i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0)
                    continue;
                var run = new Run(parts[i]);
                if (i % 2 == 1)
                {
                    run.FontWeight = FontWeights.SemiBold;
                    run.SetResourceReference(TextElement.ForegroundProperty, "RetarvisAccent");
                }

                block.Inlines.Add(run);
            }
        }

        /// <summary>The last two folders say where a file is; the whole path is in the tooltip.</summary>
        public static string ShortPath(string path)
        {
            var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length <= 3 ? path : "…\\" + parts[^2] + "\\" + parts[^1];
        }

        private static string Ago(SearchResult row)
        {
            var ticks = ((long)row.DateModified.dwHighDateTime << 32) | (uint)row.DateModified.dwLowDateTime;
            if (ticks <= 0 || ticks > DateTime.MaxValue.ToFileTimeUtc())
                return "";
            return Ago(DateTime.FromFileTimeUtc(ticks), DateTime.UtcNow);
        }

        public static string Ago(DateTime then, DateTime now)
        {
            var s = (now - then).TotalSeconds;
            return s < 60 ? "now"
                : s < 3600 ? $"{(int)(s / 60)}m"
                : s < 86400 ? $"{(int)(s / 3600)}h"
                : s < 86400 * 30 ? $"{(int)(s / 86400)}d"
                : then.ToLocalTime().ToString(then.Year == now.Year ? "MMM d" : "MMM yyyy");
        }

        /// <summary>The name takes what it needs and the detail gets the rest of the line.</summary>
        private sealed class NameFirstPanel : Panel
        {
            protected override Size MeasureOverride(Size available)
            {
                double left = available.Width,
                    width = 0,
                    height = 0;
                foreach (UIElement child in InternalChildren)
                {
                    child.Measure(new Size(Math.Max(0, left), available.Height));
                    left -= child.DesiredSize.Width;
                    width += child.DesiredSize.Width;
                    height = Math.Max(height, child.DesiredSize.Height);
                }

                return new Size(double.IsInfinity(available.Width) ? width : Math.Min(width, available.Width), height);
            }

            protected override Size ArrangeOverride(Size final)
            {
                double x = 0;
                foreach (UIElement child in InternalChildren)
                {
                    var w = Math.Min(child.DesiredSize.Width, Math.Max(0, final.Width - x));
                    child.Arrange(new Rect(x, 0, w, final.Height));
                    x += w;
                }

                return final;
            }
        }
    }
}
