<#
.SYNOPSIS
  Builds the release ZIP: a self-contained single-file exe (no .NET install needed), the Japanese font,
  licenses and the user README. Output: artifacts\12ibt6-JapanesePatch-v<version>.zip (+ .sha256).
  Needs PowerShell 7: Windows PowerShell 5.1's Compress-Archive writes '\' into ZIP entry names.
#>
#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$name = "12ibt6-JapanesePatch-v$version"
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'
$stage = Join-Path $artifacts $name
$zip = Join-Path $artifacts "$name.zip"

Write-Host "== $name =="
& (Join-Path $PSScriptRoot 'fetch-font.ps1')

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish (Join-Path $root 'src\Ibt6JpPatch.App') -c Release -o $publish
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $stage 'data'), (Join-Path $stage 'licenses') | Out-Null
# Text files for end users get CRLF line endings, whatever line endings the checkout has (old Notepad shows LF as one line).
function Write-WindowsText([string]$Text, [string]$Destination, [bool]$Bom) {
    $crlf = $Text -replace "`r?`n", "`r`n"
    [System.IO.File]::WriteAllText($Destination, $crlf, (New-Object System.Text.UTF8Encoding($Bom)))
}

Copy-Item (Join-Path $publish '12ibt6-JapanesePatch.exe') $stage
Copy-Item (Join-Path $root 'third_party\noto-cjk\NotoSerifCJKjp-Regular.otf') (Join-Path $stage 'data')
foreach ($pair in @(
        @('third_party\noto-cjk\LICENSE', 'licenses\NotoSerifCJK-OFL.txt'),
        @('LICENSE', 'licenses\LICENSE.txt'),
        @('THIRD-PARTY-NOTICES.md', 'licenses\THIRD-PARTY-NOTICES.txt'))) {
    $text = Get-Content (Join-Path $root $pair[0]) -Raw -Encoding UTF8
    Write-WindowsText $text (Join-Path $stage $pair[1]) $false
}

# .NET runtime license + third-party notices, taken from the runtime pack that was bundled into the exe.
$assets = Get-Content (Join-Path $root 'src\Ibt6JpPatch.App\obj\project.assets.json') -Raw | ConvertFrom-Json
$deps = $assets.project.frameworks.PSObject.Properties.Value | ForEach-Object { $_.downloadDependencies } | Where-Object { $_ }
$runtime = $deps | Where-Object { $_.name -eq 'Microsoft.NETCore.App.Runtime.win-x64' } | Select-Object -First 1
if (-not $runtime) { throw 'runtime pack version not found in project.assets.json' }
$runtimeVersion = ($runtime.version -replace '[\[\]\s]', '').Split(',')[0]
$nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$pack = Join-Path $nuget "microsoft.netcore.app.runtime.win-x64\$runtimeVersion"
Copy-Item (Join-Path $pack 'LICENSE.TXT') (Join-Path $stage 'licenses\dotnet-LICENSE.txt')
Copy-Item (Join-Path $pack 'THIRD-PARTY-NOTICES.TXT') (Join-Path $stage 'licenses\dotnet-THIRD-PARTY-NOTICES.txt')
Write-Host ".NET runtime pack: $runtimeVersion"

# README for end users: UTF-8 with BOM so that every Notepad version shows Japanese correctly.
$readme = (Get-Content (Join-Path $root 'docs\README-dist.txt') -Raw -Encoding UTF8).Replace('{{VERSION}}', $version)
Write-WindowsText $readme (Join-Path $stage 'README.txt') $true

if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
"$hash  $name.zip" | Set-Content -Path "$zip.sha256" -Encoding ascii

Write-Host ''
Write-Host "ZIP   : $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
Write-Host "SHA256: $hash"
