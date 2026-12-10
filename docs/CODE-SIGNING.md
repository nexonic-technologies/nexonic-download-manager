# Code signing policy

Nexonic Download Manager is free and open source (MIT OR Apache-2.0). This page explains how its release files are
built and signed.

## Windows

Free code signing for Windows is provided by [SignPath.io](https://about.signpath.io/), certificate by
[SignPath Foundation](https://signpath.org/).

> Status: the project was accepted into the SignPath Foundation program (December 2026). Signing is set up with the
> test certificate; release files stay unsigned until the release certificate is issued and switched on. Until then
> Windows SmartScreen may show "Windows protected your PC" (click **More info → Run anyway**). Every file can be
> checked against the SHA-256 published with its release (see [VERIFY.md](VERIFY.md)).

Signed files: `NexonicDownloadManager-Windows-Setup.exe` and `NexonicDownloadManager-Windows-ARM64-Setup.exe`, and
the program files inside the installers and the portable zips that are built from this repository
(`NexonicDownloadManager.exe`, `NexonicDownloadManager.dll`, `nexonic-host.exe`, `nexonic-host.dll`, `Nexonic.Core.dll`
and `nexonic_torrent.dll`). Third-party tools shipped with the app (FFmpeg, the video engine, QuickJS) and the .NET
runtime are included as published by their own projects and are not signed by this project.

### How signing works

1. The release workflow builds the app folder on a GitHub-hosted runner (`windows/build.ps1 -Stage app`).
2. The program files listed above go to SignPath ([`.github/actions/signpath`](../.github/actions/signpath/action.yml),
   artifact configuration [`app-files`](../.github/signpath/app-files.xml)). The signed copies replace them.
3. The portable zip and the installer are packed from the signed files (`windows/build.ps1 -Stage package`), and the
   installer is signed the same way (artifact configuration [`installer`](../.github/signpath/installer.xml)).
4. Release signing waits until an approver confirms the request in SignPath.

Signing runs when the repository variable `SIGNPATH_SIGNING_POLICY` is set (`test-signing` or `release-signing`) and
uses the SignPath CI user's API token from the repository secret `SIGNPATH_API_TOKEN`. Without the variable, releases
are built unsigned as before. The **Windows signing test** workflow (run by hand) builds and signs the x64 installer
without making a release.

## How releases are built

- Every release is built from this repository's source code by GitHub Actions
  ([`.github/workflows/release.yml`](../.github/workflows/release.yml)), started by a version tag. Nothing is built
  or signed on a personal computer.
- The build scripts and workflow files are part of the source code and are reviewed like any other change.
- Every release file is published with its SHA-256 checksum.
- Each signing request is approved by hand by an approver (below) before anything is signed.

## Team roles

| Role | Members |
|---|---|
| Committers and reviewers | [Nexonic Technologies](https://github.com/nexonic-technologies) |
| Approvers | [Nexonic Technologies](https://github.com/nexonic-technologies) |

Changes from other contributors are reviewed by a reviewer before they are merged. All team members use multi-factor
authentication for GitHub and SignPath.

## Privacy policy

This program will not transfer any information to other networked systems unless specifically requested by the user
or the person installing or operating it. In detail, it connects only to:

- the addresses you choose to download from (including, for torrents you add, their trackers and peers);
- GitHub, when it checks for a new version of the app (when the app opens and once a day, unless you turn this off in
  Settings, or when you choose Check for Updates);
- GitHub, to download and update its video engine;
- your own browser, through the browser extension, on the same computer only.

There is no account, no analytics and no tracking. The optional local API is off by default and listens only on this
computer (127.0.0.1), with a key you create.
