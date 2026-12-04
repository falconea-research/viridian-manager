// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

namespace Falconea.ViridianManager
{
    /// <summary>
    /// A flat button that draws its unavailable state itself. Windows Forms paints a disabled
    /// button's text in a colour derived from the background, which on falconea's dark surfaces
    /// is nearly invisible.
    /// </summary>
    internal sealed class DarkButton : Button
    {
        public DarkButton()
        {
            if (Brand.HighContrast)
            {
                FlatStyle = FlatStyle.System;   // the system's own button, in its high-contrast colours
                return;
            }
            FlatStyle = FlatStyle.Flat;
            ForeColor = Brand.TextMain;
            BackColor = Brand.ButtonBack;
            FlatAppearance.BorderColor = Brand.ButtonBorder;
            FlatAppearance.MouseOverBackColor = Brand.SidebarSelected;
            FlatAppearance.MouseDownBackColor = Brand.ActiveCaptionBack;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled || Brand.HighContrast)
            {
                base.OnPaint(e);
                return;
            }
            Graphics g = e.Graphics;
            Rectangle r = ClientRectangle;
            using (var back = new SolidBrush(Brand.ButtonDisabledBack)) g.FillRectangle(back, r);
            using (var border = new Pen(Brand.ButtonDisabledBorder)) g.DrawRectangle(border, 0, 0, r.Width - 1, r.Height - 1);
            TextRenderer.DrawText(g, Text, Font, r, Brand.TextDisabled,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>A check box whose unavailable state stays readable on a dark background.</summary>
    internal sealed class DarkCheckBox : CheckBox
    {
        public DarkCheckBox()
        {
            ForeColor = Brand.TextMain;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled || Brand.HighContrast)
            {
                base.OnPaint(e);
                return;
            }
            Graphics g = e.Graphics;
            using (var back = new SolidBrush(BackColor)) g.FillRectangle(back, ClientRectangle);

            CheckBoxState state = Checked ? CheckBoxState.CheckedDisabled : CheckBoxState.UncheckedDisabled;
            Size glyph = CheckBoxRenderer.GetGlyphSize(g, state);
            var at = new Point(Padding.Left, (Height - glyph.Height) / 2);
            CheckBoxRenderer.DrawCheckBox(g, at, state);

            var text = new Rectangle(at.X + glyph.Width + 3, 0, Width - at.X - glyph.Width - 3, Height);
            TextRenderer.DrawText(g, Text, Font, text, Brand.TextDisabled,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>
    /// An owner-drawn list box that paints through an off-screen buffer. The native list box erases
    /// its whole background before drawing each item, so every repaint of the VM menu flashed.
    /// Items are still drawn by the DrawItem handler, the same as before.
    /// </summary>
    internal sealed class BufferedListBox : ListBox
    {
        public BufferedListBox()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var back = new SolidBrush(BackColor)) e.Graphics.FillRectangle(back, ClientRectangle);
            for (int i = TopIndex; i < Items.Count; i++)
            {
                Rectangle r = GetItemRectangle(i);
                if (r.Top > ClientRectangle.Bottom) break;
                if (!e.ClipRectangle.IntersectsWith(r)) continue;
                var state = SelectedIndices.Contains(i) ? DrawItemState.Selected : DrawItemState.None;
                OnDrawItem(new DrawItemEventArgs(e.Graphics, Font, r, i, state, ForeColor, BackColor));
            }
        }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            Invalidate();
        }
    }

    /// <summary>Draws context menus in falconea's colours, with unavailable items still readable.</summary>
    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new Colors())
        {
            RoundedEdges = false;
        }

