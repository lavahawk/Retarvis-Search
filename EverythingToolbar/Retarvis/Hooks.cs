using System;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.DependencyInjection;
using EverythingToolbar.Core.Data;
using EverythingToolbar.Core.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace EverythingToolbar.Retarvis
{
    /// <summary>Where upstream's code calls ours. See Retarvis/README.md for the list of places.</summary>
    internal static class Hooks
    {
        /// <summary>Puts our search, opener and dialogs in place of upstream's (the last registration wins).</summary>
        public static IServiceCollection AddRetarvis(this IServiceCollection services)
        {
            WriteFirstSettings();
            FilterProvider.Named = Mixed.Named;
            AppCatalog.Refresh();
            Service.Start();
            _ = System.Threading.Tasks.Task.Run(Engine.EnsureRunning);
            _ = System.Threading.Tasks.Task.Run(RightClick.Apply);
            return services
                .AddSingleton<DefaultFilterProvider>(sp => WithOurs(
                    new DefaultFilterProvider(sp.GetRequiredService<IFilterNames>(), sp.GetRequiredService<ISettings>())
                ))
                .AddSingleton<IEverythingClient>(sp => new RetarvisClient(sp.GetRequiredService<EverythingClientRouter>()))
                .AddSingleton<IFileLauncher>(_ => new Launcher(new FileLauncherAdapter()))
                .AddSingleton<IShellDialogs>(sp => new Dialogs(new ShellDialogsAdapter(sp.GetRequiredService<ThemeService>())));
        }

        // Upstream's defaults suit its taskbar pop-up; ours start from what E needs. Later changes are the user's.
        private static void WriteFirstSettings()
        {
            var dir = ConfigPaths.GetConfigDirectory();
            var file = Path.Combine(dir, "settings.ini");
            if (File.Exists(file))
                return;
            Directory.CreateDirectory(dir);
            File.WriteAllLines(
                file,
                [
                    "IsSetupAssistantDisabled=true",
                    "IsAnimationsDisabled=true",
                    "IsUpdateNotificationsEnabled=false",
                    "IsEnableHistory=false",
                    "PopupWidth=856",
                    "PopupHeight=696",
                    "MaxTabItems=6",
                    "SortBy=6",
                    "IsSortDescending=true",
                    "ShortcutModifiers=1",
                    "ShortcutKey=18",
                ]
            );
        }

        /// <summary>Apps, Documents and Chats beside All, ahead of the file types.</summary>
        private static DefaultFilterProvider WithOurs(DefaultFilterProvider provider)
        {
            var filters = provider.DefaultFilters;
            var documents = filters.FirstOrDefault(f => f.Macro == "doc");
            if (documents != null)
            {
                filters.Remove(documents);
                filters.Insert(1, new Filter { Name = "Documents", Search = documents.Search, Macro = documents.Macro });
            }

            filters.Insert(1, new Filter { Name = "Apps", Search = RetarvisClient.AppsFilter });
            filters.Insert(3, new Filter { Name = "Chats", Search = RetarvisClient.ChatsFilter });
            return provider;
        }

        /// <summary>Opens a row of ours. True when it was one; otherwise *path* is what to open.</summary>
        private static bool Open(ref string path)
        {
            var typed = Narrow.Read(Ioc.Default.GetRequiredService<SearchState>().SearchTerm).Text;
            var info = RetarvisClient.RowFor(path) is { } row ? RetarvisClient.InfoFor(row) : null;
            if (path.StartsWith("retarvis:", StringComparison.Ordinal))
            {
                switch (info?.Kind)
                {
                    case RowKind.Ask:
                        Shell.Report(RetarvisLink.SayAsync(info.Text));
                        return true;
                    case RowKind.Chat:
                        Shell.Report(RetarvisLink.OpenChatAsync(info.Id));
                        return true;
                    case RowKind.Answer when info.Answered:
                        Copy(info.Text);
                        return true;
                    case RowKind.Answer: // Enter came before the answer: Retarvis takes it from here
                        Shell.Report(RetarvisLink.SayAsync(info.Question));
                        return true;
                    case RowKind.Shelf when info.Games.Count > 0:
                        path = info.Games[info.At].Path;
                        break;
                    default:
                        return true;
                }
            }

            if (RetarvisClient.IsPseudo(path) || info?.Kind == RowKind.App)
                AppCatalog.Used(path);
            Picks.Add(typed, path);
            return false;
        }

        private static void Copy(string text)
        {
            try
            {
                System.Windows.Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // another program is holding the clipboard
            }
        }

        private sealed class Launcher(IFileLauncher inner) : IFileLauncher
        {
            public void Open(string path, string? workingDirectory = null)
            {
                if (!Hooks.Open(ref path))
                    inner.Open(path, RetarvisClient.IsPseudo(path) ? null : workingDirectory);
            }

            public void OpenAsAdmin(string path)
            {
                if (!Hooks.Open(ref path))
                    inner.OpenAsAdmin(path);
            }

            public void OpenWithArguments(string path, string arguments) => inner.OpenWithArguments(path, arguments);

            public void RunCommand(string commandLine, string? workingDirectory = null) =>
                inner.RunCommand(commandLine, workingDirectory);
        }

        // Folder, properties and "open with" need a file. On other rows they do nothing.
        private sealed class Dialogs(IShellDialogs inner) : IShellDialogs
        {
            public void OpenWith(string filePath) => OnFile(filePath, inner.OpenWith);

            public void OpenParentFolderAndSelect(string filePath) => OnFile(filePath, inner.OpenParentFolderAndSelect);

            public void ShowFileProperties(string filePath) => OnFile(filePath, inner.ShowFileProperties);

            public void ShowWindowsContextMenu(string filePath) => OnFile(filePath, inner.ShowWindowsContextMenu);

            public string? BrowseForFile(string filterLabel, string filterPattern, string? initialDirectory) =>
                inner.BrowseForFile(filterLabel, filterPattern, initialDirectory);

            private static void OnFile(string path, Action<string> action)
            {
                if (!RetarvisClient.IsPseudo(path))
                    action(path);
            }
        }
    }
}
