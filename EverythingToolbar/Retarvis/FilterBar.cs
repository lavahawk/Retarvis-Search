using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using CommunityToolkit.Mvvm.DependencyInjection;
using EverythingToolbar.Core.Data;

namespace EverythingToolbar.Retarvis
{
    /// <summary>Several filters at once: what any of them lets through.</summary>
    public sealed class Mixed : Filter
    {
        private const string Plus = " + ";

        public IReadOnlyList<Filter> Parts { get; private init; } = [];

        public static IReadOnlyList<Filter> PartsOf(Filter filter) => filter is Mixed mixed ? mixed.Parts : [filter];

        /// <summary>True for All and for our own lists, which Everything knows nothing about.</summary>
        public static bool IsList(Filter filter) =>
            filter.Search is "" or RetarvisClient.AppsFilter or RetarvisClient.ChatsFilter;

        /// <summary>The filters as one, or null for none.</summary>
        public static Filter? Of(IReadOnlyList<Filter> parts)
        {
            if (parts.Count < 2)
                return parts.FirstOrDefault();
            var files = parts.Where(p => !IsList(p)).ToList();
            // Each keeps its own match settings, told apart from Everything's defaults.
            var search = files.Select(p =>
                p.GetSearchPrefix(false, false, false, false, false, false, false, false, false, false).Trim()
            );
            return new Mixed
            {
                Name = string.Join(Plus, parts.Select(p => p.Name)),
                Search = files.Count == 0 ? string.Join('|', parts.Select(p => p.Search)) : $"<{string.Join('|', search)}>",
                Parts = parts,
            };
        }

        /// <summary>A mix by its name, when all its filters are still there.</summary>
        public static Filter? Named(string name, IEnumerable<Filter> all)
        {
            var names = name.Split(Plus);
            var parts = all.Where(f => names.Contains(f.Name)).ToList();
            return parts.Count == names.Length ? Of(parts) : null;
        }

        /// <summary>Puts *filter* on beside the others, or takes it off. All, or none left, is everything again.</summary>
        public static Filter Toggle(Filter now, Filter filter, IReadOnlyList<Filter> all)
        {
            if (filter.Search.Length == 0)
                return filter;
            var on = PartsOf(now).Where(p => p.Search.Length > 0).ToList();
            if (!on.Remove(filter))
                on.Add(filter);
            return Of(all.Where(on.Contains).ToList()) ?? all[0];
        }
    }

    /// <summary>
    /// The filters above the results. A click picks one; Ctrl and a click adds it or takes it off. The list
    /// under More ticks as many as wanted and stays open.
    /// </summary>
    internal sealed class FilterBar : StackPanel
    {
        private readonly SearchState _state;
        private readonly FilterProvider _provider = Ioc.Default.GetRequiredService<FilterProvider>();
        private readonly List<(Filter Filter, Border Pill, TextBlock Label)> _pills = [];
        private readonly List<(Filter Filter, TextBlock Tick)> _ticks = [];
        private readonly StackPanel _choices = new() { Margin = new Thickness(6) };
        private readonly Popup _popup;
        private Border _more = new();
        private TextBlock _moreLabel = new();

        public FilterBar(SearchState state)
        {
            _state = state;
            Orientation = Orientation.Horizontal;
            Height = 54;
            VerticalAlignment = VerticalAlignment.Center;

            var card = new Border { Margin = new Thickness(16, 6, 16, 20), BorderThickness = new Thickness(1), Child = _choices };
            card.SetResourceReference(Border.BackgroundProperty, "RetarvisSurface");
            card.SetResourceReference(Border.BorderBrushProperty, "RetarvisLine");
            card.SetResourceReference(Border.CornerRadiusProperty, "RetarvisPillRadius");
            card.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.35 };
            _popup = new Popup
            {
                AllowsTransparency = true,
                StaysOpen = false,
                Placement = PlacementMode.Bottom,
                HorizontalOffset = -16,
                Child = card,
            };
            // The click that closes the list mustn't open it again.
            _popup.Opened += (_, _) => _more.IsHitTestVisible = false;
            _popup.Closed += (_, _) => Dispatcher.BeginInvoke(() => _more.IsHitTestVisible = true);

            Fill();
            _provider.PropertyChanged += OnFiltersChanged;
            _state.PropertyChanged += OnStateChanged;
        }

        public bool IsOpen
        {
            get => _popup.IsOpen;
            set => _popup.IsOpen = value;
        }

