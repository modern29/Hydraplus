using System.Collections.Generic;

namespace HydralumMobile;

internal static class MenuPages
{
    internal static List<Category> All() => new()
    {
        SelfPages.Make(),
        VisualsPages.Make(),
        PlayersPages.Make(),
        HostPages.Make(),
        HostPages.MakeShip(),
        DummyPages.Make(),
        SafetyPages.Make(),
        LooksChatPages.Make(),
        SettingsPages.Make(),
        TrollsPages.Make(),
    };
}
