<#
.SYNOPSIS
    Builds the Windows installer of Artefactus into a folder outside the repository.

.DESCRIPTION
    Publishes the tray application as a self-contained win-x64 program (the .NET runtime is included,
    so an installed copy needs no separate runtime), checks that the style packs are next to the
    executable, and packs it with Velopack into:
        <OutDir>\release\ArtefactusApp-win-Setup.exe      the installer
        <OutDir>\release\ArtefactusApp-<version>-win-full.nupkg
        <OutDir>\release\releases.win.json                the list of versions the program reads when it updates itself

    A GitHub release carries the installer, the portable zip, the -full.nupkg and releases.win.json (with
    assets.win.json and RELEASES next to them): the program updates itself from the last two.

    The script writes only under -OutDir, never into the repository, and deletes nothing. It does not
    start the installer, publish anything or write to the registry. The pack id is ArtefactusApp,
    while the application keeps its data in %LOCALAPPDATA%\Artefactus; the two names must stay
    different because an uninstall removes the install folder.

    The Velopack command line tool vpk (a dotnet tool, version 1.2.0) must be on PATH for a real run.
    The script never installs it; -DryRun works without it.

.PARAMETER OutDir
    The folder for the publish output and the installer. Required; must be outside the repository.
    A non-empty folder is refused unless -Force is given.

.PARAMETER Force
    Allows a non-empty -OutDir. The script still deletes nothing; files with the same names are
    overwritten by dotnet publish or vpk.

.PARAMETER DryRun
    Prints the commands and checks the inputs without publishing or packing anything. No folder is
    created and no tool is installed or started.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File packaging\make-package.ps1 -OutDir D:\builds\artefactus

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File packaging\make-package.ps1 -OutDir D:\builds\artefactus -DryRun
#>
[CmdletBinding()]
param(
    [string]$OutDir,
    [switch]$Force,
    [switch]$DryRun,
    # The Velopack pack id. It becomes the folder under %LOCALAPPDATA%; the data folder is Artefactus,
    # so the two must never be equal.
    [string]$PackId = 'ArtefactusApp',
    [string]$PackTitle = 'Artefactus'
)

$ErrorActionPreference = 'Stop'
if (-not $OutDir) { throw 'Pass -OutDir with a folder outside the repository.' }
$packaging = $PSScriptRoot
$repo = Split-Path -Parent $packaging
$project = Join-Path $repo 'src\Artefactus.Desktop\Artefactus.Desktop.csproj'
$icon = Join-Path $repo 'src\Artefactus.Desktop\Assets\app.ico'
$styles = Join-Path $repo 'styles'
$rid = 'win-x64'
$mainExe = 'Artefactus.exe'
$dataFolderName = 'Artefactus'
$pinnedVpk = '1.2.0'

if (-not (Test-Path -LiteralPath $project -PathType Leaf)) { throw "The desktop project is missing: $project" }
if (-not (Test-Path -LiteralPath $icon -PathType Leaf)) { throw "The application icon is missing: $icon" }
if (-not (Test-Path -LiteralPath $styles -PathType Container)) { throw "The style packs are missing: $styles" }
$packs = @(Get-ChildItem -LiteralPath $styles -Directory | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'pack.json') })
if ($packs.Count -eq 0) { throw "No style pack (a folder with pack.json) under $styles" }
if ($PackId -ieq $dataFolderName) {
    throw ("The pack id is '$PackId', which is also the data folder name. A Velopack uninstall removes the install " +
        "folder, so the data folder must have a different name. Use the default pack id 'ArtefactusApp'.")
}

# The version every project is built with.
[xml]$props = Get-Content -Raw -Path (Join-Path $repo 'Directory.Build.props')
$propertyGroup = @($props.Project.PropertyGroup | Where-Object { $_.Version }) | Select-Object -First 1
if (-not $propertyGroup) { throw 'No <Version> in Directory.Build.props.' }
$version = [string]$propertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+([-.][0-9A-Za-z.-]+)?$') { throw "Not a version: $version" }
$authors = 'ultrathinker'
if ($propertyGroup.Authors) { $authors = [string]$propertyGroup.Authors }

