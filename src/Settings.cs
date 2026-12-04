// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Falconea.ViridianManager
{
    /// <summary>
    /// What the app remembers between runs: the window, the VM list, the view options, which VMs use
    /// an enhanced session and the Hyper-V hosts opened lately. Kept as key=value lines in
    /// %APPDATA%\falconea\Viridian Manager\settings.ini. A missing or damaged file gives the defaults;
    /// a file that can't be written is left as it is. All windows share one instance (<see cref="Shared"/>).
    /// </summary>
    internal sealed class AppSettings
    {
        private const int MaxRecentHosts = 8;
        private static AppSettings shared;

        /// <summary>The settings every window reads and changes, loaded once.</summary>
        public static AppSettings Shared
        {
            get { return shared ?? (shared = Load()); }
        }

        public Rectangle WindowBounds = Rectangle.Empty;   // the window's normal (not maximized) bounds
        public bool Maximized;
        public int SidebarWidth = 260;
        public bool SidebarVisible = true;
        public bool ZoomToFit;
        public bool ShowStopped;
        public readonly HashSet<Guid> EnhancedVms = new HashSet<Guid>();
        public readonly List<string> RecentHosts = new List<string>();   // remote hosts, most recent first

        /// <summary>Puts a remote host first in the recent hosts and saves.</summary>
        public void AddRecentHost(string host)
        {
            RecentHosts.RemoveAll(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase));
            RecentHosts.Insert(0, host);
            if (RecentHosts.Count > MaxRecentHosts) RecentHosts.RemoveRange(MaxRecentHosts, RecentHosts.Count - MaxRecentHosts);
            Save();
        }

        private static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "falconea", "Viridian Manager", "settings.ini");
            }
        }

        public static AppSettings Load()
        {
            var settings = new AppSettings();
            string[] lines;
            try
            {
                string path = FilePath;
                if (!File.Exists(path)) return settings;
                lines = File.ReadAllLines(path);
            }
            catch (Exception)
            {
                return settings;   // an unreadable file must never stop the app
            }

            foreach (string line in lines)
            {
                int eq = line.IndexOf('=');
                if (eq <= 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                try
                {
                    settings.Apply(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
                }
                catch (FormatException) { }      // a damaged value keeps its default
                catch (OverflowException) { }
            }
            return settings;
        }

        public void Save()
        {
            var lines = new List<string>
            {
                "# falconea Viridian Manager settings. Delete this file to go back to the defaults.",
                "Window=" + string.Join(",", new[] { WindowBounds.X, WindowBounds.Y, WindowBounds.Width, WindowBounds.Height }
                    .Select(v => v.ToString(CultureInfo.InvariantCulture))),
                "Maximized=" + Bool(Maximized),
                "SidebarWidth=" + SidebarWidth.ToString(CultureInfo.InvariantCulture),
                "SidebarVisible=" + Bool(SidebarVisible),
                "ZoomToFit=" + Bool(ZoomToFit),
                "ShowStopped=" + Bool(ShowStopped),
                "EnhancedVms=" + string.Join(",", EnhancedVms.Select(id => id.ToString("D"))),
                "RecentHosts=" + string.Join(",", RecentHosts),
            };
            try
            {
                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(path, lines);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void Apply(string key, string value)
        {
            switch (key)
            {
                case "Window":
                {
                    int[] n = value.Split(',').Select(p => int.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
                    if (n.Length == 4 && n[2] > 0 && n[3] > 0) WindowBounds = new Rectangle(n[0], n[1], n[2], n[3]);
                    break;
                }
                case "Maximized": Maximized = ParseBool(value); break;
                case "SidebarWidth": SidebarWidth = int.Parse(value, CultureInfo.InvariantCulture); break;
                case "SidebarVisible": SidebarVisible = ParseBool(value); break;
                case "ZoomToFit": ZoomToFit = ParseBool(value); break;
                case "ShowStopped": ShowStopped = ParseBool(value); break;
                case "RecentHosts":
                {
                    foreach (string part in value.Split(','))
                    {
                        string host = part.Trim();
                        if (host.Length > 0 && Uri.CheckHostName(host) != UriHostNameType.Unknown && RecentHosts.Count < MaxRecentHosts)
                            RecentHosts.Add(host);
                    }
                    break;
                }
                case "EnhancedVms":
                {
                    foreach (string part in value.Split(','))
                    {
                        Guid id;
                        if (Guid.TryParse(part.Trim(), out id)) EnhancedVms.Add(id);
                    }
                    break;
                }
            }
        }

        private static bool ParseBool(string value)
        {
            return value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }

        private static string Bool(bool value)
        {
            return value ? "1" : "0";
        }
    }
}
