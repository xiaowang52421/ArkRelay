#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $ReplayFrames,
    [string] $PackageExe,
    [string] $Screenshots
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
if ($ReplayFrames) { $ReplayFrames = (Resolve-Path -LiteralPath $ReplayFrames).Path }
if ($PackageExe) { $PackageExe = (Resolve-Path -LiteralPath $PackageExe).Path }
if ($Screenshots) { $Screenshots = [IO.Path]::GetFullPath($Screenshots) }

function Invoke-ArkRelayCheck([string] $Project, [string[]] $Options) {
    & dotnet run -c Release --no-build --project "$root\tests\ArkRelay.$Project" -- @Options
    if ($LASTEXITCODE) { throw "ArkRelay.$Project failed ($LASTEXITCODE)" }
}

& dotnet build "$root\ArkRelay.slnx" -c Release -m:1 -p:UseSharedCompilation=false --nologo
if ($LASTEXITCODE) { throw 'Build failed' }
Invoke-ArkRelayCheck 'Checks' @()
$desktopOptions = if ($Screenshots) { @($Screenshots) }
Invoke-ArkRelayCheck 'DesktopChecks' $desktopOptions
Invoke-ArkRelayCheck 'WindowsChecks' @()
if (!$PackageExe) {
    $PackageExe = Join-Path $root 'src\ArkRelay\bin\Release\net10.0-windows\win-x64\ArkRelay.exe'
}
Invoke-ArkRelayCheck 'WindowsChecks' @('--package', $PackageExe)
if ($ReplayFrames) {
    foreach ($mode in 'daily','fixed','supplies','scan','imports','short','stop') {
        Invoke-ArkRelayCheck 'WindowsChecks' @('--replay', $PackageExe, $ReplayFrames, $mode)
    }
}
