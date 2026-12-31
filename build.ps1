# Збирає PeripheralBattery.exe компілятором C# 5 із .NET Framework, який уже є у Windows.
# -Tests додає tests\*.cs і робить точкою входу TestProgram: тести бачать internal-члени без окремої збірки.
param(
    [string]$OutputPath = (Join-Path $PSScriptRoot 'PeripheralBattery.exe'),
    [switch]$Tests
)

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

$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -Recurse | ForEach-Object FullName)
if ($Tests) {
    $sources += @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests') -Filter '*.cs' -Recurse | ForEach-Object FullName)
}

# Версію задає AssemblyVersion у src\App\Program.cs. Маніфест має збігатися з нею.
$program = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\App\Program.cs') -Raw -Encoding UTF8
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$assemblyVersion = [regex]::Match($program, 'AssemblyVersion\("([\d.]+)"\)').Groups[1].Value
$manifestVersion = [regex]::Match((Get-Content -LiteralPath $manifest -Raw), 'name="PeripheralBattery" version="([\d.]+)"').Groups[1].Value
if (-not $assemblyVersion -or $assemblyVersion -ne $manifestVersion) {
    throw "Версії не збігаються: Program.cs має '$assemblyVersion', app.manifest має '$manifestVersion'."
}

$resources = @("/win32manifest:$manifest")
$icon = Join-Path $PSScriptRoot 'assets\PeripheralBattery.ico'
if (Test-Path -LiteralPath $icon -PathType Leaf) { $resources += "/win32icon:$icon" }
$target = if ($Tests) { @('/target:exe', '/main:TestProgram') } else { @('/target:winexe', '/main:Program') }
New-Item -Path (Split-Path -Parent $OutputPath) -ItemType Directory -Force | Out-Null
& $compiler /nologo $target /platform:anycpu /optimize+ /warn:4 /codepage:65001 $resources "/out:$OutputPath" $references $sources
if ($LASTEXITCODE -ne 0) { throw 'Не вдалося зібрати застосунок.' }
