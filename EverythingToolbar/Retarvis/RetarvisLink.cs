using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace EverythingToolbar.Retarvis
{
    public sealed record Chat(string Id, string Title, string Group, string Ago, string Snippet);

    public sealed record Turn(bool Mine, string Text);

    /// <summary>
    /// The only connection to Retarvis: a local named pipe. The search app works without it.
    /// An older Retarvis takes any text it is sent for a question to the AI, so no text is sent until it has
    /// answered search_info.
    /// </summary>
    public static class RetarvisLink
    {
        private static readonly string Pipe =
            Environment.GetEnvironmentVariable("RETARVIS_PIPE") is { Length: > 0 } other ? other : "RetarvisIPC";
        private static DateTime _checked = DateTime.MinValue;
        private static DateTime _restUntil = DateTime.MinValue;
        private static readonly SemaphoreSlim Checking = new(1, 1);

        public static bool Ready { get; private set; }

        /// <summary>This Retarvis answers short questions here. An older one would open a chat with each.</summary>
        public static bool Answers { get; private set; }

        /// <summary>This Retarvis can hide and delete chats from here.</summary>
        public static bool EditsChats { get; private set; }

        private static int _orbWaits;

        /// <summary>Raised with Retarvis's theme colours, from a background thread.</summary>
        public static event Action<JsonObject>? ThemeReceived;

        public static string ExePath { get; private set; } = LoadExe();

        public static bool CanAsk => Ready || File.Exists(ExePath);

        private static string ExeFile => Path.Combine(ConfigPaths.GetConfigDirectory(), "retarvis.txt");

        private static string LoadExe()
        {
            try
            {
                return File.Exists(ExeFile) ? File.ReadAllText(ExeFile).Trim() : "";
            }
            catch (IOException)
            {
                return "";
            }
        }

        public static async Task<bool> CheckAsync(bool force = false)
        {
            if (!force && DateTime.UtcNow - _checked < TimeSpan.FromSeconds(20))
                return Ready;

            await Checking.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!force && DateTime.UtcNow - _checked < TimeSpan.FromSeconds(20))
                    return Ready;

                var info = await RequestAsync(new JsonObject { ["action"] = "search_info", ["exe"] = Environment.ProcessPath }, 1500).ConfigureAwait(false);
                Ready = info?["theme"] is JsonObject;
                Answers = Ready && Yes(info, "answers");
                EditsChats = Ready && Yes(info, "edit_chats");
                _checked = DateTime.UtcNow;
                if (!Ready)
                    return false;

                var exe = (string?)info!["exe"] ?? "";
                if (exe.Length > 0 && exe != ExePath)
                {
                    ExePath = exe;
                    Directory.CreateDirectory(ConfigPaths.GetConfigDirectory());
                    File.WriteAllText(ExeFile, exe);
                }

                var theme = (JsonObject)info["theme"]!;
                // Retarvis is still drawing the orb of a new theme: fetch it when it's done.
                if (theme["orb_soon"] == null)
                    _orbWaits = 0;
                else if (_orbWaits++ < 4)
                    _ = Task.Delay(6000).ContinueWith(_ => CheckAsync(force: true), TaskScheduler.Default);
                ThemeReceived?.Invoke(theme);
                return true;
            }
            catch (IOException)
            {
                return Ready;
            }
            finally
            {
                Checking.Release();
            }
        }

        public static async Task<List<Chat>> ChatsAsync(string text, int limit, int timeoutMs)
        {
            var chats = new List<Chat>();
            if (!Ready || DateTime.UtcNow < _restUntil)
                return chats;

            var reply = await RequestAsync(
                    new JsonObject { ["action"] = "search_chats", ["text"] = text, ["limit"] = limit },
                    timeoutMs
                )
                .ConfigureAwait(false);
            if (reply?["chats"] is not JsonArray rows)
            {
                // Busy or gone: leave it alone for a moment so typing stays quick.
                _restUntil = DateTime.UtcNow.AddSeconds(3);
                _checked = DateTime.MinValue;
                return chats;
            }

            foreach (var r in rows)
                chats.Add(new Chat(Str(r, "id"), Str(r, "title"), Str(r, "group"), Str(r, "ago"), Str(r, "snippet")));
            return chats;
        }

        /// <summary>A short question's answer and where it is from; empty when Retarvis has none to give here.</summary>
        public static async Task<(string Said, string Source)> AnswerAsync(string text)
        {
            if (!Answers)
                return ("", "");
            var reply = await RequestAsync(new JsonObject { ["action"] = "search_answer", ["text"] = text }, 12000)
                .ConfigureAwait(false);
            return (Str(reply, "answer"), Str(reply, "source"));
        }

        public static async Task<(string Title, List<Turn> Turns)?> ChatAsync(string id)
        {
            var reply = await RequestAsync(new JsonObject { ["action"] = "search_chat", ["id"] = id }, 4000)
                .ConfigureAwait(false);
            if (reply?["turns"] is not JsonArray rows)
                return null;

            var turns = new List<Turn>();
            foreach (var t in rows)
                turns.Add(new Turn(Str(t, "role") == "user", Str(t, "text")));
            return (Str(reply, "title"), turns);
        }

        public static async Task<bool> OpenChatAsync(string id) =>
            Ok(await RequestAsync(new JsonObject { ["action"] = "search_open", ["id"] = id }, 5000));

        /// <summary>Takes a chat out of the lists. It stays under Hidden in Retarvis's Conversations.</summary>
        public static async Task<bool> HideChatAsync(string id) =>
            Ok(await RequestAsync(new JsonObject { ["action"] = "search_hide", ["id"] = id }, 5000));

        public static async Task<bool> DeleteChatAsync(string id) =>
            Ok(await RequestAsync(new JsonObject { ["action"] = "search_delete", ["id"] = id }, 5000));

        /// <summary>Sends text to a chat, or a new one. Starts Retarvis first when it isn't running.</summary>
        public static async Task<bool> SayAsync(string text, string chatId = "")
        {
            if (!await CheckAsync(force: true).ConfigureAwait(false) && !await StartAsync().ConfigureAwait(false))
                return false;

            var message = new JsonObject
            {
                ["action"] = "search_say",
                ["text"] = text,
                ["id"] = chatId,
            };
            return Ok(await RequestAsync(message, 5000).ConfigureAwait(false));
        }

        /// <summary>Selected text with what to do with it: "ask", "summarize", "explain", "translate", "proofread".</summary>
        public static async Task<bool> SendTextAsync(string action, string text)
        {
            if (!await CheckAsync(force: true).ConfigureAwait(false) && !await StartAsync().ConfigureAwait(false))
                return false;
            return await SendAsync(new JsonObject { ["action"] = action, ["text"] = text, ["source"] = "selection" })
                .ConfigureAwait(false);
        }

        /// <summary>Puts files in Retarvis's message box, for the user to type the question.</summary>
        public static async Task<bool> AttachAsync(params string[] files)
        {
            if (!await CheckAsync(force: true).ConfigureAwait(false) && !await StartAsync().ConfigureAwait(false))
                return false;

            var list = new JsonArray();
            foreach (var f in files)
                list.Add(f);
            return await SendAsync(new JsonObject { ["action"] = "attach", ["files"] = list }).ConfigureAwait(false);
        }

        public static Task<bool> ListenAsync() => SendAsync(new JsonObject { ["action"] = "activate" });

        private static async Task<bool> StartAsync()
        {
            if (!File.Exists(ExePath))
                return false;
            // Running but too old, or mid-start: a second copy would only get in its way.
            if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExePath)).Length == 0)
                Process.Start(
                    new ProcessStartInfo(ExePath)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(ExePath),
                    }
                );

            for (var i = 0; i < 45; i++)
            {
                await Task.Delay(1000).ConfigureAwait(false);
                if (await CheckAsync(force: true).ConfigureAwait(false))
                    return true;
            }

            return false;
        }

        private static bool Ok(JsonObject? reply) => Yes(reply, "ok");

        private static bool Yes(JsonObject? reply, string key) =>
            reply?[key] is JsonValue v && v.TryGetValue(out bool yes) && yes;

        private static string Str(JsonNode? node, string key) => (string?)node?[key] ?? "";

        private static async Task<bool> SendAsync(JsonObject message)
        {
            try
            {
                using var cancel = new CancellationTokenSource(3000);
                await using var pipe = await ConnectAsync(cancel.Token).ConfigureAwait(false);
                await pipe.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(message), cancel.Token).ConfigureAwait(false);
                pipe.WaitForPipeDrain();
                return true;
            }
            catch (Exception e) when (IsPipeTrouble(e))
            {
                return false;
            }
        }

        private static async Task<JsonObject?> RequestAsync(JsonObject message, int timeoutMs)
        {
            message["request_id"] = Guid.NewGuid().ToString("N");
            try
            {
                using var cancel = new CancellationTokenSource(timeoutMs);
                await using var pipe = await ConnectAsync(cancel.Token).ConfigureAwait(false);
                await pipe.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(message), cancel.Token).ConfigureAwait(false);

                using var reply = new MemoryStream();
                var buffer = new byte[65536];
                do
                {
                    var n = await pipe.ReadAsync(buffer, cancel.Token).ConfigureAwait(false);
                    if (n == 0)
                        break;
                    reply.Write(buffer, 0, n);
                } while (!pipe.IsMessageComplete);

                return reply.Length == 0
                    ? null
                    : JsonNode.Parse(reply.ToArray())?["response"] as JsonObject;
            }
            catch (Exception e) when (IsPipeTrouble(e))
            {
                return null;
            }
        }

        private static async Task<NamedPipeClientStream> ConnectAsync(CancellationToken cancel)
        {
            var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(250, cancel).ConfigureAwait(false);
                pipe.ReadMode = PipeTransmissionMode.Message;
                return pipe;
            }
            catch
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        private static bool IsPipeTrouble(Exception e) =>
            e
                is IOException
                    or TimeoutException
                    or OperationCanceledException
                    or UnauthorizedAccessException
                    or InvalidOperationException
                    or JsonException;
    }
}
