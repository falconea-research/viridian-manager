// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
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
        private readonly Dictionary<Guid, VmSession> sessions = new Dictionary<Guid, VmSession>();
        private readonly List<VmSession> shown = new List<VmSession>();   // sessions on screen, in tile order

        private readonly ListBox vmList;
        private readonly Label sidebarStatus;
        private readonly Panel content;
        private readonly Label placeholder;
        private readonly Label headerTitle;
        private readonly Label headerStatus;
        private readonly CheckBox chkSplit;
        private readonly CheckBox chkEnhanced;
        private readonly Button btnCtrlAltDel;
        private readonly Button btnTypeClipboard;
        private readonly CheckBox chkMenu;
        private readonly CheckBox chkFill;
        private readonly Panel sidebar;
        private readonly Splitter splitter;
        private readonly Button btnReconnect;
        private readonly Button btnDisconnect;
        private readonly Button btnPower;
        private readonly Button btnCheckpoints;
        private readonly CheckBox chkStopped;
        private readonly Dictionary<Guid, string> busy = new Dictionary<Guid, string>();   // VM -> what is being done to it
        private List<VmInfo> latest = new List<VmInfo>();                                 // every VM, from the last refresh
        private ContextMenuStrip openMenu;
        private readonly Timer refreshTimer;
        private readonly Timer focusTimer;
        private readonly Font nameFont;
        private readonly Font subFont;
        private readonly Font menuBoldFont;

        // Gives the VM list dark scrollbars to match the sidebar.
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        [DllImport("user32.dll")]
        private static extern bool IsChild(IntPtr parent, IntPtr child);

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
        private bool typing;
        private bool refreshing;
        private bool refreshAgain;
        private bool suppressSelection;
        private bool suppressCheckEvents;

        public MainForm(string host)
        {
            bool local = string.IsNullOrEmpty(host);
            wmiHost = local ? "." : host;
            rdpServer = local ? "localhost" : host;

            Text = Brand.ProductName + (local ? "" : " — " + host);
            if (Brand.AppIcon != null) Icon = Brand.AppIcon;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1440, 920);
            MinimumSize = new Size(800, 500);
            BackColor = SidebarBack;

            nameFont = new Font("Segoe UI Semibold", 10f);
            subFont = new Font("Segoe UI", 8.25f);
            menuBoldFont = new Font("Segoe UI", 9f, FontStyle.Bold);   // DarkMenuRenderer.NewMenu's font, in bold

            // ---- right side: header + console area ----
            content = new Panel { Dock = DockStyle.Fill, BackColor = Brand.ConsoleBack };
            content.Resize += delegate { LayoutSessions(); };
            placeholder = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = TextDim,
                Font = new Font("Segoe UI", 12f),
            };
            content.Controls.Add(placeholder);

            chkMenu = new DarkCheckBox { Text = "Show VM menu", Checked = true, AutoSize = true, Margin = new Padding(14, 10, 14, 0) };
            chkMenu.CheckedChanged += delegate { SetMenuVisible(chkMenu.Checked); };

            headerTitle = new Label { AutoSize = true, ForeColor = TextMain, Font = new Font("Segoe UI Semibold", 11f), Margin = new Padding(6, 9, 6, 0) };
            headerStatus = new Label { AutoSize = true, ForeColor = TextDim, Margin = new Padding(6, 12, 6, 0) };

            chkFill = new DarkCheckBox { Text = "Fill screen", AutoSize = true, Margin = new Padding(6, 10, 14, 0) };
            chkFill.CheckedChanged += OnFillChanged;
            chkSplit = new DarkCheckBox { Text = "Split view", AutoSize = true, Margin = new Padding(6, 10, 14, 0) };
            chkSplit.CheckedChanged += OnSplitChanged;
            chkEnhanced = new DarkCheckBox { Text = "Enhanced session", AutoSize = true, Margin = new Padding(6, 10, 10, 0) };
            chkEnhanced.CheckedChanged += OnEnhancedChanged;
            btnPower = MakeHeaderButton("Power ▾", delegate { if (active != null) ShowVmMenu(active.Vm, btnPower, new Point(0, btnPower.Height), true, false); });
            btnCheckpoints = MakeHeaderButton("Checkpoints ▾", delegate { if (active != null) ShowVmMenu(active.Vm, btnCheckpoints, new Point(0, btnCheckpoints.Height), false, true); });
            btnCtrlAltDel = MakeHeaderButton("Ctrl+Alt+Del", OnCtrlAltDel);
            btnTypeClipboard = MakeHeaderButton("Type clipboard", OnTypeClipboard);
            btnReconnect = MakeHeaderButton("Reconnect", delegate { if (active != null) active.Connect(); });
            btnDisconnect = MakeHeaderButton("Disconnect", delegate { if (active != null) active.Disconnect(); });

            var tips = new ToolTip();
            tips.SetToolTip(chkMenu, "Untick to hide the VM menu and give the consoles the full window width.");
            tips.SetToolTip(chkFill, "Stretch standard consoles to fill the available space, keeping the aspect ratio.\nEnhanced sessions already match the window size.");
            tips.SetToolTip(chkSplit, "Show several VMs side by side. Click VMs on the left to add or remove them.");
            tips.SetToolTip(chkEnhanced, "Use an enhanced (RDP) session: clipboard, audio and resizable resolution. Requires guest support; reconnects the console.");
            tips.SetToolTip(btnCtrlAltDel, "Send Ctrl+Alt+Del to the VM (or press Ctrl+Alt+End while the console has focus).");
            tips.SetToolTip(btnTypeClipboard, "Type the clipboard text into the VM as keystrokes, using your keyboard layout\n(the VM should use the same layout). In an enhanced session, paste with Ctrl+V instead.");
            tips.SetToolTip(btnPower, "Start, shut down, restart, save, pause, turn off or reset the VM.\nRight-click a VM in the menu for the same actions.");
            tips.SetToolTip(btnCheckpoints, "Take a checkpoint, revert to the current one, or apply, rename or delete any of the VM's checkpoints.");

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
            headerLeft.Controls.Add(chkMenu);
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
            headerRight.Controls.Add(chkFill);
            headerRight.Controls.Add(chkSplit);
            headerRight.Controls.Add(chkEnhanced);
            headerRight.Controls.Add(btnPower);
            headerRight.Controls.Add(btnCheckpoints);
            headerRight.Controls.Add(btnCtrlAltDel);
            headerRight.Controls.Add(btnTypeClipboard);
            headerRight.Controls.Add(btnReconnect);
            headerRight.Controls.Add(btnDisconnect);

            var header = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = HeaderBack };
            header.Controls.Add(headerLeft);
            header.Controls.Add(headerRight);

            var right = new Panel { Dock = DockStyle.Fill };
            right.Controls.Add(content);

            // ---- left side: VM tabs ----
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
            vmList.HandleCreated += delegate { SetWindowTheme(vmList.Handle, "DarkMode_Explorer", null); };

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
            sidebarStatus = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 30,
                ForeColor = TextDim,
                Font = subFont,
                TextAlign = ContentAlignment.MiddleLeft,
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
            sidebarStatus.Controls.Add(refreshLink);

            chkStopped = new DarkCheckBox
            {
                Text = "Show stopped VMs",
                Dock = DockStyle.Bottom,
                Height = 26,
                BackColor = SidebarBack,
                Font = subFont,
                Padding = new Padding(14, 0, 0, 0),
            };
            chkStopped.CheckedChanged += delegate { MergeVms(latest); };
            tips.SetToolTip(chkStopped, "List VMs that are off or saved too, so they can be started from here.");

            sidebar = new Panel { Dock = DockStyle.Left, Width = 260, BackColor = SidebarBack };
            sidebar.Controls.Add(vmList);
            sidebar.Controls.Add(sidebarTitle);
            sidebar.Controls.Add(chkStopped);
            sidebar.Controls.Add(sidebarStatus);

            // Drag to resize the VM menu.
            splitter = new Splitter
            {
                Dock = DockStyle.Left,
                Width = 5,
                MinSize = 150,
                MinExtra = 400,
                BackColor = Brand.SplitterBack,
            };
            splitter.SplitterMoved += delegate { vmList.Invalidate(); };

            // Header spans the full width so the "Show VM menu" box stays above the menu, even when it's hidden.
            Controls.Add(right);
            Controls.Add(splitter);
            Controls.Add(sidebar);
            Controls.Add(header);

            refreshTimer = new Timer { Interval = 4000 };
            refreshTimer.Tick += delegate { RefreshVms(); };
            focusTimer = new Timer { Interval = 200 };
            focusTimer.Tick += delegate { TrackConsoleFocus(); };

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
                MergeVms(all);
                int live = all.Count(v => v.IsLive);
                sidebarStatus.Text = live + " running, " + (all.Count - live) + " stopped · " + DateTime.Now.ToString("HH:mm:ss");
            }
            catch (Exception ex)
            {
                if (!IsDisposed) sidebarStatus.Text = "Error: " + ex.Message;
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
            List<VmInfo> vms = all.Where(IsListed).ToList();

            var old = vmList.Items.Cast<VmInfo>().ToList();
            bool same = old.Count == vms.Count && old.Zip(vms, (a, b) => a.Id == b.Id && a.Name == b.Name && a.State == b.State).All(x => x);
            if (same)
            {
                // Nothing to redraw: a session's connection and an operation repaint the list themselves.
                UpdateHeader();
                return;
            }

            // VMs that are no longer listed lose their console session.
            var alive = new HashSet<Guid>(vms.Select(v => v.Id));
            foreach (Guid id in sessions.Keys.Where(id => !alive.Contains(id)).ToList())
            {
                VmSession s = sessions[id];
                sessions.Remove(id);
                shown.Remove(s);
                if (s == active) active = shown.LastOrDefault();
                s.Dispose();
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

        private void OnVmSelected(object sender, EventArgs e)
        {
            // Single view: arrow keys / clicks switch the console. Split view uses mouse clicks (toggle) instead.
            if (suppressSelection || splitView) return;
            var vm = vmList.SelectedItem as VmInfo;
            if (vm != null) ShowSingle(vm);
        }

        private void OnVmListMouseDown(object sender, MouseEventArgs e)
        {
            if (!splitView || e.Button != MouseButtons.Left) return;
            int idx = vmList.IndexFromPoint(e.Location);
            if (idx < 0) return;
            ToggleInSplit((VmInfo)vmList.Items[idx]);
            BeginInvoke((Action)SyncListSelection);
        }

        private VmSession GetOrCreateSession(VmInfo vm)
        {
            VmSession session;
            if (!sessions.TryGetValue(vm.Id, out session))
            {
                session = new VmSession(vm, rdpServer) { Visible = false, FillArea = chkFill.Checked, Busy = busy.ContainsKey(vm.Id) };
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

            placeholder.Text = splitView
                ? "Split view: click virtual machines on the left to add them here.\nClick again (or ✕ on a tile) to remove one."
                : "Select a virtual machine on the left to open its console.";
            placeholder.Visible = n == 0;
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

        private void OnSplitChanged(object sender, EventArgs e)
        {
            if (suppressCheckEvents) return;
            splitView = chkSplit.Checked;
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

        /// <summary>Hides the VM menu so the consoles get the full window width; the menu keeps its dragged width.</summary>
        private void SetMenuVisible(bool show)
        {
            SuspendLayout();
            sidebar.Visible = show;
            splitter.Visible = show;
            ResumeLayout();
            if (active != null) BeginInvoke((Action)active.FocusConsole);
        }

        private void OnFillChanged(object sender, EventArgs e)
        {
            foreach (VmSession s in sessions.Values) s.FillArea = chkFill.Checked;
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
            string doing = null;
            if (has) busy.TryGetValue(active.Vm.Id, out doing);
            string status = !has ? ""
                : doing != null ? doing + "…" + (active.Vm.IsLive ? " · " + active.ShortStatus : "")
                : active.Vm.IsLive ? active.Vm.StateText + " · " + active.ShortStatus
                : active.Vm.StateText;
            if (splitView) status += (status.Length > 0 ? "   |   " : "") + shown.Count + " in split view";
            headerStatus.Text = status;

            suppressCheckEvents = true;
            chkEnhanced.Checked = has && active.Enhanced;
            suppressCheckEvents = false;

            bool live = has && active.Vm.IsLive;
            chkEnhanced.Enabled = has;
            btnPower.Enabled = has && doing == null;
            btnCheckpoints.Enabled = has && doing == null;
            btnCtrlAltDel.Enabled = live && !active.Enhanced;
            btnTypeClipboard.Enabled = live && !active.Enhanced && !typing;
            btnReconnect.Enabled = live && active.State != SessionState.Connecting;
            btnDisconnect.Enabled = has && active.State == SessionState.Connected;
        }

        // ---------------- power and checkpoint actions ----------------

        private void OnVmListMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            int idx = vmList.IndexFromPoint(e.Location);
            if (idx < 0) return;
            ShowVmMenu((VmInfo)vmList.Items[idx], vmList, e.Location, true, true);
        }

        /// <summary>
        /// Shows the power actions, the checkpoint actions or both for a VM. The checkpoints are read
        /// first, so the menu opens complete. Both together (the VM menu's right-click) put the
        /// checkpoints in a submenu.
        /// </summary>
        private async void ShowVmMenu(VmInfo vm, Control anchor, Point at, bool power, bool checkpoints)
        {
            List<CheckpointInfo> list = null;
            if (checkpoints)
            {
                string host = wmiHost, name = vm.WmiName;
                Cursor = Cursors.WaitCursor;
                try
                {
                    list = await Task.Run(() => HyperV.GetCheckpoints(host, name));
                }
                catch (Exception ex)
                {
                    if (!IsDisposed) MessageBox.Show(this, "Could not read the checkpoints of " + vm.Name + ":\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                finally
                {
                    Cursor = Cursors.Default;
                }
                if (IsDisposed) return;
            }

            // A menu is kept until the next one opens: an item's handler may still be running
            // (a confirmation is modal) after its menu has closed.
            if (openMenu != null) openMenu.Dispose();
            openMenu = DarkMenuRenderer.NewMenu();

            if (power && checkpoints)
            {
                var title = new ToolStripLabel(vm.Name) { Margin = new Padding(6, 4, 6, 2) };
                title.Font = menuBoldFont;
                openMenu.Items.Add(title);
                openMenu.Items.Add(new ToolStripSeparator());
            }
            if (power) AddPowerItems(openMenu.Items, vm);
            if (power && checkpoints)
            {
                openMenu.Items.Add(new ToolStripSeparator());
                ToolStripMenuItem sub = Submenu("Checkpoints");
                AddCheckpointItems(sub.DropDownItems, vm, list);
                openMenu.Items.Add(sub);
            }
            else if (checkpoints) AddCheckpointItems(openMenu.Items, vm, list);

            openMenu.Show(anchor, at);
        }

        private void AddPowerItems(ToolStripItemCollection items, VmInfo vm)
        {
            bool idle = !busy.ContainsKey(vm.Id);
            items.Add(Item("Start", idle && vm.IsStopped, delegate { StartVm(vm); }));
            items.Add(Item("Shut down…", idle && vm.IsRunning, delegate
            {
                if (Confirm("Shut down " + vm.Name + "?\n\nThe guest is asked to shut down; programs with unsaved work are closed."))
                    Operate(vm, "Shutting down", "shut down", (h, n) => HyperV.ShutDown(h, n, false));
            }));
            items.Add(Item("Restart…", idle && vm.IsRunning, delegate
            {
                if (Confirm("Restart " + vm.Name + "?\n\nThe guest is asked to restart; programs with unsaved work are closed."))
                    Operate(vm, "Restarting", "restart", (h, n) => HyperV.ShutDown(h, n, true));
            }));
            items.Add(new ToolStripSeparator());
            items.Add(Item("Save", idle && (vm.IsRunning || vm.IsPaused), delegate
            {
                Operate(vm, "Saving", "save", (h, n) => HyperV.Save(h, n));
            }));
            if (vm.IsPaused)
                items.Add(Item("Resume", idle, delegate { Operate(vm, "Resuming", "resume", (h, n) => HyperV.Resume(h, n)); }));
            else
                items.Add(Item("Pause", idle && vm.IsRunning, delegate { Operate(vm, "Pausing", "pause", (h, n) => HyperV.Pause(h, n)); }));
            items.Add(new ToolStripSeparator());
            items.Add(Item(vm.IsSaved ? "Turn off (delete saved state)…" : "Turn off…", idle && (vm.IsLive || vm.IsSaved), delegate
            {
                string what = vm.IsSaved
                    ? "Delete the saved state of " + vm.Name + "?\n\nThe VM stays off and boots from scratch when it is next started."
                    : "Turn off " + vm.Name + "?\n\nThis is pulling the power cord: anything unsaved in the guest is lost.";
                if (Confirm(what)) Operate(vm, "Turning off", "turn off", (h, n) => HyperV.TurnOff(h, n));
            }));
            items.Add(Item("Reset…", idle && vm.IsRunning, delegate
            {
                if (Confirm("Reset " + vm.Name + "?\n\nThe VM restarts at once, like pressing a reset button: anything unsaved in the guest is lost."))
                    Operate(vm, "Resetting", "reset", (h, n) => HyperV.Reset(h, n));
            }));
        }

        private void AddCheckpointItems(ToolStripItemCollection items, VmInfo vm, List<CheckpointInfo> list)
        {
            bool idle = !busy.ContainsKey(vm.Id);
            bool settled = vm.IsLive || vm.IsStopped;
            CheckpointInfo current = list.FirstOrDefault(c => c.IsCurrent);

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
            if (vm.IsPaused) Operate(vm, "Resuming", "resume", (h, n) => HyperV.Resume(h, n));
            else Operate(vm, "Starting", "start", (h, n) => HyperV.Start(h, n));
        }

        private void TakeCheckpoint(VmInfo vm)
        {
            string name = TextPrompt.Ask(this, "Take checkpoint", "Name of the new checkpoint of " + vm.Name + ":",
                vm.Name + " - (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ")", 100);
            if (name == null) return;
            Operate(vm, "Taking checkpoint", "take a checkpoint of", (h, n) => HyperV.CreateCheckpoint(h, n, name));
        }

        private void ApplyCheckpoint(VmInfo vm, CheckpointInfo cp, bool revert)
        {
            // A VM running now is turned off to apply the checkpoint and started again after it.
            bool restart = vm.IsLive;
            string text = (revert ? "Revert " + vm.Name + " to its current checkpoint “" + cp.Name + "”" : "Apply checkpoint “" + cp.Name + "” to " + vm.Name) +
                          (cp.Created == DateTime.MinValue ? "" : " (taken " + cp.Created.ToString("g") + ")") + "?\n\n" +
                          "Everything that happened in the VM since then is lost, unless you take a checkpoint of it first." +
                          (restart ? "\n\nThe VM is turned off to apply it and started again afterwards." : "");
            if (!Confirm(text)) return;
            Operate(vm, "Applying checkpoint", "apply the checkpoint to", (h, n) => HyperV.ApplyCheckpoint(h, n, cp.Path, restart));
        }

        private void RenameCheckpoint(VmInfo vm, CheckpointInfo cp)
        {
            string name = TextPrompt.Ask(this, "Rename checkpoint", "New name of the checkpoint of " + vm.Name + ":", cp.Name, 100);
            if (name == null || name == cp.Name) return;
            Operate(vm, "Renaming checkpoint", "rename the checkpoint of", (h, n) => HyperV.RenameCheckpoint(h, cp.Path, name));
        }

        private void DeleteCheckpoint(VmInfo vm, CheckpointInfo cp, List<CheckpointInfo> list, bool withSubtree)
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
            string text = "Delete " + scope + " of " + vm.Name + "?\n\n" +
                          "The VM itself is not changed; Hyper-V merges the checkpoint's disk in the background. This cannot be undone.";
            if (!Confirm(text)) return;
            Operate(vm, "Deleting checkpoint", "delete the checkpoint of", (h, n) => HyperV.DeleteCheckpoint(h, cp.Path, withSubtree));
        }

        /// <summary>
        /// Runs an operation on a VM off the UI thread. While it runs the VM shows what is being done
        /// to it and its menus wait; a failure is said in a message naming the VM.
        /// </summary>
        private async void Operate(VmInfo vm, string doing, string failVerb, Action<string, string> work)
        {
            if (busy.ContainsKey(vm.Id)) return;
            SetBusy(vm.Id, doing);
            string host = wmiHost, name = vm.WmiName;
            try
            {
                await Task.Run(() => work(host, name));
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show(this, "Could not " + failVerb + " " + vm.Name + ":\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                if (!IsDisposed)
                {
                    SetBusy(vm.Id, null);
                    RefreshVms();
                }
            }
        }

        private void SetBusy(Guid id, string doing)
        {
            if (doing == null) busy.Remove(id);
            else busy[id] = doing;
            VmSession s;
            if (sessions.TryGetValue(id, out s)) s.Busy = doing != null;
            vmList.Invalidate();
            UpdateHeader();
        }

        private void ShowAbout()
        {
            string host = wmiHost == "." ? "this computer" : wmiHost;
            MessageBox.Show(this, Brand.ProductName + "\n\n" + Brand.BuildDetails + "\n\nHyper-V host: " + host,
                "About " + Brand.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private bool Confirm(string text)
        {
            return MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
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
            item.DropDown.Renderer = new DarkMenuRenderer();
            item.DropDown.BackColor = Brand.MenuBack;
            ((ToolStripDropDownMenu)item.DropDown).ShowImageMargin = false;
            return item;
        }

        private void OnEnhancedChanged(object sender, EventArgs e)
        {
            if (suppressCheckEvents || active == null) return;
            active.Enhanced = chkEnhanced.Checked;
            active.Connect();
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
                MessageBox.Show(this, "Could not send Ctrl+Alt+Del:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            target.FocusConsole();
        }

        private async void OnTypeClipboard(object sender, EventArgs e)
        {
            if (active == null || typing) return;

            string text = null;
            try
            {
                if (Clipboard.ContainsText()) text = Clipboard.GetText();
            }
            catch (ExternalException) { }
            if (string.IsNullOrEmpty(text))
            {
                MessageBox.Show(this, "The clipboard doesn't contain any text.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (text.Length > 2000 &&
                MessageBox.Show(this, "The clipboard contains " + text.Length + " characters. Type all of them into " + active.Vm.Name + "?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            VmSession target = active;
            string vmName = target.Vm.WmiName;
            IntPtr layout = InputLanguage.CurrentInputLanguage.Handle;
            typing = true;
            UpdateHeader();
            target.FocusConsole();
            try
            {
                int skipped = await Task.Run(() => HyperV.TypeText(wmiHost, vmName, text, layout));
                if (skipped > 0)
                    MessageBox.Show(this, skipped + " character(s) were skipped because they can't be typed with your keyboard layout.",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not type the clipboard text:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                typing = false;
                UpdateHeader();
            }
            target.FocusConsole();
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

            using (var bg = new SolidBrush(onScreen ? SidebarSelected : SidebarBack))
                g.FillRectangle(bg, r);
            if (isActive)
                using (var bar = new SolidBrush(Accent))
                    g.FillRectangle(bar, r.X, r.Y, 3, r.Height);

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
                int box = 14;
                var boxRect = new Rectangle(r.Right - box - 14, r.Y + (r.Height - box) / 2, box, box);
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
            TextRenderer.DrawText(g, vm.Name, nameFont, nameRect, TextMain, flags | TextFormatFlags.Bottom);

            string sub = vm.StateText;
            Color subColor = TextDim;
            string doing;
            if (busy.TryGetValue(vm.Id, out doing))
            {
                sub = doing + "…";
                subColor = StatusConnecting;
            }
            else if (session != null && session.State != SessionState.Idle)
            {
                sub += " · " + session.ShortStatus;
                if (session.State == SessionState.Connecting) subColor = StatusConnecting;
                else if (session.State == SessionState.Disconnected) subColor = StatusDisconnected;
            }
            TextRenderer.DrawText(g, sub, subFont, subRect, subColor, flags | TextFormatFlags.Top);
        }

        // Cleanup runs once the window is really closing (FormClosing can still be cancelled).
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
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
