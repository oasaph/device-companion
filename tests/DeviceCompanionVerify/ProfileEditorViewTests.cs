// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static DeviceCompanion.ViewTestSupport;

namespace DeviceCompanion
{
    internal static class ProfileEditorViewTests
    {
        internal static void Run()
        {
            ObservationLifecycleTests.EnsureHeadless();
            TestCases.Run("profile-view.edit-shift-validation-snapshots", Edit);
            TestCases.Run("profile-view.add-picker-duplicate-errors", Add);
            TestCases.Run("profile-view.remove-confirm-target-cancel", Remove);
        }
        private static void Edit()
        {
            var initial = new List<AppProfile> { new(), new() { Executable = "paint.exe", Middle = MouseAction.Copy }, new() { Executable = "other.exe" } };
            var view = new ProfileEditor(initial);
            int changed = 0; view.Changed += (_, _) => changed++;
            var list = Field<ComboBox>(view, "list");
            var executable = Field<TextBox>(view, "executable");
            var shift = Field<CheckBox>(view, "shift");
            var trigger = Field<ComboBox>(view, "trigger");
            var actions = Field<ComboBox[]>(view, "actions");
            Check(executable.IsReadOnly && !Field<Button>(view, "remove").IsEnabled, "default profile editable/removable");
            Check(!trigger.IsEnabled && actions.Skip(3).All(action => !action.IsEnabled), "disabled shift layer still editable");
            list.SelectedIndex = 1;
            Drain();
            Check(!executable.IsReadOnly && changed == 0 && actions[2].SelectedIndex == (int)MouseAction.Copy, "selection changed model or did not load mapping");
            executable.Text = " invalid/path "; Drain();
            Check(Field<TextBlock>(view, "nameError").Text == L.Get("Views.Profile.InvalidName"), "invalid executable name not diagnosed");
            executable.Text = " OTHER.exe "; Drain();
            Check(Field<TextBlock>(view, "nameError").Text == L.Get("Views.Profile.Duplicate"), "case-insensitive duplicate not diagnosed");
            executable.Text = " renamed.exe "; Drain();
            shift.IsChecked = true; trigger.SelectedIndex = 1;
            Field<CheckBox>(view, "reverseScroll").IsChecked = true;
            Field<NumericUpDown>(view, "scrollMultiplier").Value = 4;
            Field<CheckBox>(view, "shiftHorizontalScroll").IsChecked = true;
            MouseAction[] selected = { MouseAction.Back, MouseAction.Forward, MouseAction.Paste, MouseAction.ZoomIn, MouseAction.ZoomOut, MouseAction.DesktopLeft, MouseAction.DesktopRight };
            for (int i = 0; i < selected.Length; i++) actions[i].SelectedIndex = (int)selected[i];
            var profile = view.ReadProfiles()[1];
            Check(profile.Executable == "renamed.exe" && !Field<TextBlock>(view, "nameError").IsVisible && ((TextBlock)list.Items[1]).Text == "renamed.exe", "valid name not committed to list/model");
            Check(profile.ShiftEnabled && profile.ShiftButton == 2 && profile.ReverseScroll && profile.ScrollMultiplier == 4 && profile.ShiftHorizontalScroll, "layer/scroll choices not saved");
            Check(profile.SideBack == selected[0] && profile.SideForward == selected[1] && profile.Middle == selected[2] && profile.ShiftWheelUp == selected[3] && profile.ShiftWheelDown == selected[4] && profile.ShiftLeft == selected[5] && profile.ShiftRight == selected[6], "mapping combo changes not saved");
            Check(trigger.IsEnabled && actions.Skip(3).All(action => action.IsEnabled) && changed > 0, "shift enabled state/changed signal missing");
            Check(initial[1].Executable == "paint.exe" && !initial[1].ShiftEnabled && initial[1].Middle == MouseAction.Copy, "editor mutated caller's initial profiles");
            profile.Executable = "tampered.exe";
            Check(view.ReadProfiles()[1].Executable == "renamed.exe", "ReadProfiles leaked mutable draft");
            shift.IsChecked = false;
            Check(!trigger.IsEnabled && actions.Skip(3).All(action => !action.IsEnabled) && view.ReadProfiles()[1].ShiftRight == MouseAction.DesktopRight, "disabling shift discarded dormant mappings");
            list.SelectedIndex = -1;
            Check(!Field<StackPanel>(view, "settings").IsEnabled && !Field<Button>(view, "remove").IsEnabled, "empty selection leaves controls enabled");
            // Each action's visible choice must have its localized label, not enum fallback.
            foreach (object choice in actions[0].Items) Check(!String.IsNullOrWhiteSpace(choice.ToString()) && choice.ToString() != L.Get("Views.Action.Unknown"), "known action has unknown display name");
        }
        private static void Add()
        {
            string root = TempDirectory();
            var dialogs = new Dialogs();
            var view = new ProfileEditor(new List<AppProfile>(), dialogs);
            int changed = 0; view.Changed += (_, _) => changed++;
            var window = new Window { Content = view };
            try
            {
                window.Show();
                Click(view, "Views.Profile.Add");
                Check(view.ReadProfiles().Count == 0 && changed == 0, "picker cancel added profile");
                var file = new StorageFile(Path.Combine(root, "editor.exe"));
                dialogs.OpenFiles = () => Task.FromResult<IReadOnlyList<IViewFile>>(new IViewFile[] { file });
                Click(view, "Views.Profile.Add");
                Check(view.ReadProfiles().Single().Executable == "editor.exe" && changed == 1 && file.Disposed && Field<ComboBox>(view, "list").SelectedIndex == 0, "picked profile not added/selected/disposed");
                Check(dialogs.OpenOptions.AllowMultiple == false && dialogs.OpenOptions.FileTypeFilter.Single().Patterns.Single() == "*.exe", "application picker allows wrong files");
                var duplicate = new StorageFile(Path.Combine(root, "EDITOR.exe"));
                dialogs.OpenFiles = () => Task.FromResult<IReadOnlyList<IViewFile>>(new IViewFile[] { duplicate });
                Click(view, "Views.Profile.Add");
                Check(view.ReadProfiles().Count == 1 && changed == 1 && duplicate.Disposed, "case-duplicate added another profile");
                dialogs.OpenAvailable = false; Click(view, "Views.Profile.Add");
                Check(dialogs.Messages.Last().Title == L.Get("Views.Picker.Unavailable"), "unsupported picker not explained");
                dialogs.OpenAvailable = true;
                dialogs.OpenFiles = () => Task.FromException<IReadOnlyList<IViewFile>>(new UnauthorizedAccessException("picker-test-error"));
                Click(view, "Views.Profile.Add");
                Check(dialogs.Messages.Last().Body.Contains("picker-test-error") && view.ReadProfiles().Count == 1, "picker error corrupted list or not reported");
            }
            finally { window.Close(); Directory.Delete(root, true); }
        }
        private static void Remove()
        {
            var dialogs = new Dialogs();
            var view = new ProfileEditor(new List<AppProfile> { new(), new() { Executable = "one.exe" }, new() { Executable = "two.exe" } }, dialogs);
            int changed = 0; view.Changed += (_, _) => changed++;
            var window = new Window { Content = view };
            try
            {
                window.Show();
                Click(view, "Views.Profile.Remove");
                Check(dialogs.Confirmations == 0 && view.ReadProfiles().Count == 3, "default profile can be removed");
                var list = Field<ComboBox>(view, "list"); list.SelectedIndex = 1;
                Click(view, "Views.Profile.Remove");
                Check(view.ReadProfiles().Count == 3 && changed == 0, "destructive cancel changed profiles");
                var pending = new TaskCompletionSource<bool>(); dialogs.Confirmation = () => pending.Task;
                Click(view, "Views.Profile.Remove"); list.SelectedIndex = 2;
                pending.SetResult(true); Drain();
                Check(view.ReadProfiles().Select(profile => profile.Executable).SequenceEqual(new[] { "*", "two.exe" }), "confirmation removed current selection rather than confirmed target");
                Check(changed == 1, "selection loading emitted delayed edits in addition to the confirmed removal");
                dialogs.Confirmation = () => Task.FromResult(true);
                Click(view, "Views.Profile.Remove");
                Check(view.ReadProfiles().Single().Executable == "*" && list.SelectedIndex == 0 && Field<TextBox>(view, "executable").IsReadOnly && changed == 2, "remove did not restore default selection");
            }
            finally { window.Close(); }
            var empty = new ProfileEditor(new List<AppProfile>());
            Check(empty.ReadProfiles().Count == 0 && !Field<StackPanel>(empty, "settings").IsEnabled, "empty editor not disabled");
        }
    }
}
