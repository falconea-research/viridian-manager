// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Threading;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    internal static class Program
    {
        /// <summary>Usage: fvirmgr.exe [hyper-v-host]  (defaults to the local machine)</summary>
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += OnThreadException;

            string host = args.Length > 0 ? args[0] : null;
            Application.Run(new MainForm(host));
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            MessageBox.Show(e.Exception.ToString(), Brand.NameAndVersion, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
