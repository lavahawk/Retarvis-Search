using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using EverythingToolbar.Controls;

namespace EverythingToolbar.Retarvis
{
    /// <summary>
    /// The key that opens search. When another program has it, the setting stays as the user made it, a free key
    /// stands in until the next start, and the user is told once who has it.
    /// </summary>
    public static class Shortcut
    {
        private static readonly (Key Key, ModifierKeys Mods)[] StandIns =
        [
            (Key.Space, ModifierKeys.Alt | ModifierKeys.Shift),
            (Key.Space, ModifierKeys.Control | ModifierKeys.Shift),
        ];

        // What opens search now; differs from the setting only while a stand-in is used.
        private static (Key Key, ModifierKeys Mods) _now;

        private static ISettings Settings => Ioc.Default.GetRequiredService<ISettings>();
        private static (Key Key, ModifierKeys Mods) Wanted => ((Key)Settings.ShortcutKey, (ModifierKeys)Settings.ShortcutModifiers);
        private static string ToldFile => Path.Combine(ConfigPaths.GetConfigDirectory(), "shortcut-told.txt");

        /// <summary>At start. *register* tries a key and says whether Windows gave it.</summary>
        public static void Start(Func<Key, ModifierKeys, bool> register)
        {
            var wanted = Wanted;
            _now = default;
            if (register(wanted.Key, wanted.Mods))
            {
                _now = wanted;
                File.Delete(ToldFile);
                return;
            }

            _now = StandIns.FirstOrDefault(k => k != wanted && register(k.Key, k.Mods));
            var name = Name(wanted.Key, wanted.Mods);
            var said = Taken(wanted.Key, wanted.Mods) + (_now.Key == Key.None ? "" : $" {Name(_now.Key, _now.Mods)} opens search for now.");
            ToolbarLogger.GetLogger("Shortcut").Warn(said);
            if (File.Exists(ToldFile) && File.ReadAllText(ToldFile) == name)
                return;
            File.WriteAllText(ToldFile, name);
            // Later: the box holds up whoever opens it, and the window isn't set up yet.
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(
                () => FluentMessageBox.CreateError(said + "\n\nYou can pick another in Settings, under Shortcuts.", "Retarvis Search").ShowDialogAsync(),
                DispatcherPriority.ApplicationIdle
            );
        }

        /// <summary>Uses this key from now on. Otherwise says why not, and the one before stays.</summary>
        public static string? Change(Key key, ModifierKeys mods, Func<Key, ModifierKeys, bool> register)
        {
            if (Refused(key, mods) is { } why)
                return why;
            if (!register(key, mods))
            {
                if (_now.Key != Key.None)
                    register(_now.Key, _now.Mods);
                return Taken(key, mods);
            }

            _now = (key, mods);
            File.Delete(ToldFile);
            return null;
        }

        public static void Off() => _now = default;

        /// <summary>For Retarvis's settings window: which key it is, after setting it when asked to.</summary>
        public static JsonObject Answer(JsonObject asked)
        {
            if ((bool?)asked["set"] == true)
            {
                var vk = (int?)asked["vk"] ?? 0;
                var key = KeyInterop.KeyFromVirtualKey(vk);
                if (vk == 0 || key != Key.None)
                    Ioc.Default.GetRequiredService<GlobalShortcutListener>()
                        .Change(key, vk == 0 ? ModifierKeys.None : (ModifierKeys)((int?)asked["mods"] ?? 0));
            }

            var wanted = Wanted;
            return new JsonObject
            {
                ["vk"] = KeyInterop.VirtualKeyFromKey(wanted.Key),
                ["mods"] = (int)wanted.Mods,
                ["ok"] = _now == wanted,
                ["now_vk"] = KeyInterop.VirtualKeyFromKey(_now.Key),
                ["now_mods"] = (int)_now.Mods,
            };
        }

        /// <summary>What the settings page shows under the key: what is wrong with it, or nothing.</summary>
        public static string Status() =>
            _now == Wanted ? ""
            : Taken(Wanted.Key, Wanted.Mods) + (_now.Key == Key.None ? "" : $" {Name(_now.Key, _now.Mods)} opens search for now.");

