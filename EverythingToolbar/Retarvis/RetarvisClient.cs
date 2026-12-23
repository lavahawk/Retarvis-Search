using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.DependencyInjection;
using EverythingToolbar.Core.Data;
using EverythingToolbar.Icons;

namespace EverythingToolbar.Retarvis
{
    public enum RowKind
    {
        File,
        App,
        Ask,
        Chat,
    }

    /// <summary>What a row shows besides its file: the heading above it, a quieter second text, and the right end.</summary>
    public sealed class RowInfo
    {
        public RowKind Kind { get; init; }
        public string Header { get; set; } = "";
        public string Detail { get; init; } = "";
        public string Right { get; init; } = "";
        public string Id { get; init; } = "";
        public string Text { get; init; } = "";
    }

    /// <summary>
    /// Everything's search with our rows ahead of its files. It stands in for upstream's client, so the list,
    /// selection, keys and menus all work on our rows without changes to upstream's code.
    /// </summary>
    public sealed class RetarvisClient(IEverythingClient files) : IEverythingClient
    {
        public const string AppsFilter = "retarvis-apps:";
        public const string ChatsFilter = "retarvis-chats:";
        public const string AskPath = @"retarvis:ask\Ask Retarvis";
        private const int PageSize = 256; // SearchSession's
        private const string ChatPath = @"retarvis:chat\";

        private const string DocumentTypes =
            "ext:doc;docx;docm;pdf;xls;xlsx;xlsm;csv;ppt;pptx;odt;ods;odp;rtf;txt;md;one;epub;pages;tex";
        private const string NotDocuments =
            @"!\AppData\ !\node_modules\ !\site-packages\ !\.git\ !\.venv\ !\$Recycle.Bin\ !:\Windows\ !:\ProgramData\ !"":\Program Files""";

        private static readonly ConditionalWeakTable<SearchResult, RowInfo> Info = new();
        private static readonly ConcurrentDictionary<string, SearchResult> ByPath = new();
        private static readonly RowInfo PlainFile = new();

        private readonly object _lock = new();
        private readonly List<(SearchQuery Query, IList<SearchResult> Rows, bool OursOnly)> _recent = [];

        public static RowInfo InfoFor(SearchResult row) => Info.TryGetValue(row, out var info) ? info : PlainFile;

        public static SearchResult? RowFor(string path) => ByPath.GetValueOrDefault(path);

        public async Task<int> QueryCountAsync(SearchQuery query, int pageSize, CancellationToken cancel)
        {
            var (text, filter) = Asked();
            if (!IsOurs(filter))
                return await files.QueryCountAsync(query, pageSize, cancel);

            var oursOnly = filter.Length > 0 || text.Length == 0;
            var chats = ChatsAsync(text, filter);
            var documents =
                oursOnly || query.UseRegex || text.Length < 2
                    ? []
                    : await DocumentsAsync(query, cancel);
            if (cancel.IsCancellationRequested)
                return 0;
            var count = oursOnly ? 0 : await files.QueryCountAsync(query, pageSize, cancel);
            var found = await chats;
            if (cancel.IsCancellationRequested)
                return 0;

            var rows = Build(text, filter, found, documents, count);
            Remember(query, rows, oursOnly);
            return rows.Count + count;
        }

        public int QueryCountSync(SearchQuery query, int pageSize, CancellationToken cancel)
        {
            // Used only while the scroll bar is dragged: no waiting for Retarvis here.
            var (text, filter) = Asked();
            if (!IsOurs(filter))
                return files.QueryCountSync(query, pageSize, cancel);

            var oursOnly = filter.Length > 0 || text.Length == 0;
            var count = oursOnly ? 0 : files.QueryCountSync(query, pageSize, cancel);
            var rows = Build(text, filter, [], [], count);
            Remember(query, rows, oursOnly);
            return rows.Count + count;
        }

        public async Task<IList<SearchResult>> QueryRangeAsync(
            SearchQuery query,
            int startIndex,
            int pageSize,
            CancellationToken cancel
        )
        {
            if (Recall(query) is not var (rows, oursOnly))
                return await files.QueryRangeAsync(query, startIndex, pageSize, cancel);

            var page = rows.Skip(startIndex).Take(pageSize).ToList();
            var from = Math.Max(0, startIndex - rows.Count);
            if (!oursOnly && page.Count < pageSize)
                page.AddRange(Headed(await files.QueryRangeAsync(query, from, pageSize - page.Count, cancel), from));
            return page;
        }

        public IList<SearchResult> QueryRangeSync(
            SearchQuery query,
            int startIndex,
            int pageSize,
            CancellationToken cancel
        )
        {
            if (Recall(query) is not var (rows, oursOnly))
                return files.QueryRangeSync(query, startIndex, pageSize, cancel);

            var page = rows.Skip(startIndex).Take(pageSize).ToList();
            var from = Math.Max(0, startIndex - rows.Count);
            if (!oursOnly && page.Count < pageSize)
                page.AddRange(Headed(files.QueryRangeSync(query, from, pageSize - page.Count, cancel), from));
            return page;
        }

