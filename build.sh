#!/usr/bin/env bash
# Build MinimapGpsHide.dll against the installed Space Engineers client + Pulsar Harmony.
# Requires only this repository plus installed SE/Pulsar assemblies (plugin.xml is generated).
# Tested with Mono C# compiler (csc 3.9 / Mono 6.12) on Linux.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
SE_DIR="${SE_DIR:-$HOME/.local/share/Steam/steamapps/common/SpaceEngineers}"
BIN64="${BIN64:-$SE_DIR/Bin64}"
PULSAR="${PULSAR:-$SE_DIR/Pulsar}"
HARMONY="${HARMONY:-$PULSAR/Libraries/Legacy/0Harmony.dll}"
MONO_API="${MONO_API:-/usr/lib/mono/4.8-api}"
OUT="${OUT:-$ROOT/dist}"
CSC="${CSC:-csc}"

if [ ! -d "$BIN64" ]; then
    echo "ERROR: Bin64 not found: $BIN64 (set SE_DIR or BIN64)" >&2
    exit 1
fi
if [ ! -f "$HARMONY" ]; then
    echo "ERROR: Harmony not found: $HARMONY (set PULSAR or HARMONY)" >&2
    exit 1
fi
if [ ! -f "$BIN64/netstandard.dll" ]; then
    echo "ERROR: missing $BIN64/netstandard.dll" >&2
    exit 1
fi

mkdir -p "$OUT"

"$CSC" -nologo -target:library -optimize+ -out:"$OUT/MinimapGpsHide.dll" \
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
    "$ROOT/src/MinimapConfig.cs" \
    "$ROOT/src/ReflectionHelpers.cs" \
    "$ROOT/src/MinimapVisibility.cs" \
    "$ROOT/src/TacMapVisibility.cs" \
    "$ROOT/src/GpsFilter.cs" \
    "$ROOT/src/PluginConfig.cs" \
    "$ROOT/src/SignalModePersistence.cs" \
    "$ROOT/src/MiniMapEscape.cs" \
    "$ROOT/src/MiniMapVanillaGps.cs" \
    "$ROOT/src/MouseCameraLock.cs" \
    "$ROOT/src/JumpDriveTarget.cs" \
    "$ROOT/src/PluginVersion.cs" \
    "$ROOT/src/ModWindowState.cs" \
    "$ROOT/src/Plugin.cs"

cp "$ROOT/MinimapGpsHide.xml" "$OUT/MinimapGpsHide.xml"
cp "$ROOT/MinimapGpsHide.cfg" "$OUT/MinimapGpsHide.cfg"
# Local Pulsar descriptor (not tracked in git): local Id, no RepoId, Commit=local.
sed -e 's#<Id>[^<]*</Id>#<Id>pulsar-minimap-gps-hide</Id>#' \
    -e '/<RepoId>/d' \
    -e 's#<Commit>[^<]*</Commit>#<Commit>local</Commit>#' \
    "$ROOT/MinimapGpsHide.xml" > "$OUT/plugin.xml"

echo "Built: $OUT/MinimapGpsHide.dll"
echo "Descriptor: $OUT/MinimapGpsHide.xml (and $OUT/plugin.xml for local Pulsar install)"
echo "Config: $OUT/MinimapGpsHide.cfg"
