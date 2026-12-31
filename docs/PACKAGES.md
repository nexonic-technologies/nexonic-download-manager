# Package managers

The files for winget, Scoop, Homebrew and the AUR are made from each published release by
`scripts/package-manifests.py <version>`, with the SHA-256 checksums GitHub lists for the release files.

| Package manager | File in this repository | How people install | Status |
|---|---|---|---|
| **Scoop** (Windows) | `bucket/nexonic-download-manager.json` | `scoop bucket add nexonic https://github.com/nexonic-technologies/nexonic-download-manager` then `scoop install nexonic-download-manager` | works from this repository |
| **winget** (Windows) | `packaging/winget/` | `winget install NexonicTechnologies.NexonicDownloadManager` | in [Microsoft's catalogue](https://github.com/microsoft/winget-pkgs/tree/master/manifests/n/NexonicTechnologies/NexonicDownloadManager) since 0.45.1; sent with every release |
| **Homebrew** (Mac) | `Casks/nexonic-download-manager.rb` | `brew tap nexonic-technologies/nexonic https://github.com/nexonic-technologies/nexonic-download-manager` then `brew install --cask nexonic-download-manager` | works from this repository (it is its own tap) |
| **AUR** (Arch Linux) | `packaging/aur/nexonic-download-manager-bin/` | `yay -S nexonic-download-manager-bin` | on the [AUR](https://aur.archlinux.org/packages/nexonic-download-manager-bin), started by [9M2PJU](https://github.com/9M2PJU); sent with every release once the key below is set |

All of them add the `ndm` command. Scoop installs the portable version (updates come through `scoop update`); winget
installs with the regular setup; Homebrew installs the .dmg's app into Applications; the AUR
package puts the AppImage's contents into `/opt`, so it runs without FUSE.

Without a package manager, one line installs or updates the app; see [Install](../README.md#install).

## For a new release

1. Publish the release (its files and `latest.json` must be on GitHub).
2. Run `python3 scripts/package-manifests.py <version>` and commit the changed files in a pull request.
3. winget: the `Winget` workflow opens the pull request to microsoft/winget-pkgs
   by itself after Release verification publishes the release (it needs the secret `WINGET_TOKEN`, a classic token with the `public_repo`
   scope, and a fork of microsoft/winget-pkgs under the owner's account). A person at Microsoft approves it there. The first version was
   [pull request 470114](https://github.com/microsoft/winget-pkgs/pull/470114).
   Homebrew and Scoop read their files straight from this repository, so merging the package-manifest pull request updates them. The verification run warns if these files still need refreshing.

4. AUR: the `AUR` workflow sends the new `PKGBUILD` and `.SRCINFO` after Release verification publishes the release. It
   needs the secret `AUR_SSH_PRIVATE_KEY`, whose public key belongs to an AUR account that maintains or co-maintains the
   package. Without the secret it does nothing.

Microsoft reviews every winget pull request; Scoop and Homebrew change only when the files here change.

On Mac the app is not notarized by Apple yet, so macOS asks once before opening it after a Homebrew install, the same as
with the .dmg (System Settings → Privacy & Security → Open Anyway).
