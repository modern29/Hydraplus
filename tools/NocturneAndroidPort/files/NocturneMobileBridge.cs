// Hydralum Android bridge for Nocturne's ConfigEntry-backed features.
// This intentionally does not surface account credentials, device/friend-code spoofing,
// music controls, destructive crash/flood switches, or Nocturne's own menu appearance settings.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Nocturne;

public sealed class NocturneMobileSetting
{
    private readonly object _entry;
    private readonly PropertyInfo _valueProperty;
    private readonly Type _valueType;

    internal NocturneMobileSetting(string id, string key, string section, string label, string description,
        object entry, PropertyInfo valueProperty)
    {
        Id = id;
        Key = key;
        Section = section;
        Group = NocturneMobileBridge.GroupFor(section);
        Label = label;
        Description = description;
        _entry = entry;
        _valueProperty = valueProperty;
        _valueType = valueProperty.PropertyType;
    }

    public string Id { get; }
    public string Key { get; }
    public string Section { get; }
    public string Group { get; }
    public string Label { get; }
    public string Description { get; }
    public bool IsBoolean => _valueType == typeof(bool);
    public bool IsString => _valueType == typeof(string);
    public bool IsTextValue => IsString || _valueType.IsEnum;
    public bool IsNumeric => _valueType == typeof(int) || _valueType == typeof(float)
        || _valueType == typeof(double) || _valueType == typeof(long);
    public bool IsInteger => _valueType == typeof(int) || _valueType == typeof(long);

    public bool GetBoolean()
    {
        return IsBoolean && (bool)_valueProperty.GetValue(_entry);
    }

    public void SetBoolean(bool value)
    {
        if (IsBoolean)
            _valueProperty.SetValue(_entry, value);
    }

    public float GetNumber()
    {
        object value = _valueProperty.GetValue(_entry);
        return value == null ? 0f : Convert.ToSingle(value, CultureInfo.InvariantCulture);
    }

    public void SetNumber(float value)
    {
        if (!IsNumeric)
            return;

        value = Math.Max(Minimum, Math.Min(Maximum, value));
        object converted;
        if (_valueType == typeof(int)) converted = (int)Math.Round(value);
        else if (_valueType == typeof(long)) converted = (long)Math.Round(value);
        else if (_valueType == typeof(double)) converted = (double)value;
        else converted = value;
        _valueProperty.SetValue(_entry, converted);
    }

    public string GetText()
    {
        object value = _valueProperty.GetValue(_entry);
        return value == null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    public void SetText(string value)
    {
        value ??= string.Empty;
        if (IsString)
        {
            _valueProperty.SetValue(_entry, value);
            return;
        }

        if (_valueType.IsEnum && Enum.TryParse(_valueType, value, true, out object parsed)
            && Enum.IsDefined(_valueType, parsed))
            _valueProperty.SetValue(_entry, parsed);
    }

    public float Minimum
    {
        get
        {
            string key = Key.ToLowerInvariant();
            if (key.Contains("angle")) return -180f;
            if (key.Contains("opacity") || key.Contains("percent")) return 0f;
            if (key.Contains("level")) return 1f;
            if (key.Contains("speed")) return 0f;
            if (key.Contains("delay") || key.Contains("interval")) return 0.1f;
            if (key.Contains("size")) return 1f;
            if (_valueType == typeof(float) || _valueType == typeof(double))
            {
                float current = GetNumber();
                if (current >= 0f && current <= 1f) return 0f;
                return -1000f;
            }
            return -10000f;
        }
    }

    public float Maximum
    {
        get
        {
            string key = Key.ToLowerInvariant();
            if (key.Contains("angle")) return 180f;
            if (key.Contains("opacity") || key.Contains("percent"))
                return (_valueType == typeof(float) || _valueType == typeof(double)) && GetNumber() <= 1f ? 1f : 100f;
            if (key.Contains("level")) return 9999f;
            if (key.Contains("speed")) return 100f;
            if (key.Contains("delay") || key.Contains("interval")) return 120f;
            if (key.Contains("size")) return 1000f;
            if ((_valueType == typeof(float) || _valueType == typeof(double))
                && GetNumber() >= 0f && GetNumber() <= 1f) return 1f;
            return _valueType == typeof(int) || _valueType == typeof(long) ? 10000f : 1000f;
        }
    }

    public float Step => Key.IndexOf("delay", StringComparison.OrdinalIgnoreCase) >= 0
        || Key.IndexOf("interval", StringComparison.OrdinalIgnoreCase) >= 0 ? 0.1f : IsInteger ? 1f : 0.05f;

    public string FormatNumber(float value) => IsInteger
        ? value.ToString("0", CultureInfo.InvariantCulture)
        : value.ToString("0.##", CultureInfo.InvariantCulture);
}

public static class NocturneMobileBridge
{
    private const BindingFlags StaticFields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags InstanceProperties = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static List<NocturneMobileSetting> _settings;

    public static string Version => NocturnePlugin.PluginVersion;

    // Hydralum calls this on its update loop so Nocturne hotkeys and radial controls
    // never intercept input while the Hydralum touch menu is open.
    public static void SetHydralumMenuState(bool opened)
    {
        NocturneMenu.Opened = opened;
        NocturneMenu.Typing = opened;
        NocturneMenu.Rebinding = opened;
        if (!opened) NocturneMenu.ToggleRequest = false;
    }

    public static IReadOnlyList<NocturneMobileSetting> GetAllSettings()
    {
        EnsureBuilt();
        return _settings;
    }

