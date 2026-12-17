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
        internal static readonly Color Ink=Color.FromArgb(78,84,94),Blue=Color.FromArgb(45,111,231);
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
            using(var p=new Pen(color,1.6f))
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
                    case "撤销":Poly(P(8,5),P(4,9),P(8,13));using(var path=new GraphicsPath()){path.StartFigure();path.AddBezier(4,9,12,9,20,6,20,14);path.AddBezier(20,14,20,19,16,20,12,20);g.DrawPath(p,path);}break;
                    case "取字":Poly(P(4,9),P(4,4),P(9,4));Poly(P(15,4),P(20,4),P(20,9));Poly(P(20,15),P(20,20),P(15,20));Poly(P(9,20),P(4,20),P(4,15));L(8,9,16,9);L(8,12,16,12);L(8,15,13,15);break;
                    case "贴图":Poly(P(13,3),P(21,11),P(18,13),P(15,13),P(13,18),P(6,11),P(11,9),P(11,6),P(13,3));L(9.5f,14.5f,4,20);break;
                    case "保存":Poly(P(5,4),P(16,4),P(20,8),P(20,20),P(4,20),P(4,4),P(5,4));g.DrawRectangle(p,8,4,7,6);g.DrawRectangle(p,8,14,8,6);break;
                    case "复制图片":g.DrawRectangle(p,8,8,12,12);Poly(P(16,8),P(16,4),P(4,4),P(4,16),P(8,16));break;
                    case "复制文字":g.DrawRectangle(p,6,4,12,16);L(9,8,15,8);L(9,12,15,12);L(9,16,13,16);break;
                    case "全部文字":Poly(P(4,8),P(4,4),P(8,4));Poly(P(16,4),P(20,4),P(20,8));Poly(P(20,16),P(20,20),P(16,20));Poly(P(8,20),P(4,20),P(4,16));L(8,9,16,9);L(8,12,16,12);L(8,15,16,15);break;
                    case "取消":L(6,6,18,18);L(18,6,6,18);break;
                    case "复制":Poly(P(4,12),P(9,17),P(20,6));break;
                }
            }
            return image;
        }
        internal sealed class MenuRenderer : ToolStripProfessionalRenderer
        {
            internal MenuRenderer():base(new MenuColors()){RoundedEdges=false;}
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {e.Graphics.Clear(Color.White);}
            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
            {using(var b=new SolidBrush(Color.White))e.Graphics.FillRectangle(b,e.AffectedBounds);}
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {using(var p=new Pen(Color.FromArgb(220,224,231)))e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);}
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if(!e.Item.Enabled||!e.Item.Selected)return;
                float d=e.ToolStrip.Tag is float f?f:1f;
                int inset=Px(2,d);
                using(var path=Round(new RectangleF(inset,inset,e.Item.Width-2*inset,e.Item.Height-2*inset),5*d))
                using(var b=new SolidBrush(Color.FromArgb(232,240,253)))
                {var old=e.Graphics.SmoothingMode;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.FillPath(b,path);e.Graphics.SmoothingMode=old;}
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor=!e.Item.Enabled?Color.FromArgb(165,170,179):e.Item.Selected?Blue:Ink;
                base.OnRenderItemText(e);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                float d=e.ToolStrip.Tag is float f?f:1f;
                using(var pen=new Pen(Color.FromArgb(229,232,237)))
                    e.Graphics.DrawLine(pen,Px(10,d),e.Item.Height/2,e.Item.Width-Px(10,d),e.Item.Height/2);
            }
            sealed class MenuColors:ProfessionalColorTable
            {
                public override Color ToolStripDropDownBackground=>Color.White;
                public override Color ImageMarginGradientBegin=>Color.White;
                public override Color ImageMarginGradientMiddle=>Color.White;
                public override Color ImageMarginGradientEnd=>Color.White;
                public override Color MenuBorder=>Color.FromArgb(220,224,231);
            }
        }
        internal sealed class Renderer : ToolStripRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {float scale=e.ToolStrip.Tag is float f?f:1f;e.Graphics.Clear(Color.White);Panel(e.Graphics,new Rectangle(Point.Empty,e.ToolStrip.Size),Color.White,1.4f*scale); }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){}
            protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
            {
                var b=e.Item as ToolStripButton;if(b==null||(!b.Selected&&!b.Checked&&!b.Pressed))return;
                float scale=e.ToolStrip.Tag is float f?f:1f;int inset=Px(2,scale);
                using(var path=Round(new RectangleF(inset,inset,b.Width-inset*2,b.Height-inset*2),5*scale))
                using(var brush=new SolidBrush(b.Checked||b.Pressed?Color.FromArgb(229,239,255):Color.FromArgb(242,244,248)))
                {e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.FillPath(brush,path);}
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {float scale=e.ToolStrip.Tag is float f?f:1f;int inset=Px(7,scale);using(var pen=new Pen(Color.FromArgb(226,230,236)))e.Graphics.DrawLine(pen,e.Item.Width/2,inset,e.Item.Width/2,e.Item.Height-inset); }
        }
    }
}
