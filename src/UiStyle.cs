using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnapLite
{
    internal static class UiStyle
    {
        [StructLayout(LayoutKind.Sequential)] struct Pt{public int X,Y;}
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Pt p,uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
        internal static float Scale(Point point)
        {
            try{uint x,y;if(GetDpiForMonitor(MonitorFromPoint(new Pt{X=point.X,Y=point.Y},2),0,out x,out y)==0&&x>=96)return x/96f;}catch{}
            return 1f;
        }
        internal static int Px(float n,float scale)=>Math.Max(1,(int)Math.Round(n*scale));
        internal static readonly Color Ink=Color.FromArgb(55,61,70),Blue=Color.FromArgb(50,112,229);
        internal static GraphicsPath Round(RectangleF r,float radius)
        {
            var path=new GraphicsPath();float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
            if(d<=1){path.AddRectangle(r);return path;}
            path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
        }
        internal static void Panel(Graphics g,Rectangle r,Color color,float scale)
        {
            var old=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var path=Round(new RectangleF(r.X+.5f,r.Y+.5f,r.Width-1,r.Height-1),5*scale))
            using(var brush=new SolidBrush(color))
            using(var pen=new Pen(Color.FromArgb(207,213,222),1))
            {g.FillPath(brush,path);g.DrawPath(pen,path);}
            g.SmoothingMode=old;
        }
        internal static Bitmap Icon(string id,int size,Color color)
        {
            var image=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(image))
            using(var p=new Pen(color,1.65f))
            using(var brush=new SolidBrush(color))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.ScaleTransform(size/24f,size/24f);p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
                void L(float x,float y,float x2,float y2)=>g.DrawLine(p,x,y,x2,y2);
                void Poly(params PointF[] pts)=>g.DrawLines(p,pts);
                PointF P(float x,float y)=>new PointF(x,y);
                switch(id)
                {
                    case "选区": Poly(P(4,9),P(4,4),P(9,4));Poly(P(15,4),P(20,4),P(20,9));Poly(P(20,15),P(20,20),P(15,20));Poly(P(9,20),P(4,20),P(4,15));break;
                    case "矩形":g.DrawRectangle(p,4,5,16,14);break;
                    case "椭圆":g.DrawEllipse(p,4,5,16,14);break;
                    case "箭头": L(5,19,19,5);Poly(P(11,5),P(19,5),P(19,13));break;
                    case "画笔":Poly(P(5,16),P(16,5),P(20,9),P(9,20),P(4,20),P(5,16));L(13,8,17,12);break;
                    case "荧光笔":Poly(P(5,13),P(15,3),P(21,9),P(11,19),P(7,19),P(5,13));L(5,19,3,21);L(3,21,12,21);break;
                    case "马赛克":for(int y=0;y<3;y++)for(int x=0;x<3;x++){if((x+y)%2==0)g.FillRectangle(brush,4+x*5.5f,4+y*5.5f,4.5f,4.5f);else g.DrawRectangle(p,4+x*5.5f,4+y*5.5f,4.5f,4.5f);}break;
                    case "文字":L(5,5,19,5);L(12,5,12,19);L(8,19,16,19);break;
                    case "颜色":g.FillEllipse(brush,5,5,14,14);using(var q=new Pen(Color.FromArgb(130,135,145),.7f))g.DrawEllipse(q,4.5f,4.5f,15,15);break;
                    case "撤销":Poly(P(8,6),P(4,10),P(8,14));g.DrawArc(p,4,9,15,12,270,180);break;
                    case "取字":Poly(P(4,9),P(4,4),P(9,4));Poly(P(15,4),P(20,4),P(20,9));Poly(P(20,15),P(20,20),P(15,20));Poly(P(9,20),P(4,20),P(4,15));L(8,9,16,9);L(8,12,16,12);L(8,15,13,15);break;
                    case "贴图":Poly(P(12,4),P(20,12),P(16,13),P(14,18),P(6,10),P(11,8),P(12,4));L(10,14,4,20);break;
                    case "保存":Poly(P(5,4),P(16,4),P(20,8),P(20,20),P(4,20),P(4,4),P(5,4));g.DrawRectangle(p,8,4,7,6);g.DrawRectangle(p,8,14,8,6);break;
                    case "取消":L(6,6,18,18);L(18,6,6,18);break;
                    case "复制":Poly(P(4,12),P(9,17),P(20,6));break;
                }
            }
            return image;
        }
        internal sealed class Renderer : ToolStripRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {e.Graphics.Clear(Color.White);Panel(e.Graphics,new Rectangle(Point.Empty,e.ToolStrip.Size),Color.White,1);}
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){}
            protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
            {
                var b=e.Item as ToolStripButton;if(b==null||(!b.Selected&&!b.Checked&&!b.Pressed))return;
                using(var path=Round(new RectangleF(1,1,b.Width-2,b.Height-2),4))
                using(var brush=new SolidBrush(b.Checked||b.Pressed?Color.FromArgb(222,234,254):Color.FromArgb(239,242,247)))
                {e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.FillPath(brush,path);}
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {using(var pen=new Pen(Color.FromArgb(222,226,233)))e.Graphics.DrawLine(pen,e.Item.Width/2,6,e.Item.Width/2,e.Item.Height-6);}
        }
    }
}
