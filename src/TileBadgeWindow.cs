using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MahjongAssistant
{
    internal sealed class TileBadgeWindow : Control
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
        private static readonly HashSet<IntPtr> Excluded = new HashSet<IntPtr>();
        private readonly bool primary;
        private readonly bool banner;
        private string label = "";

        internal TileBadgeWindow(bool primary, bool banner = false)
        {
            this.primary = primary;
            this.banner = banner;
            Visible = false;
            SetTopLevel(true);
            SetStyle(ControlStyles.Selectable, false);
            DoubleBuffered = true;
            BackColor = AssistantUi.Background;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var style = base.CreateParams;
                // Layered and transparent for mouse passthrough, tool window, no activation.
                style.Style = unchecked((int)0x80000000); // WS_POPUP
                style.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8;
                return style;
            }
        }

        internal static bool InFront(GameWindow game, IntPtr assistant)
        {
            IntPtr front = GetForegroundWindow();
            return game != null && (front == game.Handle || front == assistant);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetLayeredWindowAttributes(Handle, 0, 255, 2);
            if (SetWindowDisplayAffinity(Handle, 0x11)) lock (Excluded) Excluded.Add(Handle);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            lock (Excluded) Excluded.Remove(Handle);
            base.OnHandleDestroyed(e);
        }

        internal static bool ExcludedFromCapture(IntPtr handle)
        {
            lock (Excluded) return Excluded.Contains(handle);
        }

        internal void Place(Rectangle bounds, string text)
        {
            if (bounds.IsEmpty) { HideBadge(); return; }
            if (Bounds != bounds)
            {
                Bounds = bounds;
                using (var shape = new GraphicsPath())
                {
                    int h = banner ? Height : Height * 82 / 100, d = Math.Max(4, Math.Min(Width / 6, h / 2));
                    shape.AddArc(0, 0, d, d, 180, 90);
                    shape.AddArc(Width - d, 0, d, d, 270, 90);
                    shape.AddArc(Width - d, h - d, d, d, 0, 90);
                    if (!banner)
                    {
                        shape.AddLine(Width * .61f, h, Width * .5f, Height);
                        shape.AddLine(Width * .5f, Height, Width * .39f, h);
                    }
                    shape.AddArc(0, h - d, d, d, 90, 90);
                    shape.CloseFigure();
                    Region = new Region(shape);
                }
                Invalidate();
            }
            if (label != text) { label = text; Invalidate(); }
            // Form.Show can focus a newly created topmost form even when the
            // no-activate styles are set. Show it directly with SW_SHOWNOACTIVATE.
            if (!Displayed) ShowWindow(Handle, 4);
        }

        internal bool Displayed { get { return IsHandleCreated && IsWindowVisible(Handle); } }

        internal void HideBadge()
        {
            if (Displayed) ShowWindow(Handle, 0);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (banner)
            {
                AssistantUi.PaintSurface(e.Graphics, new RectangleF(.5f, .5f, Width - 1, Height - 1),
                    Height * .24f, AssistantUi.Decision, AssistantUi.Accent);
                using (var font = new Font("Microsoft YaHei UI", Height * .51f, FontStyle.Bold, GraphicsUnit.Pixel))
                    TextRenderer.DrawText(e.Graphics, label, font, ClientRectangle, AssistantUi.Accent,
                        TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                        | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                return;
            }
            DrawBadge(e.Graphics, ClientSize, primary, label);
        }

        internal static void DrawBadge(Graphics g, Size size, bool primary, string label)
        {
            int w = size.Width, h = size.Height * 82 / 100;
            Color fill = primary ? Color.FromArgb(255, 203, 70) : Color.FromArgb(28, 111, 206);
            Color ink = primary ? Color.FromArgb(57, 36, 3) : Color.White;
            Color edge = primary ? Color.FromArgb(255, 248, 191) : Color.FromArgb(135, 217, 255);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(fill))
                g.FillPolygon(brush, new[] { new PointF(w * .39f, h - 1), new PointF(w * .5f, size.Height), new PointF(w * .61f, h - 1) });
            AssistantUi.PaintSurface(g, new RectangleF(.5f, .5f, w - 1, h - 1), w * .08f, fill, edge);
            using (var font = new Font("Microsoft YaHei UI", h * (label.Length > 4 ? .55f : .63f), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(g, label, font, new Rectangle(0, 0, w, h), ink,
                    TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
        }
    }
}
