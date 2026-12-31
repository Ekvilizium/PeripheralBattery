# Збирає й запускає тести. Код завершення 0 означає, що всі тести пройшли.
$ErrorActionPreference = 'Stop'
$output = Join-Path $PSScriptRoot 'bin\PeripheralBattery.Tests.exe'
& (Join-Path $PSScriptRoot 'build.ps1') -OutputPath $output -Tests
& $output
exit $LASTEXITCODE
