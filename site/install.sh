#!/bin/bash
# Installs or updates Nexonic Download Manager on a Mac or on Linux:
#   curl -fsSL https://raw.githubusercontent.com/nexonic-technologies/nexonic-download-manager/main/site/install.sh | bash
# Mac: copies the latest release into /Applications and opens it.
# Linux: puts the AppImage into ~/Applications and opens it. Options go after "bash -s --":
#   --to DIR     put the AppImage into another folder
#   --system     install for every user into /opt (asks for sudo)
#   --no-launch  don't open the app afterwards (Mac too)
# Windows: use install.ps1 next to this file.
set -euo pipefail

APP_NAME="Nexonic Download Manager"
REPO_URL="https://github.com/nexonic-technologies/nexonic-download-manager"
RELEASE_URL="$REPO_URL/releases/latest/download"
DMG_URL="$RELEASE_URL/NexonicDownloadManager-Mac.dmg"
ZIP_URL="$RELEASE_URL/NexonicDownloadManager-Mac.zip"
SUMS_URL="$RELEASE_URL/SHA256SUMS.txt"
TERMS_URL="$REPO_URL/blob/main/TERMS.md"
DEST="/Applications"
LAUNCH=1
SYSTEM=0
TO="$HOME/Applications"

while [ $# -gt 0 ]; do
  case "$1" in
    --to) [ -n "${2:-}" ] || { echo "--to needs a folder" >&2; exit 2; }; TO="$2"; shift 2 ;;
    --system) SYSTEM=1; shift ;;
    --no-launch) LAUNCH=0; shift ;;
    -h|--help) echo "Usage: install.sh [--no-launch]   Linux also: [--to DIR | --system]"; exit 0 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

OS="$(uname -s)"
if [ "$OS" != "Darwin" ] && [ "$OS" != "Linux" ]; then
  echo "This installer is for macOS and Linux. Windows: $REPO_URL#install" >&2
  exit 1
fi

echo "Installing $APP_NAME (free and open source, MIT or Apache-2.0)."
echo "By installing you agree to the Terms of Use: $TERMS_URL"

work="$(mktemp -d)"
mnt="$work/mnt"
cleanup() {
  [ "$OS" != "Darwin" ] || hdiutil detach "$mnt" -quiet >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

# Every file is checked against the release's SHA256SUMS.txt (the list each release publishes and signs) before it is
# opened, so a changed or broken download is never installed.
verify() {
  local file="$1" name="$2" expected actual
  [ -s "$work/SHA256SUMS.txt" ] || curl -fsSL -o "$work/SHA256SUMS.txt" "$SUMS_URL" || { echo "Could not download the release checksums. Please try again." >&2; exit 1; }
  expected="$(awk -v n="$name" '$2 == n || $2 == "*" n { print $1; exit }' "$work/SHA256SUMS.txt")"
  if command -v sha256sum >/dev/null 2>&1; then actual="$(sha256sum "$file" | awk '{ print $1 }')"
  else actual="$(shasum -a 256 "$file" | awk '{ print $1 }')"; fi
  if [ -z "$expected" ] || [ "$expected" != "$actual" ]; then
    echo "The downloaded $name does not match the release checksum. Nothing was installed." >&2
    exit 1
  fi
}

# --- Linux ---
# The running app, by its full path: Linux cuts process names at 15 characters, so the name alone never matches.
RUNNING='/NexonicDownloadManager( |$)'
close_running() {
  command -v pgrep >/dev/null 2>&1 && pgrep -u "$(id -u)" -f "$RUNNING" >/dev/null || return 0
  echo "Closing the running copy…"
  pkill -TERM -u "$(id -u)" -f "$RUNNING" 2>/dev/null || true
  for _ in $(seq 1 20); do pgrep -u "$(id -u)" -f "$RUNNING" >/dev/null || return 0; sleep 0.5; done
  echo "The app is still open. Close it and open it again to use the new version."
}

open_linux() {
  if [ "$LAUNCH" = 1 ] && [ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]; then
    nohup "$1" >/dev/null 2>&1 &
  else
    echo "Open it with: $1"
  fi
}

install_linux() {
  local arch file
  case "$(uname -m)" in
    x86_64|amd64) arch=x86_64 ;;
    aarch64|arm64) arch=aarch64 ;;
    *) echo "There is no build for $(uname -m) yet. See $REPO_URL/releases/latest" >&2; exit 1 ;;
  esac
  file="NexonicDownloadManager-Linux-$arch.AppImage"
  echo "Downloading the latest version…"
  curl -fL --progress-bar -o "$work/$file" "$RELEASE_URL/$file"
  verify "$work/$file" "$file"
  chmod 755 "$work/$file"
  if [ "$SYSTEM" = 1 ]; then install_linux_system "$work/$file"; else install_linux_user "$work/$file" "$file"; fi
  echo "Browser extensions: open the app, then Options > Browsers & Command Line."
}

install_linux_user() {
  local target
  mkdir -p "$TO"
  target="$(cd "$TO" && pwd)/$2"
  close_running
  mv -f "$1" "$target"
  echo "Installed $APP_NAME in $target."
  echo "The first start adds it to the app menu and sets up the ndm command."
  echo "If it doesn't start, install the fuse3 package or run it with --appimage-extract-and-run."
  open_linux "$target"
}

