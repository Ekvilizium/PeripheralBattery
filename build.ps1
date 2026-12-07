param([string]$OutputPath = (Join-Path $PSScriptRoot 'PeripheralBattery.exe'))

$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
$runtime = Get-ChildItem (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\System.Runtime.WindowsRuntime') -Recurse -Filter System.Runtime.WindowsRuntime.dll | Select-Object -First 1
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$wpf = Join-Path (Split-Path -Parent $compiler) 'WPF'
$references = @(
    'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Xml.Linq.dll', 'System.Runtime.dll', $runtime.FullName
    (Join-Path $wpf 'UIAutomationClient.dll')
    (Join-Path $wpf 'UIAutomationTypes.dll')
    (Join-Path $wpf 'WindowsBase.dll')
    (Join-Path $metadata 'Windows.ApplicationModel.winmd')
    (Join-Path $metadata 'Windows.Data.winmd')
    (Join-Path $metadata 'Windows.Devices.winmd')
    (Join-Path $metadata 'Windows.Foundation.winmd')
    (Join-Path $metadata 'Windows.Gaming.winmd')
    (Join-Path $metadata 'Windows.System.winmd')
    (Join-Path $metadata 'Windows.Storage.winmd')
    (Join-Path $metadata 'Windows.UI.winmd')
) | ForEach-Object { '/reference:' + $_ }

$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | ForEach-Object FullName
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$resources = @("/win32manifest:$manifest")
$icon = Join-Path $PSScriptRoot 'assets\PeripheralBattery.ico'
if (Test-Path -LiteralPath $icon -PathType Leaf) { $resources += "/win32icon:$icon" }
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 $resources "/out:$OutputPath" $references $sources
if ($LASTEXITCODE -ne 0) { throw 'Не вдалося зібрати застосунок.' }
