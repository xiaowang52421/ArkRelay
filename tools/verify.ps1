#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Engine,
    [string] $HomeImage,
    [string] $PackageExe,
    [string] $Screenshots
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
if ($HomeImage -and !$Engine) { throw 'HomeImage requires Engine' }
if ($PackageExe -and !$HomeImage) { throw 'PackageExe requires HomeImage and Engine' }
if ($Engine) { $Engine = (Resolve-Path -LiteralPath $Engine).Path }
if ($HomeImage) { $HomeImage = (Resolve-Path -LiteralPath $HomeImage).Path }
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
if ($Engine) {
    Invoke-ArkRelayCheck 'WindowsChecks' @($Engine)
    if ($HomeImage) {
        Invoke-ArkRelayCheck 'WindowsChecks' @($Engine, '--entries', $HomeImage)
        if ($PackageExe) {
            Invoke-ArkRelayCheck 'WindowsChecks' @($Engine, '--package', $PackageExe, $HomeImage)
        }
    }
}