    public static IReadOnlyList<NocturneMobileSetting> GetSettings(string group)
    {
        EnsureBuilt();
        return _settings.Where(s => string.Equals(s.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static bool IsFavorite(string id)
    {
        HashSet<string> favorites = ReadFavorites();
        return favorites.Contains(id ?? string.Empty);
    }

    public static void SetFavorite(string id, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(id) || NocturneConfig.FavFeatures == null)
            return;

        HashSet<string> favorites = ReadFavorites();
        if (enabled) favorites.Add(id);
        else favorites.Remove(id);
        NocturneConfig.FavFeatures.Value = string.Join("|", favorites.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
    }

    public static int Count(string group)
    {
        return GetSettings(group).Count;
    }

    private static HashSet<string> ReadFavorites()
    {
        string raw = NocturneConfig.FavFeatures != null ? NocturneConfig.FavFeatures.Value : string.Empty;
        return new HashSet<string>((raw ?? string.Empty).Split(new[] { '|', ';', ',' }, StringSplitOptions.RemoveEmptyEntries),
            StringComparer.OrdinalIgnoreCase);
    }

    private static void EnsureBuilt()
    {
        if (_settings != null)
            return;

        var result = new List<NocturneMobileSetting>();
        foreach (FieldInfo field in typeof(NocturneConfig).GetFields(StaticFields))
        {
            if (!field.FieldType.IsGenericType || field.FieldType.GetGenericTypeDefinition().FullName != "BepInEx.Configuration.ConfigEntry`1")
                continue;

            object entry = field.GetValue(null);
            if (entry == null)
                continue;

            PropertyInfo valueProperty = entry.GetType().GetProperty("Value", InstanceProperties);
            if (valueProperty == null || valueProperty.GetIndexParameters().Length != 0)
                continue;

            Type valueType = valueProperty.PropertyType;
            if (valueType != typeof(bool) && valueType != typeof(string) && !valueType.IsEnum && valueType != typeof(int)
                && valueType != typeof(float) && valueType != typeof(double) && valueType != typeof(long))
                continue;

            string section = ReadDefinitionPart(entry, "Section");
            string key = ReadDefinitionPart(entry, "Key");
            if (string.IsNullOrWhiteSpace(key)) key = field.Name;
            if (IsExcluded(field.Name, key, section))
                continue;

            string description = ReadDescription(entry);
            result.Add(new NocturneMobileSetting(field.Name, key, section, Humanize(key), description, entry, valueProperty));
        }

        _settings = result
            .OrderBy(s => s.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ReadDefinitionPart(object entry, string part)
    {
        object definition = entry.GetType().GetProperty("Definition", InstanceProperties)?.GetValue(entry);
        if (definition == null) return string.Empty;
        return definition.GetType().GetProperty(part, InstanceProperties)?.GetValue(definition) as string ?? string.Empty;
    }

    private static string ReadDescription(object entry)
    {
        object description = entry.GetType().GetProperty("Description", InstanceProperties)?.GetValue(entry);
        if (description == null) return string.Empty;
        object text = description.GetType().GetProperty("Description", InstanceProperties)?.GetValue(description);
        return text as string ?? string.Empty;
    }

    private static bool IsExcluded(string field, string key, string section)
    {
        string all = field + " " + key + " " + section;
        string[] blocked =
        {
            "music", "spoof", "deviceid", "device id", "friendcode", "friend code", "productuserid",
            "puid", "token", "password", "secret", "auth", "guestmode", "guest mode", "minor",
            "account", "banlist", "whitelist", "customserverip", "serverpicklist", "nuke", "crash",
            "boom", "lagcomp", "lag comp", "chatspam", "votespam", "customserver"
        };

        if (string.Equals(section, "Account", StringComparison.OrdinalIgnoreCase)
            || string.Equals(section, "Spoof", StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (string word in blocked)
            if (all.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

        // The Hydralum menu owns its appearance. Never expose Nocturne's separate theme/window options here.
        string[] menuOnly = { "menukey", "menubutton", "menuscale", "litemenu", "menuopacity",
            "menucolumns", "menuveil", "menubg", "menuparallax", "accent", "wallpaper", "owntextures",
            "favfeatures", "recentfeatures", "menux", "menuy", "vanillastyle", "theme", "wallpaper",
            "darkmode", "dark mode", "background" };
        foreach (string word in menuOnly)
            if (all.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

        return false;
    }

    internal static string GroupFor(string section)
    {
        switch ((section ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "qol":
            case "cosmetics":
            case "chat":
            case "extras":
                return "QoL";
            case "lobby":
                return "Lobby";
            case "glichrooms":
            case "net":
                return "Net";
            case "visual":
            case "visuals":
                return "Visual";
            case "players":
            case "player":
                return "Players";
            case "cheats":
            case "cheat":
                return "Cheats";
            case "guard":
            case "security":
            case "access":
                return "Guard";
            case "host":
            case "advanced":
                return "Host";
            case "settings":
            case "privacy":
            case "diagnostics":
                return "Settings";
            default:
                return "QoL";
        }
    }

    private static string Humanize(string text)
    {
        if (string.IsNullOrEmpty(text)) return "Setting";
        var chars = new List<char>(text.Length + 8);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '_' || c == '-')
            {
                chars.Add(' ');
                continue;
            }
            if (i > 0 && char.IsUpper(c) && char.IsLower(text[i - 1])) chars.Add(' ');
            chars.Add(c);
        }
        return new string(chars.ToArray());
    }
}