        public bool TryReadCachedFirstPage(SearchQuery query, out IList<SearchResult> results)
        {
            if (Recall(query) is not var (rows, oursOnly))
                return files.TryReadCachedFirstPage(query, out results);

            if (oursOnly)
            {
                results = rows;
                return true;
            }

            if (!files.TryReadCachedFirstPage(query, out var first))
            {
                results = [];
                return false;
            }

            // Ours push the last few of Everything's page onto the next, where they are asked for again by position.
            results = rows.Concat(Headed(first, 0)).Take(PageSize).ToList();
            return true;
        }

        public Version GetEverythingVersion() => files.GetEverythingVersion();

        public void SetInstanceName(string name) => files.SetInstanceName(name);

        public void IncrementRunCount(string path)
        {
            if (!IsPseudo(path))
                files.IncrementRunCount(path);
        }

        public bool GetIsFastSort(SortBy sortBy, bool descending) => files.GetIsFastSort(sortBy, descending);

        /// <summary>True for rows that aren't files on disk.</summary>
        public static bool IsPseudo(string path) =>
            path.StartsWith("retarvis:", StringComparison.Ordinal)
            || path.StartsWith("ms-settings:", StringComparison.Ordinal)
            || path.StartsWith(AppCatalog.AppPrefix, StringComparison.Ordinal);

        private static bool IsOurs(string filter) => filter is "" or AppsFilter or ChatsFilter;

        // The query carries Everything's own syntax; what the user typed is in the search state.
        private static (string Text, string Filter) Asked()
        {
            var state = Ioc.Default.GetRequiredService<SearchState>();
            return (state.SearchTerm.Trim(), state.Filter.Search);
        }

        private static async Task<List<Chat>> ChatsAsync(string text, string filter)
        {
            if (filter == AppsFilter)
                return [];
            await RetarvisLink.CheckAsync().ConfigureAwait(false);
            var limit =
                filter == ChatsFilter ? 50
                : text.Length == 0 ? 6
                : 3;
            return await RetarvisLink.ChatsAsync(text, limit, 700).ConfigureAwait(false);
        }

        private async Task<IList<SearchResult>> DocumentsAsync(SearchQuery query, CancellationToken cancel)
        {
            var documents = query with
            {
                SearchText = $"{DocumentTypes} {NotDocuments} {query.SearchText}",
                SortBy = SortBy.DateModified,
                SortDescending = true,
            };
            try
            {
                // Copies of one file in many folders would fill the section: keep the newest of each name.
                return await files.QueryCountAsync(documents, 40, cancel) == 0
                    ? []
                    : (await files.QueryRangeAsync(documents, 0, 40, cancel))
                        .DistinctBy(d => d.FileName, StringComparer.OrdinalIgnoreCase)
                        .Take(5)
                        .ToList();
            }
            catch (OperationCanceledException)
            {
                return [];
            }
        }

        private static List<SearchResult> Build(
            string text,
            string filter,
            List<Chat> chats,
            IList<SearchResult> documents,
            int fileCount
        )
        {
            var rows = new List<SearchResult>();
            var all = filter.Length == 0;

            void Section(string header, IEnumerable<SearchResult> items)
            {
                var first = true;
                foreach (var item in items)
                {
                    if (first)
                        InfoOrNew(item).Header = header;
                    first = false;
                    rows.Add(item);
                }
            }

            if (filter == ChatsFilter)
            {
                // By project, each project where its best chat is.
                foreach (var g in chats.GroupBy(c => c.Group))
                    Section(g.Key, g.Select(c => ChatRow(c, text, showGroup: false)));
                return rows;
            }

            if (text.Length == 0)
            {
                Section("Apps", (all ? AppCatalog.Usual(5) : AppCatalog.Usual(40)).Select(a => AppRow(a, text)));
                if (all)
                    Section("Recent chats", chats.Select(c => ChatRow(c, text, showGroup: true)));
                return rows;
            }

            var apps = AppCatalog.Apps(text, all ? 4 : 60);
            var settings = AppCatalog.Settings(text, all ? 2 : 20);
            var ask = all && RetarvisLink.CanAsk ? AskRow(text) : null;
            var askFirst = LooksLikeAQuestion(text) || apps.Count + settings.Count + documents.Count + fileCount == 0;

            if (ask != null && askFirst)
                Section("Ask", [ask]);
            Section("Apps", apps.Select(a => AppRow(a, text)));
            Section("Settings", settings.Select(a => AppRow(a, text)));
            Section("Documents", documents);
            if (ask != null && !askFirst)
                Section("Ask", [ask]);
            Section("Chats", chats.Select(c => ChatRow(c, text, showGroup: true)));
            return rows;
        }

