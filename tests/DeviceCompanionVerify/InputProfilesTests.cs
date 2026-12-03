// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace DeviceCompanion
{
    // Invoked explicitly by the integration harness, never from the application.
    public static class InputProfilesTests
    {
        public static void Run()
        {
            DefaultsAndValidation();
            SerializationRoundTrip();
            ExecutableSelection();
            ScrollDefaultsAndValidation();
            ScrollTransform();
            ScrollRouting();
            ScrollSnapshots();
            ConsumedReleaseAcrossProfileChanges();
            DisablePreservesReleaseOwnership();
            ShiftTapAndUsedLayer();
            ShiftMappedButtonsSuppressTap();
            ShiftSnapshotAndReleaseOrdering();
            PassThroughAndFailedActions();
        }

        private static void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException("Input regression: " + description);
        }

        private static void DefaultsAndValidation()
        {
            CompanionSettings settings = new CompanionSettings();
            settings.Validate();
            Check(!settings.Enabled && settings.LowBatteryThreshold == 20, "safe settings defaults");
            Check(settings.Language == "system", "language defaults to operating system");
            AppProfile p = settings.Profiles[0];
            Check(p.Executable == "*" && !p.ShiftEnabled && p.ShiftButton == 1, "safe profile defaults");
            Check(p.SideBack == MouseAction.PassThrough && p.SideForward == MouseAction.PassThrough &&
                p.Middle == MouseAction.PassThrough, "base mapping defaults pass through");
            Check(p.ShiftWheelUp == MouseAction.VolumeUp && p.ShiftWheelDown == MouseAction.VolumeDown &&
                p.ShiftLeft == MouseAction.PreviousTab && p.ShiftRight == MouseAction.NextTab, "layer defaults");
            Check(!ProfileMapping.IsExecutableName("C:\\tools\\app.exe") &&
                !ProfileMapping.IsExecutableName("app.exe /arg") &&
                !ProfileMapping.IsExecutableName("../app.exe") &&
                !ProfileMapping.IsExecutableName("app?.exe") &&
                ProfileMapping.IsExecutableName("My App.EXE"), "only basenames allowed");
            settings.Profiles.Add(new AppProfile());
            bool rejected = false;
            try { settings.Validate(); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "duplicate profiles rejected");
        }

        private static void SerializationRoundTrip()
        {
            CompanionSettings settings = new CompanionSettings();
            settings.Enabled = true;
            settings.ReconciliationSeconds = 45;
            settings.LiveUpdates = false;
            settings.ProfileFeedback = false;
            settings.Language = "pt-BR";
            settings.Profiles.Add(new AppProfile { Executable = "editor.exe", ShiftEnabled = true,
                ShiftButton = 2, SideBack = MouseAction.Copy, Middle = MouseAction.CloseTab,
                ReverseScroll = true, ScrollMultiplier = 5, ShiftHorizontalScroll = true });
            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(CompanionSettings));
            using (MemoryStream stream = new MemoryStream())
            {
                serializer.WriteObject(stream, settings);
                stream.Position = 0;
                CompanionSettings loaded = (CompanionSettings)serializer.ReadObject(stream);
                loaded.Validate();
                Check(loaded.Enabled && loaded.Profiles.Count == 2 && loaded.Profiles[1].ShiftButton == 2 &&
                    loaded.Profiles[1].Middle == MouseAction.CloseTab, "JSON round trip");
                Check(loaded.ReconciliationSeconds == 45 && !loaded.LiveUpdates, "reconciliation preferences survive restart");
                Check(loaded.Language == "pt-BR", "language survives restart");
                Check(!loaded.ProfileFeedback && loaded.Profiles[1].ReverseScroll &&
                    loaded.Profiles[1].ScrollMultiplier == 5 && loaded.Profiles[1].ShiftHorizontalScroll,
                    "scroll settings and disabled profile feedback survive restart");
            }
            using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes("{\"RefreshIntervalMs\":250,\"Profiles\":[{\"Executable\":\"*\"}]}")))
            {
                CompanionSettings loaded = (CompanionSettings)serializer.ReadObject(stream);
                loaded.Validate();
                Check(!loaded.Enabled && loaded.LowBatteryThreshold == 20 &&
                    loaded.Profiles[0].ShiftWheelUp == MouseAction.VolumeUp && loaded.Profiles[0].ShiftButton == 1,
                    "missing JSON fields retain safe defaults");
                Check(loaded.ReconciliationSeconds == 30 && loaded.LiveUpdates, "legacy fast polling migrates to slow reconciliation");
                Check(loaded.Language == "system", "legacy settings use operating system language");
                Check(loaded.ProfileFeedback && !loaded.Profiles[0].ReverseScroll &&
                    loaded.Profiles[0].ScrollMultiplier == 1 && !loaded.Profiles[0].ShiftHorizontalScroll,
                    "older settings enable feedback without changing scrolling");
                loaded.ReconciliationSeconds = 0;
                bool rejected = false;
                try { loaded.Validate(); } catch (InvalidDataException) { rejected = true; }
                Check(rejected, "zero reconciliation interval is rejected rather than spinning");
            }
        }

        private static void ExecutableSelection()
        {
            AppProfile fallback = new AppProfile();
            AppProfile exact = new AppProfile { Executable = "editor.exe" };
            List<AppProfile> profiles = new List<AppProfile> { fallback, exact };
            Check(Object.ReferenceEquals(ProfileMapping.SelectProfile(profiles, "EDITOR.EXE"), exact), "case-insensitive exact match");
            Check(Object.ReferenceEquals(ProfileMapping.SelectProfile(profiles, "other.exe"), fallback), "unknown application fallback");
            Check(Object.ReferenceEquals(ProfileMapping.SelectProfile(profiles, null), fallback), "inaccessible application fallback");
        }

        private static void ScrollDefaultsAndValidation()
        {
            CompanionSettings settings = new CompanionSettings();
            AppProfile p = settings.Profiles[0];
            Check(settings.ProfileFeedback && !p.ReverseScroll && p.ScrollMultiplier == 1 &&
                !p.ShiftHorizontalScroll, "new settings retain native scrolling");
            for (int multiplier = 1; multiplier <= 5; ++multiplier)
            {
                p.ScrollMultiplier = multiplier;
                settings.Validate();
            }
            foreach (int invalid in new int[] { Int32.MinValue, -1, 0, 6, Int32.MaxValue })
            {
                p.ScrollMultiplier = invalid;
                bool rejected = false;
                try { settings.Validate(); } catch (InvalidDataException) { rejected = true; }
                Check(rejected, "out-of-range scroll multiplier rejected");
            }
        }

        private static void ScrollTransform()
        {
            AppProfile p = new AppProfile();
            foreach (int delta in new int[] { Int16.MinValue, -120, -17, -1, 0, 1, 17, 120, Int16.MaxValue })
            {
                ScrollMapping native = ProfileMapping.MapWheel(p, delta, false, false, MouseAction.PassThrough, true, false);
                Check(!native.ShouldInject && native.Delta == delta && !native.Horizontal, "native delta untouched");
            }
            for (int multiplier = 1; multiplier <= 5; ++multiplier)
            {
                p.ScrollMultiplier = multiplier;
                foreach (bool reverse in new bool[] { false, true })
                {
                    p.ReverseScroll = reverse;
                    foreach (int delta in new int[] { -120, -17, -1, 1, 17, 120 })
                    {
                        ScrollMapping mapped = ProfileMapping.MapWheel(p, delta, false, false, MouseAction.PassThrough, true, false);
                        int expected = delta * multiplier * (reverse ? -1 : 1);
                        Check(mapped.Delta == expected && mapped.ShouldInject == (delta != expected),
                            "signed high-resolution deltas scale without notch rounding");
                        Check(mapped.InjectionFlags == 0x0800u && mapped.InjectionData == unchecked((uint)expected),
                            "vertical injection preserves signed DWORD representation");
                    }
                }
            }
            p.ReverseScroll = false; p.ScrollMultiplier = 5;
            Check(ProfileMapping.MapWheel(p, Int16.MaxValue, false, false, MouseAction.PassThrough, true, false).Delta == Int16.MaxValue,
                "large positive deltas saturate without wrapping");
            Check(ProfileMapping.MapWheel(p, Int16.MinValue, false, false, MouseAction.PassThrough, true, false).Delta == Int16.MinValue,
                "large negative deltas saturate without wrapping");
            p.ReverseScroll = true;
            Check(ProfileMapping.MapWheel(p, Int16.MinValue, false, false, MouseAction.PassThrough, true, false).Delta == Int16.MaxValue,
                "minimum signed delta reverses safely");
            Check(ProfileMapping.MapWheel(p, Int16.MaxValue, false, false, MouseAction.PassThrough, true, false).Delta == Int16.MinValue,
                "reversed positive bound saturates safely");
        }

        private static void ScrollRouting()
        {
            AppProfile p = new AppProfile { ShiftHorizontalScroll = true };
            ScrollMapping mapped = ProfileMapping.MapWheel(p, 17, false, true, MouseAction.PassThrough, true, false);
            Check(mapped.ShouldInject && mapped.Horizontal && mapped.Delta == 17 && mapped.InjectionFlags == 0x1000u,
                "physical Shift maps positive vertical to positive horizontal without keyboard events");
            Check(!ProfileMapping.MapWheel(p, 17, false, false, MouseAction.PassThrough, true, false).ShouldInject,
                "horizontal conversion requires held keyboard Shift");
            p.ReverseScroll = true; p.ScrollMultiplier = 3;
            mapped = ProfileMapping.MapWheel(p, -17, false, true, MouseAction.PassThrough, true, false);
            Check(mapped.Horizontal && mapped.Delta == 51, "horizontal conversion also applies reversal and multiplier");
            mapped = ProfileMapping.MapWheel(p, 17, true, true, MouseAction.VolumeUp, true, false);
            Check(mapped.Horizontal && mapped.Delta == -51 && mapped.Action == MouseAction.PassThrough && mapped.ShouldInject,
                "raw horizontal wheel applies normal transformation, not a vertical layer action");
            mapped = ProfileMapping.MapWheel(p, 17, false, true, MouseAction.ZoomIn, true, false);
            Check(mapped.Action == MouseAction.ZoomIn && !mapped.ShouldInject && !mapped.Horizontal && mapped.Delta == 17,
                "side-button wheel action takes precedence over all normal scroll settings");
            foreach (bool injected in new bool[] { false, true })
            {
                mapped = ProfileMapping.MapWheel(p, 17, false, true, MouseAction.VolumeUp, injected, injected);
                Check(!mapped.ShouldInject && mapped.Action == MouseAction.PassThrough && mapped.Delta == 17,
                    "disabled and injected wheel events bypass every mapping");
            }
            mapped = ProfileMapping.MapWheel(p, 0, false, true, MouseAction.VolumeUp, true, false);
            Check(!mapped.ShouldInject && mapped.Action == MouseAction.PassThrough, "zero delta never injects");
            mapped = ProfileMapping.MapWheel(null, 17, false, true, MouseAction.PassThrough, true, false);
            Check(!mapped.ShouldInject, "missing profile preserves wheel");
        }

        private static void ScrollSnapshots()
        {
            AppProfile fallback = new AppProfile();
            AppProfile exact = new AppProfile { Executable = "editor.exe", ReverseScroll = true,
                ScrollMultiplier = 4, ShiftHorizontalScroll = true };
            AppProfile snapshot = exact.Snapshot();
            exact.ReverseScroll = false; exact.ScrollMultiplier = 1; exact.ShiftHorizontalScroll = false;
            Check(snapshot.ReverseScroll && snapshot.ScrollMultiplier == 4 && snapshot.ShiftHorizontalScroll,
                "profile snapshot retains independent scroll settings");
            List<AppProfile> profiles = new List<AppProfile> { fallback, snapshot };
            ScrollMapping selected = ProfileMapping.MapWheel(ProfileMapping.SelectProfile(profiles, "EDITOR.EXE"),
                17, false, true, MouseAction.PassThrough, true, false);
            Check(selected.Delta == -68 && selected.Horizontal, "selected executable supplies its scroll settings");
            selected = ProfileMapping.MapWheel(ProfileMapping.SelectProfile(profiles, "other.exe"),
                17, false, true, MouseAction.PassThrough, true, false);
            Check(!selected.ShouldInject && selected.Delta == 17, "fallback supplies independent scroll settings");
        }

        private static void ConsumedReleaseAcrossProfileChanges()
        {
            MousePressState state = new MousePressState();
            AppProfile original = new AppProfile { SideBack = MouseAction.Copy };
            AppProfile switched = new AppProfile { SideBack = MouseAction.Paste };
            MouseAction action;
            int replay;
            Check(!state.Down(4, original, true, out action) && action == MouseAction.Copy, "original press action selected");
            state.ActionHandled(4);
            Check(state.HasPendingRelease, "consumed press owns a release");
            Check(state.Down(4, switched, true, out action) && action == MouseAction.PassThrough, "repeated down does not remap held press");
            Check(state.Up(4, out replay) && replay == 0 && !state.HasPendingRelease, "release consumed independently of changed profile");
            Check(!state.Down(4, switched, true, out action) && action == MouseAction.Paste, "next press uses changed profile");
            state.ActionHandled(4);
            Check(state.Up(4, out replay), "new profile release consumed");
            Check(!state.Up(4, out replay), "unmatched extra release not swallowed");
        }

        private static void DisablePreservesReleaseOwnership()
        {
            MousePressState state = new MousePressState();
            AppProfile p = new AppProfile { Middle = MouseAction.Undo };
            MouseAction action;
            int replay;
            state.Down(3, p, true, out action);
            state.ActionHandled(3);
            Check(!state.Down(5, p, false, out action) && action == MouseAction.PassThrough, "disable passes new presses through");
            Check(!state.Up(5, out replay) && state.HasPendingRelease, "new pass-through release does not drain consumed press");
            Check(state.Up(3, out replay) && !state.HasPendingRelease, "disable drains original consumed release");
            p.ShiftEnabled = true;
            state.Down(4, p, true, out action);
            Check(state.Wheel(120, false) == MouseAction.PassThrough, "disable prevents shifted wheel action");
            Check(state.Up(4, out replay) && replay == 1, "disable still resolves original shift tap");
        }

        private static void ShiftTapAndUsedLayer()
        {
            AppProfile p = new AppProfile { ShiftEnabled = true };
            MousePressState state = new MousePressState();
            MouseAction action;
            int replay;
            Check(state.Down(4, p, true, out action) && action == MouseAction.PassThrough, "shift down suppressed");
            Check(state.Up(4, out replay) && replay == 1, "unused shift replays original X1 click");
            state.Down(4, p, true, out action);
            Check(state.Wheel(120, true) == MouseAction.VolumeUp && state.Wheel(-120, true) == MouseAction.VolumeDown,
                "shift wheel selects directions");
            state.WheelHandled();
            Check(state.Up(4, out replay) && replay == 0, "used wheel layer does not replay tap");
            p.ShiftButton = 2;
            state.Down(5, p, true, out action);
            Check(state.Up(5, out replay) && replay == 2, "X2 trigger tap replays X2");
        }

        private static void ShiftMappedButtonsSuppressTap()
        {
            AppProfile p = new AppProfile { ShiftEnabled = true, Middle = MouseAction.Copy,
                SideForward = MouseAction.Paste };
            MousePressState state = new MousePressState();
            MouseAction action;
            int replay;
            state.Down(4, p, true, out action);
            Check(!state.Down(3, p, true, out action) && action == MouseAction.Copy, "held shift retains mapped middle");
            state.ActionHandled(3);
            Check(state.Up(3, out replay), "mapped middle release consumed");
            Check(state.Up(4, out replay) && replay == 0, "mapped middle suppresses shift tap");
            state.Down(4, p, true, out action);
            Check(!state.Down(5, p, true, out action) && action == MouseAction.Paste, "held shift retains other side mapping");
            state.ActionHandled(5);
            Check(state.Up(4, out replay) && replay == 0, "mapped other side suppresses shift tap");
            Check(state.Up(5, out replay) && !state.HasPendingRelease, "other side release drains after shift release");
        }

        private static void ShiftSnapshotAndReleaseOrdering()
        {
            AppProfile original = new AppProfile { ShiftEnabled = true };
            AppProfile snapshot = original.Snapshot();
            AppProfile switched = new AppProfile { ShiftLeft = MouseAction.CloseTab };
            MousePressState state = new MousePressState();
            MouseAction action;
            int replay;
            state.Down(4, snapshot, true, out action);
            original.ShiftLeft = MouseAction.Copy;
            Check(!state.Down(1, switched, true, out action) && action == MouseAction.PreviousTab,
                "held layer retains original snapshot across focus and settings changes");
            state.ActionHandled(1);
            Check(state.Up(4, out replay) && replay == 0 && state.HasPendingRelease, "shift may release before layer click");
            Check(state.Up(1, out replay) && !state.HasPendingRelease, "layer click up suppressed after shift release");
            state.Down(4, snapshot, true, out action);
            state.Down(2, switched, true, out action);
            Check(action == MouseAction.NextTab, "shift right mapping");
            state.ActionHandled(2);
            Check(state.Up(2, out replay) && state.HasPendingRelease, "layer click may release before shift");
            Check(state.Up(4, out replay) && replay == 0 && !state.HasPendingRelease, "used shift release remains consumed");
        }

        private static void PassThroughAndFailedActions()
        {
            MousePressState state = new MousePressState();
            AppProfile p = new AppProfile { ShiftEnabled = true, Middle = MouseAction.Copy, ShiftLeft = MouseAction.PassThrough };
            MouseAction action;
            int replay;
            Check(!state.Down(3, p, true, out action) && action == MouseAction.Copy, "mapping returned for attempted injection");
            // No ActionHandled call: input insertion failed or conflicted with a held modifier.
            Check(!state.Up(3, out replay), "failed action does not consume release");
            state.Down(4, p, true, out action);
            Check(!state.Down(1, p, true, out action) && action == MouseAction.PassThrough, "unmapped shifted press passes through");
            Check(!state.Up(1, out replay), "unmapped shifted release passes through");
            Check(state.Up(4, out replay) && replay == 1, "unhandled layer does not consume tap");
            state.Down(4, p, true, out action);
            Check(state.Wheel(0, true) == MouseAction.PassThrough, "zero wheel delta passes through");
            state.Clear();
            Check(!state.HasPendingRelease && state.Wheel(120, true) == MouseAction.PassThrough, "clear removes held state");
        }
    }
}
