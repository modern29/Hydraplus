# Nocturne → Hydraplus Android integration pack

This pack adds a **Nocturne** category to Hydralum's existing `MenuWindow` / `PageBuilder` UI and builds Nocturne as a separate BepInEx Android plugin included in the APK.

## What the installer changes

- Fetches Nocturne source from `Veltrix-s/OnyxMenu` at pinned commit `273231ba893df8a0c3a5b4a2e88abc721271b2ee` (Nocturne 1.4.2).
- Creates `NocturneAndroid/Nocturne.Android.csproj`, compiling the upstream feature/runtime code against the Android references already provided by Hydraplus' `Directory.Build.props`.
- Adds `NocturneAndroid.dll` to the Hydralum menu project dependency and to the Android APK plugin bundle.
- Adds the Hydralum-native category with tabs: **Home, QoL, Lobby, Visual, Players, Cheats, Guard, Net, Host, Settings, Favorites**.
- Exposes safe `ConfigEntry`-backed Nocturne settings through Hydralum's existing switches, number controls and text rows, including enum/key values as validated text.
- Removes Nocturne's Windows-only process filter, all `NocturneMenu*.cs` desktop menu source files, menu-button component, music source and music config bindings, Windows Runtime source, NAudio/NVorbis dependencies, and desktop main-menu artwork drivers. A tiny input-state stub lets Nocturne runtime features respect whether Hydralum is open. It also copies the upstream GPL-3.0 license and writes a port notice into `NocturneAndroid/`.

## How to put it in your workflow

1. Copy the `NocturneAndroidPort` folder from the ZIP into the Hydraplus repository’s `tools/` directory, so the installer is at `tools/NocturneAndroidPort/Install-NocturneAndroid.ps1`.
2. In your existing workflow, run `tools/get-build-files.ps1` first.
3. Add the step from `Workflow-Step.yml` immediately after that and before the normal menu build.
4. Keep your normal menu build and APK build steps. The existing project reference builds `NocturneAndroid.dll`; the updated Gradle bundle list places it inside the APK.

The installer is designed for a clean GitHub Actions checkout. It is idempotent for the source registrations and project wiring, but it refreshes `NocturneAndroid/Upstream` from the pinned upstream commit each run.

## Important scope notes

- The original Nocturne desktop menu source is deleted from the build copy. A minimal input-state stub keeps runtime features compatible, and Hydralum updates that state every frame. Players see Hydralum's UI only.
- Nocturne's desktop music player and its Windows audio/WinRT dependencies are not compiled or loaded.
- The bridge deliberately does not surface account/guest bypass controls, friend-code/PUID/token/password/device/GUID/platform spoofing, or destructive crash/flood/lag spam controls. The `Net` tab explains the excluded spoof controls while showing the remaining safe network settings.
- Config-backed toggles, numeric/text values and enum/key fields are bridged into Hydralum rows. Context-sensitive one-shot controls (such as buttons that act on a currently selected player or lobby row) are not all recreated as Hydralum rows in this first pack.
- This is a source integration pack, not a prebuilt APK. It has not been compiled against your workflow's downloaded interop DLL set in this environment. No claim is made that the first upstream build will be error-free; any API mismatch between the pinned Nocturne source and Hydraplus' current Among Us interop libraries will appear during the build and need source-level fixes.
- Nocturne's original GPL-3.0 license and attribution apply to the upstream source fetched by the installer. Keep the upstream license/notice when distributing the combined plugin and its corresponding source.

## References

- Hydraplus Android source: https://github.com/modern29/Hydraplus
- Nocturne source: https://github.com/Veltrix-s/OnyxMenu
- Pinned Nocturne source revision: `273231ba893df8a0c3a5b4a2e88abc721271b2ee`
