// SPDX-License-Identifier: AGPL-3.0-only
using System;
namespace DeviceCompanion
{
    internal static class EvdevSelection
    {
        internal static MouseObservationStatus Availability(bool hasHandler, bool hasNodes, bool explicitlyDisabled, string physicalId)
        {
            if (!hasHandler && explicitlyDisabled) return MouseObservationStatus.UnsupportedKernel;
            if (!hasHandler && !hasNodes) return MouseObservationStatus.UnsupportedDevice;
            return String.IsNullOrEmpty(physicalId) ? MouseObservationStatus.MissingDevice : MouseObservationStatus.Ready;
        }
        internal static bool Matches(PeripheralInputIdentity input, string physicalId)
        {
            return !String.IsNullOrEmpty(physicalId) && String.Equals(input.PhysicalId, physicalId, StringComparison.Ordinal) &&
                PeripheralRegistry.Default.TryMatchInput(input, out _, out _);
        }
        internal static bool SameOpenedDevice(PeripheralInputIdentity selected, PeripheralInputIdentity opened)
        {
            return !String.IsNullOrEmpty(selected.PhysicalId) && selected.PhysicalId == opened.PhysicalId &&
                selected.Bus == opened.Bus && selected.VendorId == opened.VendorId && selected.ProductId == opened.ProductId &&
                selected.InterfaceNumber == opened.InterfaceNumber && opened.IsMouse && opened.HasRelativeX && opened.HasRelativeY &&
                opened.HasLeft && opened.HasRight && opened.HasMiddle;
        }
    }
}
