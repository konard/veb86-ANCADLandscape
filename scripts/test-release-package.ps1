param(
    # Release version; by default it is read from <Version> of src/ANCADLandscape/ANCADLandscape.csproj.
    [string]$Version,
    # Folder with the archives; by default release/v<Version>.
    [string]$ReleaseRoot,
    # Windows only: extract the manual-install archive and run install.cmd / uninstall.cmd
    # against a temporary %APPDATA% to check the real per-user installation.
    [switch]$RunInstall
)

# Verifies the archives produced by scripts/package-release.ps1.
# Exits with a non-zero code and lists every problem if the layout is wrong.

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = Split-Path -Parent $PSScriptRoot
$projectPath = [System.IO.Path]::Combine($root, 'src', 'ANCADLandscape', 'ANCADLandscape.csproj')

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$project = Get-Content -LiteralPath $projectPath -Raw -Encoding UTF8
    $Version = @($project.Project.PropertyGroup.Version | Where-Object { $_ })[0]
}
if ([string]::IsNullOrWhiteSpace($ReleaseRoot)) {
    $ReleaseRoot = [System.IO.Path]::Combine($root, 'release', "v$Version")
}

$failures = New-Object System.Collections.Generic.List[string]

$manualArchive = "ANCADLandscape-manual-install-v$Version.zip"
$dllArchive = "ANCADLandscape-AutoCAD2020-2024-v$Version.zip"
$bundle = 'AppData/Roaming/Autodesk/ApplicationPlugins/ANCADLandscape.bundle'
$contents = "$bundle/Contents/AutoCAD2020-2024"
$autocadAssemblies = @('accoremgd.dll', 'acdbmgd.dll', 'acmgd.dll', 'AcCui.dll', 'AdWindows.dll', 'AcWindows.dll', 'AcTcMgd.dll')

function Open-Archive {
    param([Parameter(Mandatory = $true)][string]$ArchiveName)

    $path = Join-Path $ReleaseRoot $ArchiveName
    if (-not (Test-Path -LiteralPath $path)) {
        $failures.Add("Archive is missing: $path")
        return $null
    }
    return [System.IO.Compression.ZipFile]::OpenRead($path)
}

function Read-EntryBytes {
    param(
        [Parameter(Mandatory = $true)]$Zip,
        [Parameter(Mandatory = $true)][string]$Name
    )

    $entry = $Zip.GetEntry($Name)
    if ($null -eq $entry) {
        return $null
    }
    $stream = $entry.Open()
    try {
        $memory = New-Object System.IO.MemoryStream
        $stream.CopyTo($memory)
        return , $memory.ToArray()
    }
    finally {
        $stream.Dispose()
    }
}

