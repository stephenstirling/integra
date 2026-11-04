# Integra

Integra is a small Windows app that installs, opens and updates the Stirling suite from one place:

| App | What it is |
|---|---|
| **Ocula** | Fast, private photo browser |
| **Capta** | HDR screen capture |
| **Porta** | System search and launcher |
| **Scripta** | Documents and PDF |
| **Arca** | Archive manager: ZIP, 7z, RAR and more |

- **No account.** No sign-in, no profile, no telemetry.
- **GitHub Releases is the only source.** Integra installs and updates each app from the latest release of its repository (`stephenstirling/ocula`, `capta`, `porta`, `scripta`, `arca`). Nothing else is ever downloaded.
- **Windows 10 (1809+) and Windows 11, x64 only.** WinUI 3, .NET 8.

## Privacy

Integra contacts GitHub only when it checks for new releases (every time it starts, again every 12 or 24 hours while it stays open, and when you press **Check now**) and when it downloads an app you chose to install or update. The only identifying thing sent is the request header `Integra/0.1 (+https://github.com/stephenstirling/integra)`. Downloads are accepted only from `github.com` addresses and are checked against the SHA-256 checksum GitHub publishes for the file when there is one. When you install an app whose release has an `integra-app.json`, Integra also downloads that file and the release's `SHA256SUMS.txt` (both tiny, also from GitHub only) to check the download.

Integra's own settings and its list of installed apps live in `%LOCALAPPDATA%\Integra`. Removing an app never touches that app's own data.

## What a release needs to contain

Integra picks the best 64-bit file from an app's latest GitHub release, in this order:

1. `.msixbundle` / `.msix` / `.appx`: installed for the current user (`Add-AppxPackage`). The package must be signed with a certificate Windows trusts. A Microsoft Store package can't be installed this way.
2. `.zip`: a portable build, unpacked to `%LOCALAPPDATA%\Integra\Apps\<app>\<version>` (must contain the app's `.exe`).
3. `.msi` / `.exe`: the app's own setup runs and you click through it. Integra remembers the version but can't open or silently update these.

Files for ARM64 or x86 are ignored. If a repository has no release yet, or is private, Integra shows "No release published yet".

### Apps that describe themselves: `integra-app.json`

A release can carry an `integra-app.json` file (Porta does; see its README, "For Integra"). When it is there, Integra
uses it instead of guessing, and checks much more before installing:

- **Which file:** the one matching `assetPattern` (a `.zip`), exactly one. The file must be for this app, this
  repository, x64, and this release's tag and version, and the PC must have at least `minWindows`.
- **Two checksums:** the zip must have the SHA-256 GitHub itself reports for it **and** the one listed in
  `checksumAsset` (`SHA256SUMS.txt`), and those two must agree. If either is missing, nothing is installed.
- **Signature:** the zip is unpacked beside its final folder first. `exe` (and a same-named `.dll`, such as
  `Porta.dll`) must carry an intact signature from the certificate named in `signerThumbprint`. Windows won't call
  that certificate trusted (it is self-made), so the thumbprint is the check. A file changed after signing, or signed
  by anyone else, is refused and the installed copy is left alone.
- **Where it goes:** always Integra's own folder. `installDir` and `dataDir` are hints; Integra never touches an app's data.
- **Closing a running app:** before an update or removal, Integra runs the app's `stopCommand` from the *installed*
  version's description (for Porta, `Porta.exe --quit`: only the app's own exe plus plain `--switches` are allowed),
  waits for exit code 0, and checks the app has really gone. If the app is still running, or the installed version
  came without a stop command (Porta v0.1.0), nothing is closed and Integra says "Close Porta first".

Releases without an `integra-app.json` are installed as described above, with only GitHub's checksum to go on.

## Using it

- **Apps**: pick an app on the left; the right side shows its version, path, and **Open / Install or Update / Uninstall**.
- **Updates**: only apps with a newer release. **Update all**, **Check now**, and the last-checked time.
- **Settings**: theme (System / Light / Dark; the header also has a light/dark switch), automatic updates (off by default; apps that need their own setup are never updated silently), and a 12 h or 24 h check interval. Automatic updates and checks happen only while Integra is open.

Integra manages the apps it installed itself. An app already installed another way (Store, own installer) isn't detected.

## Build

Requires Windows, Visual Studio 2026 (or 2022 17.8+) with the **.NET desktop** and **Windows application development** workloads, and the .NET 8 SDK.

```
dotnet build src/Integra/Integra.csproj -c Debug -p:Platform=x64
```

or open `Integra.slnx`, choose **Debug | x64** and press F5. Integra is unpackaged and self-contained, so it needs no installer and no signing.

Tests: `dotnet test tests/Integra.Tests` runs the offline tests. Set `INTEGRA_FIXTURES` (a folder of stand-in app releases) to also run the install, update and uninstall scenarios, which start and stop a real Porta, and add `INTEGRA_LIVE=1` to try the real GitHub release as well. They use a temporary data folder, never `%LOCALAPPDATA%Integra`.

Release: push a tag such as `v0.1.0`; the *Release* workflow builds `Integra-<version>-win-x64.zip` and attaches it to a GitHub release.

## Icons

`src/Integra/Assets/Apps/` holds each app's own mark, taken from its repository (Ocula's `Assets/`, Capta's `design/icons/Capta.ico`, Porta's `src/Porta/Assets/Porta.ico`, Scripta's new logo (branch `new-scripta-logo`, `logo512.png`), Arca's `src/Arca/Assets/Arca.png`), as a 256 px `*.png` plus a 48 px `*-48.png` for list rows. `integra.png` and `integra.ico` are Integra's own mark: four tiles in the four apps' colours. If an app changes its icon, replace its file here and keep the name.

## Licence

Source-available under the PolyForm Strict License 1.0.0, the same as Ocula. See [LICENSE](LICENSE). © 2026 Stephen Stirling.
