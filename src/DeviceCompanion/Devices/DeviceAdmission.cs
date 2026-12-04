// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace DeviceCompanion
{
    // A recognized but unreadable identity: enumeration proved the endpoint
    // exists, so the user can be asked before any HID handle is opened.
    internal readonly record struct DeviceCandidate(string ModelId, string DisplayName, string Manufacturer);

    // Shared by both monitors and the shell. Monitors ask IsAccepted before
    // opening a handle; the shell persists Accept/Decline and shows pending ones.
    internal sealed class DeviceAdmission
    {
        private readonly object gate = new object();
        private readonly HashSet<string> accepted = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> declined = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, DeviceCandidate> pending = new Dictionary<string, DeviceCandidate>(StringComparer.Ordinal);
        private readonly List<DeviceCandidate> order = new List<DeviceCandidate>();

        internal DeviceAdmission(IEnumerable<string> acceptedDevices, IEnumerable<string> declinedDevices)
        {
            foreach (string id in acceptedDevices ?? Array.Empty<string>())
                if (!String.IsNullOrWhiteSpace(id)) accepted.Add(id);
            foreach (string id in declinedDevices ?? Array.Empty<string>())
                if (!String.IsNullOrWhiteSpace(id) && !accepted.Contains(id)) declined.Add(id);
        }

        // Raised on the detecting monitor worker; the shell must post to the UI.
        internal event Action<DeviceCandidate> CandidateDetected;
        // Raised on an explicit accept so a waiting monitor retries immediately.
        internal event Action Changed;

        internal bool IsAccepted(string modelId)
        {
            if (String.IsNullOrEmpty(modelId)) return false;
            lock (gate) return accepted.Contains(modelId);
        }

        internal bool IsDeclined(string modelId)
        {
            if (String.IsNullOrEmpty(modelId)) return false;
            lock (gate) return declined.Contains(modelId);
        }

        internal IReadOnlyList<DeviceCandidate> Pending
        {
            get { lock (gate) return order.ToArray(); }
        }

        // Recognition is cheap and idempotent: one prompt per pending device.
        internal void Detect(DeviceCandidate candidate)
        {
            if (String.IsNullOrEmpty(candidate.ModelId)) return;
            lock (gate)
            {
                if (accepted.Contains(candidate.ModelId) || declined.Contains(candidate.ModelId) ||
                    pending.ContainsKey(candidate.ModelId)) return;
                pending.Add(candidate.ModelId, candidate);
                order.Add(candidate);
            }
            CandidateDetected?.Invoke(candidate);
        }

        internal void Accept(string modelId)
        {
            if (String.IsNullOrEmpty(modelId)) return;
            lock (gate)
            {
                accepted.Add(modelId);
                declined.Remove(modelId);
                RemovePending(modelId);
            }
            Changed?.Invoke();
        }

        internal void Decline(string modelId)
        {
            if (String.IsNullOrEmpty(modelId)) return;
            lock (gate)
            {
                declined.Add(modelId);
                RemovePending(modelId);
            }
        }

        private void RemovePending(string modelId)
        {
            if (!pending.Remove(modelId)) return;
            for (int i = order.Count - 1; i >= 0; i--)
                if (String.Equals(order[i].ModelId, modelId, StringComparison.Ordinal)) order.RemoveAt(i);
        }
    }
}
