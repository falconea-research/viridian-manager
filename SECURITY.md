# Security policy

## Reporting a vulnerability

Please do not report security problems in public issues. Use GitHub's private
vulnerability reporting instead: open the repository's **Security** tab and choose
**Report a vulnerability**. We will acknowledge the report and keep you updated
while we work on a fix.

## Supported versions

Security fixes go into the latest release only.

## Security model in brief

- The app runs with the rights of the user who starts it and needs administrator
  rights or membership in **Hyper-V Administrators** on the Hyper-V host.
- Hyper-V is managed through WMI. Connections use packet privacy, so traffic to a
  remote host (including text sent with **Type clipboard**) is encrypted.
- VM consoles use the Windows Remote Desktop ActiveX control and authenticate with
  the current Windows identity through CredSSP. Credentials are not delegated to
  the host.
- A host opened as another account: Windows' own credentials dialog asks for it,
  and the app starts again with `CreateProcessWithLogonW(LOGON_NETCREDENTIALS_ONLY)`
  (what `runas /netonly` does), so the account is used on the network only. The
  password is passed in unmanaged memory, never becomes a .NET string, is wiped
  right after the process starts and is never stored; only the account's name is
  remembered (in the recent hosts).
