# Third-party apps in Integra

Integra's catalog (`src/Integra/Assets/catalog.json`) can list open-source apps that are not part of the suite. Add an entry with these extra fields:

```json
{
  "id": "artcraft",
  "name": "ArtCraft",
  "description": "Crafting engine for artists, designers and filmmakers",
  "owner": "storytold",
  "repo": "artcraft",
  "order": 101,
  "icon": "ms-appx:///Assets/Apps/thirdparty.png",
  "source": "thirdParty",
  "publisher": "Storytold",
  "license": "MIT or Apache-2.0",
  "tagPrefix": "artcraft-v",
  "preferExtension": ".exe"
}
```

| Field | Meaning |
|---|---|
| `source` | `"thirdParty"` turns on the labelling and the no-automatic-updates rule. Omit it (or use `"suite"`) for the four suite apps. |
| `publisher` | Who makes the app. Shown to the person before they install. |
| `license` | The licence as the project states it. |
| `tagPrefix` | For repositories whose tags aren't plain versions or that publish several products. Only releases whose tag starts with this text count, and the rest of the tag is the version (`artcraft-v0.32.0` is version 0.32.0). |
| `preferExtension` | When a release offers both `.exe` and `.msi`, which to prefer. |

## What qualifies

- Open source, with the licence stated by the project.
- Public GitHub repository with published (non-draft, non-prerelease) releases that attach a 64-bit Windows file: `.msixbundle`, `.msix`, `.zip` with the app's exe, `.msi` or `.exe`.
- Downloads come only from GitHub hosts, exactly as for the suite apps.

## Rules

- Keep the publisher's name and licence accurate. Check them on the project's repository, not from memory.
- Use the neutral `thirdparty.png` icon unless the publisher's licence and brand rules clearly allow their artwork.
- Don't describe a third-party app as endorsed, reviewed or supported by Integra.

## Apps that aren't on GitHub (VLC)

VLC's Windows player has no GitHub releases (github.com/videolan/vlc is a code mirror), so the catalog entry uses
`"provider": "videolan"`. Integra then reads the newest 64-bit installer from `get.videolan.org/vlc/last/win64/`
and the SHA-256 published beside it. The file may be served from a mirror, so Integra refuses to download it unless that
checksum is present and matches. The first request must go to a VideoLAN host; mirrors are reached only by redirect.
VLC is installed with its own setup program (Windows asks for permission), so Integra can't update it silently.

## Private repositories

Suite apps whose GitHub repository is private can be installed and updated once an access token
is saved in Settings. Use a fine-grained token limited to the repositories you need with Contents: Read-only.
It is stored encrypted for the current Windows account (DPAPI), sent only to api.github.com, and never used for
third-party or VideoLAN downloads. Files are fetched through GitHub's API; the signed address GitHub redirects to is
followed without the token.

## winget and Steam

A catalog entry can name a `wingetId`. When winget is available Integra asks it for the newest version
(`winget show --exact`) and installs, updates and removes the app through it, silently and with winget's own checks
against the community manifest. GitHub or VideoLAN is only the fallback. Entries with `"provider": "winget"` (Steam,
`Valve.Steam`) have no other source. Closed-source apps are allowed as third-party apps; the licence line says so.
`"selfUpdates": true` (Steam) means the app updates itself, so Integra never offers an update for it.

Integra watches Windows' installed-programs list while it runs, and reads it again at every start. An app that updated
itself (Discord, Chrome, Epic), or that someone updated by hand, shows the version Windows now lists, so Integra doesn't
show a stale version or offer an update the app already took; a self-updating app's program file is followed to its new
folder too. Steam is the exception: its client updates don't change what Windows lists, so the version Integra shows for
Steam is its setup's, labelled "updates itself".
Winget's output is read in English; if it can't be parsed Integra falls back instead of guessing.

## Install several, silent installs, Epic, Discord and Vencord

"Install several…" on the Apps page lists what is missing or outdated; the selected apps install one after another.
Silent where possible: winget, packages (.msix), zips, tools, `.msi` (`/qn`) and setup programs whose catalog entry has
`silentArgs` (ArtCraft: NSIS `/S`). Anything else shows its own setup window, and the dialog says which. Windows may
still ask for permission for apps that need administrator rights.

Epic Games Launcher (`EpicGames.EpicGamesLauncher`) and Discord (`Discord.Discord`) are winget-only apps that update
themselves. Vencord is a `tool` entry: Integra downloads `VencordInstallerCli.exe` from the Vencord/Installer release,
keeps it in `%LOCALAPPDATA%\Integra\Tools\vencord`, runs `-install -branch auto`, and offers Repair
(`-repair -branch auto`) and Uninstall (`-uninstall -branch auto`). It refuses to run when Discord isn't installed.
Repair uses a newer Vencord installer when one has been released. Vencord's installer can report success without
changing anything (when it can't download Vencord), so Integra checks the result on disk: `appliedFile` must exist in the
newest `appliedIn` folder.

Discord's own updates install into a new `app-*` folder without Vencord. Integra notices (the newest folder lacks
`resources\_app.asar`) and shows Vencord as **Needs repair**; Repair closes and reopens Discord. Open starts Discord through
its `launchPath` (`Update.exe --processStart Discord.exe`), as its Start menu shortcut does, rather than an `app-*` folder
an update may have left behind.
Modifying the Discord app is against Discord's Terms of Service, which the app's notice says before installing.

## Apps you add from winget

**Add from winget…** runs `winget search --query "<text>" --source winget` (the text may only hold letters, digits, spaces
and `._+#&()'-`, so it can't become an option), reads the table by its header columns and skips rows that don't line up.
Adding a package runs `winget show --id <id> --exact` for its full name, publisher, https homepage and licence, and saves it
in settings.json under `customApps`. It becomes a third-party entry with id `winget-<lowercase winget id>`, provider winget,
detection by its name, and a homepage that falls back to its folder in microsoft/winget-pkgs. A package the catalog later
ships itself is shown once, from the catalog.

## Set as default

Entries with `defaultFor` ("PDF files") get a **Set as default…** button once installed. Windows protects file and link
defaults, so Integra only opens Settings → Default apps on that app's page (`defaultAppName` is the name the app
registers, if it differs from its catalog name); the person makes the choice there.

## Battle.net and the NVIDIA app

Battle.net installs through winget (`Blizzard.BattleNet`). The NVIDIA app has no winget package, so its entry uses
`"provider": "web"`: Integra shows and opens it when found on the PC, and "Get" opens NVIDIA's download page. It can't
install it, check for versions or update it (the app updates itself). It needs an NVIDIA graphics card.

## Discord plus Vencord

Vencord's catalog entry says `requiresApp: discord`. In **Install several**, ticking Vencord also ticks Discord (when it
isn't installed), and Discord is always installed first. Discord installs through winget and then finishes its own
first-run download, so Integra waits (up to four minutes) for the folder named by `readyPath` before applying Vencord.
If Discord still isn't ready, the message asks you to let it open and finish, then try Vencord again.
