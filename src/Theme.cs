// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Lifium
{
    // Implemented by the main window so glass surfaces can sample the painted
    // backdrop behind them (WinForms has no real backdrop blur).
    internal interface IBackdropHost
    {
        Bitmap BackdropImage { get; }
    }

    // Every colour, radius, blur value, spacing value and duration lives here.
    internal static class Theme
    {
        // ── Scale ───────────────────────────────────────────────────────────
        // 1.0 at 96 DPI, 1.25 at 120 DPI. All pixel values go through S().
        internal static float Scale = 1f;
        internal static int S(int value) { return (int)Math.Round(value * Scale); }
        internal static float SF(float value) { return value * Scale; }

        // ── Palette: black, charcoal, white. Nothing else. ─────────────────
        internal static readonly Color Base = Color.FromArgb(5, 5, 6);
        internal static readonly Color BaseLift = Color.FromArgb(9, 9, 11);
        internal static readonly Color CardDeep = Color.FromArgb(11, 11, 13);
        internal static readonly Color RowTop = Color.FromArgb(23, 23, 26);
        internal static readonly Color RowBottom = Color.FromArgb(17, 17, 19);
        internal static readonly Color Field = Color.FromArgb(9, 9, 11);
        internal static readonly Color Ink = Color.FromArgb(245, 245, 247);
        internal static readonly Color InkSoft = Color.FromArgb(188, 188, 196);
        internal static readonly Color InkMuted = Color.FromArgb(138, 138, 148);
        internal static readonly Color InkDim = Color.FromArgb(94, 94, 103);
        internal static readonly Color White = Color.FromArgb(255, 255, 255);

        // ── Glass values ────────────────────────────────────────────────────
        internal const int GlassFill = 11;      // white alpha over the backdrop, ~4%
        internal const int GlassFillHover = 17;
        internal const int BorderHigh = 92;     // top-left edge light, ~36%
        internal const int BorderLow = 8;       // bottom-right, almost invisible
        internal const int BorderSoft = 34;
        internal const int Highlight = 26;      // inner 1px top highlight

        // ── Radii ───────────────────────────────────────────────────────────
        internal static int RadiusPanel { get { return S(18); } }
        internal static int RadiusRow { get { return S(13); } }
        internal static int RadiusField { get { return S(12); } }
        internal static int RadiusButton { get { return S(11); } }

        // ── Spacing (8px grid) ─────────────────────────────────────────────
        internal static int Pad { get { return S(20); } }
        internal static int CardPad { get { return S(16); } }
        internal static int Gap { get { return S(8); } }
        internal static int RowHeight { get { return S(48); } }
        internal static int RowGap { get { return S(8); } }

        // ── Motion, in milliseconds ────────────────────────────────────────
        internal const int HoverMs = 150;
        internal const int SlideMs = 220;
        internal const int AddMs = 180;

        // ── Type: three sizes, two weights ─────────────────────────────────
        internal static readonly Font Display = MakeFont(21f, FontStyle.Bold);
        internal static readonly Font Body = MakeFont(10f, FontStyle.Regular);
        internal static readonly Font BodyStrong = MakeFont(10f, FontStyle.Bold);
        internal static readonly Font Micro = MakeFont(8f, FontStyle.Bold);
        internal static readonly Font Mono = MakeMono(10f);
        internal static readonly Font MonoSmall = MakeMono(8.5f);

        private static Font MakeFont(float size, FontStyle style)
        {
            string[] names = { "Segoe UI Variable Text", "Segoe UI", "Tahoma" };
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    var font = new Font(names[i], size, style);
                    if (string.Equals(font.Name, names[i], StringComparison.OrdinalIgnoreCase)) return font;
                    font.Dispose();
                }
                catch (ArgumentException) { }
            }
            return new Font(FontFamily.GenericSansSerif, size, style);
        }

        private static Font MakeMono(float size)
        {
            try { return new Font("Consolas", size); }
            catch (ArgumentException) { return new Font(FontFamily.GenericMonospace, size); }
        }
    }

    // Shared drawing helpers: rounded glass, tracked type, thin line icons.
    internal static class Draw
    {
        internal static GraphicsPath Round(Rectangle r, int radius)
        {
            return Round(new RectangleF(r.X, r.Y, r.Width, r.Height), radius);
        }

        internal static GraphicsPath Round(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 1f) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        internal static Color Alpha(Color color, float factor)
        {
            int a = (int)Math.Round(color.A * Math.Max(0f, Math.Min(1f, factor)));
            return Color.FromArgb(a, color.R, color.G, color.B);
        }

        // Glass fill plus a diagonal edge light: bright at top-left, gone at
        // bottom-right. This is the single look used by cards, rows and pills.
        internal static void Glass(Graphics g, Rectangle bounds, int radius, Color top, Color bottom, int edgeTop, int edgeBottom)
        {
            if (bounds.Width < 3 || bounds.Height < 3) return;
            using (var path = Round(bounds, radius))
            {
                using (var fill = new LinearGradientBrush(
                    new Rectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height + 1), top, bottom, 90f))
                {
                    g.FillPath(fill, path);
                }
                var edgeRect = new Rectangle(bounds.X, bounds.Y, Math.Max(2, bounds.Width), Math.Max(2, bounds.Height));
                using (var edge = new LinearGradientBrush(edgeRect,
                    Color.FromArgb(edgeTop, 255, 255, 255),
                    Color.FromArgb(edgeBottom, 255, 255, 255), 55f))
                using (var pen = new Pen(edge, 1f))
                {
                    g.DrawPath(pen, path);
                }
            }
        }

        internal static void TopHighlight(Graphics g, Rectangle bounds, int radius, int alpha)
        {
            if (bounds.Width <= radius * 2 + 2) return;
            using (var pen = new Pen(Color.FromArgb(alpha, 255, 255, 255), 1f))
                g.DrawLine(pen, bounds.X + radius, bounds.Y + 1, bounds.Right - radius, bounds.Y + 1);
        }

        internal static void Text(Graphics g, string value, Font font, Color color, Rectangle bounds, TextFormatFlags flags)
        {
            TextRenderer.DrawText(g, value ?? string.Empty, font, bounds, color,
                flags | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        // Wide letter spacing, drawn character by character because GDI+ has no
        // tracking option. Used for the wordmark and section captions.
        internal static void Tracked(Graphics g, string value, Font font, Color color, Rectangle bounds, int tracking, ContentAlignment align)
        {
            if (string.IsNullOrEmpty(value)) return;
            int count = value.Length;
            var widths = new int[count];
            int total = 0, height = 0;
            for (int i = 0; i < count; i++)
            {
                Size size = TextRenderer.MeasureText(g, value[i].ToString(), font,
                    new Size(1000, 1000), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                widths[i] = size.Width;
                total += size.Width;
                if (size.Height > height) height = size.Height;
            }
            total += tracking * (count - 1);

            int x = bounds.X;
            if (align == ContentAlignment.TopCenter || align == ContentAlignment.MiddleCenter || align == ContentAlignment.BottomCenter)
                x = bounds.X + (bounds.Width - total) / 2;
            else if (align == ContentAlignment.TopRight || align == ContentAlignment.MiddleRight || align == ContentAlignment.BottomRight)
                x = bounds.Right - total;
            int y = bounds.Y + (bounds.Height - height) / 2;

            for (int i = 0; i < count; i++)
            {
                TextRenderer.DrawText(g, value[i].ToString(), font, new Point(x, y), color,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                x += widths[i] + tracking;
            }
        }

        // Soft monochrome halo, used only by the Start button.
        internal static void Glow(Graphics g, Rectangle bounds, int radius, int alpha, int spread)
        {
            for (int i = spread; i >= 1; i--)
            {
                var rect = Rectangle.Inflate(bounds, i, i);
                int a = Math.Max(0, alpha / (i + 1));
                using (var path = Round(rect, radius + i))
                using (var pen = new Pen(Color.FromArgb(a, 255, 255, 255), Theme.SF(2f)))
                    g.DrawPath(pen, path);
            }
        }
    }

    // One 15 ms timer drives every hover, slide and pulse animation.
    internal static class Anim
    {
        private static readonly Timer timer = new Timer { Interval = 15 };
        private static readonly List<Action<float>> ticks = new List<Action<float>>();
        private static readonly Stopwatch clock = Stopwatch.StartNew();
        private static double last = clock.Elapsed.TotalSeconds;

        static Anim()
        {
            timer.Tick += delegate
            {
                double now = clock.Elapsed.TotalSeconds;
                float dt = (float)Math.Min(0.05, Math.Max(0.001, now - last));
                last = now;
                Action<float>[] copy = ticks.ToArray();
                for (int i = 0; i < copy.Length; i++)
                {
                    try { copy[i](dt); }
                    catch { }
                }
            };
        }

        internal static void Run(Action<float> tick)
        {
            if (tick == null) return;
            if (!ticks.Contains(tick)) ticks.Add(tick);
            if (!timer.Enabled) { last = clock.Elapsed.TotalSeconds; timer.Start(); }
        }

        internal static void Stop(Action<float> tick)
        {
            if (tick == null) return;
            ticks.Remove(tick);
            if (ticks.Count == 0) timer.Stop();
        }
    }
}
