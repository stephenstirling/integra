# Logos of third-party apps

A `<app id>.png` here (only `vlc.png` today) is shown instead of the neutral icon. Square, at least 96x96.

Only add a logo whose owner's brand rules allow it. See docs/TRADEMARKS.md. A logo you only want on your own PC goes in
`%LOCALAPPDATA%\Integra\Icons` instead, which takes priority and is never part of the repository.

The repository and its releases are public, so these files are too. Adding a logo also means adding it to the list in
tests/Integra.Tests/BrandLogoTests.cs, after checking its owner's rules.
