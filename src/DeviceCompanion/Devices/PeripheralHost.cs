// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    // Owns every device session in one place. The shell renders host.Profiles
    // in registration order and never needs to know which codec a profile uses.
    internal sealed class PeripheralHost : IDisposable
    {
        private bool disposed;

        internal PeripheralHost(IHidBackend backend, DiagnosticsState diagnostics, DeviceAdmission admission,
            IReadOnlyList<DescriptorDefinition> plugins, IReadOnlyList<PluginIssue> pluginIssues)
        {
            if (backend == null) throw new ArgumentNullException(nameof(backend));
            var pointer = new PointerSession(DeviceConfigCatalog.If603,
                new PointerMonitor(new PeripheralRegistry(backend, DeviceConfigCatalog.If603), null, null, diagnostics));
            var audio = new AudioSession(DeviceConfigCatalog.G535, new HeadsetMonitor(backend, diagnostics, DeviceConfigCatalog.G535));

            plugins ??= Array.Empty<DescriptorDefinition>();
            var ordered = new List<DescriptorDefinition>(plugins);
            ordered.Sort((left, right) =>
            {
                int order = String.Compare(left.DisplayName, right.DisplayName, StringComparison.OrdinalIgnoreCase);
                return order != 0 ? order : String.CompareOrdinal(left.PersistedId, right.PersistedId);
            });

            var sessions = new List<IPeripheralSession> { pointer, audio };
            var profiles = new List<IPeripheralProfile> { pointer.Profile, audio.Profile };
            foreach (DescriptorDefinition plugin in ordered)
            {
                DescriptorDefinition self = plugin;
                sessions.Add(new DescriptorSession(plugin, backend, endpoint => Reject(self, ordered, endpoint), diagnostics));
                profiles.Add(plugin);
            }

            Sessions = sessions.AsReadOnly();
            Profiles = profiles.AsReadOnly();
            PluginIssues = pluginIssues ?? Array.Empty<PluginIssue>();
            SetAdmission(admission);
        }

        // Headless composition: tests inject fake sessions and profiles directly.
        internal PeripheralHost(IReadOnlyList<IPeripheralSession> sessions, IReadOnlyList<IPeripheralProfile> profiles,
            IReadOnlyList<PluginIssue> pluginIssues)
        {
            Sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
            Profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
            PluginIssues = pluginIssues ?? Array.Empty<PluginIssue>();
        }

        internal IReadOnlyList<IPeripheralSession> Sessions { get; }
        internal IReadOnlyList<IPeripheralProfile> Profiles { get; }
        internal IReadOnlyList<PluginIssue> PluginIssues { get; }

        internal void Start()
        {
            foreach (IPeripheralSession session in Sessions) session.Start();
        }

        internal async Task StopAsync()
        {
            Exception first = null;
            foreach (IPeripheralSession session in Sessions)
            {
                try { await session.StopAsync(); }
                catch (Exception error) { if (first == null) first = error; }
            }
            if (first != null) throw first;
        }

        internal void Configure(bool live, int reconciliationSeconds)
        {
            foreach (IPeripheralSession session in Sessions) session.Configure(live, reconciliationSeconds);
        }

        internal void AttachDiagnostics(IDiagnosticSink sink)
        {
            foreach (IPeripheralSession session in Sessions) session.AttachDiagnostics(sink);
        }

        internal void SetAdmission(DeviceAdmission admission)
        {
            if (admission == null) return;
            foreach (IPeripheralSession session in Sessions) session.SetAdmission(admission);
        }

        internal async Task RefreshAllAsync()
        {
            Exception first = null;
            foreach (IPeripheralSession session in Sessions)
            {
                try { await session.RefreshAsync(); }
                catch (Exception error) { if (first == null) first = error; }
            }
            if (first != null) throw first;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { StopAsync().GetAwaiter().GetResult(); }
            catch (Exception) { }
        }

        // Built-ins own an endpoint first; two descriptors claiming the same
        // endpoint stay closed rather than guessing.
        private static string Reject(DescriptorDefinition self, IReadOnlyList<DescriptorDefinition> plugins, HidEndpoint endpoint)
        {
            if (DeviceConfigCatalog.If603.TryMatch(endpoint, out _) || DeviceConfigCatalog.G535.TryMatch(endpoint, out _))
                return "plugin-shadowed";
            foreach (DescriptorDefinition other in plugins)
                if (!ReferenceEquals(other, self) && other.Matches(endpoint)) return "plugin-ambiguous";
            return null;
        }
    }
}
