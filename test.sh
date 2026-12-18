#!/usr/bin/env bash
# Run offline tests: config parser (real + synthetic UTF encodings), visibility truth table,
# and Harmony target preflight against installed Sandbox.Game.dll.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
SE_DIR="${SE_DIR:-$HOME/.local/share/Steam/steamapps/common/SpaceEngineers}"
BIN64="${BIN64:-$SE_DIR/Bin64}"
PULSAR="${PULSAR:-$SE_DIR/Pulsar}"
HARMONY="${HARMONY:-$PULSAR/Libraries/Legacy/0Harmony.dll}"
MONO_API="${MONO_API:-/usr/lib/mono/4.8-api}"
CSC="${CSC:-csc}"

OUT_TEST="$ROOT/tests/TestRunner.exe"
"$CSC" -nologo -out:"$OUT_TEST" \
    -lib:"$MONO_API" \
    -r:System.dll -r:System.Core.dll -r:System.Xml.dll -r:System.Xml.Linq.dll \
    -r:"$BIN64/netstandard.dll" \
    -r:"$BIN64/Sandbox.Common.dll" \
    -r:"$BIN64/Sandbox.Game.dll" \
    -r:"$BIN64/VRage.Game.dll" \
    -r:"$BIN64/VRage.Library.dll" \
    -r:"$BIN64/VRage.Math.dll" \
    -r:"$BIN64/VRage.Input.dll" \
    -r:"$BIN64/VRage.dll" \
    -r:"$HARMONY" \
    "$ROOT/tests/TestRunner.cs"

# Optional external fixtures (skip cleanly when unset or absent).
# REAL_CFG: a Space Engineers MiniMap BaseSaveData config (read-only parse smoke test).
# TACMAP_DIR: TacMap HoloMap scripts dir; FORK_DIR: SE MiniMap fork scripts dir;
# RICHHUD_DIR / TEXTHUD_DIR: HUD framework scripts dirs.
REAL_CFG="${REAL_CFG:-}"
TACMAP_DIR="${TACMAP_DIR:-}"
FORK_DIR="${FORK_DIR:-}"
RICHHUD_DIR="${RICHHUD_DIR:-$HOME/.local/share/Steam/steamapps/workshop/content/244850/1965654081/Data/Scripts/RichHudFramework}"
TEXTHUD_DIR="${TEXTHUD_DIR:-$HOME/.local/share/Steam/steamapps/workshop/content/244850/758597413/Data/Scripts/HUDApi}"
MONO_PATH="$BIN64:$PULSAR/Libraries/Legacy" mono "$OUT_TEST" "$ROOT/dist/MinimapGpsHide.dll" "$REAL_CFG" "$BIN64/Sandbox.Game.dll" "$TACMAP_DIR" "$FORK_DIR" "$RICHHUD_DIR" "$TEXTHUD_DIR"
