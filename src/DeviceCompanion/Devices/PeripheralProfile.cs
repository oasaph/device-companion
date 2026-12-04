// SPDX-License-Identifier: AGPL-3.0-only
namespace DeviceCompanion
{
    // The categories the shell renders. A category only describes intent: a
    // built-in codec is what makes settings or input observation possible.
    public enum PeripheralCategory { Pointer, Audio, Keyboard, Controller, Other }

    // Everything the shell needs to render a device without knowing its kind:
    // built-in profiles and descriptor plugins both satisfy this contract.
    public interface IPeripheralProfile
    {
        string Id { get; }
        string DisplayName { get; }
        string Manufacturer { get; }
        PeripheralCategory Category { get; }
        PeripheralCapabilities Capabilities { get; }
        bool IsPlugin { get; }
        // Built-ins keep brand artwork; plugins use a drawn category glyph.
        bool UseCategoryGlyph { get; }
    }
}
