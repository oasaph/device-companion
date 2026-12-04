// SPDX-License-Identifier: AGPL-3.0-only
namespace DeviceCompanion
{
    // Native failures carry the platform error code; the value is exported as a
    // number beside the mapped reason, never as free-form text.
    internal interface INativeErrorCode
    {
        int ErrorCode { get; }
    }
}
