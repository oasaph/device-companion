using System;
namespace Hrebos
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