function Assert-Entries {
    param(
        [Parameter(Mandatory = $true)][string]$ArchiveName,
        [Parameter(Mandatory = $true)][string[]]$Entries,
        [Parameter(Mandatory = $true)][string[]]$Required,
        [string[]]$AllowedPrefixes
    )

    foreach ($entry in $Required) {
        if ($Entries -notcontains $entry) {
            $failures.Add("${ArchiveName}: missing '$entry'")
        }
    }

    foreach ($entry in $Entries) {
        if ($entry.Contains('\')) {
            $failures.Add("${ArchiveName}: entry uses '\' instead of '/': '$entry'")
        }
        if ($entry -match '\.pdb$') {
            $failures.Add("${ArchiveName}: debug symbols must not be packaged: '$entry'")
        }
        $fileName = ($entry -split '/')[-1]
        if ($autocadAssemblies -contains $fileName) {
            $failures.Add("${ArchiveName}: AutoCAD assembly must not be packaged (Copy Local = False): '$entry'")
        }
        if ($AllowedPrefixes) {
            $allowed = $false
            foreach ($prefix in $AllowedPrefixes) {
                if ($entry -eq $prefix -or $entry.StartsWith("$prefix/")) {
                    $allowed = $true
                }
            }
            if (-not $allowed) {
                $failures.Add("${ArchiveName}: unexpected entry outside the user profile bundle: '$entry'")
            }
        }
    }

    Write-Host "$ArchiveName : $($Entries.Count) entries checked"
}

# Commands declared in the sources with [CommandMethod(...)]; all of them must be listed in
# PackageContents.xml, otherwise LoadOnCommandInvocation does not know about them.
function Get-SourceCommands {
    $commands = New-Object System.Collections.Generic.List[string]
    $pattern = '\[CommandMethod\(\s*(?:(?:"[^"]*"|[\w\.]+)\s*,\s*)?"([^"]+)"'
    Get-ChildItem -LiteralPath ([System.IO.Path]::Combine($root, 'src')) -Recurse -File -Filter '*.cs' | ForEach-Object {
        $text = [System.IO.File]::ReadAllText($_.FullName)
        foreach ($match in [regex]::Matches($text, $pattern)) {
            $commands.Add($match.Groups[1].Value.ToUpperInvariant())
        }
    }
    return , $commands.ToArray()
}

# ---------------------------------------------------------------------------------------------
# Manual installation archive.
# ---------------------------------------------------------------------------------------------
$zip = Open-Archive -ArchiveName $manualArchive
if ($null -ne $zip) {
    try {
        $entries = @($zip.Entries | Where-Object { $_.Name -ne '' } | ForEach-Object { $_.FullName })
        Assert-Entries -ArchiveName $manualArchive -Entries $entries -Required @(
            'INSTALL.md',
            'install.cmd',
            'uninstall.cmd',
            "$bundle/PackageContents.xml",
            "$contents/ANCADLandscape.dll",
            "$contents/DelaunatorSharp.dll"
        ) -AllowedPrefixes @('INSTALL.md', 'install.cmd', 'uninstall.cmd', $bundle)

        # Batch files must use CRLF, otherwise cmd.exe may misparse labels and multi-line blocks.
        foreach ($script in @('install.cmd', 'uninstall.cmd')) {
            $bytes = Read-EntryBytes -Zip $zip -Name $script
            if ($null -ne $bytes) {
                $text = [System.Text.Encoding]::UTF8.GetString($bytes)
                if (($text -replace "`r`n", '') -match "`n") {
                    $failures.Add("${manualArchive}: '$script' must use CRLF line endings (see .gitattributes)")
                }
                if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
                    $failures.Add("${manualArchive}: '$script' must be saved without UTF-8 BOM (cmd.exe would fail on the first line)")
                }
            }
        }

        $packageBytes = Read-EntryBytes -Zip $zip -Name "$bundle/PackageContents.xml"
        if ($null -ne $packageBytes) {
            $xml = New-Object System.Xml.XmlDocument
            $xml.LoadXml([System.Text.Encoding]::UTF8.GetString($packageBytes).TrimStart([char]0xFEFF))
            $package = $xml.DocumentElement

            if ($package.LocalName -ne 'ApplicationPackage') {
                $failures.Add("PackageContents.xml: root element must be ApplicationPackage")
            }
            if ($package.GetAttribute('AppVersion') -ne $Version) {
                $failures.Add("PackageContents.xml: AppVersion '$($package.GetAttribute('AppVersion'))' does not match release version '$Version'")
            }
            if ($package.GetAttribute('AutodeskProduct') -ne 'AutoCAD') {
                $failures.Add("PackageContents.xml: AutodeskProduct must be 'AutoCAD'")
            }

            $components = @($package.SelectNodes('Components/ComponentEntry'))
            if ($components.Count -eq 0) {
                $failures.Add("PackageContents.xml: no ComponentEntry elements")
            }

            $packagedCommands = New-Object System.Collections.Generic.List[string]
            foreach ($component in $components) {
                $module = "$bundle/" + $component.GetAttribute('ModuleName').TrimStart('.', '/')
                if ($entries -notcontains $module) {
                    $failures.Add("PackageContents.xml references '$($component.GetAttribute('ModuleName'))', but '$module' is not packaged")
                }
                if ($component.GetAttribute('AppType') -ne '.Net') {
                    $failures.Add("PackageContents.xml: component '$($component.GetAttribute('AppName'))' must have AppType='.Net'")
                }
                if ($component.GetAttribute('LoadOnAutoCADStartup') -ne 'True') {
                    $failures.Add("PackageContents.xml: component '$($component.GetAttribute('AppName'))' must be loaded on AutoCAD startup")
                }
                foreach ($command in $component.SelectNodes('Commands/Command')) {
                    $packagedCommands.Add($command.GetAttribute('Global').ToUpperInvariant())
                }
            }

            # AutoCAD 2020 = R23.1 ... AutoCAD 2024 = R24.3.
            $requirements = @($package.SelectNodes('//RuntimeRequirements'))
            if ($requirements.Count -eq 0) {
                $failures.Add("PackageContents.xml: RuntimeRequirements are missing")
            }
            foreach ($requirement in $requirements) {
                if ($requirement.GetAttribute('SeriesMin') -ne 'R23.1' -or $requirement.GetAttribute('SeriesMax') -ne 'R24.3') {
                    $failures.Add("PackageContents.xml: RuntimeRequirements must cover AutoCAD 2020-2024 (SeriesMin='R23.1', SeriesMax='R24.3')")
                }
                if ($requirement.GetAttribute('OS') -ne 'Win64') {
                    $failures.Add("PackageContents.xml: RuntimeRequirements must target OS='Win64'")
                }
            }

            $sourceCommands = Get-SourceCommands
            if ($sourceCommands.Count -eq 0) {
                $failures.Add("No [CommandMethod] attributes were found in src/")
            }
            foreach ($command in $sourceCommands) {
                if ($packagedCommands -notcontains $command) {
                    $failures.Add("PackageContents.xml: command '$command' from the sources is not listed in <Commands>")
                }
            }
            foreach ($command in $packagedCommands) {
                if ($sourceCommands -notcontains $command) {
                    $failures.Add("PackageContents.xml: command '$command' is listed in <Commands>, but not declared in the sources")
                }
            }
            Write-Host "PackageContents.xml : AppVersion=$($package.GetAttribute('AppVersion')); commands: $($packagedCommands -join ', ')"
        }
    }
    finally {
        $zip.Dispose()
    }
}

