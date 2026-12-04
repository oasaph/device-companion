// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace DeviceCompanion
{
    [DataContract]
    public sealed class BatteryHistorySample
    {
        [DataMember(IsRequired = true)] public DateTime ObservedAt;
        [DataMember(IsRequired = true)] public int Percent;
        [DataMember(IsRequired = true)] public bool Charging;
        [DataMember(IsRequired = true)] public string Source;
        [DataMember] public string ModelId = DeviceConfigCatalog.If603.Id;
        [OnDeserializing] private void InitializeModel(StreamingContext context) { ModelId = DeviceConfigCatalog.If603.Id; }
        internal BatteryHistorySample Copy() { return (BatteryHistorySample)MemberwiseClone(); }
    }

    [DataContract]
    public sealed class BatteryChargeSession
    {
        // A null StartAt means charging was already in progress when observation began.
        [DataMember(IsRequired = true)] public DateTime? StartAt;
        [DataMember(IsRequired = true)] public DateTime FirstObservedAt;
        [DataMember(IsRequired = true)] public DateTime LastObservedAt;
        [DataMember(IsRequired = true)] public DateTime? EndAt;
        [DataMember(IsRequired = true)] public int StartPercent;
        [DataMember(IsRequired = true)] public int EndPercent;
        [DataMember(IsRequired = true)] public double ObservedSeconds;
        [DataMember(IsRequired = true)] public string State;
        [DataMember(IsRequired = true)] public string Reason;
        [DataMember] public string ModelId = DeviceConfigCatalog.If603.Id;
        [OnDeserializing] private void InitializeModel(StreamingContext context) { ModelId = DeviceConfigCatalog.If603.Id; }
        public int PercentagePoints { get { return EndPercent - StartPercent; } }
        internal BatteryChargeSession Copy() { return (BatteryChargeSession)MemberwiseClone(); }
    }

    [DataContract]
    public sealed class BatteryHistoryGap
    {
        [DataMember(IsRequired = true)] public DateTime ObservedAt;
        [DataMember(IsRequired = true)] public string Reason;
        // Null on legacy and application-wide gaps: those bound every device.
        [DataMember] public string ModelId;
        internal BatteryHistoryGap Copy() { return (BatteryHistoryGap)MemberwiseClone(); }
    }

    [DataContract]
    public sealed class BatteryHistorySnapshot
    {
        [DataMember(IsRequired = true)] public int Version = 1;
        [DataMember(IsRequired = true)] public DateTime StartedAt;
        [DataMember(IsRequired = true)] public List<BatteryHistorySample> Samples = new List<BatteryHistorySample>();
        [DataMember(IsRequired = true)] public List<BatteryChargeSession> Sessions = new List<BatteryChargeSession>();
        [DataMember(IsRequired = true)] public List<BatteryHistoryGap> Gaps = new List<BatteryHistoryGap>();
    }

    // UI-thread owned. Samples are recorded at changes or 60-second heartbeats; saves
    // are batched to 60 seconds except session boundaries, gaps, explicit flush and exit.
    public sealed class BatteryHistoryStore : IDisposable
    {
        internal const int MaximumEntries = 20000;
        private readonly string path;
        private readonly Func<DateTime> clock;
        private BatteryHistorySnapshot data;
        // Interleaved devices are independent observations, not boundaries.
        private readonly Dictionary<string, BatteryHistorySample> previous = new Dictionary<string, BatteryHistorySample>(StringComparer.Ordinal);
        private readonly Dictionary<string, BatteryChargeSession> active = new Dictionary<string, BatteryChargeSession>(StringComparer.Ordinal);
        private readonly Dictionary<string, BatteryHistorySample> lastRecorded = new Dictionary<string, BatteryHistorySample>(StringComparer.Ordinal);
        private DateTime lastSave;
        private DateTime lastRetentionScan;
        private bool dirty;
        private bool preserveOriginal;
        private bool disposed;
        public event EventHandler Changed;
        public string LastError { get; private set; }
        internal string LastErrorReason { get; private set; } = "";

        public BatteryHistoryStore(string directory = null) : this(directory, delegate { return DateTime.UtcNow; }) { }

        internal BatteryHistoryStore(string directory, Func<DateTime> utcClock)
        {
            if (utcClock == null) throw new ArgumentNullException("utcClock");
            clock = utcClock;
            path = Path.Combine(directory ?? AppPaths.DataDirectory, "battery-history.json");
            data = NewHistory();
            LastError = "";
            if (!File.Exists(path)) return;
            bool oversized = false;
            try
            {
                BatteryHistorySnapshot loaded;
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length > 32 * 1024 * 1024) { oversized = true; throw new InvalidDataException(L.Get("Core.HistoryTooLarge")); }
                    loaded = (BatteryHistorySnapshot)new DataContractJsonSerializer(typeof(BatteryHistorySnapshot)).ReadObject(stream);
                }
                Validate(loaded);
                data = loaded;
                // Even an unclean exit must not bridge two processes into one session.
                foreach (BatteryChargeSession session in data.Sessions)
                {
                    if (session.State != "Active") continue;
                    session.State = "Incomplete";
                    session.Reason = "Application stopped; subsequent observation is a new session";
                    dirty = true;
                }
                if (data.Samples.Count != 0 || data.Sessions.Count != 0)
                {
                    data.Gaps.Add(new BatteryHistoryGap { ObservedAt = Now(), Reason = "Application started; unobserved interval" });
                    dirty = true;
                }
                Trim();
                Flush();
            }
            catch (Exception ex)
            {
                if (!IsStorageException(ex)) throw;
                data = NewHistory();
                preserveOriginal = true;
                LastError = L.Get("Core.HistoryLoadFailed", path, ex.Message);
                LastErrorReason = oversized ? "too-large" : "load";
            }
        }

        private DateTime Now() { return clock().ToUniversalTime(); }
        private BatteryHistorySnapshot NewHistory() { return new BatteryHistorySnapshot { StartedAt = Now() }; }

        public void Observe(BatteryReading reading)
        {
            EnsureOpen();
            string modelId = String.IsNullOrWhiteSpace(reading.ModelId) ? DeviceConfigCatalog.If603.Id : reading.ModelId;
            if (reading.Percent < 0 || reading.Percent > 100 || reading.ObservedAt == DateTime.MinValue)
            {
                MarkGap("Unknown battery reading", modelId);
                return;
            }
            DateTime at = reading.ObservedAt.ToUniversalTime();
            previous.TryGetValue(modelId, out BatteryHistorySample prev);
            if (prev != null && at < prev.ObservedAt)
            {
                MarkGap("Battery observation timestamp moved backwards", modelId);
                return;
            }
            if (prev != null && (at - prev.ObservedAt).TotalSeconds > 300)
            {
                MarkGap("More than five minutes without a battery observation", modelId);
                prev = null;
            }
            active.TryGetValue(modelId, out BatteryChargeSession session);
            BatteryHistorySample sample = new BatteryHistorySample {
                ObservedAt = at, Percent = reading.Percent, Charging = reading.Charging,
                Source = reading.IsNotification ? "Notification" : "Query", ModelId = modelId
            };
            bool boundary = false;
            if (sample.Charging)
            {
                if (session == null)
                {
                    session = new BatteryChargeSession {
                        StartAt = prev == null ? (DateTime?)null : at,
                        FirstObservedAt = at, LastObservedAt = at,
                        StartPercent = sample.Percent, EndPercent = sample.Percent,
                        ModelId = modelId,
                        State = "Active", Reason = prev == null ? "Charging start not observed" : ""
                    };
                    active[modelId] = session;
                    data.Sessions.Add(session);
                    boundary = true;
                }
                else
                {
                    session.ObservedSeconds += Math.Max(0, (at - session.LastObservedAt).TotalSeconds);
                    session.LastObservedAt = at;
                    session.EndPercent = sample.Percent;
                }
            }
            else if (session != null)
            {
                // The stop was observed, but its exact time inside the interval is unknown.
                // Do not count that interval as observed charging time.
                session.EndAt = at;
                session.EndPercent = sample.Percent;
                session.State = session.StartAt.HasValue ? "Completed" : "Incomplete";
                session.Reason = session.StartAt.HasValue ? "Charging stopped (observed)" : "Charging stopped; start not observed";
                active.Remove(modelId);
                boundary = true;
            }
            lastRecorded.TryGetValue(modelId, out BatteryHistorySample last);
            bool keep = prev == null || last == null || last.Percent != sample.Percent || last.Charging != sample.Charging ||
                last.Source != sample.Source || (at - last.ObservedAt).TotalSeconds >= 60;
            if (keep) data.Samples.Add(sample);
            previous[modelId] = sample;
            if (keep) lastRecorded[modelId] = sample;
            dirty = dirty || keep || active.ContainsKey(modelId) || boundary;
            Trim();
            if (boundary || (dirty && (Now() - lastSave).TotalSeconds >= 60)) Flush();
            if (keep || boundary) NotifyChanged();
        }

        // A model-scoped gap only ends that device's observation streak; a null
        // model closes every device (live pause, application exit).
        public void MarkGap(string reason, string modelId = null)
        {
            EnsureOpen();
            reason = String.IsNullOrWhiteSpace(reason) ? "Observation interrupted" : reason;
            if (reason.Length > 512) reason = reason.Substring(0, 512);
            if (String.IsNullOrEmpty(modelId))
            {
                if (previous.Count == 0 && active.Count == 0) return;
                foreach (BatteryChargeSession session in active.Values)
                {
                    session.State = "Incomplete";
                    session.Reason = reason;
                }
                active.Clear();
                previous.Clear();
                lastRecorded.Clear();
                data.Gaps.Add(new BatteryHistoryGap { ObservedAt = Now(), Reason = reason });
            }
            else
            {
                active.TryGetValue(modelId, out BatteryChargeSession session);
                if (!previous.ContainsKey(modelId) && session == null) return;
                if (session != null)
                {
                    session.State = "Incomplete";
                    session.Reason = reason;
                    active.Remove(modelId);
                }
                previous.Remove(modelId);
                lastRecorded.Remove(modelId);
                data.Gaps.Add(new BatteryHistoryGap { ObservedAt = Now(), Reason = reason, ModelId = modelId });
            }
            // EndAt stays null: a disconnect, pause or exit is not a charging stop.
            dirty = true;
            Trim();
            Flush();
            NotifyChanged();
        }

        public BatteryHistorySnapshot Snapshot()
        {
            EnsureOpen();
            Trim();
            BatteryHistorySnapshot copy = new BatteryHistorySnapshot { StartedAt = data.StartedAt };
            foreach (BatteryHistorySample sample in data.Samples) copy.Samples.Add(sample.Copy());
            foreach (BatteryChargeSession session in data.Sessions) copy.Sessions.Add(session.Copy());
            foreach (BatteryHistoryGap gap in data.Gaps) copy.Gaps.Add(gap.Copy());
            return copy;
        }

        public void Clear()
        {
            EnsureOpen();
            if (preserveOriginal)
            {
                try
                {
                    // Explicit Clear may resume recording, but never destroys unreadable evidence.
                    if (File.Exists(path)) File.Move(path, path + ".preserved." + Guid.NewGuid().ToString("N") + ".json");
                    preserveOriginal = false;
                }
                catch (Exception ex)
                {
                    if (!IsStorageException(ex)) throw;
                    SetError(L.Get("Core.HistoryPreserveFailed", ex.Message), "preserve");
                    return;
                }
            }
            data = NewHistory();
            previous.Clear();
            lastRecorded.Clear();
            active.Clear();
            dirty = true;
            Flush();
            NotifyChanged();
        }

        public void Flush()
        {
            EnsureOpen();
            if (!dirty || preserveOriginal) return;
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (FileStream stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(BatteryHistorySnapshot)).WriteObject(stream, data);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                dirty = false;
                lastSave = Now();
                if (LastError.Length != 0) SetError("", "");
            }
            catch (Exception ex)
            {
                if (!IsStorageException(ex)) throw;
                // Throttle retry writes too; observations continue safely in memory.
                lastSave = Now();
                SetError(L.Get("Core.HistorySaveFailed", ex.Message), "save");
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private void Trim()
        {
            DateTime now = Now();
            int removed = 0;
            if (lastRetentionScan == DateTime.MinValue || now < lastRetentionScan || (now - lastRetentionScan).TotalSeconds >= 60)
            {
                DateTime cutoff = now.AddDays(-30);
                removed += data.Samples.RemoveAll(delegate(BatteryHistorySample s) { return s.ObservedAt < cutoff; });
                removed += data.Sessions.RemoveAll(delegate(BatteryChargeSession s) { return !active.ContainsValue(s) && s.LastObservedAt < cutoff; });
                removed += data.Gaps.RemoveAll(delegate(BatteryHistoryGap g) { return g.ObservedAt < cutoff; });
                lastRetentionScan = now;
            }
            removed += TrimCount(data.Samples);
            removed += TrimCount(data.Sessions);
            removed += TrimCount(data.Gaps);
            dirty = dirty || removed != 0;
        }

        private static int TrimCount<T>(List<T> list)
        {
            int excess = Math.Max(0, list.Count - MaximumEntries);
            if (excess > 0) list.RemoveRange(0, excess);
            return excess;
        }

        private static void Validate(BatteryHistorySnapshot value)
        {
            if (value == null || value.Version != 1 || value.StartedAt == DateTime.MinValue || value.Samples == null || value.Sessions == null || value.Gaps == null)
                throw new InvalidDataException(L.Get("Core.HistoryHeaderInvalid"));
            if (value.Samples.Count > MaximumEntries || value.Sessions.Count > MaximumEntries || value.Gaps.Count > MaximumEntries)
                throw new InvalidDataException(L.Get("Core.HistoryRetentionInvalid"));
            foreach (BatteryHistorySample sample in value.Samples)
                if (sample == null || String.IsNullOrWhiteSpace(sample.ModelId) || sample.ObservedAt == DateTime.MinValue || sample.Percent < 0 || sample.Percent > 100 || (sample.Source != "Notification" && sample.Source != "Query"))
                    throw new InvalidDataException(L.Get("Core.HistorySampleInvalid"));
            HashSet<string> activeModels = new HashSet<string>(StringComparer.Ordinal);
            foreach (BatteryChargeSession session in value.Sessions)
            {
                if (session == null || String.IsNullOrWhiteSpace(session.ModelId) || session.FirstObservedAt == DateTime.MinValue || session.LastObservedAt < session.FirstObservedAt ||
                    session.StartPercent < 0 || session.StartPercent > 100 || session.EndPercent < 0 || session.EndPercent > 100 ||
                    Double.IsNaN(session.ObservedSeconds) || Double.IsInfinity(session.ObservedSeconds) || session.ObservedSeconds < 0 ||
                    // JSON dates retain milliseconds; elapsed seconds retain ticks.
                    // Truncating both endpoints can shorten the span by <1 ms.
                    session.ObservedSeconds > (session.LastObservedAt - session.FirstObservedAt).TotalSeconds + 0.001 ||
                    (session.StartAt.HasValue && session.StartAt.Value != session.FirstObservedAt) ||
                    (session.EndAt.HasValue && session.EndAt.Value < session.LastObservedAt) ||
                    (session.State != "Active" && session.State != "Completed" && session.State != "Incomplete") ||
                    (session.State == "Completed" && (!session.StartAt.HasValue || !session.EndAt.HasValue)) ||
                    (session.State == "Active" && session.EndAt.HasValue) || session.Reason == null || session.Reason.Length > 512)
                    throw new InvalidDataException(L.Get("Core.HistorySessionInvalid"));
                if (session.State == "Active" && !activeModels.Add(session.ModelId))
                    throw new InvalidDataException(L.Get("Core.HistoryMultipleActive"));
            }
            foreach (BatteryHistoryGap gap in value.Gaps)
                if (gap == null || gap.ObservedAt == DateTime.MinValue || String.IsNullOrWhiteSpace(gap.Reason) || gap.Reason.Length > 512)
                    throw new InvalidDataException(L.Get("Core.HistoryGapInvalid"));
        }

        private static bool IsStorageException(Exception ex)
        {
            return ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is SerializationException || ex is System.Xml.XmlException || ex is System.Security.SecurityException;
        }
        private void SetError(string message, string reason) { LastError = message; LastErrorReason = reason; NotifyChanged(); }
        private void NotifyChanged() { EventHandler handler = Changed; if (handler != null) handler(this, EventArgs.Empty); }
        private void EnsureOpen() { if (disposed) throw new ObjectDisposedException("BatteryHistoryStore"); }
        public void Dispose()
        {
            if (disposed) return;
            MarkGap("Application shutdown");
            Flush();
            disposed = true;
        }
    }
}