        /// <summary>Makes the row and the list anew: for other filters, or a theme with other letters.</summary>
        public void Fill()
        {
            Children.Clear();
            _choices.Children.Clear();
            _pills.Clear();
            _ticks.Clear();
            foreach (var filter in _provider.VisibleFilters)
            {
                var (pill, label) = Pill(Caps.Of(filter.Name));
                pill.MouseLeftButtonDown += (_, e) =>
                {
                    Pick(filter, add: Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
                    e.Handled = true;
                };
                _pills.Add((filter, pill, label));
                Children.Add(pill);
            }

            if (_provider.Filters.Count > 1)
            {
                (_more, _moreLabel) = Pill("");
                // Opened by letting go, not by the press: a list that closes by itself also closes on a button let
                // go outside it, so it was gone again at the end of the click.
                var more = _more;
                more.MouseLeftButtonDown += (_, e) => e.Handled = more.CaptureMouse();
                more.MouseLeftButtonUp += (_, e) =>
                {
                    if (!more.IsMouseCaptured)
                        return;
                    var over = more.InputHitTest(e.GetPosition(more)) != null;
                    more.ReleaseMouseCapture();
                    IsOpen = over;
                    e.Handled = true;
                };
                _popup.PlacementTarget = _more;
                Children.Add(_more);
                Children.Add(_popup);
                foreach (var filter in _provider.Filters.Where(f => f.Search.Length > 0))
                    _choices.Children.Add(Choice(filter));
            }

            Show();
        }

        private void Pick(Filter filter, bool add) =>
            _state.Filter = add ? Mixed.Toggle(_state.Filter, filter, _provider.Filters) : filter;

        private (Border, TextBlock) Pill(string text)
        {
            var label = new TextBlock
            {
                Text = text,
                FontSize = 13,
                MaxWidth = 190,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var pill = new Border
            {
                Height = 30,
                Margin = new Thickness(0, 0, 2, 0),
                Padding = new Thickness(12, 0, 12, 0),
                Background = Brushes.Transparent,
                Child = label,
            };
            pill.SetResourceReference(Border.CornerRadiusProperty, "RetarvisPillRadius");
            pill.MouseEnter += (_, _) => label.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisText");
            pill.MouseLeave += (_, _) => Show();
            return (pill, label);
        }

        private Border Choice(Filter filter)
        {
            var tick = new TextBlock
            {
                Text = "\uE73E",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 12,
                Width = 24,
                VerticalAlignment = VerticalAlignment.Center,
            };
            tick.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisText");
            var name = new TextBlock { Text = filter.Name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisText");
            name.SetResourceReference(TextBlock.FontFamilyProperty, "RetarvisFont");
            var row = new Border
            {
                Height = 32,
                MinWidth = 170,
                Padding = new Thickness(10, 0, 16, 0),
                Background = Brushes.Transparent,
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { tick, name } },
            };
            row.SetResourceReference(Border.CornerRadiusProperty, "RetarvisPillRadius");
            row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "RetarvisHover");
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonDown += (_, e) =>
            {
                Pick(filter, add: true);
                e.Handled = true;
            };
            _ticks.Add((filter, tick));
            return row;
        }

        /// <summary>Marks what is on.</summary>
        private void Show()
        {
            var on = Mixed.PartsOf(_state.Filter);
            foreach (var (filter, pill, label) in _pills)
                Mark(pill, label, on.Contains(filter));
            foreach (var (filter, tick) in _ticks)
                tick.Visibility = on.Contains(filter) ? Visibility.Visible : Visibility.Hidden;
            // Those without a place in the row are named on More.
            var others = on.Where(f => _pills.All(p => !p.Filter.Equals(f))).Select(f => f.Name).ToList();
            _moreLabel.Text = Caps.Of(others.Count > 0 ? string.Join(", ", others) : "More") + "  \u25BE";
            Mark(_more, _moreLabel, others.Count > 0);
        }

        private static void Mark(Border pill, TextBlock label, bool on)
        {
            label.SetResourceReference(TextBlock.ForegroundProperty, on || pill.IsMouseOver ? "RetarvisText" : "RetarvisMuted");
            if (on)
                pill.SetResourceReference(Border.BackgroundProperty, "RetarvisPicked");
            else
                pill.Background = Brushes.Transparent;
        }

        private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SearchState.Filter))
                Show();
        }

        private void OnFiltersChanged(object? sender, PropertyChangedEventArgs e)
        {
            // Three lists change together; the last one says they all have.
            if (e.PropertyName == nameof(FilterProvider.OverflowFilters))
                Fill();
        }
    }
}
