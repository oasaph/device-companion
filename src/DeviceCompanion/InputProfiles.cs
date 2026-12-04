// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace DeviceCompanion
{
    public enum MouseAction
    {
        PassThrough, Back, Forward, Copy, Paste, Undo, Redo, NextTab,
        PreviousTab, CloseTab, VolumeUp, VolumeDown, Mute, PlayPause,
        ZoomIn, ZoomOut, DesktopLeft, DesktopRight
    }

    [DataContract]
    public class AppProfile
    {
        [DataMember] public string Executable = "*";
        [DataMember] public MouseAction SideBack;
        [DataMember] public MouseAction SideForward;
        [DataMember] public MouseAction Middle;
        [DataMember] public MouseAction ShiftWheelUp = MouseAction.VolumeUp;
        [DataMember] public MouseAction ShiftWheelDown = MouseAction.VolumeDown;
        [DataMember] public MouseAction ShiftLeft = MouseAction.PreviousTab;
        [DataMember] public MouseAction ShiftRight = MouseAction.NextTab;
        [DataMember] public bool ShiftEnabled;
        [DataMember] public int ShiftButton = 1;
        [DataMember] public bool ReverseScroll;
        [DataMember] public int ScrollMultiplier = 1;
        [DataMember] public bool ShiftHorizontalScroll;

        [OnDeserializing]
        private void InitializeDefaults(StreamingContext context)
        {
            Executable = "*";
            ShiftWheelUp = MouseAction.VolumeUp;
            ShiftWheelDown = MouseAction.VolumeDown;
            ShiftLeft = MouseAction.PreviousTab;
            ShiftRight = MouseAction.NextTab;
            ShiftButton = 1;
            ScrollMultiplier = 1;
        }

        internal AppProfile Snapshot()
        {
            return (AppProfile)MemberwiseClone();
        }
    }

    [DataContract]
    public class CompanionSettings
    {
        [DataMember] public bool Enabled;
        [DataMember] public int LowBatteryThreshold = 20;
        [DataMember] public int ReconciliationSeconds = 30;
        [DataMember] public bool LiveUpdates = true;
        [DataMember] public bool ProfileFeedback = true;
        [DataMember] public string Language = "system";
        [DataMember] public string Theme = "system";
        [DataMember] public List<AppProfile> Profiles = new List<AppProfile> { new AppProfile() };
        [DataMember] public List<string> AddedDevices = new List<string>();
        [DataMember] public List<string> DeclinedDevices = new List<string>();

        public static string SettingsPath
        {
            get
            {
                return Path.Combine(AppPaths.DataDirectory, "settings.json");
            }
        }

        [OnDeserializing]
        private void InitializeDefaults(StreamingContext context)
        {
            Enabled = false;
            LowBatteryThreshold = 20;
            ReconciliationSeconds = 30;
            LiveUpdates = true;
            ProfileFeedback = true;
            Language = "system";
            Theme = "system";
            Profiles = new List<AppProfile> { new AppProfile() };
            AddedDevices = new List<string>();
            DeclinedDevices = new List<string>();
        }

        public static CompanionSettings Load() => Load(SettingsPath);

        internal static CompanionSettings Load(string path)
        {
            if (!File.Exists(path)) return new CompanionSettings();
            try
            {
                CompanionSettings settings;
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    settings = (CompanionSettings)new DataContractJsonSerializer(typeof(CompanionSettings)).ReadObject(stream);
                }
                if (settings == null) throw new InvalidDataException(L.Get("Core.SettingsNull"));
                // A stale or hand-edited language code must not discard otherwise valid profiles.
                if (!IsSupportedLanguage(settings.Language)) settings.Language = "system";
                if (!IsSupportedTheme(settings.Theme)) settings.Theme = "system";
                settings.Validate();
                return settings;
            }
            catch (SerializationException ex)
            {
                throw new InvalidDataException(L.Get("Core.SettingsInvalid", path), ex);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException(L.Get("Core.SettingsInvalid", path), ex);
            }
        }

        public void Save() => Save(SettingsPath);

        internal void Save(string path)
        {
            Validate();
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, "settings." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(CompanionSettings)).WriteObject(stream, this);
                    stream.Flush(true);
                }
                // Never delete the destination first: a failed save leaves the old settings intact.
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        internal void Validate()
        {
            if (!IsSupportedLanguage(Language))
                throw new InvalidDataException(L.Get("Core.LanguageInvalid"));
            if (!IsSupportedTheme(Theme))
                throw new InvalidDataException(L.Get("Core.ThemeInvalid"));
            if (LowBatteryThreshold < 1 || LowBatteryThreshold > 100)
                throw new InvalidDataException(L.Get("Core.ThresholdInvalid"));
            if (ReconciliationSeconds < 5 || ReconciliationSeconds > 300)
                throw new InvalidDataException(L.Get("Core.ReconciliationInvalid"));
            if (Profiles == null || Profiles.Count == 0)
                throw new InvalidDataException(L.Get("Core.FallbackRequired"));
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ValidateDeviceDecisions();
            foreach (AppProfile profile in Profiles)
            {
                if (profile == null || !ProfileMapping.IsExecutableName(profile.Executable))
                    throw new InvalidDataException(L.Get("Core.ExecutableInvalid"));
                if (!names.Add(profile.Executable))
                    throw new InvalidDataException(L.Get("Core.DuplicateProfile", profile.Executable));
                if (profile.ShiftButton != 1 && profile.ShiftButton != 2)
                    throw new InvalidDataException(L.Get("Core.ShiftButtonInvalid"));
                if (profile.ScrollMultiplier < 1 || profile.ScrollMultiplier > 5)
                    throw new InvalidDataException(L.Get("Core.ScrollMultiplierInvalid"));
                if (!ValidAction(profile.SideBack) || !ValidAction(profile.SideForward) ||
                    !ValidAction(profile.Middle) || !ValidAction(profile.ShiftWheelUp) ||
                    !ValidAction(profile.ShiftWheelDown) || !ValidAction(profile.ShiftLeft) ||
                    !ValidAction(profile.ShiftRight))
                    throw new InvalidDataException(L.Get("Core.ActionInvalid"));
            }
            if (!names.Contains("*")) throw new InvalidDataException(L.Get("Core.FallbackRequired"));
        }

        private static bool IsSupportedLanguage(string language) => language == "system" || language == "en" || language == "pt-BR";

        private static bool IsSupportedTheme(string theme) => theme == "system" || theme == "light" || theme == "dark";

        // An id can never be both added and declined, and duplicates are a
        // hand-edited file, not a state the UI can produce.
        private void ValidateDeviceDecisions()
        {
            if (AddedDevices == null || DeclinedDevices == null)
                throw new InvalidDataException(L.Get("Core.DeviceDecisionInvalid"));
            HashSet<string> added = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in AddedDevices)
                if (String.IsNullOrWhiteSpace(id) || !added.Add(id))
                    throw new InvalidDataException(L.Get("Core.DeviceDecisionInvalid"));
            HashSet<string> declined = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in DeclinedDevices)
                if (String.IsNullOrWhiteSpace(id) || !declined.Add(id) || added.Contains(id))
                    throw new InvalidDataException(L.Get("Core.DeviceDecisionInvalid"));
        }

        private static bool ValidAction(MouseAction action)
        {
            return action >= MouseAction.PassThrough && action <= MouseAction.DesktopRight;
        }
    }

    // Each preference update reloads persisted profiles rather than saving a stale UI draft.
    internal static class CompanionPreferences
    {
        internal static CompanionSettings SaveLanguage(string language, string path = null)
        {
            path ??= CompanionSettings.SettingsPath;
            CompanionSettings persisted = CompanionSettings.Load(path);
            persisted.Language = language;
            persisted.Save(path);
            return persisted;
        }

        internal static CompanionSettings SaveTheme(string theme, string path = null)
        {
            path ??= CompanionSettings.SettingsPath;
            CompanionSettings persisted = CompanionSettings.Load(path);
            persisted.Theme = theme;
            persisted.Save(path);
            return persisted;
        }

        internal static CompanionSettings SaveLive(bool enabled, int seconds, string path = null)
        {
            path ??= CompanionSettings.SettingsPath;
            CompanionSettings persisted = CompanionSettings.Load(path);
            persisted.LiveUpdates = enabled;
            persisted.ReconciliationSeconds = seconds;
            persisted.Save(path);
            return persisted;
        }

        internal static CompanionSettings SaveAlert(int threshold, string path = null)
        {
            path ??= CompanionSettings.SettingsPath;
            CompanionSettings persisted = CompanionSettings.Load(path);
            persisted.LowBatteryThreshold = threshold;
            persisted.Save(path);
            return persisted;
        }
    }

    // Pure helpers: no hooks, process inspection, input injection, or mutable global state.
    public static class ProfileMapping
    {
        public static bool IsExecutableName(string name)
        {
            if (name == "*") return true;
            if (String.IsNullOrWhiteSpace(name) || name != name.Trim() ||
                name.Length <= 4 || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            for (int i = 0; i < name.Length; ++i)
            {
                char c = name[i];
                if (c < 32 || c == '/' || c == '\\' || c == ':' || c == '*' ||
                    c == '?' || c == '"' || c == '<' || c == '>' || c == '|') return false;
            }
            return true;
        }

        public static AppProfile SelectProfile(IList<AppProfile> profiles, string executable)
        {
            AppProfile fallback = null;
            for (int i = 0; i < profiles.Count; ++i)
            {
                AppProfile profile = profiles[i];
                if (String.Equals(profile.Executable, executable, StringComparison.OrdinalIgnoreCase)) return profile;
                if (profile.Executable == "*") fallback = profile;
            }
            return fallback;
        }

        // Button numbers: 1 left, 2 right, 3 middle, 4 X1, 5 X2.
        public static MouseAction ButtonAction(AppProfile profile, int button, bool shifted)
        {
            if (profile == null) return MouseAction.PassThrough;
            if (shifted && button == 1) return profile.ShiftLeft;
            if (shifted && button == 2) return profile.ShiftRight;
            if (button == 3) return profile.Middle;
            if (button == 4) return profile.SideBack;
            if (button == 5) return profile.SideForward;
            return MouseAction.PassThrough;
        }

        public static MouseAction WheelAction(AppProfile profile, int delta, bool shifted)
        {
            if (profile == null || !shifted || delta == 0) return MouseAction.PassThrough;
            return delta > 0 ? profile.ShiftWheelUp : profile.ShiftWheelDown;
        }

        // Wheel messages carry signed 16-bit deltas, even though SendInput accepts a DWORD.
        // Clamp after scaling so large deltas cannot wrap into the opposite direction.
        internal static ScrollMapping MapWheel(AppProfile profile, int delta, bool horizontal,
            bool shiftDown, MouseAction layerAction, bool enabled, bool injected)
        {
            ScrollMapping result = new ScrollMapping();
            result.Delta = delta;
            result.Horizontal = horizontal;
            if (!enabled || injected || profile == null || delta == 0) return result;
            if (!horizontal && layerAction != MouseAction.PassThrough)
            {
                result.Action = layerAction;
                return result;
            }
            result.Horizontal = horizontal || (profile.ShiftHorizontalScroll && shiftDown);
            long scaled = (long)delta * profile.ScrollMultiplier;
            if (profile.ReverseScroll) scaled = -scaled;
            result.Delta = (int)Math.Max(Int16.MinValue, Math.Min(Int16.MaxValue, scaled));
            result.ShouldInject = result.Horizontal != horizontal || result.Delta != delta;
            return result;
        }
    }

    internal struct ScrollMapping
    {
        internal MouseAction Action;
        internal int Delta;
        internal bool Horizontal, ShouldInject;
        internal uint InjectionFlags { get { return Horizontal ? 0x1000u : 0x0800u; } }
        internal uint InjectionData { get { return unchecked((uint)Delta); } }
    }

    // This state machine is shared by the hook and deterministic regression checks.
    // Selection and successful injection are supplied by the caller, so it has no OS effects.
    internal sealed class MousePressState
    {
        private const int PassPress = 1, ConsumedPress = 2, ShiftPress = 3;
        private readonly int[] _presses = new int[6];
        private AppProfile _shiftProfile;
        private int _shiftButton;
        private bool _shiftUsed;

        internal bool HasPendingRelease
        {
            get
            {
                for (int i = 1; i < _presses.Length; ++i)
                    if (_presses[i] == ConsumedPress || _presses[i] == ShiftPress) return true;
                return false;
            }
        }

        internal bool Down(int button, AppProfile selected, bool enabled, out MouseAction action)
        {
            action = MouseAction.PassThrough;
            int previous = _presses[button];
            if (previous != 0) return previous != PassPress;
            _presses[button] = PassPress;
            if (!enabled) return false;
            AppProfile profile = _shiftButton == 0 ? selected : _shiftProfile;
            if (_shiftButton == 0 && profile.ShiftEnabled && button == profile.ShiftButton + 3)
            {
                _shiftButton = button;
                _shiftProfile = profile;
                _shiftUsed = false;
                _presses[button] = ShiftPress;
                return true;
            }
            action = ProfileMapping.ButtonAction(profile, button, _shiftButton != 0);
            return false;
        }

        internal void ActionHandled(int button)
        {
            _presses[button] = ConsumedPress;
            if (_shiftButton != 0) _shiftUsed = true;
        }

        internal MouseAction Wheel(int delta, bool enabled)
        {
            return ProfileMapping.WheelAction(_shiftProfile, delta, enabled && _shiftButton != 0);
        }

        internal void WheelHandled() { _shiftUsed = true; }

        internal bool Up(int button, out int replaySide)
        {
            replaySide = 0;
            int previous = _presses[button];
            _presses[button] = 0;
            if (previous == ShiftPress)
            {
                if (!_shiftUsed) replaySide = button - 3;
                _shiftButton = 0;
                _shiftProfile = null;
                _shiftUsed = false;
            }
            return previous == ConsumedPress || previous == ShiftPress;
        }

        internal void Clear()
        {
            Array.Clear(_presses, 0, _presses.Length);
            _shiftButton = 0;
            _shiftProfile = null;
            _shiftUsed = false;
        }
    }

}