# ---------------------------------------------------------------------------------------------
# DLL-only archive (NETLOAD).
# ---------------------------------------------------------------------------------------------
$zip = Open-Archive -ArchiveName $dllArchive
if ($null -ne $zip) {
    try {
        $entries = @($zip.Entries | Where-Object { $_.Name -ne '' } | ForEach-Object { $_.FullName })
        Assert-Entries -ArchiveName $dllArchive -Entries $entries -Required @('ANCADLandscape.dll', 'DelaunatorSharp.dll')
    }
    finally {
        $zip.Dispose()
    }
}

# ---------------------------------------------------------------------------------------------
# Checksums.
# ---------------------------------------------------------------------------------------------
$manifestPath = Join-Path $ReleaseRoot 'release-manifest.txt'
if (-not (Test-Path -LiteralPath $manifestPath)) {
    $failures.Add("release-manifest.txt is missing: $manifestPath")
}
else {
    $manifest = [System.IO.File]::ReadAllText($manifestPath)
    foreach ($archive in @($manualArchive, $dllArchive)) {
        $path = Join-Path $ReleaseRoot $archive
        if (Test-Path -LiteralPath $path) {
            $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
            if (-not $manifest.Contains("$hash  $archive")) {
                $failures.Add("release-manifest.txt: SHA256 of '$archive' is missing or wrong")
            }
        }
    }
}

