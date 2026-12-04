// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace DeviceCompanion
{
    [Flags]
    public enum PeripheralCapabilities { None = 0, Battery = 1, Dpi = 2, Polling = 4, Settings = 8, InputTester = 16 }

    public sealed class PeripheralSettings
    {
        public int DpiMinimum { get; }
        public int DpiMaximum { get; }
        public int DpiStep { get; }
        public int StageCount { get; }
        public IReadOnlyList<int> PollingRates { get; }
        internal PeripheralSettings(int minimum, int maximum, int step, int stages, params int[] pollingRates)
        {
            DpiMinimum = minimum; DpiMaximum = maximum; DpiStep = step; StageCount = stages;
            PollingRates = Array.AsReadOnly(pollingRates);
        }
    }

    public sealed class PeripheralTransportIdentity
    {
        public PointerTransport Transport { get; }
        public ushort VendorId { get; }
        public ushort ProductId { get; }
        public int InterfaceNumber { get; }
        public ushort UsagePage { get; }
        public ushort Usage { get; }
        public byte ReportId { get; }
        public int InputPayloadBytes { get; }
        public int OutputPayloadBytes { get; }
        public int FeaturePayloadBytes { get; }
        internal PeripheralTransportIdentity(PointerTransport transport, ushort vendor, ushort product, int interfaceNumber,
            ushort usagePage, ushort usage, byte reportId, int inputBytes, int outputBytes, int featureBytes)
        {
            Transport = transport; VendorId = vendor; ProductId = product; InterfaceNumber = interfaceNumber;
            UsagePage = usagePage; Usage = usage; ReportId = reportId;
            InputPayloadBytes = inputBytes; OutputPayloadBytes = outputBytes; FeaturePayloadBytes = featureBytes;
        }
    }

    public abstract class PeripheralDefinition : IPeripheralProfile
    {
        public abstract string Id { get; }
        public abstract string DisplayName { get; }
        public abstract string Manufacturer { get; }
        public abstract PeripheralCategory Category { get; }
        public abstract bool IsPlugin { get; }
        public abstract bool UseCategoryGlyph { get; }
        public abstract PeripheralCapabilities Capabilities { get; }
        public abstract PeripheralSettings Settings { get; }
        public abstract IReadOnlyList<PeripheralTransportIdentity> SupportedTransports { get; }
        public abstract bool SupportsDpiNotifications(PointerTransport transport);
        public abstract bool SupportsSettingsWrites(PointerTransport transport, string firmware);
        internal abstract bool TryMatch(HidEndpoint endpoint, out PeripheralTransportIdentity identity);
        internal abstract bool TryMatchInput(PeripheralInputIdentity input, out PointerTransport transport);
        internal abstract PeripheralCandidate SelectDevice(IReadOnlyList<PeripheralCandidate> candidates);
        internal abstract void ValidateRequested(PointerSnapshot expected, int[] dpi, int stage, int polling);
        internal abstract IPeripheralDriver Open(PeripheralCandidate candidate, IHidReportTransport transport);
    }

    internal sealed class PeripheralCandidate
    {
        internal HidEndpoint Endpoint { get; }
        internal PeripheralDefinition Model { get; }
        internal PeripheralTransportIdentity Identity { get; }
        internal PeripheralCandidate(HidEndpoint endpoint, PeripheralDefinition model, PeripheralTransportIdentity identity)
        { Endpoint = endpoint; Model = model; Identity = identity; }
    }

    internal interface IPeripheralDriver : IDisposable
    {
        PeripheralDefinition Model { get; }
        PointerTransport Transport { get; }
        bool IsConnected { get; }
        DeviceConnectionState Connection { get; }
        BatteryState Battery { get; }
        StageNotificationOrder Notifications { get; }
        event Action<int> StageChanged;
        event Action<BatteryReading> BatteryChanged;
        event Action<ConnectionReading> ConnectionChanged;
        PointerSnapshot ReadSnapshot();
        PointerSnapshot Apply(PointerSnapshot expected, int[] dpi, int activeStage, int pollingCode);
        bool ReadNotification(int timeoutMilliseconds);
        void AttachDiagnostics(IDiagnosticSink sink);
    }
}
