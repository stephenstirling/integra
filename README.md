# Integra

Integra is a small Windows app that installs, opens and updates the Stirling suite from one place:

| App | What it is |
|---|---|
| **Ocula** | Fast, private photo browser |
| **Capta** | HDR screen capture |
| **Porta** | System search and launcher |
| **Scripta** | Documents and PDF |

- **No account.** No sign-in, no profile, no telemetry.
- **GitHub Releases is the only source.** Integra installs and updates each app from the latest release of its repository (`stephenstirling/ocula`, `capta`, `porta`, `scripta`). Nothing else is ever downloaded.
- **Windows 10 (1809+) and Windows 11, x64 only.** WinUI 3, .NET 8.

## Privacy

Integra contacts GitHub only when it checks for new releases (every time it starts, again every 12 or 24 hours while it stays open, and when you press **Check now**) and when it downloads an app you chose to install or update. The only identifying thing sent is the request header `Integra/0.1 (+https://github.com/stephenstirling/integra)`. Downloads are accepted only from `github.com` addresses and are checked against the SHA-256 checksum GitHub publishes for the file when there is one.

Integra's own settings and its list of installed apps live in `%LOCALAPPDATA%\Integra`. Removing an app never touches that app's own data.

## What a release needs to contain

Integra picks the best 64-bit file from an app's latest GitHub release, in this order:

1. `.msixbundle` / `.msix` / `.appx`: installed for the current user (`Add-AppxPackage`). The package must be signed with a certificate Windows trusts. A Microsoft Store package can't be installed this way.
2. `.zip`: a portable build, unpacked to `%LOCALAPPDATA%\Integra\Apps\<app>\<version>` (must contain the app's `.exe`).
3. `.msi` / `.exe`: the app's own setup runs and you click through it. Integra remembers the version but can't open or silently update these.

Files for ARM64 or x86 are ignored. If a repository has no release yet, or is private, Integra shows "No release published yet".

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

Release: push a tag such as `v0.1.0`; the *Release* workflow builds `Integra-<version>-win-x64.zip` and attaches it to a GitHub release.

## Icons

`src/Integra/Assets/Apps/` holds each app's own mark, taken from its repository (Ocula's `Assets/`, Capta's `design/icons/Capta.ico`, Porta's `src/Porta/Assets/Porta.ico`, Scripta's new logo (branch `new-scripta-logo`, `logo512.png`)), as a 256 px `*.png` plus a 48 px `*-48.png` for list rows. `integra.png` and `integra.ico` are Integra's own mark: four tiles in the four apps' colours. If an app changes its icon, replace its file here and keep the name.

## Licence

Source-available under the PolyForm Strict License 1.0.0, the same as Ocula. See [LICENSE](LICENSE). © 2026 Stephen Stirling.
