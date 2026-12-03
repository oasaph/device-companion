// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace DeviceCompanion
{
    public sealed class ProfileEditor : UserControl
    {
        private readonly ComboBox list = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly TextBox executable = new TextBox { PlaceholderText = L.Get("Views.Profile.Placeholder") };
        private readonly CheckBox shift = new CheckBox { Content = Ui.Text(L.Get("Views.Profile.EnableShift")) };
        private readonly ComboBox trigger = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly CheckBox reverseScroll = new CheckBox { Content = Ui.Text(L.Get("Views.Profile.ReverseScroll")) };
        private readonly NumericUpDown scrollMultiplier = new NumericUpDown { Minimum = 1, Maximum = 5, Increment = 1, FormatString = "0", Value = 1 };
        private readonly CheckBox shiftHorizontalScroll = new CheckBox { Content = Ui.Text(L.Get("Views.Profile.Horizontal")) };
        private readonly ComboBox[] actions = new ComboBox[7];
        private readonly List<AppProfile> profiles = new List<AppProfile>();
        private readonly Button remove;
        private readonly StackPanel settings;
        private readonly TextBlock nameError = Ui.Text("", foreground: Ui.Warning);
        private bool loading;
        private readonly ViewDialogs dialogs;
        public event EventHandler Changed;

        public ProfileEditor(List<AppProfile> initial)
            : this(initial, ViewDialogs.Default) { }

        internal ProfileEditor(List<AppProfile> initial, ViewDialogs dialogs)
        {
            ArgumentNullException.ThrowIfNull(initial);
            this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            AutomationProperties.SetName(list, L.Get("Views.Profile.Profiles"));
            AutomationProperties.SetName(shift, L.Get("Views.Profile.EnableShift"));
            AutomationProperties.SetName(reverseScroll, L.Get("Views.Profile.ReverseScroll"));
            AutomationProperties.SetName(shiftHorizontalScroll, L.Get("Views.Profile.Horizontal"));
            trigger.ItemsSource = new[] { L.Get("Views.Profile.Back"), L.Get("Views.Profile.Forward") };
            string[] names = { L.Get("Views.Profile.Back"), L.Get("Views.Profile.Forward"), L.Get("Views.Profile.Middle"), L.Get("Views.Profile.WheelUp"), L.Get("Views.Profile.WheelDown"), L.Get("Views.Profile.Left"), L.Get("Views.Profile.Right") };
            var choices = Enum.GetValues<MouseAction>().Select(action => new ActionChoice(action)).ToArray();
            for (int i = 0; i < actions.Length; i++)
            {
                actions[i] = new ComboBox { ItemsSource = choices, HorizontalAlignment = HorizontalAlignment.Stretch };
                actions[i].SelectionChanged += (_, _) => EditChanged();
            }
            remove = Ui.Button(L.Get("Views.Profile.Remove"), async () => await RemoveSelected());
            var add = Ui.Button(L.Get("Views.Profile.Add"), async () => await AddApplication());
            settings = Ui.Stack(
                Ui.Field(L.Get("Views.Profile.Executable"), executable),
                Ui.Text(L.Get("Views.Profile.FilenameHelp"), 13, Ui.Muted), nameError,
                Section(L.Get("Views.Profile.Buttons"), L.Get("Views.Profile.ButtonsHelp"), true,
                    Ui.Field(names[0], actions[0]), Ui.Field(names[1], actions[1]), Ui.Field(names[2], actions[2]),
                    Ui.Text(L.Get("Views.Profile.ClicksHelp"), 13, Ui.Muted)),
                Section(L.Get("Views.Profile.Scrolling"), L.Get("Views.Profile.ScrollingHelp"), false,
                    reverseScroll, Ui.Field(L.Get("Views.Profile.Speed"), scrollMultiplier), shiftHorizontalScroll,
                    Ui.Text(L.Get("Views.Profile.Priority"), 13, Ui.Muted)),
                Section(L.Get("Views.Profile.ShiftLayer"), L.Get("Views.Profile.ShiftHelp"), false,
                    shift, Ui.Field(L.Get("Views.Profile.HoldButton"), trigger),
                    Ui.Text(L.Get("Views.Profile.TapHelp"), 13, Ui.Muted),
                    Ui.Field(names[3], actions[3]), Ui.Field(names[4], actions[4]), Ui.Field(names[5], actions[5]), Ui.Field(names[6], actions[6])));
            Content = Ui.Scroll(Ui.Card(Ui.Stack(
                Ui.Field(L.Get("Views.Profile.Selected"), list), Ui.Row(add, remove), settings)));
            foreach (AppProfile profile in initial)
            {
                profiles.Add(profile.Snapshot());
                list.Items.Add(Ui.Text(DisplayName(profile)));
            }
            list.SelectionChanged += (_, _) => LoadSelected();
            // TextChanged is deferred by Avalonia; observe the value while LoadSelected's guard is active.
            executable.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) EditChanged(); };
            shift.IsCheckedChanged += (_, _) => EditChanged();
            trigger.SelectionChanged += (_, _) => EditChanged();
            reverseScroll.IsCheckedChanged += (_, _) => EditChanged();
            scrollMultiplier.ValueChanged += (_, _) => EditChanged();
            shiftHorizontalScroll.IsCheckedChanged += (_, _) => EditChanged();
            if (profiles.Count > 0) list.SelectedIndex = 0;
            else LoadSelected();
        }

        private static Expander Section(string title, string hint, bool expanded, params Control[] controls)
        {
            var heading = Ui.Text(title, 18);
            heading.FontWeight = FontWeight.SemiBold;
            var header = Ui.Stack(heading, Ui.Text(hint, 13, Ui.Muted));
            header.Spacing = 2;
            var content = Ui.Stack(controls);
            content.Margin = new Thickness(0, 8, 0, 0);
            var section = new Expander
            {
                Header = header,
                Content = content,
                IsExpanded = expanded,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = Ui.Surface,
                BorderBrush = Ui.Stroke,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8)
            };
            AutomationProperties.SetName(section, title);
            AutomationProperties.SetHelpText(section, hint);
            return section;
        }

        private async Task AddApplication()
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            try
            {
                if (!dialogs.CanOpen(owner))
                {
                    await dialogs.Message(owner, L.Get("Views.Picker.Unavailable"), L.Get("Views.Profile.PickerUnavailable", AppIdentity.Name));
                    return;
                }
                var files = await dialogs.Open(owner, new FilePickerOpenOptions
                {
                    Title = L.Get("Views.Profile.PickerTitle"),
                    AllowMultiple = false,
                    FileTypeFilter = new[] { new FilePickerFileType(L.Get("Views.Profile.Applications")) { Patterns = new[] { "*.exe" } } }
                });
                if (files.Count == 0) return;
                string name;
                using (var file = files[0]) name = Path.GetFileName(file.Name);
                int found = profiles.FindIndex(p => String.Equals(p.Executable, name, StringComparison.OrdinalIgnoreCase));
                if (found >= 0) { list.SelectedIndex = found; return; }
                var profile = new AppProfile { Executable = name };
                profiles.Add(profile);
                list.Items.Add(Ui.Text(DisplayName(profile)));
                list.SelectedIndex = profiles.Count - 1;
                NotifyChanged();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                await dialogs.Message(owner, L.Get("Views.Profile.PickerFailed"), L.Get("Views.Profile.PickerError", ex.Message));
            }
        }

        private async Task RemoveSelected()
        {
            int index = list.SelectedIndex;
            if (index < 0 || profiles[index].Executable == "*" || TopLevel.GetTopLevel(this) is not Window owner) return;
            AppProfile profile = profiles[index];
            if (!await dialogs.Confirm(owner, L.Get("Views.Profile.RemoveTitle"), L.Get("Views.Profile.RemoveBody", profile.Executable), L.Get("Views.Profile.Remove"))) return;
            index = profiles.IndexOf(profile);
            if (index < 0) return;
            loading = true;
            try { profiles.RemoveAt(index); list.Items.RemoveAt(index); }
            finally { loading = false; }
            list.SelectedIndex = Math.Min(index, profiles.Count - 1);
            LoadSelected();
            NotifyChanged();
        }

        private static string DisplayName(AppProfile profile) => profile.Executable == "*" ? L.Get("Views.Profile.Default") : profile.Executable;

        private void LoadSelected()
        {
            if (loading) return;
            settings.IsEnabled = list.SelectedIndex >= 0;
            remove.IsEnabled = list.SelectedIndex >= 0 && profiles[list.SelectedIndex].Executable != "*";
            if (list.SelectedIndex < 0) return;
            loading = true;
            try
            {
                AppProfile profile = profiles[list.SelectedIndex];
                executable.Text = profile.Executable;
                executable.IsReadOnly = profile.Executable == "*";
                shift.IsChecked = profile.ShiftEnabled;
                trigger.SelectedIndex = profile.ShiftButton - 1;
                reverseScroll.IsChecked = profile.ReverseScroll;
                scrollMultiplier.Value = profile.ScrollMultiplier;
                shiftHorizontalScroll.IsChecked = profile.ShiftHorizontalScroll;
                MouseAction[] values = { profile.SideBack, profile.SideForward, profile.Middle, profile.ShiftWheelUp, profile.ShiftWheelDown, profile.ShiftLeft, profile.ShiftRight };
                for (int i = 0; i < values.Length; i++) actions[i].SelectedIndex = (int)values[i];
                UpdateLayer();
                UpdateNameError(profile);
            }
            finally { loading = false; }
        }

        private void EditChanged()
        {
            if (loading || list.SelectedIndex < 0) return;
            int index = list.SelectedIndex;
            AppProfile profile = profiles[index];
            if (!executable.IsReadOnly) profile.Executable = (executable.Text ?? "").Trim();
            profile.ShiftEnabled = shift.IsChecked == true;
            profile.ShiftButton = trigger.SelectedIndex + 1;
            profile.ReverseScroll = reverseScroll.IsChecked == true;
            if (scrollMultiplier.Value.HasValue) profile.ScrollMultiplier = (int)scrollMultiplier.Value.Value;
            profile.ShiftHorizontalScroll = shiftHorizontalScroll.IsChecked == true;
            profile.SideBack = Selected(0); profile.SideForward = Selected(1); profile.Middle = Selected(2);
            profile.ShiftWheelUp = Selected(3); profile.ShiftWheelDown = Selected(4); profile.ShiftLeft = Selected(5); profile.ShiftRight = Selected(6);
            ((TextBlock)list.Items[index]).Text = DisplayName(profile);
            UpdateLayer();
            UpdateNameError(profile);
            NotifyChanged();
        }

        private void UpdateNameError(AppProfile profile)
        {
            nameError.Text = !ProfileMapping.IsExecutableName(profile.Executable)
                ? L.Get("Views.Profile.InvalidName")
                : profiles.Any(p => !ReferenceEquals(p, profile) && String.Equals(p.Executable, profile.Executable, StringComparison.OrdinalIgnoreCase))
                    ? L.Get("Views.Profile.Duplicate")
                    : "";
            nameError.IsVisible = nameError.Text.Length != 0;
        }

        private MouseAction Selected(int index) => ((ActionChoice)actions[index].SelectedItem).Action;
        private void UpdateLayer()
        {
            trigger.IsEnabled = shift.IsChecked == true;
            for (int i = 3; i < actions.Length; i++) actions[i].IsEnabled = shift.IsChecked == true;
        }
        private void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);
        public List<AppProfile> ReadProfiles() => profiles.Select(profile => profile.Snapshot()).ToList();

        private sealed class ActionChoice
        {
            public readonly MouseAction Action;
            public ActionChoice(MouseAction action) { Action = action; }
            public override string ToString() => Action switch
            {
                MouseAction.PassThrough => L.Get("Views.Action.PassThrough"),
                MouseAction.NextTab => L.Get("Views.Action.NextTab"),
                MouseAction.PreviousTab => L.Get("Views.Action.PreviousTab"),
                MouseAction.CloseTab => L.Get("Views.Action.CloseTab"),
                MouseAction.VolumeUp => L.Get("Views.Action.VolumeUp"),
                MouseAction.VolumeDown => L.Get("Views.Action.VolumeDown"),
                MouseAction.PlayPause => L.Get("Views.Action.PlayPause"),
                MouseAction.ZoomIn => L.Get("Views.Action.ZoomIn"),
                MouseAction.ZoomOut => L.Get("Views.Action.ZoomOut"),
                MouseAction.DesktopLeft => L.Get("Views.Action.DesktopLeft"),
                MouseAction.DesktopRight => L.Get("Views.Action.DesktopRight"),
                MouseAction.Back => L.Get("Views.Action.Back"),
                MouseAction.Forward => L.Get("Views.Action.Forward"),
                MouseAction.Copy => L.Get("Views.Action.Copy"),
                MouseAction.Paste => L.Get("Views.Action.Paste"),
                MouseAction.Undo => L.Get("Views.Action.Undo"),
                MouseAction.Redo => L.Get("Views.Action.Redo"),
                MouseAction.Mute => L.Get("Views.Action.Mute"),
                _ => L.Get("Views.Action.Unknown")
            };
        }
    }
}
