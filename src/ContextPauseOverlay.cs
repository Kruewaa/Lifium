// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Lifium
{
    // Paints a blurred snapshot of this app only. No desktop capture, topmost
    // window, focus stealing or automatic macro restart.
    internal sealed class ContextPauseOverlay : Control
    {
        internal string Message = "U changed ur app press again your shortcut button to continue";
        internal string Hint = "click to dismiss";
        private Bitmap preview;
        internal event EventHandler DismissRequested;

        internal void SetLanguage(bool turkish)
        {
            Message = turkish
                ? "Uygulamayı değiştirdin, devam etmek için kısayol tuşuna tekrar bas"
                : "U changed ur app press again your shortcut button to continue";
            Hint = turkish ? "kapatmak için tıkla" : "click to dismiss";
            AccessibleName = Message;
            AccessibleDescription = Hint + ". Escape also dismisses. Only the toggle shortcut resumes.";
            Invalidate();
        }

        internal ContextPauseOverlay()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            Dock = DockStyle.Fill;
            Visible = false;
            TabStop = true;
            Cursor = Cursors.Hand;
            BackColor = Color.FromArgb(18, 18, 20);
            AccessibleRole = AccessibleRole.Alert;
            AccessibleName = Message;
            AccessibleDescription = Hint + ". Escape also dismisses. Only the toggle shortcut resumes.";
        }

        internal void Present(Form owner)
        {
            ClearPreview();
            try
            {
                using (var snapshot = new Bitmap(owner.ClientSize.Width, owner.ClientSize.Height))
                {
                    using (var background = Graphics.FromImage(snapshot)) background.Clear(owner.BackColor);
                    // Render only visible client controls, in z-order. The
                    // notice itself and the native window frame are excluded.
                    for (int index = owner.Controls.Count - 1; index >= 0; index--)
                    {
                        Control child = owner.Controls[index];
                        if (!ReferenceEquals(child, this) && child.Visible && child.Width > 0 && child.Height > 0)
                            child.DrawToBitmap(snapshot, child.Bounds);
                    }
                    preview = new Bitmap(Math.Max(1, snapshot.Width / 12), Math.Max(1, snapshot.Height / 12));
                    using (var graphics = Graphics.FromImage(preview))
                    {
                        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.DrawImage(snapshot, new Rectangle(Point.Empty, preview.Size));
                    }
                }
            }
            catch (ArgumentException) { ClearPreview(); }
            catch (System.Runtime.InteropServices.ExternalException) { ClearPreview(); }
            Visible = true;
            BringToFront();
            Invalidate();
        }

        internal void Dismiss()
        {
            Visible = false;
            ClearPreview();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (preview != null)
            {
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(preview, ClientRectangle);
            }
            using (var shade = new SolidBrush(Color.FromArgb(174, 12, 12, 14)))
                e.Graphics.FillRectangle(shade, ClientRectangle);
            float scale = e.Graphics.DpiX / 96f;
            float inset = 42 * scale;
            float textHeight = 128 * scale;
            float textTop = Math.Max(12, (Height - textHeight) / 2 - 20 * scale);
            using (var title = new Font("Segoe UI", 17, FontStyle.Bold))
            using (var hint = new Font("Segoe UI", 9))
            using (var white = new SolidBrush(Color.FromArgb(241, 241, 244)))
            using (var muted = new SolidBrush(Color.FromArgb(156, 156, 166)))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                e.Graphics.DrawString(Message, title, white,
                    new RectangleF(inset, textTop, Math.Max(1, Width - inset * 2), textHeight), format);
                e.Graphics.DrawString(Hint, hint, muted,
                    new RectangleF(inset, textTop + textHeight + 12 * scale, Math.Max(1, Width - inset * 2), 26 * scale), format);
            }
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -12, -12), Color.Gray, BackColor);
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (DismissRequested != null) DismissRequested(this, EventArgs.Empty);
        }
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Escape && DismissRequested != null)
                DismissRequested(this, EventArgs.Empty);
            // Keep Tab/Enter/Space from reaching buttons underneath the notice.
            return true;
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
        private void ClearPreview() { if (preview != null) { preview.Dispose(); preview = null; } }
        protected override void Dispose(bool disposing)
        {
            if (disposing) ClearPreview();
            base.Dispose(disposing);
        }
    }
}
