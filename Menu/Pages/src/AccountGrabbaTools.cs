using System;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Epic.OnlineServices;
using Epic.OnlineServices.Connect;
using InnerNet;
using UnityEngine;

namespace HydralumMobile;

internal static class AccountGrabbaTools
{
    private const ulong SteamId64Base = 76561197960265728UL;

    private static readonly HttpClient Http = new HttpClient
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static PlayerControl selectedPlayer;
    private static string selectedProfileUrl = "";
    private static string selectedCopyText = "";
    private static int lookupVersion;

    private static string selectedDetails =
        "Select Get Account beside a Steam, Epic, Microsoft Store, " +
        "macOS, or itch.io player.";

    internal static string SelectedDetails => selectedDetails;

    internal static bool IsPc(PlayerControl player)
    {
        ClientData client = FindClient(player);

        if (client == null || client.PlatformData == null)
            return false;

        return IsPcPlatform(client.PlatformData.Platform);
    }

    internal static string Summary(PlayerControl player)
    {
        ClientData client = FindClient(player);

        if (client == null || client.PlatformData == null)
            return "Platform data unavailable";

        PlatformSpecificData data = client.PlatformData;
        string platform = FriendlyPlatform(data.Platform);
        string platformName = Clean(data.PlatformName);

        if (platformName.Length > 0)
            return $"{platform} • {platformName}";

        return platform;
    }

    internal static void Select(PlayerControl player)
    {
        if (!PlayerTools.Here(player))
        {
            selectedDetails = "That player is no longer in the lobby.";
            return;
        }

        selectedPlayer = player;
        selectedProfileUrl = "";

        int requestVersion = Interlocked.Increment(ref lookupVersion);

        string playerName = PlayerTools.Name(player);
        ClientData client = FindClient(player);

        if (client == null || client.PlatformData == null)
        {
            selectedDetails =
                $"{playerName}: no ClientData/PlatformData is available yet.";

            selectedCopyText = selectedDetails;
            return;
        }

        PlatformSpecificData data = client.PlatformData;
        Platforms platform = data.Platform;

        var text = new StringBuilder();

        text.Append("Among Us name: ");
        text.AppendLine(playerName);

        text.Append("Platform: ");
        text.AppendLine(FriendlyPlatform(platform));

        string productUserId = "";

        if (player.Data != null)
        {
            AddLine(text, "Among Us friend code", player.Data.FriendCode);

            // In this game version, the remote player's EOS Product User ID
            // is stored here, not on PlatformSpecificData.
            productUserId = Clean(player.Data.Puid);

            AddLine(text, "EOS Product User ID", productUserId);
        }

        AddLine(text, "Platform display name", data.PlatformName);

        string provider = "";
        string linkedId = "";
        string linkedName = "";
        string resolveStatus = "";

        if (platform == Platforms.StandaloneSteamPC ||
            platform == Platforms.StandaloneItch)
        {
            ResolveLinkedAccount(
                data,
                productUserId,
                platform,
                out provider,
                out linkedId,
                out linkedName,
                out resolveStatus
            );
        }

        if (provider.Length == 0)
        {
            if (platform == Platforms.StandaloneSteamPC)
                provider = "Steam";
            else if (platform == Platforms.StandaloneItch)
                provider = "itch.io";
        }

        if (linkedName.Length == 0)
            linkedName = Clean(data.PlatformName);

        text.AppendLine();
        text.AppendLine("Linked accounts");

        if (provider.Length > 0 &&
            (linkedName.Length > 0 || linkedId.Length > 0))
        {
            text.Append(provider);
            text.Append(": ");

            if (linkedName.Length > 0)
                text.Append(linkedName);

            if (linkedId.Length > 0)
            {
                if (linkedName.Length > 0)
                    text.Append("  ");

                text.Append(linkedId);
            }

            text.AppendLine();
        }

        string steamId = "";

        if (platform == Platforms.StandaloneSteamPC)
        {
            steamId = NormalizeSteamId64(linkedId);

            if (steamId.Length > 0)
            {
                string friendCode = SteamFriendCode(steamId);

                AddLine(text, "SteamID64", steamId);
                AddLine(text, "Steam friend code", friendCode);

                selectedProfileUrl =
                    "https://steamcommunity.com/profiles/" + steamId;

                text.Append("Steam profile: ");
                text.AppendLine(selectedProfileUrl);
            }
            else
            {
                text.AppendLine(
                    "The linked SteamID64 was not available from EOS yet. " +
                    "Wait a moment and press Check Again."
                );
            }
        }
        else if (platform == Platforms.StandaloneItch)
        {
            AddLine(text, "itch.io account ID", linkedId);
            AddLine(text, "itch.io account name", linkedName);

            if (linkedName.Length > 0)
            {
                selectedProfileUrl =
                    "https://itch.io/profile/" +
                    Uri.EscapeDataString(linkedName);

                text.Append("itch.io profile: ");
                text.AppendLine(selectedProfileUrl);
            }
        }
        else
        {
            text.AppendLine(
                "This PC platform does not use the Steam/itch.io " +
                "linked-account lookup."
            );
        }

        if (resolveStatus.Length > 0 &&
            linkedId.Length == 0)
        {
            text.Append("EOS status: ");
            text.AppendLine(resolveStatus);
        }

        string baseDetails = text.ToString();

        selectedDetails = baseDetails;
        selectedCopyText = baseDetails;

        MenuPlugin.Window.Say(
            linkedId.Length > 0
                ? $"Found {provider} account data for {playerName}."
                : $"Loaded platform data for {playerName}."
        );

        if (steamId.Length > 0)
        {
            _ = LoadSteamProfileAsync(
                requestVersion,
                steamId,
                baseDetails
            );
        }
    }

