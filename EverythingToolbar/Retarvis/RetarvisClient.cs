using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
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
        Answer,
        Shelf,
        Filter,
    }

    /// <summary>What a row shows besides its file: the heading above it, a quieter second text, and the right end.</summary>
    public sealed class RowInfo
    {
        public RowKind Kind { get; init; }
        public string Header { get; set; } = "";
        public string Detail { get; init; } = "";
        public string Right { get; init; } = "";
        public string Id { get; init; } = "";
        public string Text { get; set; } = "";

        /// <summary>The games on a shelf, and the one picked.</summary>
        public IReadOnlyList<AppEntry> Games { get; init; } = [];
        public int At { get; private set; }

        /// <summary>What an answer is to, and whether it has come. One that isn't coming hides its row.</summary>
        public string Question { get; init; } = "";
        public bool Answered { get; set; }
        public bool Gone { get; private set; }
        public string Source { get; set; } = "";

        /// <summary>Raised when the row should be drawn again.</summary>
        public event Action? Changed;

        public void Pick(int at)
        {
            At = Math.Clamp(at, 0, Math.Max(0, Games.Count - 1));
            Changed?.Invoke();
        }

        public void Answer(string said, string source)
        {
            Text = said;
            Source = source;
            Answered = said.Length > 0;
            Gone = !Answered;
            Changed?.Invoke();
        }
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
        private const int ShelfFrom = 3; // fewer games are ordinary rows
        public const int ShelfSize = 8;

        public const string DocumentTypes =
            "ext:doc;docx;docm;pdf;xls;xlsx;xlsm;csv;ppt;pptx;odt;ods;odp;rtf;txt;md;one;epub;pages;tex";
        private const string NotDocuments =
            @"!\AppData\ !\node_modules\ !\obj\ !\bin\ !\site-packages\ !\.git\ !\.venv\ !\$Recycle.Bin\ !:\Windows\ !:\ProgramData\ !"":\Program Files""";

        private static readonly ConditionalWeakTable<SearchResult, RowInfo> Info = new();
        private static readonly ConcurrentDictionary<string, SearchResult> ByPath = new();
        private static readonly RowInfo PlainFile = new();

        private readonly object _lock = new();
        private readonly List<Recent> _recent = [];

        /// <summary>Our rows for a query, and Everything's first page when it was read with the count.</summary>
        private sealed record Recent(SearchQuery Query, IList<SearchResult> Rows, bool OursOnly, IList<SearchResult>? First);

        public static RowInfo InfoFor(SearchResult row) => Info.TryGetValue(row, out var info) ? info : PlainFile;

        public static SearchResult? RowFor(string path) => ByPath.GetValueOrDefault(path);

        private (SearchQuery Query, Task Task)? _counting;

        public Task<int> QueryCountAsync(SearchQuery query, int pageSize, CancellationToken cancel)
        {
            var task = CountAsync(query, pageSize, cancel);
            _counting = (Plain(query), task);
            return task;
        }

        private async Task<int> CountAsync(SearchQuery query, int pageSize, CancellationToken cancel)
        {
            var (asked, filter) = Asked();
            query = Plain(query);
            if (!filter.Ours)
                return await files.QueryCountAsync(query, pageSize, cancel);

            var text = asked.Text;
            var oursOnly = OursOnly(asked, filter);
            var plain = !oursOnly && asked.Query.Length == 0;
            var everything = plain && filter.All;
            var chats = oursOnly || plain ? ChatsAsync(text, filter) : Task.FromResult(new List<Chat>());
            var opened = everything ? Task.Run(() => Opened(text), cancel) : Task.FromResult(new List<SearchResult>());
            var named =
                oursOnly || query.UseRegex || text.Length < 2 ? []
                : everything ? await NamedAsync(query, text, cancel)
                : await BestAsync(query, asked, cancel);
            if (cancel.IsCancellationRequested)
                return 0;
            var count = oursOnly ? 0 : await files.QueryCountAsync(query, pageSize, cancel);
            // Everything keeps only its last list, so its first page is taken before anything else can ask.
            IList<SearchResult>? first = count == 0 ? [] : files.TryReadCachedFirstPage(query, out var page) ? page : null;
            var found = new Found(await chats, await opened, named, count);
            if (cancel.IsCancellationRequested)
                return 0;

            var rows = Build(asked, filter, found);
            Remember(new Recent(query, rows, oursOnly, first == null ? null : Headed(first, 0)));
            return rows.Count + count;
        }

        public int QueryCountSync(SearchQuery query, int pageSize, CancellationToken cancel)
        {
            // Used only while the scroll bar is dragged: no waiting for Retarvis here.
            var (asked, filter) = Asked();
            query = Plain(query);
            if (!filter.Ours)
                return files.QueryCountSync(query, pageSize, cancel);

            var oursOnly = OursOnly(asked, filter);
            var count = oursOnly ? 0 : files.QueryCountSync(query, pageSize, cancel);
            var rows = Build(asked, filter, new Found([], [], [], count));
            Remember(new Recent(query, rows, oursOnly, count == 0 ? [] : null));
            return rows.Count + count;
        }

        public async Task<IList<SearchResult>> QueryRangeAsync(
            SearchQuery query,
            int startIndex,
            int pageSize,
            CancellationToken cancel
        )
        {
            query = Plain(query);
            // The list can ask for its rows before they are counted: without ours it would show the files alone.
            if (Asked().Filter.Ours && Recall(query) == null && _counting is { } counting && counting.Query == query)
                await counting.Task;
            if (Recall(query) is not { Rows: var rows, OursOnly: var oursOnly, First: var first })
                return await files.QueryRangeAsync(query, startIndex, pageSize, cancel);

            var page = rows.Skip(startIndex).Take(pageSize).ToList();
            var from = Math.Max(0, startIndex - rows.Count);
            if (first is { Count: 0 } || (startIndex == 0 && first != null))
                page.AddRange(first.Take(pageSize - page.Count));
            else if (!oursOnly && page.Count < pageSize)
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
            query = Plain(query);
            if (Recall(query) is not { Rows: var rows, OursOnly: var oursOnly })
                return files.QueryRangeSync(query, startIndex, pageSize, cancel);

            var page = rows.Skip(startIndex).Take(pageSize).ToList();
            var from = Math.Max(0, startIndex - rows.Count);
            if (!oursOnly && page.Count < pageSize)
                page.AddRange(Headed(files.QueryRangeSync(query, from, pageSize - page.Count, cancel), from));
            return page;
        }

        public bool TryReadCachedFirstPage(SearchQuery query, out IList<SearchResult> results)
        {
            query = Plain(query);
            if (Recall(query) is not { Rows: var rows, OursOnly: var oursOnly, First: var first })
                return files.TryReadCachedFirstPage(query, out results);

            if (oursOnly || first is { Count: 0 })
            {
                results = rows;
                return true;
            }

            if (first == null)
            {
                if (!files.TryReadCachedFirstPage(query, out first))
                {
                    results = [];
                    return false;
                }

                first = Headed(first, 0);
            }

            // Ours push the last few of Everything's page onto the next, where they are asked for again by position.
            results = rows.Concat(first).Take(PageSize).ToList();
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
            || path.StartsWith(Games.SteamPrefix, StringComparison.Ordinal)
            || path.StartsWith(Games.EpicPrefix, StringComparison.Ordinal)
            || path.StartsWith(AppCatalog.AppPrefix, StringComparison.Ordinal);

        /// <summary>What the filters let through: everything, or any of apps, chats and kinds of files.</summary>
        internal readonly record struct Wanted(bool All, bool Apps, bool Chats, bool Files)
        {
            /// <summary>False when it is files alone, which need nothing from us.</summary>
            public bool Ours => All || Apps || Chats;

            public static Wanted From(Filter filter)
            {
                var parts = Mixed.PartsOf(filter);
                return new Wanted(
                    parts.All(p => p.Search.Length == 0),
                    parts.Any(p => p.Search == AppsFilter),
                    parts.Any(p => p.Search == ChatsFilter),
                    parts.Any(p => !Mixed.IsList(p))
                );
            }
        }

        // The query carries Everything's own syntax; what the user typed is in the search state.
        private static (Narrow Asked, Wanted Filter) Asked()
        {
            var state = Ioc.Default.GetRequiredService<SearchState>();
            var asked = Narrow.Read(state.SearchTerm);
            var filter = asked.List switch
            {
                "/chat" => new Wanted(false, false, true, false),
                "/app" or "/game" => new Wanted(false, true, false, false),
                _ => Wanted.From(state.Filter),
            };
            return (asked, filter);
        }

        private static bool OursOnly(Narrow asked, Wanted filter) =>
            asked.Typing != null
            || (filter.All ? asked.Text.Length == 0 && asked.Query.Length == 0 : !filter.Files);

        /// <summary>The query with typed filters in Everything's words.</summary>
        private static SearchQuery Plain(SearchQuery query)
        {
            var typed = Ioc.Default.GetRequiredService<SearchState>().SearchTerm;
            if (query.UseRegex || typed.Length == 0 || Narrow.Read(typed) is not { Query.Length: > 0 } asked)
                return query;
            var at = query.SearchText.LastIndexOf(typed, StringComparison.Ordinal);
            return at < 0
                ? query // already changed, or a macro is in it
                : query with { SearchText = query.SearchText[..at] + asked.Query + " " + asked.Text + query.SearchText[(at + typed.Length)..] };
        }

        private sealed record Found(
            List<Chat> Chats,
            List<SearchResult> Opened,
            IReadOnlyList<SearchResult> Named,
            int Files
        );

        private static async Task<List<Chat>> ChatsAsync(string text, Wanted filter)
        {
            if (!filter.All && !filter.Chats)
                return [];
            await RetarvisLink.CheckAsync().ConfigureAwait(false);
            var limit =
                filter is { All: false, Apps: false, Files: false } ? 50
                : text.Length == 0 ? 6
                : 3;
            // They take about 20 ms; a busy Retarvis doesn't hold up the files.
            return await RetarvisLink.ChatsAsync(text, limit, text.Length == 0 ? 700 : 300).ConfigureAwait(false);
        }

        // ── Folders and documents ─────────────────────────────────────────────

        private const int NamedMax = 1000;
        private sealed record LastNamed(string Text, DateTime At, bool All, List<SearchResult> Rows);

        private volatile LastNamed _named = new("", default, false, []); // swapped whole: Retarvis asks beside the window

        /// <summary>Folders and documents by that name, away from the system's and programs' own, newest first.</summary>
        private async Task<IReadOnlyList<SearchResult>> NamedAsync(SearchQuery query, string text, CancellationToken cancel)
        {
            // Typing on only narrows a list that was whole: no need to ask again.
            var last = _named;
            var plain = !query.MatchCase && !query.MatchPath && !query.MatchWholeWord && IsPlain(text);
            if (
                plain
                && last.All
                && IsPlain(last.Text)
                && text.StartsWith(last.Text, StringComparison.OrdinalIgnoreCase)
                && DateTime.UtcNow - last.At < TimeSpan.FromSeconds(20)
            )
            {
                var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return last
                    .Rows.Where(r => words.All(w => r.FileName.Contains(w, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
            }

            // The name first: Everything tries the parts in order. Sorting by date there costs more than all the
            // rest, so that is left to us unless there are too many.
            var named = query with
            {
                SearchText = $"<{query.SearchText}> <folder:|{DocumentTypes}> {NotDocuments}",
                SortBy = SortBy.Name,
                SortDescending = false,
            };
            try
            {
                var count = await files.QueryCountAsync(named, NamedMax, cancel);
                if (count > NamedMax)
                {
                    named = named with { SortBy = SortBy.DateModified, SortDescending = true };
                    await files.QueryCountAsync(named, NamedMax, cancel);
                }

                var rows = count == 0 ? [] : (await files.QueryRangeAsync(named, 0, NamedMax, cancel))
                    .OrderByDescending(Changed)
                    .ToList();
                if (!cancel.IsCancellationRequested)
                    _named = new LastNamed(plain ? text : "", DateTime.UtcNow, plain && count <= NamedMax, rows);
                return rows;
            }
            catch (OperationCanceledException)
            {
                return [];
            }
        }

        /// <summary>With a filter: the newest whose name has a word starting with the first one typed.</summary>
        private async Task<IReadOnlyList<SearchResult>> BestAsync(SearchQuery query, Narrow asked, CancellationToken cancel)
        {
            if (!IsPlain(asked.Text))
                return [];
            var word = asked.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            var best = query with
            {
                SearchText = $"<{query.SearchText}> <startwith:{word}|\" {word}\"|_{word}|-{word}|\"({word}\"> {NotDocuments}",
                SortBy = SortBy.DateModified,
                SortDescending = true,
            };
            try
            {
                if (await files.QueryCountAsync(best, 30, cancel) == 0)
                    return [];
                return (await files.QueryRangeAsync(best, 0, 30, cancel))
                    .DistinctBy(Name, StringComparer.OrdinalIgnoreCase)
                    .Take(6)
                    .Select(r => r with { HighlightedFileName = Mark(r.FileName, asked.Text) })
                    .ToList();
            }
            catch (OperationCanceledException)
            {
                return [];
            }
        }

        public static long Changed(SearchResult row) =>
            ((long)row.DateModified.dwHighDateTime << 32) | (uint)row.DateModified.dwLowDateTime;

        /// <summary>
        /// The same search without the window: folders and documents by that name first, then other files, the newest
        /// first. Also how many there are in all.
        /// </summary>
        public async Task<(List<SearchResult> Rows, int Count)> FindFilesAsync(Narrow asked, int limit, CancellationToken cancel)
        {
            var all = new SearchQuery($"{asked.Query} {asked.Text}".Trim(), SortBy.DateModified, true, false, false, false, false);
            var rows = new List<SearchResult>();
            if (asked.Text.Length >= 2)
                rows.AddRange(
                    (asked.Query.Length > 0 ? await BestAsync(all, asked, cancel) : await NamedAsync(all, asked.Text, cancel))
                        .Where(r => !r.IsFile || NamedSo(r.FileName, asked.Text))
                        .OrderByDescending(r => AppCatalog.Score(r.FileName, asked.Text) >= 58)
                );
            var count = await files.QueryCountAsync(all, limit, cancel);
            if (rows.Count < limit && count > 0)
                rows.AddRange(await files.QueryRangeAsync(all, 0, limit, cancel));
            return (rows.DistinctBy(r => r.FullPathAndFileName, StringComparer.OrdinalIgnoreCase).Take(limit).ToList(), count);
        }

        private static bool IsPlain(string text) =>
            text.Length > 0 && text.All(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_');

        /// <summary>Files opened after typing this before, that are still there.</summary>
        private static List<SearchResult> Opened(string text)
        {
            var rows = new List<SearchResult>();
            foreach (var path in Picks.Files(text))
            {
                FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
                if (!info.Exists || RowFor(path) is { } known && InfoFor(known).Kind == RowKind.App)
                    continue;
                var time = info.LastWriteTimeUtc.ToFileTimeUtc();
                rows.Add(
                    new SearchResult(
                        "",
                        Mark(info.Name, text),
                        path,
                        info is FileInfo,
                        info is FileInfo f ? f.Length : -1,
                        new FILETIME { dwHighDateTime = (int)(time >> 32), dwLowDateTime = (int)time }
                    )
                );
                if (rows.Count == 2)
                    break;
            }

            return rows;
        }

        private static List<SearchResult> Build(Narrow asked, Wanted filter, Found found)
        {
            var text = asked.Text;
            var rows = new List<SearchResult>();
            var all = filter.All;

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

            if (asked.Typing != null)
            {
                Section("Filters", Narrow.Matching(asked.Typing).Select(f => FilterRow(f.Word, f.Finds, "")));
                if (asked.Typing == "/")
                {
                    Section("Type them anywhere", [
                        FilterRow(".pdf", "Files of one type", ""),
                        FilterRow(">100mb", "Bigger, or <1mb for smaller", ""),
                    ]);
                    Section("Drives", Narrow.Drives.Select(d => FilterRow(d.Letter.ToLowerInvariant(), d.Name, d.Free)));
                }

                return rows;
            }

            if (filter is { All: false, Apps: false, Files: false })
            {
                // By project, each project where its best chat is.
                foreach (var g in found.Chats.GroupBy(c => c.Group))
                    Section(g.Key, g.Select(c => ChatRow(c, text, showGroup: false)));
                return rows;
            }

            if (asked.List == "/game")
            {
                Section("Games", AppCatalog.GamesOnly(text, 80).Chunk(ShelfSize).Select(ShelfRow));
                return rows;
            }

            if ((all || filter.Files) && asked.Query.Length > 0)
            {
                Section("Best matches", found.Named);
                return rows; // a filter of files: only files
            }

            if (text.Length == 0)
            {
                if (all || filter.Apps)
                    Section("Apps", AppCatalog.Usual(all || filter.Chats || filter.Files ? 5 : 40).Select(a => AppRow(a, text)));
                if (all || filter.Chats)
                    Section("Recent chats", found.Chats.Select(c => ChatRow(c, text, showGroup: true)));
                return rows;
            }

            if (filter.Files || filter.Chats)
            {
                // Several filters at once: each has its part, and the files follow.
                if (filter.Apps)
                    Section("Apps", AppCatalog.Apps(text, 6).Select(a => AppRow(a, text)));
                Section("Best matches", found.Named);
                Section("Chats", found.Chats.Select(c => ChatRow(c, text, showGroup: true)));
                return rows;
            }

            var apps = AppCatalog.Apps(text, all ? 24 : 60);
            var settings = AppCatalog.Settings(text, all ? 2 : 20);
            var folders = found
                .Named.Where(r => !r.IsFile)
                .Select(r => (Row: r, Score: AppCatalog.Score(r.FileName, text)))
                .OrderByDescending(r => r.Score)
                .Select(r => r.Row);
            // Copies of one file in many folders would fill the section: keep the newest of each name.
            var documents = found
                .Named.Where(r => r.IsFile && NamedSo(r.FileName, text))
                .OrderByDescending(r => AppCatalog.Score(r.FileName, text) >= 58); // the newest first within each
            var seen = found.Opened.Select(r => r.FullPathAndFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Everything marks the file type as well, which nobody typed.
            IEnumerable<SearchResult> Few(IEnumerable<SearchResult> some, int most) =>
                some.Where(r => !seen.Contains(r.FullPathAndFileName))
                    .DistinctBy(Name, StringComparer.OrdinalIgnoreCase)
                    .Take(most)
                    .Select(r => r with { HighlightedFileName = Mark(r.FileName, text) });

            // Several games that match well stand on a shelf together.
            var games = all && text.Length > 1
                ? apps.Where(a => AppCatalog.IsGame(a) && AppCatalog.Rank(a, text) >= 45).Take(ShelfSize).ToList()
                : [];
            if (games.Count >= ShelfFrom)
                apps = apps.Except(games).ToList();
            else
                games = [];
            if (all)
                apps = apps.Take(4).ToList();

            var quick = all ? Quick.Try(text, DateTime.Now) : null;
            var ask = all && RetarvisLink.CanAsk ? AskRow(text) : null;
            var askFirst =
                LooksLikeAQuestion(text)
                || apps.Count + games.Count + settings.Count + found.Named.Count + found.Files == 0;

            if (quick is { } known)
                Section("Answer", [AnswerRow(text, known.Answer, known.Detail)]);
            else if (all && Answers.Wanted(text))
                Section("Answer", [Answers.Row(text)]);
            if (ask != null && askFirst)
                Section("Ask", [ask]);

            double Best(IEnumerable<AppEntry> some) =>
                some.Take(1).Sum(a => AppCatalog.Rank(a, text) + Picks.Bonus(text, a.Path));
            var ours = new List<(double Best, Action Add)>
            {
                // On a tie the first stays first.
                (Best(apps) + 0.2, () => Section("Apps", apps.Select(a => AppRow(a, text)))),
                (Best(games) + 0.1, () => Section("Games", games.Count > 0 ? [ShelfRow(games)] : [])),
                (Best(settings), () => Section("Settings", settings.Select(a => AppRow(a, text)))),
            };
            foreach (var (_, add) in ours.OrderByDescending(o => o.Best))
                add();

            Section("Opened before", found.Opened);
            Section("Folders", Few(folders, 3));
            Section("Documents", Few(documents, 5));
            if (ask != null && !askFirst)
                Section("Ask", [ask]);
            Section("Chats", found.Chats.Select(c => ChatRow(c, text, showGroup: true)));
            return rows;
        }

        private static string Name(SearchResult row) => row.FileName;

        /// <summary>False when only the file type matched: "cs" isn't after every .csv.</summary>
        public static bool NamedSo(string file, string text)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            return text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Any(w => name.Contains(Path.GetFileNameWithoutExtension(w), StringComparison.OrdinalIgnoreCase));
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

        private static SearchResult ShelfRow(IReadOnlyList<AppEntry> games) =>
            Row("Games", $@"retarvis:shelf\{games[0].Game}", new RowInfo { Kind = RowKind.Shelf, Games = games });

        public static SearchResult AnswerRow(string question, string answer, string source) =>
            Row(
                "Answer",
                @"retarvis:answer\" + question.Replace('\\', ' '),
                new RowInfo
                {
                    Kind = RowKind.Answer,
                    Question = question,
                    Text = answer,
                    Source = source,
                    Answered = answer.Length > 0,
                }
            );

        private static SearchResult FilterRow(string word, string finds, string right) =>
            Row(word, @"retarvis:filter\" + word, new RowInfo { Kind = RowKind.Filter, Detail = finds, Right = right, Text = word });

        private static SearchResult AppRow(AppEntry app, string text)
        {
            var row = Row(
                Mark(app.Name, text),
                app.Path,
                new RowInfo { Kind = RowKind.App, Right = app.Right, Text = app.Name }
            );
            AppIcons.Apply(row, app);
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
            var row = new SearchResult("", marked, path, true, -1, default);
            Info.Add(row, info);
            if (ByPath.Count > 2000)
                ByPath.Clear();
            ByPath[path] = row;
            return row;
        }

        private static RowInfo InfoOrNew(SearchResult row) => Info.GetValue(row, _ => new RowInfo());

        private static IList<SearchResult> Headed(IList<SearchResult> page, int from)
        {
            if (Asked().Asked.Query.Contains("ext:"))
                page = page.Select(r => r with { HighlightedFileName = PlainType(r.HighlightedFileName) }).ToList();
            if (from == 0 && page.Count > 0)
                InfoOrNew(page[0]).Header = "Files";
            return page;
        }

        /// <summary>*marked* without the marks in its file type, which a filter found and nobody typed.</summary>
        public static string PlainType(string marked)
        {
            var dot = marked.LastIndexOf('.');
            if (dot < 0)
                return marked;
            var name = marked[..dot];
            return name + (name.Count(ch => ch == '*') % 2 == 1 ? "*" : "") + marked[dot..].Replace("*", "");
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

        private void Remember(Recent recent)
        {
            lock (_lock)
            {
                _recent.RemoveAll(r => r.Query == recent.Query);
                _recent.Add(recent);
                if (_recent.Count > 8)
                    _recent.RemoveAt(0);
            }
        }

        private Recent? Recall(SearchQuery query)
        {
            var (_, filter) = Asked();
            if (!filter.Ours)
                return null;
            lock (_lock)
            {
                foreach (var r in _recent)
                    if (r.Query == query)
                        return r;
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

        public static void Apply(SearchResult row, AppEntry app)
        {
            var images = ResultImageCache.Get(row);
            var path = row.FullPathAndFileName;
            if (Cache.TryGetValue(path, out var icon))
            {
                images.SetFixedIcon(icon);
                return;
            }

            images.SetFixedIcon(Blank);
            if (path.StartsWith("ms-settings:", StringComparison.Ordinal))
                return;
            Task.Run(() =>
            {
                var from = app.Icon.Length > 0 ? app.Icon : app.Game.Length > 0 ? Games.IconFile(app.Game) : path;
                if (from.Length == 0 || ThumbnailProvider.GetImage(from, 32) is not { } loaded)
                    return;
                Cache[path] = loaded;
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => images.SetFixedIcon(loaded));
            });
        }
    }
}
