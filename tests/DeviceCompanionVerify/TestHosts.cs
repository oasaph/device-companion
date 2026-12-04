// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace DeviceCompanion
{
    // Headless host composition: production adapters around fake monitors, plus
    // descriptor sessions whose profile came through the real validator.
    internal static class TestHosts
    {
        internal static PeripheralHost Create(PeripheralDefinition model, PointerMonitor monitor,
            IHeadsetMonitor audio = null, IReadOnlyList<IPeripheralSession> extra = null, IReadOnlyList<PluginIssue> issues = null)
        {
            var sessions = new List<IPeripheralSession>();
            var profiles = new List<IPeripheralProfile>();
            var pointer = new PointerSession(model, monitor);
            sessions.Add(pointer);
            profiles.Add(pointer.Profile);
            if (audio != null)
            {
                var session = new AudioSession(DeviceConfigCatalog.G535, audio);
                sessions.Add(session);
                profiles.Add(session.Profile);
            }
            if (extra != null)
                foreach (IPeripheralSession session in extra) { sessions.Add(session); profiles.Add(session.Profile); }
            return new PeripheralHost(sessions, profiles, issues ?? Array.Empty<PluginIssue>());
        }

        internal static DescriptorFixtureSession Descriptor(string id = "test.keyboard", string displayName = "Acme Keyboard",
            string category = "keyboard")
        {
            string json = "{\"schemaVersion\":1,\"protocol\":\"descriptor.v1\",\"id\":\"" + id + "\",\"displayName\":\"" + displayName +
                "\",\"manufacturer\":\"Acme\",\"category\":\"" + category + "\",\"matches\":[{\"vendorId\":4660,\"productId\":22136," +
                "\"interface\":0,\"usagePage\":65280,\"usage\":1,\"reportId\":0,\"inputBytes\":8,\"outputBytes\":8,\"featureBytes\":0}]," +
                "\"battery\":{\"query\":\"00A1010000000000\",\"prefix\":\"00A1\",\"percentByte\":4,\"percentMask\":255," +
                "\"percentShift\":0,\"chargingByte\":5,\"chargingMask\":3,\"chargingShift\":0,\"chargingValues\":{\"1\":\"discharging\",\"3\":\"charging\"}," +
                "\"invalidPercent\":[255]}}";
            DeviceConfig config = DeviceConfigLoader.Parse(Encoding.UTF8.GetBytes(json), id + ".json", false);
            return new DescriptorFixtureSession(new DescriptorDefinition(config));
        }
    }

    // Shell-level fake: state changes are published by the test, not a worker.
    internal sealed class DescriptorFixtureSession : IPeripheralSession
    {
        private readonly PeripheralSessionState state = new PeripheralSessionState();

        internal DescriptorFixtureSession(DescriptorDefinition profile) { Profile = profile; }

        public IPeripheralProfile Profile { get; }
        public PeripheralSessionState State => state;
        public event Action Changed;
        public IPointerSession Pointer => null;
        public IAudioSession Audio => null;
        internal DescriptorDefinition Definition => (DescriptorDefinition)Profile;

        public void Start() { }
        public Task StopAsync() => Task.CompletedTask;
        public void Configure(bool live, int reconciliationSeconds) { }
        public void AttachDiagnostics(IDiagnosticSink sink) { }
        public void SetAdmission(DeviceAdmission admission) { }
        public Task RefreshAsync() => Task.CompletedTask;

        internal void Publish(int percent, bool charging)
        {
            state.Connected = true;
            state.EverConnected = true;
            state.BatteryPercent = percent;
            state.Charging = charging;
            state.Transport = "USB";
            state.ObservedAt = DateTime.UtcNow;
            Changed?.Invoke();
        }

        internal void Disconnect()
        {
            state.Connected = false;
            state.BatteryPercent = -1;
            state.ObservedAt = DateTime.UtcNow;
            Changed?.Invoke();
        }
    }
}
