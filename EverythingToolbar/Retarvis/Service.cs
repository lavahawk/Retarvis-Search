using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.DependencyInjection;

namespace EverythingToolbar.Retarvis
{
    /// <summary>
    /// The other direction of the link: Retarvis finds and opens things here for the user, over a pipe only this
    /// user's programs can reach.
    /// find {text, limit} -> rows; open {what} -> opens a path from an earlier find, or the app of that name;
    /// show {text} -> the window with it in the search box, also for "Search with Retarvis" in Explorer;
    /// shortcut {set, vk, mods} -> the key that opens search, changed first when "set" is true.
    /// </summary>
    public static class Service
    {
        // Something a model found is not a reason to run it: these open only as installed apps.
        private static readonly HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta",
            ".msi", ".msp", ".msix", ".appx", ".appinstaller", ".application", ".appref-ms", ".scr", ".pif", ".cpl",
            ".msc", ".reg", ".lnk", ".url", ".jar", ".py", ".pyw", ".sh", ".gadget", ".settingcontent-ms",
        };

        private static readonly ConcurrentDictionary<string, bool> Found = new(StringComparer.OrdinalIgnoreCase);

        private static string Pipe =>
            Environment.GetEnvironmentVariable("RETARVIS_SEARCH_PIPE") is { Length: > 0 } other ? other : "RetarvisSearch";

        public static void Start() => _ = Task.Run(ListenAsync);

