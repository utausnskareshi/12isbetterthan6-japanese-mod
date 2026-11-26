<#
.SYNOPSIS
  Downloads the pinned Noto Serif CJK JP Regular (SIL OFL 1.1) used by the patch and verifies its SHA-256.
  The font is not stored in git; it is fetched from the official notofonts/noto-cjk repository.
#>
#Requires -Version 7.0
param(
    [string]$OutDir = (Join-Path $PSScriptRoot '..\third_party\noto-cjk')
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# notofonts/noto-cjk, tag "Serif2.003"
$commit = '9b0f1436e455d902de067a2501422e5dc71ad16b'
$url = "https://raw.githubusercontent.com/notofonts/noto-cjk/$commit/Serif/OTF/Japanese/NotoSerifCJKjp-Regular.otf"
$expected = 'D9854C7A8EF170B5A7932558856FD64EB8DE0B007CD823FED6F9F514AD2803D3'

New-Item -ItemType Directory -Force $OutDir | Out-Null
$dest = Join-Path $OutDir 'NotoSerifCJKjp-Regular.otf'

if ((Test-Path $dest) -and ((Get-FileHash $dest -Algorithm SHA256).Hash -eq $expected)) {
    Write-Host "Font already present: $dest"
    return
}

$tmp = "$dest.download"
Write-Host "Downloading $url"
Invoke-WebRequest -Uri $url -OutFile $tmp -UserAgent 'ibt6-jp-patch-build'
$actual = (Get-FileHash $tmp -Algorithm SHA256).Hash
if ($actual -ne $expected) {
    Remove-Item $tmp -Force
    throw "Font hash mismatch. expected $expected, got $actual"
}
Move-Item $tmp $dest -Force
Write-Host "Font OK: $dest"
