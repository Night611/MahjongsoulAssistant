using System;
using System.Drawing;
using System.Windows.Forms;

namespace MahjongAssistant
{
    internal sealed class BoardPicker : Form
    {
        private readonly Preview preview;
        internal RectangleF Calibration { get { return preview.Selection; } }

        internal BoardPicker(Bitmap bitmap)
        {
            Text = "校准牌桌";
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9);
            BackColor = Color.FromArgb(17, 24, 30);
            ForeColor = Color.WhiteSmoke;
            ClientSize = new Size(900, 620);
            MinimumSize = new Size(575, 410);
            AutoScaleMode = AutoScaleMode.Dpi;

            preview = new Preview(bitmap);
            Controls.Add(preview);
            var controls = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft };
            var accept = new Button { Text = "使用此范围", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
            var reset = new Button { Text = "居中", AutoSize = true };
            reset.Click += (_, __) => preview.Reset();
            controls.Controls.Add(accept);
            controls.Controls.Add(cancel);
            controls.Controls.Add(reset);
            Controls.Add(controls);
            Controls.Add(new Label
            {
                Dock = DockStyle.Top,
                Height = 34,
                Padding = new Padding(10, 0, 10, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "拖出中间的 16:9 牌桌范围。从左上角的游戏边缘拖到右下角。"
            });
            AcceptButton = accept;
            CancelButton = cancel;
        }

        private sealed class Preview : Panel
        {
            private readonly Bitmap bitmap;
            private PointF? start;
            private RectangleF beforeDrag;
            internal RectangleF Selection { get; private set; }

            internal Preview(Bitmap bitmap)
            {
                this.bitmap = bitmap;
                Dock = DockStyle.Fill;
                DoubleBuffered = true;
                ResizeRedraw = true;
                Cursor = Cursors.Cross;
                Reset();
            }

            internal void Reset()
            {
                Rectangle centered = BoardVision.FitBoard(new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                Selection = new RectangleF((float)centered.X / bitmap.Width, (float)centered.Y / bitmap.Height,
                    (float)centered.Width / bitmap.Width, (float)centered.Height / bitmap.Height);
                Invalidate();
            }

            private RectangleF ImageBounds()
            {
                float scale = Math.Min((float)ClientSize.Width / bitmap.Width, (float)ClientSize.Height / bitmap.Height);
                float width = bitmap.Width * scale;
                float height = bitmap.Height * scale;
                return new RectangleF((ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                RectangleF frame = ImageBounds();
                e.Graphics.DrawImage(bitmap, frame);
                RectangleF selected = new RectangleF(frame.X + Selection.X * frame.Width, frame.Y + Selection.Y * frame.Height,
                    Selection.Width * frame.Width, Selection.Height * frame.Height);
                using (var mask = new Region(frame))
                using (var shade = new SolidBrush(Color.FromArgb(116, 12, 18, 24)))
                using (var outline = new Pen(Color.FromArgb(133, 225, 189), 2))
                {
                    mask.Exclude(selected);
                    e.Graphics.FillRegion(shade, mask);
                    e.Graphics.DrawRectangle(outline, selected.X, selected.Y, selected.Width, selected.Height);
                }
            }

            private PointF Fraction(Point location)
            {
                RectangleF frame = ImageBounds();
                return new PointF(Bounded((location.X - frame.X) / Math.Max(1, frame.Width)),
                    Bounded((location.Y - frame.Y) / Math.Max(1, frame.Height)));
            }

            private static float Bounded(float value) { return Math.Max(0, Math.Min(1, value)); }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                beforeDrag = Selection;
                start = Fraction(e.Location);
                Capture = true;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (!start.HasValue) return;
                PointF end = Fraction(e.Location);
                PointF origin = start.Value;
                Selection = RectangleF.FromLTRB(Math.Min(origin.X, end.X), Math.Min(origin.Y, end.Y),
                    Math.Max(origin.X, end.X), Math.Max(origin.Y, end.Y));
                Invalidate();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (!start.HasValue || e.Button != MouseButtons.Left) return;
                OnMouseMove(e);
                if (Selection.Width * bitmap.Width < 530 || Selection.Height * bitmap.Height < 300)
                    Selection = beforeDrag;
                start = null;
                Capture = false;
                Invalidate();
            }
        }
    }
}
