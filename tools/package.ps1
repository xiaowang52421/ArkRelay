#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [string] $MakeNsis
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content -LiteralPath "$root\Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$release = "ArkRelay-$version-win-x64"
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root "artifacts\$release" }
$output = [System.IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw "Output must be new, choose a new -OutputDirectory: $output" }
$payload = Join-Path $output 'ArkRelay'
$null = New-Item -ItemType Directory -Path $payload
$archive = Join-Path $output "$release.zip"

# Only publish into a fresh directory. Never copy from a running installation.
& dotnet publish "$root\src\ArkRelay" -c Release -r win-x64 --self-contained true -m:1 -o $payload `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:DebugType=None -p:DebugSymbols=false -p:PublishDocumentationFiles=false -p:UseSharedCompilation=false
if ($LASTEXITCODE) { throw 'dotnet publish failed' }
# The Windows ORT NuGet package also publishes C++ linker inputs as native assets.
Remove-Item -LiteralPath "$payload\onnxruntime.lib","$payload\onnxruntime_providers_shared.lib"
$docs = Join-Path $payload 'licenses'
$null = New-Item -ItemType Directory -Path $docs
Copy-Item -LiteralPath "$root\LICENSE","$root\README.md","$root\THIRD-PARTY.md" -Destination $payload
Copy-Item -LiteralPath "$root\data\README.md" -Destination "$payload\data"
$null = New-Item -ItemType Directory -Path "$payload\docs\images"
Copy-Item -LiteralPath "$root\docs\validation.md" -Destination "$payload\docs"
Copy-Item -LiteralPath "$root\docs\images\today.png","$root\docs\images\projection.png","$root\docs\images\week.png" -Destination "$payload\docs\images"
$assets = Get-Content -LiteralPath "$root\src\ArkRelay\obj\project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
function Get-PackagePath([string] $Id) {
    $key = @($assets.libraries.Keys | Where-Object { $_.StartsWith("$Id/", [StringComparison]::OrdinalIgnoreCase) })
    if ($key.Count -ne 1) { throw "Expected a single restore version for $Id" }
    foreach ($base in $assets.packageFolders.Keys) {
        $candidate = Join-Path $base $assets.libraries[$key[0]].path
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    throw "Missing package $Id"
}
$ort = Get-PackagePath 'Microsoft.ML.OnnxRuntime'
Copy-Item -LiteralPath "$ort\LICENSE" -Destination "$docs\ONNX-Runtime-LICENSE.txt"
Copy-Item -LiteralPath "$ort\ThirdPartyNotices.txt" -Destination "$docs\ONNX-Runtime-Notices.txt"
Copy-Item -LiteralPath "$root\licenses\Apache-2.0.txt" -Destination $docs
$wv = Get-PackagePath 'Microsoft.Web.WebView2'
Copy-Item -LiteralPath "$wv\LICENSE.txt" -Destination "$docs\WebView2-LICENSE.txt"
Copy-Item -LiteralPath "$wv\NOTICE.txt" -Destination "$docs\WebView2-NOTICE.txt"
$target = $assets.project.frameworks.Values | Select-Object -First 1
function Get-RuntimeDirectory([string] $Id) {
    $dep = @($target.downloadDependencies | Where-Object name -EQ $Id)
    if ($dep.Count -ne 1) { throw "Expected one runtime version for $Id" }
    $runtimeVersion = $dep[0].version.TrimStart('[').Split(',')[0]
    foreach ($base in $assets.packageFolders.Keys) {
        $candidate = Join-Path $base "$($Id.ToLowerInvariant())\$runtimeVersion"
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    throw "Missing runtime $Id"
}
$core = Get-RuntimeDirectory 'Microsoft.NETCore.App.Runtime.win-x64'
$desktop = Get-RuntimeDirectory 'Microsoft.WindowsDesktop.App.Runtime.win-x64'
Copy-Item -LiteralPath "$core\LICENSE.TXT" -Destination "$docs\dotnet-LICENSE.txt"
Copy-Item -LiteralPath "$core\THIRD-PARTY-NOTICES.TXT" -Destination "$docs\dotnet-THIRD-PARTY-NOTICES.txt"
Copy-Item -LiteralPath "$desktop\LICENSE" -Destination "$docs\WindowsDesktop-LICENSE.txt"
if ($MakeNsis) {
    $nsisRoot = Split-Path -Parent (Resolve-Path -LiteralPath $MakeNsis).Path
    Copy-Item -LiteralPath "$nsisRoot\COPYING" -Destination "$docs\NSIS-COPYING.txt"
}

$weights = ([xml](Get-Content -LiteralPath "$root\tools\TextModels.targets" -Raw)).Project.ItemGroup.TextModel
foreach ($weight in $weights) {
    $name = [IO.Path]::GetFileName($weight.Include)
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath "$payload\models\$name").Hash -ne $weight.Digest) {
        throw "Incorrect OCR weights: $name"
    }
}
foreach ($required in 'ArkRelay.exe','onnxruntime.dll','onnxruntime_providers_shared.dll','data\items.index.json') {
    if (!(Test-Path -LiteralPath "$payload\$required" -PathType Leaf)) { throw "Missing standalone file: $required" }
}
$files = @(Get-ChildItem -LiteralPath $payload -Force -File -Recurse | Sort-Object FullName)
foreach ($file in $files) {
    $relative = [IO.Path]::GetRelativePath($payload, $file.FullName)
    if ($relative -match '(^|\\)(UserData|MAA-.+|MaaLogs|\.git|profile\.json|history\.json|device\.json|adb\.exe|Maa.*\.dll|platform-tools|WebView2|resource|template)($|\\)' -or
        $relative -match '\.(log|bak|pdb|key|pem|whl|py|zip|lib)$') { throw "Private or unwanted file: $relative" }
}
[IO.Compression.ZipFile]::CreateFromDirectory($payload, $archive, [IO.Compression.CompressionLevel]::Optimal, $true)
$distributions = @($archive)
if ($MakeNsis) {
    $installer = Join-Path $output "$release-setup.exe"
    $uninstall = Join-Path $output 'uninstall-files.nsh'
    $lines = @(
        foreach ($file in $files) {
            $relative = [IO.Path]::GetRelativePath($payload, $file.FullName)
            'Delete "$INSTDIR\' + $relative + '"'
        }
        foreach ($dir in (Get-ChildItem -Directory -LiteralPath $payload -Recurse | Sort-Object FullName -Descending)) {
            'RMDir "$INSTDIR\' + [IO.Path]::GetRelativePath($payload, $dir.FullName) + '"'
        }
    )
    Set-Content -LiteralPath $uninstall -Value $lines -Encoding utf8BOM
    & $MakeNsis /V2 /INPUTCHARSET UTF8 "/DVERSION=$version" "/DSETUP=$installer" "/DPAYLOAD=$payload" `
        "/DAPPICON=$root\src\ArkRelay\ArkRelay.ico" "/DUNFILES=$uninstall" "$PSScriptRoot\setup.nsi"
    if ($LASTEXITCODE) { throw 'NSIS failed' }
    $distributions += $installer
}
$checks = foreach ($file in $distributions) {
    $digest = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    "$digest  $([IO.Path]::GetFileName($file))"
}
Set-Content -LiteralPath "$output\SHA256SUMS.txt" -Value $checks -Encoding ascii
$checks
