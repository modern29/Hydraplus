using System;
using Hazel;
using HydraMenu.network;
using InnerNet;
using UnityEngine;
using HydraTools = HydraMenu.Utilities;

namespace HydralumMobile;

internal static class TrollTools
{
    private enum OverflowKind
    {
        None,
        Skin,
        Hat
    }

    private const string MissingCosmetic = "missing";
    private const float OverflowDuration = 30f;
    private const float WaveInterval = 0.05f;
    private const int RpcMessagesPerWave = 6;

    private static OverflowKind overflow;
    private static float overflowEnds;
    private static float nextOverflowWave;
    private static int overflowGameId;

    private static bool antiRejoin;
    private static WatchedPlayer watched;
    private static float nextAntiRejoinScan;
    private static float nextAntiRejoinKick;

    private sealed class WatchedPlayer
    {
        internal int GameId;
        internal int ClientId;
        internal string Puid = "";
        internal string FriendCode = "";
        internal string LastName = "";
    }

    internal static bool AntiRejoin
    {
        get => antiRejoin;
        set
        {
            antiRejoin = value;
            nextAntiRejoinScan = 0f;
            nextAntiRejoinKick = 0f;
            if (!value) watched = null;
        }
    }

    internal static string SkinOverflowLabel => OverflowLabel("Skin Overflow", OverflowKind.Skin);
    internal static string NullstormLabel => OverflowLabel("Nullstorm", OverflowKind.Hat);

    internal static string WatchedStatus
    {
        get
        {
            if (watched == null) return "Anti-Rejoin target: disconnect a player first.";

            string identity;
            if (watched.Puid.Length > 0) identity = "PUID";
            else if (watched.FriendCode.Length > 0) identity = "friend code";
            else identity = "client ID for this session; no PUID or friend code was available";

            return $"Anti-Rejoin target: {watched.LastName} ({identity}).";
        }
    }

    private static string OverflowLabel(string name, OverflowKind kind)
    {
        if (overflow != kind) return name;

        int remaining = Mathf.Max(0, Mathf.CeilToInt(overflowEnds - Time.unscaledTime));
        return $"{name} — {remaining}s";
    }

    internal static void StartSkinOverflow() => StartOverflow(OverflowKind.Skin);
    internal static void StartNullstorm() => StartOverflow(OverflowKind.Hat);

    private static void StartOverflow(OverflowKind kind)
    {
        AmongUsClient client = AmongUsClient.Instance;
        PlayerControl me = PlayerControl.LocalPlayer;

        if (client == null || !client.AmConnected || me == null || me.Data == null || LobbyBehaviour.Instance == null)
        {
            Say("Join a lobby first.");
            return;
        }

        if (client.AmHost)
        {
            Say("Skin Overflow and Nullstorm are intended for someone else's lobby; join as a non-host.");
            return;
        }

        overflow = kind;
        overflowGameId = client.GameId;
        overflowEnds = Time.unscaledTime + OverflowDuration;
        nextOverflowWave = Time.unscaledTime;

        Say(kind == OverflowKind.Skin
            ? "Skin Overflow started for up to 30 seconds."
            : "Nullstorm started for up to 30 seconds.");
    }

    private static void StopOverflow()
    {
        overflow = OverflowKind.None;
        overflowEnds = 0f;
        nextOverflowWave = 0f;
    }

    private static void TickOverflow()
    {
        if (overflow == OverflowKind.None) return;

        float now = Time.unscaledTime;
        AmongUsClient client = AmongUsClient.Instance;
        PlayerControl me = PlayerControl.LocalPlayer;

        if (client == null || !client.AmConnected || client.GameId != overflowGameId ||
            me == null || me.Data == null || LobbyBehaviour.Instance == null || now >= overflowEnds)
        {
            StopOverflow();
            return;
        }

        if (now < nextOverflowWave) return;
        nextOverflowWave = now + WaveInterval;

        NetworkedPlayerInfo.PlayerOutfit outfit = me.CurrentOutfit;
        if (outfit == null)
        {
            StopOverflow();
            return;
        }

        // Network-only handling avoids repeatedly rebuilding our own cosmetics.
        var batch = new BatchedMessage { skipLocalHandling = true };

        for (int i = 0; i < RpcMessagesPerWave; i++)
        {
            if (overflow == OverflowKind.Skin)
                batch.QueueSetSkinStr(me, MissingCosmetic, ++outfit.SkinSequenceId);
            else
                batch.QueueSetHatStr(me, MissingCosmetic, ++outfit.HatSequenceId);
        }

        batch.FinishBatch();
    }

