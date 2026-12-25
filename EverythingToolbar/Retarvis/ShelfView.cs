using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EverythingToolbar.Retarvis
{
    /// <summary>A row of game covers. The picked one is ringed and named in the row's own line below.</summary>
    internal sealed class ShelfView : StackPanel
    {
        private const double CoverWidth = 80,
            CoverHeight = 120,
            Gap = 11;

        private readonly StackPanel _covers = new() { Orientation = Orientation.Horizontal };
        private readonly TextBlock _name = new()
        {
            FontSize = 13.5,
            Margin = new Thickness(3, 6, 0, 4),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        private RowInfo? _info;
        private bool _picked;

        public ShelfView()
        {
            Margin = new Thickness(9, 2, 9, 4);
            _name.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisText");
            Children.Add(_covers);
            Children.Add(_name);
            MouseEnter += (_, _) => Paint(_picked);
            MouseLeave += (_, _) => Paint(_picked);
        }

        public void Fill(RowInfo info)
        {
            _info = info;
            _covers.Children.Clear();
            for (var i = 0; i < info.Games.Count; i++)
                _covers.Children.Add(Cover(info.Games[i], i));
            Paint(_picked);
        }

        public void Clear()
        {
            _info = null;
            _covers.Children.Clear();
        }

        /// <summary>*picked*: this shelf is the selected row.</summary>
        public void Paint(bool picked)
        {
            _picked = picked;
            if (_info == null)
                return;
            for (var i = 0; i < _covers.Children.Count; i++)
            {
                var ring = (Border)_covers.Children[i];
                if ((picked || IsMouseOver) && i == _info.At)
                    ring.SetResourceReference(Border.BorderBrushProperty, "RetarvisAccent");
                else
                    ring.BorderBrush = Brushes.Transparent;
            }

            _name.Text = (picked || IsMouseOver) && _info.Games.Count > 0 ? _info.Games[_info.At].Name : " ";
        }

        /// <summary>The cover under the mouse becomes the picked one. False when it isn't over one.</summary>
        public bool PickAt(DependencyObject source)
        {
            for (var at = source; at != null && at != this; at = VisualTreeHelper.GetParent(at))
                if (at is Border { Tag: int index })
                {
                    _info?.Pick(index);
                    return true;
                }

            return false;
        }

        private Border Cover(AppEntry game, int index)
        {
            // Its title shows until the picture is there, and stays when there is none.
            var title = new TextBlock
            {
                Text = game.Name,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6),
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisMuted");
            var picture = new Border { CornerRadius = new CornerRadius(5) };
            var card = new Border
            {
                CornerRadius = new CornerRadius(5),
                Child = new Grid { Children = { title, picture } },
            };
            card.SetResourceReference(Border.BackgroundProperty, "RetarvisRaised");
            var ring = new Border
            {
                Width = CoverWidth + 6,
                Height = CoverHeight + 6,
                Padding = new Thickness(1),
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, Gap - 6, 0),
                Background = Brushes.Transparent,
                Child = card,
                Tag = index,
                ToolTip = game.Name,
                Cursor = Cursors.Hand,
            };
            AutomationProperties.SetName(ring, game.Name);
            ring.MouseEnter += (_, _) => _info?.Pick(index);
            LoadPicture(game.Game, picture);
            return ring;
        }

        private static async void LoadPicture(string id, Border into)
        {
            if (await Games.CoverAsync(id) is not { } cover)
                return;
            var brush = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            into.Background = brush;
        }
    }
}
