[CmdletBinding()]
param(
    [string]$RepoRoot = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent)
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$RepoRoot = [IO.Path]::GetFullPath($RepoRoot)
$PackageFiles = Join-Path $PSScriptRoot 'files'
$Commit = '273231ba893df8a0c3a5b4a2e88abc721271b2ee'
$UpstreamUrl = 'https://github.com/Veltrix-s/OnyxMenu.git'
$NocturneRoot = Join-Path $RepoRoot 'NocturneAndroid'
$TempRoot = Join-Path ([IO.Path]::GetTempPath()) ('nocturne-android-' + [Guid]::NewGuid().ToString('N'))

function Write-Utf8NoBom([string]$Path, [string]$Content) {
    $encoding = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($Path, $Content, $encoding)
}

function Replace-Once([string]$Path, [string]$Old, [string]$New, [string]$Description) {
    $content = [IO.File]::ReadAllText($Path)
    if ($content.Contains($New)) { return }
    if (-not $content.Contains($Old)) {
        throw "Could not find the expected insertion point for: $Description ($Path). The Hydraplus source has changed; do not continue with a partial integration."
    }
    Write-Utf8NoBom $Path $content.Replace($Old, $New)
}

function Require-Path([string]$RelativePath) {
    $path = Join-Path $RepoRoot $RelativePath
    if (-not (Test-Path $path -PathType Leaf)) { throw "Required Hydraplus file is missing: $RelativePath" }
    return $path
}

