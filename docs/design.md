# Integra: v1 design

Fluent / WinUI 3, Mica backdrop, follows the system theme by default. There is **no Account tab, no avatar and no sign-in**.

## Shell

```
┌────────────────────────────────────────────────────────────────────────────┐
│ [icon] Integra   Apps   Updates ①        [sun ⏽ moon]   ⚙ Settings     │
├────────────────────────────────────────────────────────────────────────────┤
│                                  page                                      │
└────────────────────────────────────────────────────────────────────────────┘
① a badge shows how many apps have an update
```

- Header: Integra icon + wordmark, **Apps**, **Updates**, spacer, light/dark switch (sun and moon icon), **Settings**.
- The toggle shows the theme in effect. Clicking it saves an explicit Light or Dark. Settings > Theme can return it to *System*.

## Apps page (list + detail)

```
┌─────────────────────────────┬──────────────────────────────────────────────┐
│ [●] Capta            [Open] │  [large icon]  Capta                          │
│     HDR screen capture      │                HDR screen capture             │
│     (Installed)             │                (Update available)             │
│ [●] Porta         [Update]  │                                              │
│     System search and…      │  Installed version   v1.1.0                   │
│     (Update available)      │  Latest version      v1.2.0   Release notes   │
│ [●] Arca          [Install] │  Path                C:\Users\…\Apps\capta\…  │
│ [●] Scripta       [Install] │                                              │
│                             │  [ Open ] [ Update ] [ Uninstall ]            │
└─────────────────────────────┴──────────────────────────────────────────────┘
```

Statuses: **Not installed**, **Installed**, **Update available**, **Working…** (with progress), **Error** (with the reason in an InfoBar under the details).

The list-row button is Install, Update, or Open depending on state. The detail panel has all three actions.

## Third-party apps

Open-source apps from other publishers live in the same catalog with `"source": "thirdParty"` (see [third-party-apps.md](third-party-apps.md)). The delimitation is deliberate and repeated at every point where one could be mistaken for a suite app:

- Apps page: a separate group heading, a **Third party** badge on the row, a warning bar at the top of the details (publisher, licence, repository, "not reviewed or supported by Integra").
- Install: starts straight away; the third-party notice stays on the detail page.
- Updates page: "Third-party app by <publisher>" under the name.
- Never part of automatic updates, even when that setting is on.
- Settings > Show third-party apps (default on) hides the group and stops checking those repositories.
- Their icon is Integra's neutral placeholder, never the publisher's artwork.

Mockups (static images, not screenshots): [light](mockups/apps-third-party-light.png), [dark](mockups/apps-third-party-dark.png), [install confirmation](mockups/third-party-install-confirm.png).

## Updates page

Only apps with a release newer than the installed version, each with an Update button. Header buttons: **Update all** and **Check now**, plus the last-checked time. A warning bar appears if GitHub couldn't be reached for some apps.

## Settings

- Theme: System / Light / Dark.
- Automatically keep apps up to date (default **off**). Check interval 12 h or 24 h.
- Start with Windows (default **off**) and Start minimized (default **off**, only affects the Windows startup launch).
- Privacy blurb. About (version, link to the repository).

## Installation history

The Updates page lists the current installation version/date and up to three retained previous signed portable versions. Rollback verifies the saved publisher signature again before switching. Non-portable or unsigned releases are visible as current installs but are not eligible for rollback. User data is outside version folders and is never removed by rollback or update.

The Windows startup option writes one value under the current user's HKCU\Software\Microsoft\Windows\CurrentVersion\Run; it requires no elevation and is removed when the option is turned off.

## Behaviour notes

- Checks run at every launch (latest versions are not saved between runs), then every interval while Integra is open.
- Installs and removals run one at a time.
- A running app is never replaced: Integra asks you to close it first.
- Failures never close the window; the affected app shows an Error with a plain-language reason.

## Code map

| Path | Role |
|---|---|
| `Assets/catalog.json` | The four apps (id, name, description, GitHub owner/repo, order, icon) |
| `Services/GitHubReleaseClient.cs` | The only network code: latest release lookup and download (GitHub hosts only, checksum check) |
| `Services/InstallerService.cs` | Picks the release file, installs MSIX / portable zip / setup, opens, uninstalls |
| `Services/ReleaseManifest.cs`, `Models/AppManifest.cs` | Reads and checks a release's `integra-app.json`; picks the file; both checksums |
| `Services/SignatureVerifier.cs` | Checks an exe's signature is intact and made by the expected certificate |
| `Services/AppStopper.cs` | Closes a running app with its `stopCommand` and waits for it to go |
| `Services/AppCommand.cs`, `AppRegistration.cs`, `AppUninstallCleanup.cs` | Run an app's own `registerCommand` or uninstall command: plain switches, a time limit, never as administrator |
| `Services/SettingsService.cs` | Settings and the installed-apps list, as JSON in `%LOCALAPPDATA%\Integra` |
| `ViewModels/AppItem.cs`, `SuiteManager.cs` | State the pages bind to; check, install, update, uninstall |
| `Pages/` | Apps, Updates, Settings |
