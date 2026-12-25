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
            "Floods available skin RPCs for up to 30 seconds. " +
            "Use in someone else's lobby."
        );

        skin.LiveLabel = () => TrollTools.SkinOverflowLabel;
        skin.Also("Stop", TrollTools.StopSkinOverflow);

        Row nullstorm = p.Action(
            "Nullstorm",
            "Arm / Start",
            TrollTools.StartNullstorm,
            "Press before joining or while inside a public lobby. After the lobby " +
            "safety delay, it sends Nocturne's original immediate 350-packet attack " +
            "to every other player."
        );

        nullstorm.LiveLabel = () => TrollTools.NullstormLabel;
        nullstorm.Also("Disarm", TrollTools.StopNullstorm);

        p.Info(
            "Like Nocturne, Nullstorm requires a public lobby and is blocked for " +
            "Russian game/filter language. Skin Overflow stops automatically when " +
            "Nullstorm fires."
        );

        p.Heading("Disconnect Player — In Game");

        p.Info(
            "Uses Hydra's working in-game ventilation disconnect. The old targeted " +
            "lobby packet attack has been removed. The ventilation exploit cannot " +
            "disconnect the lobby host."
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
            p.Info("Join a game with another player to use Disconnect Player.");
        }
    }
}
