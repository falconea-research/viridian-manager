# Copyright (c) 2026 falconea
# SPDX-License-Identifier: Apache-2.0

$ErrorActionPreference = 'Stop'

# Chocolatey removes the package folder and the shim; the Start menu entry is the package's own.
# The app's settings (%APPDATA%\falconea\Viridian Manager) are the user's and stay.
$shortcut = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'falconea Viridian Manager.lnk'
if (Test-Path -LiteralPath $shortcut) { Remove-Item -LiteralPath $shortcut -Force }
