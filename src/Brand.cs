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

        // Each colour is falconea's own, or with high contrast on the system colour for the same role.
        private static Color Pick(Color own, Color system)
        {
            return HighContrast ? system : own;
        }

        // The falcon's two colours (sampled from the logo).
        public static readonly Color Violet = Pick(Color.FromArgb(181, 101, 245), SystemColors.Highlight);   // #B565F5
        public static readonly Color Cyan = Pick(Color.FromArgb(159, 239, 240), SystemColors.HotTrack);      // #9FEFF0

        // Surfaces, darkest first.
        public static readonly Color ConsoleBack = Pick(Color.FromArgb(11, 9, 18), SystemColors.Window);        // #0B0912
        public static readonly Color SplitterBack = Pick(Color.FromArgb(18, 15, 28), SystemColors.ControlDark); // #120F1C
        public static readonly Color SidebarBack = Pick(Color.FromArgb(22, 18, 31), SystemColors.Window);       // #16121F
        public static readonly Color HeaderBack = Pick(Color.FromArgb(28, 23, 40), SystemColors.Control);       // #1C1728
        public static readonly Color CaptionBack = Pick(Color.FromArgb(31, 26, 44), SystemColors.Control);      // #1F1A2C
        public static readonly Color SidebarSelected = Pick(Color.FromArgb(43, 34, 64), SystemColors.Control);  // #2B2240
        public static readonly Color ButtonBack = Pick(Color.FromArgb(42, 35, 56), SystemColors.Control);       // #2A2338
        public static readonly Color ButtonBorder = Pick(Color.FromArgb(67, 56, 92), SystemColors.ControlText); // #43385C
        public static readonly Color TileBorder = Pick(Color.FromArgb(46, 40, 64), SystemColors.WindowFrame);   // #2E2840
        public static readonly Color ActiveCaptionBack = Pick(Color.FromArgb(52, 36, 90), SystemColors.Control); // #34245A

        // Text. With high contrast, secondary text is as strong as the rest: a dim grey is what it is there to avoid.
        public static readonly Color TextMain = Pick(Color.FromArgb(236, 233, 245), SystemColors.WindowText);    // #ECE9F5
        public static readonly Color TextDim = Pick(Color.FromArgb(165, 158, 186), SystemColors.WindowText);     // #A59EBA
        public static readonly Color TextOverlay = Pick(Color.FromArgb(203, 198, 218), SystemColors.WindowText); // #CBC6DA

        // Unavailable controls: dimmer than TextDim but still readable (4.7:1 on DisabledBack).
        // Windows Forms derives its own disabled colour from the background, which on these
        // surfaces came out nearly as dark as the background itself.
        public static readonly Color TextDisabled = Pick(Color.FromArgb(140, 133, 163), SystemColors.GrayText);         // #8C85A3
        public static readonly Color ButtonDisabledBack = Pick(Color.FromArgb(33, 27, 45), SystemColors.Control);       // #211B2D
        public static readonly Color ButtonDisabledBorder = Pick(Color.FromArgb(54, 45, 74), SystemColors.GrayText);    // #362D4A

        // VMs selected in the list for an action on several at once (Ctrl+click).
        public static readonly Color MarkedBack = Pick(Color.FromArgb(24, 52, 64), SystemColors.Highlight);   // #183440
        public static readonly Color MarkedText = Pick(TextMain, SystemColors.HighlightText);

        // Menus.
        public static readonly Color MenuBack = Pick(CaptionBack, SystemColors.Menu);
        public static readonly Color MenuSelected = Pick(SidebarSelected, SystemColors.Highlight);

        // States keep their usual meanings rather than the brand's colours. With high contrast the
        // text beside each says the state; the colours all become the text's.
        public static readonly Color Running = Pick(Color.FromArgb(34, 197, 94), SystemColors.WindowText);
        public static readonly Color Paused = Pick(Color.FromArgb(234, 179, 8), SystemColors.WindowText);
        public static readonly Color Saved = Pick(Color.FromArgb(96, 165, 250), SystemColors.WindowText);
        public static readonly Color Disconnected = Pick(Color.FromArgb(248, 113, 113), SystemColors.WindowText);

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
            get { return HighContrast ? null : logo ?? (logo = LoadImage("falconea-logo.png")); }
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
            if (HighContrast) return;   // the system draws title bars in its own high-contrast colours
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
