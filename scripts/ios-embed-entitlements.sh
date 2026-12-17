#!/usr/bin/env bash
# Puts the App Group entitlement into an unsigned iPhone/iPad build (signed ad hoc, so it still installs nowhere as is).
# Tools that sign the app with a person's own Apple ID (xtool, AltStore, Sideloadly) read the entitlements from the
# app; without them they leave out the App Group, and the Share extension can't hand links to the app.
# Usage: bash scripts/ios-embed-entitlements.sh path/to/Nexonic.app
set -euo pipefail
APP="${1:?path to Nexonic.app}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
GROUP="group.com.nexonic.downloadmanager"
# Inside out: frameworks, then the Share extension, then the app.
if [ -d "$APP/Frameworks" ]; then
  find "$APP/Frameworks" -maxdepth 1 \( -name "*.framework" -o -name "*.dylib" \) -print0 |
    while IFS= read -r -d '' f; do codesign --force --sign - --timestamp=none "$f"; done
fi
for ext in "$APP"/PlugIns/*.appex; do
  [ -d "$ext" ] || continue
  codesign --force --sign - --timestamp=none --entitlements "$ROOT/ios/ShareExtension/ShareExtension.entitlements" "$ext"
done
codesign --force --sign - --timestamp=none --entitlements "$ROOT/ios/App/Nexonic.entitlements" "$APP"
# Check: the app and every extension carry the App Group.
for b in "$APP" "$APP"/PlugIns/*.appex; do
  [ -d "$b" ] || continue
  ents="$(codesign -d --entitlements - --xml "$b" 2>&1 || true)"
  if [[ "$ents" != *"$GROUP"* ]]; then
    echo "error: $b has no App Group entitlement" >&2
    echo "$ents" >&2
    codesign -dvv "$b" >&2 || true
    exit 1
  fi
  echo "App Group entitlement: $(basename "$b")"
done
