// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    public sealed class MainForm : Form, IMessageFilter
    {
        private static readonly Color SidebarBack = Brand.SidebarBack;
        private static readonly Color SidebarSelected = Brand.SidebarSelected;
        private static readonly Color Accent = Brand.Violet;
        private static readonly Color Link = Brand.Cyan;
        private static readonly Color TextMain = Brand.TextMain;
        private static readonly Color TextDim = Brand.TextDim;
        private static readonly Color HeaderBack = Brand.HeaderBack;
        private static readonly Color DotRunning = Brand.Running;
        private static readonly Color DotPaused = Brand.Paused;
        private static readonly Color StatusConnecting = Brand.Paused;
        private static readonly Color StatusDisconnected = Brand.Disconnected;

        private const int TileGap = 6;

        private readonly string wmiHost;
        private readonly string rdpServer;
        private readonly string hostKey;     // which host this window shows (see HostKeyOf)
        private bool hostRecorded;           // a remote host goes into the recent hosts once its VMs have been read
        private bool hostDeniedAccess;       // the last refresh failed because the account may not manage Hyper-V there
        private readonly Dictionary<Guid, VmSession> sessions = new Dictionary<Guid, VmSession>();
        private readonly List<VmSession> shown = new List<VmSession>();   // sessions on screen, in tile order

        private readonly AppSettings settings = AppSettings.Shared;
        private readonly ToolTip tips = new ToolTip();
        private readonly ListBox vmList;
        private readonly Label sidebarStatus;
        private readonly Label hostButton;
        private readonly TextBox filterBox;
        private string filter = "";          // the VM list shows only VMs whose name contains this
        private readonly HashSet<Guid> marked = new HashSet<Guid>();   // VMs selected for an action on several (Ctrl+click)
        private Guid? markAnchor;            // where a Shift+click range starts
        private string countsText = "Loading…";   // the status line's counts, from the last refresh
        private readonly Dictionary<Guid, CheckpointsForm> checkpointWindows = new Dictionary<Guid, CheckpointsForm>();

        /// <summary>Something started being done to a VM, got further, or ended (the checkpoints window follows it).</summary>
        internal event Action<Guid> VmBusyChanged;
        private readonly Panel content;
        private readonly Panel placeholder;          // the console area when no console is shown
        private readonly Label placeholderText;
        private readonly Button placeholderButton;
        private Action placeholderAction;
        private readonly Label headerTitle;
        private readonly Label headerStatus;
        private readonly Button btnCtrlAltDel;
        private readonly Button btnTypeClipboard;
        private readonly Panel sidebar;
        private readonly Splitter splitter;
        private readonly Button btnPower;
        private readonly Button btnCheckpoints;
        private readonly Button btnConsole;
        private readonly Button btnView;
        private readonly CheckBox chkStopped;
        private readonly Dictionary<Guid, string> busy = new Dictionary<Guid, string>();   // VM -> what is being done to it
        private readonly Dictionary<Guid, int> progress = new Dictionary<Guid, int>();     // VM -> how far that has got (%)
        private readonly string baseTitle;                                                  // the window's title without a VM
        private List<VmInfo> latest = new List<VmInfo>();                                 // every VM, from the last refresh
        private ContextMenuStrip openMenu;
        private readonly Timer refreshTimer;
        private readonly Timer focusTimer;
        private readonly Timer selectTimer;   // arrow keys in the list: opens the VM they stop on
        private readonly Font nameFont;
        private readonly Font subFont;
        private readonly Font menuBoldFont;

        // Gives the VM list dark scrollbars to match the sidebar.
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        [DllImport("user32.dll")]
        private static extern bool IsChild(IntPtr parent, IntPtr child);

        // The grey hint an empty text box shows (EM_SETCUEBANNER).
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        private const int EM_SETCUEBANNER = 0x1501;

        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO
        {
            public int cbSize, flags;
            public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
            public int caretLeft, caretTop, caretRight, caretBottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);

        private VmSession active;
        private bool splitView;
        private bool zoomToFit;
        private bool sidebarShown = true;
        private bool typing;
        private VmSession typingTarget;     // the VM the clipboard is being typed into
        private int typingPercent;
        private System.Threading.CancellationTokenSource typingCancel;
        private bool refreshing;
        private bool refreshAgain;
        private bool suppressSelection;
        private bool loaded;          // the first refresh has finished
        private string hostError;     // why the last refresh failed, or null

        /// <summary>A window on one Hyper-V host (null: this computer). <paramref name="near"/>: open beside a window there (or empty).</summary>
        public MainForm(string host, Rectangle near)
        {
            hostKey = HostKeyOf(host);
            bool local = hostKey.Length == 0;
            if (!local) host = host.Trim();
            wmiHost = local ? "." : host;
            rdpServer = local ? "localhost" : host;

            baseTitle = Brand.ProductName + (local ? "" : " — " + host + AsUserSuffix);
            Text = baseTitle;
            if (Brand.AppIcon != null) Icon = Brand.AppIcon;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            MinimumSize = new Size(800, 500);
            BackColor = SidebarBack;
            PlaceWindow(near);

            nameFont = new Font("Segoe UI Semibold", 10f);
            subFont = new Font("Segoe UI", 8.25f);
            menuBoldFont = new Font("Segoe UI", 9f, FontStyle.Bold);   // DarkMenuRenderer.NewMenu's font, in bold

            // ---- right side: header + console area ----
            content = new Panel { Dock = DockStyle.Fill, BackColor = Brand.ConsoleBack };
            content.Resize += delegate { LayoutSessions(); };

            // The console area when no console is shown: what to do next, or why nothing can be shown.
            placeholderText = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.BottomCenter,
                ForeColor = TextDim,
                Font = new Font("Segoe UI", 12f),
                Padding = new Padding(40, 0, 40, 14),
            };
            placeholderButton = new DarkButton
            {
                AutoSize = true,
                Anchor = AnchorStyles.Top,
                Font = new Font("Segoe UI", 9.75f),
                Padding = new Padding(10, 3, 10, 3),
                Visible = false,
            };
            placeholderButton.Click += delegate { if (placeholderAction != null) placeholderAction(); };
            var placeholderLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            placeholderLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            placeholderLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            placeholderLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            placeholderLayout.Controls.Add(placeholderText, 0, 0);
            placeholderLayout.Controls.Add(placeholderButton, 0, 1);
            placeholder = new Panel { Dock = DockStyle.Fill, BackColor = Brand.ConsoleBack };
            placeholder.Controls.Add(placeholderLayout);
            content.Controls.Add(placeholder);

            headerTitle = new Label { AutoSize = true, ForeColor = TextMain, Font = new Font("Segoe UI Semibold", 11f), Margin = new Padding(10, 9, 6, 0) };
            headerStatus = new Label { AutoSize = true, ForeColor = TextDim, Margin = new Padding(6, 12, 6, 0) };

            // The VM's own actions first, then View, which changes the whole window. Settings that used
            // to be check boxes here are in the Console and View menus, so the header fits a narrow window.
            btnPower = MakeHeaderButton("Power ▾", delegate { if (active != null) ShowVmMenu(active.Vm, btnPower, new Point(0, btnPower.Height), true, false); });
            btnCheckpoints = MakeHeaderButton("Checkpoints ▾", delegate { if (active != null) ShowVmMenu(active.Vm, btnCheckpoints, new Point(0, btnCheckpoints.Height), false, true); });
            btnConsole = MakeHeaderButton("Console ▾", delegate { ShowConsoleMenu(); });
            btnCtrlAltDel = MakeHeaderButton("Ctrl+Alt+Del", OnCtrlAltDel);
            btnTypeClipboard = MakeHeaderButton("Type clipboard", OnTypeClipboard);
            btnView = MakeHeaderButton("View ▾", delegate { ShowViewMenu(); });
            btnView.Margin = new Padding(16, 7, 0, 0);

            tips.SetToolTip(btnPower, "Start, shut down, restart, save, pause, turn off or reset the VM.\nRight-click a VM in the list for the same actions.");
            tips.SetToolTip(btnCheckpoints, "Take a checkpoint, revert to the current one, or apply, rename or delete any of the VM's checkpoints.");
            tips.SetToolTip(btnConsole, "The VM's console: full screen, enhanced session, reconnect, disconnect.");
            tips.SetToolTip(btnCtrlAltDel, "Send Ctrl+Alt+Del to the VM (or press Ctrl+Alt+End while the console has focus).");
            tips.SetToolTip(btnTypeClipboard, "Type the clipboard text into the VM as keystrokes, using your keyboard layout\n(the VM should use the same layout). In an enhanced session, paste with Ctrl+V instead.\nWhile it types, the button stops it. Shortcut: Ctrl+Shift+V.");
            tips.SetToolTip(btnView, "Show or hide the VM list, split view, zoom to fit.");

            var headerLeft = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = HeaderBack };
            if (Brand.Logo != null)
            {
                // The falconea logo at the very left of the header, 22px high with its width following.
                var logo = new PictureBox
                {
                    Image = Brand.Logo,
                    SizeMode = PictureBoxSizeMode.Zoom,
                    Size = new Size(Brand.Logo.Width * 22 / Brand.Logo.Height, 22),
                    Margin = new Padding(14, 9, 4, 0),
                    BackColor = HeaderBack,
                };
                tips.SetToolTip(logo, Brand.NameAndVersion + " — click for details");
                logo.Cursor = Cursors.Hand;
                logo.Click += delegate { ShowAbout(); };
                headerLeft.Controls.Add(logo);
            }
            headerLeft.Controls.Add(headerTitle);
            headerLeft.Controls.Add(headerStatus);

            var headerRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                BackColor = HeaderBack,
                Padding = new Padding(0, 0, 6, 0),
            };
            headerRight.Controls.Add(btnPower);
            headerRight.Controls.Add(btnCheckpoints);
            headerRight.Controls.Add(btnConsole);
            headerRight.Controls.Add(btnCtrlAltDel);
            headerRight.Controls.Add(btnTypeClipboard);
            headerRight.Controls.Add(btnView);

            var header = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = HeaderBack };
            header.Controls.Add(headerLeft);
            header.Controls.Add(headerRight);

            var right = new Panel { Dock = DockStyle.Fill };
            right.Controls.Add(content);

            // ---- left side: the VM list ----
            vmList = new BufferedListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = SidebarBack,
                ForeColor = TextMain,
                DrawMode = DrawMode.OwnerDrawFixed,
                IntegralHeight = false,
                ItemHeight = 46,
            };
            vmList.DrawItem += DrawVmItem;
            vmList.SelectedIndexChanged += OnVmSelected;
            vmList.MouseDown += OnVmListMouseDown;
            vmList.MouseUp += OnVmListMouseUp;
            vmList.KeyDown += OnVmListKeyDown;
            vmList.HandleCreated += delegate { if (!Brand.HighContrast) SetWindowTheme(vmList.Handle, "DarkMode_Explorer", null); };

            var sidebarTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 40,
                Text = "VIRTUAL MACHINES",
                ForeColor = TextDim,
                Font = new Font("Segoe UI Semibold", 8.25f),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(14, 0, 0, 0),
            };
            var versionLabel = new Label
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                Text = Brand.Version,
                ForeColor = TextDim,
                Font = subFont,
                Padding = new Padding(0, 13, 12, 0),
                Cursor = Cursors.Hand,
            };
            versionLabel.Click += delegate { ShowAbout(); };
            tips.SetToolTip(versionLabel, Brand.NameAndVersion + " — click for details");
            sidebarTitle.Controls.Add(versionLabel);

            // Which host the list shows; a click opens another one (in its own window) or a recent one.
            hostButton = new Label
            {
                Dock = DockStyle.Top,
                Height = 22,
                Text = "on " + HostName + AsUserSuffix + " ▾",
                ForeColor = Link,
                Font = subFont,
                TextAlign = ContentAlignment.TopLeft,
                Padding = new Padding(14, 0, 0, 0),
                Cursor = Cursors.Hand,
                UseMnemonic = false,
            };
            hostButton.Click += delegate { ShowHostMenu(); };
            tips.SetToolTip(hostButton, "Open another Hyper-V host, each in its own window (Ctrl+O).");

            // Typing here narrows the list to VMs whose name contains the text. It only hides rows:
            // a VM it hides keeps its console.
            filterBox = new TextBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Brand.ConsoleBack,
                ForeColor = TextMain,
            };
            filterBox.HandleCreated += delegate { SendMessage(filterBox.Handle, EM_SETCUEBANNER, (IntPtr)1, "Filter VMs (Ctrl+F)"); };
            filterBox.TextChanged += delegate
            {
                filter = filterBox.Text.Trim();
                MergeVms(latest);
                UpdatePlaceholder();
            };
            filterBox.KeyDown += OnFilterKeyDown;
            var filterPanel = new Panel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(12, 2, 12, 7), BackColor = SidebarBack };
            filterPanel.Controls.Add(filterBox);
            sidebarStatus = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 30,
                ForeColor = TextDim,
                Font = subFont,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Padding = new Padding(14, 0, 0, 0),
                Text = "Loading…",
            };
            var refreshLink = new LinkLabel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                Text = "Refresh",
                LinkColor = Link,
                ActiveLinkColor = TextMain,
                Padding = new Padding(0, 7, 10, 0),
            };
            refreshLink.LinkClicked += delegate { RefreshVms(); };
            tips.SetToolTip(refreshLink, "Read the VMs again now (F5).");
            sidebarStatus.Controls.Add(refreshLink);

            chkStopped = new DarkCheckBox
            {
                Text = "Show stopped VMs",
                Dock = DockStyle.Bottom,
                Height = 26,
                BackColor = SidebarBack,
                Font = subFont,
                Padding = new Padding(14, 0, 0, 0),
                Checked = settings.ShowStopped,
            };
            chkStopped.CheckedChanged += delegate { MergeVms(latest); UpdatePlaceholder(); };
            tips.SetToolTip(chkStopped, "List VMs that are off or saved too, so they can be started from here.");

            sidebar = new Panel { Dock = DockStyle.Left, Width = Math.Max(150, Math.Min(settings.SidebarWidth, 800)), BackColor = SidebarBack };
            // Top-docked controls dock in reverse order of adding: the title ends up on top, then the host, then the filter.
            sidebar.Controls.Add(vmList);
            sidebar.Controls.Add(filterPanel);
            sidebar.Controls.Add(hostButton);
            sidebar.Controls.Add(sidebarTitle);
            sidebar.Controls.Add(chkStopped);
            sidebar.Controls.Add(sidebarStatus);

            // Drag to resize the VM list.
            splitter = new Splitter
            {
                Dock = DockStyle.Left,
                Width = 5,
                MinSize = 150,
                MinExtra = 400,
                BackColor = Brand.SplitterBack,
            };
            splitter.SplitterMoved += delegate { vmList.Invalidate(); };

            // The header spans the full width, above the VM list too.
            Controls.Add(right);
            Controls.Add(splitter);
            Controls.Add(sidebar);
            Controls.Add(header);

            refreshTimer = new Timer { Interval = 4000 };
            refreshTimer.Tick += delegate { RefreshVms(); };
            focusTimer = new Timer { Interval = 200 };
            focusTimer.Tick += delegate { TrackConsoleFocus(); };
            selectTimer = new Timer { Interval = 350 };
            selectTimer.Tick += delegate
            {
                selectTimer.Stop();
                var vm = vmList.SelectedItem as VmInfo;
                if (vm != null && !splitView) ShowSingle(vm);
            };

            zoomToFit = settings.ZoomToFit;
            if (!settings.SidebarVisible) SetMenuVisible(false);
            LayoutSessions();
            UpdateHeader();
        }

        private Button MakeHeaderButton(string text, EventHandler onClick)
        {
            var b = new DarkButton
            {
                Text = text,
                AutoSize = true,
                Margin = new Padding(4, 7, 0, 0),
                Height = 26,
            };
            b.Click += onClick;
            return b;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Brand.ApplyTitleBar(this);
        }

        /// <summary>
        /// Keyboard shortcuts. They work while the keyboard is in the VM list or the header: a console
        /// sends every key to its VM (click the list first to use them).
        /// </summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.F5:
                    RefreshVms();
                    return true;
                case Keys.F11:
                    if (active != null) active.EnterFullScreen();
                    return true;
                case Keys.Control | Keys.B:
                    SetMenuVisible(!sidebarShown);
                    return true;
                case Keys.Control | Keys.O:
                    AskHost(false);
                    return true;
                case Keys.Control | Keys.Shift | Keys.O:
                    AskHost(true);
                    return true;
                case Keys.Control | Keys.F:
                    if (!sidebarShown) SetMenuVisible(true);
                    filterBox.Focus();
                    filterBox.SelectAll();
                    return true;
                case Keys.Control | Keys.Shift | Keys.V:
                    if (btnTypeClipboard.Enabled) OnTypeClipboard(btnTypeClipboard, EventArgs.Empty);
                    return true;
            }
            Keys key = keyData & Keys.KeyCode;
            if ((keyData & Keys.Modifiers) == Keys.Control && key >= Keys.D1 && key <= Keys.D9)
            {
                SelectVmAt(key - Keys.D1);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>Ctrl+1…9: opens the list's first to ninth VM, or in split view adds it to the grid (or makes its tile active).</summary>
        private void SelectVmAt(int index)
        {
            if (index < 0 || index >= vmList.Items.Count) return;
            var vm = (VmInfo)vmList.Items[index];
            if (!splitView)
            {
                ShowSingle(vm);
                SyncListSelection();
                return;
            }
            VmSession session;
            if (sessions.TryGetValue(vm.Id, out session) && shown.Contains(session))
            {
                SetActive(session);
                BeginInvoke((Action)session.FocusConsole);
            }
            else ToggleInSplit(vm);
            SyncListSelection();
        }

        /// <summary>
        /// Puts the window where it was last time. The first time, or when that place is on no screen
        /// now, it opens at 1440×920 (smaller where the screen is) in the middle of the screen under the mouse.
        /// A window opened from another one (another host) opens a little below and right of it.
        /// </summary>
        private void PlaceWindow(Rectangle near)
        {
            StartPosition = FormStartPosition.Manual;
            if (!near.IsEmpty)
            {
                Rectangle from = near;
                from.Offset(32, 32);
                if (IsOnScreen(from))
                {
                    Bounds = from;
                    return;
                }
            }
            Rectangle saved = settings.WindowBounds;
            if (!saved.IsEmpty && IsOnScreen(saved))
            {
                Bounds = saved;
            }
            else
            {
                Rectangle work = Screen.FromPoint(MousePosition).WorkingArea;
                int w = Math.Min(1440, work.Width), h = Math.Min(920, work.Height);
                Bounds = new Rectangle(work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2, w, h);
            }
            if (settings.Maximized) WindowState = FormWindowState.Maximized;
        }

        /// <summary>Enough of the window's title bar is on one of the screens to grab it.</summary>
        private static bool IsOnScreen(Rectangle bounds)
        {
            var titleBar = new Rectangle(bounds.X, bounds.Y, bounds.Width, 30);
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle visible = Rectangle.Intersect(screen.WorkingArea, titleBar);
                if (visible.Width >= 120 && visible.Height >= 20) return true;
            }
            return false;
        }

        /// <summary>Remembers the window and the view for the next run (see <see cref="AppSettings"/>).</summary>
        private void SaveSettings()
        {
            settings.Maximized = WindowState == FormWindowState.Maximized;
            settings.WindowBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            settings.SidebarWidth = sidebar.Width;
            settings.SidebarVisible = sidebarShown;
            settings.ZoomToFit = zoomToFit;
            settings.ShowStopped = chkStopped.Checked;
            settings.Save();   // EnhancedVms is kept up to date as it changes
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Application.AddMessageFilter(this);
            RefreshVms();
            refreshTimer.Start();
            focusTimer.Start();
        }

        /// <summary>
        /// The RDP control reads input on its own thread, so clicks inside a console never reach
        /// this thread's message loop. Instead, follow keyboard focus into a split-view tile.
        /// </summary>
        private void TrackConsoleFocus()
        {
            if (!splitView || shown.Count < 2 || ActiveForm != this) return;
            var info = new GUITHREADINFO();
            info.cbSize = Marshal.SizeOf(info);
            if (!GetGUIThreadInfo(0, ref info) || info.hwndFocus == IntPtr.Zero) return;
            foreach (VmSession s in shown)
            {
                if (s != active && s.IsHandleCreated && IsChild(s.Handle, info.hwndFocus))
                {
                    SetActive(s);
                    break;
                }
            }
        }

        /// <summary>Makes a split-view tile active when its caption or status overlay is clicked.</summary>
        public bool PreFilterMessage(ref Message m)
        {
            const int WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204, WM_MBUTTONDOWN = 0x207;
            if (m.Msg != WM_LBUTTONDOWN && m.Msg != WM_RBUTTONDOWN && m.Msg != WM_MBUTTONDOWN) return false;
            foreach (VmSession s in shown)
            {
                if (s != active && s.IsHandleCreated && (m.HWnd == s.Handle || IsChild(s.Handle, m.HWnd)))
                {
                    SetActive(s);
                    break;
                }
            }
            return false;
        }

        // ---------------- VM list refresh ----------------

        private async void RefreshVms()
        {
            // One refresh at a time; a request during one runs again when it ends, so the state an
            // operation just changed is never left to the next tick.
            if (refreshing) { refreshAgain = true; return; }
            refreshing = true;
            try
            {
                List<VmInfo> all = await Task.Run(() => HyperV.GetVms(wmiHost));
                if (IsDisposed) return;
                loaded = true;
                hostError = null;
                if (!hostRecorded && hostKey.Length > 0)
                {
                    hostRecorded = true;
                    settings.AddRecentHost(wmiHost, Program.NetworkUser);
                }
                MergeVms(all);
                int live = all.Count(v => v.IsLive);
                // How many consoles are connected, on screen or in the background (each holds a connection).
                int connected = sessions.Values.Count(x => x.IsOpen);
                countsText = live + " running · " + (all.Count - live) + " stopped" +
                             (connected > 0 ? " · " + connected + " connected" : "");
                UpdateSidebarStatus();
                tips.SetToolTip(sidebarStatus, "Read at " + DateTime.Now.ToString("HH:mm:ss") +
                                               (connected > 0 ? ". " + connected + " console" + (connected == 1 ? " is" : "s are") +
                                                " connected; Console ▾ disconnects those not on screen." : "."));
                UpdatePlaceholder();
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    // Said in full in the console area (when no console is shown) and in the tooltip here.
                    loaded = true;
                    hostError = DescribeHostError(ex);
                    hostDeniedAccess = IsAccessDenied(ex);
                    sidebarStatus.ForeColor = StatusDisconnected;
                    sidebarStatus.Text = "Can't read the VMs · " + DateTime.Now.ToString("HH:mm:ss");
                    tips.SetToolTip(sidebarStatus, hostError);
                    UpdatePlaceholder();
                }
            }
            finally
            {
                refreshing = false;
                if (refreshAgain && !IsDisposed)
                {
                    refreshAgain = false;
                    RefreshVms();
                }
            }
        }

        /// <summary>
        /// Running and paused VMs are listed always; stopped ones when asked for, while something is
        /// being done to them, or while their console is on screen (a VM you just turned off stays
        /// where you were looking at it, with Start).
        /// </summary>
        private bool IsListed(VmInfo vm)
        {
            if (vm.IsLive || chkStopped.Checked || busy.ContainsKey(vm.Id)) return true;
            VmSession s;
            return sessions.TryGetValue(vm.Id, out s) && shown.Contains(s);
        }

        private void MergeVms(List<VmInfo> all)
        {
            latest = all;
            foreach (VmInfo vm in all)
            {
                VmSession s;
                if (sessions.TryGetValue(vm.Id, out s)) s.UpdateVm(vm);
            }
            // VMs that are no longer listed lose their console session. The filter only hides rows,
            // so a VM it hides keeps its console.
            List<VmInfo> kept = all.Where(IsListed).ToList();
            var alive = new HashSet<Guid>(kept.Select(v => v.Id));
            bool removed = false;
            foreach (Guid id in sessions.Keys.Where(id => !alive.Contains(id)).ToList())
            {
                VmSession s = sessions[id];
                sessions.Remove(id);
                shown.Remove(s);
                if (s == active) active = shown.LastOrDefault();
                s.Dispose();
                removed = true;
            }

            List<VmInfo> vms = kept.Where(MatchesFilter).ToList();
            // A selection is what the list shows: a VM the filter hides, or that leaves the list, drops out of it.
            var listed = new HashSet<Guid>(vms.Select(v => v.Id));
            if (marked.RemoveWhere(id => !listed.Contains(id)) > 0) UpdateSidebarStatus();
            var old = vmList.Items.Cast<VmInfo>().ToList();
            bool same = old.Count == vms.Count && old.Zip(vms, (a, b) => a.Id == b.Id && a.Name == b.Name && a.State == b.State).All(x => x);
            if (same && !removed)
            {
                // Nothing to redraw: a session's connection and an operation repaint the list themselves.
                UpdateHeader();
                return;
            }

            suppressSelection = true;
            try
            {
                vmList.BeginUpdate();
                vmList.Items.Clear();
                foreach (VmInfo vm in vms) vmList.Items.Add(vm);
                SyncListSelection();
                vmList.EndUpdate();
            }
            finally
            {
                suppressSelection = false;
            }

            LayoutSessions();
            UpdateHeader();
        }

        private bool MatchesFilter(VmInfo vm)
        {
            return filter.Length == 0 || (vm.Name ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// In the filter box: Enter opens the first VM listed, Down moves into the list, Esc clears the
        /// filter (or, when it is empty, moves into the list).
        /// </summary>
        private void OnFilterKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    SelectVmAt(0);
                    break;
                case Keys.Down:
                    vmList.Focus();
                    break;
                case Keys.Escape:
                    if (filterBox.TextLength > 0) filterBox.Clear();
                    else vmList.Focus();
                    break;
                default:
                    return;
            }
            e.Handled = true;
            e.SuppressKeyPress = true;   // no beep
        }

        /// <summary>Keeps the list box's own selection on the active VM so keyboard navigation starts there.</summary>
        private void SyncListSelection()
        {
            bool prev = suppressSelection;
            suppressSelection = true;
            int idx = -1;
            if (active != null)
                for (int i = 0; i < vmList.Items.Count; i++)
                    if (((VmInfo)vmList.Items[i]).Id == active.Vm.Id) { idx = i; break; }
            vmList.SelectedIndex = idx;
            suppressSelection = prev;
        }

        // ---------------- showing VMs ----------------

        /// <summary>
        /// Single view: a click opens the VM at once. Arrow keys open the VM they stop on, after a moment,
        /// so passing over VMs doesn't connect a console to each (they would all stay connected).
        /// Split view uses mouse clicks (see OnVmListMouseDown) instead.
        /// </summary>
        private void OnVmSelected(object sender, EventArgs e)
        {
            selectTimer.Stop();
            if (suppressSelection || splitView) return;
            if ((ModifierKeys & (Keys.Control | Keys.Shift)) != 0) return;   // selecting VMs for an action, not opening one
            var vm = vmList.SelectedItem as VmInfo;
            if (vm == null) return;
            if ((MouseButtons & MouseButtons.Left) != 0) ShowSingle(vm);
            else selectTimer.Start();
        }

        /// <summary>
        /// Split view: a click on a VM adds it to the grid, or makes it the active tile when it is there
        /// already. Only its tick box (or ✕ on the tile) takes it out, so choosing a tile never loses it.
        /// </summary>
        private void OnVmListMouseDown(object sender, MouseEventArgs e)
        {
            // Ctrl+click selects or unselects a VM for an action on several, Shift+click a range; neither opens it.
            if (e.Button == MouseButtons.Left && (ModifierKeys & (Keys.Control | Keys.Shift)) != 0)
            {
                int at = vmList.IndexFromPoint(e.Location);
                if (at >= 0) MarkWithClick(at, (ModifierKeys & Keys.Shift) != 0);
                BeginInvoke((Action)SyncListSelection);
                return;
            }
            if (!splitView || e.Button != MouseButtons.Left) return;
            int idx = vmList.IndexFromPoint(e.Location);
            if (idx < 0) return;
            var vm = (VmInfo)vmList.Items[idx];
            Rectangle box = SplitBoxHitArea(vmList.GetItemRectangle(idx));
            VmSession session;
            bool inGrid = sessions.TryGetValue(vm.Id, out session) && shown.Contains(session);

            if (box.Contains(e.Location)) ToggleInSplit(vm);
            else if (!inGrid) ToggleInSplit(vm);
            else
            {
                SetActive(session);
                BeginInvoke((Action)session.FocusConsole);
            }
            BeginInvoke((Action)SyncListSelection);
        }

        /// <summary>The tick box a list row shows in split view (drawn by <see cref="DrawVmItem"/>).</summary>
        private static Rectangle SplitBox(Rectangle row)
        {
            const int box = 14;
            return new Rectangle(row.Right - box - 14, row.Y + (row.Height - box) / 2, box, box);
        }

        /// <summary>Where a click counts as a click on the tick box: the box with some room around it.</summary>
        private static Rectangle SplitBoxHitArea(Rectangle row)
        {
            Rectangle box = SplitBox(row);
            return new Rectangle(box.X - 10, row.Y, row.Right - box.X + 10, row.Height);
        }

        private VmSession GetOrCreateSession(VmInfo vm)
        {
            VmSession session;
            if (!sessions.TryGetValue(vm.Id, out session))
            {
                session = new VmSession(vm, rdpServer)
                {
                    Visible = false,
                    FillArea = zoomToFit,
                    Busy = busy.ContainsKey(vm.Id),
                    Enhanced = settings.EnhancedVms.Contains(vm.Id),
                };
                session.StateChanged += OnSessionStateChanged;
                session.CloseRequested += delegate { RemoveFromSplit(session); };
                session.StartRequested += delegate { StartVm(session.Vm); };
                sessions[vm.Id] = session;
                content.Controls.Add(session);
            }
            return session;
        }

        private void ShowSingle(VmInfo vm)
        {
            VmSession session = GetOrCreateSession(vm);
            shown.Clear();
            shown.Add(session);
            active = session;
            Present(session);
        }

        private void ToggleInSplit(VmInfo vm)
        {
            VmSession session = GetOrCreateSession(vm);
            if (shown.Contains(session))
            {
                RemoveFromSplit(session);
                return;
            }
            shown.Add(session);
            active = session;
            Present(session);
        }

        private void RemoveFromSplit(VmSession session)
        {
            shown.Remove(session);
            if (active == session) active = shown.LastOrDefault();
            LayoutSessions();
            UpdateHeader();
            SyncListSelection();
            vmList.Invalidate();
        }

        /// <summary>Lays out the screen with <paramref name="session"/> visible, then connects or focuses it.</summary>
        private void Present(VmSession session)
        {
            LayoutSessions();
            UpdateHeader();
            vmList.Invalidate();
            if (session.State == SessionState.Idle) session.Connect();
            else BeginInvoke((Action)session.FocusConsole);
        }

        private void SetActive(VmSession session)
        {
            active = session;
            foreach (VmSession s in shown) s.IsActive = splitView && s == active;
            UpdateHeader();
            SyncListSelection();
            vmList.Invalidate();
        }

        private void LayoutSessions()
        {
            Rectangle area = content.ClientRectangle;
            int n = shown.Count;

            if (!splitView)
            {
                if (n > 0) shown[0].Bounds = area;
            }
            else if (n > 0 && area.Width > 0 && area.Height > 0)
            {
                LayoutGrid(area, n);
            }

            foreach (VmSession s in sessions.Values)
            {
                s.ShowCaption = splitView;
                s.IsActive = splitView && s == active;
                s.Visible = shown.Contains(s);
            }

            placeholder.Visible = n == 0;
            UpdatePlaceholder();
        }

        /// <summary>
        /// What the console area says when no console is on screen: why the VMs can't be read, that there
        /// are none (or none running), or how to open one. A button offers the next step where there is one.
        /// </summary>
        private void UpdatePlaceholder()
        {
            string text, button = null;
            Action action = null;
            if (hostError != null && hostDeniedAccess && hostKey.Length > 0)
            {
                // Another account may be allowed: open the host again as it (F5 still tries this one again).
                text = "Can't read the virtual machines on " + HostName + AsUserSuffix + ".\n\n" + hostError + "\n\nF5 tries again.";
                button = "Connect as another user…";
                action = delegate { OpenAsOtherUser(wmiHost, true); };
            }
            else if (hostError != null)
            {
                text = "Can't read the virtual machines on " + HostName + ".\n\n" + hostError;
                button = "Try again";
                action = RefreshVms;
            }
            else if (!loaded)
            {
                text = "Reading the virtual machines on " + HostName + "…";
            }
            else if (latest.Count == 0)
            {
                text = "There are no virtual machines on " + HostName + ".";
            }
            else if (vmList.Items.Count == 0 && filter.Length > 0)
            {
                text = "No virtual machine matches “" + filter + "”" + (chkStopped.Checked ? "." : " (stopped VMs aren't listed).");
                button = "Clear filter";
                action = delegate { filterBox.Clear(); };
            }
            else if (vmList.Items.Count == 0)
            {
                int stopped = latest.Count(v => !v.IsLive);
                text = "No virtual machine is running on " + HostName + ".";
                button = "Show stopped VMs (" + stopped + ")";
                action = delegate { chkStopped.Checked = true; };
            }
            else if (!sidebarShown)
            {
                text = "The VM list is hidden.";
                button = "Show VM list";
                action = delegate { SetMenuVisible(true); };
            }
            else if (splitView)
            {
                text = "Split view: click virtual machines in the list to add them here.\nUntick one in the list (or click ✕ on its tile) to remove it.";
            }
            else
            {
                text = "Select a virtual machine in the list to open its console.";
            }

            placeholderText.Text = text;
            placeholderText.ForeColor = hostError != null ? Brand.TextOverlay : TextDim;
            placeholderButton.Text = button ?? "";
            placeholderButton.Visible = button != null;
            placeholderAction = action;
        }

        private static bool IsAccessDenied(Exception ex)
        {
            var wmi = ex as ManagementException;
            return ex is UnauthorizedAccessException || (wmi != null && wmi.ErrorCode == ManagementStatus.AccessDenied);
        }

        /// <summary>A failure to read the VMs, said with what to do about it where the cause is known.</summary>
        private string DescribeHostError(Exception ex)
        {
            var wmi = ex as ManagementException;
            var com = ex as COMException;
            if (IsAccessDenied(ex))
                return hostKey.Length > 0
                    ? "Access denied: " + (Program.NetworkUser ?? "your account") + " may not manage Hyper-V on " + HostName +
                      ". Use an account that is an administrator or in Hyper-V Administrators there."
                    : "Access denied. Run the app as an administrator, or add your account to the Hyper-V Administrators group on " + HostName + ".";
            if (wmi != null && wmi.ErrorCode == ManagementStatus.InvalidNamespace)
                return "Hyper-V's management service isn't available on " + HostName + ". Is the Hyper-V role installed?";
            if (com != null && unchecked((uint)com.ErrorCode) == 0x800706BA)
                return HostName + " can't be reached (the RPC server is unavailable). Check the name, the network and that the firewall allows remote WMI.";
            return ex.Message;
        }

        /// <summary>The host as the app's messages name it.</summary>
        private string HostName
        {
            get { return wmiHost == "." ? "this computer" : wmiHost; }
        }

        /// <summary>Which host this window shows, as <see cref="HostKeyOf"/> gives it.</summary>
        internal string HostKey
        {
            get { return hostKey; }
        }

        /// <summary>
        /// A host's identity for "is a window open on it already": empty for this computer (however it
        /// is named), otherwise the name in capitals.
        /// </summary>
        internal static string HostKeyOf(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return "";
            string h = host.Trim();
            if (h == "." || string.Equals(h, "localhost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(h, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                return "";
            return h.ToUpperInvariant();
        }

        /// <summary>" as CORP\admin" for a remote host when this process uses another account on the network, else "".</summary>
        private string AsUserSuffix
        {
            get { return hostKey.Length > 0 && Program.NetworkUser != null ? " as " + Program.NetworkUser : ""; }
        }

        /// <summary>
        /// This computer, the hosts opened lately (and as which account), another host, or another host as
        /// another account. Each opens in its own window; one as another account, in its own process.
        /// </summary>
        private void ShowHostMenu()
        {
            settings.RefreshRecentHosts();   // another of the app's processes may have opened some
            ContextMenuStrip menu = NewMenu();
            menu.ShowCheckMargin = true;

            ToolStripMenuItem local = Item("This computer", true, delegate { Program.OpenWindow(null, this); });
            local.Checked = hostKey.Length == 0;
            menu.Items.Add(local);
            foreach (RecentHost recent in settings.RecentHosts)
            {
                RecentHost entry = recent;
                // This process's own account (or none named): a window here. Another account: its own process.
                bool here = entry.User == null || string.Equals(entry.User, Program.NetworkUser, StringComparison.OrdinalIgnoreCase);
                ToolStripMenuItem item = Item(entry.Label + (here ? "" : "…"), true, delegate
                {
                    if (here) Program.OpenWindow(entry.Host, this);
                    else OpenAsOtherUser(entry.Host, entry.User, false);
                });
                item.Checked = here && HostKeyOf(entry.Host) == hostKey;
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem other = Item("Open another host…", true, delegate { AskHost(false); });
            other.ShortcutKeyDisplayString = "Ctrl+O";
            menu.Items.Add(other);
            ToolStripMenuItem asOther = Item("Open a host as another user…", true, delegate { AskHost(true); });
            asOther.ShortcutKeyDisplayString = "Ctrl+Shift+O";
            asOther.ToolTipText = "For a host your Windows account may not manage: Windows asks for another account,\nand the app opens the host again using it on the network (like runas /netonly).";
            menu.Items.Add(asOther);
            if (settings.RecentHosts.Count > 0)
                menu.Items.Add(Item("Forget recent hosts", true, delegate { settings.ForgetRecentHosts(); }));
            menu.Show(hostButton, new Point(10, hostButton.Height));
        }

        /// <summary>Asks for a host's name and opens it in a new window, as this account or (<paramref name="asOtherUser"/>) another.</summary>
        private void AskHost(bool asOtherUser)
        {
            string name = TextPrompt.Ask(this, asOtherUser ? "Open Hyper-V host as another user" : "Open Hyper-V host",
                "Name or address of the Hyper-V host (it opens in a new window):", "", 253);
            if (name == null) return;
            if (Uri.CheckHostName(name) == UriHostNameType.Unknown)
            {
                DarkDialog.Show(this, "“" + name + "” isn't a host name or address.", "Use a computer name (HV-HOST01), a DNS name or an IP address.", DialogKind.Warning);
                return;
            }
            if (!asOtherUser) Program.OpenWindow(name, this);
            else if (HostKeyOf(name).Length == 0)
                DarkDialog.Show(this, "This computer is managed with the account the app runs as.",
                    "Another account is used on the network only, so it applies to remote hosts. To use another account here, run the app as it.",
                    DialogKind.Information);
            else OpenAsOtherUser(name, LastUserFor(name), false);
        }

        /// <summary>The account a host was last opened as, to suggest it again.</summary>
        private string LastUserFor(string host)
        {
            RecentHost last = settings.RecentHosts.FirstOrDefault(r => r.User != null && HostKeyOf(r.Host) == HostKeyOf(host));
            return last == null ? Program.NetworkUser : last.User;
        }

        private void OpenAsOtherUser(string host, bool replaceThisWindow)
        {
            OpenAsOtherUser(host, LastUserFor(host), replaceThisWindow);
        }

        /// <summary>
        /// Opens a host as another account in a new process (see OtherUser). From a window that couldn't read
        /// the host (<paramref name="replaceThisWindow"/>), the new window takes its place.
        /// </summary>
        private void OpenAsOtherUser(string host, string suggestedUser, bool replaceThisWindow)
        {
            string error;
            Rectangle near = Program.BoundsOf(this);
            if (replaceThisWindow) near.Offset(-32, -32);   // the new window opens exactly where this one was
            OtherUserResult result = OtherUser.Open(this, host, suggestedUser, near, out error);
            if (result == OtherUserResult.Failed)
                DarkDialog.Show(this, "Could not open " + host + " as another user.", error, DialogKind.Warning);
            else if (result == OtherUserResult.Opened && replaceThisWindow)
                Close();
        }

        /// <summary>Picks the column count that gives the largest 4:3 consoles; a short last row is stretched.</summary>
        private void LayoutGrid(Rectangle area, int n)
        {
            int bestCols = 1;
            double bestScale = -1;
            for (int cols = 1; cols <= n; cols++)
            {
                int rows = (n + cols - 1) / cols;
                double tw = (area.Width - TileGap * (cols + 1)) / (double)cols;
                double th = (area.Height - TileGap * (rows + 1)) / (double)rows - 30; // minus caption + border
                double scale = Math.Min(tw / 4.0, th / 3.0);
                if (scale > bestScale) { bestScale = scale; bestCols = cols; }
            }

            int rowCount = (n + bestCols - 1) / bestCols;
            int tileH = Math.Max(60, (area.Height - TileGap * (rowCount + 1)) / rowCount);
            for (int row = 0; row < rowCount; row++)
            {
                int inRow = Math.Min(bestCols, n - row * bestCols);
                int tileW = Math.Max(100, (area.Width - TileGap * (inRow + 1)) / inRow);
                for (int col = 0; col < inRow; col++)
                {
                    VmSession s = shown[row * bestCols + col];
                    s.Bounds = new Rectangle(
                        area.X + TileGap + col * (tileW + TileGap),
                        area.Y + TileGap + row * (tileH + TileGap),
                        tileW, tileH);
                }
            }
        }

        private void SetSplitView(bool on)
        {
            splitView = on;
            if (!splitView)
            {
                // Back to a single console: keep the active one, the others stay connected in the background.
                shown.Clear();
                if (active != null) shown.Add(active);
            }
            LayoutSessions();
            UpdateHeader();
            SyncListSelection();
            vmList.Invalidate();
            if (active != null) BeginInvoke((Action)active.FocusConsole);
        }

        /// <summary>Hides the VM list so the consoles get the full window width; the list keeps its dragged width.</summary>
        private void SetMenuVisible(bool show)
        {
            sidebarShown = show;
            SuspendLayout();
            sidebar.Visible = show;
            splitter.Visible = show;
            ResumeLayout();
            UpdatePlaceholder();
            if (active != null && IsHandleCreated) BeginInvoke((Action)active.FocusConsole);
        }

        /// <summary>Basic consoles are always shrunk to fit; with zoom to fit they are enlarged to fit as well.</summary>
        private void SetZoomToFit(bool on)
        {
            zoomToFit = on;
            foreach (VmSession s in sessions.Values) s.FillArea = on;
            if (active != null) BeginInvoke((Action)active.FocusConsole);
        }

        private void OnSessionStateChanged(object sender, EventArgs e)
        {
            vmList.Invalidate();
            if (sender == active) UpdateHeader();
        }

        private void UpdateHeader()
        {
            bool has = active != null;
            headerTitle.Text = has ? active.Vm.Name : splitView ? "Split view" : "No VM selected";
            Text = has ? active.Vm.Name + " — " + baseTitle : baseTitle;   // the taskbar and Alt+Tab name the VM
            string doing = has ? BusyText(active.Vm.Id) : null;
            string status = !has ? ""
                : doing != null ? doing + (active.Vm.IsLive ? " · " + active.ShortStatus : "")
                : active.Vm.IsLive ? active.Vm.StateText + " · " + active.ShortStatus
                : active.Vm.StateText;
            if (typing && typingTarget == active)
                status = "Typing the clipboard… " + typingPercent + "%" + (status.Length > 0 ? " · " + status : "");
            if (splitView) status += (status.Length > 0 ? "   |   " : "") + shown.Count + " in split view";
            headerStatus.Text = status;

            bool live = has && active.Vm.IsLive;
            btnPower.Enabled = has && doing == null;
            btnCheckpoints.Enabled = has && doing == null;
            btnConsole.Enabled = has;
            btnCtrlAltDel.Enabled = live && !active.IsEnhancedConnection;
            // While typing, the button stops it (whichever VM it types into).
            btnTypeClipboard.Text = typing ? "Stop typing" : "Type clipboard";
            btnTypeClipboard.Enabled = typing || (live && !active.IsEnhancedConnection);
        }

        // ---------------- header menus ----------------

        /// <summary>
        /// A new menu for a header button or a right-click. A menu is kept until the next one opens:
        /// an item's handler may still be running (a confirmation is modal) after its menu has closed.
        /// </summary>
        private ContextMenuStrip NewMenu()
        {
            if (openMenu != null) openMenu.Dispose();
            openMenu = DarkMenuRenderer.NewMenu();
            return openMenu;
        }

        /// <summary>The active VM's console: full screen, enhanced session, reconnect, disconnect.</summary>
        private void ShowConsoleMenu()
        {
            if (active == null) return;
            VmSession target = active;
            VmInfo vm = target.Vm;
            bool live = vm.IsLive;
            ContextMenuStrip menu = NewMenu();
            menu.ShowCheckMargin = true;

            ToolStripMenuItem full = Item("Full screen", target.CanGoFullScreen, delegate { target.EnterFullScreen(); });
            full.ShortcutKeyDisplayString = "F11";
            full.ToolTipText = "Show this console on the whole screen.\nCtrl+Alt+Break or the bar at the top of the screen brings it back.";
            menu.Items.Add(full);
            menu.Items.Add(new ToolStripSeparator());

            // Hyper-V says whether the guest offers an enhanced session; asking for one while it doesn't
            // shows the basic console until it does. Unticking is always possible.
            ToolStripMenuItem enhanced = Item("Enhanced session", target.Enhanced || !vm.EnhancedForbidden, delegate { ToggleEnhanced(target); });
            enhanced.Checked = target.Enhanced;
            enhanced.ToolTipText = "An RDP-based session with a shared clipboard, audio and a resolution that follows the window.\nThe choice is remembered for this VM.";
            menu.Items.Add(enhanced);
            string note = null;
            if (vm.EnhancedForbidden)
                note = "Not allowed by this host's Enhanced Session Mode Policy";
            else if (!vm.EnhancedAvailable)
                note = target.Enhanced ? "The guest doesn't offer it yet: basic console until it does" : "The guest doesn't offer it now";
            else if (target.Enhanced && target.State == SessionState.Connected && !target.IsEnhancedConnection)
                note = "It didn't start, so the basic console is shown";
            if (note != null) menu.Items.Add(new ToolStripLabel(note) { Margin = new Padding(22, 0, 8, 4) });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Item("Reconnect", live && target.State != SessionState.Connecting, delegate { target.Connect(); }));
            menu.Items.Add(Item("Disconnect", target.State == SessionState.Connected, delegate { target.Disconnect(); }));

            // Consoles left connected in the background (VMs looked at before) each hold a connection.
            List<VmSession> background = sessions.Values.Where(x => x.IsOpen && !shown.Contains(x)).ToList();
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem others = Item("Disconnect consoles not on screen" + (background.Count > 0 ? " (" + background.Count + ")" : ""),
                background.Count > 0, delegate { foreach (VmSession x in background) if (!x.IsDisposed) x.CloseConsole(); });
            others.ToolTipText = "Consoles of VMs you looked at stay connected so switching back is instant;\nthis closes those that aren't on screen now.";
            menu.Items.Add(others);
            menu.Show(btnConsole, new Point(0, btnConsole.Height));
        }

        /// <summary>The window's view: the VM list, split view, zoom to fit.</summary>
        private void ShowViewMenu()
        {
            ContextMenuStrip menu = NewMenu();
            menu.ShowCheckMargin = true;

            ToolStripMenuItem list = Item("Show VM list", true, delegate { SetMenuVisible(!sidebarShown); });
            list.ShortcutKeyDisplayString = "Ctrl+B";
            list.Checked = sidebarShown;
            list.ToolTipText = "Untick to hide the VM list and give the consoles the full window width.";
            ToolStripMenuItem split = Item("Split view", true, delegate { SetSplitView(!splitView); });
            split.Checked = splitView;
            split.ToolTipText = "Show several VMs side by side. Click VMs in the list to add them; untick them to remove them.";
            ToolStripMenuItem zoom = Item("Zoom to fit", true, delegate { SetZoomToFit(!zoomToFit); });
            zoom.Checked = zoomToFit;
            zoom.ToolTipText = "Basic consoles are always shrunk to fit their area; this enlarges them to fit too, keeping the aspect ratio.\nEnhanced sessions already match the window size.";

            menu.Items.Add(list);
            menu.Items.Add(split);
            menu.Items.Add(zoom);
            menu.Show(btnView, new Point(0, btnView.Height));
        }

        private void ToggleEnhanced(VmSession session)
        {
            if (session.IsDisposed) return;
            bool on = !session.Enhanced;
            if (on) settings.EnhancedVms.Add(session.Vm.Id);
            else settings.EnhancedVms.Remove(session.Vm.Id);
            session.SetEnhanced(on);   // reconnects only when that changes the kind of session open
            UpdateHeader();
        }

        // ---------------- power and checkpoint actions ----------------

        private void OnVmListMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            int idx = vmList.IndexFromPoint(e.Location);
            if (idx < 0) return;
            var vm = (VmInfo)vmList.Items[idx];
            // A right-click on one of several selected VMs acts on all of them.
            if (marked.Count > 1 && marked.Contains(vm.Id)) ShowBulkMenu(e.Location);
            else ShowVmMenu(vm, vmList, e.Location, true, true);
        }

        // ---------------- several VMs at once ----------------

        private void MarkWithClick(int index, bool range)
        {
            var vm = (VmInfo)vmList.Items[index];
            int anchor = -1;
            if (range && markAnchor.HasValue)
                for (int i = 0; i < vmList.Items.Count; i++)
                    if (((VmInfo)vmList.Items[i]).Id == markAnchor.Value) { anchor = i; break; }
            if (anchor >= 0)
            {
                for (int i = Math.Min(anchor, index); i <= Math.Max(anchor, index); i++)
                    marked.Add(((VmInfo)vmList.Items[i]).Id);
            }
            else
            {
                if (!marked.Remove(vm.Id)) marked.Add(vm.Id);
                markAnchor = vm.Id;
            }
            vmList.Invalidate();
            UpdateSidebarStatus();
        }

        /// <summary>In the VM list: Ctrl+A selects every VM listed, Space selects or unselects one, Esc clears the selection.</summary>
        private void OnVmListKeyDown(object sender, KeyEventArgs e)
        {
            var current = vmList.SelectedItem as VmInfo;
            if (e.KeyData == (Keys.Control | Keys.A))
            {
                foreach (VmInfo vm in vmList.Items) marked.Add(vm.Id);
            }
            else if (e.KeyData == Keys.Space && current != null)
            {
                if (!marked.Remove(current.Id)) marked.Add(current.Id);
                markAnchor = current.Id;
            }
            else if (e.KeyData == Keys.Escape && marked.Count > 0)
            {
                marked.Clear();
            }
            else return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            vmList.Invalidate();
            UpdateSidebarStatus();
        }

        private void ClearMarks()
        {
            marked.Clear();
            vmList.Invalidate();
            UpdateSidebarStatus();
        }

        /// <summary>The status line under the list: the selection when there is one, otherwise the counts. An error stays said.</summary>
        private void UpdateSidebarStatus()
        {
            if (hostError != null) return;
            if (marked.Count > 0)
            {
                sidebarStatus.ForeColor = Link;
                sidebarStatus.Text = marked.Count + " selected · right-click one for actions";
            }
            else
            {
                sidebarStatus.ForeColor = TextDim;
                sidebarStatus.Text = countsText;
            }
        }

        /// <summary>
        /// The right-click menu for several selected VMs. Each action applies to the selected VMs it fits
        /// (Start to those that are off, saved or paused, and so on) and says how many that is.
        /// </summary>
        private void ShowBulkMenu(Point at)
        {
            List<VmInfo> vms = latest.Where(v => marked.Contains(v.Id) && !busy.ContainsKey(v.Id)).ToList();
            List<VmInfo> startable = vms.Where(v => v.IsStopped || v.IsPaused).ToList();
            List<VmInfo> running = vms.Where(v => v.IsRunning).ToList();
            List<VmInfo> saveable = vms.Where(v => v.IsRunning || v.IsPaused).ToList();
            List<VmInfo> live = vms.Where(v => v.IsLive).ToList();
            List<VmInfo> settled = vms.Where(v => v.IsLive || v.IsStopped).ToList();

            ContextMenuStrip menu = NewMenu();
            var title = new ToolStripLabel(marked.Count + " virtual machines selected") { Margin = new Padding(6, 4, 6, 2) };
            title.Font = menuBoldFont;
            menu.Items.Add(title);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(BulkItem("Start", startable, false, delegate
            {
                OperateMany(startable, "Starting", "start", (h, n, p) => HyperV.Start(h, n, p));
            }));
            menu.Items.Add(BulkItem("Shut down", running, true, delegate
            {
                if (ConfirmMany("Shut down", running, "Each guest is asked to shut down; programs with unsaved work are closed."))
                    OperateMany(running, "Shutting down", "shut down", (h, n, p) => HyperV.ShutDown(h, n, false));
            }));
            menu.Items.Add(BulkItem("Save", saveable, false, delegate
            {
                OperateMany(saveable, "Saving", "save", (h, n, p) => HyperV.Save(h, n, p));
            }));
            menu.Items.Add(BulkItem("Turn off", live, true, delegate
            {
                if (ConfirmMany("Turn off", live, "This is pulling the power cord: anything unsaved in the guests is lost."))
                    OperateMany(live, "Turning off", "turn off", (h, n, p) => HyperV.TurnOff(h, n, p));
            }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(BulkItem("Take checkpoint", settled, true, delegate
            {
                string name = TextPrompt.Ask(this, "Take checkpoints", "Name of the new checkpoint of each of the " + settled.Count + " VMs:",
                    "Checkpoint (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ")", 100);
                if (name != null)
                    OperateMany(settled, "Taking checkpoint", "take a checkpoint of", (h, n, p) => HyperV.CreateCheckpoint(h, n, name, p));
            }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Item("Clear selection", true, delegate { ClearMarks(); }));
            menu.Show(vmList, at);
        }

        /// <summary>"Shut down (3)…": an action on the selected VMs it fits, unavailable when it fits none.</summary>
        private static ToolStripMenuItem BulkItem(string action, List<VmInfo> fits, bool asks, EventHandler onClick)
        {
            return Item(action + " (" + fits.Count + ")" + (asks ? "…" : ""), fits.Count > 0, onClick);
        }

        /// <summary>Asks before an action on several VMs, naming them (the first few).</summary>
        private bool ConfirmMany(string action, List<VmInfo> vms, string details)
        {
            const int Named = 8;
            string names = string.Join(", ", vms.Take(Named).Select(v => v.Name)) +
                           (vms.Count > Named ? " and " + (vms.Count - Named) + " more" : "");
            return Confirm(action + " " + vms.Count + " virtual machines?", names + "\n\n" + details, action);
        }

        /// <summary>
        /// Shows the power actions, the checkpoint actions or both for a VM. The menu opens at once; the
        /// checkpoints are read while it is open and replace its "Loading checkpoints…" line, so a slow
        /// host never holds up the power actions. Both together (the VM list's right-click) put the
        /// checkpoints in a submenu.
        /// </summary>
        private async void ShowVmMenu(VmInfo vm, Control anchor, Point at, bool power, bool checkpoints)
        {
            ContextMenuStrip menu = NewMenu();
            ToolStripItemCollection checkpointItems = null;

            if (power && checkpoints)
            {
                var title = new ToolStripLabel(vm.Name) { Margin = new Padding(6, 4, 6, 2) };
                title.Font = menuBoldFont;
                menu.Items.Add(title);
                menu.Items.Add(new ToolStripSeparator());
            }
            if (power) AddPowerItems(menu.Items, vm);
            if (power && checkpoints)
            {
                menu.Items.Add(new ToolStripSeparator());
                ToolStripMenuItem sub = Submenu("Checkpoints");
                menu.Items.Add(sub);
                checkpointItems = sub.DropDownItems;
            }
            else if (checkpoints) checkpointItems = menu.Items;

            if (checkpointItems != null)
            {
                checkpointItems.Add(ManageCheckpointsItem(vm));
                checkpointItems.Add(Item("Loading checkpoints…", false, null));
            }
            menu.Show(anchor, at);
            if (checkpointItems == null) return;

            string host = wmiHost, name = vm.WmiName;
            List<CheckpointInfo> list = null;
            string error = null;
            try
            {
                list = await Task.Run(() => HyperV.GetCheckpoints(host, name));
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            // Another menu may have replaced this one while the checkpoints were read.
            if (IsDisposed || menu != openMenu || menu.IsDisposed) return;

            checkpointItems.Clear();
            if (error != null)
            {
                checkpointItems.Add(ManageCheckpointsItem(vm));
                checkpointItems.Add(Item("Couldn't read the checkpoints: " + error.Replace("\r", " ").Replace("\n", " ").Trim(), false, null));
            }
            else
                AddCheckpointItems(checkpointItems, vm, list);
        }

        private void AddPowerItems(ToolStripItemCollection items, VmInfo vm)
        {
            bool idle = !busy.ContainsKey(vm.Id);
            items.Add(Item("Start", idle && vm.IsStopped, delegate { StartVm(vm); }));
            items.Add(Item("Shut down…", idle && vm.IsRunning, delegate
            {
                if (Confirm("Shut down " + vm.Name + "?", "The guest is asked to shut down; programs with unsaved work are closed.", "Shut down"))
                    Operate(vm, "Shutting down", "shut down", (h, n, p) => HyperV.ShutDown(h, n, false));
            }));
            items.Add(Item("Restart…", idle && vm.IsRunning, delegate
            {
                if (Confirm("Restart " + vm.Name + "?", "The guest is asked to restart; programs with unsaved work are closed.", "Restart"))
                    Operate(vm, "Restarting", "restart", (h, n, p) => HyperV.ShutDown(h, n, true));
            }));
            items.Add(new ToolStripSeparator());
            items.Add(Item("Save", idle && (vm.IsRunning || vm.IsPaused), delegate
            {
                Operate(vm, "Saving", "save", (h, n, p) => HyperV.Save(h, n, p));
            }));
            if (vm.IsPaused)
                items.Add(Item("Resume", idle, delegate { Operate(vm, "Resuming", "resume", (h, n, p) => HyperV.Resume(h, n, p)); }));
            else
                items.Add(Item("Pause", idle && vm.IsRunning, delegate { Operate(vm, "Pausing", "pause", (h, n, p) => HyperV.Pause(h, n, p)); }));
            items.Add(new ToolStripSeparator());
            items.Add(Item(vm.IsSaved ? "Turn off (delete saved state)…" : "Turn off…", idle && (vm.IsLive || vm.IsSaved), delegate
            {
                bool confirmed = vm.IsSaved
                    ? Confirm("Delete the saved state of " + vm.Name + "?", "The VM stays off and boots from scratch when it is next started.", "Delete saved state")
                    : Confirm("Turn off " + vm.Name + "?", "This is pulling the power cord: anything unsaved in the guest is lost.", "Turn off");
                if (confirmed) Operate(vm, "Turning off", "turn off", (h, n, p) => HyperV.TurnOff(h, n, p));
            }));
            items.Add(Item("Reset…", idle && vm.IsRunning, delegate
            {
                if (Confirm("Reset " + vm.Name + "?", "The VM restarts at once, like pressing a reset button: anything unsaved in the guest is lost.", "Reset"))
                    Operate(vm, "Resetting", "reset", (h, n, p) => HyperV.Reset(h, n, p));
            }));

            VmSession session;
            if (sessions.TryGetValue(vm.Id, out session) && session.IsOpen)
            {
                items.Add(new ToolStripSeparator());
                items.Add(Item("Disconnect console", true, delegate { if (!session.IsDisposed) session.CloseConsole(); }));
            }
        }

        private ToolStripMenuItem ManageCheckpointsItem(VmInfo vm)
        {
            ToolStripMenuItem item = Item("Manage checkpoints…", true, delegate { OpenCheckpoints(vm); });
            item.ToolTipText = "The VM's checkpoints as a tree, with what each one is and what can be done with it.";
            return item;
        }

        private void AddCheckpointItems(ToolStripItemCollection items, VmInfo vm, List<CheckpointInfo> list)
        {
            bool idle = !busy.ContainsKey(vm.Id);
            bool settled = vm.IsLive || vm.IsStopped;
            CheckpointInfo current = list.FirstOrDefault(c => c.IsCurrent);

            items.Add(ManageCheckpointsItem(vm));
            items.Add(new ToolStripSeparator());
            items.Add(Item("Take checkpoint…", idle && settled, delegate { TakeCheckpoint(vm); }));
            items.Add(Item(current == null ? "Revert to current checkpoint…" : "Revert to “" + current.Name + "”…", idle && settled && current != null, delegate
            {
                ApplyCheckpoint(vm, current, true);
            }));
            items.Add(new ToolStripSeparator());

            if (list.Count == 0)
            {
                items.Add(Item("No checkpoints", false, null));
                return;
            }
            foreach (CheckpointInfo c in list)
            {
                CheckpointInfo cp = c;
                string indent = new string(' ', cp.Indent * 4);
                ToolStripMenuItem item = Submenu(indent + (cp.StartsBranch ? "↳ " : "") + cp.Name + (cp.IsCurrent ? "  (current)" : ""));
                if (cp.IsCurrent) item.Font = menuBoldFont;
                item.Enabled = idle && settled;
                string taken = cp.Created == DateTime.MinValue ? "" : "Taken " + cp.Created.ToString("g");
                if (cp.ParentName != null) taken += (taken.Length > 0 ? " from " : "Taken from ") + "“" + cp.ParentName + "”";
                if (taken.Length > 0) item.DropDownItems.Add(new ToolStripLabel(taken) { Margin = new Padding(6, 3, 6, 3) });
                item.DropDownItems.Add(Item("Apply…", true, delegate { ApplyCheckpoint(vm, cp, false); }));
                item.DropDownItems.Add(Item("Rename…", true, delegate { RenameCheckpoint(vm, cp); }));
                item.DropDownItems.Add(new ToolStripSeparator());
                item.DropDownItems.Add(Item("Delete…", true, delegate { DeleteCheckpoint(vm, cp, list, false); }));
                if (cp.HasChildren)
                    item.DropDownItems.Add(Item("Delete with its subtree…", true, delegate { DeleteCheckpoint(vm, cp, list, true); }));
                items.Add(item);
            }
        }

        private void StartVm(VmInfo vm)
        {
            if (vm.IsPaused) Operate(vm, "Resuming", "resume", (h, n, p) => HyperV.Resume(h, n, p));
            else Operate(vm, "Starting", "start", (h, n, p) => HyperV.Start(h, n, p));
        }

        // The checkpoint actions, from the menus or the checkpoints window (owner: the window asking).

        internal void TakeCheckpoint(VmInfo vm, IWin32Window owner = null)
        {
            string name = TextPrompt.Ask(owner ?? this, "Take checkpoint", "Name of the new checkpoint of " + vm.Name + ":",
                vm.Name + " - (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ")", 100);
            if (name == null) return;
            Operate(vm, "Taking checkpoint", "take a checkpoint of", (h, n, p) => HyperV.CreateCheckpoint(h, n, name, p));
        }

        internal void ApplyCheckpoint(VmInfo vm, CheckpointInfo cp, bool revert, IWin32Window owner = null)
        {
            // A VM running now is turned off to apply the checkpoint and started again after it.
            bool restart = vm.IsLive;
            string heading = revert
                ? "Revert " + vm.Name + " to its current checkpoint “" + cp.Name + "”?"
                : "Apply checkpoint “" + cp.Name + "” to " + vm.Name + "?";
            string details = (cp.Created == DateTime.MinValue ? "" : "It was taken " + cp.Created.ToString("g") + ". ") +
                             "Everything that happened in the VM since then is lost, unless you take a checkpoint of it first." +
                             (restart ? "\n\nThe VM is turned off to apply it and started again afterwards." : "");
            if (!Confirm(heading, details, revert ? "Revert" : "Apply", owner)) return;
            Operate(vm, "Applying checkpoint", "apply the checkpoint to", (h, n, p) => HyperV.ApplyCheckpoint(h, n, cp.Path, restart, p));
        }

        internal void RenameCheckpoint(VmInfo vm, CheckpointInfo cp, IWin32Window owner = null)
        {
            string name = TextPrompt.Ask(owner ?? this, "Rename checkpoint", "New name of the checkpoint of " + vm.Name + ":", cp.Name, 100);
            if (name == null || name == cp.Name) return;
            Operate(vm, "Renaming checkpoint", "rename the checkpoint of", (h, n, p) => HyperV.RenameCheckpoint(h, cp.Path, name));
        }

        internal void DeleteCheckpoint(VmInfo vm, CheckpointInfo cp, List<CheckpointInfo> list, bool withSubtree, IWin32Window owner = null)
        {
            string scope = "checkpoint “" + cp.Name + "”";
            if (withSubtree)
            {
                // Everything descending from it: a checkpoint is below it when its parent is.
                var below = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { cp.InstanceId };
                foreach (CheckpointInfo c in list)   // tree order: a parent always comes before its children
                    if (c.ParentId != null && below.Contains(c.ParentId)) below.Add(c.InstanceId);
                int n = below.Count - 1;
                scope += " and the " + n + " checkpoint" + (n == 1 ? "" : "s") + " taken from it";
            }
            if (!Confirm("Delete " + scope + " of " + vm.Name + "?",
                    "The VM itself is not changed; Hyper-V merges the checkpoint's disk in the background. This cannot be undone.", "Delete", owner))
                return;
            Operate(vm, "Deleting checkpoint", "delete the checkpoint of", (h, n, p) => HyperV.DeleteCheckpoint(h, cp.Path, withSubtree, p));
        }

        /// <summary>
        /// Runs an operation on a VM off the UI thread. While it runs the VM shows what is being done to it,
        /// with the percentage Hyper-V reports, and its menus wait; a failure is said in a message naming the VM.
        /// The work gets the host, the VM's WMI name and where to report its progress.
        /// </summary>
        private async void Operate(VmInfo vm, string doing, string failVerb, Action<string, string, IProgress<int>> work)
        {
            if (busy.ContainsKey(vm.Id)) return;
            string error = await RunOperation(vm, doing, work);
            if (error != null && !IsDisposed)
                DarkDialog.Show(this, "Could not " + failVerb + " " + vm.Name + ".", error, DialogKind.Warning);
        }

        /// <summary>
        /// The same operation on several VMs at once (those not busy already). They run side by side, each
        /// showing its own progress; the failures are said together at the end.
        /// </summary>
        private async void OperateMany(List<VmInfo> vms, string doing, string failVerb, Action<string, string, IProgress<int>> work)
        {
            List<VmInfo> todo = vms.Where(v => !busy.ContainsKey(v.Id)).ToList();
            if (todo.Count == 0) return;
            string[] errors = await Task.WhenAll(todo.Select(v => RunOperation(v, doing, work)));
            if (IsDisposed) return;
            var failures = new List<string>();
            for (int i = 0; i < todo.Count; i++)
                if (errors[i] != null) failures.Add(todo[i].Name + ": " + errors[i]);
            if (failures.Count > 0)
                DarkDialog.Show(this, "Could not " + failVerb + " " + failures.Count + " of " + todo.Count + " virtual machines.",
                    string.Join("\n", failures), DialogKind.Warning);
        }

        /// <summary>Runs one operation on a VM off the UI thread, marking it busy meanwhile. The error's text, or null.</summary>
        private async Task<string> RunOperation(VmInfo vm, string doing, Action<string, string, IProgress<int>> work)
        {
            Guid id = vm.Id;
            SetBusy(id, doing);
            string host = wmiHost, name = vm.WmiName;
            var reporter = new Progress<int>(percent => SetProgress(id, percent));   // reports arrive on this thread
            try
            {
                await Task.Run(() => work(host, name, reporter));
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            finally
            {
                if (!IsDisposed)
                {
                    SetBusy(id, null);
                    RefreshVms();
                }
            }
        }

        private void SetBusy(Guid id, string doing)
        {
            if (doing == null) busy.Remove(id);
            else busy[id] = doing;
            progress.Remove(id);
            VmSession s;
            if (sessions.TryGetValue(id, out s)) s.Busy = doing != null;
            vmList.Invalidate();
            UpdateHeader();
            if (VmBusyChanged != null) VmBusyChanged(id);
        }

        private void SetProgress(Guid id, int percent)
        {
            if (IsDisposed || !busy.ContainsKey(id)) return;   // a late report for an operation that has ended
            progress[id] = percent;
            vmList.Invalidate();
            if (active != null && active.Vm.Id == id) UpdateHeader();
            if (VmBusyChanged != null) VmBusyChanged(id);
        }

        internal bool IsBusy(Guid id)
        {
            return busy.ContainsKey(id);
        }

        /// <summary>The VM as the last refresh saw it, or null when it is gone.</summary>
        internal VmInfo FindVm(Guid id)
        {
            return latest.FirstOrDefault(v => v.Id == id);
        }

        /// <summary>The host as WMI is asked for it ("." for this computer).</summary>
        internal string WmiHost
        {
            get { return wmiHost; }
        }

        /// <summary>Opens the VM's checkpoints window, or brings forward the one open already.</summary>
        internal void OpenCheckpoints(VmInfo vm)
        {
            CheckpointsForm window;
            if (checkpointWindows.TryGetValue(vm.Id, out window) && !window.IsDisposed)
            {
                if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
                window.Activate();
                return;
            }
            window = new CheckpointsForm(this, vm);
            checkpointWindows[vm.Id] = window;
            window.FormClosed += delegate { checkpointWindows.Remove(vm.Id); };
            window.Show(this);
        }

        /// <summary>What is being done to a VM, as its list row and the header say it ("Applying checkpoint… 45%"), or null.</summary>
        internal string BusyText(Guid id)
        {
            string doing;
            if (!busy.TryGetValue(id, out doing)) return null;
            int percent;
            bool partway = progress.TryGetValue(id, out percent) && percent > 0 && percent < 100;
            return doing + "…" + (partway ? " " + percent + "%" : "");
        }

        private void ShowAbout()
        {
            DarkDialog.Show(this, Brand.ProductName, Brand.BuildDetails + "\n\nHyper-V host: " + HostName, DialogKind.Information);
        }

        /// <summary>Asks before an action that loses something; Cancel is the default. Over <paramref name="owner"/> when given.</summary>
        private bool Confirm(string heading, string details, string action, IWin32Window owner = null)
        {
            return DarkDialog.Confirm(owner ?? this, heading, details, action, true);
        }

        private static ToolStripMenuItem Item(string text, bool enabled, EventHandler onClick)
        {
            var item = new ToolStripMenuItem(text) { Enabled = enabled };
            if (onClick != null) item.Click += onClick;
            return item;
        }

        /// <summary>A menu item with a submenu drawn like the menu itself.</summary>
        private static ToolStripMenuItem Submenu(string text)
        {
            var item = new ToolStripMenuItem(text);
            if (!Brand.HighContrast)
            {
                item.DropDown.Renderer = new DarkMenuRenderer();
                item.DropDown.BackColor = Brand.MenuBack;
            }
            ((ToolStripDropDownMenu)item.DropDown).ShowImageMargin = false;
            return item;
        }

        private async void OnCtrlAltDel(object sender, EventArgs e)
        {
            if (active == null) return;
            VmSession target = active;
            string vmName = target.Vm.WmiName;
            try
            {
                await Task.Run(() => HyperV.SendCtrlAltDel(wmiHost, vmName));
            }
            catch (Exception ex)
            {
                DarkDialog.Show(this, "Could not send Ctrl+Alt+Del.", ex.Message, DialogKind.Warning);
            }
            target.FocusConsole();
        }

        /// <summary>
        /// Types the clipboard text into the active VM. While it types, the same button (or shortcut)
        /// stops it; what has been typed by then stays typed. The header shows how far it has got.
        /// </summary>
        private async void OnTypeClipboard(object sender, EventArgs e)
        {
            if (typing)
            {
                if (typingCancel != null) typingCancel.Cancel();
                return;
            }
            if (active == null || !active.Vm.IsLive || active.IsEnhancedConnection) return;

            string text = null;
            try
            {
                if (Clipboard.ContainsText()) text = Clipboard.GetText();
            }
            catch (ExternalException) { }
            if (string.IsNullOrEmpty(text))
            {
                DarkDialog.Show(this, "The clipboard doesn't contain any text.", null, DialogKind.Information);
                return;
            }
            if (text.Length > 2000 &&
                !DarkDialog.Confirm(this, "Type " + text.Length + " characters into " + active.Vm.Name + "?",
                    "That takes a while. Stop typing (the same button) stops it; what has been typed by then stays.", "Type", false))
                return;

            VmSession target = active;
            string host = wmiHost, vmName = target.Vm.WmiName;
            IntPtr layout = InputLanguage.CurrentInputLanguage.Handle;
            var cancel = new System.Threading.CancellationTokenSource();
            var reporter = new Progress<int>(percent => { typingPercent = percent; if (!IsDisposed) UpdateHeader(); });
            typing = true;
            typingTarget = target;
            typingPercent = 0;
            typingCancel = cancel;
            UpdateHeader();
            target.FocusConsole();
            try
            {
                int skipped = await Task.Run(() => HyperV.TypeText(host, vmName, text, layout, reporter, cancel.Token));
                if (skipped > 0 && !IsDisposed)
                    DarkDialog.Show(this, skipped + " character" + (skipped == 1 ? " was" : "s were") + " skipped.",
                        "They can't be typed with your keyboard layout.", DialogKind.Information);
            }
            catch (OperationCanceledException)
            {
                // Stopped on purpose: what was typed stays typed.
            }
            catch (Exception ex)
            {
                if (!IsDisposed) DarkDialog.Show(this, "Could not type the clipboard text.", ex.Message, DialogKind.Warning);
            }
            finally
            {
                typing = false;
                typingTarget = null;
                typingCancel = null;
                cancel.Dispose();
                if (!IsDisposed) UpdateHeader();
            }
            if (!target.IsDisposed) target.FocusConsole();
        }

        // ---------------- drawing ----------------

        private void DrawVmItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= vmList.Items.Count) return;
            var vm = (VmInfo)vmList.Items[e.Index];
            Graphics g = e.Graphics;
            Rectangle r = e.Bounds;

            VmSession session;
            sessions.TryGetValue(vm.Id, out session);
            bool onScreen = session != null && shown.Contains(session);
            bool isActive = session != null && session == active;

            bool isMarked = marked.Contains(vm.Id);
            using (var bg = new SolidBrush(isMarked ? Brand.MarkedBack : onScreen ? SidebarSelected : SidebarBack))
                g.FillRectangle(bg, r);
            if (isActive)
                using (var bar = new SolidBrush(Accent))
                    g.FillRectangle(bar, r.X, r.Y, 3, r.Height);
            if (isMarked)
                using (var bar = new SolidBrush(Link))
                    g.FillRectangle(bar, r.Right - 3, r.Y, 3, r.Height);

            // The light shows the VM's own state, whether or not a console is open.
            int d = 9;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var dot = new Rectangle(r.X + 15, r.Y + (r.Height - d) / 2, d, d);
            if (vm.IsOff)
            {
                // Off: a ring, so it reads as "nothing running" rather than as another colour.
                using (var pen = new Pen(Brand.TextDisabled, 1.5f)) g.DrawEllipse(pen, dot.X, dot.Y, d - 1, d - 1);
            }
            else
            {
                Color c = vm.IsRunning ? DotRunning : vm.IsSaved ? Brand.Saved : DotPaused;   // paused and in between: amber
                using (var b = new SolidBrush(c)) g.FillEllipse(b, dot);
            }

            int rightEdge = r.Right - 8;
            if (splitView)
            {
                // Checkbox showing whether the VM is in the split view.
                Rectangle boxRect = SplitBox(r);
                if (onScreen)
                {
                    using (var fill = new SolidBrush(Accent)) g.FillRectangle(fill, boxRect);
                    using (var pen = new Pen(Color.White, 2f))
                        g.DrawLines(pen, new[]
                        {
                            new Point(boxRect.X + 3, boxRect.Y + 7),
                            new Point(boxRect.X + 6, boxRect.Y + 10),
                            new Point(boxRect.X + 11, boxRect.Y + 4),
                        });
                }
                else
                {
                    using (var pen = new Pen(TextDim)) g.DrawRectangle(pen, boxRect);
                }
                rightEdge = boxRect.X - 6;
            }
            g.SmoothingMode = SmoothingMode.None;

            const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            int textX = r.X + 34;
            int textW = Math.Max(10, rightEdge - textX);
            var nameRect = new Rectangle(textX, r.Y + 5, textW, r.Height / 2);
            var subRect = new Rectangle(textX, r.Y + r.Height / 2 + 1, textW, r.Height / 2 - 4);
            TextRenderer.DrawText(g, vm.Name, nameFont, nameRect, isMarked ? Brand.MarkedText : TextMain, flags | TextFormatFlags.Bottom);

            string sub = vm.StateText;
            Color subColor = TextDim;
            string doing;
            if ((doing = BusyText(vm.Id)) != null)
            {
                sub = doing;
                subColor = StatusConnecting;
            }
            else if (session != null && session.State != SessionState.Idle)
            {
                sub += " · " + session.ShortStatus;
                if (session.State == SessionState.Connecting) subColor = StatusConnecting;
                else if (session.State == SessionState.Disconnected) subColor = StatusDisconnected;
            }
            if (isMarked && Brand.HighContrast) subColor = Brand.MarkedText;
            TextRenderer.DrawText(g, sub, subFont, subRect, subColor, flags | TextFormatFlags.Top);
        }

        // Cleanup runs once the window is really closing (FormClosing can still be cancelled).
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            SaveSettings();
            Application.RemoveMessageFilter(this);
            refreshTimer.Stop();
            focusTimer.Stop();
            foreach (VmSession s in sessions.Values.ToList()) s.Dispose();
            sessions.Clear();
            shown.Clear();
            if (openMenu != null) openMenu.Dispose();
            base.OnFormClosed(e);
        }
    }
}
