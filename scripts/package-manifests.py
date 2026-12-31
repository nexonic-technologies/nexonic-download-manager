#!/usr/bin/env python3
"""Writes the package-manager files for a published release, with the checksums GitHub lists for its files:
  packaging/winget/   winget manifests (to submit to microsoft/winget-pkgs)
  bucket/             Scoop bucket (scoop bucket add nexonic https://github.com/nexonic-technologies/nexonic-download-manager)
  Casks/              Homebrew cask (this repository is the tap: brew tap nexonic-technologies/nexonic <repo URL>)
  packaging/aur/      Arch Linux package (the AUR workflow sends it to aur.archlinux.org)
Usage: scripts/package-manifests.py [VERSION]   (default: the VERSION file; the release must be published)
Nothing is submitted anywhere; the files are only written into this repository for review.
"""
import json, sys, urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REPO = "nexonic-technologies/nexonic-download-manager"
VERSION = sys.argv[1] if len(sys.argv) > 1 else (ROOT / "VERSION").read_text().strip()
BASE = f"https://github.com/{REPO}/releases/download/v{VERSION}"
DESCRIPTION = ("Free, open-source download manager: up to 256 automatic connections per file, every file checked, pause and resume, queues and a scheduler, "
               "batch download, site grabber, browser extension and videos from YouTube and 1,000+ other sites.")

with urllib.request.urlopen(f"{BASE}/latest.json", timeout=60) as r:
    release = json.load(r)
sha = {a["name"]: a["digest"].split(":", 1)[1] for a in release["assets"] if a.get("digest", "").startswith("sha256:")}
for need in ("NexonicDownloadManager-Windows-Setup.exe", "NexonicDownloadManager-Windows-Portable.zip", "NexonicDownloadManager-Mac.dmg"):
    if need not in sha:
        sys.exit(f"{need} has no checksum in v{VERSION}'s latest.json")

ident = "NexonicTechnologies.NexonicDownloadManager"
# Windows on Arm files (from 0.28.0): listed when the release has them.
ARM_SETUP, ARM_ZIP = "NexonicDownloadManager-Windows-ARM64-Setup.exe", "NexonicDownloadManager-Windows-ARM64-Portable.zip"
ARM_INSTALLER = (f"  - Architecture: arm64\n    InstallerUrl: {BASE}/{ARM_SETUP}\n    InstallerSha256: {sha[ARM_SETUP].upper()}\n"
                 if ARM_SETUP in sha else "")
w = ROOT / "packaging" / "winget"
w.mkdir(parents=True, exist_ok=True)
MANIFEST = "1.28.0"  # the winget manifest format; microsoft/winget-pkgs wants its schema named in the first lines
def head(kind):
    return (f"# Created with scripts/package-manifests.py\n"
            f"# yaml-language-server: $schema=https://aka.ms/winget-manifest.{kind}.{MANIFEST}.schema.json\n\n")
(w / f"{ident}.yaml").write_text(head("version") + f"""PackageIdentifier: {ident}
PackageVersion: {VERSION}
DefaultLocale: en-US
ManifestType: version
ManifestVersion: {MANIFEST}
""")
(w / f"{ident}.installer.yaml").write_text(head("installer") + f"""PackageIdentifier: {ident}
PackageVersion: {VERSION}
InstallerType: inno
Scope: user
InstallModes:
  - interactive
  - silent
UpgradeBehavior: install
ProductCode: '{{6F1C2E4B-8B7D-4C55-9E2A-3D9B1F0A7C21}}_is1'
Commands:
  - ndm
Installers:
  - Architecture: x64
    InstallerUrl: {BASE}/NexonicDownloadManager-Windows-Setup.exe
    InstallerSha256: {sha['NexonicDownloadManager-Windows-Setup.exe'].upper()}
{ARM_INSTALLER}ManifestType: installer
ManifestVersion: {MANIFEST}
""")
(w / f"{ident}.locale.en-US.yaml").write_text(head("defaultLocale") + f"""PackageIdentifier: {ident}
PackageVersion: {VERSION}
PackageLocale: en-US
Publisher: Nexonic Technologies
PublisherUrl: https://nexonictechnologies.com
PublisherSupportUrl: https://github.com/{REPO}/issues
PrivacyUrl: https://github.com/{REPO}/blob/main/TERMS.md
PackageName: Nexonic Download Manager
PackageUrl: https://github.com/{REPO}
License: MIT OR Apache-2.0
LicenseUrl: https://github.com/{REPO}/blob/main/LICENSE
ShortDescription: Free, open-source download manager with video downloads.
Description: {json.dumps(DESCRIPTION)}
Tags:
  - download-manager
  - downloader
  - video-downloader
  - queue
  - resume
ReleaseNotesUrl: https://github.com/{REPO}/releases/tag/v{VERSION}
ManifestType: defaultLocale
ManifestVersion: {MANIFEST}
""")

