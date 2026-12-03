// SPDX-License-Identifier: AGPL-3.0-only
using System;
namespace DeviceCompanion
{
    public interface IInputMappingController : IDisposable
    {
        event Action<string> ProfileChanged;
        string ActiveProfile { get; }
        string LastError { get; }
        bool IsEnabled { get; }
        bool HasPendingRelease { get; }
        void Configure(CompanionSettings settings);
        bool BeginShutdown();
    }
}
