# Minimap GPS Hide

**Minimap GPS Hide** is a small client-side [Pulsar](https://github.com/SpaceGT/Pulsar) plugin for
Space Engineers 1. It keeps your HUD clean, remembers how you like your vanilla signals, and stops
the first `Escape` press over mod HUD windows from also opening the vanilla pause menu.

## v1.8 additions (for MiniMap fork v1.5.69+)

- **Jump Drive target from the INBOX (`Alt+RMB`):** the fork creates/finds a work GPS with stop-short
  adjusted coordinates (planet/gravity offset 50 km by default, asteroid/space offset 1 km by default,
  both configurable in Player Menu and `/map jdgrav` / `/map jdspace`) and sends the GPS hash/name/coords
  plus the working accessible Jump Drive entity ids on the controlled grid on mod-message channel
  `85624360125`. The plugin mirrors the terminal target selection via reflection on
  `Sandbox.Game.Entities.MyJumpDrive`: sets `m_selectedGps` to the player GPS, invokes private
  `SelectTarget()` (which sets `m_targetSync.Value = gps.Hash` and `m_selectedBeaconId.Value = 0`),
  verifies/falls back to the sync value and sets `m_jumpTarget`; it never calls `Jump()` or enables
  autopilot. It replies on channel `85624360126` with `JDOK|seq|count`, `JDERR|seq|reason` or
  `JDWAIT|seq|count` (when the freshly created GPS is not replicated into the player's GPS list yet;
  it retries for up to 5 seconds). Only own/accessible working Jump Drives are touched; the plugin
  changes only their selected target state (normal in-game synchronization), does not write save files
  and has no network code of its own.
- **Sound-only INBOX feedback (mod v1.5.70+):** the mod (not this plugin) plays `HudGPSNotification3`
  on success and quiet `HudClick` on errors via the whitelisted `Sandbox.Game.Entities.MyEntity3DSoundEmitter`
  + `MySoundPair` path (fail-open); no chat messages for INBOX actions. The plugin does not play audio.
- **Review hardening (2026-12-19):** mouse-lock ready state resets on world/session change, skips
  map-state reflection unless the handshake and patches are active, and always reports the effective
  handshake state back to the fork; Jump Drive pending requests are bound to their session and
  cancelled by a newer request; mod-message state is tied to its session; Rich HUD fallback and
  reflection lookups are cached/throttled; plugin init steps fail independently.
- **Version:** plugin `1.8`, `AssemblyVersion`/`FileVersion` `1.8.0.0`; offline `./test.sh`:
  261 passed, 0 failed without optional external fixtures (273 passed with them).

## v1.7.1 fixes

- PluginHub manifest `Description` shortened to 964 characters (Pulsar limit 1000) and `Tooltip` to one short phrase.
- `MiniMapVanillaGps.IsShowVanillaGps` now caches the single last polled result (`_lastValue`), so between polls it cannot return a stale reflection value while `GetState` fell back to the channel value (no flicker if a mod field is renamed).
- README synced with the code: full Harmony patch list (AddGPS, ChangeSignalMode, HandleUnhandledInput, 7 zoom prefixes, 2 mouse-rotation postfixes), `HideMode=Never`/`Off`/`None` aliases, and dispose unsubscribes from both mod-message channels (85624360121/85624360122) plus the mouse-lock handshake (85624360124).
- Version `1.7.1`, `AssemblyVersion`/`FileVersion` `1.7.1.0`; offline `./test.sh`: 202 passed, 0 failed (including new ShowVanillaGps cache and `HideMode=Never`/`Off`/`None` tests).

## v1.7 additions (for MiniMap fork v1.5.66+)

- **Universal mouse camera/head/orbit/turret lock under the open MiniMap global map:** Harmony postfixes on
  `VRage.Input.MyInputExtensions.GetRotation(IMyInput)` and `GetLookAroundRotation(IMyInput)` subtract only the
  mouse-look part `(GetMouseYForGamePlayF, GetMouseXForGamePlayF) * 0.675` while the fork's `UniverseMap` is open
  (channel `85624360121` / live `UniverseMap.IsActive`). This covers first/third-person and orbit views in all
  seats (including DLC Jump Seats, foldable/passenger seats, beds, cryo, desks), the character, camera blocks,
  turrets, searchlights and spectator camera; keyboard rotation/flight/ship controls, map cursor, clicks and wheel
  stay untouched, and vanilla mouse look returns as soon as the map closes.
- **Safe handshake with the fork (channels `85624360123`/`85624360124`):** the plugin activates the lock only after
  the mod confirms cooperation, and the mod skips its old seat head-angle pre-offset / extra `MoveAndRotate` mouse
  subtraction only while the plugin reports its patches installed. Older mod/plugin pairs keep their previous
  behavior (no double subtraction, no regressions).
- **Version:** plugin `1.7` (released as `1.7.1`, `AssemblyVersion`/`FileVersion` `1.7.1.0`). Offline tests include
  Harmony target/signature, mouse-part math and handshake checks (see **Building and testing**).

## v1.6 additions (for MiniMap fork v1.5.59+)

- **Show vanilla GPS markers:** the fork Player Menu toggle / `/map vanillagps on|off` is received on mod message channel `85624360122` (bool, reflection fallback on `SaveDataBasic.ShowVanillaGps`); while enabled, ordinary vanilla HUD GPS are not hidden. Manual fallback: `HideMode=Never`.
- **Wheel zoom suppression under the open MiniMap global map:** Harmony prefixes on `MyCameraBlock`/`MyLargeTurretBase`/`MySearchlight` `ChangeZoom`/`ChangeZoomPrecise` and `MyThirdPersonSpectator.UpdateZoom` skip zoom while the map is open (channel `85624360121` / `UniverseMap.IsActive`).

## What is it for?

The plugin is designed primarily for our
**SE MiniMap (RADAR) — GPS Inbox & Tracking Fork** (Workshop item
[`3857123420`](https://steamcommunity.com/sharedfiles/filedetails/?id=3857123420)).

That fork already draws GPS markers on its HUD radar and handles its own full-screen map. Space
Engineers still draws its own ordinary GPS markers on the HUD at the same time, so things get
duplicated. Minimap GPS Hide hides only those ordinary vanilla HUD markers (so they do not duplicate
the fork's HUD minimap), while leaving objectives and contract GPS vanilla and keeping GPS available
on full-screen maps.

At the same time it solves two other annoyances:

- the game does not save the vanilla `H` signal display mode between launches — the plugin saves it
  and restores it when a world/session loads;
- while a mod HUD window that closes itself on `Escape` is open (MiniMap global map, Rich HUD Master
  terminal, Text HUD API menus/dialogs), the vanilla pause menu also opens — the plugin suppresses
  the vanilla menu for that first `Escape`, so the window closes cleanly. The second `Escape` opens
  the vanilla menu as usual.

The plugin is compatible with the SE MiniMap fork and works alongside it out of the box. It also
works standalone or with the original, un-forked SE MiniMap (Workshop `1939217705`).

## Features

- **Hides ordinary vanilla HUD GPS markers** (`ContractId == 0` and not an objective) so they do not
  clutter the HUD or duplicate the MiniMap fork's HUD minimap. Objectives and contract/scenario GPS
  stay completely vanilla.
- **Keeps the 4-state vanilla H signal mode** (`DefaultMode`, `FullDisplay`, `NoNames`, `Off`). The
  game resets it on every launch; the plugin saves the mode you cycle to with `H` in
  `MinimapGpsHide.cfg` and restores exactly that mode when a world/session loads.
- **Escape over mod HUD windows**: the first `Escape` closes the window without also opening the
  vanilla pause/main menu; the second `Escape` (with no such window open) opens the vanilla menu as
  usual. Covered windows:
  - **MiniMap global map** — the SE MiniMap RADAR fork's full-screen global map (`UniverseMap`);
  - **Rich HUD Master / RichHudFramework** — the terminal opened with `F2` (`RichHudTerminal`) and
    its `RebindDialog` popup;
  - **Text HUD API (UIFun)** — `PlayerMenu` (`F2` while the chat entry is open), `AdminMenu`
    (`Alt+F10`), and any active `FontUI` dialog (`ActiveDialog`).
- **Clean HUD with maps**: ordinary GPS remain available on full-screen maps — TacMap's waypoint list
  and 3D map, the MiniMap fork's global map — and TacMap's own active destination marker
  (double-click in TacMap) still renders independently.
- **Map input protection under the open MiniMap global map**: the mouse wheel no longer zooms the
  game camera/turret/searchlight/third-person camera, and mouse movement no longer rotates the
  camera/head/orbit view in any seat (including DLC Jump Seats, foldable/passenger seats, beds,
  cryo, desks), the character, camera blocks, turrets, searchlights or spectator camera. Keyboard
  controls, map cursor, clicks and wheel on the map keep working normally; vanilla behaviour
  returns when the map closes.
- **Optional `OnlyWhenMapsVisible` mode** restores the older behaviour: hide ordinary GPS only while
  the HUD minimap is visible or the TacMap full-screen map is open (default is `Always`).

The plugin is client-side only: it has no network code of its own, does not touch save files and does
not send game data anywhere. Selecting a Jump Drive target (v1.8) changes that block's normal synced
target fields like the terminal does, so the game replicates the selection to the server and other
players; all other features (GPS hiding, Escape/zoom/mouse suppression, H mode) are purely local.
All patches are fail-open — if a game or mod update renames a method or field, the plugin logs a
warning and leaves vanilla behaviour intact.

## Requirements

- Space Engineers 1 client (tested with 1.211.19).
- [Pulsar](https://github.com/SpaceGT/Pulsar) 2.4.x for Space Engineers 1 (Legacy runtimes: `CLR` on
  Windows, `Mono` on Linux/Proton, `CoreCLR` on native Linux Pulsar Interim).
- Recommended companions:
  - our **SE MiniMap (RADAR) — GPS Inbox & Tracking Fork** (Workshop
    [`3857123420`](https://steamcommunity.com/sharedfiles/filedetails/?id=3857123420), the plugin's
    primary target; draws GPS on the HUD radar and global map, and sends its `UniverseMap`
    open/closed state on mod-message channel `85624360121` since v1.5.17),
  - TacMap (Workshop `3837188421`; full-screen 3D map, optional).

## Installation

### Pulsar PluginHub

Once the plugin is listed in PluginHub: open Pulsar, select **Minimap GPS Hide** in the plugin list,
enable it and restart/join a world. Pulsar downloads and compiles the sources from GitHub
automatically. The compiled DLL lives in Pulsar's cache, for example on Linux/Proton:

```
~/.local/share/Steam/steamapps/common/SpaceEngineers/Pulsar/Legacy/GitHub/Minimap GPS Hide-<hash>/Bin/plugin.dll
```

### Manual / local install

Prebuilt binaries are not committed to the repository (a local copy next to a PluginHub entry can
make Pulsar load the plugin twice). To install manually, compile `src/*.cs` against the installed
game assemblies (see **Building and testing**) or use a prebuilt archive from a GitHub Release, if
one is published.

1. Create `Pulsar/Legacy/Local/MinimapGpsHide/` inside the Pulsar folder (for Proton this is under
   `~/.local/share/Steam/steamapps/common/SpaceEngineers/Pulsar/Legacy/Local/MinimapGpsHide/`).
   Native Linux Pulsar looks directly in `~/.local/share/Pulsar/Legacy/Local/`.
2. Copy there the compiled `MinimapGpsHide.dll` together with a local descriptor XML
   (`<PluginData>` with `Id` = `pulsar-minimap-gps-hide`), or simply place the DLL and XML directly
   in `Pulsar/Legacy/Local/`.
3. Start the game through Pulsar, enable **Minimap GPS Hide** in the plugin list and load a world.

## Configuration

The plugin reads and writes an optional text file `MinimapGpsHide.cfg` in the Space Engineers user
data folder, inside the `Storage` subdirectory:

- **Windows / Proton:** `%APPDATA%\SpaceEngineers\Storage\MinimapGpsHide.cfg` (for Proton this is
  under `steamapps/compatdata/244850/pfx/drive_c/users/steamuser/AppData/Roaming/SpaceEngineers/Storage/`);
- **native Linux Pulsar:** `~/.config/SpaceEngineers/Storage/MinimapGpsHide.cfg`.

This location is independent of Pulsar's compiled-plugin cache (`Legacy/GitHub/<name>-<hash>/Bin` or
`Legacy/Local`), so your settings survive plugin updates and cache recompilation. The `Storage`
directory is created automatically when the plugin saves a setting.

Updating from an older version? If the new file does not exist yet, the plugin reads the old
`MinimapGpsHide.cfg` placed next to the loaded plugin DLL (if present) and immediately copies it to
`Storage/MinimapGpsHide.cfg`.

If the file is missing, the defaults apply (`HideMode=Always`, no saved H mode).

| Key | Values | Default | Meaning |
|-----|--------|---------|---------|
| `HideMode` | `Always` \| `OnlyWhenMapsVisible` \| `Never` (aliases: `all`, `maps`, `Off`, `None`; key alias `Mode`) | `Always` | `Always`: ordinary vanilla HUD GPS are never shown. `OnlyWhenMapsVisible`: hide them only while the HUD minimap is visible or the TacMap full-screen map is open. `Never`: never hide them (manual fallback equivalent to the MiniMap fork's "Show vanilla GPS markers" toggle). |
| `SignalDisplayMode` | `DefaultMode` \| `FullDisplay` \| `NoNames` \| `Off` (aliases: `Default`, `Full`, `Hidden`; or `0`..`3`; key alias `SignalMode`) | unset | Vanilla H signal mode to restore when a world/session loads. Written automatically whenever you press `H`; remove/comment the line to disable restoring. |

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

## Compatibility

- **SE MiniMap (RADAR) — GPS Inbox & Tracking Fork** (Workshop
  [`3857123420`](https://steamcommunity.com/sharedfiles/filedetails/?id=3857123420)) — primary
  target: the plugin hides ordinary vanilla HUD GPS so they do not duplicate the fork's HUD minimap
  and handles `Escape` for the fork's global map. Works with the original SE MiniMap (`1939217705`)
  and with no map mod too (ordinary GPS are still hidden from the HUD and stay visible on the
  full-screen maps of whichever map mod is installed).
- **GPS Folders** (`StarCpt/SE-GpsFolders`) and our **GPS Distance Helper - GPS Folders Compatible**
  fork (Workshop [`3856912495`](https://steamcommunity.com/sharedfiles/filedetails/?id=3856912495)) —
  compatible. Minimap GPS Hide never reads or edits GPS `Description`, names, folder tags or the GPS
  collection: ordinary HUD markers are only skipped in `MyHudMarkerRender.AddGPS`, while folders, the
  GPS terminal list and full-screen maps keep using the untouched GPS entries. Its Harmony targets
  (`MyHudMarkerRender.AddGPS`, `MyHudMarkerRender.ChangeSignalMode`,
  `MyGuiScreenGamePlay.HandleUnhandledInput`, camera/turret/searchlight/spectator zoom methods and
  `MyInputExtensions.GetRotation`/`GetLookAroundRotation`) do not overlap with SE-GpsFolders patches
  (`MyGpsCollection.ScanText`, `MyGps.ConvertToString`, `MyTerminalGpsController.*`,
  `MyGuiScreenTerminal.CreateGpsPageControls`); GPS Distance Helper is an in-game script that only
  rewrites `IMyGps.Description` (preserving the `f:<folder>\n` folder prefix in our fork) and uses
  no Harmony patches. Verified by source review and by co-loading all three in the same client
  session (Pulsar 2.4.3 Interim log: GPS Folders enabled, GPS Distance Helper `3856912495` loaded,
  Minimap GPS Hide patches installed); a dedicated play-test of every folder/distance command
  together is still recommended.
- **TacMap** (Workshop `3837188421`) — works alongside it; TacMap's own full-screen map and active
  destination marker are not affected by the HUD GPS filter.
- **GPS Marker Scaling** — no incompatibility: that plugin patches `PointOfInterest.Draw`, while this
  one only patches `MyHudMarkerRender.AddGPS`.

## How it works

Twelve Harmony patches against the installed game (all guarded by `try/catch`, all fail-open):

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
4. **Wheel zoom prefixes (7)** — skip zoom changes while the MiniMap fork global map is open:
   `Sandbox.Game.Entities.MyCameraBlock.ChangeZoom(int)` and `ChangeZoomPrecise(float)`,
   `Sandbox.Game.Weapons.MyLargeTurretBase.ChangeZoom(int)` and `ChangeZoomPrecise(float)`,
   `SpaceEngineers.Game.Entities.Blocks.MySearchlight.ChangeZoom(int)` and `ChangeZoomPrecise(float)`,
   and `Sandbox.Engine.Utils.MyThirdPersonSpectator.UpdateZoom()`.
5. **Mouse rotation postfixes (2, v1.7)** — on
   `VRage.Input.MyInputExtensions.GetRotation(VRage.Input.IMyInput)` and
   `GetLookAroundRotation(VRage.Input.IMyInput)`. While the MiniMap fork global map is open, the
   postfix subtracts only the mouse-look contribution
   `(GetMouseYForGamePlayF, GetMouseXForGamePlayF) * 0.675` (`0.075 * 9`); keyboard/joystick rotation
   stays intact. These two methods feed every gameplay camera path (`MyCockpit.Rotate`,
   `MyCharacter`, camera blocks, turrets, searchlights, spectator), which covers first/third-person
   and orbit views in all seats, including DLC Jump Seats, foldable/passenger seats, beds, cryo and
   desks. Cursor movement, clicks and wheel on the map are read directly by the mod and are not
   affected. The mouse lock activates only after a handshake with MiniMap fork v1.5.66+ (channels
   `85624360123` plugin-status and `85624360124` mod-ready); the mod then skips its older seat
   head-angle pre-offset and extra `MoveAndRotate` mouse subtraction, avoiding double subtraction.
   With an older mod, or if a Harmony target is missing, the postfixes fail open and the mod keeps
   its previous fallback.

For `OnlyWhenMapsVisible` (and for Escape detection) the plugin reads live mod state through
reflection, without a compile-time dependency on the mods:

- MiniMap: session component `MiniMap.MiniMap` (`IsInit`, `DrawAPI.Heartbeat`, `SaveDataBasic`,
  `SaveDataAdmin`, `_isHidden`, `UniverseMap.IsActive`, `MyHudState`), with a fallback to the mod's
  `Storage/1939217705.sbm_MiniMap/MiniMapBaseConfig.cfg` only when the mod is actually loaded in the
  session.
- TacMap: session component `HoloMap.HoloMapSession` (`_largeMapOpen`, `_hudLargeMapCovering`), with
  fallbacks to `NativeMapCameraActive` and the hidden helper camera
  `TacMap_Native_Overhead_Camera_Helper`.
- Escape window state / map input: live `MiniMap.MiniMap → UniverseMap.IsActive` when readable,
  otherwise mod-message channel `85624360121` (`MiniMapTacticalState`, payload `bool mapOpen`); plus
  Rich HUD Master (`RichHudTerminal`, `RebindDialog`) and Text HUD API (`UIFun.ModUI` → `FontTexture`)
  state.
- `Show vanilla GPS markers`: mod-message channel `85624360122` (payload `bool showVanillaGps`) with
  a live reflection fallback on `MiniMap.MiniMap.SaveDataBasic.ShowVanillaGps`. `IsShowVanillaGps`
  polls `GetState` at most every 200 ms and caches one result value (`_lastValue`), so the channel
  and reflection sources cannot disagree between polls.
- Mouse camera lock handshake: channel `85624360124` (mod ready) and `85624360123` (plugin status).
- Jump Drive target: channel `85624360125` (request from the fork) and `85624360126` (plugin response).

On dispose the plugin unsubscribes from all mod-message channels (`85624360121` MiniMap state,
`85624360122` ShowVanillaGps, `85624360124` mouse-lock handshake and `85624360125` Jump Drive
target), sends a final inactive status on `85624360123`, resets mouse-lock state and removes only its
own Harmony patches (`UnpatchAll(_harmony.Id)`), leaving other plugins' patches untouched.

## Diagnostics

Search the game log for `[MinimapGpsHide]`. On startup the plugin logs which Harmony patches were
installed (AddGPS, ChangeSignalMode, HandleUnhandledInput, 7 zoom prefixes, 2 mouse-rotation
postfixes), whether the mod-message channel subscriptions (85624360121/85624360122/85624360124/85624360125)
succeeded, and the effective `hideMode` and `savedSignalDisplayMode`. While playing it logs mod HUD window state transitions (MiniMap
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
- No Pulsar dependency IDs and no NuGet packages.

## Building and testing

The project is a plain C# source tree (`src/*.cs`, C# 7.3 compatible) with no NuGet dependencies.
PluginHub compiles it with Roslyn from the `src` directory against the Space Engineers assemblies; the
same files also compile with the Mono C# compiler (`csc` 3.9 / Mono 6.12) against the installed client
assemblies (`Bin64/Sandbox.Common.dll`, `Sandbox.Game.dll`, `VRage*.dll`, `VRage.Input.dll`) and
Pulsar's `0Harmony.dll`.

`./build.sh` and `./test.sh` are included. `./build.sh` also generates `dist/plugin.xml` (local Pulsar
descriptor) from `MinimapGpsHide.xml`. Both honor `SE_DIR`, `BIN64`, `PULSAR`, `HARMONY`,
`MONO_API` and `CSC` env overrides. `./test.sh` skips external source/config fixtures unless you pass
`REAL_CFG`, `TACMAP_DIR`, `FORK_DIR`, `RICHHUD_DIR` or `TEXTHUD_DIR`; it writes only the ignored
`tests/TestRunner.exe` and temporary files under the OS temp directory.

Verified offline on 2026-12-19 (Linux, Mono csc 3.9 / Mono 6.12, SE 1.211.19, Pulsar 2.4.3) for
v1.8: the build succeeds with a clean C# compile, and `./test.sh` covers GpsFilter, H signal mode
persistence, Escape and window reflection, TacMap, Harmony targets/signatures, mouse-part math,
mouse-lock handshake and session reset, Jump Drive target parsing/pending/session logic, and the
ShowVanillaGps cache (261 passed, 0 failed without optional external fixtures; 273 passed with
them). The v1.8 build was loaded in-game on native Linux Pulsar 2.4.3 Interim (CoreCLR) on
2026-12-18: the game log shows all Harmony patches installed, the MiniMap state, ShowVanillaGps,
mouse-lock handshake and Jump Drive target channels subscribed, the saved H mode restored and Escape
suppression working. In-game play-testing on other setups is still recommended before relying on it
on a live server.

## Publishing

The PluginHub descriptor is [`MinimapGpsHide.xml`](MinimapGpsHide.xml)
(`Id` `F8ECA89E-C810-4337-9937-931B2BAF43E0`, `RepoId` `ur3ley/pulsar-minimap-gps-hide`). The catalog
entry is submitted as a pull request to
[StarCpt/PluginHub](https://github.com/StarCpt/PluginHub/pull/505).

## License

[MIT](LICENSE)
