param(
    # Release version; by default it is read from <Version> of src/ANCADLandscape/ANCADLandscape.csproj.
    [string]$Version,
    # Build output folder with ANCADLandscape.dll; by default src/ANCADLandscape/bin/Release/net48.
    [string]$BuildOutput
)

# Builds the release archives in release/v<Version>/:
#   ANCADLandscape-manual-install-v<Version>.zip  - per-user installation without an installer
#                                                    (AutoCAD 2020-2024, %APPDATA%, no admin rights);
#   ANCADLandscape-AutoCAD2020-2024-v<Version>.zip - the plugin DLLs only (for NETLOAD);
#   release-manifest.txt                           - SHA256 checksums of the archives.
#
# Build the plugin first:
#   dotnet build src/ANCADLandscape/ANCADLandscape.csproj -c Release
# Then verify the result with scripts/test-release-package.ps1.

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = Split-Path -Parent $PSScriptRoot
$projectPath = [System.IO.Path]::Combine($root, 'src', 'ANCADLandscape', 'ANCADLandscape.csproj')

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$project = Get-Content -LiteralPath $projectPath -Raw -Encoding UTF8
    $Version = @($project.Project.PropertyGroup.Version | Where-Object { $_ })[0]
    if ([string]::IsNullOrWhiteSpace($Version)) {
        throw "<Version> was not found in $projectPath"
    }
}

if ($Version -notmatch '^\d+\.\d+(?:\.\d+){0,2}$') {
    throw "Version must look like 1.2.3.4, 1.2.3 or 1.2 (got '$Version')."
}

if ([string]::IsNullOrWhiteSpace($BuildOutput)) {
    $BuildOutput = [System.IO.Path]::Combine($root, 'src', 'ANCADLandscape', 'bin', 'Release', 'net48')
}
elseif (-not [System.IO.Path]::IsPathRooted($BuildOutput)) {
    $BuildOutput = Join-Path $root $BuildOutput
}
$BuildOutput = [System.IO.Path]::GetFullPath($BuildOutput)

$bundleName = 'ANCADLandscape.bundle'
$contentsFolder = 'AutoCAD2020-2024'
$requiredFiles = @('ANCADLandscape.dll', 'DelaunatorSharp.dll')
# Files of the build output that are not needed at run time.
$skippedExtensions = @('.pdb', '.log', '.err')
# AutoCAD loads its own managed assemblies; they must never be shipped with the plugin.
$autocadAssemblies = @('accoremgd.dll', 'acdbmgd.dll', 'acmgd.dll', 'AcCui.dll', 'AdWindows.dll', 'AcWindows.dll', 'AcTcMgd.dll')

$releaseBase = Join-Path $root 'release'
$releaseName = "v$Version"
$releaseRoot = Join-Path $releaseBase $releaseName
$stagingRoot = Join-Path $releaseBase ("._{0}-{1}" -f $releaseName, $PID)

if (Test-Path -LiteralPath $releaseRoot) {
    throw "Release already exists: $releaseRoot (delete it to rebuild)."
}

foreach ($file in $requiredFiles) {
    $path = Join-Path $BuildOutput $file
    if (-not (Test-Path -LiteralPath $path)) {
        throw "Expected build output was not found: $path. Run 'dotnet build src/ANCADLandscape/ANCADLandscape.csproj -c Release' first."
    }
}

function Copy-PluginFiles {
    param([Parameter(Mandatory = $true)][string]$Destination)

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    # The plugin output is flat: the plugin DLL and the DLLs of its NuGet dependencies.
    Get-ChildItem -LiteralPath $BuildOutput -File -Force | Where-Object {
        $skippedExtensions -notcontains $_.Extension -and $autocadAssemblies -notcontains $_.Name
    } | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $Destination $_.Name) -Force
    }
}

