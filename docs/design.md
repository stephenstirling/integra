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
- The title bar has the window's own dark or light background; Windows draws its three buttons (Snap layouts included). High contrast keeps Windows' colors.
- The toggle shows the theme in effect. Clicking it saves an explicit Light or Dark. Settings > Appearance > Mode can return it to *Follow Windows*.
- Accent color: Integra's blue `#3B6FE0` (default) or the Windows accent, each made readable in dark and light (`AccentPalette`). Green, amber and red only ever mean a status.
- Every button that can be disabled sits in a `Shell/Why` frame that says why by mouse, keyboard and screen reader (`ButtonReasons`).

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

The list-row button is Install, Update, or Open depending on state.

Details panel, top to bottom: header; one row of buttons, with "…" for those that don't fit; facts (installed and latest version, publisher, who handles updates, installed on, last updated, path with Copy path); what's new; this app's recent activity. A fact Integra doesn't know is left out, label included. "Installed on" is kept through updates since 0.6.0; for older installs it comes from the activity list when it is still there.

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

Six sections with a search box (Ctrl+F): Appearance, Updates, Startup and notifications, Third-party apps, GitHub access, Help and about. In a narrow window a drop-down list replaces the menu on the left.

## Installation history

The Updates page lists the current installation version/date and up to three retained previous signed portable versions. Rollback verifies the saved publisher signature again before switching. Non-portable or unsigned releases are visible as current installs but are not eligible for rollback. User data is outside version folders and is never removed by rollback or update.

The Windows startup option writes one value under the current user's HKCU\Software\Microsoft\Windows\CurrentVersion\Run; it requires no elevation and is removed when the option is turned off.

## Behaviour notes

- Checks run at every launch (latest versions are not saved between runs), then every interval while Integra is open.
- Installs and removals run one at a time.
- A running app is never replaced (`RunningApps`), whether the update is automatic or clicked; this is checked again right before the files change. An automatic update leaves an open app for later, except a background app such as Porta that closes and comes back by itself. A click offers "Close it and update": Integra asks the app to close, never forces it, and changes nothing if it stays open.
- Opening the Updates page looks for new versions if the last check was over 15 minutes ago. It installs nothing and doesn't move the regular check.
- "Merged, not released yet" shows only with a saved GitHub token that may push to that app's repository.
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
