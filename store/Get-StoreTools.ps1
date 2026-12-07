[CmdletBinding()]
param([string]$SdkArchive)

$ErrorActionPreference = 'Stop'
$version = '10.0.26100.9457'
$component = 'microsoft.windows.sdk.buildtools'
$cache = Join-Path $env:LOCALAPPDATA "PeripheralBatteryStore\SDK-$version"
New-Item -Path $cache -ItemType Directory -Force | Out-Null
if (!$SdkArchive) {
    $SdkArchive = Join-Path $cache "$component.$version.nupkg"
    if (!(Test-Path -LiteralPath $SdkArchive -PathType Leaf)) {
        $download = "$SdkArchive.download"
        Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/$component/$version/$component.$version.nupkg" -OutFile $download
        Move-Item -LiteralPath $download -Destination $SdkArchive -Force
    }
}
$expected = '4C2E0D85F3490E7F7C065C35B4C47FE913B1BC9627E9711AE349B2CDC7EDC791'
if ((Get-FileHash -LiteralPath $SdkArchive -Algorithm SHA256).Hash -ne $expected) {
    throw 'Контрольна сума архіву SDK не збігається. Укажіть пакет Microsoft.Windows.SDK.BuildTools потрібної версії.'
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Get-Item -LiteralPath $SdkArchive).FullName)
try {
    foreach ($file in @('makeappx.exe', 'appxpackaging.dll', 'appxsip.dll', 'opcservices.dll',
        'Microsoft.Windows.Build.Appx.AppxPackaging.dll.manifest', 'Microsoft.Windows.Build.Appx.AppxSip.dll.manifest',
        'Microsoft.Windows.Build.Appx.OpcServices.dll.manifest')) {
        $entry = $zip.GetEntry("bin/10.0.26100.0/x64/$file")
        if (!$entry) { throw "У пакеті SDK бракує файла $file." }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $cache $file), $true)
    }
} finally { $zip.Dispose() }

$makeAppx = Join-Path $cache 'makeappx.exe'
$signature = Get-AuthenticodeSignature -LiteralPath $makeAppx
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
    throw 'Підпис Microsoft для MakeAppx не пройшов перевірку.'
}
$makeAppx
