# Trademarks and logos

Integra is an independent project. It is not made, endorsed or sponsored by VideoLAN, Google, Valve, Epic Games,
Discord, Vencord, Storytold or any other maker of the third-party apps it can install.

Names and logos of those apps belong to their owners. Integra shows them only to identify the app it is installing,
unchanged, and never to suggest approval. Third-party apps are always labelled "Third party" in the app.

- A logo is bundled (`src/Integra/Assets/Apps/brand/<id>.png`) only after its owner's published brand rules were
  checked and allow this use. Where the rules couldn't be checked or don't allow it, Integra shows a neutral icon.
- Anyone can add a logo for their own PC in `%LOCALAPPDATA%\Integra\Icons`.
- An owner who wants a logo removed can open an issue or email the author; it will be removed promptly.

## Logos in this repository

`src/Integra/Assets/Apps/brand/` holds one logo: VLC's cone (`vlc.png`). VideoLAN's logo page lets anyone use the cone
to refer to VLC, as long as it doesn't suggest VideoLAN endorses the use. The other third-party apps show Integra's
neutral icon until they are installed, then their own icon (below). A test (BrandLogoTests) keeps any other logo out.

## Brand rules checked so far

| App | What the owner's published rules say | Logo bundled |
|---|---|---|
| VLC | VideoLAN: the cone may be used to refer to VLC, without suggesting endorsement | Yes |
| Chrome | Google: brand features need Google's permission first | No |
| NVIDIA app | NVIDIA: no use that NVIDIA hasn't authorised in writing | No |
| Discord | Discord: its logos need Discord's permission, except where its brand page allows | No |
| Battle.net | Blizzard: only for the activities its own policies list (fan sites, tournaments, custom maps) | No |
| Steam | Valve: rules written for Steamworks partners; the logo must not be a prominent feature | No |
| Epic Games Launcher | Epic: logo use generally needs a trademark licence | No |
| ArtCraft | Dual MIT/Apache-2.0 for code; no brand policy found | No |
| Vencord | GPL-3.0 for code; no brand policy found | No |

Releases up to 0.5.6 bundled all nine logos; from 0.5.7 only VLC's is included.

Nothing here is legal advice.

## Real logos from installed apps

Once a third-party app is installed or found on the PC, Integra shows the icon of its own program file (read from the
installed copy through Windows) in place of the neutral tile. Order of preference: a file in
`%LOCALAPPDATA%\Integra\Icons`, a bundled logo (VLC only), the installed app's own icon, the neutral icon. A logo file
under 256 pixels gives way to the installed app's own icon when that one is larger. The icon is read again each time Integra
starts and is never saved or sent anywhere.

Logos keep their own shapes and colours. A square picture's corners are rounded where it is drawn, and white corners left
around a logo are cleared. A logo that would disappear into the row gets a plain grey tile behind it.
