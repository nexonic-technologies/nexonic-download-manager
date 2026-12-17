#!/usr/bin/env bash
# Puts the App Group entitlement into an unsigned iPhone/iPad build (signed ad hoc, so it still installs nowhere as is).
# Tools that sign the app with a person's own Apple ID (xtool, AltStore, Sideloadly) read the entitlements from the
# app; without them they leave out the App Group, and the Share extension can't hand links to the app.
# Uses ldid (brew install ldid): macOS's codesign leaves the entitlements out of an ad hoc iPhone signature.
# Usage: bash scripts/ios-embed-entitlements.sh path/to/Nexonic.app
set -euo pipefail
APP="${1:?path to Nexonic.app}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
GROUP="group.com.nexonic.downloadmanager"
command -v ldid >/dev/null 2>&1 || brew install -q ldid

executable() { plutil -extract CFBundleExecutable raw -o - "$1/Info.plist"; }

# Frameworks: ad hoc, no entitlements.
if [ -d "$APP/Frameworks" ]; then
  find "$APP/Frameworks" -maxdepth 1 \( -name "*.framework" -o -name "*.dylib" \) -print0 |
    while IFS= read -r -d '' f; do codesign --force --sign - --timestamp=none "$f"; done
fi

sign() {  # bundle, entitlements file
  local bin
  bin="$1/$(executable "$1")"
  ldid -S"$2" "$bin"
  local ents
  ents="$(ldid -e "$bin" 2>&1 || true)"
  if [[ "$ents" != *"$GROUP"* ]]; then
    echo "error: $1 has no App Group entitlement" >&2
    echo "$ents" >&2
    exit 1
  fi
  echo "App Group entitlement: $(basename "$1")"
}

for ext in "$APP"/PlugIns/*.appex; do
  [ -d "$ext" ] || continue
  sign "$ext" "$ROOT/ios/ShareExtension/ShareExtension.entitlements"
done
sign "$APP" "$ROOT/ios/App/Nexonic.entitlements"