# ---------------------------------------------------------------------------------------------
# Real installation into a temporary %APPDATA% (Windows only).
# ---------------------------------------------------------------------------------------------
if ($RunInstall -and $failures.Count -eq 0) {
    if (-not $IsWindows -and $PSVersionTable.PSEdition -eq 'Core') {
        throw "-RunInstall requires Windows (install.cmd uses cmd.exe and robocopy)."
    }

    $work = Join-Path ([System.IO.Path]::GetTempPath()) ("ancad-install-test-{0}" -f $PID)
    $extracted = Join-Path $work 'archive'
    $appData = Join-Path $work 'Roaming'
    New-Item -ItemType Directory -Force -Path $appData | Out-Null
    [System.IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $ReleaseRoot $manualArchive), $extracted)

    $installedBundle = [System.IO.Path]::Combine($appData, 'Autodesk', 'ApplicationPlugins', 'ANCADLandscape.bundle')
    $installedFiles = @(
        (Join-Path $installedBundle 'PackageContents.xml'),
        [System.IO.Path]::Combine($installedBundle, 'Contents', 'AutoCAD2020-2024', 'ANCADLandscape.dll'),
        [System.IO.Path]::Combine($installedBundle, 'Contents', 'AutoCAD2020-2024', 'DelaunatorSharp.dll')
    )

    $savedAppData = $env:APPDATA
    $savedOutputEncoding = [Console]::OutputEncoding
    try {
        # install.cmd switches the console to UTF-8 (chcp 65001).
        [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
        $env:APPDATA = $appData

        function Invoke-Cmd([string]$Script) {
            # Input from NUL makes the final 'pause' return immediately. The script output goes
            # to the log only, so that the function returns just the exit code.
            & cmd.exe /d /c "`"$(Join-Path $extracted $Script)`" < nul" | Out-Host
            return $LASTEXITCODE
        }

        $code = Invoke-Cmd 'install.cmd'
        if ($code -ne 0) { $failures.Add("install.cmd exited with code $code") }
        foreach ($file in $installedFiles) {
            if (-not (Test-Path -LiteralPath $file)) { $failures.Add("install.cmd did not install '$file'") }
        }
        $outside = @(Get-ChildItem -LiteralPath $appData -Recurse -File | Where-Object { -not $_.FullName.StartsWith($installedBundle) })
        foreach ($file in $outside) { $failures.Add("install.cmd wrote a file outside the bundle: '$($file.FullName)'") }

        $dll = [System.IO.Path]::Combine($installedBundle, 'Contents', 'AutoCAD2020-2024', 'ANCADLandscape.dll')
        if (Test-Path -LiteralPath $dll) {
            $assemblyVersion = [System.Reflection.AssemblyName]::GetAssemblyName($dll).Version
            $expected = [version](($Version.Split('.') + @('0', '0', '0'))[0..3] -join '.')
            if ($assemblyVersion -ne $expected) {
                $failures.Add("ANCADLandscape.dll has version $assemblyVersion, expected $expected")
            }
        }

        # Update: a stale file of a previous version must be removed by the next install.
        $stale = [System.IO.Path]::Combine($installedBundle, 'Contents', 'AutoCAD2020-2024', 'Stale.dll')
        Set-Content -LiteralPath $stale -Value 'stale'
        $code = Invoke-Cmd 'install.cmd'
        if ($code -ne 0) { $failures.Add("Repeated install.cmd exited with code $code") }
        if (Test-Path -LiteralPath $stale) { $failures.Add("Repeated install.cmd kept a file of the previous version") }

        $code = Invoke-Cmd 'uninstall.cmd'
        if ($code -ne 0) { $failures.Add("uninstall.cmd exited with code $code") }
        if (Test-Path -LiteralPath $installedBundle) { $failures.Add("uninstall.cmd did not remove '$installedBundle'") }

        Write-Host "install.cmd / uninstall.cmd checked against a temporary %APPDATA%"
    }
    finally {
        $env:APPDATA = $savedAppData
        [Console]::OutputEncoding = $savedOutputEncoding
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Host "FAIL: $_" -ForegroundColor Red }
    throw "$($failures.Count) release package check(s) failed."
}

Write-Host "Release package layout is valid." -ForegroundColor Green
