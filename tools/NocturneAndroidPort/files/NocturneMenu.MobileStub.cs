// Minimal shared input state for Nocturne runtime components.
// The original NocturneMenu partial classes and their UI are not compiled in the Android port.
namespace Nocturne;

internal static class NocturneMenu
{
    internal static bool Opened { get; set; }
    internal static bool Typing { get; set; }
    internal static bool Rebinding { get; set; }
    internal static bool ToggleRequest { get; set; }
}