        private static async Task ListenAsync()
        {
            while (System.Windows.Application.Current == null)
                await Task.Delay(100);
            while (true)
            {
                try
                {
                    await using var pipe = new NamedPipeServerStream(
                        Pipe,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Message,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance
                    );
                    while (true)
                    {
                        await pipe.WaitForConnectionAsync();
                        await ReplyAsync(pipe);
                        pipe.Disconnect();
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    // Another copy has the pipe, or the caller went away.
                    await Task.Delay(1000);
                }
            }
        }

        private static async Task ReplyAsync(NamedPipeServerStream pipe)
        {
            using var limit = new CancellationTokenSource(6000);
            JsonObject reply;
            try
            {
                using var asked = new MemoryStream();
                var buffer = new byte[8192];
                do
                {
                    var n = await pipe.ReadAsync(buffer, limit.Token);
                    if (n == 0)
                        return;
                    asked.Write(buffer, 0, n);
                } while (!pipe.IsMessageComplete && asked.Length < 65536);

                // Everything's window messages need the app's own thread, as when somebody types.
                var said = JsonNode.Parse(asked.ToArray()) as JsonObject;
                reply = await System.Windows.Application.Current.Dispatcher
                    .InvokeAsync(() => AnswerAsync(said, limit.Token))
                    .Task.Unwrap();
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
            {
                ToolbarLogger.GetLogger("Service").Error(e, "A search for Retarvis failed.");
                reply = Error("bad request");
            }
            catch (OperationCanceledException)
            {
                reply = Error("The search took too long.");
            }

            try
            {
                using var send = new CancellationTokenSource(3000);
                await pipe.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(reply), send.Token);
                await pipe.ReadAsync(new byte[1], send.Token); // until the caller has read it and closed
            }
            catch (Exception e) when (e is IOException or OperationCanceledException) { }
        }

        private static JsonObject Error(string text) => new() { ["error"] = text };

        private static async Task<JsonObject> AnswerAsync(JsonObject? asked, CancellationToken cancel)
        {
            AppCatalog.Refresh();
            var text = ((string?)asked?["text"] ?? "").Trim();
            switch ((string?)asked?["action"])
            {
                case "find" when text.Length > 0:
                    return await FindAsync(text, Math.Clamp((int?)asked!["limit"] ?? 10, 1, 40), cancel);
                case "open" when text.Length > 0:
                    return await OpenAsync(text, cancel);
                case "show":
                    RightClick.Open(text);
                    return new JsonObject { ["ok"] = true };
                case "shortcut":
                    return Shortcut.Answer(asked!);
                default:
                    return Error("bad request");
            }
        }

        /// <summary>From a second start of this program: hands what was clicked to the one that runs.</summary>
        public static bool Show(string clicked, int waitMs)
        {
            _ = AllowSetForegroundWindow(-1); // the click was here, the window is the other's
            for (var end = Environment.TickCount64 + waitMs; ; Thread.Sleep(100))
            {
                try
                {
                    using var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut);
                    pipe.Connect(300);
                    pipe.ReadMode = PipeTransmissionMode.Message;
                    pipe.Write(JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["action"] = "show", ["text"] = clicked }));
                    var reply = new byte[256];
                    return pipe.Read(reply, 0, reply.Length) > 0;
                }
                catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
                {
                    if (Environment.TickCount64 > end)
                        return false;
                }
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int process);

        private static async Task<JsonObject> FindAsync(string text, int limit, CancellationToken cancel)
        {
            var asked = Narrow.Read(text);
            var rows = new JsonArray();
            if (asked.Query.Length == 0)
                foreach (var app in Named(asked).Take(limit).Select(a => a.App))
                    rows.Add(Row(KindOf(app), app.Name, app.Path));

            var total = 0;
            if (asked.List.Length == 0 && rows.Count < limit)
            {
                var client = (RetarvisClient)Ioc.Default.GetRequiredService<IEverythingClient>();
                var (files, count) = await client.FindFilesAsync(asked, limit - rows.Count, cancel);
                total = count;
                foreach (var f in files)
                {
                    var row = Row(f.IsFile ? "file" : "folder", f.FileName, f.FullPathAndFileName);
                    if (RetarvisClient.Changed(f) is > 0 and var ticks && ticks < DateTime.MaxValue.ToFileTimeUtc())
                        row["changed"] = DateTime.FromFileTime(ticks).ToString("yyyy-MM-dd HH:mm");
                    if (f.IsFile && f.FileSize >= 0)
                        row["size"] = f.FileSize;
                    rows.Add(row);
                }
            }

            return new JsonObject { ["rows"] = rows, ["files"] = total };
        }

        private static IEnumerable<(AppEntry App, double Rank)> Named(Narrow asked)
        {
            var apps = asked.List == "/game" ? AppCatalog.GamesOnly(asked.Text, 40) : AppCatalog.Apps(asked.Text, 8);
            return apps.Concat(asked.List.Length == 0 ? AppCatalog.Settings(asked.Text, 3) : [])
                .Select(a => (App: a, Rank: AppCatalog.Rank(a, asked.Text)))
                .OrderByDescending(a => asked.Text.Length > 0 ? a.Rank : 0);
        }

        private static string KindOf(AppEntry app) =>
            app.Right == "Steam, not installed" ? "game, not installed"
            : AppCatalog.IsGame(app) ? "game"
            : app.Path.StartsWith("ms-settings:", StringComparison.Ordinal) ? "Windows settings page"
            : "app";

        private static JsonObject Row(string kind, string name, string path)
        {
            if (Found.Count > 2000)
                Found.Clear();
            Found[path] = kind is not ("file" or "folder");
            return new JsonObject { ["kind"] = kind, ["name"] = name, ["path"] = path };
        }

        private static async Task<JsonObject> OpenAsync(string what, CancellationToken cancel)
        {
            if (!Found.TryGetValue(what, out var isApp))
            {
                // By name: only when there is no doubt which.
                var named = Named(Narrow.Read(what)).Take(2).ToList();
                if (!IsClear(named))
                {
                    var found = await FindAsync(what, 8, cancel);
                    found["error"] = "Not clear which one. Open one of these by its path, or ask.";
                    return found;
                }

                (what, isApp) = (named[0].App.Path, true);
            }

            if (!isApp && !File.Exists(what) && !Directory.Exists(what))
                return Error("It isn't there any more.");
            if (!isApp && !Directory.Exists(what) && Programs.Contains(Path.GetExtension(what)))
                return Error("That is a program or script, not an installed app. The user has to start it.");
            try
            {
                new Services.FileLauncherAdapter().Open(what);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
            {
                return Error("Windows couldn't open it: " + e.Message);
            }

            if (isApp)
                AppCatalog.Used(what);
            return new JsonObject { ["opened"] = AppCatalog.NameOf(what) ?? Path.GetFileName(what.TrimEnd('\\')) };
        }

        /// <summary>The first is what was named, installed, and well ahead of the next.</summary>
        public static bool IsClear(IReadOnlyList<(AppEntry App, double Rank)> named) =>
            named.Count > 0
            && named[0].Rank >= 45
            && named[0].App.Right != "Steam, not installed"
            && (named.Count == 1 || named[0].Rank - named[1].Rank >= 10);
    }
}
