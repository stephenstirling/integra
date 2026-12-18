<#
  Writes the release notes: the commit titles since the previous release tag, then how to verify the download.
  Run from inside the repository.
#>
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $Thumbprint,
    [Parameter(Mandatory)] [string] $OutFile,
    [string] $Repo = 'stephenstirling/integra',
    # Set when the commit being released already carries the new release tag, so the "previous" one is found from its parent.
    [switch] $FromParent,
    # Set when the release workflow makes a build attestation (public repositories only); without one, the notes don't
    # tell people to run `gh attestation verify`, which would fail.
    [switch] $Attested
)

$ErrorActionPreference = 'Stop'

$start = if ($FromParent) { 'HEAD^' } else { 'HEAD' }
# Newest release tag reachable from $start (none yet for the first release).
$previous = git tag --merged $start --list 'v[0-9]*' --sort=-v:refname | Select-Object -First 1
$range = if ($previous) { "$previous..HEAD" } else { 'HEAD' }

# `git log` format %s is the commit title (first line) only.
$titles = @(git log --no-merges --format='%s' $range)
if ($LASTEXITCODE -ne 0) { throw 'git log failed.' }
$changes = if ($titles.Count) { ($titles | ForEach-Object { "- $_" }) -join "`n" } else { '- No changes recorded.' }
$since = if ($previous) { "since $previous" } else { 'in this first release' }

$zip = "Integra-$Version-win-x64.zip"
$setup = "Integra-$Version-win-x64-setup.exe"
$whoBuiltIt = if ($Attested) {
    "`n- **Who built it:** with the [GitHub CLI](https://cli.github.com/), run ``gh attestation verify .\$zip -R $Repo``. This proves the file was built by this repository's release workflow."
} else { '' }
$notes = @"
## What's changed $since

$changes

## Download and run

Either:

- **Installer:** download **$setup** below and run it. It installs for you only (no administrator needed), and adds Integra to the Start menu.
- **Zip:** download **$zip**, unzip it, and run **Integra.exe** from the folder.

If Windows SmartScreen says "Windows protected your PC", click **More info**, then **Run anyway**.

Integra is signed with a **self-made certificate**, not a paid one, so SmartScreen will still warn. That is expected. You do **not** need to install the certificate or mark it as trusted, and you should not.

To remove Integra: if you used the installer, uninstall it from Windows *Settings > Apps*. If you used the zip, close Integra and delete the folder. Apps Integra installed for you, and their data, are left alone (remove those from Integra first if you want them gone).

## Verify your download

- **Checksum:** in PowerShell, run ``Get-FileHash .\$zip -Algorithm SHA256`` (or the same for ``$setup``) and compare it with the matching line in **SHA256SUMS.txt**.$whoBuiltIt
- **Signature:** right-click ``Integra.exe`` (or the installer) > Properties > Digital Signatures > Details > View Certificate. The certificate thumbprint should be:

``````
$Thumbprint
``````

  The public certificate is attached as **Integra-signing.cer** (for comparing only). Windows will say the signature's root is not trusted; that is expected for a self-signed certificate.
"@

[IO.File]::WriteAllText($OutFile, ($notes -replace "`r`n", "`n"), (New-Object Text.UTF8Encoding $false))
Write-Host "Release notes written to $OutFile (range: $range)"
