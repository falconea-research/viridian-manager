// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Drawing;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    public enum SessionState { Idle, Connecting, Connected, Disconnected }

    /// <summary>
    /// One console connection to one VM. Connects to the Hyper-V VMBus RDP endpoint
    /// (port 2179) the same way vmconnect.exe does. In split view it shows a caption bar.
    /// </summary>
    public sealed class VmSession : Panel
    {
        private const int HyperVConsolePort = 2179;
        private const int MaxZoomPercent = 300;   // highest zoom verified to work

        private static readonly Color ConsoleBack = Brand.ConsoleBack;
        private static readonly Color TileBorder = Brand.TileBorder;
        private static readonly Color ActiveBorder = Brand.Violet;
        private static readonly Color CaptionBack = Brand.CaptionBack;
        private static readonly Color ActiveCaptionBack = Brand.ActiveCaptionBack;

        private VmInfo vm;
        private readonly string server;
        private readonly Panel caption;
        private readonly Label captionTitle;
        private readonly Label captionStatus;
        private readonly Panel consoleArea;
        private readonly Panel overlay;
        private readonly Label overlayText;
        private readonly Button overlayButton;
        private readonly Timer resizeTimer;
        private readonly ToolTip tips = new ToolTip();
        private RdpHost rdp;
        private Size remoteSize = Size.Empty;
        private bool showCaption;
        private bool isActive;
        private bool fillArea;
        private int zoomPercent = 100;
        private bool busy;

        public event EventHandler StateChanged;
        public event EventHandler CloseRequested;
        public event EventHandler StartRequested;

        public SessionState State { get; private set; }
        public string StatusText { get; private set; }
        public bool Enhanced { get; set; }
        public VmInfo Vm { get { return vm; } }

        public string ShortStatus
        {
            get
            {
                switch (State)
                {
                    case SessionState.Connecting: return "connecting…";
                    case SessionState.Connected: return Enhanced ? "connected (enhanced)" : "connected";
                    case SessionState.Disconnected: return "disconnected";
                    default: return vm.IsLive ? "not connected" : vm.StateText.ToLowerInvariant();
                }
            }
        }

        /// <summary>An operation on the VM is under way: the overlay's button waits for it.</summary>
        public bool Busy
        {
            get { return busy; }
            set { busy = value; overlayButton.Enabled = !value; }
        }

        /// <summary>Split-view chrome: caption bar and border.</summary>
        public bool ShowCaption
        {
            get { return showCaption; }
            set { showCaption = value; UpdateChrome(); }
        }

        public bool IsActive
        {
            get { return isActive; }
            set { isActive = value; UpdateChrome(); }
        }

        /// <summary>Stretch a basic-session console to fill the area (keeping aspect ratio) instead of at most 1:1.</summary>
        public bool FillArea
        {
            get { return fillArea; }
            set { fillArea = value; LayoutConsole(); }
        }

        public VmSession(VmInfo vm, string server)
        {
            this.vm = vm;
            this.server = server;
            BackColor = ConsoleBack;

            // ---- caption (split view only) ----
            captionTitle = new Label
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                Text = vm.Name,
                ForeColor = Brand.TextMain,
                Font = new Font("Segoe UI Semibold", 9f),
                Padding = new Padding(6, 5, 0, 0),
            };
            captionStatus = new Label
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                ForeColor = Brand.TextDim,
                Font = new Font("Segoe UI", 8.25f),
                Padding = new Padding(4, 6, 0, 0),
            };
            var captionClose = new Label
            {
                Dock = DockStyle.Right,
                Width = 28,
                Text = "✕",
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Brand.TextDim,
                Cursor = Cursors.Hand,
            };
            captionClose.MouseEnter += delegate { captionClose.ForeColor = Color.White; };
            captionClose.MouseLeave += delegate { captionClose.ForeColor = Brand.TextDim; };
            captionClose.Click += delegate { if (CloseRequested != null) CloseRequested(this, EventArgs.Empty); };
            tips.SetToolTip(captionClose, "Remove from split view (stays connected)");

            caption = new Panel { Dock = DockStyle.Top, Height = 26, Visible = false };
            caption.Controls.Add(captionClose);
            caption.Controls.Add(captionStatus);
            caption.Controls.Add(captionTitle);
            MouseEventHandler focusOnClick = delegate { FocusConsole(); };
            caption.MouseDown += focusOnClick;
            captionTitle.MouseDown += focusOnClick;
            captionStatus.MouseDown += focusOnClick;

            // ---- console area: RDP control + status overlay ----
            overlayText = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.BottomCenter,
                ForeColor = Brand.TextOverlay,
                Font = new Font("Segoe UI", 11f),
                Padding = new Padding(0, 0, 0, 12),
            };
            overlayButton = new Button
            {
                Text = "Connect",
                AutoSize = true,
                FlatStyle = FlatStyle.System,
                Anchor = AnchorStyles.Top,
                Font = new Font("Segoe UI", 9.75f),
            };
            overlayButton.Click += delegate
            {
                if (vm.IsLive) Connect();
                else if (StartRequested != null) StartRequested(this, EventArgs.Empty);
            };

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            layout.Controls.Add(overlayText, 0, 0);
            layout.Controls.Add(overlayButton, 0, 1);

            overlay = new Panel { Dock = DockStyle.Fill, BackColor = ConsoleBack };
            overlay.Controls.Add(layout);

            consoleArea = new Panel { Dock = DockStyle.Fill, BackColor = ConsoleBack };
            consoleArea.Controls.Add(overlay);
            consoleArea.Resize += OnConsoleAreaResize;

            Controls.Add(consoleArea);
            Controls.Add(caption);

            resizeTimer = new Timer { Interval = 600 };
            resizeTimer.Tick += delegate { resizeTimer.Stop(); PushEnhancedResolution(); };

            SetState(SessionState.Idle, vm.IsLive ? "Not connected." : StoppedText());
        }

        /// <summary>
        /// Takes the VM's latest state from the refresh. A VM that stops loses its console and offers Start;
        /// one that comes back while on screen is connected again.
        /// </summary>
        public void UpdateVm(VmInfo latest)
        {
            bool wasLive = vm.IsLive;
            vm = latest;
            captionTitle.Text = vm.Name;
            if (wasLive && !vm.IsLive)
            {
                TearDownRdp();
                SetState(SessionState.Idle, StoppedText());
            }
            else if (!wasLive && vm.IsLive)
            {
                if (Visible) Connect();
                else SetState(SessionState.Idle, "Not connected.");
            }
            else if (!vm.IsLive && StatusText != StoppedText())
            {
                SetState(SessionState.Idle, StoppedText());
            }
        }

        private string StoppedText()
        {
            if (vm.IsSaved) return vm.Name + " is saved.";
            if (vm.IsOff) return vm.Name + " is turned off.";
            return vm.Name + ": " + vm.StateText.ToLowerInvariant() + "…";
        }

        public void Connect()
        {
            TearDownRdp();
            if (!vm.IsLive)
            {
                SetState(SessionState.Idle, StoppedText());
                return;
            }
            remoteSize = Size.Empty;
            zoomPercent = 100;

            rdp = new RdpHost();
            rdp.Connected += OnRdpConnected;
            rdp.Disconnected += OnRdpDisconnected;
            rdp.FatalError += OnRdpFatalError;
            rdp.DesktopSizeChanged += OnRdpDesktopSizeChanged;

            try
            {
                // Creating the ActiveX control fails when the Remote Desktop client is missing;
                // that is reported in the overlay like any other failure to connect.
                consoleArea.Controls.Add(rdp);
                rdp.Bounds = consoleArea.ClientRectangle;
                rdp.CreateControl();
                overlay.BringToFront();

                dynamic c = rdp.Rdp;
                c.Server = server;
                c.ColorDepth = 32;

                Size desktop = EnhancedDesktopSize();
                c.DesktopWidth = desktop.Width;
                c.DesktopHeight = desktop.Height;

                dynamic adv = c.AdvancedSettings9;
                adv.RDPPort = HyperVConsolePort;
                adv.PCB = vm.WmiName + (Enhanced ? ";EnhancedMode=1" : "");
                adv.AuthenticationServiceClass = "Microsoft Virtual Console Service";
                adv.EnableCredSspSupport = true;
                adv.NegotiateSecurityLayer = false;
                adv.AuthenticationLevel = 0;
                adv.SmartSizing = true;
                adv.EnableAutoReconnect = false;
                adv.RedirectClipboard = true;   // takes effect in enhanced sessions

                // Authenticate to the host with the current Windows identity without delegating credentials.
                object disable = true;
                rdp.ExtendedSettings.set_Property("DisableCredentialsDelegation", ref disable);

                SetState(SessionState.Connecting, "Connecting to " + vm.Name + "…");
                c.Connect();
            }
            catch (Exception ex)
            {
                SetState(SessionState.Disconnected, "Could not start the connection:\n" + ex.Message);
            }
        }

        public void Disconnect()
        {
            if (rdp == null) return;
            try
            {
                dynamic c = rdp.Rdp;
                if ((int)c.Connected != 0) c.Disconnect();
            }
            catch (Exception) { }
        }

        public void FocusConsole()
        {
            if (rdp != null && State == SessionState.Connected) rdp.Focus();
        }

        private void OnRdpConnected(object sender, EventArgs e)
        {
            SetState(SessionState.Connected, "Connected");
            BeginInvoke((Action)FocusConsole);
        }

        private void OnRdpDisconnected(int reason)
        {
            SetState(SessionState.Disconnected, DescribeDisconnect(reason));
        }

        private void OnRdpFatalError(int code)
        {
            SetState(SessionState.Disconnected, "The console control reported a fatal error (code " + code + ").");
        }

        private void OnRdpDesktopSizeChanged(int width, int height)
        {
            remoteSize = new Size(width, height);
            LayoutConsole();
        }

        private string DescribeDisconnect(int reason)
        {
            // 1 = local disconnect, 2 = remote disconnect by user, 3 = remote disconnect by server.
            if (reason == 1 || reason == 2 || reason == 3) return "Disconnected.";
            try
            {
                dynamic c = rdp.Rdp;
                int extended = (int)c.ExtendedDisconnectReason;
                string text = (string)c.GetErrorDescription((uint)reason, (uint)extended);
                if (!string.IsNullOrWhiteSpace(text)) return text + "\n(code " + reason + ")";
            }
            catch (Exception) { }
            return "Disconnected (code " + reason + ").";
        }

        private void SetState(SessionState state, string text)
        {
            State = state;
            StatusText = text;

            bool showOverlay = state != SessionState.Connected;
            overlayText.Text = text;
            // A stopped VM offers Start; one between states (stopping, saving...) offers nothing.
            overlayButton.Visible = state != SessionState.Connecting && (vm.IsLive || vm.IsStopped);
            overlayButton.Text = !vm.IsLive ? "Start" : state == SessionState.Idle ? "Connect" : "Reconnect";
            overlay.Visible = showOverlay;
            if (showOverlay) overlay.BringToFront();
            captionStatus.Text = "· " + ShortStatus;
            LayoutConsole();

            if (StateChanged != null) StateChanged(this, EventArgs.Empty);
        }

        private void UpdateChrome()
        {
            caption.Visible = showCaption;
            caption.BackColor = isActive ? ActiveCaptionBack : CaptionBack;
            Padding = showCaption ? new Padding(2) : Padding.Empty;
            BackColor = !showCaption ? ConsoleBack : isActive ? ActiveBorder : TileBorder;
        }

        private void OnConsoleAreaResize(object sender, EventArgs e)
        {
            LayoutConsole();
            if (Enhanced && State == SessionState.Connected)
            {
                resizeTimer.Stop();
                resizeTimer.Start();
            }
        }

        /// <summary>
        /// Fits the console into the area keeping the guest's aspect ratio. Upscales only with
        /// <see cref="FillArea"/> in a basic session; enhanced sessions already match the area.
        /// </summary>
        private void LayoutConsole()
        {
            if (rdp == null) return;
            Rectangle area = consoleArea.ClientRectangle;
            if (remoteSize.IsEmpty || area.Width <= 0 || area.Height <= 0)
            {
                rdp.Bounds = area;
                return;
            }
            double scale = Math.Min((double)area.Width / remoteSize.Width, (double)area.Height / remoteSize.Height);
            int zoom = 100;
            if (fillArea && !Enhanced && scale > 1.0 && State == SessionState.Connected)
                zoom = Math.Min(MaxZoomPercent, (int)Math.Floor(scale * 100));
            if (!SetZoom(zoom)) zoom = 100;

            // Zoomed: the control draws at exactly that size. Otherwise smart sizing shrinks to fit.
            scale = zoom > 100 ? zoom / 100.0 : Math.Min(1.0, scale);
            int w = (int)Math.Round(remoteSize.Width * scale);
            int h = (int)Math.Round(remoteSize.Height * scale);
            rdp.Bounds = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }

        /// <summary>
        /// Smart sizing can only shrink the console, so enlarging uses the control's (undocumented)
        /// ZoomLevel setting. The two are exclusive: ZoomLevel is rejected while smart sizing is on.
        /// </summary>
        private bool SetZoom(int percent)
        {
            if (percent == zoomPercent) return true;
            dynamic adv = rdp.Rdp.AdvancedSettings9;
            try
            {
                adv.SmartSizing = false;
                object enable = true;
                rdp.ExtendedSettings.set_Property("EnableZoom", ref enable);
                object level = (uint)percent;
                rdp.ExtendedSettings.set_Property("ZoomLevel", ref level);
                if (percent == 100) adv.SmartSizing = true;
                zoomPercent = percent;
                return true;
            }
            catch (Exception)
            {
                try
                {
                    object level = 100u;
                    rdp.ExtendedSettings.set_Property("ZoomLevel", ref level);
                    adv.SmartSizing = true;
                }
                catch (Exception) { }
                zoomPercent = 100;
                return false;
            }
        }

        private Size EnhancedDesktopSize()
        {
            // Only enhanced sessions honour the requested size; basic sessions use the guest's resolution.
            Size client = consoleArea.ClientSize;
            int w = client.Width & ~3, h = client.Height & ~3;
            if (w < 640 || h < 480) return new Size(1024, 768);
            return new Size(Math.Min(w, 8192), Math.Min(h, 8192));
        }

        private void PushEnhancedResolution()
        {
            if (rdp == null || !Enhanced || State != SessionState.Connected) return;
            Size s = EnhancedDesktopSize();
            try
            {
                rdp.Rdp.UpdateSessionDisplaySettings((uint)s.Width, (uint)s.Height, (uint)s.Width, (uint)s.Height, 0u, 100u, 100u);
            }
            catch (Exception)
            {
                // Guest doesn't support dynamic resize; smart sizing keeps it scaled to fit.
            }
        }

        private void TearDownRdp()
        {
            resizeTimer.Stop();
            if (rdp == null) return;
            RdpHost old = rdp;
            rdp = null;
            old.Connected -= OnRdpConnected;
            old.Disconnected -= OnRdpDisconnected;
            old.FatalError -= OnRdpFatalError;
            old.DesktopSizeChanged -= OnRdpDesktopSizeChanged;
            try
            {
                dynamic c = old.Rdp;
                if ((int)c.Connected != 0) c.Disconnect();
            }
            catch (Exception) { }
            consoleArea.Controls.Remove(old);
            old.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                TearDownRdp();
                resizeTimer.Dispose();
                tips.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