bucket = ROOT / "bucket"
bucket.mkdir(exist_ok=True)
scoop = {
    "version": VERSION,
    "description": DESCRIPTION,
    "homepage": f"https://github.com/{REPO}",
    "license": "MIT OR Apache-2.0",
    "architecture": {"64bit": {
        "url": f"{BASE}/NexonicDownloadManager-Windows-Portable.zip",
        "hash": sha["NexonicDownloadManager-Windows-Portable.zip"],
    }, **({"arm64": {"url": f"{BASE}/{ARM_ZIP}", "hash": sha[ARM_ZIP]}} if ARM_ZIP in sha else {})},
    "bin": [["nexonic-host.exe", "ndm"]],
    "shortcuts": [["NexonicDownloadManager.exe", "Nexonic Download Manager"]],
    "checkver": {"github": f"https://github.com/{REPO}"},
    "autoupdate": {"architecture": {"64bit": {
        "url": f"https://github.com/{REPO}/releases/download/v$version/NexonicDownloadManager-Windows-Portable.zip",
    }, **({"arm64": {"url": f"https://github.com/{REPO}/releases/download/v$version/{ARM_ZIP}"}} if ARM_ZIP in sha else {})}},
}
(bucket / "nexonic-download-manager.json").write_text(json.dumps(scoop, indent=4) + "\n")

h = ROOT / "Casks"
h.mkdir(parents=True, exist_ok=True)
(h / "nexonic-download-manager.rb").write_text(f"""# Created with scripts/package-manifests.py
cask "nexonic-download-manager" do
  version "{VERSION}"
  sha256 "{sha['NexonicDownloadManager-Mac.dmg']}"

  url "https://github.com/{REPO}/releases/download/v#{{version}}/NexonicDownloadManager-Mac.dmg"
  name "Nexonic Download Manager"
  desc "Download manager with queues, a scheduler and video downloads"
  homepage "https://github.com/{REPO}"

  livecheck do
    url :url
    strategy :github_latest
  end

  depends_on macos: ">= :ventura"

  app "Nexonic Download Manager.app"
  binary "#{{appdir}}/Nexonic Download Manager.app/Contents/MacOS/nexonic-host", target: "ndm"

  zap trash: [
    "~/Library/Application Support/Nexonic Download Manager",
    "~/Library/Preferences/com.nexonic.downloadmanager.plist",
  ]
end
""")
# Arch Linux: the AppImage's contents in /opt, so it needs no FUSE and carries its own .NET.
AUR = "nexonic-download-manager-bin"
APPIMAGE = {a: f"NexonicDownloadManager-Linux-{a}.AppImage" for a in ("x86_64", "aarch64")}
AUR_DESC = "Download manager with many connections per file, pause and resume, queues, a scheduler, torrents and video downloads"
AUR_LISTS = {
    "arch": ["x86_64", "aarch64"],
    "license": ["MIT OR Apache-2.0"],
    "depends": ["fontconfig", "glibc", "hicolor-icon-theme", "libgcc", "libice", "libsm", "libstdc++", "libx11", "openssl", "zlib"],
    "optdepends": ["libsecret: keep passwords and cookies encrypted in the system keyring",
                   "libnotify: desktop notifications",
                   "xdg-utils: open finished files and links"],
    "provides": ["nexonic-download-manager"],
    "conflicts": ["nexonic-download-manager"],
    "options": ["!strip", "!debug"],
}
for name in APPIMAGE.values():
    if name not in sha:
        sys.exit(f"{name} has no checksum in v{VERSION}'s latest.json")