        /// <summary>Why this can't be a shortcut at all. Retarvis has the same rules (shortcuts.py).</summary>
        public static string? Refused(Key key, ModifierKeys mods)
        {
            if (KeyInterop.VirtualKeyFromKey(key) is 0 or 0xE7 or 0xFF)
                return "Windows doesn't recognise this key. In the keyboard's own software, set it to F13 or a shortcut.";
            if ((mods & ~ModifierKeys.Shift) == 0 && !WorksAlone(key))
                return $"{Name(key, mods)} is needed for typing. Add Ctrl, Alt or Win.";
            return null;
        }

        private static bool WorksAlone(Key key) =>
            key is (>= Key.F1 and <= Key.F24) or (>= Key.BrowserBack and <= Key.LaunchApplication2)
                or Key.Pause or Key.Scroll or Key.Snapshot or Key.Apps or Key.Help or Key.Cancel;

        public static string Name(Key key, ModifierKeys mods)
        {
            var parts = new List<string>();
            if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (key != Key.None) parts.Add(KeyName(key));
            return string.Join("+", parts);
        }

        public static string KeyName(Key key)
        {
            if (key is >= Key.D0 and <= Key.D9)
                return ((char)('0' + (key - Key.D0))).ToString();
            var name = key switch
            {
                Key.Return => "Enter",
                Key.Escape => "Esc",
                Key.Prior => "Page Up",
                Key.Next => "Page Down",
                Key.Snapshot => "Print Screen",
                Key.Scroll => "Scroll Lock",
                Key.Apps => "Menu",
                Key.MediaPlayPause => "Play/Pause",
                Key.LaunchApplication1 => "Computer",
                Key.LaunchApplication2 => "Calculator",
                Key.LaunchMail => "Mail",
                _ => key.ToString(),
            };
            if (!name.StartsWith("Oem", StringComparison.Ordinal))
                return name;
            var printed = (char)(MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(key), 2) & 0xFFFF); // on this keyboard
            return char.IsControl(printed) ? name : printed.ToString();
        }

        private static string Taken(Key key, ModifierKeys mods)
        {
            var who = PowerToys(key, mods) ?? (mods.HasFlag(ModifierKeys.Windows) ? "Windows or another program" : "another program");
            return $"{Name(key, mods)} is already used by {who}.";
        }

        /// <summary>Windows doesn't say who has a key; PowerToys, which has many, keeps them in its settings.</summary>
        private static string? PowerToys(Key key, ModifierKeys mods)
        {
            if (FindWindow("PToyTrayIconWindow", null) == IntPtr.Zero)
                return null;
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var home = Path.Combine(local, "Microsoft", "PowerToys");
            var vk = KeyInterop.VirtualKeyFromKey(key);
            foreach (var (tool, on) in Read(Path.Combine(home, "settings.json"))?["enabled"] as JsonObject ?? [])
            {
                if (on?.GetValueKind() != JsonValueKind.True)
                    continue;
                if (tool == "CmdPal")
                {
                    var file = Path.Combine(local, @"Packages\Microsoft.CommandPalette_8wekyb3d8bbwe\LocalState\settings.json");
                    var its = Read(file)?["Hotkey"] ?? new JsonObject { ["win"] = true, ["alt"] = true, ["code"] = 0x20 };
                    if (Uses(its, vk, mods))
                        return "PowerToys Command Palette";
                }
                else if (Uses(Read(Path.Combine(home, tool, "settings.json"))?["properties"], vk, mods))
                {
                    return tool.StartsWith("PowerToys", StringComparison.Ordinal) ? tool : "PowerToys " + tool;
                }
            }

            return null;
        }

        private static JsonNode? Read(string file)
        {
            try
            {
                return JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }

        /// <summary>"Default…" entries are only what its Reset button goes back to.</summary>
        private static bool Uses(JsonNode? node, int vk, ModifierKeys mods)
        {
            if (node is JsonArray list)
                return list.Any(n => Uses(n, vk, mods));
            if (node is not JsonObject tree)
                return false;
            if (!tree.ContainsKey("code"))
                return tree.Any(p => !p.Key.StartsWith("Default", StringComparison.Ordinal) && Uses(p.Value, vk, mods));
            bool Held(string name) => tree[name]?.GetValueKind() == JsonValueKind.True;
            var held = (Held("ctrl") ? ModifierKeys.Control : 0) | (Held("win") ? ModifierKeys.Windows : 0)
                | (Held("alt") ? ModifierKeys.Alt : 0) | (Held("shift") ? ModifierKeys.Shift : 0);
            return held == mods && tree["code"]?.GetValueKind() == JsonValueKind.Number && (int)tree["code"]! == vk;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string name, string? title);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint code, uint type);
    }
}
