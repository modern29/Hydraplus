using System.Collections.Generic;

namespace HydralumMobile;

internal static class TrollsPages
{
    internal static Category Make() => new("Trolls",
        new Page("Trolls", General, Changes)
    );

    private static string Changes()
        => $"{PlayerTools.State()} {TrollTools.WatchedStatus} " +
           $"{TrollTools.SkinOverflowLabel} {TrollTools.NullstormLabel}";

    private static void General(PageBuilder p)
    {
        p.Heading("Non-Host Lobby Crashers");

        Row skin = p.Action(
            "Skin Overflow",
            "Start",
            TrollTools.StartSkinOverflow,
            "Floods available skin RPCs at a server-friendly pace for up to 30 seconds. " +
            "Use in someone else's lobby."
        );

        skin.LiveLabel = () => TrollTools.SkinOverflowLabel;
        skin.Also("Stop", TrollTools.StopSkinOverflow);

        Row nullstorm = p.Action(
            "Nullstorm",
            "Arm / Start",
            TrollTools.StartNullstorm,
            "Press before joining, then join a public lobby. It waits for the lobby, " +
            "applies a 2-second delay, then sends paced Nocturne-style packets."
        );

        nullstorm.LiveLabel = () => TrollTools.NullstormLabel;
        nullstorm.Also("Disarm", TrollTools.StopNullstorm);

        p.Info(
            "Nullstorm is blocked for Russian game/filter language and private lobbies, " +
            "matching Nocturne."
        );

        p.Heading("Host Disconnect Penalty");

        p.Action(
            "Temp Ban All",
            "Apply Penalty",
            TrollTools.TempBanAll,
            "Host only. Uses the supplied Ban480 routine: despawns the local lobby and " +
            "sends 98 StartGame packets. This attempts to give the other players the " +
            "matchmaking disconnect penalty. It does NOT call KickPlayer and does NOT " +
            "create ordinary host bans. The exact penalty depends on the game/server version."
        ).Sure().Host();

        p.Heading("Disconnect Player");

        p.Info(
            "In a lobby, sends targeted Nocturne-style packets only to the chosen player. " +
            "In-game, retains the working Hydra ventilation disconnect."
        );

        p.Switch(
            "Anti-Rejoin",
            () => TrollTools.AntiRejoin,
            v => TrollTools.AntiRejoin = v,
            "Automatically disconnects the last targeted player when they return. " +
            "PUID or friend code tracking survives name changes."
        );

        p.Info("").GetText = () => TrollTools.WatchedStatus;

        List<PlayerControl> players = PlayerTools.All();
        bool any = false;

        foreach (PlayerControl player in players)
        {
            if (!PlayerTools.Here(player) || player.AmOwner)
                continue;

            any = true;
            PlayerControl it = player;

            Row disconnect = p.Action(
                PlayerTools.Name(it),
                "Disconnect",
                () => TrollTools.DisconnectPlayer(it),
                PlayerTools.About(it)
            );

            disconnect.Mark = PlayerTools.ColorOf(it);
        }

        if (!any)
        {
            p.Info("Join a lobby with another player to use Disconnect Player.");
        }
    }
}