# The version is part of the saved name, so an old download is never reused for a new release.
sources = {a: f"nexonic-download-manager-{VERSION}-{a}.AppImage::{BASE}/{n}" for a, n in APPIMAGE.items()}
a = ROOT / "packaging" / "aur" / AUR
a.mkdir(parents=True, exist_ok=True)
quoted = lambda values: "(" + " ".join(f"'{v}'" for v in values) + ")"
(a / "PKGBUILD").write_text(f"""# Created with scripts/package-manifests.py
# Maintainer: Shahrukh Khalid <info@nexonictechnologies.com>
# Contributor: 9M2PJU
pkgname={AUR}
pkgver={VERSION}
pkgrel=1
pkgdesc='{AUR_DESC}'
url='https://github.com/{REPO}'
""" + "".join(f"{k}={quoted(v)}\n" for k, v in AUR_LISTS.items())
    + "".join(f"source_{x}=('{u}')\n" for x, u in sources.items())
    + "".join(f"sha256sums_{x}=('{sha[n]}')\n" for x, n in APPIMAGE.items()) + r"""
prepare() {
  chmod +x "nexonic-download-manager-$pkgver-$CARCH.AppImage"
  "./nexonic-download-manager-$pkgver-$CARCH.AppImage" --appimage-extract >/dev/null
}

package() {
  cd squashfs-root
  install -d "$pkgdir/opt" "$pkgdir/usr/bin" "$pkgdir/usr/share"
  cp -r usr/lib/nexonic-download-manager "$pkgdir/opt/"
  cp -r usr/share/icons "$pkgdir/usr/share/"
  chmod -R u=rwX,go=rX "$pkgdir/opt/nexonic-download-manager" "$pkgdir/usr/share/icons"
  printf '#!/bin/sh\nexec /opt/nexonic-download-manager/NexonicDownloadManager "$@"\n' > "$pkgdir/usr/bin/nexonic-download-manager"
  printf '#!/bin/sh\nexec /opt/nexonic-download-manager/nexonic-host "$@"\n' > "$pkgdir/usr/bin/ndm"
  chmod 755 "$pkgdir/usr/bin/nexonic-download-manager" "$pkgdir/usr/bin/ndm"
  install -Dm644 nexonic-download-manager.desktop "$pkgdir/usr/share/applications/nexonic-download-manager.desktop"
  sed -i 's|^Exec=[^ ]*|Exec=nexonic-download-manager|' "$pkgdir/usr/share/applications/nexonic-download-manager.desktop"
  install -Dm644 -t "$pkgdir/usr/share/licenses/$pkgname" usr/lib/nexonic-download-manager/LICENSE.txt usr/lib/nexonic-download-manager/LICENSE-APACHE.txt
}
""")
# The order `makepkg --printsrcinfo` uses.
info = [f"pkgbase = {AUR}", f"\tpkgdesc = {AUR_DESC}", f"\tpkgver = {VERSION}", "\tpkgrel = 1", f"\turl = https://github.com/{REPO}"]
info += [f"\t{k} = {v}" for k in ("arch", "license", "depends", "optdepends", "provides", "conflicts", "options") for v in AUR_LISTS[k]]
for x, n in APPIMAGE.items():
    info += [f"\tsource_{x} = {sources[x]}", f"\tsha256sums_{x} = {sha[n]}"]
(a / ".SRCINFO").write_text("\n".join(info) + f"\n\npkgname = {AUR}\n")
print(f"Wrote the winget, Scoop, Homebrew and AUR files for {VERSION}")
