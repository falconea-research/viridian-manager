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
        public readonly List<RecentHost> RecentHosts = new List<RecentHost>();   // remote hosts, most recent first

        // The recent hosts are shared with the app's other processes (one per account a host is opened as),
        // so they are read from the file before each change and written at once.

        /// <summary>Puts a remote host, and the account it was opened as (null: the app's own), first in the recent hosts.</summary>
        public void AddRecentHost(string host, string user)
        {
            RefreshRecentHosts();
            var entry = new RecentHost(host, user);
            RecentHosts.RemoveAll(h => h.Same(entry));
            RecentHosts.Insert(0, entry);
            if (RecentHosts.Count > MaxRecentHosts) RecentHosts.RemoveRange(MaxRecentHosts, RecentHosts.Count - MaxRecentHosts);
            Save(false);
        }

        public void ForgetRecentHosts()
        {
            RecentHosts.Clear();
            Save(false);
        }

        /// <summary>Takes the recent hosts from the file, where another of the app's processes may have added some.</summary>
        public void RefreshRecentHosts()
        {
            AppSettings onDisk = Load();
            RecentHosts.Clear();
            RecentHosts.AddRange(onDisk.RecentHosts);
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

        /// <summary>Writes the settings. <paramref name="refreshRecent"/>: keep the recent hosts the file has (another process's).</summary>
        public void Save(bool refreshRecent = true)
        {
            if (refreshRecent) RefreshRecentHosts();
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
                        RecentHost entry = RecentHost.Parse(part);
                        if (entry != null && RecentHosts.Count < MaxRecentHosts) RecentHosts.Add(entry);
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

    /// <summary>A Hyper-V host opened lately, and the account it was opened as (null: the app's own Windows account).</summary>
    internal sealed class RecentHost
    {
        public readonly string Host;
        public readonly string User;

        public RecentHost(string host, string user)
        {
            Host = host;
            User = string.IsNullOrWhiteSpace(user) ? null : user.Trim();
        }

        /// <summary>"HV-HOST01", or "HV-HOST01 as CORP\hypervadmin".</summary>
        public string Label
        {
            get { return User == null ? Host : Host + " as " + User; }
        }

        public bool Same(RecentHost other)
        {
            return string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase)
                && string.Equals(User, other.User, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// In the file: "host", or "user@host". A user name may itself contain an @ (user@domain), a host
        /// name never does, so the host is what follows the last one. Windows user names have no commas.
        /// </summary>
        public override string ToString()
        {
            return User == null ? Host : User + "@" + Host;
        }

        public static RecentHost Parse(string text)
        {
            string s = text.Trim();
            int at = s.LastIndexOf('@');
            string host = at < 0 ? s : s.Substring(at + 1);
            string user = at < 0 ? null : s.Substring(0, at);
            if (host.Length == 0 || Uri.CheckHostName(host) == UriHostNameType.Unknown) return null;
            return new RecentHost(host, user);
        }
    }
}
