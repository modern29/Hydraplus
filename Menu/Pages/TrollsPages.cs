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

        Row skin = p.Action("Skin Overflow", "Start", TrollTools.StartSkinOverflow,
            "Floods every available skin RPC for up to 30 seconds. Use in someone else's lobby.");
        skin.LiveLabel = () => TrollTools.SkinOverflowLabel;
        skin.Also("Stop", TrollTools.StopSkinOverflow);

        Row nullstorm = p.Action("Nullstorm", "Arm / Start", TrollTools.StartNullstorm,
            "Nocturne's real Nullstorm: 350 malformed reliable packets per player. Press before joining, then join a public lobby; it fires automatically.");
        nullstorm.LiveLabel = () => TrollTools.NullstormLabel;
        nullstorm.Also("Disarm", TrollTools.StopNullstorm);

        p.Info("Nullstorm is blocked for Russian game/filter language and private lobbies, matching Nocturne.");

        p.Heading("Host Penalty");
        p.Action("Temp Ban All", "Ban All", TrollTools.TempBanAll,
            "Host only. Uses the supplied 98-packet leave-penalty routine and targets the other players, not you.").Sure().Host();

        p.Heading("Disconnect Player");
        p.Info("In a lobby, sends a targeted Viper-style RPC overload. In-game, uses Hydra's ventilation exploit when server anticheat is present.");
        p.Switch("Anti-Rejoin", () => TrollTools.AntiRejoin, v => TrollTools.AntiRejoin = v,
            "Automatically disconnects the last successfully targeted player when they return. PUID or friend code tracking survives name changes.");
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