    internal static void Refresh()
    {
        if (selectedPlayer == null ||
            !PlayerTools.Here(selectedPlayer))
        {
            selectedDetails = "Select a PC player first.";
            return;
        }

        Select(selectedPlayer);
    }

    internal static void OpenSelectedProfile()
    {
        if (selectedProfileUrl.Length == 0)
        {
            MenuPlugin.Window.Say(
                "No linked profile URL is available for the selected player."
            );
            return;
        }

        Application.OpenURL(selectedProfileUrl);
    }

    internal static void CopySelectedIds()
    {
        if (selectedCopyText.Length == 0)
        {
            MenuPlugin.Window.Say("Select a PC player first.");
            return;
        }

        GUIUtility.systemCopyBuffer = selectedCopyText;

        MenuPlugin.Window.Say(
            "Account identifiers copied to the clipboard."
        );
    }

    private static void ResolveLinkedAccount(
        PlatformSpecificData data,
        string productUserId,
        Platforms platform,
        out string provider,
        out string accountId,
        out string displayName,
        out string status)
    {
        provider = platform == Platforms.StandaloneSteamPC
            ? "Steam"
            : "itch.io";

        accountId = "";
        displayName = Clean(data.PlatformName);
        status = "";

        try
        {
            if (productUserId.Length == 0)
            {
                status = "The player has no EOS Product User ID.";
                return;
            }

            EOSManager eos = EOSManager.Instance;

            if (eos == null || eos.PlatformInterface == null)
            {
                status = "EOS is not initialized yet.";
                return;
            }

            if (string.IsNullOrWhiteSpace(eos.ProductUserId))
            {
                status = "Your local EOS Product User ID is unavailable.";
                return;
            }

            ConnectInterface connect =
                eos.PlatformInterface.GetConnectInterface();

            if (connect == null)
            {
                status = "EOS Connect is unavailable.";
                return;
            }

            // Convert the game's string PUIDs into EOS ProductUserId handles.
            ProductUserId targetProductUserId =
                ProductUserId.FromString(
                    new Utf8String(productUserId)
                );

            ProductUserId localProductUserId =
                ProductUserId.FromString(
                    new Utf8String(eos.ProductUserId)
                );

            if (targetProductUserId == null ||
                localProductUserId == null)
            {
                status = "The EOS Product User ID could not be parsed.";
                return;
            }

            ExternalAccountType accountType =
                platform == Platforms.StandaloneSteamPC
                    ? ExternalAccountType.Steam
                    : ExternalAccountType.Itchio;

            var mappingOptions = new GetProductUserIdMappingOptions
            {
                LocalUserId = localProductUserId,
                TargetProductUserId = targetProductUserId,
                AccountIdType = accountType
            };

            Result mappingResult = connect.GetProductUserIdMapping(
                ref mappingOptions,
                out Utf8String mappedAccountId
            );

            if (mappingResult == Result.Success)
            {
                accountId = Clean(mappedAccountId.ToString());
            }

            if (accountId.Length > 0)
            {
                status =
                    "Linked account ID resolved through EOS Connect.";

                return;
            }

            status =
                $"EOS mapping result: {mappingResult}. The remote player's " +
                "linked account may not be cached yet. Press Check Again " +
                "after a few seconds.";
        }
        catch (Exception ex)
        {
            status =
                "EOS linked-account lookup failed: " + ex.Message;
        }
    }

