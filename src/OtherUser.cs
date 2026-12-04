// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    internal enum OtherUserResult { Opened, Cancelled, Failed }

    /// <summary>
    /// Opens a Hyper-V host as another Windows account, the way "runas /netonly /user:… fvirmgr.exe host"
    /// does: Windows' own credentials dialog asks for the account, and the app starts again for that host
    /// in a new process that runs as you on this computer but uses the account for everything on the
    /// network (WMI and the consoles). The password goes from the dialog to Windows in unmanaged memory,
    /// is never kept and never becomes a .NET string, and is wiped as soon as the process has started.
    /// </summary>
    internal static class OtherUser
    {
        private const int CREDUIWIN_GENERIC = 0x1;
        private const int ERROR_CANCELLED = 1223;
        private const int LOGON_NETCREDENTIALS_ONLY = 2;
        private const int MaxUserName = 513, MaxDomain = 337, MaxPassword = 257;   // characters, with the terminating null

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDUI_INFO
        {
            public int cbSize;
            public IntPtr hwndParent;
            public string pszMessageText;
            public string pszCaptionText;
            public IntPtr hbmBanner;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess, hThread;
            public int dwProcessId, dwThreadId;
        }

        [DllImport("credui.dll", CharSet = CharSet.Unicode)]
        private static extern int CredUIPromptForWindowsCredentials(ref CREDUI_INFO uiInfo, int authError, ref uint authPackage,
            IntPtr inAuthBuffer, uint inAuthBufferSize, out IntPtr outAuthBuffer, out uint outAuthBufferSize, ref bool save, int flags);

        [DllImport("credui.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredPackAuthenticationBuffer(int flags, string userName, string password,
            IntPtr packedCredentials, ref int packedCredentialsSize);

        [DllImport("credui.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredUnPackAuthenticationBuffer(int flags, IntPtr authBuffer, uint authBufferSize,
            StringBuilder userName, ref int maxUserName, StringBuilder domainName, ref int maxDomainName,
            IntPtr password, ref int maxPassword);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessWithLogonW(string userName, string domain, IntPtr password, int logonFlags,
            string applicationName, StringBuilder commandLine, int creationFlags, IntPtr environment, string currentDirectory,
            ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("ole32.dll")]
        private static extern void CoTaskMemFree(IntPtr ptr);

        /// <summary>
        /// Asks for an account (suggesting <paramref name="suggestedUser"/>) and opens <paramref name="host"/>
        /// as it in a new process, its window placed beside <paramref name="near"/>. <paramref name="error"/>
        /// says why it failed.
        /// </summary>
        public static OtherUserResult Open(IWin32Window owner, string host, string suggestedUser, Rectangle near, out string error)
        {
            error = null;
            var info = new CREDUI_INFO
            {
                cbSize = Marshal.SizeOf(typeof(CREDUI_INFO)),
                hwndParent = owner == null ? IntPtr.Zero : owner.Handle,
                pszCaptionText = "Open " + host + " as another user",
                pszMessageText = "The account to manage Hyper-V on " + host + " with: DOMAIN\\user for a domain account, or HOST\\user " +
                                 "(or just the user name) for one of the host's own. The app opens again for this host and uses the account " +
                                 "on the network only, like runas /netonly.",
            };

            IntPtr inBuffer = IntPtr.Zero;
            int inSize = 0;
            if (!string.IsNullOrEmpty(suggestedUser))
            {
                // The account last used for this host, already filled in (with no password).
                CredPackAuthenticationBuffer(0, suggestedUser, "", IntPtr.Zero, ref inSize);
                if (inSize > 0)
                {
                    inBuffer = Marshal.AllocCoTaskMem(inSize);
                    if (!CredPackAuthenticationBuffer(0, suggestedUser, "", inBuffer, ref inSize))
                    {
                        Marshal.FreeCoTaskMem(inBuffer);
                        inBuffer = IntPtr.Zero;
                        inSize = 0;
                    }
                }
            }

            uint package = 0;
            bool save = false;
            IntPtr outBuffer;
            uint outSize;
            int rc = CredUIPromptForWindowsCredentials(ref info, 0, ref package, inBuffer, (uint)inSize,
                out outBuffer, out outSize, ref save, CREDUIWIN_GENERIC);
            if (inBuffer != IntPtr.Zero) Marshal.FreeCoTaskMem(inBuffer);
            if (rc == ERROR_CANCELLED) return OtherUserResult.Cancelled;
            if (rc != 0)
            {
                error = new Win32Exception(rc).Message;
                return OtherUserResult.Failed;
            }

            IntPtr password = Marshal.AllocHGlobal(MaxPassword * 2);
            try
            {
                var userName = new StringBuilder(MaxUserName);
                var domainName = new StringBuilder(MaxDomain);
                int userLength = MaxUserName, domainLength = MaxDomain, passwordLength = MaxPassword;
                if (!CredUnPackAuthenticationBuffer(0, outBuffer, outSize, userName, ref userLength,
                        domainName, ref domainLength, password, ref passwordLength))
                {
                    error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return OtherUserResult.Failed;
                }

                string user = userName.ToString().Trim(), domain = domainName.ToString().Trim();
                if (user.Length == 0)
                {
                    error = "No user name was given.";
                    return OtherUserResult.Failed;
                }
                if (domain.Length == 0)
                {
                    int slash = user.IndexOf('\\');
                    if (slash > 0)
                    {
                        domain = user.Substring(0, slash);
                        user = user.Substring(slash + 1);
                    }
                }
                if (domain.Length == 0 && !user.Contains("@"))
                {
                    // A bare name is one of the host's own accounts. Windows doesn't work that out from an
                    // empty domain (the host refuses it), so the host's computer name is given: the first
                    // part of its DNS name. An IP address doesn't tell it.
                    if (Uri.CheckHostName(host) != UriHostNameType.Dns)
                    {
                        error = "Enter the account with its domain: HOST\\" + user + " for one of the host's own accounts " +
                                "(HOST being its computer name), or DOMAIN\\" + user + " for a domain account.";
                        return OtherUserResult.Failed;
                    }
                    domain = host.Split('.')[0].ToUpperInvariant();
                }
                string display = domain.Length > 0 ? domain + "\\" + user : user;
                string domainArg = domain.Length > 0 ? domain : null;   // user@domain names its domain itself; Windows wants none then

                string exe = Application.ExecutablePath;
                var commandLine = new StringBuilder();
                commandLine.Append('"').Append(exe).Append("\" ").Append(host)
                           .Append(" \"--as=").Append(display).Append('"');
                if (!near.IsEmpty)
                    commandLine.Append(" --near=").Append(string.Join(",", new[] { near.X, near.Y, near.Width, near.Height }
                        .Select(v => v.ToString(CultureInfo.InvariantCulture))));

                var startup = new STARTUPINFO { cb = Marshal.SizeOf(typeof(STARTUPINFO)) };
                PROCESS_INFORMATION process;
                if (!CreateProcessWithLogonW(user, domainArg, password, LOGON_NETCREDENTIALS_ONLY, exe, commandLine,
                        0, IntPtr.Zero, null, ref startup, out process))
                {
                    error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return OtherUserResult.Failed;
                }
                CloseHandle(process.hThread);
                CloseHandle(process.hProcess);
                return OtherUserResult.Opened;
            }
            finally
            {
                Wipe(password, MaxPassword * 2);
                Marshal.FreeHGlobal(password);
                Wipe(outBuffer, (int)outSize);
                CoTaskMemFree(outBuffer);
            }
        }

        private static void Wipe(IntPtr memory, int bytes)
        {
            if (memory == IntPtr.Zero || bytes <= 0) return;
            Marshal.Copy(new byte[bytes], 0, memory, bytes);
        }
    }
}
