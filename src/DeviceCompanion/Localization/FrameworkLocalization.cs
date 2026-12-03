// SPDX-License-Identifier: AGPL-3.0-only
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace DeviceCompanion
{
    internal static class FrameworkLocalization
    {
        private static bool installed;
        internal static void Install()
        {
            // Fluent's scrollbar template uses literal English accessible names.
            // Address named template parts, never translate arbitrary UI text.
            if (!installed)
            {
                Control.LoadedEvent.AddClassHandler<ScrollBar>((bar, _) => LocalizeScrollBar(bar));
                installed = true;
            }
            foreach (string suffix in new[] { "ScrollHere", "Top", "Bottom", "PageUp", "PageDown", "ScrollUp", "ScrollDown", "LeftEdge", "RightEdge", "PageLeft", "PageRight", "ScrollLeft", "ScrollRight" })
                Application.Current.Resources["StringScrollBar" + suffix] = L.Get("Framework.Scroll." + suffix);
        }

        private static void LocalizeScrollBar(ScrollBar bar)
        {
            bool vertical = bar.Orientation == Orientation.Vertical;
            foreach (var visual in bar.GetVisualDescendants())
            {
                if (visual is not Control control) continue;
                string key = control.Name switch {
                    "PART_LineUpButton" => vertical ? "ScrollUp" : "ScrollLeft",
                    "PART_LineDownButton" => vertical ? "ScrollDown" : "ScrollRight",
                    "PART_PageUpButton" => vertical ? "PageUp" : "PageLeft",
                    "PART_PageDownButton" => vertical ? "PageDown" : "PageRight",
                    _ => control is Thumb ? "Position" : null
                };
                if (key != null) AutomationProperties.SetName(control, L.Get("Framework.Scroll." + key));
            }
        }
    }
}
