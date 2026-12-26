// Hydralum-native Nocturne category. Uses Hydralum's existing PageBuilder rows and touch UI.
// It does not create, display, or style Nocturne's original desktop menu.

using System;
using System.Collections.Generic;
using Nocturne;

namespace HydralumMobile;

internal static class NocturnePages
{
    private static readonly Page HomePage = new("Home", Home);
    private static readonly Page QolPage = SettingsPage("QoL");
    private static readonly Page LobbyPage = SettingsPage("Lobby");
    private static readonly Page VisualPage = SettingsPage("Visual");
    private static readonly Page PlayersPage = SettingsPage("Players");
    private static readonly Page CheatsPage = SettingsPage("Cheats");
    private static readonly Page GuardPage = SettingsPage("Guard");
    private static readonly Page NetPage = new("Net", Net,
        () => $"{NocturneMobileBridge.Count("Net")} {NocturneMobileBridge.Version}");
    private static readonly Page HostPage = SettingsPage("Host");
    private static readonly Page SettingsTab = SettingsPage("Settings");
    private static readonly Page FavoritesPage = new("Favorites", Favorites,
        () => $"{NocturneMobileBridge.GetAllSettings().Count} {NocturneMobileBridge.Version}");

    internal static Category Make() => new("Nocturne",
        HomePage,
        QolPage,
        LobbyPage,
        VisualPage,
        PlayersPage,
        CheatsPage,
        GuardPage,
        NetPage,
        HostPage,
        SettingsTab,
        FavoritesPage);

    private static void Home(PageBuilder p)
    {
        p.Info($"Nocturne Android {NocturneMobileBridge.Version}. Features are shown in Hydralum's native touch interface.");
        p.Heading("Nocturne sections");
        AddCount(p, "QoL", "Quality of life");
        AddCount(p, "Lobby", "Lobby and network settings");
        AddCount(p, "Visual", "Visual and camera settings");
        AddCount(p, "Players", "Player information and interactions");
        AddCount(p, "Cheats", "Gameplay feature toggles");
        AddCount(p, "Guard", "Lobby protection and moderation safeguards");
        AddCount(p, "Host", "Host and advanced options");
        AddCount(p, "Settings", "Privacy and runtime settings");
        p.Info("Tap the section tabs above to open its settings. Changes are saved through Nocturne's existing configuration system.");
    }

    private static void AddCount(PageBuilder p, string group, string label)
        => p.Info("").GetText = () => $"{label}: {NocturneMobileBridge.Count(group)} settings";

    private static Page SettingsPage(string group)
        => new Page(group, p => BuildSettings(p, group),
            () => $"{NocturneMobileBridge.Count(group)} {NocturneMobileBridge.Version}");

    private static void BuildSettings(PageBuilder p, string group)
    {
        IReadOnlyList<NocturneMobileSetting> settings = NocturneMobileBridge.GetSettings(group);
        if (settings.Count == 0)
        {
            p.Info("No Android-safe settings from this section are exposed in this build.");
            return;
        }

        p.Info($"{settings.Count} settings · Nocturne {NocturneMobileBridge.Version}");
        string lastSection = null;
        foreach (NocturneMobileSetting setting in settings)
        {
            if (!string.Equals(lastSection, setting.Section, StringComparison.OrdinalIgnoreCase))
            {
                lastSection = setting.Section;
                if (!string.IsNullOrWhiteSpace(lastSection)) p.Heading(lastSection);
            }

            string note = string.IsNullOrWhiteSpace(setting.Description) ? null : setting.Description;
            if (setting.IsBoolean)
            {
                p.Switch(setting.Label, setting.GetBoolean, setting.SetBoolean, note);
            }
            else if (setting.IsNumeric)
            {
                p.Number(setting.Label, setting.GetNumber, setting.SetNumber, setting.Step,
                    setting.FormatNumber, setting.Minimum, setting.Maximum, note);
            }
            else if (setting.IsTextValue)
            {
                string placeholder = setting.IsString ? "Tap to edit" : "Enter a valid enum value";
                p.Text(setting.Label, setting.GetText, setting.SetText, 256, note, placeholder);
            }
        }
    }

    private static void Net(PageBuilder p)
    {
        p.Info("Network diagnostics, connection options and Glich Rooms settings.");
        BuildSettings(p, "Net");
        p.Heading("Spoof options");
        p.Info("Account, device, platform, friend-code, GUID and credential spoofing settings are intentionally not exposed by this Android bridge.");
    }

    private static void Favorites(PageBuilder p)
    {
        p.Info("Choose which Nocturne settings appear in Favorites. Your selection is saved in Nocturne's config.");
        foreach (NocturneMobileSetting setting in NocturneMobileBridge.GetAllSettings())
        {
            string id = setting.Id;
            p.Check(setting.Label,
                () => NocturneMobileBridge.IsFavorite(id),
                value => NocturneMobileBridge.SetFavorite(id, value),
                setting.Group + (string.IsNullOrWhiteSpace(setting.Description) ? string.Empty : " · " + setting.Description));
        }
    }
}