# The same layout as the .deb and .rpm: the app in /opt, two small starters in /usr/bin.
install_linux_system() {
  local app="/opt/nexonic-download-manager" files="$work/squashfs-root" icons="usr/share/icons/hicolor" size as_root=()
  if command -v dpkg >/dev/null 2>&1 && dpkg -s nexonic-download-manager >/dev/null 2>&1 ||
     command -v rpm >/dev/null 2>&1 && rpm -q nexonic-download-manager >/dev/null 2>&1 ||
     command -v pacman >/dev/null 2>&1 && pacman -Qo "$app" >/dev/null 2>&1; then
    echo "Your package manager already installed the app in $app. Please update it there." >&2
    exit 1
  fi
  (cd "$work" && "$1" --appimage-extract >/dev/null)
  if [ "$(id -u)" != 0 ]; then
    command -v sudo >/dev/null 2>&1 || { echo "--system needs sudo, or run this as root." >&2; exit 1; }
    echo "Administrator password needed to install into /opt."
    as_root=(sudo)
  fi
  root() { ${as_root[@]+"${as_root[@]}"} "$@"; }
  close_running
  printf '#!/bin/sh\nexec %s/NexonicDownloadManager "$@"\n' "$app" > "$work/start-app"
  printf '#!/bin/sh\nexec %s/nexonic-host "$@"\n' "$app" > "$work/start-ndm"
  sed 's|^Exec=[^ ]*|Exec=nexonic-download-manager|' "$files/nexonic-download-manager.desktop" > "$work/menu.desktop"
  # Everything belongs to root, so no other program of yours can change the app. Old files don't stay behind.
  root rm -rf "$app.new"
  root cp -R "$files/usr/lib/nexonic-download-manager" "$app.new"
  root chown -R root:root "$app.new"
  root chmod -R u=rwX,go=rX "$app.new"
  root rm -rf "$app"
  root mv "$app.new" "$app"
  root install -m 755 "$work/start-app" /usr/bin/nexonic-download-manager
  root install -m 755 "$work/start-ndm" /usr/bin/ndm
  root install -D -m 644 "$work/menu.desktop" /usr/share/applications/nexonic-download-manager.desktop
  for size in 16 24 32 48 64 128 256 512; do
    root install -D -m 644 "$files/$icons/${size}x${size}/apps/nexonic-download-manager.png" "/$icons/${size}x${size}/apps/nexonic-download-manager.png"
  done
  root update-desktop-database /usr/share/applications >/dev/null 2>&1 || true
  root gtk-update-icon-cache -f "/$icons" >/dev/null 2>&1 || true
  echo "Installed $APP_NAME in $app. Run this again to update."
  open_linux /usr/bin/nexonic-download-manager
}

if [ "$OS" = "Linux" ]; then
  install_linux
  exit 0
fi

# --- Mac ---
echo "Downloading the latest version…"
src=""
# Newer releases include a plain zip of the app; older ones only the disk image.
if curl -fsIL -o /dev/null "$ZIP_URL" && curl -fL --progress-bar -o "$work/app.zip" "$ZIP_URL"; then
  verify "$work/app.zip" "NexonicDownloadManager-Mac.zip"
  mkdir -p "$work/zip"
  ditto -x -k "$work/app.zip" "$work/zip"
  src="$work/zip/$APP_NAME.app"
else
  curl -fL --progress-bar -o "$work/app.dmg" "$DMG_URL"
  verify "$work/app.dmg" "NexonicDownloadManager-Mac.dmg"
  mkdir -p "$mnt"
  # The disk image asks to accept the Terms of Use (confirmed above); its text goes to the log, not the screen.
  if ! hdiutil attach "$work/app.dmg" -nobrowse -noautoopen -quiet -mountpoint "$mnt" < <(yes) >"$work/attach.log" 2>&1; then
    echo "Could not open the downloaded disk image. Please try again." >&2
    exit 1
  fi
  src="$mnt/$APP_NAME.app"
fi

if [ ! -d "$src" ]; then
  echo "The download did not contain the app. Please try again later." >&2
  exit 1
fi

if pgrep -xq "NexonicDownloadManager"; then
  echo "Closing the running copy…"
  osascript -e "tell application \"$APP_NAME\" to quit" >/dev/null 2>&1 || true
  # Wait until it has really quit, so the new version (not the old one still in memory) opens afterwards.
  for _ in $(seq 1 20); do pgrep -xq "NexonicDownloadManager" || break; sleep 0.5; done
  pkill -x "NexonicDownloadManager" 2>/dev/null || true
  sleep 1
fi

# The release is not signed by Apple yet, so macOS would refuse to open it; the "downloaded from the internet" mark is
# removed only from this copy, and only after its checksum matched above.
target="$DEST/$APP_NAME.app"
if [ ! -w "$DEST" ]; then
  echo "Administrator password needed to copy the app into $DEST."
  sudo rm -rf "$target"
  sudo ditto "$src" "$target"
  sudo xattr -dr com.apple.quarantine "$target" 2>/dev/null || true
else
  rm -rf "$target"
  ditto "$src" "$target"
  xattr -dr com.apple.quarantine "$target" 2>/dev/null || true
fi

version="$(defaults read "$target/Contents/Info" CFBundleShortVersionString 2>/dev/null || echo "")"
echo "Installed $APP_NAME ${version} in $DEST."
echo "Browser extensions: open the app, then Settings > Browsers & Command Line."
[ "$LAUNCH" = 0 ] || open "$target"
