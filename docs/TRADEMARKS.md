# Trademarks and logos

Integra is an independent project. It is not made, endorsed or sponsored by VideoLAN, Google, Valve, Epic Games,
Discord, Vencord, Storytold or any other maker of the third-party apps it can install.

Names and logos of those apps belong to their owners. Integra shows them only to identify the app it is installing,
unchanged, and never to suggest approval. Third-party apps are always labelled "Third party" in the app.

- A logo is bundled (`src/Integra/Assets/Apps/brand/<id>.png`) only after its owner's published brand rules were
  checked and allow this use. Where the rules couldn't be checked or don't allow it, Integra shows a neutral icon.
- Anyone can add a logo for their own PC in `%LOCALAPPDATA%\Integra\Icons`.
- An owner who wants a logo removed can open an issue or email the author; it will be removed promptly.

## Logos in this repository (private use)

`src/Integra/Assets/Apps/brand/` holds logo images for the third-party apps: official images supplied by the
repository owner for ArtCraft, Chrome, Epic Games, NVIDIA, Steam, VLC and Vencord (cropped square, background
removed where needed), and drawn tiles from the simple-icons set for Battle.net and Discord.

**This repository is private on purpose.** Their owners' brand rules were not verified (see below), so do not make the
repository public, and do not share a built Integra installer or release publicly while these files are in it. To
publish, delete everything in `Assets/Apps/brand/` except the README (Integra then shows its neutral icon).

## Brand rules checked so far

| App | Status |
|---|---|
| ArtCraft | Dual MIT/Apache-2.0 for code; no brand policy found |
| Vencord | GPL-3.0 for code; no brand policy checked |
| VLC | VideoLAN's legal page was not reachable when checked; not verified |
| Chrome | Google's brand guidelines page was not reachable when checked; not verified |
| Steam | Valve's published branding guidelines are written for Steamworks partners; not verified for this use |
| Epic Games Launcher | Epic publishes non-licensee trademark guidelines; not read in full |
| Discord, Battle.net, NVIDIA | Not verified |

Nothing here is legal advice.

## Real logos from installed apps

Once a third-party app is installed or found on the PC, Integra shows the icon of its own program file (read from the
installed copy through Windows) in place of the bundled tile. Order of preference: a file in
`%LOCALAPPDATA%\Integra\Icons`, the installed app's own icon, the bundled tile, the neutral icon. Apps whose
registration doesn't point at an `.exe` (Discord's points at an icon file) keep the tile.
