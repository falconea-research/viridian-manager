# falconea Viridian Manager

[![Build](https://github.com/falconea-research/viridian-manager/actions/workflows/build.yml/badge.svg)](https://github.com/falconea-research/viridian-manager/actions/workflows/build.yml)
[![License: Apache-2.0](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](LICENSE)

A small Windows app (`fvirmgr.exe`) that lists running Hyper-V VMs in a sidebar. Click a VM and its console opens on the right. (Viridian was Hyper-V's codename.)

> This is an independent project. It is not affiliated with, endorsed by or sponsored by Microsoft. See [Trademarks](#trademarks).

- The VM list on the left has a row for each running (or paused) VM. The list refreshes every 4 seconds: started VMs appear and stopped VMs disappear. Tick **Show stopped VMs** (bottom of the list) to list VMs that are off or saved too. A VM you turn off while its console is on screen stays there until you move to another VM. Typing the first letters of a VM's name in the list jumps to it.
- **Hosts:** under **VIRTUAL MACHINES** the list says which Hyper-V host it shows ("on this computer ▾"). A click on it lists this computer, the hosts opened lately and **Open another host…** (Ctrl+O). Each host opens in its own window, a little below and right of the one it was opened from; a host that is open already is brought forward. The app runs while any of its windows is open.
- **Another account:** for a host your Windows account may not manage, **Open a host as another user…** (Ctrl+Shift+O) — or **Connect as another user…**, which the console area offers when a host refuses access — asks for an account in Windows' own credentials dialog and opens the host again in a new process that uses the account on the network only, the way `runas /netonly /user:CORP\hypervadmin fvirmgr.exe HV-HOST01` does (that works too). WMI and the consoles both use it. Give the account as `DOMAIN\user`, `HOST\user` or `user@domain`; a bare user name is taken as one of the host's own accounts (`HOST\user`, HOST being the first part of the host's name — with an IP address, write HOST yourself). The password is neither kept nor stored; the recent hosts remember the account (and suggest it next time), and the window says which it is ("on HV-HOST01 as CORP\hypervadmin").
- **Filter:** the box under the host (Ctrl+F) narrows the list to VMs whose name contains what you type. It only hides rows: a VM it hides keeps its console. Enter opens the first VM listed, Down moves into the list, Esc clears the filter.
- **Several VMs at once:** Ctrl+click selects or unselects VMs, Shift+click a range, Ctrl+A every VM listed, Space the one at the cursor; Esc clears the selection. Selected rows are tinted with a cyan edge and the status line counts them. A right-click on one of them offers **Start**, **Shut down…**, **Save**, **Turn off…** and **Take checkpoint…** for all of them: each applies to the selected VMs it fits and says how many. They run side by side, each showing its own progress, and failures are reported together.
- The dot on each row shows the VM's state: green = running, amber = paused (or between states), blue = saved, an empty ring = off. The line under the name shows the console connection (connecting in amber, disconnected in red), or what is being done to the VM with how far it has got, as Hyper-V reports it ("Applying checkpoint… 45%"). The window's title names the active VM, so the taskbar and Alt+Tab do too.
- **Power ▾** (header, for the active VM) and a **right-click** on any VM in the list: **Start**, **Shut down…** and **Restart…** (asked of the guest through its shutdown integration service), **Save**, **Pause** / **Resume**, **Turn off…** (pulling the cord; on a saved VM it deletes the saved state) and **Reset…**. Actions that lose work ask first, in a box whose button names the action (**Turn off**, not *Yes*); Cancel is its default, so Enter doesn't do it by accident. A stopped VM's console area offers **Start** as well, and a console that is connecting offers **Cancel**. The right-click menu opens at once; its **Checkpoints** submenu fills in as soon as the checkpoints have been read.
- **Checkpoints ▾** (header) and the right-click menu's **Checkpoints**: **Manage checkpoints…** opens a window with the VM's checkpoints as a tree, as Hyper-V Manager shows them (each under the one it was taken from, the current one marked, and *Now* under it), what the selected one is, and buttons for everything below; F5 reads it again, F2 renames, Del deletes. The menus themselves offer **Take checkpoint…** (you name it), **Revert to** the current checkpoint, and every checkpoint in its tree with **Apply…**, **Rename…**, **Delete…** and, where other checkpoints were taken from it, **Delete with its subtree…**. The current checkpoint is in bold, a checkpoint that starts a branch has a ↳, and each one's submenu says when it was taken and from which checkpoint. A long straight chain of checkpoints stays level instead of stepping in at every checkpoint.
- Applying a checkpoint to a running or paused VM turns it off first (Hyper-V refuses otherwise) and starts it again afterwards: a checkpoint taken while running resumes where it was taken. A saved or off VM is left as the checkpoint leaves it.
- Drag the divider between the VM list and the consoles to resize the list. **View ▾ → Show VM list** hides the list so the consoles use the full window width, and brings it back.
- **Split view** (**View ▾**): click VMs in the list to add them to a tiled grid; clicking one that is already there makes it the *active* tile (violet border). Untick a VM's box in the list (or click ✕ on its tile) to remove it. Any number of VMs can be tiled; the grid picks the layout that makes the consoles as large as possible. Clicking inside a tile makes it active too, and the header buttons act on the active tile.
- Each VM keeps its own console connection, so switching VMs or leaving split view is instant and sessions stay connected in the background. The status line under the list counts them, **Console ▾ → Disconnect consoles not on screen** closes those in the background, and the right-click menu has **Disconnect console**. Moving through the list with the arrow keys opens the VM you stop on, not every VM you pass.
- The header: **Power ▾**, **Checkpoints ▾**, **Console ▾** (**Full screen**; **Enhanced session**, an RDP-based session with clipboard and a resolution that follows the window size; **Reconnect**; **Disconnect**), **Ctrl+Alt+Del**, **Type clipboard** and **View ▾** (**Show VM list**, **Split view**, **Zoom to fit**).
- **Full screen** (**Console ▾**) shows the active console on the whole screen, as vmconnect does: a bar at the top of the screen names the VM, and its restore button or Ctrl+Alt+Break brings the console back into the window. A basic console larger than the screen is shrunk to fit; an enhanced session takes the screen's resolution.
- **Enhanced session** is used when the guest offers one, which Hyper-V reports for each VM. Until it does (the guest is still starting, or rebooting) the basic console is shown, and the session switches to enhanced as soon as it can, like vmconnect. **Console ▾** says why it isn't available; where the host's Enhanced Session Mode Policy forbids it, it can't be ticked.
- A connection that drops while the VM keeps running (a guest reboot or log-off, a network hiccup) is reopened, up to five times with growing pauses, once a refresh made after the drop finds the VM running and nothing being done to it. A save, shutdown, reset or checkpoint being applied drops the console just before the VM's state says so; it is not reopened in the middle of one. Meanwhile the console offers **Reconnect now**. Likewise a VM that starts (or is restored from its saved state) while its console is on screen gets connected once it runs and the start has finished, because Hyper-V refuses a console sooner. It isn't reopened when you disconnected it, when the guest's user disconnected, or when another connection took over the VM's console. A connection attempt that is given up on (**Cancel**, or the VM stopping) is left to end on its own in the background, because closing the RDP control mid-attempt can freeze the window until the attempt times out.
- **Type clipboard** works like vmconnect's *Clipboard → Type clipboard text*: the clipboard text is typed into the VM as keystrokes. It works at login screens and in Linux consoles. Characters are translated with your keyboard layout, so the VM should use the same layout. Line breaks become Enter, and characters your layout can't produce are skipped (you're told how many). If Caps Lock is on inside the VM, letters come out with inverted case. In an enhanced session, use Ctrl+V instead, because the clipboard is shared there. While it types, the header shows how far it has got and the button reads **Stop typing**: it stops between characters, and what has been typed by then stays.
- The basic console is scaled down to fit the window or tile, keeping its aspect ratio. **View ▾ → Zoom to fit** also enlarges it to fill the available space (still keeping the aspect ratio). Enhanced sessions aren't affected, because they already match the window size.
- Keyboard shortcuts, while the keyboard is in the VM list or the header (a console sends every key to its VM, so click the list first): **Ctrl+1…9** opens the list's first to ninth VM (in split view it adds it to the grid or makes its tile active), **F11** shows the active console full screen, **Ctrl+B** hides or shows the VM list, **Ctrl+F** goes to the filter, **Ctrl+O** opens another host, **Ctrl+Shift+V** types the clipboard (and stops it), **F5** reads the VMs again. Inside a console, Ctrl+Alt+End is Ctrl+Alt+Del and Ctrl+Alt+Break leaves full screen.
- With Windows' high contrast on (when the app starts), the app uses the system's colours, buttons and menus instead of its own.
- When the VMs can't be read (no rights, the host can't be reached, Hyper-V isn't installed), the console area says why and what to do, with **Try again**. When no VM is running it offers **Show stopped VMs**.
- The app remembers the window's size and position (the first time it opens at 1440×920, or smaller to fit the screen), the VM list's width and whether it is shown, **Zoom to fit**, **Show stopped VMs**, which VMs use an enhanced session and the hosts opened lately. They are kept in `%APPDATA%\falconea\Viridian Manager\settings.ini`; delete the file to go back to the defaults.

## Requirements

- Windows 10 / 11 or Windows Server 2016 or later (developed and tested on Windows Server 2025), with .NET Framework 4.x and the Remote Desktop client (`mstscax.dll`), both part of Windows.
- A Hyper-V host: the local machine or a remote one reachable over WMI (DCOM) and on TCP port 2179.
- An administrator or a member of **Hyper-V Administrators** on the Hyper-V host.

## Download

Download `fvirmgr.exe` from the repository's [releases](https://github.com/falconea-research/viridian-manager/releases), or build it yourself (below). It is a single file you can copy anywhere; nothing is installed.

## Build

No Visual Studio or .NET SDK needed. It uses the C# compiler that ships with .NET Framework 4.x:

```powershell
.\build.ps1
```

Output: `bin\fvirmgr.exe` (a single file you can copy anywhere).

The version is in the `VERSION` file at the root of the repository. `build.ps1` reads it and the git commit it is built from, and generates `bin\BuildInfo.g.cs` with both. The version shows beside **VIRTUAL MACHINES** at the top of the VM list and in the logo's tooltip, and clicking either opens an About box with the version, the commit ("with local changes" when the working tree differed from it) and the build time. Explorer's *Properties → Details* shows the same, the product version as `<version>+<commit>`, and an unexpected error's message box names the version in its title. Built outside a git checkout, the commit is "unknown".

## Run

```powershell
.\bin\fvirmgr.exe            # local Hyper-V host
.\bin\fvirmgr.exe HV-HOST01  # a remote Hyper-V host
```

Run it as an administrator or as a member of **Hyper-V Administrators**. The manifest asks for the highest rights the user has, so an administrator sees a UAC prompt.

## How it works

- Hyper-V is managed only through its documented WMI provider (`root\virtualization\v2`), with packet privacy so traffic to a remote host is encrypted. VMs are enumerated with `Msvm_ComputerSystem`. This namespace reports a paused VM as `EnabledState` 9 and a saved one as 6 (measured on Server 2025), not the documented 32768 and 32769; both are accepted.
- Power actions are `Msvm_ComputerSystem.RequestStateChange` (2 start/resume, 3 turn off, 6 save, 9 pause, 11 reset; 10 is refused) and `Msvm_ShutdownComponent.InitiateShutdown` / `InitiateReboot`. A shutdown component whose `OperationalStatus` isn't OK (12 = no contact) gets "use Turn off instead" rather than a request that would be ignored.
- Checkpoints are `Msvm_VirtualSystemSnapshotService` (`CreateSnapshot`, `ApplySnapshot`, `DestroySnapshot`, `DestroySnapshotTree`). Naming and renaming one is `Msvm_VirtualSystemManagementService.ModifySystemSettings` on its settings. `CreateSnapshot` returns no `ResultingSnapshot` when it runs as a job, so the new checkpoint is found as the parent of the VM's own settings, which is also how the current checkpoint is shown. Every method that answers with a job is followed to its end, and a failed job's own error text is what you see.
- Unavailable buttons, check boxes and menu items are drawn by the app (`src/DarkControls.cs`), because Windows Forms derives the disabled text colour from the background and on these dark surfaces it came out nearly invisible.
- The console uses the Windows Remote Desktop ActiveX control (`mstscax.dll`) installed with Windows; the app neither ships nor modifies any Microsoft binaries. It connects to the host on port 2179 with the VM's GUID, the same way `vmconnect.exe` does. It authenticates as the current Windows user through CredSSP without delegating credentials to the host.
- Whether a VM's guest offers an enhanced session is `Msvm_ComputerSystem.EnhancedSessionModeState` (2 available, 3 forbidden by the host's policy, 6 not offered now); a host that doesn't report it is assumed to offer one. Full screen is the RDP control's own (`FullScreen`), with its connection bar; the bar's minimize button is hidden because the control would ask the window to minimize.
- Ctrl+Alt+Del is sent through the VM's synthetic keyboard (`Msvm_Keyboard.TypeCtrlAltDel`). You can also press Ctrl+Alt+End while the console has focus.
- The RDP control's smart sizing can only shrink the picture, so Zoom to fit enlarges it with the control's undocumented `ZoomLevel` setting (any percentage, up to 300% verified). ZoomLevel is rejected while smart sizing is on, so the app switches between the two.
- Type clipboard converts each character to scancodes with the host keyboard layout (`VkKeyScanEx` / `MapVirtualKeyEx`) and sends them with `Msvm_Keyboard.TypeScancodes`. `Msvm_Keyboard.TypeText` is not used because Linux guests receive its characters as raw scancodes.

## Source

| File | Purpose |
| --- | --- |
| `src/MainForm.cs` | Window layout, VM list (filter, selection of several), refresh loop, split-view grid, header menus, hosts, what the console area says when no console is shown |
| `src/Program.cs` | Start-up, one window per host |
| `src/OtherUser.cs` | Opening a host as another account (Windows' credentials dialog, then the app again with network-only credentials) |
| `src/VmSession.cs` | One console connection per VM: connect/disconnect, status overlay, scaling, split-view tile caption |
| `src/RdpHost.cs` | ActiveX host for the RDP control and its COM event sink |
| `src/HyperV.cs` | WMI: list VMs, power actions, checkpoints, send Ctrl+Alt+Del, type clipboard text |
| `src/Dialogs.cs` | The dark message and confirmation boxes |
| `src/CheckpointsForm.cs` | The checkpoints window: the tree and its actions |
| `src/DarkControls.cs` | Buttons, check boxes and menus drawn readable on the dark surfaces (including unavailable items and check marks); the checkpoint name prompt |
| `src/Settings.cs` | What the app remembers between runs (`settings.ini`) |
| `src/Brand.cs` | The product name, the falconea palette, the embedded icon and logo, the title bar colour |

## Branding

The app is drawn in falconea's colours: the violet (`#B565F5`) and cyan (`#9FEFF0`) of the falcon in the logo, on an indigo-tinted near-black. Every colour is defined once in `src/Brand.cs`. The window, taskbar and `.exe` use `assets/falconea.ico`, the header shows `assets/falconea-logo.png`, and on Windows 11 / Server 2025 the title bar is drawn in the header's colour. Status colours (green running, amber paused or connecting, red disconnected) keep their usual meaning.

## License

Copyright (c) 2026 falconea. The source code is licensed under the [Apache License 2.0](LICENSE); see also [NOTICE](NOTICE).

The falconea name, logo and icon (the files in `assets/`) are trademarks of falconea and are not covered by the Apache License. If you distribute a modified build, replace them (`assets/` and `src/Brand.cs`).

## Trademarks

Microsoft, Windows and Hyper-V are trademarks of the Microsoft group of companies. They are used here only to say what this tool works with. This project is not affiliated with, endorsed by or sponsored by Microsoft.

## Security

See [SECURITY.md](SECURITY.md) for how to report a vulnerability.