    internal static void TempBanAll()
    {
        AmongUsClient client = AmongUsClient.Instance;
        if (client == null || !client.AmConnected || PlayerControl.LocalPlayer == null || LobbyBehaviour.Instance == null)
        {
            Say("Join a lobby first.");
            return;
        }

        if (!client.AmHost)
        {
            Say("Temp Ban All only works while you are the host.");
            return;
        }

        bool anyoneElse = false;
        foreach (PlayerControl player in PlayerTools.All())
        {
            if (!PlayerTools.Here(player) || player.AmOwner) continue;
            anyoneElse = true;
            break;
        }

        if (!anyoneElse)
        {
            Say("There are no other players to penalize.");
            return;
        }

        LobbyBehaviour.Instance.Despawn();

        // Supplied Ban480 leave-penalty routine: 98 empty, reliable GameData packets.
        for (int i = 0; i < 98; i++)
        {
            MessageWriter writer = MessageWriter.Get(SendOption.Reliable);
            writer.StartMessage((byte)2);
            writer.Write(client.GameId);
            writer.EndMessage();
            ((InnerNetClient)client).SendOrDisconnect(writer);
            writer.Recycle();
        }

        Say("Temp Ban All sent the leave-penalty packets to the lobby.");
    }

    internal static void DisconnectPlayer(PlayerControl player)
    {
        AmongUsClient client = AmongUsClient.Instance;
        if (client == null || !client.AmConnected)
        {
            Say("Join a game first.");
            return;
        }

        if (!PlayerTools.Here(player))
        {
            Say("That player has already left.");
            return;
        }

        if (player.AmOwner)
        {
            Say("Choose another player, not yourself.");
            return;
        }

        if (!client.AmHost)
        {
            if (PlayerTools.IsHost(player))
            {
                Say("The non-host ventilation exploit cannot disconnect the lobby host.");
                return;
            }

            if (ShipStatus.Instance == null)
            {
                Say("The non-host disconnect needs ShipStatus loaded; use it after the game has started.");
                return;
            }

            if (!HydraTools.IsAnticheatPresent())
            {
                Say("The non-host disconnect only works in server-authoritative lobbies.");
                return;
            }
        }

        Remember(player, client.GameId);
        nextAntiRejoinKick = Time.unscaledTime + 0.75f;
        nextAntiRejoinScan = 0f;

        PlayerTools.Kick(player);
        Say($"Disconnect sent to {watched.LastName}. This player is now remembered for Anti-Rejoin.");
    }

    private static void Remember(PlayerControl player, int gameId)
    {
        watched = new WatchedPlayer
        {
            GameId = gameId,
            ClientId = player.Data.ClientId,
            Puid = player.Data.Puid ?? "",
            FriendCode = player.Data.FriendCode ?? "",
            LastName = PlayerTools.Name(player)
        };
    }

    private static bool IsWatched(PlayerControl player)
    {
        if (watched == null || player == null || player.Data == null) return false;

        if (watched.Puid.Length > 0)
        {
            string puid = player.Data.Puid ?? "";
            return puid.Length > 0 && string.Equals(watched.Puid, puid, StringComparison.Ordinal);
        }

        if (watched.FriendCode.Length > 0)
        {
            string friendCode = player.Data.FriendCode ?? "";
            return friendCode.Length > 0 && string.Equals(watched.FriendCode, friendCode, StringComparison.OrdinalIgnoreCase);
        }

        // Fallback only when the game exposes no stable account identity.
        return player.Data.ClientId == watched.ClientId;
    }

    private static void TickAntiRejoin()
    {
        if (!antiRejoin || watched == null) return;

        float now = Time.unscaledTime;
        if (now < nextAntiRejoinScan) return;
        nextAntiRejoinScan = now + 0.25f;

        AmongUsClient client = AmongUsClient.Instance;
        if (client == null || !client.AmConnected || PlayerControl.LocalPlayer == null) return;

        if (client.GameId != watched.GameId)
        {
            watched = null;
            return;
        }

        if (!client.AmHost && ShipStatus.Instance == null) return;
        if (!client.AmHost && !HydraTools.IsAnticheatPresent()) return;
        if (now < nextAntiRejoinKick) return;

        foreach (PlayerControl player in PlayerTools.All())
        {
            if (!PlayerTools.Here(player) || player.AmOwner || !IsWatched(player)) continue;
            if (!client.AmHost && PlayerTools.IsHost(player)) continue;

            watched.LastName = PlayerTools.Name(player);
            nextAntiRejoinKick = now + 1f;
            PlayerTools.Kick(player);
            break;
        }
    }

    internal static void Tick()
    {
        TickOverflow();
        TickAntiRejoin();
    }

    private static void Say(string message) => MenuPlugin.Window.Say(message);
}
