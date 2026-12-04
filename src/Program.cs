// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    internal static class Program
    {
        private static WindowsContext windows;

        /// <summary>
        /// The account this process uses on the network when it was started for one (see OtherUser), as
        /// "--as=" said it; null when it uses the Windows account it runs as. Only for showing.
        /// </summary>
        public static string NetworkUser { get; private set; }

        /// <summary>
        /// Usage: fvirmgr.exe [hyper-v-host]  (defaults to the local machine). OtherUser adds
        /// --as=ACCOUNT (shown in the window) and --near=X,Y,WIDTH,HEIGHT (where to open).
        /// </summary>
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += OnThreadException;

            string host = null;
            Rectangle near = Rectangle.Empty;
            foreach (string arg in args)
            {
                if (arg.StartsWith("--as=", StringComparison.OrdinalIgnoreCase))
                {
                    string user = arg.Substring(5).Trim();
                    NetworkUser = user.Length > 0 ? user : null;
                }
                else if (arg.StartsWith("--near=", StringComparison.OrdinalIgnoreCase)) near = ParseRectangle(arg.Substring(7));
                else if (host == null) host = arg;
            }

            windows = new WindowsContext();
            windows.Add(new MainForm(host, near));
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
            windows.Add(new MainForm(host, BoundsOf(near)));
        }

        /// <summary>A window's normal (not maximized) bounds, or empty for none.</summary>
        public static Rectangle BoundsOf(Form form)
        {
            if (form == null) return Rectangle.Empty;
            return form.WindowState == FormWindowState.Normal ? form.Bounds : form.RestoreBounds;
        }

        private static Rectangle ParseRectangle(string text)
        {
            int[] n;
            try
            {
                n = text.Split(',').Select(p => int.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
            }
            catch (FormatException) { return Rectangle.Empty; }
            catch (OverflowException) { return Rectangle.Empty; }
            return n.Length == 4 && n[2] > 0 && n[3] > 0 ? new Rectangle(n[0], n[1], n[2], n[3]) : Rectangle.Empty;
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
