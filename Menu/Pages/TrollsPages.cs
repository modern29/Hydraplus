using System.Collections.Generic;

namespace HydralumMobile;

internal static class TrollsPages
{
    internal static Category Make() => new("Trolls",
        new Page("Trolls", General, Changes)
    );

    private static string Changes()
        => $"{PlayerTools.State()} {TrollTools.WatchedStatus} {TrollTools.SkinOverflowLabel} {TrollTools.NullstormLabel}";

    private static void General(PageBuilder p)
    {
        p.Heading("Non-Host Lobby Crashers");
        p.Info("Join someone else's lobby. Each overflow runs for up to 30 seconds and stops when the lobby disappears or you disconnect.");

        Row skin = p.Action("Skin Overflow", "Start", TrollTools.StartSkinOverflow,
            "Continuously floods missing-skin RPCs. Pressing Start again restarts its 30-second timer.");
        skin.LiveLabel = () => TrollTools.SkinOverflowLabel;

        Row nullstorm = p.Action("Nullstorm", "Start", TrollTools.StartNullstorm,
            "Uses the supplied missing-hat overflow. Starting it replaces any overflow already running.");
        nullstorm.LiveLabel = () => TrollTools.NullstormLabel;

        p.Heading("Host Penalty");
        p.Action("Temp Ban All", "Ban All", TrollTools.TempBanAll,
            "Host only. Uses the supplied 98-packet leave-penalty routine and targets the other players, not you.").Sure().Host();

        p.Heading("Disconnect Player");
        p.Info("Non-host disconnect uses Hydra's ventilation exploit. It needs a server-authoritative game with ShipStatus loaded and cannot disconnect the host.");
        p.Switch("Anti-Rejoin", () => TrollTools.AntiRejoin, v => TrollTools.AntiRejoin = v,
            "Automatically disconnects the last player you disconnected whenever they return. PUID or friend code tracking survives name changes.");
        p.Info("").GetText = () => TrollTools.WatchedStatus;

        List<PlayerControl> players = PlayerTools.All();
        bool any = false;
        foreach (PlayerControl player in players)
        {
            if (!PlayerTools.Here(player) || player.AmOwner) continue;
            any = true;
            PlayerControl it = player;
            Row disconnect = p.Action(PlayerTools.Name(it), "Disconnect",
                () => TrollTools.DisconnectPlayer(it), PlayerTools.About(it));
            disconnect.Mark = PlayerTools.ColorOf(it);
        }

        if (!any) p.Info("Join a lobby with another player to use Disconnect Player.");
    }
}
