using System;
using System.Windows.Input;
using NHotkey;
using NHotkey.Wpf;
using NLog;

namespace EverythingToolbar.Services
{
    public class GlobalShortcutListener
    {
        private const string HotkeyName = "EverythingToolbarHotkey";
        private static readonly ILogger Logger = ToolbarLogger.GetLogger<GlobalShortcutListener>();

        private readonly ISettings _settings;
        private Action? _handler;

        public GlobalShortcutListener(ISettings settings)
        {
            _settings = settings;
        }

        public bool IsEnabled
        {
            get => HotkeyManager.Current.IsEnabled;
            set => HotkeyManager.Current.IsEnabled = value;
        }

        public void Initialize(Action handler)
        {
            _handler = handler;

            var shortcutKey = (Key)_settings.ShortcutKey;
            var shortcutModifiers = (ModifierKeys)_settings.ShortcutModifiers;

            if (shortcutKey == Key.None && shortcutModifiers == ModifierKeys.None)
                return;

            Retarvis.Shortcut.Start(Register);
        }

        /// <summary>Sets the shortcut. Otherwise says why not, and the one before stays.</summary>
        public string? Change(Key key, ModifierKeys modifiers)
        {
            if (key == Key.None && modifiers == ModifierKeys.None)
            {
                HotkeyManager.Current.Remove(HotkeyName);
                Retarvis.Shortcut.Off();
                UpdateSettings(key, modifiers);
                return null;
            }

            var why = Retarvis.Shortcut.Change(key, modifiers, Register);
            if (why == null)
                UpdateSettings(key, modifiers);
            return why;
        }

        private bool Register(Key key, ModifierKeys modifiers)
        {
            try
            {
                HotkeyManager.Current.AddOrReplace(HotkeyName, key, modifiers, (_, _) => _handler?.Invoke());
                return true;
            }
            catch (HotkeyAlreadyRegisteredException e)
            {
                Logger.Info(e, "Failed to register hotkey {0} with modifiers {1}", key, modifiers);
                return false;
            }
        }

        public void UpdateSettings(Key key, ModifierKeys mods)
        {
            _settings.ShortcutKey = (int)key;
            _settings.ShortcutModifiers = (int)mods;
        }

        public void Disable()
        {
            HotkeyManager.Current.Remove(HotkeyName);
        }
    }
}
