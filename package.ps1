[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [switch]$WithoutBackends
)

$ErrorActionPreference = 'Stop'

function Copy-PackageFile([string]$RelativePath) {
    $source = Join-Path $PSScriptRoot $RelativePath
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "У комплекті бракує файла $RelativePath."
    }
    $destination = Join-Path $content $RelativePath
    New-Item -Path (Split-Path -Parent $destination) -ItemType Directory -Force | Out-Null
    Copy-Item -LiteralPath $source -Destination $destination
}

function Assert-BackendHash([string]$Executable, [string]$BackendSource) {
    $source = Get-Content -LiteralPath (Join-Path $PSScriptRoot $BackendSource) -Raw
    $expected = [regex]::Match($source, 'const string Sha256 = "([A-Fa-f0-9]{64})"').Groups[1].Value
    $actual = (Get-FileHash -LiteralPath (Join-Path $content $Executable) -Algorithm SHA256).Hash
    if ($actual -ne $expected) { throw "Контрольна сума файла $Executable не збігається." }
}

function Publish-Artifact([string]$Staged, [string]$Destination) {
    if (Test-Path -LiteralPath $Destination) {
        [IO.File]::Replace($Staged, $Destination, ($Staged + '.previous'))
    } else {
        [IO.File]::Move($Staged, $Destination)
    }
}

New-Item -Path $OutputDirectory -ItemType Directory -Force | Out-Null
$output = (Get-Item -LiteralPath $OutputDirectory).FullName
$work = Join-Path $output ('.package-' + [Guid]::NewGuid().ToString('N'))
$content = Join-Path $work 'content'
New-Item -Path $content -ItemType Directory | Out-Null

try {
    $binary = Join-Path $content 'PeripheralBattery.exe'
    & (Join-Path $PSScriptRoot 'build.ps1') -OutputPath $binary | Out-Host
    $version = [Reflection.AssemblyName]::GetAssemblyName($binary).Version.ToString(3)

    foreach ($file in @(
        'README.md', 'CHANGELOG.md', 'COMPATIBILITY.md', 'USB-CATALOG.csv', 'THIRD-PARTY.md', 'docs\RELEASE.md', 'docs\preview.png', 'docs\preview-dark.png', 'docs\widget-preview.png',
        'docs\device-settings-preview.png', 'docs\diagnostics-preview.png',
        'docs\licenses\g321-studio.txt', 'docs\licenses\g435-battery-percentage.txt',
        'docs\licenses\halobattery.txt', 'docs\licenses\powertoys.txt',
        'docs\licenses\razer-barracuda-x-battery.txt'
    )) { Copy-PackageFile $file }
    foreach ($license in @('LICENSE', 'LICENSE.md', 'LICENSE.txt')) {
        if (Test-Path -LiteralPath (Join-Path $PSScriptRoot $license) -PathType Leaf) { Copy-PackageFile $license }
    }

    if (-not $WithoutBackends) {
        foreach ($file in @(
            'ThirdParty\BatteryTray\BatteryTray.exe',
            'ThirdParty\BatteryTray\LICENSE',
            'ThirdParty\BatteryTray\THIRD_PARTY_LICENSES.md',
            'ThirdParty\BatteryTray\THIRD_PARTY_NOTICES.md',
            'ThirdParty\HeadsetControl\headsetcontrol-windows-x86_64.exe',
            'ThirdParty\HeadsetControl\LICENSE',
            'ThirdParty\HeadsetControl\SOURCE.md',
            'ThirdParty\HeadsetControl\source\headsetcontrol-4.3.0.tar.gz',
            'ThirdParty\HeadsetControl\source\hidapi-0.15.0.tar.gz',
            'ThirdParty\HeadsetControl\source\hidapi-portfile.cmake',
            'ThirdParty\HeadsetControl\source\hidapi-vcpkg.json',
            'ThirdParty\HeadsetControl\source\getopt-win-2.42.0.tar.gz',
            'ThirdParty\HeadsetControl\source\getopt-win32-portfile.cmake',
            'ThirdParty\HeadsetControl\source\getopt-win32-vcpkg.json',
            'ThirdParty\HeadsetControl\source\getopt-static-output-name.diff'
        )) { Copy-PackageFile $file }
        Assert-BackendHash 'ThirdParty\BatteryTray\BatteryTray.exe' 'src\Devices\BatteryTrayBackend.cs'
        Assert-BackendHash 'ThirdParty\HeadsetControl\headsetcontrol-windows-x86_64.exe' 'src\Devices\HeadsetControlBackend.cs'
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $suffix = if ($WithoutBackends) { '-Core' } else { '' }
    $archiveName = "PeripheralBattery-Windows$suffix.zip"
    $checksumName = "PeripheralBattery-Windows$suffix.sha256"
    $archive = Join-Path $work $archiveName
    [IO.Compression.ZipFile]::CreateFromDirectory($content, $archive, [IO.Compression.CompressionLevel]::Optimal, $false)

    $stagedFiles = @(Get-ChildItem -LiteralPath $content -Recurse -File)
    $packed = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        if ($packed.Entries.Count -ne $stagedFiles.Count) { throw 'Кількість файлів в архіві не збігається.' }
        foreach ($file in $stagedFiles) {
            $relative = $file.FullName.Substring($content.Length + 1)
            $entry = $packed.GetEntry($relative.Replace('\', '/'))
            if ($null -eq $entry) { $entry = $packed.GetEntry($relative) }
            if ($null -eq $entry -or $entry.Length -ne $file.Length) { throw "Файл $relative відсутній або має інший розмір в архіві." }
            $stream = $entry.Open()
            try {
                if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne
                    (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash) {
                    throw "Контрольна сума файла $relative в архіві не збігається."
                }
            } finally { $stream.Dispose() }
        }
    } finally { $packed.Dispose() }

    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    $checksum = Join-Path $work $checksumName
    [IO.File]::WriteAllText($checksum, "$hash  $archiveName`r`n", [Text.Encoding]::ASCII)
    $finalArchive = Join-Path $output $archiveName
    $finalChecksum = Join-Path $output $checksumName
    $lockPath = Join-Path $output '.package-publish.lock'
    $publishLock = [IO.FileStream]::new($lockPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::ReadWrite,
        [IO.FileShare]::None, 1, [IO.FileOptions]::DeleteOnClose)
    try {
        Publish-Artifact $archive $finalArchive
        try { Publish-Artifact $checksum $finalChecksum }
        catch {
            if (Test-Path -LiteralPath ($archive + '.previous')) {
                [IO.File]::Replace(($archive + '.previous'), $finalArchive, $archive)
            } else { [IO.File]::Move($finalArchive, $archive) }
            throw
        }
    } finally { $publishLock.Dispose() }

    [pscustomobject]@{ Version = $version; Archive = $finalArchive; Checksum = $finalChecksum; SHA256 = $hash }
} finally {
    if ([IO.Path]::GetDirectoryName($work) -eq $output) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
