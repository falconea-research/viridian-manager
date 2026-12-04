// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    /// <summary>
    /// One VM's checkpoints as a tree, as Hyper-V Manager shows them: each under the one it was taken
    /// from, the current one marked, and "Now" (where the VM is) under it. The buttons act on the
    /// selected checkpoint through the main window, with the same confirmations and progress as its
    /// menus, and the tree is read again whenever an operation on the VM ends.
    /// </summary>
    internal sealed class CheckpointsForm : Form
    {
        private readonly MainForm main;
        private readonly Guid vmId;
        private readonly string vmWmiName;
        private VmInfo lastVm;
        private readonly TreeView tree;
        private readonly Label details;
        private readonly Label status;
        private readonly Button btnApply, btnRename, btnDelete, btnDeleteTree, btnTake, btnRevert;
        private readonly ToolTip tips = new ToolTip();
        private List<CheckpointInfo> list = new List<CheckpointInfo>();
        private bool loading;
        private bool loadAgain;
        private string loadError;

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        public CheckpointsForm(MainForm main, VmInfo vm)
        {
            this.main = main;
            vmId = vm.Id;
            vmWmiName = vm.WmiName;
            lastVm = vm;

            Text = "Checkpoints of " + vm.Name;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(700, 470);
            MinimumSize = new Size(540, 360);
            ShowInTaskbar = false;
            KeyPreview = true;
            BackColor = Brand.HeaderBack;
            ForeColor = Brand.TextMain;
            if (Brand.AppIcon != null) Icon = Brand.AppIcon;
            StartPosition = FormStartPosition.Manual;
            Rectangle over = main.WindowState == FormWindowState.Normal ? main.Bounds : Screen.FromControl(main).WorkingArea;
            Location = new Point(over.X + (over.Width - Width) / 2, over.Y + (over.Height - Height) / 2);

            // ---- the tree ----
            tree = new TreeView
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = Brand.SidebarBack,
                ForeColor = Brand.TextMain,
                LineColor = Brand.TextDim,
                HideSelection = false,
                ItemHeight = 24,
            };
            tree.AfterSelect += delegate { UpdateDetails(); UpdateButtons(); };
            tree.HandleCreated += delegate { if (!Brand.HighContrast) SetWindowTheme(tree.Handle, "DarkMode_Explorer", null); };
            var treePanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 10, 0, 10), BackColor = Brand.SidebarBack };
            treePanel.Controls.Add(tree);

            // ---- what the selected checkpoint is, and what can be done with it ----
            details = new Label { Dock = DockStyle.Top, Height = 130, ForeColor = Brand.TextMain, UseMnemonic = false };
            btnApply = MakeButton("Apply…", "Return the VM to this checkpoint (Hyper-V Manager's Apply).",
                delegate { Act((target, cp) => main.ApplyCheckpoint(target, cp, false, this)); });
            btnRename = MakeButton("Rename…", "Give this checkpoint another name (F2).",
                delegate { Act((target, cp) => main.RenameCheckpoint(target, cp, this)); });
            btnDelete = MakeButton("Delete…", "Delete this checkpoint; the VM itself is not changed (Del).",
                delegate { Act((target, cp) => main.DeleteCheckpoint(target, cp, list, false, this)); });
            btnDeleteTree = MakeButton("Delete with its subtree…", "Delete this checkpoint and every checkpoint taken from it.",
                delegate { Act((target, cp) => main.DeleteCheckpoint(target, cp, list, true, this)); });
            btnTake = MakeButton("Take checkpoint…", "Save the VM's state now as a new checkpoint.",
                delegate { main.TakeCheckpoint(Vm, this); });
            btnTake.Margin = new Padding(0, 18, 0, 6);
            btnRevert = MakeButton("Revert to current…", "Return the VM to the checkpoint it runs from.",
                delegate
                {
                    CheckpointInfo current = list.FirstOrDefault(c => c.IsCurrent);
                    if (current != null) main.ApplyCheckpoint(Vm, current, true, this);
                });

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Brand.HeaderBack };
            buttons.Controls.Add(btnApply);
            buttons.Controls.Add(btnRename);
            buttons.Controls.Add(btnDelete);
            buttons.Controls.Add(btnDeleteTree);
            buttons.Controls.Add(btnTake);
            buttons.Controls.Add(btnRevert);
            var side = new Panel { Dock = DockStyle.Right, Width = 226, Padding = new Padding(16, 12, 12, 12), BackColor = Brand.HeaderBack };
            side.Controls.Add(buttons);
            side.Controls.Add(details);

            status = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                ForeColor = Brand.TextDim,
                BackColor = Brand.CaptionBack,
                Padding = new Padding(10, 5, 0, 0),
                UseMnemonic = false,
                AutoEllipsis = true,
            };

            Controls.Add(treePanel);
            Controls.Add(side);
            Controls.Add(status);

            main.VmBusyChanged += OnVmBusyChanged;
            Activated += delegate { UpdateButtons(); };
            UpdateButtons();
        }

        /// <summary>The VM as the main window last saw it.</summary>
        private VmInfo Vm
        {
            get
            {
                VmInfo now = main.FindVm(vmId);
                if (now != null) lastVm = now;
                return lastVm;
            }
        }

        private CheckpointInfo SelectedCheckpoint
        {
            get { return tree.SelectedNode == null ? null : tree.SelectedNode.Tag as CheckpointInfo; }
        }

        private Button MakeButton(string text, string tip, EventHandler onClick)
        {
            var b = new DarkButton { Text = text, Width = 194, Height = 28, Margin = new Padding(0, 0, 0, 6) };
            b.Click += onClick;
            tips.SetToolTip(b, tip);
            return b;
        }

        private void Act(Action<VmInfo, CheckpointInfo> action)
        {
            CheckpointInfo cp = SelectedCheckpoint;
            if (cp != null) action(Vm, cp);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Brand.ApplyTitleBar(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Reload();
        }

        /// <summary>F5 reads the checkpoints again, F2 renames, Del deletes, Esc closes.</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.F5) Reload();
            else if (e.KeyCode == Keys.F2 && btnRename.Enabled) btnRename.PerformClick();
            else if (e.KeyCode == Keys.Delete && btnDelete.Enabled) btnDelete.PerformClick();
            else if (e.KeyCode == Keys.Escape) Close();
            else return;
            e.Handled = true;
        }

        private void OnVmBusyChanged(Guid id)
        {
            if (id != vmId || IsDisposed) return;
            UpdateStatus();
            UpdateButtons();
            if (!main.IsBusy(vmId)) Reload();   // an operation ended: the checkpoints may have changed
        }

        private async void Reload()
        {
            if (loading)
            {
                loadAgain = true;
                return;
            }
            loading = true;
            UpdateStatus();
            string host = main.WmiHost, name = vmWmiName;
            try
            {
                List<CheckpointInfo> fresh = await Task.Run(() => HyperV.GetCheckpoints(host, name));
                if (IsDisposed) return;
                loadError = null;
                list = fresh;
                Fill();
            }
            catch (Exception ex)
            {
                if (!IsDisposed) loadError = ex.Message;
            }
            finally
            {
                loading = false;
                if (!IsDisposed)
                {
                    Text = "Checkpoints of " + Vm.Name;
                    UpdateDetails();
                    UpdateButtons();
                    UpdateStatus();
                    if (loadAgain)
                    {
                        loadAgain = false;
                        Reload();
                    }
                }
            }
        }

        /// <summary>Builds the tree from the list (in tree order: a parent before its children), keeping the selection.</summary>
        private void Fill()
        {
            CheckpointInfo selected = SelectedCheckpoint;
            string selectedId = selected == null ? null : selected.InstanceId;
            bool nowSelected = tree.SelectedNode != null && selected == null;

            tree.BeginUpdate();
            tree.Nodes.Clear();
            var nodes = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
            TreeNode select = null;
            foreach (CheckpointInfo cp in list)
            {
                var node = new TreeNode(cp.Name + (cp.IsCurrent ? "   (current)" : "")) { Tag = cp };
                if (cp.IsCurrent) node.ForeColor = Brand.Cyan;
                TreeNode parent;
                if (cp.ParentId != null && nodes.TryGetValue(cp.ParentId, out parent)) parent.Nodes.Add(node);
                else tree.Nodes.Add(node);
                nodes[cp.InstanceId] = node;
                if (selectedId != null && string.Equals(cp.InstanceId, selectedId, StringComparison.OrdinalIgnoreCase)) select = node;
            }

            // "Now": where the VM is, under the checkpoint it runs from (at the top when there is none).
            var now = new TreeNode("Now") { ForeColor = Brand.TextDim };
            CheckpointInfo current = list.FirstOrDefault(c => c.IsCurrent);
            TreeNode currentNode = null;
            if (current != null) nodes.TryGetValue(current.InstanceId, out currentNode);
            if (currentNode != null) currentNode.Nodes.Add(now);
            else tree.Nodes.Add(now);

            tree.ExpandAll();
            tree.SelectedNode = select ?? (nowSelected ? now : currentNode ?? (tree.Nodes.Count > 0 ? tree.Nodes[0] : null));
            tree.EndUpdate();
            if (tree.SelectedNode != null) tree.SelectedNode.EnsureVisible();
        }

        private void UpdateDetails()
        {
            CheckpointInfo cp = SelectedCheckpoint;
            if (loadError != null)
            {
                details.Text = "Couldn't read the checkpoints:\n" + loadError;
                return;
            }
            if (cp == null)
            {
                details.Text = list.Count == 0
                    ? "This VM has no checkpoints.\n\nTake checkpoint… saves its state to come back to."
                    : "Now\n\nThe VM as it is, changed since the checkpoint above.";
                return;
            }
            int children = list.Count(c => string.Equals(c.ParentId, cp.InstanceId, StringComparison.OrdinalIgnoreCase));
            var lines = new List<string> { cp.Name, "" };
            if (cp.Created != DateTime.MinValue) lines.Add("Taken " + cp.Created.ToString("g"));
            if (cp.ParentName != null) lines.Add("From “" + cp.ParentName + "”");
            if (cp.IsCurrent) lines.Add("The VM runs from this checkpoint.");
            if (children > 0) lines.Add(children + " checkpoint" + (children == 1 ? " was" : "s were") + " taken from it.");
            details.Text = string.Join("\n", lines);
        }

        /// <summary>As in the menus: nothing while an operation runs on the VM or while it is between states.</summary>
        private void UpdateButtons()
        {
            VmInfo vm = Vm;
            bool can = !main.IsBusy(vmId) && loadError == null && (vm.IsLive || vm.IsStopped);
            CheckpointInfo cp = SelectedCheckpoint;
            btnApply.Enabled = can && cp != null;
            btnRename.Enabled = can && cp != null;
            btnDelete.Enabled = can && cp != null;
            btnDeleteTree.Enabled = can && cp != null && cp.HasChildren;
            btnTake.Enabled = can;
            btnRevert.Enabled = can && list.Any(c => c.IsCurrent);
        }

        private void UpdateStatus()
        {
            string doing = main.BusyText(vmId);
            if (doing != null)
            {
                status.ForeColor = Brand.Paused;
                status.Text = doing;
            }
            else if (loading)
            {
                status.ForeColor = Brand.TextDim;
                status.Text = "Reading the checkpoints…";
            }
            else if (loadError != null)
            {
                status.ForeColor = Brand.Disconnected;
                status.Text = "Couldn't read the checkpoints. F5 tries again.";
            }
            else
            {
                status.ForeColor = Brand.TextDim;
                status.Text = list.Count + " checkpoint" + (list.Count == 1 ? "" : "s") + " · F5 reads them again";
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            main.VmBusyChanged -= OnVmBusyChanged;
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
