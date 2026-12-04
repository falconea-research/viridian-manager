// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    public enum SessionState { Idle, Connecting, Connected, Disconnected }

    /// <summary>
    /// One console connection to one VM. Connects to the Hyper-V VMBus RDP endpoint
    /// (port 2179) the same way vmconnect.exe does. In split view it shows a caption bar.
    /// </summary>
    /// <remarks>
    /// An enhanced session is used when it is asked for and Hyper-V says the guest offers one. Until
    /// then (the guest is starting, or rebooting) the basic console is shown, and the session switches
    /// over once the guest is ready, as vmconnect does. A connection that drops while the VM keeps
    /// running is opened again a few times, unless it was closed on purpose or another one took over.
    /// Whether the VM is still running is taken from a refresh made after the drop, never from the one
    /// before it: a VM that is saving or shutting down drops its console just before its state says so.
    /// </remarks>
    public sealed class VmSession : Panel
    {
        private const int HyperVConsolePort = 2179;
        private const int MaxZoomPercent = 300;   // highest zoom verified to work

        // Seconds to wait before each attempt to reopen a dropped connection.
        private static readonly int[] ReconnectDelays = { 2, 5, 10, 20, 30 };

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
        private bool enhanced;              // an enhanced session is asked for
        private bool enhancedConnection;    // the current (or last) connection is an enhanced one
        private bool enhancedFailed;        // an enhanced session didn't come up; basic until the guest is ready again
        private bool fullScreen;
        private bool userDisconnected;      // the connection was closed on purpose: don't reopen it
        private int reconnectAttempts;
        private DateTime? reconnectAt;      // open the console at the first refresh after this that finds the VM ready (see UpdateVm)
        private DateTime liveSince;         // when this session saw the VM start

        // RDP controls whose connection attempt was abandoned while it was still under way, kept
        // (hidden) until the attempt ends on its own; see Discard.
        private static readonly List<RdpHost> Discarded = new List<RdpHost>();

        public event EventHandler StateChanged;
        public event EventHandler CloseRequested;
        public event EventHandler StartRequested;

        public SessionState State { get; private set; }
        public string StatusText { get; private set; }
        public VmInfo Vm { get { return vm; } }

        /// <summary>An enhanced session is asked for (it is used when the guest offers one).</summary>
        public bool Enhanced
        {
            get { return enhanced; }
            set { enhanced = value; enhancedFailed = false; }
        }

        /// <summary>The console open now is an enhanced session (Ctrl+V pastes, keys aren't typed through WMI).</summary>
        public bool IsEnhancedConnection
        {
            get { return rdp != null && enhancedConnection; }
        }

        /// <summary>The console is connected or connecting (it holds a connection to the host).</summary>
        public bool IsOpen
        {
            get { return State == SessionState.Connected || State == SessionState.Connecting; }
        }

        /// <summary>The console can go full screen: it is connected and not full screen already.</summary>
        public bool CanGoFullScreen
        {
            get { return rdp != null && State == SessionState.Connected && !fullScreen; }
        }

        public string ShortStatus
        {
            get
            {
                switch (State)
                {
                    case SessionState.Connecting: return "connecting…";
                    case SessionState.Connected:
                        return enhancedConnection ? "connected (enhanced)" : enhanced ? "connected (basic)" : "connected";
                    case SessionState.Disconnected: return reconnectAt.HasValue ? "reconnecting…" : "disconnected";
                    default: return !vm.IsLive ? vm.StateText.ToLowerInvariant() : reconnectAt.HasValue ? "connects when ready" : "not connected";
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

        /// <summary>An enhanced session would be used if the console were opened now.</summary>
        private bool WantsEnhancedNow
        {
            get { return enhanced && vm.EnhancedAvailable && !enhancedFailed; }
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
                if (State == SessionState.Connecting) CancelConnecting();
                else if (vm.IsLive) Connect();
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
        /// one that comes back while on screen is connected again. A basic console showing while an
        /// enhanced session is asked for switches over once the guest offers one. A dropped connection
        /// waiting to be reopened is reopened here, once its delay is over, when the VM runs and nothing
        /// is being done to it (a save, a reset or a checkpoint being applied drops the console too).
        /// </summary>
        public void UpdateVm(VmInfo latest)
        {
            bool wasLive = vm.IsLive;
            bool couldEnhance = vm.EnhancedAvailable;
            vm = latest;
            captionTitle.Text = vm.Name;
            if (!couldEnhance && vm.EnhancedAvailable) enhancedFailed = false;   // the guest is ready now: try again

            if (wasLive && !vm.IsLive)
            {
                TearDownRdp();
                SetState(SessionState.Idle, StoppedText());
            }
            else if (!wasLive && vm.IsLive)
            {
                // Starting, or being restored from its saved state: Hyper-V refuses a console until the VM
                // runs and the start has finished, so one on screen opens then (below), not now.
                reconnectAttempts = 0;
                liveSince = DateTime.UtcNow;
                if (Visible) reconnectAt = DateTime.UtcNow;
                SetState(SessionState.Idle, Visible ? vm.Name + " is starting…" : "Not connected.");
            }
            else if (!vm.IsLive && StatusText != StoppedText())
            {
                SetState(SessionState.Idle, StoppedText());
            }
            else if (vm.IsLive && State == SessionState.Connected && !enhancedConnection && WantsEnhancedNow)
            {
                Open();
            }

            // A console waiting to be opened (the VM was starting) or reopened (its connection dropped),
            // once its delay is over: when the VM runs and nothing is being done to it.
            if (reconnectAt.HasValue && (State == SessionState.Idle || State == SessionState.Disconnected)
                && DateTime.UtcNow >= reconnectAt.Value && IsReady)
            {
                Open();
            }
        }

        /// <summary>The VM runs and no operation (a start, a save, a checkpoint) is under way on it: Hyper-V lets its console connect.</summary>
        private bool IsReady
        {
            get { return vm.IsRunning && !busy; }
        }

        private string StoppedText()
        {
            if (vm.IsSaved) return vm.Name + " is saved.";
            if (vm.IsOff) return vm.Name + " is turned off.";
            return vm.Name + ": " + vm.StateText.ToLowerInvariant() + "…";
        }

        /// <summary>Asks for an enhanced session or the basic console, reconnecting when that changes what is open.</summary>
        public void SetEnhanced(bool on)
        {
            Enhanced = on;
            if (vm.IsLive && State != SessionState.Idle && WantsEnhancedNow != enhancedConnection) Connect();
            else SetState(State, StatusText);   // the status line says which kind of session it is
        }

        /// <summary>Opens the console (again), as the user asked: any automatic reconnecting starts over.</summary>
        public void Connect()
        {
            reconnectAttempts = 0;
            Open();
        }

        private void Open()
        {
            TearDownRdp();
            if (!vm.IsLive)
            {
                SetState(SessionState.Idle, StoppedText());
                return;
            }
            remoteSize = Size.Empty;
            zoomPercent = 100;
            userDisconnected = false;
            enhancedConnection = WantsEnhancedNow;

            rdp = new RdpHost();
            rdp.Connected += OnRdpConnected;
            rdp.Disconnected += OnRdpDisconnected;
            rdp.FatalError += OnRdpFatalError;
            rdp.DesktopSizeChanged += OnRdpDesktopSizeChanged;
            rdp.FullScreenChanged += OnRdpFullScreenChanged;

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
                adv.PCB = vm.WmiName + (enhancedConnection ? ";EnhancedMode=1" : "");
                adv.AuthenticationServiceClass = "Microsoft Virtual Console Service";
                adv.EnableCredSspSupport = true;
                adv.NegotiateSecurityLayer = false;
                adv.AuthenticationLevel = 0;
                adv.SmartSizing = true;
                adv.EnableAutoReconnect = false;   // reconnecting is done here, knowing whether the VM still runs
                adv.RedirectClipboard = true;      // takes effect in enhanced sessions

                // Full screen is the control's own, as in vmconnect: a bar at the top of the screen names
                // the VM and leads back (so does Ctrl+Alt+Break). Minimizing from there is left out, because
                // the control would ask this window to do it. Optional: an older control connects without them.
                string title = vm.Name + " — " + Brand.ProductName;
                Optional(delegate { c.FullScreenTitle = title; });
                Optional(delegate { adv.DisplayConnectionBar = true; });
                Optional(delegate { adv.ConnectionBarShowMinimizeButton = false; });

                // A console comes up in seconds; one that doesn't is given up on sooner than the
                // control's default two minutes, so an abandoned attempt (see Discard) ends soon.
                Optional(delegate { adv.singleConnectionTimeout = 20; });
                Optional(delegate { adv.overallConnectionTimeout = 30; });

                // Authenticate to the host with the current Windows identity without delegating credentials.
                object disable = true;
                rdp.ExtendedSettings.set_Property("DisableCredentialsDelegation", ref disable);

                SetState(SessionState.Connecting, "Connecting to " + vm.Name + (enhancedConnection ? " (enhanced session)…" : "…"));
                c.Connect();
            }
            catch (Exception ex)
            {
                SetState(SessionState.Disconnected, "Could not start the connection:\n" + ex.Message);
            }
        }

        private static void Optional(Action set)
        {
            try { set(); }
            catch (Exception) { }
        }

        /// <summary>Stops a connection that hasn't come up yet (a host that doesn't answer can take a while to say so).</summary>
        public void CancelConnecting()
        {
            if (State != SessionState.Connecting) return;
            userDisconnected = true;
            TearDownRdp();
            SetState(SessionState.Idle, "Not connected.");
        }

        /// <summary>Closes the console, connected or still connecting; it is not reopened until asked.</summary>
        public void CloseConsole()
        {
            if (State == SessionState.Connecting) CancelConnecting();
            else Disconnect();
        }

        /// <summary>Closes the connection on purpose: it is not reopened until asked.</summary>
        public void Disconnect()
        {
            if (rdp == null) return;
            userDisconnected = true;
            reconnectAt = null;
            try
            {
                dynamic c = rdp.Rdp;
                if ((int)c.Connected != 0) c.Disconnect();
            }
            catch (Exception) { }
        }

        /// <summary>Shows the console full screen, as vmconnect does; Ctrl+Alt+Break or the bar at the top comes back.</summary>
        public void EnterFullScreen()
        {
            if (!CanGoFullScreen) return;
            try
            {
                rdp.Rdp.FullScreen = true;
            }
            catch (Exception ex)
            {
                DarkDialog.Show(FindForm(), "Could not show " + vm.Name + " full screen.", ex.Message, DialogKind.Warning);
            }
        }

        public void FocusConsole()
        {
            if (rdp != null && State == SessionState.Connected) rdp.Focus();
        }

        /// <summary>Runs an action once the RDP control's current event has returned (it must not be torn down inside one).</summary>
        private void Later(Action action)
        {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(action);
        }

        private void OnRdpConnected(object sender, EventArgs e)
        {
            reconnectAttempts = 0;
            SetState(SessionState.Connected, "Connected");
            Later(FocusConsole);
        }

        private void OnRdpDisconnected(int reason)
        {
            bool wasConnected = State == SessionState.Connected;
            int extended = ExtendedReason();

            // An enhanced session that never came up (the guest wasn't ready after all): show the basic
            // console instead, at once. The enhanced one is tried again when Hyper-V next says it's offered.
            if (!wasConnected && enhancedConnection && !userDisconnected && IsReady)
            {
                enhancedFailed = true;
                SetState(SessionState.Connecting, "The enhanced session didn't start. Connecting to the basic console…");
                Later(delegate { if (State == SessionState.Connecting && !userDisconnected) Open(); });
                return;
            }

            string text = DescribeDisconnect(reason, extended);
            if (ShouldReconnect(reason, extended, wasConnected))
            {
                int delay = ReconnectDelays[reconnectAttempts];
                reconnectAttempts++;
                reconnectAt = DateTime.UtcNow.AddSeconds(delay);   // before SetState, so the status reads "reconnecting"
                SetState(SessionState.Disconnected, text + "\n\nReconnecting when " + vm.Name + " is running…");
            }
            else
            {
                SetState(SessionState.Disconnected, text);
            }
        }

        /// <summary>
        /// A dropped connection is reopened while the VM runs: after a guest reboot or log-off, or a network
        /// hiccup. Not when it was closed here, when the guest's user disconnected, when another connection
        /// took the console over (that would take it back from them), when the host refused it, or after
        /// a few attempts. A connection that never came up isn't retried on its own.
        /// </summary>
        private bool ShouldReconnect(int reason, int extended, bool wasConnected)
        {
            if (userDisconnected || !vm.IsLive) return false;
            // A first attempt that never came up is retried only when the VM wasn't ready for it: still
            // starting or being restored (also by another tool, which shows only as a recent start).
            // To a VM that was ready, it would only fail again.
            bool justStarted = DateTime.UtcNow - liveSince < TimeSpan.FromMinutes(1);
            if (!wasConnected && reconnectAttempts == 0 && IsReady && !justStarted) return false;
            if (reconnectAttempts >= ReconnectDelays.Length) return false;
            if (reason == 1) return false;   // disconnected on this side (the full-screen bar's close button)
            switch (extended)
            {
                case 1:    // API-initiated disconnect
                case 5:    // replaced by another connection
                case 7:    // server denied the connection
                case 8:    // server denied the connection (FIPS)
                case 9:    // insufficient privileges
                case 10:   // fresh credentials required
                case 11:   // disconnected by the guest's user
                    return false;
            }
            return true;
        }

        private int ExtendedReason()
        {
            try
            {
                return (int)rdp.Rdp.ExtendedDisconnectReason;
            }
            catch (Exception)
            {
                return 0;
            }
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

        private void OnRdpFullScreenChanged(bool on)
        {
            fullScreen = on;
            if (on)
            {
                // Full screen draws the console as smart sizing does (shrunk to fit the screen), and an
                // enhanced session takes the screen's resolution.
                SetZoom(100);
                if (enhancedConnection) PushResolution(Screen.FromControl(this).Bounds.Size);
            }
            else
            {
                LayoutConsole();
                if (enhancedConnection)
                {
                    resizeTimer.Stop();
                    resizeTimer.Start();
                }
                Later(FocusConsole);
            }
            SetState(State, StatusText);
        }

        private string DescribeDisconnect(int reason, int extended)
        {
            if (extended == 5) return "Disconnected: another connection to this VM's console took over.";
            // 1 = local disconnect, 2 = remote disconnect by user, 3 = remote disconnect by server.
            if (reason == 1 || reason == 2 || reason == 3) return "Disconnected.";
            try
            {
                dynamic c = rdp.Rdp;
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
            // Connecting can be cancelled. A stopped VM offers Start; one between states (stopping, saving...) offers nothing.
            overlayButton.Visible = state == SessionState.Connecting || vm.IsLive || vm.IsStopped;
            overlayButton.Text = state == SessionState.Connecting ? "Cancel"
                : !vm.IsLive ? "Start"
                : state == SessionState.Idle ? "Connect"
                : reconnectAt.HasValue ? "Reconnect now"
                : "Reconnect";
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
            if (enhancedConnection && State == SessionState.Connected && !fullScreen)
            {
                resizeTimer.Stop();
                resizeTimer.Start();
            }
        }

        /// <summary>
        /// Fits the console into the area keeping the guest's aspect ratio. Upscales only with
        /// <see cref="FillArea"/> in a basic session; enhanced sessions already match the area.
        /// Full screen is left to the control.
        /// </summary>
        private void LayoutConsole()
        {
            if (rdp == null || fullScreen) return;
            Rectangle area = consoleArea.ClientRectangle;
            if (remoteSize.IsEmpty || area.Width <= 0 || area.Height <= 0)
            {
                rdp.Bounds = area;
                return;
            }
            double scale = Math.Min((double)area.Width / remoteSize.Width, (double)area.Height / remoteSize.Height);
            int zoom = 100;
            if (fillArea && !enhancedConnection && scale > 1.0 && State == SessionState.Connected)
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
            if (fullScreen) return;   // full screen keeps the screen's resolution
            PushResolution(EnhancedDesktopSize());
        }

        /// <summary>Asks an enhanced session's guest to change its resolution to <paramref name="size"/>.</summary>
        private void PushResolution(Size size)
        {
            if (rdp == null || !enhancedConnection || State != SessionState.Connected) return;
            int w = Math.Min(size.Width & ~3, 8192), h = Math.Min(size.Height & ~3, 8192);
            if (w < 640 || h < 480) return;
            try
            {
                rdp.Rdp.UpdateSessionDisplaySettings((uint)w, (uint)h, (uint)w, (uint)h, 0u, 100u, 100u);
            }
            catch (Exception)
            {
                // Guest doesn't support dynamic resize; smart sizing keeps it scaled to fit.
            }
        }

        private void TearDownRdp()
        {
            resizeTimer.Stop();
            reconnectAt = null;
            fullScreen = false;
            if (rdp == null) return;
            RdpHost old = rdp;
            rdp = null;
            old.Connected -= OnRdpConnected;
            old.Disconnected -= OnRdpDisconnected;
            old.FatalError -= OnRdpFatalError;
            old.DesktopSizeChanged -= OnRdpDesktopSizeChanged;
            old.FullScreenChanged -= OnRdpFullScreenChanged;
            Discard(old);
        }

        /// <summary>
        /// Closes and disposes an RDP control. One whose connection attempt is still under way is not
        /// touched: disconnecting or disposing it can block this thread until the attempt times out, and
        /// a host whose VM is saving or stopping may never answer. It is hidden instead and disposed when
        /// the attempt ends (it reports disconnected), or closed then if it came up after all.
        /// </summary>
        private static void Discard(RdpHost old)
        {
            if (ConnectionStatus(old) != 2)
            {
                CloseAndDispose(old);
                return;
            }
            old.Visible = false;
            Discarded.Add(old);
            Action finish = delegate
            {
                if (Discarded.Remove(old)) CloseAndDispose(old);
            };
            old.Disconnected += delegate { if (old.IsHandleCreated) old.BeginInvoke(finish); };
            old.FatalError += delegate { if (old.IsHandleCreated) old.BeginInvoke(finish); };
            old.Connected += delegate { if (old.IsHandleCreated) old.BeginInvoke(finish); };
        }

        /// <summary>0 not connected, 1 connected, 2 connecting (IMsTscAx.Connected).</summary>
        private static int ConnectionStatus(RdpHost host)
        {
            try
            {
                return (int)host.Rdp.Connected;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static void CloseAndDispose(RdpHost host)
        {
            try
            {
                if (ConnectionStatus(host) == 1) host.Rdp.Disconnect();
            }
            catch (Exception) { }
            if (host.Parent != null) host.Parent.Controls.Remove(host);
            host.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                TearDownRdp();
                resizeTimer.Dispose();
                tips.Dispose();
                // An abandoned attempt still under way leaves with its own parent-less window rather
                // than being disposed (and possibly blocking) with this panel.
                foreach (RdpHost d in Discarded.ToArray())
                    if (d.Parent == consoleArea) consoleArea.Controls.Remove(d);
            }
            base.Dispose(disposing);
        }
    }
}
