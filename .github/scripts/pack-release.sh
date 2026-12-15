#!/usr/bin/env bash
# Local release zip script.
# Usage:
#   ./scripts/pack-release.sh
#   ./scripts/pack-release.sh 0.9.1-campaigns.1
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"

VERSION="${1:-}"
if [[ -z "$VERSION" ]]; then
  if TAG="$(git describe --tags --exact-match 2>/dev/null)"; then
    VERSION="${TAG#v}"
  else
    VERSION="$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' RavenM/RavenM.csproj | head -1)"
    VERSION="${VERSION}-campaigns.local"
  fi
fi
VERSION="${VERSION#v}"
ZIP="RavenM-Campaigns-${VERSION}.zip"
STAGE="$ROOT/dist/stage"
OUT="$ROOT/dist/$ZIP"

echo "Building Release (SkipLocalDeploy)…"
dotnet build RavenM/RavenM.csproj -c Release -p:SkipLocalDeploy=true

DLL="$ROOT/RavenM/bin/Release/net46/RavenM.dll"
[[ -f "$DLL" ]] || { echo "missing $DLL"; exit 1; }

rm -rf "$STAGE"
mkdir -p "$STAGE" "$ROOT/dist"
cp "$DLL" "$STAGE/"
[[ -f "$ROOT/RavenM/bin/Release/net46/RavenM.pdb" ]] && cp "$ROOT/RavenM/bin/Release/net46/RavenM.pdb" "$STAGE/"

cat > "$STAGE/INSTALL.txt" <<EOF
RavenM — Campaigns co-op (v${VERSION})

1. Install BepInEx 5 into Ravenfield (not v6).
2. Copy RavenM.dll into Ravenfield/BepInEx/plugins/
   (replaces Community Edition RavenM.dll if present).

This is an experimental fork - expect bugs.
Issues: https://github.com/UiMi17/RavenM/issues
EOF

rm -f "$OUT"
win_stage="$STAGE"
win_out="$OUT"
if command -v cygpath >/dev/null 2>&1; then
  win_stage="$(cygpath -w "$STAGE")"
  win_out="$(cygpath -w "$OUT")"
fi

powershell.exe -NoProfile -Command \
  "Compress-Archive -Path '$win_stage\\*' -DestinationPath '$win_out' -Force"

echo "Packed: $OUT"
ls -la "$OUT"
