# Copyright (c) 2026 falconea
# SPDX-License-Identifier: Apache-2.0

# Makes the Chocolatey package bin\viridian-manager.<VERSION>.nupkg from bin\fvirmgr.exe.
# Run build.ps1 first. Needs Chocolatey (choco.exe).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = (Get-Content -LiteralPath (Join-Path $root 'VERSION') -Raw).Trim()
$out = Join-Path $root 'bin'
$exe = Join-Path $out 'fvirmgr.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "$exe was not found. Run build.ps1 first." }

# The package's folder is put together in bin\choco from choco\ and the build output.
$stage = Join-Path $out 'choco'
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
$tools = Join-Path $stage 'tools'
New-Item -ItemType Directory -Force $tools | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'viridian-manager.nuspec') -Destination $stage
Copy-Item -Path (Join-Path $PSScriptRoot 'tools\*') -Destination $tools
Copy-Item -LiteralPath $exe -Destination $tools
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $tools 'LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $root 'NOTICE') -Destination (Join-Path $tools 'NOTICE.txt')

# VERIFICATION.txt tells moderators which release the exe is from and its checksum.
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
$verification = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'VERIFICATION.txt') -Raw
$verification = $verification.Replace('{TAG}', "v$version").Replace('{SHA256}', $hash)
Set-Content -LiteralPath (Join-Path $tools 'VERIFICATION.txt') -Value $verification -Encoding UTF8

Get-ChildItem -LiteralPath $out -Filter 'viridian-manager.*.nupkg' | Remove-Item -Force
& choco pack (Join-Path $stage 'viridian-manager.nuspec') --version $version --outputdirectory $out --limit-output
if ($LASTEXITCODE -ne 0) { throw "choco pack failed (exit code $LASTEXITCODE)." }
Write-Host "Packed $(Join-Path $out "viridian-manager.$version.nupkg") (fvirmgr.exe SHA256 $hash)"
