// Hydralum's touch menu for Android: one menu over both Hydra and MalumMenuPlus. It has no cheats of its own; it
// switches the settings those two already have. Without this DLL they fall back to their own windows.

using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using HydraShared = HydralumAndroid.Hydra.AndroidShared;
using MalumShared = HydralumAndroid.Malum.AndroidShared;

namespace HydralumMobile;

[BepInPlugin("com.newtabgames.hydralum.androidmenu", "Hydralum Menu", HydralumAndroidBrand.Version)]
[BepInDependency("com.mrd.hydramenu")]
[BepInDependency(global::MalumMenu.MalumMenu.Id)]
public class MenuPlugin : BasePlugin
{
    internal static MenuWindow Window;

    public override void Load()
    {
        Platform.Log = Log;
        Platform.Bind(Config);

        Window = new MenuWindow(MenuPages.All());
        Window.HideFloating = () => OldMenus.AnyOpen || SignIn.IsOpen;
        Window.OpenPc = OldMenus.Open;
        HydraShared.PickMenuType = MalumShared.PickMenuType = OldMenus.PickType;
        ScreenTools.Say = message => Window.Say(message);
        InputGuard.Install(new Harmony("com.newtabgames.hydralum.androidmenu"));
        AddComponent<MenuDriver>();

        HydraShared.HasNewMenu = MalumShared.HasNewMenu = true;
        Log.LogInfo("Hydralum Menu ready");
    }
}

public class MenuDriver : MonoBehaviour
{
    private string lastError;
    private bool removed, started, updateShown;

    public MenuDriver(IntPtr ptr) : base(ptr) { }

    private static void DtlsOnce()
    {
        if (Platform.DtlsDone) return;
        Platform.DtlsDone = true;
        if (global::HydraMenu.modules.ModuleManager.forceDtls.Enabled) return;
        global::HydraMenu.modules.ModuleManager.forceDtls.Enabled = true;
        global::HydraMenu.Hydra.config.SaveConfig(global::HydraMenu.Hydra.config.currentConfig);
    }

    private static void OffOnce()
    {
        if (Platform.OffDone) return;
        Platform.OffDone = true;
        global::MalumMenu.CheatToggles.replayRecording = false;
        if (System.IO.Directory.Exists(global::MalumMenu.ProfileManager.ProfilesDir))
            foreach (string profile in System.IO.Directory.GetFiles(global::MalumMenu.ProfileManager.ProfilesDir, "*.txt"))
            {
                string text = System.IO.File.ReadAllText(profile), off = text.Replace("replayRecording = True", "replayRecording = False");
                if (off != text) System.IO.File.WriteAllText(profile, off);
            }
        if (!global::HydraMenu.modules.ModuleManager.moveInVents.Enabled) return;
        global::HydraMenu.modules.ModuleManager.moveInVents.Enabled = false;
        global::HydraMenu.Hydra.config.SaveConfig(global::HydraMenu.Hydra.config.currentConfig);
    }

    private static string NeedsUpdate()
        => AppDomain.CurrentDomain.GetData("HydralumOutdated") is true
            ? (AppDomain.CurrentDomain.GetData("HydralumRequiredVersion") as string ?? "a newer one").TrimStart('v', 'V')
            : null;

    private static void Log(string message) => Platform.Log.LogInfo(message);

    private void Update()
    {
        try
        {
            if (removed) return;
            Smooth.FrameStart();
            if (global::MalumMenu.MalumMenu.isPanicked) { removed = true; MenuPlugin.Window.Remove(); if (Platform.HighRefresh) RefreshRate.Ask(false); ScreenTools.Restore(); return; }
            if (!started)
            {
                started = true;
                Platform.StartTheme();
                if (!Platform.Pc) OldMenus.CloseSmall();
                DtlsOnce();
                OffOnce();
                Log($"Screen: {Screen.width}x{Screen.height}, phone {Platform.DisplaySize.x}x{Platform.DisplaySize.y}, density {Platform.Dpi}");
                if (Platform.HighRefresh && RefreshRate.Ask(true)) global::MalumMenu.CheatToggles.unlockFps = true;
            }
            if (MenuPlugin.Window.UpdateTo == null) MenuPlugin.Window.UpdateTo = NeedsUpdate();
            ScreenTools.Tick(Time.unscaledDeltaTime);
            Platform.TickText();
            MenuPlugin.Window.Tick();
            if (!updateShown && MenuPlugin.Window.ShowsUpdate)
            {
                updateShown = true;
                AppDomain.CurrentDomain.SetData(HydralumAndroidBrand.UpdateShownKey, true);
                Log($"Update required: {MenuPlugin.Window.UpdateTo}");
            }
            TouchExtras.Tick();
            HostTools.Tick();
            TrollTools.Tick();
            LookTools.Tick();
            SignIn.Tick();
            EditedFiles.Tick();
            Smooth.Tick(MenuPlugin.Window.UpdateTo != null);
            if (Smooth.Preparing && !MenuPlugin.Window.IsOpen && LobbyBehaviour.Instance == null && ShipStatus.Instance == null) Smooth.Prepare();
            else if (ShipStatus.Instance == null && (MenuPlugin.Window.IsOpen || LobbyBehaviour.Instance == null)) MenuPlugin.Window.MakeAhead(4f);
            Smooth.FrameEnd();
        }
        catch (Exception ex)
        {
            string error = ex.ToString();
            if (error == lastError) return;
            lastError = error;
            Platform.LogError($"Menu: {error}");
        }
    }
}

internal static class OldMenus
{
    internal static bool AnyOpen => HydraShared.IsOpen("Hydra") || HydraShared.IsOpen("Malum");

    internal static void Open() => HydraShared.SetOpen(global::MalumMenu.MenuUI.lastOpenedWasHydra ? "Hydra" : "Malum", true);

    internal static void Close()
    {
        HydraShared.SetOpen("Hydra", false);
        MalumShared.SetOpen("Malum", false);
    }

    internal static void CloseSmall() => global::MalumMenu.MalumMenu.menuKeepSubwindowsOpen.Value = false;

    internal static void PickType()
    {
        Close();
        CloseSmall();
        if (Platform.Pc) Platform.Type = Platform.TouchType;
        MenuPlugin.Window.OpenAt(SettingsPages.TypePage);
    }

    internal static bool ButtonsCover(Vector2 point) => HydralumAndroid.Hydra.TouchOverlay.Covers(point) || HydralumAndroid.Malum.TouchOverlay.Covers(point);

    private static float hydraSize, malumSize, hydraSet, malumSet, lastFactor = 1f;

    internal static void Rescale(float factor)
    {
        if (global::HydraMenu.ui.MainUI.scale != hydraSet) hydraSize = global::HydraMenu.ui.MainUI.scale / lastFactor;
        if (global::MalumMenu.MenuUI.uiScale != malumSet) malumSize = global::MalumMenu.MenuUI.uiScale / lastFactor;
        global::HydraMenu.ui.MainUI.scale = hydraSet = Mathf.Clamp(hydraSize * factor, 0.5f, 2f);
        global::MalumMenu.MenuUI.uiScale = malumSet = Mathf.Clamp(malumSize * factor, 0.5f, 2f);
        lastFactor = factor;
    }
}
