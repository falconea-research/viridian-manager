// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Media;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    internal enum DialogKind { Information, Warning, Error }

    /// <summary>
    /// The app's message and confirmation boxes, drawn dark like the rest of it. A confirmation's
    /// button says what it does ("Turn off", not "Yes"); when the action loses work, Cancel is the
    /// default button, so Enter doesn't do it by accident.
    /// </summary>
    internal sealed class DarkDialog : Form
    {
        private const int Pad = 18, IconSize = 32, IconGap = 14, MinTextWidth = 280, MaxTextWidth = 440;
        private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

        private readonly DialogKind kind;
        private readonly Font headFont;
        private readonly Bitmap iconImage;
        private readonly Button focusButton;

        /// <summary>Asks before an action. True when its button was pressed.</summary>
        public static bool Confirm(IWin32Window owner, string heading, string details, string action, bool destructive)
        {
            DialogKind kind = destructive ? DialogKind.Warning : DialogKind.Information;
            using (var dialog = new DarkDialog(heading, details, kind, action, destructive))
                return dialog.ShowDialog(owner) == DialogResult.OK;
        }

        /// <summary>Tells something, with OK.</summary>
        public static void Show(IWin32Window owner, string heading, string details, DialogKind kind)
        {
            using (var dialog = new DarkDialog(heading, details, kind, null, false))
                dialog.ShowDialog(owner);
        }

        private DarkDialog(string heading, string details, DialogKind kind, string action, bool destructive)
        {
            this.kind = kind;
            Text = Brand.ProductName;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Brand.HeaderBack;
            ForeColor = Brand.TextMain;
            headFont = new Font("Segoe UI Semibold", 11f);

            Icon systemIcon = kind == DialogKind.Error ? SystemIcons.Error
                : kind == DialogKind.Warning ? SystemIcons.Warning
                : SystemIcons.Information;
            iconImage = systemIcon.ToBitmap();
            Controls.Add(new PictureBox
            {
                Image = iconImage,
                SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(IconSize, IconSize),
                Location = new Point(Pad, Pad),
                BackColor = Color.Transparent,
            });

            // As wide as its longest line needs (within limits), then as tall as the wrapped text.
            bool hasDetails = !string.IsNullOrEmpty(details);
            int widest = TextRenderer.MeasureText(heading, headFont, Size.Empty, TextFormatFlags.NoPrefix).Width;
            if (hasDetails) widest = Math.Max(widest, TextRenderer.MeasureText(details, Font, Size.Empty, TextFormatFlags.NoPrefix).Width);
            int textWidth = Math.Max(MinTextWidth, Math.Min(MaxTextWidth, widest + 4));
            int x = Pad + IconSize + IconGap;

            var head = new Label
            {
                Text = heading,
                Font = headFont,
                ForeColor = Brand.TextMain,
                UseMnemonic = false,
                Location = new Point(x, Pad + 4),
                Size = new Size(textWidth, TextRenderer.MeasureText(heading, headFont, new Size(textWidth, 10000), Wrap).Height + 2),
            };
            Controls.Add(head);
            int y = head.Bottom;
            if (hasDetails)
            {
                var body = new Label
                {
                    Text = details,
                    ForeColor = Brand.TextDim,
                    UseMnemonic = false,
                    Location = new Point(x, y + 8),
                    Size = new Size(textWidth, TextRenderer.MeasureText(details, Font, new Size(textWidth, 10000), Wrap).Height + 2),
                };
                Controls.Add(body);
                y = body.Bottom;
            }
            y = Math.Max(y, Pad + IconSize) + 22;

            // Buttons along the bottom, right-aligned: the action, then Cancel.
            var buttons = new List<Button>();
            if (action != null)
            {
                Button act = MakeButton(action, DialogResult.OK);
                act.FlatAppearance.BorderColor = destructive ? Brand.Disconnected : Brand.Violet;
                Button cancel = MakeButton("Cancel", DialogResult.Cancel);
                buttons.Add(act);
                buttons.Add(cancel);
                AcceptButton = destructive ? cancel : act;
                CancelButton = cancel;
                focusButton = destructive ? cancel : act;
            }
            else
            {
                Button ok = MakeButton("OK", DialogResult.OK);
                buttons.Add(ok);
                AcceptButton = ok;
                CancelButton = ok;
                focusButton = ok;
            }

            int right = x + textWidth;
            int bx = right, buttonHeight = 28;
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                Button b = buttons[i];
                Size preferred = b.GetPreferredSize(Size.Empty);
                b.Size = new Size(Math.Max(88, preferred.Width), Math.Max(buttonHeight, preferred.Height));
                buttonHeight = Math.Max(buttonHeight, b.Height);
                bx -= b.Width;
                b.Location = new Point(bx, y);
                bx -= 8;
                Controls.Add(b);
            }
            ClientSize = new Size(right + Pad, y + buttonHeight + Pad);
        }

        private static Button MakeButton(string text, DialogResult result)
        {
            return new DarkButton { Text = text, DialogResult = result, Padding = new Padding(8, 0, 8, 0) };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Brand.ApplyTitleBar(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            focusButton.Focus();
            // The sound a message box of this kind makes.
            if (kind == DialogKind.Error) SystemSounds.Hand.Play();
            else if (kind == DialogKind.Warning) SystemSounds.Exclamation.Play();
            else SystemSounds.Asterisk.Play();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);   // the labels and the picture box first, then what they used
            if (disposing)
            {
                headFont.Dispose();
                iconImage.Dispose();
            }
        }
    }
}
