// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    /// <summary>
    /// falconea's look: the violet and cyan of the falcon in the logo, on an indigo-tinted near-black.
    /// Every colour the app draws comes from here, so the palette is changed in one place.
    /// </summary>
    internal static class Brand
    {
        /// <summary>
        /// Windows' high contrast is on: the app's own colours give way to the system's, which the user
        /// chose to read by. Read at start; a change takes effect when the app is started again.
        /// </summary>
        public static readonly bool HighContrast = SystemInformation.HighContrast;

        public const string ProductName = "falconea Viridian Manager";

        /// <summary>The release, from the VERSION file at the root of the repository (build.ps1 reads it).</summary>
        public static string Version { get { return BuildInfo.Version; } }

        /// <summary>"falconea Viridian Manager 1.0.0"</summary>
        public static string NameAndVersion { get { return ProductName + " " + Version; } }

        /// <summary>What the About box says: the release, the commit it was built from, and when.</summary>
        public static string BuildDetails
        {
            get
            {
                string commit = string.IsNullOrEmpty(BuildInfo.Commit)
                    ? "unknown (built outside a git checkout)"
                    : BuildInfo.Commit + (BuildInfo.Modified ? " with local changes" : "");
                return "Version " + BuildInfo.Version + "\n" +
                       "Commit " + commit + "\n" +
                       "Built " + BuildInfo.Built;
            }
        }

        // The falcon's two colours (sampled from the logo).
        public static readonly Color Violet = Color.FromArgb(181, 101, 245);   // #B565F5
        public static readonly Color Cyan = Color.FromArgb(159, 239, 240);     // #9FEFF0

        // Surfaces, darkest first.
        public static readonly Color ConsoleBack = Color.FromArgb(11, 9, 18);       // #0B0912
        public static readonly Color SplitterBack = Color.FromArgb(18, 15, 28);     // #120F1C
        public static readonly Color SidebarBack = Color.FromArgb(22, 18, 31);      // #16121F
        public static readonly Color HeaderBack = Color.FromArgb(28, 23, 40);       // #1C1728
        public static readonly Color CaptionBack = Color.FromArgb(31, 26, 44);      // #1F1A2C
        public static readonly Color SidebarSelected = Color.FromArgb(43, 34, 64);  // #2B2240
        public static readonly Color ButtonBack = Color.FromArgb(42, 35, 56);       // #2A2338
        public static readonly Color ButtonBorder = Color.FromArgb(67, 56, 92);     // #43385C
        public static readonly Color TileBorder = Color.FromArgb(46, 40, 64);       // #2E2840
        public static readonly Color ActiveCaptionBack = Color.FromArgb(52, 36, 90); // #34245A

        // Text.
        public static readonly Color TextMain = Color.FromArgb(236, 233, 245);     // #ECE9F5
        public static readonly Color TextDim = Color.FromArgb(165, 158, 186);      // #A59EBA
        public static readonly Color TextOverlay = Color.FromArgb(203, 198, 218);  // #CBC6DA

        // Unavailable controls: dimmer than TextDim but still readable (4.7:1 on DisabledBack).
        // Windows Forms derives its own disabled colour from the background, which on these
        // surfaces came out nearly as dark as the background itself.
        public static readonly Color TextDisabled = Color.FromArgb(140, 133, 163);        // #8C85A3
        public static readonly Color ButtonDisabledBack = Color.FromArgb(33, 27, 45);     // #211B2D
        public static readonly Color ButtonDisabledBorder = Color.FromArgb(54, 45, 74);   // #362D4A

        // VMs selected in the list for an action on several at once (Ctrl+click).
        public static readonly Color MarkedBack = Color.FromArgb(24, 52, 64);       // #183440
        public static readonly Color MarkedText = TextMain;

        // Menus.
        public static readonly Color MenuBack = CaptionBack;
        public static readonly Color MenuSelected = SidebarSelected;

        // States keep their usual meanings rather than the brand's colours.
        public static readonly Color Running = Color.FromArgb(34, 197, 94);
        public static readonly Color Paused = Color.FromArgb(234, 179, 8);
        public static readonly Color Saved = Color.FromArgb(96, 165, 250);
        public static readonly Color Disconnected = Color.FromArgb(248, 113, 113);

        private static Icon icon;
        private static Image logo;

        /// <summary>The falcon icon, embedded by build.ps1 (all its sizes, so Windows picks the sharp one).</summary>
        public static Icon AppIcon
        {
            get { return icon ?? (icon = LoadIcon()); }
        }

        /// <summary>The falconea logo (falcon and wordmark, transparent), or null when it is not embedded.</summary>
        public static Image Logo
        {
            get { return logo ?? (logo = LoadImage("falconea-logo.png")); }
        }

        private static Icon LoadIcon()
        {
            using (Stream s = Resource("falconea.ico"))
                return s == null ? null : new Icon(s);
        }

        private static Image LoadImage(string name)
        {
            using (Stream s = Resource(name))
            {
                if (s == null) return null;
                // Image.FromStream needs its stream for the image's life: copy it into a bitmap we own.
                using (var img = Image.FromStream(s)) return new Bitmap(img);
            }
        }

        private static Stream Resource(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        }

        // ---- title bar ----

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;

        /// <summary>
        /// Draws the window's title bar dark and in the header's colour, so it reads as one piece with the app.
        /// Windows 10 takes only the dark mode; the colours need Windows 11 / Server 2025 and are ignored before.
        /// </summary>
        public static void ApplyTitleBar(Form form)
        {
            try
            {
                int on = 1;
                DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
                int caption = ColorRef(HeaderBack), text = ColorRef(TextMain), border = ColorRef(ButtonBorder);
                DwmSetWindowAttribute(form.Handle, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
                DwmSetWindowAttribute(form.Handle, DWMWA_TEXT_COLOR, ref text, sizeof(int));
                DwmSetWindowAttribute(form.Handle, DWMWA_BORDER_COLOR, ref border, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        private static int ColorRef(Color c)
        {
            return c.R | (c.G << 8) | (c.B << 16);
        }
    }
}
