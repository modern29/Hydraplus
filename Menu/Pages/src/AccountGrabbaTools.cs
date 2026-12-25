using System;
using System.Collections.Generic;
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

    private static readonly object CacheLock = new object();

    private static readonly Dictionary<string, CachedAccount> AccountCache =
        new Dictionary<string, CachedAccount>(StringComparer.Ordinal);

    private static PlayerControl selectedPlayer;
    private static string selectedProfileUrl = "";
    private static string selectedCopyText = "";
    private static int lookupVersion;

    private static string selectedDetails =
        "Select Get Account beside a Steam, Epic, Microsoft Store, " +
        "macOS, or itch.io player.";

    private sealed class CachedAccount
    {
        internal string Provider = "";
        internal string AccountId = "";
        internal string DisplayName = "";
    }

    private sealed class LinkedAccount
    {
        internal string AccountId = "";
        internal string Status = "";
    }

    private sealed class SteamProfileResult
    {
        internal string Name = "";
        internal string Details = "";
        internal string Error = "";
    }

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
        Platforms rawPlatform = data.Platform;
        string platform = FriendlyPlatform(rawPlatform);
        string provider = "";

        if (IsSteamPlatform(rawPlatform))
            provider = "Steam";
        else if (rawPlatform == Platforms.StandaloneItch)
            provider = "itch.io";

        if (provider.Length > 0 && player.Data != null)
        {
            string puid = Clean(player.Data.Puid);
            CachedAccount cached = GetCachedAccount(puid);

            if (cached != null && cached.Provider == provider)
            {
                string value = cached.DisplayName.Length > 0
                    ? cached.DisplayName
                    : cached.AccountId;

                if (value.Length > 0)
                    return $"{platform} • {provider}: {value}";
            }
        }

        // PlatformName can literally be TESTNAME. Do not present that as
        // though it were confirmed to be the player's Steam username.
        string reportedName = UsefulPlatformName(data.PlatformName);

        return reportedName.Length > 0
            ? $"{platform} • {reportedName}"
            : platform;
    }

    internal static void Select(PlayerControl player)
    {
        if (!PlayerTools.Here(player))
        {
            selectedDetails = "That player is no longer in the lobby.";
            selectedCopyText = selectedDetails;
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
        string reportedPlatformName = Clean(data.PlatformName);

        var text = new StringBuilder();

        text.Append("Among Us name: ");
        text.AppendLine(playerName);

        text.Append("Platform: ");
        text.AppendLine(FriendlyPlatform(platform));

        string productUserId = "";

        if (player.Data != null)
        {
            AddLine(
                text,
                "Among Us friend code",
                player.Data.FriendCode
            );

            productUserId = Clean(player.Data.Puid);

            AddLine(
                text,
                "EOS Product User ID",
                productUserId
            );
        }

        AddLine(
            text,
            "Name reported by Among Us",
            reportedPlatformName
        );

        bool steam = IsSteamPlatform(platform);
        bool itch = platform == Platforms.StandaloneItch;

        string baseDetails = text.ToString();

        if (!steam && !itch)
        {
            string unsupported =
                baseDetails +
                "\nThis PC platform does not use the Steam/itch.io " +
                "linked-account lookup.";

            SetSelected(requestVersion, unsupported);

            MenuPlugin.Window.Say(
                $"Loaded platform data for {playerName}."
            );

            return;
        }

        SetSelected(
            requestVersion,
            baseDetails +
            "\nQuerying EOS Connect for the linked account..."
        );

        _ = LoadSelectedAccountAsync(
            requestVersion,
            playerName,
            productUserId,
            platform,
            reportedPlatformName,
            baseDetails
        );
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

    private static async Task LoadSelectedAccountAsync(
        int requestVersion,
        string playerName,
        string productUserId,
        Platforms platform,
        string reportedPlatformName,
        string baseDetails)
    {
        bool steam = IsSteamPlatform(platform);
        string provider = steam ? "Steam" : "itch.io";

        LinkedAccount linked = await ResolveLinkedAccountAsync(
            productUserId,
            platform
        ).ConfigureAwait(false);

        if (requestVersion != lookupVersion)
            return;

        if (linked.AccountId.Length == 0)
        {
            var failed = new StringBuilder(baseDetails);

            failed.AppendLine();
            failed.AppendLine("Linked accounts");
            failed.Append(provider);
            failed.AppendLine(": not resolved yet");
            failed.Append("EOS status: ");
            failed.AppendLine(linked.Status);

            SetSelected(requestVersion, failed.ToString());

            MenuPlugin.Window.Say(
                $"EOS could not resolve the {provider} account for {playerName}."
            );

            return;
        }

        if (steam)
        {
            string steamId = NormalizeSteamId64(linked.AccountId);

            if (steamId.Length == 0)
            {
                string invalid =
                    baseDetails +
                    "\nLinked accounts\n" +
                    "Steam external account ID: " +
                    linked.AccountId +
                    "\nThe value returned by EOS was not a recognized Steam ID.";

                SetSelected(requestVersion, invalid);
                return;
            }

            string friendCode = SteamFriendCode(steamId);
            string profileUrl =
                "https://steamcommunity.com/profiles/" + steamId;

            selectedProfileUrl = profileUrl;

            SaveCachedAccount(
                productUserId,
                "Steam",
                steamId,
                ""
            );

            string loading = BuildSteamDetails(
                baseDetails,
                steamId,
                friendCode,
                profileUrl,
                ""
            );

            SetSelected(
                requestVersion,
                loading + "\nPublic Steam profile: loading..."
            );

            SteamProfileResult profile =
                await LoadSteamProfileAsync(steamId)
                    .ConfigureAwait(false);

            if (requestVersion != lookupVersion)
                return;

            SaveCachedAccount(
                productUserId,
                "Steam",
                steamId,
                profile.Name
            );

            var completed = new StringBuilder(
                BuildSteamDetails(
                    baseDetails,
                    steamId,
                    friendCode,
                    profileUrl,
                    profile.Name
                )
            );

            if (profile.Error.Length > 0)
            {
                completed.AppendLine();
                completed.Append("Public Steam profile: ");
                completed.AppendLine(profile.Error);
                completed.AppendLine(
                    "The SteamID64 and friend code above are still valid. " +
                    "You can open the profile manually."
                );
            }
            else
            {
                completed.Append(profile.Details);
            }

            SetSelected(requestVersion, completed.ToString());

            MenuPlugin.Window.Say(
                profile.Name.Length > 0
                    ? $"Found Steam account {profile.Name} for {playerName}."
                    : $"Found SteamID64 {steamId} for {playerName}."
            );

            return;
        }

        // EOS supplies the itch.io account ID. The game's PlatformName is
        // only used as a display-name fallback and TESTNAME is ignored.
        string itchName = UsefulPlatformName(reportedPlatformName);

        SaveCachedAccount(
            productUserId,
            "itch.io",
            linked.AccountId,
            itchName
        );

        var itchText = new StringBuilder(baseDetails);

        itchText.AppendLine();
        itchText.AppendLine("Linked accounts");
        itchText.Append("itch.io: ");

        if (itchName.Length > 0)
        {
            itchText.Append(itchName);
            itchText.Append("  ");
        }

        itchText.AppendLine(linked.AccountId);

        AddLine(
            itchText,
            "itch.io account ID",
            linked.AccountId
        );

        AddLine(
            itchText,
            "itch.io account name",
            itchName
        );

        if (itchName.Length > 0)
        {
            selectedProfileUrl =
                "https://itch.io/profile/" +
                Uri.EscapeDataString(itchName);

            itchText.Append("itch.io profile: ");
            itchText.AppendLine(selectedProfileUrl);
        }

        SetSelected(requestVersion, itchText.ToString());

        MenuPlugin.Window.Say(
            $"Found itch.io account data for {playerName}."
        );
    }

    private static async Task<LinkedAccount> ResolveLinkedAccountAsync(
        string productUserId,
        Platforms platform)
    {
        if (productUserId.Length == 0)
        {
            return new LinkedAccount
            {
                Status = "The player has no EOS Product User ID."
            };
        }

        try
        {
            EOSManager eos = EOSManager.Instance;

            if (eos == null || eos.PlatformInterface == null)
            {
                return new LinkedAccount
                {
                    Status = "EOS is not initialized yet."
                };
            }

            if (string.IsNullOrWhiteSpace(eos.ProductUserId))
            {
                return new LinkedAccount
                {
                    Status = "Your local EOS Product User ID is unavailable."
                };
            }

            ConnectInterface connect =
                eos.PlatformInterface.GetConnectInterface();

            if (connect == null)
            {
                return new LinkedAccount
                {
                    Status = "EOS Connect is unavailable."
                };
            }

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
                return new LinkedAccount
                {
                    Status = "An EOS Product User ID could not be parsed."
                };
            }

            ExternalAccountType accountType =
                IsSteamPlatform(platform)
                    ? ExternalAccountType.Steam
                    : ExternalAccountType.Itchio;

            var completion =
                new TaskCompletionSource<LinkedAccount>();

            /*
             * IMPORTANT:
             * GetProductUserIdMapping reads cached mappings. Query the remote
             * PUID first, then read the mapping inside the query callback.
             */
            var queryOptions = new QueryProductUserIdMappingsOptions
            {
                LocalUserId = localProductUserId,
                ProductUserIds = new ProductUserId[]
                {
                    targetProductUserId
                }
            };

            connect.QueryProductUserIdMappings(
                ref queryOptions,
                null,
                (ref QueryProductUserIdMappingsCallbackInfo callback) =>
                {
                    var result = new LinkedAccount();

                    try
                    {
                        var mappingOptions =
                            new GetProductUserIdMappingOptions
                            {
                                LocalUserId = localProductUserId,
                                TargetProductUserId = targetProductUserId,
                                AccountIdType = accountType
                            };

                        Result mappingResult =
                            connect.GetProductUserIdMapping(
                                ref mappingOptions,
                                out Utf8String mappedAccountId
                            );

                        if (mappingResult == Result.Success &&
                            mappedAccountId != null)
                        {
                            result.AccountId =
                                Clean(mappedAccountId.ToString());
                        }

                        if (result.AccountId.Length > 0)
                        {
                            result.Status =
                                "Linked account ID resolved through EOS Connect.";
                        }
                        else
                        {
                            result.Status =
                                $"EOS query: {callback.ResultCode}; " +
                                $"EOS mapping: {mappingResult}. " +
                                "The game deployment may not expose that " +
                                "external account type for this player.";
                        }
                    }
                    catch (Exception ex)
                    {
                        result.Status =
                            "EOS mapping failed: " + Clean(ex.Message);
                    }

                    completion.TrySetResult(result);
                }
            );

            Task finished = await Task.WhenAny(
                completion.Task,
                Task.Delay(TimeSpan.FromSeconds(10))
            ).ConfigureAwait(false);

            if (finished != completion.Task)
            {
                return new LinkedAccount
                {
                    Status =
                        "EOS did not answer QueryProductUserIdMappings " +
                        "within 10 seconds. Press Check Again."
                };
            }

            return await completion.Task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new LinkedAccount
            {
                Status =
                    "EOS linked-account lookup failed: " +
                    Clean(ex.Message)
            };
        }
    }

    private static async Task<SteamProfileResult> LoadSteamProfileAsync(
        string steamId)
    {
        var result = new SteamProfileResult();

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

            if (!response.IsSuccessStatusCode)
            {
                result.Error =
                    "HTTP " + (int)response.StatusCode;

                return result;
            }

            XDocument document = XDocument.Parse(body);
            XElement root = document.Root;

            if (root == null)
            {
                result.Error = "Steam returned an empty response.";
                return result;
            }

            if (root.Name.LocalName == "response")
            {
                string error = XmlValue(root, "error");

                result.Error = error.Length > 0
                    ? error
                    : "No public profile was returned.";

                return result;
            }

            result.Name = XmlValue(root, "steamID");

            var details = new StringBuilder();

            details.AppendLine();
            details.AppendLine("Public Steam profile");

            AddLine(details, "Name", result.Name);
            AddLine(details, "Real name", XmlValue(root, "realname"));
            AddLine(details, "Country", XmlValue(root, "location"));
            AddLine(details, "State", XmlValue(root, "onlineState"));
            AddLine(details, "Profile visibility", XmlValue(root, "privacyState"));
            AddLine(details, "Created", XmlValue(root, "memberSince"));
            AddLine(details, "Custom URL", XmlValue(root, "customURL"));
            AddLine(details, "VAC banned", XmlValue(root, "vacBanned"));
            AddLine(details, "Trade ban", XmlValue(root, "tradeBanState"));
            AddLine(details, "Limited account", XmlValue(root, "isLimitedAccount"));
            AddLine(details, "Avatar", XmlValue(root, "avatarFull"));

            string summary = XmlValue(root, "summary");

            if (summary.Length > 0)
            {
                details.Append("Summary: ");
                details.AppendLine(summary);
            }

            result.Details = details.ToString();
        }
        catch (TaskCanceledException)
        {
            result.Error = "The public profile request timed out.";
        }
        catch (Exception ex)
        {
            result.Error =
                "Profile lookup failed: " + Clean(ex.Message);
        }

        return result;
    }

    private static string BuildSteamDetails(
        string baseDetails,
        string steamId,
        string friendCode,
        string profileUrl,
        string steamName)
    {
        var text = new StringBuilder(baseDetails);

        text.AppendLine();
        text.AppendLine("Linked accounts");
        text.Append("Steam: ");

        if (steamName.Length > 0)
        {
            text.Append(steamName);
            text.Append("  ");
        }

        text.AppendLine(steamId);

        AddLine(text, "SteamID64", steamId);
        AddLine(text, "Steam friend code", friendCode);

        text.Append("Steam profile: ");
        text.AppendLine(profileUrl);

        return text.ToString();
    }

    private static void SetSelected(int version, string details)
    {
        if (version != lookupVersion)
            return;

        selectedDetails = details;
        selectedCopyText = details;
    }

    private static CachedAccount GetCachedAccount(string puid)
    {
        if (puid.Length == 0)
            return null;

        lock (CacheLock)
        {
            return AccountCache.TryGetValue(
                puid,
                out CachedAccount account
            ) ? account : null;
        }
    }

    private static void SaveCachedAccount(
        string puid,
        string provider,
        string accountId,
        string displayName)
    {
        if (puid.Length == 0)
            return;

        accountId = Clean(accountId);
        displayName = Clean(displayName);

        lock (CacheLock)
        {
            // Prevent an extremely long session from growing the cache forever.
            if (AccountCache.Count >= 256)
                AccountCache.Clear();

            if (!AccountCache.TryGetValue(
                    puid,
                    out CachedAccount account))
            {
                account = new CachedAccount();
                AccountCache[puid] = account;
            }

            account.Provider = provider;

            if (accountId.Length > 0)
                account.AccountId = accountId;

            if (displayName.Length > 0)
                account.DisplayName = displayName;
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
            // EOS normally supplies SteamID64 directly. Also tolerate a raw
            // 32-bit Steam account ID if an SDK/deployment returns one.
            if (numeric >= SteamId64Base)
                return numeric.ToString(CultureInfo.InvariantCulture);

            if (numeric <= uint.MaxValue)
            {
                return (SteamId64Base + numeric)
                    .ToString(CultureInfo.InvariantCulture);
            }
        }

        // Support [U:1:accountId].
        if (value.StartsWith(
                "[U:1:",
                StringComparison.Ordinal) &&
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
                StringComparison.OrdinalIgnoreCase))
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

    private static bool IsSteamPlatform(Platforms platform)
    {
        return platform == Platforms.StandaloneSteamPC ||
               platform.ToString() == "StandaloneSteamDeck";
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

    private static string UsefulPlatformName(string value)
    {
        value = Clean(value);

        if (value.Equals(
                "TESTNAME",
                StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        return value;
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
