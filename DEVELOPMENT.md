# ShellIconOverlayIdentifierSorter: developer notes

How to build, package, release and update ShellIconOverlayIdentifierSorter. For what the app does, see the [README](README.md).

## Building

Needs Windows and the .NET 10 SDK.

- Build: `dotnet build`, or open `ShellIconOverlayIdentifierSorter.sln` in Visual Studio 2022/2026.
- Run it as administrator to save changes. Without admin rights it only shows the list.

The app targets `net10.0-windows` (WPF), x64 only.

### Publishing

A release is a self-contained single exe, so no .NET install is needed:

```shell
dotnet publish ShellIconOverlayIdentifierSorter.csproj -c Release -o publish -p:Version=2.0.0
```

`publish/` then holds `ShellIconOverlayIdentifierSorter.exe` and the fallback icon folders beside it. Those come from `Icons/` and are kept out of the exe so users can add their own.

### Installer (MSI)

The installer is a WiX 5 project in `installer/`. It packs the output of `dotnet publish`, so publish first (as above), then:

```shell
dotnet build installer/Installer.wixproj -c Release -p:Version=2.0.0
```

It installs to Program Files with a Start menu shortcut. Newer versions replace older ones (major upgrade). It uses WiX 5 on purpose: that version is MS-RL licensed, while WiX 6 and later require accepting the Open Source Maintenance Fee EULA.

### Program icon

`app.ico` is drawn by a stand-alone script. To change it, edit `tools/MakeIcon.cs` and run it from the repository root:

```shell
dotnet run --file tools/MakeIcon.cs
```

It writes `app.ico` (16–256 px) and `app-preview.png` (all sizes side by side, for a look; not committed).

## Releases (GitHub Actions)

`.github/workflows/build.yml` builds the exe, zip and MSI on `windows-latest`:

- **Push to `master`:** the MSI, the zip and `latest.json` replace those on the [`latest`](https://github.com/larspehrsson/ShellIconOverlayIdentifiers/releases/tag/latest) release (version `2.0.<run number>`). The release notes list the commits since the build before.
- **Pull requests:** build only. The zip and MSI are kept as a workflow artifact.
- **Documentation and images only** (`*.md`, `*.png`, `*.gif`, `LICENSE`): no build.

No secrets are needed. Nothing is code-signed, so SmartScreen may warn the first time the app runs.

Every action is pinned to a commit, with its tag in a comment. To update one, look up the tag's commit: `gh api repos/OWNER/REPO/commits/TAG -q .sha`.

## Updates

The app checks for a newer version when it starts, and when you click **Check for updates**. It reads `latest.json` from the `latest` release:

```json
{
  "version": "2.0.3",
  "commit": "a64fb88",
  "url": ".../ShellIconOverlayIdentifierSorter-2.0.3-win-x64.zip",
  "sha256": "…",
  "msi": ".../ShellIconOverlayIdentifierSorter-2.0.3-x64.msi",
  "msi_sha256": "…"
}
```

If the version is newer and the user agrees, the app downloads the update and checks its SHA-256:

- **Installed by the MSI:** it runs the newer MSI (`msiexec /passive`), so Windows' list of installed apps stays correct, then starts the new version.
- **Unzipped copy:** it unzips the update over its own folder. The running exe is renamed to `.old`, because Windows won't overwrite a running exe, and it's deleted on the next start. Then the app restarts.

Only CI builds of `master` update themselves. The workflow passes the URL of `latest.json` as `-p:UpdateUrl=…`, which becomes the `UpdateUrl` assembly metadata. Local builds and pull request builds have none, so they never replace themselves. Because the patch number is the run number, every new build from `master` is newer than the last.

Updates aren't signed. They rely on HTTPS downloads from this repository's release, and the checksum only catches broken downloads. The release has to stay public for installed copies to reach it.

## How it works

- **Order:** Explorer uses the first ~15 entries of `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers`, in the registry's case-insensitive order. A key can't be renamed, so Save copies each key (all values and subkeys) to a new name with the right number of leading spaces, then deletes the old one. The same order is applied to the `WOW6432Node` key, which 32-bit programs use.
- **Icons:** `OverlayIconExtractor.cs` asks each handler for its icon through `IShellIconOverlayIdentifier.GetOverlayInfo`, as Explorer does. Files in `Icons/`, matched by key name, are only a fallback for handlers that report none.
- **Backups:** every delete first exports both keys to a `.reg` file in `%LOCALAPPDATA%\ShellIconOverlayIdentifierSorter\Backups`.
