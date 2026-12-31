# Integra

Integra is a small Windows app that installs, opens and updates the Stirling suite from one place:

| App | What it is |
|---|---|
| **Capta** | HDR screen capture |
| **Porta** | System search and launcher |
| **Scripta** | Documents and PDF |
| **Arca** | Archive manager: ZIP, 7z, RAR and more |

- **No account.** No sign-in, no profile, no telemetry.
- **GitHub Releases is the only source.** Integra installs and updates each app from the latest release of its repository (`stephenstirling/capta`, `porta`, `scripta`, `arca`). Integra also checks its own GitHub Releases for a newer version and can download and install that update.
- **Windows 10 (1809+) and Windows 11, x64 only.** WinUI 3, .NET 10.

## Download

Get the latest from the [Releases page](https://github.com/stephenstirling/integra/releases/latest). Windows 10 (1809) or 11, 64-bit. Nothing else needs installing. Two choices:

- **Installer:** `Integra-<version>-win-x64-setup.exe`. Run it; it installs for you only (no administrator needed).
- **Zip:** `Integra-<version>-win-x64.zip`. Unzip it (right-click > Extract All) and run **Integra.exe**.

If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**.

**About that warning.** Integra is free and signed with a certificate I made myself, not a paid one, so Microsoft SmartScreen
doesn't know it yet and **will still warn** you, even though the file is signed. The signature proves the download wasn't
changed after I built it; it does not make Windows trust it. **Don't install my certificate or mark it as trusted**; you
don't need to, and nothing in Integra asks you to.

**Check your download** (optional):

- **Checksum.** In PowerShell, in the folder you downloaded to, run
  `Get-FileHash .\Integra-<version>-win-x64.zip -Algorithm SHA256` (or the `-setup.exe`) and compare it with the matching
  line in **SHA256SUMS.txt** from the same release page.
- **Built by this repository.** With the [GitHub CLI](https://cli.github.com/), run
  `gh attestation verify .\Integra-<version>-win-x64.zip -R stephenstirling/integra`.
- **Signature.** Right-click `Integra.exe` (or the installer) > Properties > Digital Signatures > Details > View Certificate >
  Details > Thumbprint. The certificate is named **Integra** (Stephen Stirling) and its thumbprint is:

  `2CB5396B04F94B7A17477E1E1525E81C8132AAAE`

  Windows will say the certificate isn't trusted. That's expected. The public certificate (**Integra-signing.cer**) is on
  each release, only so you can compare it.

**Uninstall.** Installed with the installer: remove Integra in Windows *Settings > Apps*; it closes Integra
and removes its start-at-sign-in entry for you. Used the zip: turn off *Start with Windows* in Settings, quit Integra from
the tray icon and delete the folder. Apps Integra installed for you, and their data, stay where they are (remove them from Integra first
if you want them gone). Settings are in `%LocalAppData%\Integra`.

## Privacy

Integra contacts GitHub when it checks for new releases of the listed apps (every time it starts, again every 12 or 24 hours while it stays open, and when you press **Check now**) and checks its own latest stable release at startup. It contacts GitHub again when you choose to download an app or install an Integra update. The only identifying thing sent is the request header `Integra/<version> (+https://github.com/stephenstirling/integra)`. Downloads are accepted only from `github.com` addresses and are checked against the SHA-256 digest GitHub publishes for the file. Integra's own update is offered only when the release includes the expected x64 setup installer and GitHub provides its digest; the installer is verified before it is launched. When you install an app whose release has an `integra-app.json`, Integra also downloads that file and the release's `SHA256SUMS.txt` (both tiny, also from GitHub only) to check the download.

Integra's own settings and its list of installed apps live in `%LOCALAPPDATA%\Integra`. Removing an app never touches that app's own data.

## Third-party apps

Integra can also install and update open-source apps made by other people. They are kept apart from the four suite apps:

- listed under their own heading, **Third-party apps**, each with a **Third party** badge and "Third-party app by <publisher>" wherever it appears (list, details, Updates);
- the details page names the publisher, the licence and the exact GitHub repository the files come from, and says Integra doesn't review or support the app;
- the first install asks you to confirm, with the download size;
- updated automatically only when automatic updates are on and the app has a silent install (an app that needs its own setup wizard waits for you to press Update), and never while it is running;
- can be hidden entirely in **Settings > Show third-party apps**, which also stops Integra checking their repositories.

They follow the same rules as the suite: GitHub Releases only, GitHub-host downloads only, checksum checked when GitHub publishes one, no account, no telemetry. Integra isn't affiliated with these projects and ships no code from them.

Currently listed: **ArtCraft** by Storytold (MIT or Apache-2.0, `storytold/artcraft`). See [docs/third-party-apps.md](docs/third-party-apps.md) for how an app is added.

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
- **Pointing Windows at the new version:** each version of a zip app has its own folder, so "Open with", right-click menus
  and sign-in entries keep naming the old one until the app writes them again. An app can name an optional
  `registerCommand` (Arca: `Arca.exe --register`); Integra runs it after installing, updating or going back to that
  version. The same rules hold as for `stopCommand`, with at least one switch. It must open no window and exit by itself:
  after 20 seconds Integra ends it. It never runs as administrator, and the install stands even if it fails.

Releases without an `integra-app.json` are installed as described above, with only GitHub's checksum to go on.

## Using it

- **Apps**: pick an app on the left; the right side shows its version, path, and **Open / Install or Update / Uninstall**.
- **Updates**: only apps with a newer release. Each update shows its release notes and links to the original GitHub release. **Later (7 days)** temporarily defers that exact release; **Skip version** hides that exact release until a newer version appears; **Keep this version** (also on the app's page) leaves the app on the version it has, with no automatic updates or reminders, until you choose **Allow updates**. You can still update a kept app by hand. Deferred, skipped and kept updates remain visible in their own section (**Updates set aside**) and can be restored at any time. **Update all**, **Check now**, and the last-checked time are also available. **Copy diagnostics** copies a support report with app versions, release-check status and basic installation checks. It deliberately excludes access tokens, local paths, usernames and machine identifiers. Integra checks its own latest stable GitHub release at startup and shows a **Download and install** banner when a newer version is available. The installer is verified, installs over the folder Integra is currently running from, and Integra exits first so Windows can replace its files.
- **Settings**: theme (System / Light / Dark; the header also has a light/dark switch), automatic updates for Integra itself (on by default; it waits for running installs to finish and backs off after a failure) and for your apps (on by default, including third-party apps with a silent install; a running app is skipped until you close it, except background apps such as Porta, which Integra closes with their own stop command and starts again, and apps that need their own setup are never updated silently), a 12 h or 24 h check interval, and Windows startup options. **Start Integra with Windows** registers a per-user logon entry; **Start minimized** applies only to that automatic launch and minimizes the window to the taskbar. Both are off by default.
- **Installation history and rollback**: the Updates page shows the current installed version and install date, plus up to three retained previous signed portable versions. Rollback rechecks the saved publisher signature before switching versions. Only signed portable releases are eligible; other installation types are shown in history but cannot be rolled back by Integra. Retained app version folders live under %LOCALAPPDATA%/Integra/Apps; app data remains outside them and is not deleted by updates or rollback.
- **Merged, not released yet** (Updates page): for Stephen Stirling's own apps, how many changes are merged on main since the newest release (one small GitHub request per app at each check). Each app's `nightly-release.yml` workflow releases them overnight; **Release now** starts it straight away when the saved token has *Actions: Read and write*, and otherwise opens the workflow's page on GitHub to click **Run workflow** there. Integra looks for the new release about 12 and 25 minutes later and, with automatic updates on, installs it.
- **When automatic updates run**: Settings > Updates can limit them to certain hours (for example 1 AM until 6 AM, overnight windows work) and, on by default, hold them while the connection is metered (a phone hotspot, or a network set as metered in Windows). Integra's own automatic update follows the same rule. Checking still happens at any time, and updates you start yourself are never held. The Updates page says why updates are waiting.
- **Add from winget**: the Apps page's **Add from winget…** searches Windows' package catalog (winget) and adds any package to the list as a third-party app, with its name, publisher, homepage and licence from winget. Integra installs, updates and removes it through winget, finds a copy that's already installed, and never updates it by itself. **Remove from list** takes it off again (the app stays installed). Added apps are kept in settings.json.
- **When checks fail**: a banner on every page says why in plain words: the PC can't look up github.com (no internet, or the router's address lookup is down), GitHub can't be reached, GitHub's limit for this connection is used up (with the time it resets, and a token suggestion when none is saved), or the saved token was refused. Integra tries again by itself (at the reset time, or in 15 minutes); **Try again** does it now. The tray tip says so too, and a notification says so once if checks have been failing for a day. This covers Integra's check for its own updates as well.
- **Recent activity** (Updates page): what Integra installed, updated, repaired, rolled back or removed, whether automatically, and why anything failed; also apps that updated themselves and Vencord being dropped by a Discord update. Kept in `%LOCALAPPDATA%\Integra\activity.json` (newest 500), never sent anywhere; **Clear** empties it. **Copy diagnostics** includes the last 20 entries without failure reasons.
- **Notification area**: closing the window leaves Integra's icon by the clock, so checks and automatic updates keep going. Click it to bring the window back; right-click for **Check for updates now**, **Install updates**, **Repair** (when Discord dropped Vencord) and **Exit Integra**. Starting Integra again, or a start at sign-in, reaches the copy already running. Settings > Windows startup can switch this off.
- **Notifications**: Windows notifications say when an update needs you (automatic updates off, or an app Integra won't update unattended), what automatic updates did or why one failed, and when an app needs repair. Each is said once; their buttons update, repair or open Integra. Settings can switch them off.
- **Uninstall safety**: Integra removes only files it installed. If it merely detected an app installed elsewhere, the action is labelled **Manage in Windows** and opens Windows Settings instead of pretending Integra can uninstall it. Before removing Porta (0.5.7 or newer) Integra runs `Porta.exe --uninstall-cleanup`, so Porta takes its own sign-in task and startup entry with it, and before removing Arca (0.2.0 or newer) `Arca.exe --unregister`, for its "Open with" and File Explorer entries. These run under the same rules as `registerCommand`.

Integra manages the apps it installed itself. An app already installed another way (Store, own installer) isn't detected.

## Build

Requires Windows, Visual Studio 2026 with the **.NET desktop** and **Windows application development** workloads, and the .NET 10 SDK.

```
dotnet build src/Integra/Integra.csproj -c Debug -p:Platform=x64
```

or open `Integra.slnx`, choose **Debug | x64** and press F5. Integra is unpackaged and self-contained, so a local build needs no installer and no signing.

Tests: `dotnet test tests/Integra.Tests` runs the offline tests. Set `INTEGRA_FIXTURES` (a folder of stand-in app releases) to also run the install, update and uninstall scenarios, which start and stop a real Porta, and add `INTEGRA_LIVE=1` to try the real GitHub release as well. They use a temporary data folder, never `%LOCALAPPDATA%Integra`.

Release: push a tag such as `v0.2.0` (from `main`); the *Release* workflow builds a self-contained win-x64 zip and a setup installer, signs `Integra.exe`, `Integra.dll` and the installer with the self-made certificate (secrets `INTEGRA_SIGNING_PFX_BASE64` and `INTEGRA_SIGNING_PFX_PASSWORD`), adds `SHA256SUMS.txt`, the public `.cer` and a build attestation, and publishes the release with notes made from the commit titles. A tag named `dryrun-<anything>` does the same without publishing; the files are kept for a week as a workflow artifact. `tools/New-SigningCert.ps1` makes the certificate (run once). Never push a release tag until the README shows the certificate's thumbprint.

## Icons

`src/Integra/Assets/Apps/` holds each app's own mark, taken from its repository (Capta's `design/icons/Capta.ico`, Porta's `src/Porta/Assets/Porta.ico`, Scripta's new logo (branch `new-scripta-logo`, `logo512.png`), Arca's `src/Arca/Assets/Arca.png`), as a 256 px `*.png` plus a 48 px `*-48.png` for list rows. `integra.png` and `integra.ico` are Integra's own mark: four tiles in the four apps' colours. If an app changes its icon, replace its file here and keep the name.

## Licence

MIT. See [LICENSE](LICENSE). © 2026 Stephen Stirling.
