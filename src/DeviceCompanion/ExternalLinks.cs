// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace DeviceCompanion
{
    // One launcher boundary so every external address fails the same way.
    internal static class ExternalLinks
    {
        internal static async Task<bool> Open(Window owner, ViewDialogs dialogs, string uri)
        {
            bool opened;
            try { opened = await owner.Launcher.LaunchUriAsync(new Uri(uri)); }
            catch (Exception) { opened = false; }
            if (!opened) await dialogs.Message(owner, L.Get("Shell.LinkFailedTitle"), L.Get("Shell.LinkFailed", uri));
            return opened;
        }
    }
}