    private static async Task LoadSteamProfileAsync(
        int requestVersion,
        string steamId,
        string baseDetails)
    {
        try
        {
            string url =
                "https://steamcommunity.com/profiles/" +
                steamId +
                "/?xml=1";

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                url
            );

            request.Headers.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 AccountGrabba/1.0"
            );

            request.Headers.TryAddWithoutValidation(
                "Accept",
                "application/xml,text/xml,*/*"
            );

            using HttpResponseMessage response =
                await Http.SendAsync(request).ConfigureAwait(false);

            string body =
                await response.Content.ReadAsStringAsync()
                    .ConfigureAwait(false);

            if (requestVersion != lookupVersion)
                return;

            if (!response.IsSuccessStatusCode)
            {
                selectedDetails =
                    baseDetails +
                    "\nSteam public lookup: HTTP " +
                    (int)response.StatusCode;

                return;
            }

            XDocument document = XDocument.Parse(body);
            XElement root = document.Root;

            if (root == null)
            {
                selectedDetails =
                    baseDetails +
                    "\nSteam public lookup returned an empty response.";

                return;
            }

            if (root.Name.LocalName == "response")
            {
                string error = XmlValue(root, "error");

                selectedDetails =
                    baseDetails +
                    "\nSteam public lookup: " +
                    (error.Length > 0
                        ? error
                        : "No public profile returned.");

                return;
            }

            var profile = new StringBuilder(baseDetails);

            profile.AppendLine();
            profile.AppendLine("Public Steam profile");

            AddLine(
                profile,
                "Name",
                XmlValue(root, "steamID")
            );

            AddLine(
                profile,
                "Real name",
                XmlValue(root, "realname")
            );

            AddLine(
                profile,
                "Country",
                XmlValue(root, "location")
            );

            AddLine(
                profile,
                "State",
                XmlValue(root, "onlineState")
            );

            AddLine(
                profile,
                "Profile visibility",
                XmlValue(root, "privacyState")
            );

            AddLine(
                profile,
                "Created",
                XmlValue(root, "memberSince")
            );

            AddLine(
                profile,
                "Custom URL",
                XmlValue(root, "customURL")
            );

            AddLine(
                profile,
                "VAC banned",
                XmlValue(root, "vacBanned")
            );

            AddLine(
                profile,
                "Trade ban",
                XmlValue(root, "tradeBanState")
            );

            AddLine(
                profile,
                "Limited account",
                XmlValue(root, "isLimitedAccount")
            );

            AddLine(
                profile,
                "Avatar",
                XmlValue(root, "avatarFull")
            );

            string summary = XmlValue(root, "summary");

            if (summary.Length > 0)
            {
                profile.Append("Summary: ");
                profile.AppendLine(summary);
            }