function New-ZipFromFolder {
    param(
        [Parameter(Mandatory = $true)][string]$Folder,
        [Parameter(Mandatory = $true)][string]$ArchivePath
    )

    # ZipFile.CreateFromDirectory always writes '/' separators, so the archive is extracted
    # correctly by Windows Explorer, 7-Zip and unzip.
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $Folder,
        $ArchivePath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false)
}

function Write-PackageContents {
    param([Parameter(Mandatory = $true)][string]$Destination)

    $source = [System.IO.Path]::Combine($root, 'installer_acad', 'PackageContents.xml')
    $xml = New-Object System.Xml.XmlDocument
    $xml.PreserveWhitespace = $true
    $xml.Load($source)
    # Keep AppVersion in sync with the version of the released assembly.
    $xml.DocumentElement.SetAttribute('AppVersion', $Version)

    $settings = New-Object System.Xml.XmlWriterSettings
    $settings.Encoding = New-Object System.Text.UTF8Encoding($false)
    $writer = [System.Xml.XmlWriter]::Create($Destination, $settings)
    try {
        $xml.Save($writer)
    }
    finally {
        $writer.Dispose()
    }
}

New-Item -ItemType Directory -Force -Path $releaseBase | Out-Null
New-Item -ItemType Directory -Path $stagingRoot | Out-Null

try {
    # 1. Manual installation: the archive mirrors %USERPROFILE%, everything goes to the current
    #    user's %APPDATA% and does not require administrator rights. AutoCAD loads bundles from
    #    %APPDATA%\Autodesk\ApplicationPlugins automatically at startup.
    $manualRoot = Join-Path $stagingRoot 'manual-install'
    $bundle = [System.IO.Path]::Combine($manualRoot, 'AppData', 'Roaming', 'Autodesk', 'ApplicationPlugins', $bundleName)
    Copy-PluginFiles -Destination ([System.IO.Path]::Combine($bundle, 'Contents', $contentsFolder))
    Write-PackageContents -Destination (Join-Path $bundle 'PackageContents.xml')
    Copy-Item -LiteralPath ([System.IO.Path]::Combine($root, 'installer_manual', 'INSTALL.md')) -Destination $manualRoot -Force
    foreach ($file in @('install.cmd', 'uninstall.cmd')) {
        # cmd.exe needs CRLF; normalize in case the sources were checked out with LF endings.
        $text = [System.IO.File]::ReadAllText([System.IO.Path]::Combine($root, 'installer_manual', $file))
        $text = ($text -replace "`r`n", "`n") -replace "`n", "`r`n"
        [System.IO.File]::WriteAllText((Join-Path $manualRoot $file), $text, (New-Object System.Text.UTF8Encoding($false)))
    }
    New-ZipFromFolder -Folder $manualRoot -ArchivePath (Join-Path $stagingRoot "ANCADLandscape-manual-install-v$Version.zip")

    # 2. Plain DLLs for NETLOAD.
    $dllRoot = Join-Path $stagingRoot $contentsFolder
    Copy-PluginFiles -Destination $dllRoot
    New-ZipFromFolder -Folder $dllRoot -ArchivePath (Join-Path $stagingRoot "ANCADLandscape-AutoCAD2020-2024-v$Version.zip")

    $manifestLines = @(
        "ANCADLandscape release v$Version",
        "GeneratedAt=$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')",
        "",
        "Archives (SHA256):"
    )
    Get-ChildItem -LiteralPath $stagingRoot -File -Filter '*.zip' | Sort-Object Name | ForEach-Object {
        $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        $manifestLines += "$hash  $($_.Name)"
    }
    [System.IO.File]::WriteAllLines(
        (Join-Path $stagingRoot 'release-manifest.txt'),
        [string[]]$manifestLines,
        (New-Object System.Text.UTF8Encoding($false)))

    Move-Item -LiteralPath $stagingRoot -Destination $releaseRoot
    Write-Host "Local release created: $releaseRoot" -ForegroundColor Green
}
catch {
    if (Test-Path -LiteralPath $stagingRoot) {
        Remove-Item -LiteralPath $stagingRoot -Recurse -Force
    }
    throw
}