        public static ContextMenuStrip NewMenu()
        {
            // With high contrast, the system's own menu in its colours.
            if (Brand.HighContrast)
                return new ContextMenuStrip { ShowImageMargin = false, ShowItemToolTips = true, Font = new Font("Segoe UI", 9f) };
            var menu = new ContextMenuStrip
            {
                Renderer = new DarkMenuRenderer(),
                BackColor = Brand.MenuBack,
                ForeColor = Brand.TextMain,
                ShowImageMargin = false,
                ShowItemToolTips = true,
                Font = new Font("Segoe UI", 9f),
            };
            return menu;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            // A submenu's items inherit the system's menu text colour (black), so the colour is
            // decided here rather than taken from the item. A label is drawn dim (a note, not an action).
            if (!e.Item.Enabled) e.TextColor = Brand.TextDisabled;
            else if (e.Item is ToolStripLabel && !e.Item.Font.Bold) e.TextColor = Brand.TextDim;
            else e.TextColor = Brand.TextMain;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            // The stock check mark is black and sits on a light square: draw a light tick on the menu instead.
            Rectangle r = e.ImageRectangle;
            int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            Graphics g = e.Graphics;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(e.Item.Enabled ? Brand.Cyan : Brand.TextDisabled, 2f))
                g.DrawLines(pen, new[] { new Point(cx - 5, cy), new Point(cx - 2, cy + 3), new Point(cx + 5, cy - 4) });
            g.SmoothingMode = old;
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item.Enabled ? Brand.TextDim : Brand.TextDisabled;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            // No highlight on an item that can't be chosen.
            if (!e.Item.Enabled) return;
            base.OnRenderMenuItemBackground(e);
        }

        private sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Brand.MenuBack; } }
            public override Color MenuBorder { get { return Brand.ButtonBorder; } }
            public override Color MenuItemBorder { get { return Brand.ButtonBorder; } }
            public override Color MenuItemSelected { get { return Brand.MenuSelected; } }
            public override Color MenuItemSelectedGradientBegin { get { return Brand.MenuSelected; } }
            public override Color MenuItemSelectedGradientEnd { get { return Brand.MenuSelected; } }
            public override Color MenuItemPressedGradientBegin { get { return Brand.ActiveCaptionBack; } }
            public override Color MenuItemPressedGradientEnd { get { return Brand.ActiveCaptionBack; } }
            public override Color ImageMarginGradientBegin { get { return Brand.MenuBack; } }
            public override Color ImageMarginGradientMiddle { get { return Brand.MenuBack; } }
            public override Color ImageMarginGradientEnd { get { return Brand.MenuBack; } }
            public override Color SeparatorDark { get { return Brand.ButtonBorder; } }
            public override Color SeparatorLight { get { return Brand.MenuBack; } }
        }
    }

    /// <summary>A small dark dialog asking for one line of text (a checkpoint's name).</summary>
    internal sealed class TextPrompt : Form
    {
        private readonly TextBox box;

        private TextPrompt(string title, string label, string value, int maxLength)
        {
            Text = title;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Brand.HeaderBack;
            ForeColor = Brand.TextMain;
            ClientSize = new Size(460, 128);
            if (Brand.AppIcon != null) Icon = Brand.AppIcon;

            var prompt = new Label { Text = label, AutoSize = true, Location = new Point(14, 14), ForeColor = Brand.TextMain };
            box = new TextBox
            {
                Text = value,
                MaxLength = maxLength,
                Location = new Point(14, 38),
                Width = 432,
                BackColor = Brand.ConsoleBack,
                ForeColor = Brand.TextMain,
                BorderStyle = BorderStyle.FixedSingle,
            };
            var ok = new DarkButton { Text = "OK", DialogResult = DialogResult.OK, Size = new Size(84, 28), Location = new Point(270, 84) };
            var cancel = new DarkButton { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = new Size(84, 28), Location = new Point(362, 84) };
            box.TextChanged += delegate { ok.Enabled = box.Text.Trim().Length > 0; };
            ok.Enabled = box.Text.Trim().Length > 0;

            Controls.Add(prompt);
            Controls.Add(box);
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Brand.ApplyTitleBar(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            box.SelectAll();
            box.Focus();
        }

        /// <summary>Returns the trimmed text, or null when cancelled.</summary>
        public static string Ask(IWin32Window owner, string title, string label, string value, int maxLength)
        {
            using (var dialog = new TextPrompt(title, label, value, maxLength))
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.box.Text.Trim() : null;
        }
    }
}
