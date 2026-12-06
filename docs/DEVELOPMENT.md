# Developing falconea Viridian Manager

How to build and release the app, how the source is organised, and how it works inside. For using the app, see the [README](../README.md).

## Building

No Visual Studio or .NET SDK is needed. `build.ps1` runs the C# compiler that ships with .NET Framework 4.x (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`):

```powershell
.\build.ps1    # produces bin\fvirmgr.exe
```

- **C# 5 only.** That compiler understands C# 5, so the code uses no newer syntax: no `?.`, no `$"…"` strings, no `nameof`, no expression-bodied members, no `out var`, and lambda parameters must not reuse an outer variable's name.
- **References** are the Framework's own assemblies (`System.Windows.Forms`, `System.Management`, `Microsoft.CSharp` for `dynamic`, …). Nothing comes from NuGet, and the RDP ActiveX control is used without generated interop assemblies, so the build output is a single `.exe`.
- **Generated file:** the build writes `bin\BuildInfo.g.cs` (ignored by git) with the version, the commit and the build time.
- **Embedded files:** the icon and logo from `assets/` are compiled into the exe (`/win32icon`, `/resource`). The manifest (`app.manifest`) asks for the highest available rights and declares DPI awareness.

## Versions and releases

- **Version:** the version is in `VERSION` (`MAJOR.MINOR.PATCH`). The About box, Explorer's *Properties → Details* and the error box all show it. The product version is `<version>+<commit>`, with `.modified` when the working tree differed from the commit.
- **CI** (`.github/workflows/build.yml`) builds every pull request and every push to `main` on `windows-latest` with Windows PowerShell 5.1, and keeps `fvirmgr.exe` as an artifact.
- **Releasing:**
  1. Raise `VERSION` in a pull request and merge it.
  2. Tag the merge: `git tag -a vX.Y.Z -m "…"` and `git push origin vX.Y.Z`.
  3. The workflow checks that the tag matches `VERSION`, builds the exe and publishes a GitHub release with `fvirmgr.exe` and `fvirmgr.exe.sha256`.
  4. It then pushes the Chocolatey package for the same exe (see below).