try {
    if (-not (Test-Path (Join-Path $RepoRoot 'Directory.Build.props'))) {
        throw 'Run this script from the Hydraplus Android repository root. Directory.Build.props was not found.'
    }
    foreach ($file in @('Nocturne.Android.csproj', 'NocturneMobileBridge.cs', 'NocturneMenu.MobileStub.cs', 'NocturnePages.cs')) {
        if (-not (Test-Path (Join-Path $PackageFiles $file) -PathType Leaf)) {
            throw "The integration pack is missing files\$file. Keep the files folder beside this script."
        }
    }

    New-Item -ItemType Directory -Force $TempRoot | Out-Null
    $clone = Join-Path $TempRoot 'OnyxMenu'
    Write-Host "Fetching Nocturne source at $Commit ..."
    & git clone --quiet --filter=blob:none --no-checkout $UpstreamUrl $clone
    if ($LASTEXITCODE -ne 0) { throw 'git clone of the Nocturne source failed.' }
    & git -C $clone fetch --quiet --depth 1 origin $Commit
    if ($LASTEXITCODE -ne 0) { throw 'Could not fetch the pinned Nocturne source revision.' }
    & git -C $clone checkout --quiet --detach FETCH_HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Could not check out the pinned Nocturne source revision.' }

    $src = Join-Path $clone 'src'
    if (-not (Test-Path (Join-Path $src 'Core\NocturnePlugin.cs'))) {
        throw 'The downloaded Nocturne source layout is not the expected version.'
    }

    New-Item -ItemType Directory -Force $NocturneRoot | Out-Null
    $upstream = Join-Path $NocturneRoot 'Upstream'
    if (Test-Path $upstream) { Remove-Item -LiteralPath $upstream -Recurse -Force }
    $upstreamSrc = Join-Path $upstream 'src'
    New-Item -ItemType Directory -Force $upstreamSrc | Out-Null
    Copy-Item -Path (Join-Path $src '*') -Destination $upstreamSrc -Recurse -Force

    # Remove the entire desktop UI/music/WinRT source trees, not just their registrations.
    foreach ($relative in @('Music', 'WinRT')) {
        $removePath = Join-Path $upstreamSrc $relative
        if (Test-Path $removePath) { Remove-Item -LiteralPath $removePath -Recurse -Force }
    }
    $upstreamMenu = Join-Path $upstreamSrc 'Menu'
    if (Test-Path $upstreamMenu) {
        Get-ChildItem -LiteralPath $upstreamMenu -File -Filter '*.cs' | Where-Object {
            $_.Name -like 'NocturneMenu*.cs' -or
            $_.Name -in @('CameraAccess.cs', 'SpiritPhotoCard.cs') -or
            ([IO.File]::ReadAllText($_.FullName) -match 'partial\s+class\s+NocturneMenu\b')
            } | Remove-Item -Force
    }
    foreach ($relativeFile in @(
        'Menu\NocturneGuiHost.cs',
        'Menu\NocturneRadial.cs',
        'Account\SpoofPatches.cs'
    )) {
        $removeFile = Join-Path $upstreamSrc $relativeFile
        if (Test-Path $removeFile) { Remove-Item -LiteralPath $removeFile -Force }
    }
    $desktopProject = Join-Path $upstreamSrc 'Nocturne.csproj'
    if (Test-Path $desktopProject) { Remove-Item -LiteralPath $desktopProject -Force }

    # Strip the now-unused music config declarations and bindings as well.
    $configPath = Join-Path $upstreamSrc 'Core\NocturneConfig.cs'
    $configText = [IO.File]::ReadAllText($configPath)
    $configText = [regex]::Replace($configText, '(?m)^.*\bMusic[A-Za-z0-9_]*.*(?:\r?\n|$)', '')
    Write-Utf8NoBom $configPath $configText

    # The Windows executable process filter prevents BepInEx Android from loading the plugin.
    $pluginPath = Join-Path $upstreamSrc 'Core\NocturnePlugin.cs'
    $plugin = [IO.File]::ReadAllText($pluginPath)
    $plugin = [regex]::Replace($plugin, '(?m)^\s*\[BepInProcess\("Among Us\.exe"\)\]\s*\r?\n', '')
    if ($plugin -match '\[BepInProcess\("Among Us\.exe"\)\]') {
        throw 'Could not remove the Windows-only BepInProcess filter from NocturnePlugin.cs.'
    }

    # Use Hydralum as the only menu. Keep Nocturne's runtime features, but do not instantiate its own menu,
    # menu button, music player, or desktop main-menu artwork drivers.
    $removeRegistrations = @(
        '        AddTracked<NocturneMenu>();',
        '        AddTracked<NocturneMenuButton>();',
        '        AddTracked<NocturneMusicPlayer>();',
        '        AddTracked<Patches.NocturneMainArtDriver>();',
        '        AddTracked<Patches.NocturneStampDriver>();',
        '        AddTracked<Patches.NocturneModStampDriver>();'
    )
    foreach ($line in $removeRegistrations) {
        if (-not $plugin.Contains($line)) { throw "Nocturne registration line changed; cannot safely disable: $line" }
        $plugin = $plugin.Replace($line + "`r`n", '')
        $plugin = $plugin.Replace($line + "`n", '')
    }
    $plugin = [regex]::Replace($plugin, '(?m)^.*AddTracked<(?:Patches\.)?(?:NocturneSpoofDriver|NocturneRadial|NocturneGuiHost)>\(\);\s*\r?\n', '')
    if (-not $plugin.Contains('AddTracked<NocturneToastHost>();')) {
        $plugin = $plugin.Replace('AddTracked<NocturnePlugin>();', "AddTracked<NocturnePlugin>();`r`n        AddTracked<NocturneToastHost>();")
        if (-not $plugin.Contains('AddTracked<NocturneToastHost>();')) {
            $plugin = [regex]::Replace($plugin, '(?m)^(\s*)(AddTracked<[^>]+>\(\);)', "`$1AddTracked<NocturneToastHost>();`r`n`$1`$2", 1)
        }
    }
    Write-Utf8NoBom $pluginPath $plugin

    # No music source or Windows Runtime/audio dependency is compiled or extracted on Android.
    $dependenciesPath = Join-Path $upstreamSrc 'Core\NocturneDependencies.cs'
    $dependencies = [IO.File]::ReadAllText($dependenciesPath)
    $dependencies = [regex]::Replace($dependencies,
        'private static readonly string\[\] Libs = \{[^;]*\};',
        'private static readonly string[] Libs = Array.Empty<string>();')
    if ($dependencies -notmatch 'Libs = Array\.Empty<string>\(\);') {
        throw 'Could not disable the desktop-only embedded dependency extractor.'
    }
    Write-Utf8NoBom $dependenciesPath $dependencies

    # Preserve the upstream GPL-3.0 license and mark the Android modification.
    $upstreamLicense = Join-Path $clone 'LICENSE'
    if (Test-Path $upstreamLicense) { Copy-Item $upstreamLicense (Join-Path $NocturneRoot 'LICENSE') -Force }
    Write-Utf8NoBom (Join-Path $NocturneRoot 'PORT-NOTICE.md') @'
Nocturne Android integration for Hydraplus.

Upstream project: https://github.com/Veltrix-s/OnyxMenu
Upstream revision: 273231ba893df8a0c3a5b4a2e88abc721271b2ee
Upstream license: GNU GPL version 3 (see LICENSE).

Modified for the Hydraplus Android build on 2026-12-25. The desktop menu, desktop menu button, desktop artwork drivers, and music subsystem are not loaded in this port. Hydralum supplies the visible menu interface.
'@

    # Install project and bridge source from this pack.
    Copy-Item (Join-Path $PackageFiles 'Nocturne.Android.csproj') (Join-Path $NocturneRoot 'Nocturne.Android.csproj') -Force
    $mobile = Join-Path $NocturneRoot 'Mobile'
    New-Item -ItemType Directory -Force $mobile | Out-Null
    Copy-Item (Join-Path $PackageFiles 'NocturneMobileBridge.cs') (Join-Path $mobile 'NocturneMobileBridge.cs') -Force
    Copy-Item (Join-Path $PackageFiles 'NocturneMenu.MobileStub.cs') (Join-Path $mobile 'NocturneMenu.MobileStub.cs') -Force
    Write-Utf8NoBom (Join-Path $mobile 'NocturneMenu.MobileStub.cs') @'
// Minimal shared input state for Nocturne runtime components.
// The original NocturneMenu partial classes and their UI are not compiled in the Android port.
namespace Nocturne;

internal static class NocturneMenu
{
    internal static bool Opened { get; set; }
    internal static bool Typing { get; set; }
    internal static bool Rebinding { get; set; }
    internal static bool ToggleRequest { get; set; }
}
'@
    Write-Utf8NoBom (Join-Path $mobile 'NocturnePalette.cs') @'
using UnityEngine;

namespace Nocturne;

internal static class NocturneMenuBg
{
    internal static bool Active => false;

    internal static bool Tone(out Color tone)
    {
        tone = Color.black;
        return false;
    }
}

internal static class PlayerGfx
{
    internal static void Hsv(Color c, out float h, out float s, out float v)
    {
        Color.RGBToHSV(c, out h, out s, out v);
    }

    internal static Color FromHsv(float h, float s, float v)
    {
        while (h < 0f) h += 1f;
        while (h > 1f) h -= 1f;
        return Color.HSVToRGB(h, s, v);
    }

    internal static Color32 Px(int r, int g, int b, int a) =>
        new Color32((byte)r, (byte)g, (byte)b, (byte)a);

    internal static Texture2D Upload(int w, int h, Color32[] px)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }
}

