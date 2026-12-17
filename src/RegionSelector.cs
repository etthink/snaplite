using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SnapLite
{
    sealed class RegionSelector : Form
    {
        readonly Bitmap desktop;
        Point start, current;
        bool dragging;
        internal Rectangle Selection { get; private set; }

        internal RegionSelector(Bitmap image, Rectangle desktopBounds)
        {
            desktop = image;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            Bounds = desktopBounds;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            Cursor = Cursors.Cross;
            MouseDown += (s,e) =>
            {
                if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; return; }
                if (e.Button == MouseButtons.Left) { start = current = e.Location; dragging = true; Capture = true; Invalidate(); }
            };
            MouseMove += (s,e) => { current = e.Location; Invalidate(); };
            MouseUp += (s,e) =>
            {
                if (!dragging || e.Button != MouseButtons.Left) return;
                dragging = false; Capture = false;
                Selection = Rectangle.Intersect(new Rectangle(Point.Empty, desktop.Size), GetRect(start, e.Location));
                if (Selection.Width >= 3 && Selection.Height >= 3) DialogResult = DialogResult.OK;
                else Invalidate();
            };
            KeyDown += (s,e) =>
            {
                if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
                if (e.KeyCode == Keys.Enter) { Selection = new Rectangle(Point.Empty, desktop.Size); DialogResult = DialogResult.OK; }
            };
        }

        internal static Rectangle GetRect(Point a, Point b)
        {
            return Rectangle.FromLTRB(Math.Min(a.X,b.X), Math.Min(a.Y,b.Y), Math.Max(a.X,b.X), Math.Max(a.Y,b.Y));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.DrawImageUnscaled(desktop, 0, 0);
            using (var shade = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillRectangle(shade, ClientRectangle);
            if (dragging)
            {
                var rect = Rectangle.Intersect(GetRect(start,current), ClientRectangle);
                if (rect.Width > 0 && rect.Height > 0)
                {
                    g.DrawImage(desktop, rect, rect, GraphicsUnit.Pixel);
                    using (var pen = new Pen(Color.DodgerBlue, 2)) g.DrawRectangle(pen, rect);
                    string size = rect.Width + " × " + rect.Height;
                    TextRenderer.DrawText(g, size, Font, new Point(rect.X, Math.Max(0,rect.Y-20)), Color.White, Color.FromArgb(40,40,40));
                }
            }
            else TextRenderer.DrawText(g, "拖动选择区域 · Enter 全屏 · Esc 取消", Font, new Point(16,16), Color.White, Color.FromArgb(45,45,45));
            DrawMagnifier(g);
        }

        void DrawMagnifier(Graphics g)
        {
            if (!ClientRectangle.Contains(current) || current.X >= desktop.Width || current.Y >= desktop.Height) return;
            int x = Math.Min(Math.Max(0,current.X+24), Math.Max(0,Width-126));
            int y = Math.Min(Math.Max(0,current.Y+24), Math.Max(0,Height-144));
            var source = Rectangle.Intersect(new Rectangle(current.X-10,current.Y-10,21,21), new Rectangle(Point.Empty,desktop.Size));
            if (source.Width == 0 || source.Height == 0) return;
            var target = new Rectangle(x,y,126,126);
            var old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(desktop, target, source, GraphicsUnit.Pixel);
            g.InterpolationMode = old;
            g.DrawRectangle(Pens.White,target);
            int px = x + (current.X-source.X)*126/source.Width;
            int py = y + (current.Y-source.Y)*126/source.Height;
            g.DrawLine(Pens.DodgerBlue,px,y,px,y+126);
            g.DrawLine(Pens.DodgerBlue,x,py,x+126,py);
            var c = desktop.GetPixel(Math.Min(desktop.Width-1,current.X),Math.Min(desktop.Height-1,current.Y));
            TextRenderer.DrawText(g, c.R+","+c.G+","+c.B, Font, new Point(x,y+126), Color.White,Color.Black);
        }
    }
}
