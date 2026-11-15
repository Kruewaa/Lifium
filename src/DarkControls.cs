// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Lifium
{
    internal enum ButtonKind { Glass, Primary, Ghost, Dashed }
    internal enum Glyph { None, Close, Minus, Up, Down, Copy }

    // The only button style in the app. Glass by default, one white primary
    // (Start), ghost for row actions, dashed for "+ Add" rows.
    internal sealed class DarkButton : Control
    {
        private ButtonKind kind = ButtonKind.Glass;
        private Glyph glyph = Glyph.None;
        private bool selected, compact, hover, pressed, pulse, showCheck;
        private float hoverT, pressT, glowT, dim = 1f;
        private Action<float> ticker;

        internal DarkButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = Theme.Body;
            ForeColor = Theme.Ink;
            TabStop = true;
            Size = new Size(Theme.S(120), Theme.S(44));
        }

        internal ButtonKind Kind { get { return kind; } set { if (kind != value) { kind = value; Invalidate(); } } }
        internal Glyph Glyph { get { return glyph; } set { if (glyph != value) { glyph = value; Invalidate(); } } }
        internal bool ShowCheck { get { return showCheck; } set { if (showCheck != value) { showCheck = value; Invalidate(); } } }
        internal bool Selected { get { return selected; } set { if (selected != value) { selected = value; Invalidate(); } } }
        internal bool Compact { get { return compact; } set { if (compact != value) { compact = value; Invalidate(); } } }
        internal float Dim { get { return dim; } set { dim = Math.Max(0f, Math.Min(1f, value)); Invalidate(); } }
        internal bool Pulse
        {
            get { return pulse; }
            set
            {
                if (pulse == value) return;
                pulse = value;
                if (pulse) Animate(); else { glowT = 0f; Invalidate(); }
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (BackColor.A == 255) e.Graphics.Clear(BackColor);
            else base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            int radius = Math.Min(Theme.RadiusButton, Height / 2);

            if (kind == ButtonKind.Primary && !pulse) PaintPrimary(g, rect, radius);
            else if (kind == ButtonKind.Primary) PaintOutline(g, rect, radius);
            else if (kind == ButtonKind.Dashed) PaintDashed(g, rect, radius);
            else if (kind == ButtonKind.Ghost) PaintGhost(g, rect, radius);
            else PaintGlass(g, rect, radius);

            Color ink;
            if (!Enabled) ink = Theme.InkDim;
            else if (kind == ButtonKind.Primary && !pulse) ink = Color.FromArgb(10, 10, 12);
            else ink = Theme.Ink;

            if (glyph != Glyph.None) PaintGlyph(g, ink);
            else
            {
                Font font = compact ? Theme.Micro : Font;
                Color textInk = !Enabled ? Theme.InkDim
                    : kind == ButtonKind.Dashed ? Draw.Mix(Theme.InkMuted, Theme.Ink, hoverT)
                    : kind == ButtonKind.Ghost ? Theme.InkMuted
                    : showCheck ? (selected ? Theme.Ink : Draw.Mix(Theme.InkMuted, Theme.Ink, 0.35f * hoverT))
                    : ink;
                Rectangle textRect;
                TextFormatFlags align;
                if (showCheck)
                {
                    PaintCheck(g);
                    textRect = new Rectangle(Theme.S(34), 0, Math.Max(1, Width - Theme.S(46)), Height);
                    align = TextFormatFlags.Left;
                }
                else
                {
                    textRect = new Rectangle(Theme.S(10), 0, Math.Max(1, Width - Theme.S(20)), Height);
                    align = TextFormatFlags.HorizontalCenter;
                }
                Draw.Text(g, Text, font, textInk, textRect,
                    align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }

            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g,
                    Rectangle.Inflate(ClientRectangle, -Theme.S(4), -Theme.S(4)), Theme.InkMuted, Color.Empty);
        }

        private void PaintGlass(Graphics g, Rectangle rect, int radius)
        {
            float h = Enabled ? hoverT : 0f;
            Color top = Draw.Mix(Theme.RowTop, Theme.White, 0.02f + 0.07f * h + (selected ? 0.05f : 0f));
            Color bottom = Draw.Mix(Theme.RowBottom, Theme.White, 0.01f + 0.04f * h + (selected ? 0.03f : 0f));
            int edgeTop = (int)(42 + 46 * h + (selected ? 22 : 0));
            int edgeBottom = (int)(7 + 9 * h);
            if (!Enabled) { top = Draw.Mix(top, Theme.Base, 0.35f); bottom = Draw.Mix(bottom, Theme.Base, 0.35f); edgeTop = 18; edgeBottom = 4; }
            Draw.Glass(g, rect, radius, top, bottom, edgeTop, edgeBottom);
            Draw.TopHighlight(g, rect, radius, 16 + (int)(12 * h));
        }

        private void PaintPrimary(Graphics g, Rectangle rect, int radius)
        {
            var inner = Rectangle.Inflate(rect, -Theme.S(3), -Theme.S(3));
            int spread = Theme.S(5);
            Draw.Glow(g, inner, radius, (int)(24 + 26 * hoverT + 10 * pressT), spread);
            Color fill = Draw.Mix(Color.FromArgb(232, 232, 236), Theme.White, 0.45f + 0.55f * hoverT);
            if (pressed) fill = Color.FromArgb(212, 212, 217);
            using (var path = Draw.Round(inner, Math.Min(radius, inner.Height / 2)))
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, path);
        }

        private void PaintOutline(Graphics g, Rectangle rect, int radius)
        {
            int glow = (int)(16 + 46 * glowT);
            Draw.Glow(g, rect, radius, glow, Theme.S(6));
            using (var path = Draw.Round(rect, radius))
            using (var fill = new SolidBrush(Color.FromArgb(12, 255, 255, 255)))
                g.FillPath(fill, path);
            using (var path = Draw.Round(rect, radius))
            using (var pen = new Pen(Color.FromArgb(120 + (int)(90 * glowT), 255, 255, 255), Theme.SF(1.4f)))
                g.DrawPath(pen, path);
        }

        private void PaintDashed(Graphics g, Rectangle rect, int radius)
        {
            float h = Enabled ? hoverT : 0f;
            using (var path = Draw.Round(rect, radius))
            using (var fill = new SolidBrush(Color.FromArgb((int)(4 + 9 * h), 255, 255, 255)))
                g.FillPath(fill, path);
            using (var path = Draw.Round(rect, radius))
            using (var pen = new Pen(Color.FromArgb((int)(40 + 70 * h), 255, 255, 255), 1f))
            {
                pen.DashStyle = DashStyle.Custom;
                pen.DashPattern = new float[] { 3f, 3f };
                g.DrawPath(pen, path);
            }
        }

        private void PaintGhost(Graphics g, Rectangle rect, int radius)
        {
            if (hoverT > 0.01f)
            {
                using (var path = Draw.Round(rect, radius))
                using (var fill = new SolidBrush(Color.FromArgb((int)(16 * hoverT), 255, 255, 255)))
                    g.FillPath(fill, path);
            }
        }

        private void PaintCheck(Graphics g)
        {
            float cy = Height / 2f;
            float r = Theme.SF(5.5f);
            float cx = Theme.SF(16f);
            int edge = !Enabled ? 40 : (int)(78 + 70 * hoverT + (selected ? 70 : 0));
            using (var pen = new Pen(Color.FromArgb(edge, 255, 255, 255), Theme.SF(1.4f)))
                g.DrawEllipse(pen, cx - r, cy - r, r * 2f, r * 2f);
            if (selected)
            {
                float d = r * 0.92f;
                using (var brush = new SolidBrush(Enabled ? Color.FromArgb(238, 255, 255, 255) : Color.FromArgb(120, 255, 255, 255)))
                    g.FillEllipse(brush, cx - d, cy - d, d * 2f, d * 2f);
            }
        }

        private void PaintGlyph(Graphics g, Color ink)
        {
            float cx = Width / 2f, cy = Height / 2f;
            float s = Theme.SF(compact ? 4f : 4.6f);
            Color color = Draw.Alpha(ink, dim * (0.62f + 0.38f * hoverT));
            using (var pen = new Pen(color, Theme.SF(1.5f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (glyph == Glyph.Close)
                {
                    g.DrawLine(pen, cx - s, cy - s, cx + s, cy + s);
                    g.DrawLine(pen, cx + s, cy - s, cx - s, cy + s);
                }
                else if (glyph == Glyph.Minus) g.DrawLine(pen, cx - s, cy, cx + s, cy);
                else if (glyph == Glyph.Up)
                {
                    g.DrawLine(pen, cx - s, cy + s * 0.45f, cx, cy - s * 0.55f);
                    g.DrawLine(pen, cx, cy - s * 0.55f, cx + s, cy + s * 0.45f);
                }
                else if (glyph == Glyph.Down)
                {
                    g.DrawLine(pen, cx - s, cy - s * 0.45f, cx, cy + s * 0.55f);
                    g.DrawLine(pen, cx, cy + s * 0.55f, cx + s, cy - s * 0.45f);
                }
                else if (glyph == Glyph.Copy)
                {
                    float u = Theme.SF(3.6f);
                    using (var back = Draw.Round(new RectangleF(cx - u - s * 0.25f, cy - u - s * 0.25f, u * 1.5f, u * 1.5f), Theme.SF(1.6f)))
                        g.DrawPath(pen, back);
                    using (var front = Draw.Round(new RectangleF(cx - u + s * 0.25f, cy - u + s * 0.25f, u * 1.5f, u * 1.5f), Theme.SF(1.6f)))
                        g.DrawPath(pen, front);
                }
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Animate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false; pressed = false; Animate(); base.OnMouseLeave(e);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            Focus();
            if (e.Button == MouseButtons.Left) { pressed = true; Animate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!pressed) return;
            pressed = false; Animate();
        }
        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (!Enabled) { hover = false; pressed = false; }
            Invalidate();
        }
        protected override bool IsInputKey(Keys keyData)
        {
            return (keyData & Keys.KeyCode) == Keys.Space || (keyData & Keys.KeyCode) == Keys.Enter || base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
        }

        private void Animate()
        {
            if (ticker == null) { ticker = Step; Anim.Run(ticker); }
        }

        private void Step(float dt)
        {
            if (IsDisposed) { Anim.Stop(ticker); ticker = null; return; }
            float targetHover = hover && Enabled ? 1f : 0f;
            float targetPress = pressed ? 1f : 0f;
            bool moving = false;
            if (Math.Abs(hoverT - targetHover) > 0.01f)
            {
                hoverT += (targetHover - hoverT) * Math.Min(1f, dt * 1000f / Theme.HoverMs);
                moving = true;
            }
            else hoverT = targetHover;
            if (Math.Abs(pressT - targetPress) > 0.01f)
            {
                pressT += (targetPress - pressT) * Math.Min(1f, dt * 1000f / Theme.HoverMs);
                moving = true;
            }
            else pressT = targetPress;
            if (pulse)
            {
                glowT = (float)((Math.Sin(Environment.TickCount / 380.0) + 1.0) / 2.0);
                moving = true;
            }
            else if (glowT > 0.01f) { glowT *= 0.82f; moving = true; }
            else glowT = 0f;
            Invalidate();
            if (!moving) { Anim.Stop(ticker); ticker = null; }
        }
    }

    // Segmented glass pill with a slider that eases between items. Used for the
    // main tabs, the Keys/Text switch, combo mode and the TR/EN switch.
    internal sealed class Segmented : Control
    {
        private string[] labels = new string[0];
        private int selected;
        private float slider;
        private int hoverIndex = -1;
        private bool compact;
        private Action<float> ticker;

        internal event EventHandler SelectedIndexChanged;

        internal Segmented()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = Theme.Body;
            TabStop = true;
        }

        internal bool Compact { get { return compact; } set { if (compact != value) { compact = value; Invalidate(); } } }

        internal int SelectedIndex
        {
            get { return selected; }
            set
            {
                int next = labels.Length == 0 ? 0 : Math.Max(0, Math.Min(labels.Length - 1, value));
                if (next == selected && Math.Abs(slider - next) < 0.01f) return;
                selected = next;
                Animate();
                Invalidate();
            }
        }

        internal void SetLabels(params string[] items)
        {
            labels = items ?? new string[0];
            if (selected >= labels.Length) selected = Math.Max(0, labels.Length - 1);
            slider = selected;
            hoverIndex = -1;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (BackColor.A == 255) e.Graphics.Clear(BackColor);
            else base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            int radius = Height / 2;
            Draw.Glass(g, rect, radius,
                Draw.Mix(Theme.CardDeep, Theme.White, 0.03f),
                Theme.CardDeep, 46, 8);

            int pad = Theme.S(4);
            float segW = (float)Math.Max(1, Width - pad * 2) / Math.Max(1, labels.Length);
            float sx = pad + slider * segW;
            var sliderRect = new Rectangle((int)Math.Round(sx + 1), pad,
                Math.Max(1, (int)Math.Round(segW - 2)), Math.Max(1, Height - pad * 2));
            Draw.Glass(g, sliderRect, sliderRect.Height / 2,
                Color.FromArgb(38, 255, 255, 255), Color.FromArgb(22, 255, 255, 255), 64, 18);

            for (int i = 0; i < labels.Length; i++)
            {
                var cell = new Rectangle(pad + (int)Math.Round(i * segW), 0,
                    (int)Math.Round(segW), Height);
                bool active = i == selected;
                Color color = !Enabled ? Theme.InkDim
                    : active ? Theme.Ink
                    : i == hoverIndex ? Theme.InkSoft
                    : Theme.InkMuted;
                Draw.Text(g, labels[i], compact ? Theme.Micro : Font, color, cell,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }

        private int IndexAt(int x)
        {
            if (labels.Length == 0) return -1;
            int pad = Theme.S(4);
            float segW = (float)Math.Max(1, Width - pad * 2) / labels.Length;
            int index = (int)((x - pad) / segW);
            return Math.Max(0, Math.Min(labels.Length - 1, index));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int index = IndexAt(e.X);
            if (index != hoverIndex) { hoverIndex = index; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            hoverIndex = -1; Invalidate(); base.OnMouseLeave(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            int index = IndexAt(e.X);
            if (index < 0 || index >= labels.Length || index == selected) return;
            selected = index;
            Animate();
            Invalidate();
            if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int next = selected;
            if (e.KeyCode == Keys.Left) next--;
            else if (e.KeyCode == Keys.Right) next++;
            else return;
            e.Handled = true;
            if (next < 0 || next >= labels.Length) return;
            selected = next;
            Animate();
            Invalidate();
            if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }

        private void Animate()
        {
            if (ticker == null) { ticker = Step; Anim.Run(ticker); }
        }

        private void Step(float dt)
        {
            if (IsDisposed) { Anim.Stop(ticker); ticker = null; return; }
            float diff = selected - slider;
            if (Math.Abs(diff) < 0.003f)
            {
                slider = selected;
                Invalidate();
                Anim.Stop(ticker); ticker = null;
                return;
            }
            slider += diff * Math.Min(1f, dt * 1000f / Theme.SlideMs);
            Invalidate();
        }
    }

    // Small tracked text used for the wordmark and section captions.
    internal sealed class TextLine : Control
    {
        internal int Tracking;
        internal ContentAlignment Align = ContentAlignment.MiddleLeft;

        internal TextLine()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            ForeColor = Theme.InkMuted;
            Font = Theme.Micro;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (BackColor.A == 255) e.Graphics.Clear(BackColor);
            else base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Draw.Tracked(e.Graphics, Text, Font, ForeColor, ClientRectangle, Tracking, Align);
        }
    }

    // Large glass card: samples the painted backdrop, lays 4% white glass over
    // it and draws the diagonal edge light.
    internal class GlassCard : Control
    {
        internal int Radius = -1;
        internal int FillAlpha = Theme.GlassFill;
        internal bool Highlight = true;

        internal GlassCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Base;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Form form = FindForm();
            var host = form as IBackdropHost;
            Bitmap image = host == null ? null : host.BackdropImage;
            if (image != null)
            {
                Point origin = PointToScreen(Point.Empty);
                Point root = form.PointToScreen(Point.Empty);
                g.DrawImage(image, new Rectangle(0, 0, Width, Height),
                    new Rectangle(origin.X - root.X, origin.Y - root.Y, Width, Height), GraphicsUnit.Pixel);
            }
            else g.Clear(Theme.Base);

            int radius = Radius < 0 ? Theme.RadiusPanel : Radius;
            using (var path = Draw.Round(new Rectangle(0, 0, Width, Height), radius))
            using (var fill = new SolidBrush(Color.FromArgb(FillAlpha, 255, 255, 255)))
                g.FillPath(fill, path);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            int radius = Radius < 0 ? Theme.RadiusPanel : Radius;
            using (var path = Draw.Round(rect, radius))
            using (var edge = new LinearGradientBrush(
                new Rectangle(rect.X, rect.Y, Math.Max(2, rect.Width), Math.Max(2, rect.Height)),
                Color.FromArgb(Theme.BorderHigh, 255, 255, 255),
                Color.FromArgb(Theme.BorderLow, 255, 255, 255), 55f))
            using (var pen = new Pen(edge, 1f))
                g.DrawPath(pen, path);
            if (Highlight) Draw.TopHighlight(g, rect, radius, Theme.Highlight);
        }
    }

    // A list row: glass strip that brightens under the pointer. Children are
    // tracked recursively so hover survives moving over the controls inside.
    internal sealed class GlassRow : Control
    {
        private bool hover;
        private float hoverT;
        private Action<float> ticker;

        internal event EventHandler HoverChanged;
        internal bool Hovered { get { return hover; } }

        internal GlassRow()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.CardDeep;
        }

        internal void Watch(Control root)
        {
            if (root == null) return;
            root.MouseEnter += PointerEnter;
            root.MouseLeave += PointerLeave;
            foreach (Control child in root.Controls) Watch(child);
        }

        internal void SetHover(bool value)
        {
            if (hover == value) return;
            hover = value;
            Animate();
            Invalidate();
            if (HoverChanged != null) HoverChanged(this, EventArgs.Empty);
        }

        private void PointerEnter(object sender, EventArgs e) { SetHover(true); }
        private void PointerLeave(object sender, EventArgs e)
        {
            if (IsDisposed) return;
            SetHover(ClientRectangle.Contains(PointToClient(Cursor.Position)));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color top = Draw.Mix(Theme.RowTop, Theme.White, 0.05f * hoverT);
            Color bottom = Draw.Mix(Theme.RowBottom, Theme.White, 0.03f * hoverT);
            using (var path = Draw.Round(new Rectangle(0, 0, Width, Height), Theme.RadiusRow))
            using (var fill = new LinearGradientBrush(new Rectangle(0, 0, Width, Height + 1), top, bottom, 90f))
                g.FillPath(fill, path);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Draw.Round(rect, Theme.RadiusRow))
            using (var pen = new Pen(Color.FromArgb((int)(24 + 30 * hoverT), 255, 255, 255), 1f))
                g.DrawPath(pen, path);
            Draw.TopHighlight(g, rect, Theme.RadiusRow, (int)(12 + 10 * hoverT));
        }

        private void Animate()
        {
            if (ticker == null) { ticker = Step; Anim.Run(ticker); }
        }

        private void Step(float dt)
        {
            if (IsDisposed) { Anim.Stop(ticker); ticker = null; return; }
            float target = hover ? 1f : 0f;
            if (Math.Abs(hoverT - target) < 0.01f)
            {
                hoverT = target;
                Invalidate();
                Anim.Stop(ticker); ticker = null;
                return;
            }
            hoverT += (target - hoverT) * Math.Min(1f, dt * 1000f / Theme.HoverMs);
            Invalidate();
        }
    }

    // Dark glass text field. The native text box inside is borderless and uses
    // the same colour, so no white system chrome is ever visible.
    internal sealed class GlassField : Control
    {
        internal readonly TextBox Box;
        private bool hover;
        private float hoverT, focusT;
        private Action<float> ticker;
        private string cue;

        internal GlassField()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;

            Box = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Field,
                ForeColor = Theme.Ink,
                Font = Theme.Body,
                MaxLength = 200
            };
            Box.TextChanged += delegate { OnTextChanged(EventArgs.Empty); };
            Box.GotFocus += delegate { Animate(); Invalidate(); };
            Box.LostFocus += delegate { Animate(); Invalidate(); };
            Box.MouseEnter += delegate { SetHover(true); };
            Box.MouseLeave += delegate { SetHover(ClientRectangle.Contains(PointToClient(Cursor.Position))); };
            Controls.Add(Box);
        }

        internal string Cue
        {
            get { return cue; }
            set { cue = value; ApplyCue(); }
        }

        public override string Text
        {
            get { return Box.Text; }
            set { Box.Text = value ?? string.Empty; }
        }

        internal void SelectAllText() { Box.SelectAll(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Enabled) Box.Focus();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Box.SetBounds(Theme.S(12), Theme.S(6), Math.Max(1, Width - Theme.S(24)), Math.Max(1, Height - Theme.S(12)));
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Box.Enabled = Enabled;
            if (!Enabled) { hover = false; Animate(); }
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Draw.Round(new Rectangle(0, 0, Width, Height), Theme.RadiusField))
            using (var fill = new SolidBrush(Theme.Field))
                g.FillPath(fill, path);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            if (focusT > 0.01f)
                Draw.Glow(g, Rectangle.Inflate(rect, -Theme.S(2), -Theme.S(2)), Theme.RadiusField,
                    (int)(34 * focusT), Theme.S(3));
            using (var path = Draw.Round(rect, Theme.RadiusField))
            using (var pen = new Pen(Color.FromArgb(
                (int)(26 + 34 * hoverT + 76 * focusT), 255, 255, 255), 1f + 0.2f * focusT))
                g.DrawPath(pen, path);
        }

        private void SetHover(bool value)
        {
            if (hover == value) return;
            hover = value;
            Animate();
            Invalidate();
        }

        private void Animate()
        {
            if (ticker == null) { ticker = Step; Anim.Run(ticker); }
        }

        private void Step(float dt)
        {
            if (IsDisposed) { Anim.Stop(ticker); ticker = null; return; }
            float hoverTarget = hover && Enabled ? 1f : 0f;
            float focusTarget = Box.Focused && Enabled ? 1f : 0f;
            bool moving = false;
            if (Math.Abs(hoverT - hoverTarget) > 0.01f)
            { hoverT += (hoverTarget - hoverT) * Math.Min(1f, dt * 1000f / Theme.HoverMs); moving = true; }
            else hoverT = hoverTarget;
            if (Math.Abs(focusT - focusTarget) > 0.01f)
            { focusT += (focusTarget - focusT) * Math.Min(1f, dt * 1000f / Theme.HoverMs); moving = true; }
            else focusT = focusTarget;
            Invalidate();
            if (!moving) { Anim.Stop(ticker); ticker = null; }
        }

        private void ApplyCue()
        {
            if (!IsHandleCreated) return;
            try { SendMessage(Box.Handle, 0x1501, (IntPtr)1, cue ?? string.Empty); } catch { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyCue();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);
    }

    // Millisecond pill: mono numerals and a small "ms" suffix.
    internal sealed class MsPill : Control
    {
        internal readonly MillisecondBox Box;
        private bool hover;
        private float hoverT, focusT;
        private Action<float> ticker;

        internal MsPill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;

            Box = new MillisecondBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Field,
                ForeColor = Theme.Ink,
                Font = Theme.Mono,
                TextAlign = HorizontalAlignment.Center,
                MaxLength = 10
            };
            Box.AccessibleName = "Interval in milliseconds";
            Box.ValueChanged += delegate { if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); };
            Box.GotFocus += delegate { Animate(); Invalidate(); };
            Box.LostFocus += delegate { Animate(); Invalidate(); };
            Box.MouseEnter += delegate { SetHover(true); };
            Box.MouseLeave += delegate { SetHover(ClientRectangle.Contains(PointToClient(Cursor.Position))); };
            Controls.Add(Box);
        }

        internal event EventHandler ValueChanged;

        internal decimal Value
        {
            get { return Box.Value; }
            set { Box.Value = value; }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Enabled) Box.Focus();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Box.SetBounds(Theme.S(10), Theme.S(5), Math.Max(1, Width - Theme.S(38)), Math.Max(1, Height - Theme.S(10)));
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Box.Enabled = Enabled;
            if (!Enabled) { hover = false; Animate(); }
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Draw.Round(new Rectangle(0, 0, Width, Height), Theme.RadiusField))
            using (var fill = new SolidBrush(Theme.Field))
                g.FillPath(fill, path);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            if (focusT > 0.01f)
                Draw.Glow(g, Rectangle.Inflate(rect, -Theme.S(2), -Theme.S(2)), Theme.RadiusField,
                    (int)(30 * focusT), Theme.S(3));
            using (var path = Draw.Round(rect, Theme.RadiusField))
            using (var pen = new Pen(Color.FromArgb(
                (int)(24 + 32 * hoverT + 70 * focusT), 255, 255, 255), 1f))
                g.DrawPath(pen, path);
            Draw.Text(g, "ms", Theme.Micro, Enabled ? Theme.InkDim : Theme.InkDim,
                new Rectangle(Width - Theme.S(28), 0, Theme.S(20), Height),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        private void SetHover(bool value)
        {
            if (hover == value) return;
            hover = value;
            Animate();
            Invalidate();
        }

        private void Animate()
        {
            if (ticker == null) { ticker = Step; Anim.Run(ticker); }
        }

        private void Step(float dt)
        {
            if (IsDisposed) { Anim.Stop(ticker); ticker = null; return; }
            float hoverTarget = hover && Enabled ? 1f : 0f;
            float focusTarget = Box.Focused && Enabled ? 1f : 0f;
            bool moving = false;
            if (Math.Abs(hoverT - hoverTarget) > 0.01f)
            { hoverT += (hoverTarget - hoverT) * Math.Min(1f, dt * 1000f / Theme.HoverMs); moving = true; }
            else hoverT = hoverTarget;
            if (Math.Abs(focusT - focusTarget) > 0.01f)
            { focusT += (focusTarget - focusT) * Math.Min(1f, dt * 1000f / Theme.HoverMs); moving = true; }
            else focusT = focusTarget;
            Invalidate();
            if (!moving) { Anim.Stop(ticker); ticker = null; }
        }
    }

    internal sealed class DoubleBufferedPanel : Panel
    {
        internal DoubleBufferedPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }
    }

    // Scroll well with a thin, auto-hiding scrollbar. Wheel input is routed to
    // the list under the pointer, even when it is over a row control.
    internal sealed class GlassList : Control
    {
        internal readonly DoubleBufferedPanel Content;
        private readonly ThinScrollbar bar;
        private readonly int pad = Theme.S(12), gutter = Theme.S(10);
        private int offset, contentHeight;
        private static bool filterReady;

        internal GlassList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.CardDeep;

            Content = new DoubleBufferedPanel { BackColor = Theme.CardDeep };
            Controls.Add(Content);
            bar = new ThinScrollbar(this);
            Controls.Add(bar);
            bar.BringToFront();

            if (!filterReady)
            {
                Application.AddMessageFilter(new WheelFilter());
                filterReady = true;
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED keeps scrolling smooth
                return cp;
            }
        }

        internal int RowWidth { get { return Math.Max(1, Width - pad * 2 - gutter); } }

        internal void Sync()
        {
            int bottom = 0;
            foreach (Control control in Content.Controls)
                if (control.Visible && control.Bottom > bottom) bottom = control.Bottom;
            contentHeight = bottom + pad * 2;
            Content.Height = Math.Max(Height, contentHeight);
            offset = Math.Max(0, Math.Min(offset, Math.Max(0, contentHeight - Height)));
            Content.Top = pad - offset;
            bar.SetScroll(contentHeight, Height, offset);
        }

        internal void ScrollBy(int delta)
        {
            SetOffset(offset + delta);
        }

        internal void SetOffset(int value)
        {
            int max = Math.Max(0, contentHeight - Height);
            value = Math.Max(0, Math.Min(max, value));
            if (value == offset) { bar.Poke(); return; }
            offset = value;
            Content.Top = pad - offset;
            bar.SetScroll(contentHeight, Height, offset);
        }

        internal void ScrollToEnd() { SetOffset(int.MaxValue); }

        internal void ScrollIntoView(Control row)
        {
            if (row == null) return;
            if (row.Top - pad < offset) SetOffset(row.Top - pad);
            else if (row.Bottom + pad > offset + Height) SetOffset(row.Bottom + pad - Height);
        }

        internal void AnimateIn(Control row, int targetTop)
        {
            int from = targetTop + Theme.S(8);
            row.Top = from;
            float progress = 0f;
            Action<float> tick = null;
            tick = delegate(float dt)
            {
                if (row.IsDisposed) { Anim.Stop(tick); return; }
                progress += dt * 1000f / Theme.AddMs;
                float t = Math.Min(1f, progress);
                float eased = 1f - (1f - t) * (1f - t);
                row.Top = (int)Math.Round(from + (targetTop - from) * eased);
                if (t >= 1f) { row.Top = targetTop; Anim.Stop(tick); }
            };
            Anim.Run(tick);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Content.SetBounds(pad, pad - offset, Math.Max(1, Width - pad * 2 - gutter), Math.Max(Height, contentHeight));
            bar.SetBounds(Width - gutter, 0, gutter, Height);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.CardDeep);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Draw.Round(rect, Theme.S(14)))
            using (var pen = new Pen(Color.FromArgb(22, 255, 255, 255), 1f))
                g.DrawPath(pen, path);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollBy(-e.Delta * Theme.S(56) / 120);
        }

        private sealed class WheelFilter : IMessageFilter
        {
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != 0x020A) return false; // WM_MOUSEWHEEL
                long packed = m.LParam.ToInt64();
                var point = new Native.Point
                {
                    x = (short)(packed & 0xFFFF),
                    y = (short)((packed >> 16) & 0xFFFF)
                };
                Control control = Control.FromChildHandle(Native.WindowFromPoint(point));
                while (control != null)
                {
                    var list = control as GlassList;
                    if (list != null)
                    {
                        int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                        list.ScrollBy(-delta * Theme.S(56) / 120);
                        return true;
                    }
                    control = control.Parent;
                }
                return false;
            }
        }
    }

    internal sealed class ThinScrollbar : Control
    {
        private readonly GlassList owner;
        private int content = 1, view = 1, offset;
        private float alpha;
        private long lastUse;
        private bool hover, dragging;
        private Action<float> ticker;

        internal ThinScrollbar(GlassList owner)
        {
            this.owner = owner;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        internal void SetScroll(int contentHeight, int viewHeight, int offsetValue)
        {
            content = Math.Max(1, contentHeight);
            view = Math.Max(1, viewHeight);
            offset = offsetValue;
            if (content <= view + 1) { alpha = 0f; Invalidate(); return; }
            Poke();
            Invalidate();
        }

        internal void Poke()
        {
            lastUse = Environment.TickCount;
            if (ticker == null) { ticker = Step; Anim.Run(ticker); }
        }

        private int ThumbHeight()
        {
            if (content <= view) return view;
            return Math.Max(Theme.S(24), (int)((float)view * view / content));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (BackColor.A == 255) e.Graphics.Clear(BackColor);
            else base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (alpha < 0.02f || content <= view + 1) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int thumb = ThumbHeight();
            int travel = Math.Max(1, view - thumb);
            float ratio = (float)offset / Math.Max(1, content - view);
            int y = (int)(ratio * travel);
            int width = Theme.S(3);
            int x = (Width - width) / 2;
            var rect = new Rectangle(x, y, width, thumb);
            using (var path = Draw.Round(rect, width / 2))
            using (var brush = new SolidBrush(Color.FromArgb(
                (int)((hover || dragging ? 92 : 50) * alpha), 255, 255, 255)))
                g.FillPath(brush, path);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Poke(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Poke(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            DragTo(e.Y);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) DragTo(e.Y);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
            Poke();
        }

        private void DragTo(int y)
        {
            int thumb = ThumbHeight();
            int travel = Math.Max(1, view - thumb);
            float ratio = (float)(y - thumb / 2) / travel;
            ratio = Math.Max(0f, Math.Min(1f, ratio));
            owner.SetOffset((int)(ratio * (content - view)));
        }

        private void Step(float dt)
        {
            if (IsDisposed) { Anim.Stop(ticker); ticker = null; return; }
            bool show = hover || dragging || Environment.TickCount - lastUse < 900;
            float target = show ? 1f : 0f;
            if (Math.Abs(alpha - target) < 0.02f)
            {
                alpha = target;
                Invalidate();
                Anim.Stop(ticker); ticker = null;
                return;
            }
            alpha += (target - alpha) * Math.Min(1f, dt * 9f);
            Invalidate();
        }
    }

    // Status line: dim dot when idle, softly pulsing white while running.
    internal sealed class StatusLine : Control
    {
        private bool active;
        private float pulse;
        private Action<float> ticker;

        internal StatusLine()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.Body;
            ForeColor = Theme.InkMuted;
        }

        internal bool Active
        {
            get { return active; }
            set
            {
                if (active == value) return;
                active = value;
                if (active) { if (ticker == null) { ticker = Step; Anim.Run(ticker); } }
                else
                {
                    pulse = 0f;
                    if (ticker != null) { Anim.Stop(ticker); ticker = null; }
                    Invalidate();
                }
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int d = Theme.S(6);
            int cy = Height / 2;
            int alpha = active ? (int)(130 + 110 * pulse) : 66;
            using (var brush = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                g.FillEllipse(brush, Theme.S(2), cy - d / 2, d, d);
            if (active)
            {
                int ring = d + Theme.S(6);
                using (var pen = new Pen(Color.FromArgb((int)(54 * (1f - pulse)), 255, 255, 255), 1f))
                    g.DrawEllipse(pen, Theme.S(2) - Theme.S(3), cy - ring / 2, ring, ring);
            }
            Draw.Text(g, Text, Font, active ? Theme.Ink : ForeColor,
                new Rectangle(Theme.S(16), 0, Math.Max(1, Width - Theme.S(16)), Height),
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private void Step(float dt)
        {
            if (IsDisposed) { Anim.Stop(ticker); ticker = null; return; }
            pulse = (float)((Math.Sin(Environment.TickCount / 380.0) + 1.0) / 2.0);
            Invalidate();
        }
    }
}
