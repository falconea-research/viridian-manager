# Copyright (c) 2026 falconea
# SPDX-License-Identifier: Apache-2.0

$ErrorActionPreference = 'Stop'
$toolsDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$exe = Join-Path $toolsDir 'fvirmgr.exe'

# Chocolatey puts a shim for fvirmgr.exe on the PATH. This file makes it a window app's shim,
# which returns at once instead of holding the console until the app is closed.
New-Item -ItemType File -Force -Path "$exe.gui" | Out-Null

# A Start menu entry for everyone on the computer.
$shortcut = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'falconea Viridian Manager.lnk'
Install-ChocolateyShortcut -ShortcutFilePath $shortcut -TargetPath $exe -WorkingDirectory $toolsDir `
    -Description 'Console manager for Hyper-V virtual machines'
