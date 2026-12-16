using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MahjongAssistant
{
    internal static class AssistantUi
    {
        internal static readonly Color Background = Color.FromArgb(17, 23, 31);
        internal static readonly Color Surface = Color.FromArgb(26, 35, 45);
        internal static readonly Color Field = Color.FromArgb(20, 30, 38);
        internal static readonly Color Decision = Color.FromArgb(25, 40, 47);
        internal static readonly Color Line = Color.FromArgb(48, 65, 76);
        internal static readonly Color Text = Color.FromArgb(239, 245, 247);
        internal static readonly Color Muted = Color.FromArgb(165, 185, 196);
        internal static readonly Color Accent = Color.FromArgb(132, 224, 195);
        internal static readonly Color Selection = Color.FromArgb(39, 66, 71);
        internal static readonly Color Warning = Color.FromArgb(252, 196, 132);
        internal const TextFormatFlags FieldText = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
            | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr window, string subAppName, string subIdList);

        internal static void SetCaption(IntPtr window)
        {
            int dark = 1;
            DwmSetWindowAttribute(window, 20, ref dark, sizeof(int));
            int border = ColorTranslator.ToWin32(Line);
            int caption = ColorTranslator.ToWin32(Background);
            int text = ColorTranslator.ToWin32(Text);
            DwmSetWindowAttribute(window, 34, ref border, sizeof(int));
            DwmSetWindowAttribute(window, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(window, 36, ref text, sizeof(int));
        }

        internal static void SetScrollTheme(Control control)
        {
            control.HandleCreated += (_, __) => SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
            if (control.IsHandleCreated) SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
        }

        internal static void PaintSurface(Graphics graphics, RectangleF bounds, float radius, Color fill, Color border)
        {
            if (bounds.Width <= radius * 2 || bounds.Height <= radius * 2) return;
            float diameter = radius * 2;
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(border))
            {
                path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
                path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
                path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
                path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
                SmoothingMode saved = graphics.SmoothingMode;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.FillPath(brush, path);
                graphics.DrawPath(pen, path);
                graphics.SmoothingMode = saved;
            }
        }
    }

    internal sealed class AssistantCard : Panel
    {
        private readonly Color fill;

        internal AssistantCard(Color fill)
        {
            this.fill = fill;
            BackColor = AssistantUi.Background;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            AssistantUi.PaintSurface(e.Graphics, new Rectangle(0, 0, Width - 1, Height - 1), 11,
                fill, AssistantUi.Line);
        }
    }

    internal sealed class AssistantButton : Button
    {
        internal bool Primary { get; set; }
        private bool hovered;

        internal AssistantButton()
        {
            FlatStyle = FlatStyle.Flat;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color fill = Primary && Enabled ? (hovered ? Color.FromArgb(164, 237, 214) : AssistantUi.Accent)
                : hovered && Enabled ? AssistantUi.Selection : AssistantUi.Surface;
            Color ink = Primary && Enabled ? AssistantUi.Background : Enabled ? AssistantUi.Text : AssistantUi.Muted;
            Color border = Primary ? fill : AssistantUi.Line;
            if (Focused && ShowFocusCues) border = Primary ? AssistantUi.Background : AssistantUi.Accent;
            AssistantUi.PaintSurface(e.Graphics, new Rectangle(0, 0, Width - 1, Height - 1), 6, fill, border);
            if (Capture && hovered && MouseButtons == MouseButtons.Left)
                AssistantUi.PaintSurface(e.Graphics, new Rectangle(1, 1, Width - 3, Height - 3), 5,
                    Color.FromArgb(35, Color.Black), Color.Transparent);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ink,
                AssistantUi.FieldText | TextFormatFlags.HorizontalCenter);
        }
    }

    internal sealed class AssistantPicker : ComboBox
    {
        internal Func<int, string> SelectedCaption { get; set; }
        internal Func<int, Color> SelectedColor { get; set; }

        internal AssistantPicker()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            ItemHeight = 23;
            BackColor = AssistantUi.Surface;
            ForeColor = AssistantUi.Text;
            Dock = DockStyle.Fill;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var brush = new SolidBrush(selected ? AssistantUi.Selection : AssistantUi.Surface))
                e.Graphics.FillRectangle(brush, e.Bounds);
            if (e.Index >= 0 && e.Index < Items.Count)
                TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, Rectangle.Inflate(e.Bounds, -8, 0),
                    AssistantUi.Text, AssistantUi.FieldText);
            e.DrawFocusRectangle();
            base.OnDrawItem(e);
        }

        protected override void OnDropDown(EventArgs e) { base.OnDropDown(e); Invalidate(); }
        protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            int height = Math.Max(23, Font.Height + 4);
            if (ItemHeight != height) ItemHeight = height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            graphics.Clear(Parent == null ? AssistantUi.Background : Parent.BackColor);
            AssistantUi.PaintSurface(graphics, new Rectangle(0, 0, Width - 1, Height - 1), 6, AssistantUi.Surface,
                Focused || DroppedDown ? AssistantUi.Accent : AssistantUi.Line);
            int inset = Math.Max(7, Height / 4);
            int arrowX = Width - inset - 3;
            string caption = SelectedIndex < 0 ? "" : SelectedCaption == null ? GetItemText(SelectedItem) : SelectedCaption(SelectedIndex);
            Color ink = SelectedColor == null ? ForeColor : SelectedColor(SelectedIndex);
            TextRenderer.DrawText(graphics, caption, Font, new Rectangle(inset, 0, Math.Max(0, arrowX - inset - 7), Height),
                ink, AssistantUi.FieldText);
            float y = Height / 2f;
            using (var pen = new Pen(AssistantUi.Muted, 1.4f))
                graphics.DrawLines(pen, new[] { new PointF(arrowX - 4, y - 2), new PointF(arrowX, y + 2), new PointF(arrowX + 4, y - 2) });
        }
    }

    internal sealed class RecommendationTile : Control
    {
        private int shownFace = -1;

        internal RecommendationTile()
        {
            TabStop = false;
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        internal void SetFace(int? face)
        {
            int next = face ?? -1;
            if (shownFace == next) return;
            shownFace = next;
            AccessibleName = next < 0 ? "" : Tiles.Name(next);
            Visible = next >= 0;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (shownFace < 0) return;
            int height = Height - 7;
            int width = Math.Min(Width - 4, (int)(height * .87));
            int x = (Width - width) / 2;
            var face = new Rectangle(x, 1, width, height);
            AssistantUi.PaintSurface(e.Graphics, new Rectangle(x, 4, width, height + 1), 6,
                Color.FromArgb(86, 137, 117), Color.FromArgb(101, 165, 142));
            AssistantUi.PaintSurface(e.Graphics, face, 6, Color.FromArgb(243, 245, 234), Color.FromArgb(196, 211, 201));

            int kind = Tiles.Kind(shownFace);
            string name = Tiles.Name(kind);
            bool red = shownFace >= Tiles.Kinds || kind == 33;
            Color ink = red ? Color.FromArgb(156, 39, 49) : kind / 9 == 2 || kind == 32
                ? Color.FromArgb(38, 109, 87) : Color.FromArgb(31, 64, 75);
            if (kind >= 27)
            {
                PaintGlyph(e.Graphics, face, kind == 27 ? "東" : kind == 32 ? "發" : name, ink, height * .60f);
                return;
            }

            var upper = new Rectangle(x, 2, width, (int)(height * .57f));
            var lower = new Rectangle(x, upper.Bottom - 1, width, height - upper.Height - 2);
            PaintGlyph(e.Graphics, upper, name.Substring(0, 1), ink, height * .42f);
            string suit = kind < 9 ? "萬" : name.Substring(1);
            PaintGlyph(e.Graphics, lower, suit, kind < 9 ? Color.FromArgb(156, 39, 49) : ink, height * .32f);
        }

        private static void PaintGlyph(Graphics graphics, Rectangle bounds, string glyph, Color ink, float pixels)
        {
            using (var font = new Font("Microsoft YaHei UI", Math.Max(1, pixels), FontStyle.Bold, GraphicsUnit.Pixel))
                TextRenderer.DrawText(graphics, glyph, font, bounds, ink, AssistantUi.FieldText | TextFormatFlags.HorizontalCenter);
        }
    }
}
