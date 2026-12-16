# Minimap GPS Hide

Client-side [Pulsar](https://github.com/SpaceGT/Pulsar) plugin for Space Engineers 1 that keeps the HUD
clean and remembers how you like your vanilla signals.

**Primary target:** our **SE MiniMap (RADAR) — GPS Inbox & Tracking Fork** (Workshop item
[`3857123420`](https://steamcommunity.com/sharedfiles/filedetails/?id=3857123420)). The plugin is
designed primarily for that fork: it hides ordinary vanilla HUD GPS markers so they do not duplicate
the GPS markers drawn by the fork's HUD minimap, remembers the vanilla `H` signal mode, and makes the
first `Escape` close the fork's global map (as well as Rich HUD Master / Text HUD API windows) without
opening the vanilla pause menu. It is compatible with the fork and works alongside it out of the box.

- **Hides ordinary vanilla HUD GPS markers** (`ContractId == 0` and not an objective) so they do not
  clutter the normal game HUD or duplicate the fork's HUD minimap. Objectives and contract/scenario
  GPS stay completely vanilla.
- **Keeps the 4-state vanilla H signal mode** (`DefaultMode`, `FullDisplay`, `NoNames`, `Off`). The game
  itself resets this on every launch; the plugin saves the mode you cycle to with `H` in
  `MinimapGpsHide.cfg` and restores exactly that mode when a world/session loads.
- **Escape over mod HUD windows**: intercepts the first `Escape` press while a mod HUD window that
  handles Escape itself is open, so that window closes without also opening the vanilla pause/main
  menu. The second `Escape` (with no such window open) opens the vanilla menu as usual. Covered
  windows/mods:
  - **MiniMap global map** — our **SE MiniMap RADAR** fork's full-screen global map (`UniverseMap`);
  - **Rich HUD Master / RichHudFramework** — the terminal opened with `F2`
    (`RichHudTerminal`) and its `RebindDialog` popup;
  - **Text HUD API (UIFun)** — `PlayerMenu` (`F2` while the chat entry is open), `AdminMenu`
    (`Alt+F10`), and any active `FontUI` dialog (`ActiveDialog`).
- **Clean HUD with maps**: ordinary GPS remain available on full-screen maps — TacMap's waypoint list
  and 3D map, the MiniMap fork's global map — and TacMap's own active destination marker (double-click
  in TacMap) still renders independently.
- Optional `OnlyWhenMapsVisible` mode restores the older behaviour: hide ordinary GPS only while the
  HUD minimap is visible or the TacMap full-screen map is open.

Client-side only: the plugin does not write to the game world, does not touch save files and is
invisible to servers and other players. All patches are fail-open — if a game or mod update renames a
method or field, the plugin logs a warning and leaves vanilla behaviour intact.

## Requirements

- Space Engineers 1 client (tested with 1.211.19).
- [Pulsar](https://github.com/SpaceGT/Pulsar) 2.4.x for Space Engineers 1 (Legacy runtimes: CLR on
  Windows, Mono on Linux/Proton, CoreCLR on native Linux Pulsar Interim).
- Recommended companions:
  - our **SE MiniMap (RADAR) — GPS Inbox & Tracking Fork** (Workshop `3857123420`, the plugin's
    primary target; for HUD radar GPS markers and the global map; the fork sends its `UniverseMap`
    open/closed state on mod-message channel `85624360121` since v1.5.17),
  - TacMap (workshop `3837188421`; full-screen 3D map).

With the original, un-forked SE MiniMap (workshop `1939217705`) or with no map mod, ordinary GPS are
still hidden from the HUD and remain visible on the full-screen maps of whichever map mod is installed.
The plugin works standalone with the plain game as well.

## Installation

### Pulsar PluginHub

Once the plugin is listed in PluginHub: open Pulsar, select **Minimap GPS Hide** in the plugin list,
enable it and restart/join a world. Pulsar downloads and compiles the sources from GitHub automatically.

The compiled DLL lives in Pulsar's cache, for example on Linux/Proton:

```
~/.local/share/Steam/steamapps/common/SpaceEngineers/Pulsar/Legacy/GitHub/Minimap GPS Hide-<hash>/Bin/plugin.dll
```

### Manual / local install

Prebuilt binaries are not committed to the repository (Pulsar caches can run the same plugin twice if
a local copy duplicates a PluginHub entry). To install manually, build `src/*.cs` against the installed
game assemblies (see **Building and testing**) and use any prebuilt archive attached to a GitHub
Release, if one is published.

1. Create `Pulsar/Legacy/Local/MinimapGpsHide/` inside the Pulsar folder (for Proton this is under
   `~/.local/share/Steam/steamapps/common/SpaceEngineers/Pulsar/Legacy/Local/MinimapGpsHide/`).
2. Copy there the compiled `MinimapGpsHide.dll` together with a local descriptor XML
   (`<PluginData>` with `Id` = `pulsar-minimap-gps-hide`), or simply place the DLL and XML directly in
   `Pulsar/Legacy/Local/`.
3. Start the game through Pulsar, enable **Minimap GPS Hide** in the plugin list and load a world.

## Configuration

The plugin reads and writes an optional text file `MinimapGpsHide.cfg` in the Space Engineers user
data folder, inside the `Storage` subdirectory:

- Windows / Proton: `%APPDATA%\SpaceEngineers\Storage\MinimapGpsHide.cfg` (for Proton this is under
  `steamapps/compatdata/244850/pfx/drive_c/users/steamuser/AppData/Roaming/SpaceEngineers/Storage/`);
- native Linux Pulsar: `~/.config/SpaceEngineers/Storage/MinimapGpsHide.cfg`.

This location is independent of Pulsar's compiled-plugin cache (`Legacy/GitHub/<name>-<hash>/Bin` or
`Legacy/Local`), so your settings survive plugin updates and cache recompilation. The `Storage`
directory is created automatically when the plugin saves a setting. For migration, if the new file
does not exist yet, the plugin reads the old `MinimapGpsHide.cfg` next to the loaded plugin DLL (if
present) and immediately copies it to `Storage/MinimapGpsHide.cfg`.

If the file is missing, the defaults apply (`HideMode=Always`, no saved H mode).

| Key | Values | Default | Meaning |
|-----|--------|---------|---------|
| `HideMode` | `Always` \| `OnlyWhenMapsVisible` (aliases: `all`, `maps`) | `Always` | `Always`: ordinary vanilla HUD GPS are never shown. `OnlyWhenMapsVisible`: hide them only while the HUD minimap is visible or the TacMap full-screen map is open. |
| `SignalDisplayMode` | `DefaultMode` \| `FullDisplay` \| `NoNames` \| `Off` (or `0`..`3`) | unset | Vanilla H signal mode to restore when a world/session loads. Written automatically whenever you press `H`; remove/comment the line to disable restoring. |

Example:

```
# MinimapGpsHide config
HideMode=Always
SignalDisplayMode=DefaultMode
```

Legacy single-line files containing just `Always` or `OnlyWhenMapsVisible` are still accepted.

Notes on the H signal mode:

- In SE 1.211.19, `H` cycles `MyHudMarkerRender.SignalDisplayMode` through
  `DefaultMode (0) → FullDisplay (1) → NoNames (2) → Off (3) → DefaultMode`.
- The plugin saves the exact enum value and applies it once per session start (and on world change).
  The behavior of `Always Visible` POIs stays vanilla: visible in `DefaultMode`/`FullDisplay`/`NoNames`
  (name kept in `NoNames`), never created in `Off`.
- Objectives/contracts and other vanilla signals (beacons, antennas, etc.) follow the restored mode;
  ordinary GPS are still handled only by the plugin's own filter.
- The `H` key is no longer needed to hide ordinary GPS — the plugin hides them.

## How it works

Three Harmony patches against the installed game (all guarded by `try/catch`):

1. **Prefix on `Sandbox.Game.GUI.HudViewers.MyHudMarkerRender.AddGPS(MyGps gps)`** — returns `false`
   (skips the original) for ordinary GPS when `GpsFilter.ShouldSuppress(...)` says so. Objectives and
   contract GPS (`IsObjective || ContractId != 0`) always pass through.
2. **Postfix on `MyHudMarkerRender.ChangeSignalMode()`** — saves the current `SignalDisplayMode` to
   `Storage/MinimapGpsHide.cfg` immediately; a polling fallback in `Update()` catches direct changes.
3. **Prefix on `Sandbox.Game.Gui.MyGuiScreenGamePlay.HandleUnhandledInput(bool)`** — swallows only the
   raw `Escape` / `MAIN_MENU` press of the frame while a mod HUD window that closes itself on Escape is
   open (`ModWindowState`):
   - MiniMap fork (SE MiniMap RADAR) global map `UniverseMap`;
   - Rich HUD Master / RichHudFramework terminal opened with `F2` (`RichHudTerminal`,
     `settingsMenu.Visible` / `Open`) and its `RebindDialog` (`RebindDialog.Open`);
   - Text HUD API (UIFun): `PlayerMenu` (opened with `F2` while the chat entry is visible),
     `AdminMenu` (opened with `Alt+F10`), and active `FontUI` dialogs (`FontTexture.ActiveDialog`).

   The mod itself still receives that `Escape` and closes its window; the vanilla pause menu is not
   created. With no such window open, `Escape` opens the vanilla menu as usual.

For `OnlyWhenMapsVisible` (and for Escape detection) the plugin reads live mod state through
reflection, without a compile-time dependency on the mods:

- MiniMap: session component `MiniMap.MiniMap` (`IsInit`, `DrawAPI.Heartbeat`, `SaveDataBasic`,
  `SaveDataAdmin`, `_isHidden`, `UniverseMap.IsActive`, `MyHudState`), with a fallback to the mod's
  `Storage/1939217705.sbm_MiniMap/MiniMapBaseConfig.cfg` only when the mod is actually loaded in the
  session.
- TacMap: session component `HoloMap.HoloMapSession` (`_largeMapOpen`, `_hudLargeMapCovering`), with
  fallbacks to `NativeMapCameraActive` and the hidden helper camera
  `TacMap_Native_Overhead_Camera_Helper`.
- Escape window state: live `MiniMap.MiniMap → UniverseMap.IsActive` when readable, otherwise the
  mod-message channel `85624360121` (`MiniMapTacticalState`, payload `bool mapOpen`); plus Rich HUD
  Master (`RichHudTerminal`, `RebindDialog`) and Text HUD API (`UIFun.ModUI` → `FontTexture`) state.

On dispose the plugin unsubscribes from the mod-message channel and removes only its own Harmony
patches (`UnpatchAll(_harmony.Id)`), leaving other plugins' patches untouched.

## Diagnostics

Search the game log for `[MinimapGpsHide]`. On startup the plugin logs which Harmony patches were
installed, whether the mod-message channel subscription succeeded, and the effective `hideMode` and
`savedSignalDisplayMode`. While playing it logs mod HUD window state transitions (MiniMap
`UniverseMap`, Rich HUD Master, Text HUD API), Escape suppression, and H mode save/restore events.
Errors are throttled and never break the game.

## Limitations and notes

- Reflection targets private fields of the MiniMap fork and TacMap. If those mods rename fields, the
  relevant fallback takes over; if no fallback matches, the plugin fails open (no suppression, warning
  in the log).
- `Always` hides ordinary GPS on the HUD with no replacement from this plugin. Use it together with
  the MiniMap radar fork (which draws GPS on its HUD radar and global map) or TacMap (which draws its
  own full-screen map and active destination marker).
- The plugin targets SE 1.211.19 / Pulsar 2.4.x Legacy runtimes (`CLR`, `CoreCLR`, `Mono`) and was
  confirmed working on native Linux Pulsar 2.4.3 Interim (CoreCLR / .NET 10): all Harmony patches
  install and Escape handling works in the game log.
- No incompatibility with GPS Marker Scaling: that plugin patches `PointOfInterest.Draw`, while this
  one only patches `MyHudMarkerRender.AddGPS`.
- No Pulsar dependency IDs and no NuGet packages.

## Building and testing

The project is a plain C# source tree (`src/*.cs`, C# 7.3 compatible) with no NuGet dependencies.
PluginHub compiles it with Roslyn from the `src` directory against the Space Engineers assemblies; the
same files also compile with the Mono C# compiler (`csc` 3.9 / Mono 6.12) against the installed client
assemblies (`Bin64/Sandbox.Common.dll`, `Sandbox.Game.dll`, `VRage*.dll`, `VRage.Input.dll`) and
Pulsar's `0Harmony.dll`.

Verified on 2026-12-16 (Linux, Mono csc 3.9, SE 1.211.19, Pulsar 2.4.3): the build succeeds, the
sources compile cleanly against both the installed client assemblies and the Space Engineers
dedicated-server assembly reference set used by PluginHub, and the plugin was loaded in-game on
native Linux Pulsar 2.4.3 Interim (CoreCLR): the log shows all three Harmony patches installed,
the MiniMap state channel subscribed, the saved H mode restored and Escape suppression working.
In-game play-testing on other setups is still recommended before relying on it on a live server.

## Publishing

The PluginHub descriptor is [`MinimapGpsHide.xml`](MinimapGpsHide.xml)
(`Id` `F8ECA89E-C810-4337-9937-931B2BAF43E0`, `RepoId` `ur3ley/pulsar-minimap-gps-hide`). The catalog
entry is submitted as a pull request to
[StarCpt/PluginHub](https://github.com/StarCpt/PluginHub/pull/505).

## License

[MIT](LICENSE)