internal sealed class NocturneToastHost : MonoBehaviour
{
    public NocturneToastHost(System.IntPtr ptr) : base(ptr) { }

    private sealed class SimpleToast
    {
        public string Title;
        public string Detail;
        public float ExpireAt;
    }

    private static readonly System.Collections.Generic.List<SimpleToast> Items =
        new System.Collections.Generic.List<SimpleToast>(8);
    private static GUIStyle _boxStyle;
    private static GUIStyle _titleStyle;
    private static GUIStyle _bodyStyle;
    private static Texture2D _bgTex;
    private static bool _bellErr;

    internal static void Show(string title, string detail)
    {
        try
        {
            if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(detail)) return;
            Items.Add(new SimpleToast
            {
                Title = title ?? string.Empty,
                Detail = detail ?? string.Empty,
                ExpireAt = Time.unscaledTime + 5f
            });
            while (Items.Count > 5)
                Items.RemoveAt(0);
        }
        catch { }
    }

    public void OnGUI()
    {
        if (NocturneGate.Tripped) return;
        Event ev = Event.current;
        if (ev == null) return;
        EventType t = ev.type;

        if (t == EventType.Repaint)
        {
            try
            {
                float now = Time.unscaledTime;
                for (int i = Items.Count - 1; i >= 0; i--)
                    if (Items[i].ExpireAt <= now) Items.RemoveAt(i);

                if (Items.Count > 0)
                {
                    if (_bgTex == null)
                    {
                        _bgTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                        _bgTex.SetPixel(0, 0, new Color(0.07f, 0.07f, 0.09f, 0.92f));
                        _bgTex.Apply();
                    }
                    int fs = Mathf.Clamp(Screen.height / 46, 13, 28);
                    if (_boxStyle == null)
                    {
                        _boxStyle = new GUIStyle();
                        _boxStyle.normal.background = _bgTex;
                    }
                    if (_titleStyle == null)
                    {
                        _titleStyle = new GUIStyle(GUI.skin.label);
                        _titleStyle.fontStyle = FontStyle.Bold;
                        _titleStyle.wordWrap = false;
                        _titleStyle.normal.textColor = Color.white;
                    }
                    if (_bodyStyle == null)
                    {
                        _bodyStyle = new GUIStyle(GUI.skin.label);
                        _bodyStyle.wordWrap = true;
                        _bodyStyle.normal.textColor = new Color(0.85f, 0.85f, 0.88f, 1f);
                    }
                    _titleStyle.fontSize = fs;
                    _bodyStyle.fontSize = Mathf.Max(11, fs - 2);

                    float w = Mathf.Min(Screen.width * 0.36f, 440f);
                    float pad = Mathf.Max(8f, fs * 0.6f);
                    float gap = Mathf.Max(6f, fs * 0.4f);
                    float x = Screen.width - w - 18f;
                    float yBottom = Screen.height - 22f;

                    for (int i = Items.Count - 1; i >= 0; i--)
                    {
                        SimpleToast item = Items[i];
                        bool hasDetail = !string.IsNullOrEmpty(item.Detail);
                        float h = hasDetail ? (fs * 2.9f + pad * 2f) : (fs * 1.4f + pad * 2f);
                        float y = yBottom - h;
                        GUI.Box(new Rect(x, y, w, h), GUIContent.none, _boxStyle);
                        GUI.Label(new Rect(x + pad, y + pad * 0.8f, w - pad * 2f, fs * 1.4f), item.Title, _titleStyle);
                        if (hasDetail)
                            GUI.Label(new Rect(x + pad, y + pad * 0.8f + fs * 1.35f, w - pad * 2f, fs * 1.8f), item.Detail, _bodyStyle);
                        yBottom = y - gap;
                    }
                }
            }
            catch { }
        }

        if (t == EventType.Repaint || t == EventType.MouseDown || t == EventType.MouseUp || t == EventType.MouseDrag || t == EventType.ScrollWheel || t == EventType.KeyDown)
        {
            NocturneStyle.BeginPass();
            Matrix4x4 m = GUI.matrix;
            Color c = NocturneStyle.Tint;
            try { NotifyBell.Draw(); }
            catch (System.Exception e)
            {
                if (!_bellErr) { _bellErr = true; NocturnePlugin.Logger?.LogWarning("[Bell] " + e); }
            }
            finally
            {
                GUI.matrix = m;
                NocturneStyle.Lazy = false;
                NocturneStyle.ClipH = -1f;
                NocturneStyle.Flush();
                NocturneStyle.Restore(c);
                NocturneStyle.ResetMouse();
            }
        }
    }
}
'@

    $chatPatches = Join-Path $upstreamSrc 'Chat\ChatPatches.cs'
    if (Test-Path $chatPatches) {
        $chatText = [IO.File]::ReadAllText($chatPatches)
        $chatText = $chatText.Replace('Ui.Clamp(box.caretPos, 0, cur.Length)', 'cur.Length')
        Write-Utf8NoBom $chatPatches $chatText
    }
    # Disable Nocturne's lobby-list patches so Hydralum's lobby list renders cleanly
    # without overlapping text or bleeding onto the REFRESH button.
    $lobbyPatches = Join-Path $upstreamSrc 'Patches\LobbyBrowserPatches.cs'
    if (Test-Path $lobbyPatches) {
        $lobbyText = [IO.File]::ReadAllText($lobbyPatches)
        $lobbyText = [regex]::Replace($lobbyText, '(?m)^(\s*)\[HarmonyPatch\b', '$1// [HarmonyPatch')
        Write-Utf8NoBom $lobbyPatches $lobbyText
        }
    Copy-Item (Join-Path $PackageFiles 'NocturnePages.cs') (Join-Path (Join-Path $RepoRoot 'Menu\Pages') 'NocturnePages.cs') -Force

   # Disable Nocturne's chat recoloring patches so the chat panel, bubbles, and input bar
   # don't glitch half-black / half-white on Android.
    $chatPatchesFile = Join-Path $upstreamSrc 'Chat\ChatPatches.cs'
    if (Test-Path $chatPatchesFile) {
        $cpText = [IO.File]::ReadAllText($chatPatchesFile)
        foreach ($cls in @(
            'ChatPoolPatch', 'ChatRuntimePatch', 'DarkChatBubblePatch',
            'ChatSendStatePatch', 'ChatNotificationColorsPatch',
            'ChatAlignPatch', 'ChatOpenAnimationPatch', 'ChatBubbleAnimationPatch',
            'NocturneChatTimestampPatch', 'ChatFontPatch', 'ChatBubbleSenderInfoPatch'
        )) {
            $cpText = [regex]::Replace($cpText, "(?m)^(\s*)\[HarmonyPatch([^\r\n]*)\]\s*(\r?\n(?:\s*\[[^\r\n]*\]\s*\r?\n)*\s*internal\s+static\s+class\s+$cls\b)", '$1// [HarmonyPatch$2]$3')
        }
        Write-Utf8NoBom $chatPatchesFile $cpText
    }
            # Clamp toast dt so cards stay visible for their full duration instead of expiring in <0.1s.
    $toastFile = Join-Path $upstreamSrc 'Menu\NocturneToast.cs'
    if (Test-Path $toastFile) {
        $toastText = [IO.File]::ReadAllText($toastFile)
        if (-not $toastText.Contains('NocturneToastHost.Show(')) {
            $toastText = $toastText.Replace('NotifyLog.Add(t, d, kind);', "NotifyLog.Add(t, d, kind);`r`n        NocturneToastHost.Show(t, d);")
        }
        Write-Utf8NoBom $toastFile $toastText
    }
      
    # Wire the compiled Nocturne plugin into the existing Hydralum menu and Android APK bundle.
    $menuPlugin = Require-Path 'Menu\Plugin.cs'
    Replace-Once $menuPlugin 'using UnityEngine;' "using UnityEngine;`r`nusing Nocturne;" 'Nocturne bridge namespace'
    Replace-Once $menuPlugin '[BepInDependency(global::MalumMenu.MalumMenu.Id)]' `
        "[BepInDependency(global::MalumMenu.MalumMenu.Id)]`r`n[BepInDependency(`"nocturne.mod`")]" 'Nocturne BepInEx load dependency'
    Replace-Once $menuPlugin '            MenuPlugin.Window.Tick();' `
        "            MenuPlugin.Window.Tick();`r`n            NocturneMobileBridge.SetHydralumMenuState(MenuPlugin.Window.IsOpen);" 'Hydralum/Nocturne input-state bridge'

    $menuPages = Require-Path 'Menu\Pages\MenuPages.cs'
    Replace-Once $menuPages '        TrollsPages.Make(),' "        NocturnePages.Make(),`r`n        TrollsPages.Make()," 'Nocturne category registration'

    $menuProject = Require-Path 'Menu\HydralumMenu.Android.csproj'
    Replace-Once $menuProject '<ProjectReference Include="..\Malum\MalumMenu.Android.csproj" Private="false" />' `
        "<ProjectReference Include=`"..\Malum\MalumMenu.Android.csproj`" Private=`"false`" />`r`n    <ProjectReference Include=`"..\NocturneAndroid\Nocturne.Android.csproj`" Private=`"false`" />" 'Nocturne project reference'

    $gradle = Require-Path 'App\fusionApp\build.gradle.kts'
    Replace-Once $gradle 'val menuPlugins = listOf("HydraMenu.dll", "HydralumMenu.dll", "MalumMenuPlus.dll")' `
        'val menuPlugins = listOf("HydraMenu.dll", "HydralumMenu.dll", "MalumMenuPlus.dll", "NocturneAndroid.dll")' 'APK plugin bundle list'

    # Keep the repository's existing Android packaging tests in sync with the additional plugin.
    $modFilesTestPath = Join-Path $RepoRoot 'App\fusionApp\src\test\java\dev\allofus\fusioncore\setup\ModFilesTest.java'
    if (Test-Path $modFilesTestPath) {
        $t = [IO.File]::ReadAllText($modFilesTestPath)
        $old = '"plugins/HydraMenu.dll", "plugins/HydralumMenu.dll", "plugins/MalumMenuPlus.dll", "patchers/HydralumAndroidFixes.dll"'
        $new = '"plugins/HydraMenu.dll", "plugins/HydralumMenu.dll", "plugins/MalumMenuPlus.dll", "plugins/NocturneAndroid.dll", "patchers/HydralumAndroidFixes.dll"'
        if ($t.Contains($old)) { $t = $t.Replace($old, $new); Write-Utf8NoBom $modFilesTestPath $t }
    }

    $setupTestPath = Join-Path $RepoRoot 'App\fusionApp\src\test\java\dev\allofus\fusioncore\setup\SetupActivityTest.java'
    if (Test-Path $setupTestPath) {
        $t = [IO.File]::ReadAllText($setupTestPath)
        $t = $t.Replace('All 4 installed', 'All 5 installed').Replace('All 4 are in place', 'All 5 are in place')
        $old = '"plugins/HydraMenu.dll", "plugins/HydralumMenu.dll", "plugins/MalumMenuPlus.dll", "patchers/HydralumAndroidFixes.dll"'
        $new = '"plugins/HydraMenu.dll", "plugins/HydralumMenu.dll", "plugins/MalumMenuPlus.dll", "plugins/NocturneAndroid.dll", "patchers/HydralumAndroidFixes.dll"'
        $t = $t.Replace($old, $new)
        Write-Utf8NoBom $setupTestPath $t
    }

    Write-Host ''
    Write-Host 'Nocturne Android integration files installed.'
    Write-Host "Pinned source: $Commit"
    Write-Host 'NocturneAndroid.dll will be built as a project dependency and bundled into the APK.'
    Write-Host 'The original Nocturne menu, menu button, music player, Windows audio/WinRT libraries and desktop menu art drivers are excluded.'
}
finally {
    if (Test-Path $TempRoot) { Remove-Item -LiteralPath $TempRoot -Recurse -Force -ErrorAction SilentlyContinue }
}
