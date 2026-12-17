using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SnapLite
{
    sealed class EditorWindow : Form
    {
        enum Tool { Rectangle, Ellipse, Arrow, Pen, Highlight, Mosaic, Text }
        Bitmap image;
        readonly Stack<Bitmap> history = new Stack<Bitmap>();
        readonly Panel canvas;
        readonly ToolStrip bar;
        readonly ToolStripLabel info;
        Tool tool = Tool.Rectangle;
        Color color = Color.Red;
        bool drawing, busy;
        Point origin, current;
        readonly List<Point> points = new List<Point>();

        internal EditorWindow(Bitmap bitmap)
        {
            image = bitmap;
            Text = "轻截 · 编辑";
            StartPosition = FormStartPosition.CenterScreen;
            var work = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(work.Width-80,Math.Max(550,bitmap.Width)), Math.Min(work.Height-100,Math.Max(280,bitmap.Height+40)));
            MinimumSize = new Size(480,200);
            KeyPreview = true;
            bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow };
            AddTool("矩形",Tool.Rectangle); AddTool("椭圆",Tool.Ellipse); AddTool("箭头",Tool.Arrow);
            AddTool("画笔",Tool.Pen); AddTool("荧光",Tool.Highlight); AddTool("马赛克",Tool.Mosaic); AddTool("文字",Tool.Text);
            Add("颜色", () => { using(var dlg=new ColorDialog{Color=color}) if(dlg.ShowDialog(this)==DialogResult.OK) color=dlg.Color; });
            Add("撤销",Undo); bar.Items.Add(new ToolStripSeparator());
            Add("复制",Copy); Add("保存",Save); Add("贴图",Pin); Add("取字",Ocr); Add("取消",Close);
            info = new ToolStripLabel(); bar.Items.Add(info);
            canvas = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(32,34,38), Cursor=Cursors.Cross };
            Controls.Add(canvas); Controls.Add(bar);
            canvas.Paint += PaintCanvas;
            canvas.MouseDown += (s,e) =>
            {
                if(e.Button!=MouseButtons.Left || !ImageRect().Contains(e.Location)) return;
                origin=current=ImagePoint(e.Location); points.Clear(); points.Add(origin);
                if(tool==Tool.Text) { InsertText(); return; }
                drawing=true; canvas.Capture=true;
            };
            canvas.MouseMove += (s,e) =>
            {
                if(!drawing)return; current=ImagePoint(e.Location);
                if(tool==Tool.Pen || tool==Tool.Highlight)points.Add(current);
                canvas.Invalidate();
            };
            canvas.MouseUp += (s,e) =>
            {
                if(!drawing || e.Button!=MouseButtons.Left)return;
                current=ImagePoint(e.Location); points.Add(current);
                drawing=false; canvas.Capture=false;
                Snapshot(); using(var g=Graphics.FromImage(image)) DrawMark(g,false);
                canvas.Invalidate();
            };
            KeyDown += (s,e) =>
            {
                if(e.KeyCode==Keys.Escape)Close();
                else if(e.Control && e.KeyCode==Keys.C)Copy();
                else if(e.Control && e.KeyCode==Keys.S)Save();
                else if(e.Control && e.KeyCode==Keys.Z)Undo();
                else if(e.Control && e.KeyCode==Keys.T)Pin();
            };
        }

        sealed class BufferedPanel : Panel { public BufferedPanel(){DoubleBuffered=true;ResizeRedraw=true;} }
        void Add(string label,Action action){bar.Items.Add(new ToolStripButton(label,null,(s,e)=>action()));}
        void AddTool(string label,Tool t){Add(label,()=>{tool=t;info.Text=label;});}
        Rectangle ImageRect()
        {
            float scale=Math.Min((float)canvas.Width/image.Width,(float)canvas.Height/image.Height);
            int w=Math.Max(1,(int)(image.Width*scale)),h=Math.Max(1,(int)(image.Height*scale));
            return new Rectangle((canvas.Width-w)/2,(canvas.Height-h)/2,w,h);
        }
        Point ImagePoint(Point p)
        {
            var r=ImageRect();
            return new Point(Math.Max(0,Math.Min(image.Width-1,(int)((p.X-r.X)*(float)image.Width/r.Width))),
                Math.Max(0,Math.Min(image.Height-1,(int)((p.Y-r.Y)*(float)image.Height/r.Height))));
        }
        void PaintCanvas(object sender,PaintEventArgs e)
        {
            var r=ImageRect(); e.Graphics.DrawImage(image,r);
            if(!drawing)return;
            var save=e.Graphics.Save();
            e.Graphics.TranslateTransform(r.X,r.Y);
            e.Graphics.ScaleTransform((float)r.Width/image.Width,(float)r.Height/image.Height);
            DrawMark(e.Graphics,true);
            e.Graphics.Restore(save);
        }
        void Snapshot()
        {
            history.Push(new Bitmap(image));
            if(history.Count>12)
            {
                var a=history.ToArray();history.Clear();
                a[a.Length-1].Dispose();
                for(int i=a.Length-2;i>=0;i--)history.Push(a[i]);
            }
        }
        void Undo()
        {
            if(history.Count==0)return;
            image.Dispose();image=history.Pop();canvas.Invalidate();
        }
        void DrawMark(Graphics g,bool preview)
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var r=RegionSelector.GetRect(origin,current);
            using(var p=new Pen(color,3))
            {
                p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
                switch(tool)
                {
                    case Tool.Rectangle:g.DrawRectangle(p,r);break;
                    case Tool.Ellipse:if(r.Width>0&&r.Height>0)g.DrawEllipse(p,r);break;
                    case Tool.Arrow:
                        using(var arrow=new AdjustableArrowCap(5,6)) { p.CustomEndCap=arrow;g.DrawLine(p,origin,current); }break;
                    case Tool.Pen:
                    case Tool.Highlight:
                        if(tool==Tool.Highlight){p.Color=Color.FromArgb(95,Color.Yellow);p.Width=15;}
                        if(points.Count>1)g.DrawLines(p,points.ToArray());
                        break;
                    case Tool.Mosaic:
                        if(r.Width<1||r.Height<1)break;
                        if(preview){g.DrawRectangle(p,r);break;}
                        using(var patch=history.Peek().Clone(r,PixelFormat.Format32bppArgb))
                        using(var tiny=new Bitmap(Math.Max(1,r.Width/12),Math.Max(1,r.Height/12)))
                        {
                            using(var tg=Graphics.FromImage(tiny))tg.DrawImage(patch,0,0,tiny.Width,tiny.Height);
                            var old=g.InterpolationMode;g.InterpolationMode=InterpolationMode.NearestNeighbor;
                            g.DrawImage(tiny,r);g.InterpolationMode=old;
                        }break;
                }
            }
        }
        void InsertText()
        {
            using(var prompt=new Form{Text="添加文字",ClientSize=new Size(300,92),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog})
            {
                var input=new TextBox{Left=10,Top=10,Width=280};
                var ok=new Button{Text="确定",Left=210,Top=45,Width=80,DialogResult=DialogResult.OK};
                prompt.Controls.AddRange(new Control[]{input,ok});prompt.AcceptButton=ok;
                if(prompt.ShowDialog(this)==DialogResult.OK && input.Text.Length>0)
                {
                    Snapshot();using(var g=Graphics.FromImage(image))using(var brush=new SolidBrush(color))using(var font=new Font("Microsoft YaHei UI",18,GraphicsUnit.Pixel))
                    g.DrawString(input.Text,font,brush,origin);
                    canvas.Invalidate();
                }
            }
        }
        void Copy(){try{Clipboard.SetImage(image);Close();}catch(Exception ex){MessageBox.Show(this,ex.Message);}}
        void Save()
        {
            using(var dlg=new SaveFileDialog{Filter="PNG 图片|*.png",FileName="SnapLite-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".png",InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)})
                if(dlg.ShowDialog(this)==DialogResult.OK)try{image.Save(dlg.FileName,ImageFormat.Png);info.Text="已保存";}catch(Exception ex){MessageBox.Show(this,ex.Message);}
        }
        void Pin(){new PinWindow(new Bitmap(image)).Show();Close();}
        async void Ocr()
        {
            if(busy)return;busy=true;info.Text="识别中…";
            try
            {
                var copy = new Bitmap(image);
                string text=await Task.Run(()=>{
                    using(copy)
                    {
                        int ms;string err;var items=LocalOcr.RecognizeItems(copy,out ms,out err);
                        if(items==null)throw new InvalidOperationException(err);
                        return OcrTextLayout.JoinLines(items);
                    }
                });
                if(IsDisposed)return;
                if(text.Length==0){info.Text="未识别到文字";return;}
                Clipboard.SetText(text);info.Text="已复制文字";
            }
            catch(Exception ex){if(!IsDisposed)info.Text="识别失败："+ex.Message;Log.Write(ex.ToString());}
            finally{busy=false;}
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing){if(image!=null){image.Dispose();image=null;}foreach(var b in history)b.Dispose();history.Clear();}
        }
    }
}
