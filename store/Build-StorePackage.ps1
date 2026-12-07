[CmdletBinding(DefaultParameterSetName = 'Store')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Store')]
    [ValidatePattern('^[A-Za-z0-9.-]{3,50}$')]
    [string]$IdentityName,

    [Parameter(Mandatory, ParameterSetName = 'Store')]
    [ValidateNotNullOrEmpty()]
    [string]$Publisher,

    [Parameter(Mandatory, ParameterSetName = 'Store')]
    [ValidateNotNullOrEmpty()]
    [string]$PublisherDisplayName,

    [Parameter(Mandatory, ParameterSetName = 'Test')]
    [switch]$TestIdentity,

    [ValidateNotNullOrEmpty()]
    [string]$DisplayName = 'PeripheralBattery',
    [string]$MakeAppxPath,
    [string]$PayloadArchive,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) { $OutputDirectory = Join-Path $project 'dist\store' }
$testPublisherOid = 'OID.2.25.311729368913984317654407730594956997722=1'
if ($TestIdentity) {
    $IdentityName = 'PeripheralBattery.LocalTest'
    $Publisher = "CN=PeripheralBattery Local Test, $testPublisherOid"
    $PublisherDisplayName = 'PeripheralBattery (локальна перевірка)'
    $DisplayName += ' (тест)'
} elseif ($Publisher -match '311729368913984317654407730594956997722|^CN=Template$') {
    throw 'Для пакета Microsoft Store скопіюйте точне значення Publisher із Partner Center.'
}

if (!$MakeAppxPath) {
    $tool = Get-Command makeappx.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($tool) { $MakeAppxPath = $tool.Source }
}
if (!$MakeAppxPath) {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $MakeAppxPath = Get-ChildItem -LiteralPath $kits -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending |
        ForEach-Object { Join-Path $_.FullName 'x64\makeappx.exe' } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}
if (!$MakeAppxPath -or !(Test-Path -LiteralPath $MakeAppxPath -PathType Leaf)) {
    throw 'MakeAppx.exe не знайдено. Установіть Windows SDK або вкажіть шлях у -MakeAppxPath.'
}
$MakeAppxPath = (Get-Item -LiteralPath $MakeAppxPath).FullName

$temp = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
$work = Join-Path $temp ('PeripheralBattery-Store-' + [Guid]::NewGuid().ToString('N'))
New-Item -Path $work -ItemType Directory | Out-Null
try {
    if (!$PayloadArchive) {
        $bundled = Join-Path $PSScriptRoot 'payload\PeripheralBattery-Windows.zip'
        if (Test-Path -LiteralPath $bundled -PathType Leaf) { $PayloadArchive = $bundled }
    }
    if (!$PayloadArchive) {
        $archive = & (Join-Path $project 'package.ps1') -OutputDirectory $work
        $PayloadArchive = $archive.Archive
    }
    $payloadPath = (Get-Item -LiteralPath $PayloadArchive).FullName
    $payloadChecksum = [IO.Path]::ChangeExtension($payloadPath, '.sha256')
    $expectedHash = ((Get-Content -LiteralPath $payloadChecksum -Raw).Trim() -split '\s+')[0]
    if ((Get-FileHash -LiteralPath $payloadPath -Algorithm SHA256).Hash -ne $expectedHash) {
        throw 'Контрольна сума ZIP із файлами застосунку не збігається.'
    }
    $content = Join-Path $work 'content'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($payloadPath, $content)

    $app = Join-Path $content 'PeripheralBattery.exe'
    $version = [Reflection.AssemblyName]::GetAssemblyName($app).Version
    if ($version.Major -lt 1 -or $version.Revision -ne 0) {
        throw 'Перше число у версії пакета Microsoft Store має бути більше нуля, а останнє має дорівнювати нулю.'
    }

    [xml]$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw -Encoding UTF8
    $manifest.Package.Identity.Name = $IdentityName
    $manifest.Package.Identity.Publisher = $Publisher
    $manifest.Package.Identity.Version = $version.ToString(4)
    $manifest.Package.Properties.DisplayName = $DisplayName
    $manifest.Package.Properties.PublisherDisplayName = $PublisherDisplayName
    $application = $manifest.Package.Applications.Application
    $application.VisualElements.DisplayName = $DisplayName
    $application.Extensions.Extension | Where-Object Category -EQ 'windows.startupTask' | ForEach-Object {
        $_.StartupTask.DisplayName = $DisplayName
    }
    $manifest.Save((Join-Path $content 'AppxManifest.xml'))
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'package-assets') -Destination (Join-Path $content 'Assets') -Recurse

    $flavor = if ($TestIdentity) { 'Test' } else { 'Store' }
    $name = "PeripheralBattery-$flavor-$($version.ToString(3))-x64.msix"
    $package = Join-Path $work $name
    & $MakeAppxPath pack /d $content /p $package /h SHA256 | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'MakeAppx не зміг зібрати пакет.' }

    $payload = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        foreach ($file in @('AppxManifest.xml', 'AppxBlockMap.xml', 'PeripheralBattery.exe')) {
            if (!$payload.GetEntry($file)) { throw "У пакеті MSIX бракує файла $file." }
        }
        if ($payload.GetEntry('AppxSignature.p7x')) { throw 'Пакет містить тестовий підпис.' }
    } finally { $payload.Dispose() }

    New-Item -Path $OutputDirectory -ItemType Directory -Force | Out-Null
    $output = (Get-Item -LiteralPath $OutputDirectory).FullName
    $destination = Join-Path $output $name
    Copy-Item -LiteralPath $package -Destination $destination -Force
    $hash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant()
    $checksum = [IO.Path]::ChangeExtension($destination, '.sha256')
    [IO.File]::WriteAllText($checksum, "$hash  $name`r`n", [Text.Encoding]::ASCII)
    [pscustomobject]@{ Package = $destination; Version = $version.ToString(4); Identity = $IdentityName;
        TestIdentity = [bool]$TestIdentity; SHA256 = $hash }
} finally {
    if ([IO.Path]::GetDirectoryName($work) -eq $temp) { Remove-Item -LiteralPath $work -Recurse -Force }
}
