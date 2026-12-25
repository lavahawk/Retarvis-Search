using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.DependencyInjection;
using EverythingToolbar.Core.Data;

namespace EverythingToolbar.Retarvis
{
    /// <summary>Short questions, answered by Retarvis in the list a moment after typing stops.</summary>
    internal static class Answers
    {
        private static readonly Regex Question = new(
            @"^(?:what|whats|what's|who|whos|who's|when|where|which|why|how|is|are|was|were|does|do|did|can|will|"
                + @"capital of|population of|height of|age of|price of|definition of|meaning of|define|distance|"
                + @"weather|forecast|temperature)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase
        );

        private static readonly Dictionary<string, (string Said, string Source)> Known = new();

        /// <summary>One is being looked up: the orb hurries.</summary>
        public static bool Busy { get; private set; }

        /// <summary>
        /// Only what reads as a question goes out, never a file name: the start of one and a word more, or a
        /// question mark.
        /// </summary>
        public static bool Wanted(string text) =>
            RetarvisLink.Answers && text.Length is >= 7 and <= 160 && IsQuestion(text);

        public static bool IsQuestion(string text) =>
            Regex.IsMatch(text, @"^weather$|\w\s+\w", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(text, @"[\\*|<>]|\.\w{2,4}$")
            && (text.EndsWith('?') || Question.IsMatch(text));

        public static SearchResult Row(string text)
        {
            if (Known.TryGetValue(text, out var known) && known.Said.Length > 0)
                return RetarvisClient.AnswerRow(text, known.Said, known.Source);
            var row = RetarvisClient.AnswerRow(text, "", "");
            var info = RetarvisClient.InfoFor(row);
            _ = Fetch(text, info);
            return row;
        }

        private static async Task Fetch(string text, RowInfo info)
        {
            bool Still() =>
                Narrow.Read(Ioc.Default.GetRequiredService<SearchState>().SearchTerm).Text == text;

            await Task.Delay(280);
            if (!Still())
                return;
            Busy = true;
            try
            {
                var got = await RetarvisLink.AnswerAsync(text);
                if (Known.Count > 200)
                    Known.Clear();
                if (got.Said.Length > 0)
                    Known[text] = got;
                info.Answer(got.Said, got.Source);
            }
            finally
            {
                Busy = false;
            }
        }
    }
}
