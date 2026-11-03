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
│ [●] Ocula            [Open] │  [large icon]  Ocula                          │
│     Fast, private photo…    │                Fast, private photo browser    │
│     (Installed)             │                (Update available)             │
│ [●] Capta         [Install] │                                              │
│     HDR screen capture      │  Installed version   v1.1.0                   │
│     (Not installed)         │  Latest version      v1.2.0   Release notes   │
│ [●] Porta         [Update]  │  Path                C:\Users\…\Apps\ocula\…  │
│ [●] Scripta       [Install] │                                              │
│                             │  [ Open ] [ Update ] [ Uninstall ]            │
└─────────────────────────────┴──────────────────────────────────────────────┘
```

Statuses: **Not installed**, **Installed**, **Update available**, **Working…** (with progress), **Error** (with the reason in an InfoBar under the details).

The list-row button is Install, Update, or Open depending on state. The detail panel has all three actions.

## Updates page

Only apps with a release newer than the installed version, each with an Update button. Header buttons: **Update all** and **Check now**, plus the last-checked time. A warning bar appears if GitHub couldn't be reached for some apps.

## Settings

- Theme: System / Light / Dark.
- Automatically keep apps up to date (default **off**). Check interval 12 h or 24 h.
- Privacy blurb. About (version, link to the repository).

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
| `Services/SettingsService.cs` | Settings and the installed-apps list, as JSON in `%LOCALAPPDATA%\Integra` |
| `ViewModels/AppItem.cs`, `SuiteManager.cs` | State the pages bind to; check, install, update, uninstall |
| `Pages/` | Apps, Updates, Settings |