- **Chocolatey:** the package `viridian-manager` is made from `choco/`:
  - `choco\pack.ps1` (after `build.ps1`) puts `bin\fvirmgr.exe`, `LICENSE`, `NOTICE`, the install and uninstall scripts and a `VERIFICATION.txt` with the exe's checksum together in `bin\choco`, and packs `bin\viridian-manager.<VERSION>.nupkg`. The exe is inside the package; nothing is downloaded at install time.
  - Installing it makes Chocolatey's GUI shim `fvirmgr` and a Start menu shortcut for all users; uninstalling removes both.
  - CI packs it for every build and installs and uninstalls it on the runner. For a tag, the `chocolatey` job pushes it to the [Community Repository](https://community.chocolatey.org/packages/viridian-manager) with the repository secret `CHOCOLATEY_API_KEY` (the API key of the package's Chocolatey account); without the secret it only warns.
  - Every pushed version goes through Chocolatey's automatic checks (validator, verifier, VirusTotal), and until the package is trusted a moderator reviews it too, which can take days. The version appears on the site once approved. A version can't be pushed twice; a broken package is fixed with a new release.
- **Dependencies:** the workflow's actions are pinned by commit SHA, and Dependabot proposes updates monthly.

## Source

| File | What it does |
| --- | --- |
| `src/Program.cs` | Start-up and command line; one window per host, the app running while any is open |
| `src/MainForm.cs` | The window: VM list (filter, selection of several), refresh loop, split-view grid, header menus, hosts, what the console area says when no console is shown, keyboard shortcuts |
| `src/VmSession.cs` | One console per VM: connecting, reconnecting, enhanced session, full screen, scaling, the status overlay and the split-view caption |
| `src/RdpHost.cs` | ActiveX host for the RDP control and its COM event sink |
| `src/HyperV.cs` | WMI: list VMs, power actions, checkpoints, Ctrl+Alt+Del, typing text |
| `src/CheckpointsForm.cs` | The checkpoints window: the tree and its actions |
| `src/OtherUser.cs` | Opening a host as another account (Windows' credentials dialog, then the app again with network-only credentials) |
| `src/Dialogs.cs` | Dark message and confirmation boxes |
| `src/DarkControls.cs` | Buttons, check boxes and menus drawn readable on dark surfaces; the one-line text prompt |
| `src/Settings.cs` | What the app remembers between runs (`settings.ini`) |
| `src/Brand.cs` | Product name, the falconea palette (and its high-contrast replacement), icon, logo, title bar colour |
| `choco/` | The Chocolatey package: `viridian-manager.nuspec`, install and uninstall scripts, `VERIFICATION.txt` template, `pack.ps1`, the gallery icon |

## How it works

### Hyper-V through WMI

- **Namespace:** Hyper-V is managed only through its documented WMI provider, `root\virtualization\v2`. Connections use packet privacy, so traffic to a remote host is encrypted; Type clipboard sends keystrokes, often a password, through it.
- **Listing VMs:** `Msvm_ComputerSystem` (`SELECT *`, so a host without `EnhancedSessionModeState` doesn't fail the query). This namespace reports a paused VM as `EnabledState` 9 and a saved one as 6 (measured on Server 2025), not the documented 32768 and 32769; both are accepted.
- **Power:**
  - `Msvm_ComputerSystem.RequestStateChange`: 2 start/resume, 3 turn off, 6 save, 9 pause, 11 reset; 10 is refused.
  - `Msvm_ShutdownComponent.InitiateShutdown` / `InitiateReboot`. A shutdown component whose `OperationalStatus` isn't OK (12 = no contact) gets "use Turn off instead" rather than a request that would be ignored.
- **Checkpoints:**
  - `Msvm_VirtualSystemSnapshotService`: `CreateSnapshot`, `ApplySnapshot`, `DestroySnapshot`, `DestroySnapshotTree`.
  - Naming and renaming one is `Msvm_VirtualSystemManagementService.ModifySystemSettings` on its settings.
  - `CreateSnapshot` returns no `ResultingSnapshot` when it runs as a job. The new checkpoint is therefore found as the parent of the VM's own settings, which is also how the current checkpoint is shown.
- **Jobs:** every method that answers with a job is followed to its end. Its `PercentComplete` is passed on as progress, and a failed job's own error text is what the user sees.
- **Keyboard:**
  - Ctrl+Alt+Del is `Msvm_Keyboard.TypeCtrlAltDel`.
  - Type clipboard converts each character to scancodes with the host's keyboard layout (`VkKeyScanEx` / `MapVirtualKeyEx`) and sends them with `Msvm_Keyboard.TypeScancodes`, in batches that always end after a whole character (so stopping never leaves Shift held). `Msvm_Keyboard.TypeText` is not used, because Linux guests receive its characters as raw scancodes.
- **WQL:** values in queries are escaped (`Wql()`).

### Consoles

- **The control:** a console is the Windows Remote Desktop ActiveX control (`mstscax.dll`, `MsRdpClient9NotSafeForScripting`), driven late-bound through `dynamic`. The app neither ships nor modifies any Microsoft binaries.
- **Connection:** like `vmconnect.exe`, it connects to the host on port 2179 with the VM's GUID as `PCB` (`;EnhancedMode=1` for an enhanced session) and authentication service class *Microsoft Virtual Console Service*. It authenticates through CredSSP with the process's network identity and doesn't delegate credentials (`DisableCredentialsDelegation`).
- **Enhanced sessions:** `Msvm_ComputerSystem.EnhancedSessionModeState` says whether the guest offers one: 2 available, 3 forbidden by the host's policy, 6 not offered now. A host that doesn't report it is assumed to offer one.
  - When an enhanced session is asked for but not offered, the basic console is used, and the session switches when the state becomes 2.
  - An enhanced attempt that never connects falls back to the basic console.
- **Scaling:**
  - Smart sizing can only shrink the picture, so *Zoom to fit* enlarges it with the control's undocumented `ZoomLevel` setting (any percentage, up to 300 % verified).
  - `ZoomLevel` is rejected while smart sizing is on, so the app switches between the two.
  - An enhanced session follows the window's size through `UpdateSessionDisplaySettings`.
- **Full screen** is the control's own (`FullScreen`), with its connection bar. The bar's minimize button is hidden, because the control would ask the window to minimize.
- **Reconnecting:**
  - A connection that drops while the VM keeps running is reopened up to five times (after 2, 5, 10, 20 and 30 s).
  - The decision is made in `UpdateVm` from a refresh that happened *after* the drop, and only when the VM is running and no operation is under way on it. A save, shutdown or reset drops the console just before the VM's state says so, and reconnecting then would connect to a VM that is going away.
  - It never reconnects after a local disconnect, or for these extended reasons: replaced by another connection, denied, insufficient privileges, or the guest's user disconnecting.
- **Abandoned connection attempts:** disconnecting or disposing an RDP control while its connection attempt is still under way can block the UI thread until the attempt times out, and a host whose VM is stopping may never answer. Such a control is therefore hidden and disposed only when it reports that the attempt ended (`VmSession.Discard`). Connection timeouts are shortened to 20 s (single) and 30 s (overall).

### Other accounts

`OtherUser.Open` does what `runas /netonly` does:

1. `CredUIPromptForWindowsCredentials` (generic credentials) asks for the account.
2. `CredUnPackAuthenticationBuffer` unpacks it into unmanaged memory.
3. `CreateProcessWithLogonW(LOGON_NETCREDENTIALS_ONLY)` starts the app again for the host, with `--as=ACCOUNT` (display only) and `--near=X,Y,W,H` (window placement).

The new process runs as the user locally, while WMI and CredSSP use the given account on the network. The password never becomes a .NET string and is wiped right after the call. A bare user name is given the host's computer name (the first part of its DNS name) as its domain, because the host refuses an empty one.

Several processes may share `settings.ini`, so the recent hosts are read from the file before each change and written at once.

### Interface

- **Dark controls:** Windows Forms derives a disabled control's text colour from its background, which came out nearly invisible on the dark surfaces. Unavailable buttons, check boxes and menu items are therefore drawn by the app (`DarkControls.cs`), and so are the check marks in menus.
- **High contrast:** `Brand.HighContrast` is read at start. Every colour then maps to the system colour for the same role, and buttons, check boxes and menus are the system's own.
- **DPI:** the app is system-DPI-aware: it is drawn for the main display's scaling. Per-monitor scaling would need either a configuration file next to the exe (no longer a single file) or rescaling all pixel layouts at run time.

## Branding

The app is drawn in falconea's colours: the violet (`#B565F5`) and cyan (`#9FEFF0`) of the falcon in the logo, on an indigo-tinted near-black. Every colour is defined once in `src/Brand.cs`. The window, taskbar and `.exe` use `assets/falconea.ico`, and the header shows `assets/falconea-logo.png`. On Windows 11 and Server 2025 the title bar is drawn in the header's colour. Status colours keep their usual meaning: green running, amber paused or connecting, red disconnected.

The name, logo and icon are falconea's trademarks and are not covered by the Apache License. A modified build that is distributed has to replace them (`assets/` and `src/Brand.cs`).
