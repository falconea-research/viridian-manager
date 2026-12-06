# falconea Viridian Manager

[![Build](https://github.com/falconea-research/viridian-manager/actions/workflows/build.yml/badge.svg)](https://github.com/falconea-research/viridian-manager/actions/workflows/build.yml)
[![Latest release](https://img.shields.io/github/v/release/falconea-research/viridian-manager)](https://github.com/falconea-research/viridian-manager/releases/latest)
[![License: Apache-2.0](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](LICENSE)

**All your Hyper-V virtual machines in one window.** A lightweight console manager for Hyper-V: a list of VMs on the left, their consoles on the right, side by side if you like, with power and checkpoint actions a right-click away. One small `.exe`, nothing to install.

![falconea Viridian Manager in split view: the VM list on the left, filtered to the domain controllers, and their four consoles in a grid](docs/screenshot.png)

*Viridian was Hyper-V's codename.*

> This is an independent project, not affiliated with, endorsed by or sponsored by Microsoft. See [Trademarks](#trademarks).

## Features

- **Every console in one window.** Click a VM to open its console. Consoles stay connected in the background, so switching between VMs is instant.
- **Split view.** Tile any number of consoles in a grid that makes each as large as possible.
- **Full screen and enhanced sessions**, as in vmconnect. An enhanced session (shared clipboard, audio, resolution that follows the window) is used when the guest offers one, with the basic console until then.
- **Power actions:** start, shut down, restart, save, pause, turn off, reset.
- **Checkpoints:** take, apply, rename and delete them from a menu, or in a tree like Hyper-V Manager's.
- **Several VMs at once:** select a few and start, shut down, save, turn off or checkpoint them together.
- **Remote hosts:** one window per Hyper-V host, recent hosts a click away, and any host can be opened as another Windows account.
- **Type clipboard:** types text into the VM as keystrokes, at login screens and in Linux consoles too.
- **Resilient consoles:** they reconnect after a guest reboot or a network hiccup, and wait for a VM that is starting or being restored.
- **Remembers your setup:** the window, the view, enhanced sessions per VM and recent hosts.
- **Dark interface** in falconea's colours that follows Windows' high contrast setting.

## Getting started

### Requirements

- Windows 10 or 11, or Windows Server 2016 or later (developed and tested on Windows Server 2025). .NET Framework 4.x and the Remote Desktop client are part of Windows.
- An account that is an administrator or a member of **Hyper-V Administrators** on the Hyper-V host.
- For a remote host: WMI (DCOM) and TCP port 2179 (the port vmconnect uses) must be reachable.

### Install with Chocolatey

```powershell
choco install viridian-manager     # in an elevated shell
```

This puts `fvirmgr` on the PATH and *falconea Viridian Manager* in the Start menu. `choco upgrade viridian-manager` updates it, and `choco uninstall viridian-manager` removes it (your settings stay).

### Or download

Download `fvirmgr.exe` from the [latest release](https://github.com/falconea-research/viridian-manager/releases/latest). It is a single file you can copy anywhere; nothing is installed.

Each release also has `fvirmgr.exe.sha256`. To check the download:

```powershell
(Get-FileHash .\fvirmgr.exe -Algorithm SHA256).Hash   # compare with fvirmgr.exe.sha256 (case doesn't matter)
```

The executable isn't code-signed. Windows SmartScreen may say *Windows protected your PC* the first time; choose **More info → Run anyway**.

### Run

```powershell
fvirmgr.exe              # Hyper-V on this computer
fvirmgr.exe HV-HOST01    # a remote Hyper-V host
```

The app asks for the highest rights your account has, so an administrator sees a UAC prompt.

## Using it

### The VM list

The list shows the host's running and paused VMs and refreshes every 4 seconds. Tick **Show stopped VMs** to see VMs that are off or saved too. The dot shows each VM's state:

| Dot | State |
| --- | --- |
| 🟢 green | running |
| 🟡 amber | paused, or between states |
| 🔵 blue | saved |
| ○ ring | off |

The line under a VM's name shows its console connection, or what is being done to it and how far it has got (*Applying checkpoint… 45%*).

- **Filter** (Ctrl+F): type part of a name to narrow the list. VMs it hides keep their consoles.
- **Right-click** a VM for its power actions, its checkpoints and *Disconnect console*.
- **Resize** the list by dragging its edge, or hide it with **View ▾ → Show VM list** (Ctrl+B).

### Consoles

- **Split view** (**View ▾**): VMs you click are added to a grid of tiles. Clicking a VM already there makes its tile the active one; untick it in the list, or click ✕ on its tile, to remove it. The header's buttons act on the active tile.
- **Full screen** (**Console ▾**, F11): the console fills the screen, with a bar at the top to come back; Ctrl+Alt+Break works too.
- **Enhanced session** (**Console ▾**): used when the guest offers one. Until then the basic console is shown, and the console switches over by itself. The menu says why it isn't available, and the choice is remembered per VM.
- **Zoom to fit** (**View ▾**): a basic console is always shrunk to fit its area; this enlarges it too, keeping the aspect ratio.
- **Ctrl+Alt+Del** (header button), or Ctrl+Alt+End inside the console.
- **Type clipboard** (header button, Ctrl+Shift+V): types the clipboard's text into the VM with your keyboard layout, so the VM should use the same layout. Characters your layout can't type are skipped, and you're told how many. While it types, the button reads **Stop typing**. In an enhanced session, paste with Ctrl+V instead.
- **Reconnecting:** if a console drops while the VM keeps running (a guest reboot or log-off, a network hiccup), it reconnects by itself. It doesn't when you disconnected it or when someone else took the console over. A VM that starts, or is restored from its saved state, while its console is on screen gets connected once it is running.
- **Background consoles:** each VM you looked at keeps its connection. **Console ▾ → Disconnect consoles not on screen** closes the rest.

### Power and checkpoints

**Power ▾** (for the active VM) and the right-click menu offer **Start**, **Shut down…**, **Restart…**, **Save**, **Pause** / **Resume**, **Turn off…** and **Reset…**. Shut down and Restart ask the guest through its integration services; Turn off pulls the plug. Anything that loses work asks first; the confirmation's button names the action, and Cancel is the default.

**Checkpoints ▾** offers **Take checkpoint…**, **Revert…**, and every checkpoint with **Apply…**, **Rename…** and **Delete…**. **Manage checkpoints…** shows them as a tree, each under the one it was taken from, with the current one marked and *Now* below it. Applying a checkpoint to a running VM turns it off first and starts it again afterwards, so a checkpoint taken while it ran resumes where it was.

### Several VMs at once

Select VMs with **Ctrl+click** (one at a time) or **Shift+click** (a range), or **Ctrl+A** for all VMs listed. Right-click one of them to **Start**, **Shut down…**, **Save**, **Turn off…** or **Take checkpoint…** them all. Each action applies to the VMs it fits and says how many. They run side by side, and any failures are reported together. **Esc** clears the selection.

### Other hosts and accounts

The line under **VIRTUAL MACHINES** shows the host the list is from (*on this computer ▾*). Click it to open:

- **This computer** or a **recent host**;
- **Open another host…** (Ctrl+O);
- **Open a host as another user…** (Ctrl+Shift+O), for a host your Windows account can't manage.

Each host opens in its own window.

To use another account, Windows asks for its name and password, and the app opens the host again using that account on the network only, as `runas /netonly` does. WMI and the consoles both use the account, and the window says which account it is. Give the account as `DOMAIN\user`, `HOST\user` or `user@domain`. A bare user name means one of the host's own accounts. The password is never stored; the recent hosts remember only the account's name. When a host refuses access, the app offers **Connect as another user…** right there.

## Keyboard shortcuts

These work while the keyboard is in the VM list or the header. A console sends every key to its VM, so click the list first.

| Shortcut | Action |
| --- | --- |
| Ctrl+1 … Ctrl+9 | Open the 1st … 9th VM in the list (in split view: add it, or make its tile active) |
| Ctrl+F | Filter the list |
| Ctrl+B | Hide or show the VM list |
| F11 | Show the active console full screen |
| Ctrl+Shift+V | Type the clipboard into the VM (again: stop) |
| F5 | Refresh the list |
| Ctrl+O | Open another host |
| Ctrl+Shift+O | Open a host as another user |
| Ctrl+click, Shift+click, Ctrl+A, Space | Select VMs for an action on several |
| Esc | Clear the filter or the selection |

Inside a console: **Ctrl+Alt+End** sends Ctrl+Alt+Del, and **Ctrl+Alt+Break** leaves full screen. In the checkpoints window: **F5** refreshes, **F2** renames, **Del** deletes.

## Troubleshooting

**"Access denied"**: your account isn't an administrator or a member of Hyper-V Administrators on the host. Use **Connect as another user…**, or add the account to Hyper-V Administrators there.

**A remote host "can't be reached"**: check the host name and the network, and that the host's firewall allows remote WMI (the *Windows Management Instrumentation (WMI)* rules) and TCP port 2179.

**Enhanced session isn't available**: the guest has to support it (Windows with Remote Desktop Services, or Linux with xrdp configured for Hyper-V), and the host has to allow it: `Set-VMHost -EnableEnhancedSessionMode $true`. **Console ▾** says which of the two is missing.

**The account isn't accepted**: write it with its domain, `HOST\user` or `DOMAIN\user`. A bare user name only works when the host is given by name (its first part is taken as the computer name), not by IP address.

**The window looks soft on a second monitor**: the app is drawn for the main display's scaling. On a monitor with different scaling, Windows stretches it. It is sharp on the main display, or when all displays use the same scaling.

**Start over**: delete `%APPDATA%\falconea\Viridian Manager\settings.ini` to go back to the default settings.

## Settings and privacy

The app remembers the window's size and position, the VM list's width and visibility, *Zoom to fit*, *Show stopped VMs*, which VMs use an enhanced session, and recent hosts with the accounts they were opened as (never passwords). All of it is in `%APPDATA%\falconea\Viridian Manager\settings.ini`.

The app talks only to the Hyper-V hosts you open: no telemetry, no update checks, nothing else. WMI traffic to remote hosts is encrypted (packet privacy), and console logins aren't delegated to the host. More in [SECURITY.md](SECURITY.md).

## Building from source

No Visual Studio or .NET SDK needed. The build uses the C# compiler that comes with Windows' .NET Framework:

```powershell
.\build.ps1    # produces bin\fvirmgr.exe
```

How releases are made, how the code is organised and how the app works inside: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

## Security

Please report vulnerabilities privately, as described in [SECURITY.md](SECURITY.md).

## License

Copyright © 2026 falconea. The source code is licensed under the [Apache License 2.0](LICENSE); see also [NOTICE](NOTICE).

The falconea name, logo and icon (the files in `assets/`) are trademarks of falconea and are not covered by the Apache License. If you distribute a modified build, replace them (`assets/` and `src/Brand.cs`).

## Trademarks

Microsoft, Windows and Hyper-V are trademarks of the Microsoft group of companies. They are used here only to say what this tool works with. This project is not affiliated with, endorsed by or sponsored by Microsoft.