        public static bool LooksLikeAQuestion(string text)
        {
            if (text.EndsWith('?'))
                return true;
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] starts =
            [
                "what", "whats", "what's", "who", "why", "how", "when", "where", "which", "can", "could", "should",
                "is", "are", "do", "does", "did", "will", "tell", "explain", "write", "remind", "summarize", "ask",
                "make", "help", "translate", "draft",
            ];
            return words.Length >= 5
                || (words.Length >= 3 && starts.Contains(words[0], StringComparer.OrdinalIgnoreCase));
        }

        private static SearchResult AskRow(string text) =>
            Row($"Ask Retarvis \"{text.Replace("*", "")}\"", AskPath, new RowInfo { Kind = RowKind.Ask, Text = text });

        private static SearchResult AppRow(AppEntry app, string text)
        {
            var row = Row(
                Mark(app.Name, text),
                app.Path,
                new RowInfo { Kind = RowKind.App, Right = app.Right, Text = app.Name }
            );
            AppIcons.Apply(row);
            return row;
        }

        private static SearchResult ChatRow(Chat chat, string text, bool showGroup) =>
            Row(
                Mark(chat.Title, text),
                ChatPath + chat.Id,
                new RowInfo
                {
                    Kind = RowKind.Chat,
                    Detail =
                        chat.Snippet.Length > 0 ? Mark(chat.Snippet, text)
                        : showGroup && chat.Group != "Chats" ? chat.Group
                        : "",
                    Right = chat.Ago,
                    Id = chat.Id,
                    Text = chat.Title,
                }
            );

        private static SearchResult Row(string marked, string path, RowInfo info)
        {
            var row = new SearchResult("", marked, path, true, -1, default(FILETIME));
            Info.Add(row, info);
            if (ByPath.Count > 2000)
                ByPath.Clear();
            ByPath[path] = row;
            return row;
        }

        private static RowInfo InfoOrNew(SearchResult row) => Info.GetValue(row, _ => new RowInfo());

        private static IList<SearchResult> Headed(IList<SearchResult> page, int from)
        {
            if (from == 0 && page.Count > 0)
                InfoOrNew(page[0]).Header = "Files";
            return page;
        }

        /// <summary>Matches between asterisks, the way Everything marks its own.</summary>
        public static string Mark(string name, string text)
        {
            name = name.Replace("*", "");
            var spans = new List<(int At, int Length)>();
            foreach (var word in text.Split([' ', '*', '"'], StringSplitOptions.RemoveEmptyEntries))
            {
                for (
                    var at = name.IndexOf(word, StringComparison.OrdinalIgnoreCase);
                    at >= 0;
                    at = name.IndexOf(word, at + word.Length, StringComparison.OrdinalIgnoreCase)
                )
                {
                    if (at == 0 || !char.IsLetterOrDigit(name[at - 1]))
                    {
                        spans.Add((at, word.Length));
                        break;
                    }
                }
            }

            var end = name.Length;
            foreach (var (at, length) in spans.OrderByDescending(s => s.At).ThenByDescending(s => s.Length))
            {
                if (at + length > end)
                    continue;
                name = name.Insert(at + length, "*").Insert(at, "*");
                end = at;
            }

            return name;
        }

        private void Remember(SearchQuery query, IList<SearchResult> rows, bool oursOnly)
        {
            lock (_lock)
            {
                _recent.RemoveAll(r => r.Query == query);
                _recent.Add((query, rows, oursOnly));
                if (_recent.Count > 8)
                    _recent.RemoveAt(0);
            }
        }

        private (IList<SearchResult> Rows, bool OursOnly)? Recall(SearchQuery query)
        {
            var (_, filter) = Asked();
            if (!IsOurs(filter))
                return null;
            lock (_lock)
            {
                foreach (var r in _recent)
                    if (r.Query == query)
                        return (r.Rows, r.OursOnly);
            }

            return null;
        }
    }

    /// <summary>App icons from the shell, loaded once each off the UI thread.</summary>
    internal static class AppIcons
    {
        private static readonly ConcurrentDictionary<string, System.Windows.Media.ImageSource> Cache = new();
        private static readonly System.Windows.Media.ImageSource Blank = MakeBlank();

        private static System.Windows.Media.ImageSource MakeBlank()
        {
            var image = new System.Windows.Media.DrawingImage();
            image.Freeze();
            return image;
        }

        public static void Apply(SearchResult row)
        {
            var images = ResultImageCache.Get(row);
            var path = row.FullPathAndFileName;
            if (Cache.TryGetValue(path, out var icon))
            {
                images.SetFixedIcon(icon);
                return;
            }

            images.SetFixedIcon(Blank);
            if (!path.StartsWith(AppCatalog.AppPrefix, StringComparison.Ordinal))
                return;
            Task.Run(() =>
            {
                if (ThumbnailProvider.GetImage(path, 32) is not { } loaded)
                    return;
                Cache[path] = loaded;
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => images.SetFixedIcon(loaded));
            });
        }
    }
}
