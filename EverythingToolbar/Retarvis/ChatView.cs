using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace EverythingToolbar.Retarvis
{
    /// <summary>One chat, read in place of the results. The search box writes to it while it shows.</summary>
    internal sealed class ChatView : DockPanel
    {
        private readonly StackPanel _turns = new() { Margin = new Thickness(28, 4, 20, 16) };
        private readonly ScrollViewer _scroll;
        private readonly TextBlock _title = new()
        {
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        public string Id { get; private set; } = "";

        public ChatView(System.Action back, System.Action<string> open)
        {
            Visibility = Visibility.Collapsed;
            _title.SetResourceReference(TextBlock.ForegroundProperty, "RetarvisText");

            var backButton = new Button { Content = "\uE72B", ToolTip = "Back (Esc)" };
            var openButton = new Button { Content = "\uE8A7", ToolTip = "Open in Retarvis" };
            backButton.Click += (_, _) => back();
            openButton.Click += (_, _) => open(Id);
            foreach (var b in new[] { backButton, openButton })
                b.SetResourceReference(StyleProperty, "RetarvisIconButton");

            var head = new DockPanel { Margin = new Thickness(18, 10, 18, 8) };
            SetDock(backButton, Dock.Left);
            SetDock(openButton, Dock.Right);
            backButton.Margin = new Thickness(0, 0, 8, 0);
            head.Children.Add(backButton);
            head.Children.Add(openButton);
            head.Children.Add(_title);
            SetDock(head, Dock.Top);
            Children.Add(head);

            _scroll = new ScrollViewer
            {
                Content = _turns,
                Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            Children.Add(_scroll);
        }

        public void Scroll(Key key)
        {
            if (key == Key.PageUp)
                _scroll.PageUp();
            else if (key == Key.PageDown)
                _scroll.PageDown();
            else if (key == Key.Up)
                _scroll.LineUp();
            else
                _scroll.LineDown();
        }

        public async void Show(string id, string title)
        {
            Id = id;
            _title.Text = title;
            _turns.Children.Clear();
            Visibility = Visibility.Visible;

            var chat = await RetarvisLink.ChatAsync(id);
            if (Id != id || Visibility != Visibility.Visible)
                return;
            if (chat == null)
            {
                Add("Couldn't load this chat. Check that Retarvis is running.", mine: false);
                return;
            }

            foreach (var turn in chat.Value.Turns)
                Add(turn.Text, turn.Mine);
            _scroll.UpdateLayout();
            _scroll.ScrollToEnd();
        }

        private void Add(string text, bool mine)
        {
            // Read-only boxes, so the text can be selected and copied.
            var page = new FlowDocument { PagePadding = new Thickness(0), FontSize = 14, TextAlignment = TextAlignment.Left };
            page.SetResourceReference(FlowDocument.FontFamilyProperty, "RetarvisFont");
            Fill(page, text.Trim());
            var box = new RichTextBox(page)
            {
                IsReadOnly = true,
                IsDocumentEnabled = true,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(0),
                FocusVisualStyle = null,
                Template = PlainBox,
            };
            // A rich box takes all the width it is offered; a short message shouldn't.
            if (mine)
                box.Width = Math.Min(520, Widest(text) + 14);
            box.SetResourceReference(Control.ForegroundProperty, "RetarvisText");
            var card = new Border
            {
                Child = box,
                Padding = mine ? new Thickness(14, 9, 14, 9) : new Thickness(0, 4, 0, 4),
                Margin = new Thickness(mine ? 120 : 0, 8, mine ? 0 : 60, 8),
                CornerRadius = new CornerRadius(14, 14, 4, 14),
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            };
            if (mine)
                card.SetResourceReference(Border.BackgroundProperty, "RetarvisPicked");
            _turns.Children.Add(card);
        }

        private static double Widest(string text)
        {
            var probe = new TextBlock { Text = text.Trim(), FontSize = 14 };
            probe.SetResourceReference(TextBlock.FontFamilyProperty, "RetarvisFont");
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return probe.DesiredSize.Width;
        }

        private static readonly Regex Marks = new(
            @"\*\*(?<b>.+?)\*\*|`(?<c>[^`]+)`|\[(?<l>[^\]]+)\]\((?<u>[^)\s]+)\)",
            RegexOptions.Compiled
        );

        /// <summary>The Markdown Retarvis writes: headings, lists, bold, code and links.</summary>
        private static void Fill(FlowDocument page, string text)
        {
            var code = false;
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                var line = raw;
                if (line.TrimStart().StartsWith("```"))
                {
                    code = !code;
                    continue;
                }

                var p = new Paragraph { Margin = new Thickness(0, 0, 0, line.Trim().Length == 0 ? 0 : 3) };
                if (code)
                {
                    p.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                    p.FontSize = 12.5;
                    p.Inlines.Add(new Run(line));
                }
                else
                {
                    var heading = Regex.Match(line, @"^#{1,6}\s+");
                    if (heading.Success)
                    {
                        line = line[heading.Length..];
                        p.FontWeight = FontWeights.SemiBold;
                    }

                    var bullet = Regex.Match(line, @"^(\s*)[-*]\s+");
                    if (bullet.Success)
                    {
                        line = "•  " + line[bullet.Length..];
                        p.Margin = new Thickness(14 + bullet.Groups[1].Length * 7, 0, 0, 4);
                        p.TextIndent = -14;
                    }

                    if (line.Trim().Length == 0)
                        p.FontSize = 6;
                    Write(p, line);
                }

                page.Blocks.Add(p);
            }
        }

        private static void Write(Paragraph p, string line)
        {
            var at = 0;
            foreach (Match m in Marks.Matches(line))
            {
                p.Inlines.Add(new Run(line[at..m.Index]));
                at = m.Index + m.Length;
                if (m.Groups["b"].Success)
                    p.Inlines.Add(new Run(m.Groups["b"].Value.Replace("`", "")) { FontWeight = FontWeights.SemiBold });
                else if (m.Groups["c"].Success)
                    p.Inlines.Add(
                        new Run(m.Groups["c"].Value)
                        {
                            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                            FontSize = 12.5,
                        }
                    );
                else
                {
                    var label = new Run(m.Groups["l"].Value);
                    // Web links only: a chat can hold anything, and this opens with one click.
                    if (
                        Uri.TryCreate(m.Groups["u"].Value, UriKind.Absolute, out var to)
                        && (to.Scheme == Uri.UriSchemeHttps || to.Scheme == Uri.UriSchemeHttp)
                    )
                    {
                        var link = new Hyperlink(label) { ToolTip = to.AbsoluteUri, TextDecorations = null };
                        link.SetResourceReference(TextElement.ForegroundProperty, "RetarvisAccent");
                        link.Click += (_, _) =>
                            Process.Start(new ProcessStartInfo(to.AbsoluteUri) { UseShellExecute = true });
                        p.Inlines.Add(link);
                    }
                    else
                        p.Inlines.Add(label);
                }
            }

            p.Inlines.Add(new Run(line[at..]));
        }

        private static readonly ControlTemplate PlainBox = MakePlainBox();

        private static ControlTemplate MakePlainBox()
        {
            var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            var template = new ControlTemplate(typeof(RichTextBox)) { VisualTree = host };
            template.Seal();
            return template;
        }
    }
}