            selectedDetails = profile.ToString();
        }
        catch (TaskCanceledException)
        {
            if (requestVersion == lookupVersion)
            {
                selectedDetails =
                    baseDetails +
                    "\nSteam public lookup timed out. " +
                    "You can still open the profile manually.";
            }
        }
        catch (Exception ex)
        {
            if (requestVersion == lookupVersion)
            {
                selectedDetails =
                    baseDetails +
                    "\nSteam public lookup failed: " +
                    ex.Message +
                    "\nYou can still open the profile manually.";
            }
        }
    }

    private static string NormalizeSteamId64(string value)
    {
        value = Clean(value);

        if (value.Length == 0)
            return "";

        if (ulong.TryParse(
                value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out ulong numeric))
        {
            // A normal individual SteamID64 is normally in this range.
            // Keep accepting other numeric values in case EOS returns an
            // account representation that needs conversion below.
            return numeric.ToString(CultureInfo.InvariantCulture);
        }

        // Support [U:1:accountId].
        if (value.StartsWith(
                "[U:1:",
                StringComparison.Ordinal
            ) &&
            value.EndsWith("]", StringComparison.Ordinal))
        {
            string accountPart = value.Substring(
                5,
                value.Length - 6
            );

            if (uint.TryParse(accountPart, out uint account))
            {
                return (SteamId64Base + account)
                    .ToString(CultureInfo.InvariantCulture);
            }
        }

        // Support STEAM_1:Y:Z and STEAM_0:Y:Z.
        if (value.StartsWith(
                "STEAM_",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            string[] parts = value.Split(':');

            if (parts.Length == 3 &&
                uint.TryParse(parts[1], out uint y) &&
                uint.TryParse(parts[2], out uint z))
            {
                return (
                    SteamId64Base +
                    y +
                    (2UL * z)
                ).ToString(CultureInfo.InvariantCulture);
            }
        }

        return "";
    }

    private static string SteamFriendCode(string steamId64)
    {
        if (!ulong.TryParse(
                steamId64,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out ulong id))
        {
            return "";
        }

        if (id < SteamId64Base)
            return "";

        return (id - SteamId64Base)
            .ToString(CultureInfo.InvariantCulture);
    }

    private static ClientData FindClient(PlayerControl player)
    {
        AmongUsClient amongUsClient = AmongUsClient.Instance;

        if (amongUsClient == null ||
            amongUsClient.allClients == null ||
            player == null ||
            player.Data == null)
        {
            return null;
        }

        int clientId = player.Data.ClientId;

        foreach (ClientData client in amongUsClient.allClients)
        {
            if (client != null && client.Id == clientId)
                return client;
        }

        return null;
    }

    private static bool IsPcPlatform(Platforms platform)
    {
        return platform.ToString().StartsWith(
            "Standalone",
            StringComparison.Ordinal
        );
    }

    private static string FriendlyPlatform(Platforms platform)
    {
        switch (platform.ToString())
        {
            case "StandaloneSteamPC":
                return "Steam (PC)";

            case "StandaloneEpicPC":
                return "Epic Games (PC)";

            case "StandaloneMac":
                return "macOS (PC)";

            case "StandaloneWin10":
                return "Microsoft Store (PC)";

            case "StandaloneItch":
                return "itch.io (PC)";

            case "StandaloneSteamDeck":
                return "Steam Deck";

            case "Android":
                return "Android";

            case "IPhone":
                return "iPhone/iPad";

            case "Switch":
                return "Nintendo Switch";

            case "Xbox":
                return "Xbox";

            case "Playstation":
                return "PlayStation";

            default:
                return platform.ToString();
        }
    }

    private static string XmlValue(XElement root, string name)
    {
        XElement element = root.Element(name);

        return element == null
            ? ""
            : Clean(element.Value);
    }

    private static string Clean(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";

        return value
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Trim();
    }

    private static void AddLine(
        StringBuilder text,
        string label,
        string value)
    {
        value = Clean(value);

        if (value.Length == 0 || value == "0")
            return;

        text.Append(label);
        text.Append(": ");
        text.AppendLine(value);
    }
}