# The output must never be inside the repository. The unresolved path is used so a missing folder is fine.
$outFull = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir).TrimEnd('\')
$repoFull = (Resolve-Path -LiteralPath $repo).Path.TrimEnd('\')
if ($outFull -ieq $repoFull -or $outFull.StartsWith($repoFull + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "The output folder must be outside the repository: $outFull"
}
if (Test-Path -LiteralPath $outFull) {
    if (-not (Test-Path -LiteralPath $outFull -PathType Container)) { throw "The output path is not a folder: $outFull" }
    $existing = @(Get-ChildItem -LiteralPath $outFull -Force)
    if ($existing.Count -gt 0 -and -not $Force) {
        throw "The output folder is not empty: $outFull. Choose another -OutDir or pass -Force. The script deletes nothing."
    }
}

$publish = Join-Path $outFull 'publish'
$release = Join-Path $outFull 'release'
$artifacts = Join-Path $outFull 'artifacts'
$setup = Join-Path $release "$PackId-win-Setup.exe"

# vpk is only looked up, never installed. A dry run reports what it found and goes on without it.
$vpk = Get-Command vpk -ErrorAction SilentlyContinue
$vpkNote = 'not on PATH'
if ($vpk) {
    $vpkNote = $vpk.Source
    $toolList = & dotnet tool list -g --format json 2>$null
    if ($LASTEXITCODE -eq 0 -and $toolList) {
        $vpkTool = @($toolList | ConvertFrom-Json).data | Where-Object { $_.packageId -eq 'vpk' } | Select-Object -First 1
        if ($vpkTool -and [string]$vpkTool.version -ne $pinnedVpk) {
            $message = "vpk $($vpkTool.version) is installed; this script expects the pinned version $pinnedVpk."
            if (-not $DryRun) { throw ($message + " Update it with: dotnet tool update -g vpk --version $pinnedVpk") }
            $vpkNote += " (version $($vpkTool.version), expected $pinnedVpk)"
        }
    }
}

if ($DryRun) {
    Write-Host 'Dry run: no folder is created, nothing is published and nothing is packed.'
    Write-Host "Version:  $version"
    Write-Host "Pack id:  $PackId (data folder %LOCALAPPDATA%\$dataFolderName)"
    Write-Host "Output:   $outFull"
    Write-Host ("Styles:   " + (($packs | ForEach-Object { $_.Name }) -join ', '))
    Write-Host "vpk:      $vpkNote"
    Write-Host "Publish:  dotnet publish $project -c Release -r $rid --self-contained true -p:Version=$version -o $publish"
    Write-Host ("Pack:     vpk pack --packId $PackId --packVersion $version --packDir $publish --mainExe $mainExe " +
        "--packTitle `"$PackTitle`" --packAuthors $authors --icon $icon --outputDir $release")
    Write-Host 'A real run writes the installer and the feed files under the release folder; no Setup.exe is started.'
    return
}

if (-not $vpk) {
    throw "vpk is not on PATH. Install the pinned version yourself with: dotnet tool install -g vpk --version $pinnedVpk"
}

New-Item -ItemType Directory -Force -Path $publish | Out-Null
New-Item -ItemType Directory -Force -Path $release | Out-Null
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'

Write-Host "Publishing $project (Release, self-contained, $rid) ..."
& dotnet publish $project -c Release -r $rid --self-contained true `
    -p:PublishTrimmed=false -p:PublishSingleFile=false -p:PublishReadyToRun=true -p:Version=$version `
    --artifacts-path $artifacts -o $publish --nologo -v quiet -m:2
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
$exe = Join-Path $publish $mainExe
if (-not (Test-Path -LiteralPath $exe)) { throw "$mainExe is missing in $publish" }
$runtimeConfig = Join-Path $publish 'Artefactus.runtimeconfig.json'
if (Test-Path -LiteralPath $runtimeConfig) {
    # A self-contained program lists the frameworks it carries instead of requiring them.
    $json = Get-Content -Raw -Path $runtimeConfig | ConvertFrom-Json
    if (-not $json.runtimeOptions.includedFrameworks -or $json.runtimeOptions.frameworks) {
        throw 'The published program is not self-contained.'
    }
}
foreach ($pack in $packs) {
    $published = Join-Path (Join-Path $publish 'styles') (Join-Path $pack.Name 'pack.json')
    if (-not (Test-Path -LiteralPath $published)) { throw "The style pack $($pack.Name) is missing in the published program." }
}
if (-not (Test-Path -LiteralPath (Join-Path $publish 'Microsoft.Web.WebView2.Core.dll'))) {
    throw 'Microsoft.Web.WebView2.Core.dll is missing in the published program.'
}

Write-Host "Packing $PackId $version ..."
& vpk pack --packId $PackId --packVersion $version --packDir $publish --mainExe $mainExe `
    --packTitle $PackTitle --packAuthors $authors --icon $icon --outputDir $release
if ($LASTEXITCODE -ne 0) { throw 'vpk pack failed.' }
if (-not (Test-Path -LiteralPath $setup)) { throw "vpk did not make $setup" }

$size = (Get-Item -LiteralPath $setup).Length
$hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host ''
Write-Host "Installer: $setup"
Write-Host ("Size:      {0:N1} MB" -f ($size / 1MB))
Write-Host "SHA-256:   $hash"
Write-Host "Feed:      $release"
Write-Host 'The installer was not started.'
