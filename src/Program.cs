// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    internal static class Program
    {
        private static WindowsContext windows;

        /// <summary>Usage: fvirmgr.exe [hyper-v-host]  (defaults to the local machine)</summary>
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += OnThreadException;

            windows = new WindowsContext();
            OpenWindow(args.Length > 0 ? args[0] : null, null);
            Application.Run(windows);
        }

        /// <summary>
        /// Opens a window on a Hyper-V host (null: this computer), or brings forward the one already open
        /// on it. A new window opens a little below and right of <paramref name="near"/> when given.
        /// </summary>
        public static void OpenWindow(string host, Form near)
        {
            string key = MainForm.HostKeyOf(host);
            foreach (MainForm open in windows.Windows)
            {
                if (open.HostKey != key) continue;
                if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
                open.Activate();
                return;
            }
            windows.Add(new MainForm(host, near));
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            MessageBox.Show(e.Exception.ToString(), Brand.NameAndVersion, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        /// <summary>Keeps the app running while any of its windows (one per host) is open.</summary>
        private sealed class WindowsContext : ApplicationContext
        {
            private readonly List<MainForm> open = new List<MainForm>();

            public IEnumerable<MainForm> Windows
            {
                get { return open.ToArray(); }
            }

            public void Add(MainForm form)
            {
                open.Add(form);
                form.FormClosed += delegate
                {
                    open.Remove(form);
                    if (open.Count == 0) ExitThread();
                };
                form.Show();
            }
        }
    }
}
