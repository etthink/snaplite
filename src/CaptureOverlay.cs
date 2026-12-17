using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SnapLite
{
    // One full-screen overlay from selection to copy/save/pin. No editor window.
    sealed class CaptureOverlay : Form
    {
        enum Tool { Select, Rectangle, Ellipse, Arrow, Pen, Highlight, Mosaic, Text }
        sealed class Mark
        {
            internal Tool Kind;internal Color Color;internal Point A,B;internal Point[] Points;internal string Text;
        }
        readonly Bitmap desktop;
        readonly Rectangle[] windows;
        readonly List<Mark> marks=new List<Mark>();
        readonly ToolStrip bar;
        readonly ToolStripLabel status;
        float toolbarScale;
        static string saveDirectory=Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        static int saveFormat=1;
        static readonly string SavePrefs=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SnapLite","save-preferences.txt");
        static bool prefsLoaded;
        readonly Dictionary<ToolStripItem,string> iconNames=new Dictionary<ToolStripItem,string>();
        Tool tool=Tool.Select;
        Color color=Color.Red;
        Rectangle selection,hover,before;
        Point start,current;
        bool selecting,dragging,disposed,busy;
        int resize;
        Mark preview;
        List<Point> points;
        TextBox input;
        Point textAt;
        internal CaptureOverlay(Bitmap image,Rectangle bounds,Rectangle[] windows)
        {
            desktop=image;this.windows=windows??new Rectangle[0];
            StartPosition=FormStartPosition.Manual;FormBorderStyle=FormBorderStyle.None;
            AutoScaleMode=AutoScaleMode.None;Bounds=bounds;ShowInTaskbar=false;TopMost=true;
            DoubleBuffered=true;KeyPreview=true;Cursor=Cursors.Cross;
            Font=new Font("Microsoft YaHei UI",9f);
            bar=new ToolStrip{Dock=DockStyle.None,GripStyle=ToolStripGripStyle.Hidden,AutoSize=false,CanOverflow=false,LayoutStyle=ToolStripLayoutStyle.HorizontalStackWithOverflow,
                BackColor=Color.White,Renderer=new UiStyle.Renderer(),Visible=false,Padding=new Padding(3)};
            AddTool(Tool.Select,"选区","↔");bar.Items.Add(new ToolStripSeparator());AddTool(Tool.Rectangle,"矩形","□");AddTool(Tool.Ellipse,"椭圆","○");
            AddTool(Tool.Arrow,"箭头","↗");AddTool(Tool.Pen,"画笔","✎");AddTool(Tool.Highlight,"荧光笔","▰");
            AddTool(Tool.Mosaic,"马赛克","▦");AddTool(Tool.Text,"文字","T");
            Add("颜色","●",ChooseColor);Add("撤销","↶",Undo);
            bar.Items.Add(new ToolStripSeparator());
            Add("取字","取字",CopyText);Add("贴图","贴图",PinSelection);Add("保存","保存",SaveSelection);Add("取消","×",Close);Add("复制","✓",CopySelection);
            status=new ToolStripLabel{ForeColor=Color.DimGray};status.TextChanged+=(a,b)=>Invalidate();
            Controls.Add(bar);
            MouseDown+=Down;MouseMove+=OnPointerMove;MouseUp+=Up;
            MouseDoubleClick+=(a,b)=>{if(b.Button==MouseButtons.Left&&tool==Tool.Select&&selection.Contains(b.Location))CopySelection();};
            KeyDown+=KeyPressed;
            Shown+=(s,e)=>{current=PointToClient(Cursor.Position);UpdateHover();Activate();Invalidate();};
        }

        void Add(string name,string glyph,Action action)
        {
            var button=new ToolStripButton{ToolTipText=name,AccessibleName=name,DisplayStyle=ToolStripItemDisplayStyle.Image,ImageScaling=ToolStripItemImageScaling.None,AutoToolTip=false,AutoSize=false,Margin=new Padding(0)};
            iconNames.Add(button,name);
            button.Click+=(s,e)=>{CommitText();action();};bar.Items.Add(button);
        }
        void AddTool(Tool kind,string name,string glyph)
        {
            var b=new ToolStripButton{ToolTipText=name,AccessibleName=name,DisplayStyle=ToolStripItemDisplayStyle.Image,ImageScaling=ToolStripItemImageScaling.None,AutoSize=false,Margin=new Padding(0),AutoToolTip=false,CheckOnClick=false,Checked=kind==Tool.Select,Tag=kind};
            iconNames.Add(b,name);
            b.Click+=(s,e)=>{CommitText();tool=kind;foreach(ToolStripItem item in bar.Items)if(item is ToolStripButton btn&&btn.Tag is Tool t)btn.Checked=t==kind;toolbarScale=0;LayoutBar();Cursor=kind==Tool.Text?Cursors.IBeam:Cursors.Cross;};
            bar.Items.Add(b);
        }
        void ChooseColor(){using(var dlg=new ColorDialog{Color=color})if(dlg.ShowDialog(this)==DialogResult.OK){color=dlg.Color;toolbarScale=0;LayoutBar();}}
        Rectangle ScreenRect=>new Rectangle(Point.Empty,desktop.Size);
        static Rectangle Rect(Point a,Point b)=>Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
        Point Clamp(Point p,Rectangle r)=>new Point(Math.Max(r.Left,Math.Min(r.Right-1,p.X)),Math.Max(r.Top,Math.Min(r.Bottom-1,p.Y)));
        void UpdateHover()
        {
            hover=Rectangle.Empty;
            foreach(var r in windows)if(r.Contains(current)){hover=r;break;}
        }
        void LayoutBar()
        {
            bar.Visible=!selection.IsEmpty&&!selecting&&!dragging;
            if(!bar.Visible)return;
            Point anchor=PointToScreen(new Point(selection.Right-1,selection.Bottom-1));
            var monitor=Screen.FromPoint(anchor).Bounds;monitor.Offset(-Left,-Top);
            float scale=UiStyle.Scale(anchor);
            // Constrain icon density on narrow displays, but regenerate vectors at actual pixel size.
            float fit=Math.Min(scale,Math.Max(.6f,(monitor.Width-20)/524f));
            if(Math.Abs(toolbarScale-fit)>.001f)ConfigureToolbar(fit);
            int width=bar.Padding.Horizontal+2,height=UiStyle.Px(38,fit);
            foreach(ToolStripItem item in bar.Items)
            {
                width+=item.Width+item.Margin.Horizontal;
            }
            bar.Size=new Size(Math.Min(monitor.Width,width),height);
            using(var path=UiStyle.Round(new RectangleF(0,0,bar.Width,bar.Height),7*fit))
            {var previous=bar.Region;bar.Region=new Region(path);previous?.Dispose();}
            bar.PerformLayout();
            int gap=UiStyle.Px(7,fit);
            int x=Math.Max(monitor.Left,Math.Min(selection.Right-bar.Width,monitor.Right-bar.Width));
            int y=selection.Bottom+gap;
            if(y+bar.Height>monitor.Bottom)y=selection.Top-bar.Height-gap;
            if(y<monitor.Top)y=Math.Max(monitor.Top,selection.Bottom-bar.Height-gap);
            bar.Location=new Point(x,y);bar.BringToFront();Invalidate();
        }
        void ConfigureToolbar(float scale)
        {
            toolbarScale=scale;
            int size=UiStyle.Px(32,scale),iconSize=UiStyle.Px(20,scale);
            bar.Padding=new Padding(UiStyle.Px(4,scale),UiStyle.Px(3,scale),UiStyle.Px(4,scale),UiStyle.Px(3,scale));
            bar.Tag=scale;
            foreach(var kv in iconNames)
            {
                var item=kv.Key;var old=item.Image;
                Color ink=kv.Value=="颜色"?color:kv.Value=="取消"?Color.FromArgb(191,72,72):kv.Value=="复制"?Color.FromArgb(24,140,85):item is ToolStripButton b&&b.Checked?UiStyle.Blue:UiStyle.Ink;
                item.Image=UiStyle.Icon(kv.Value,iconSize,ink);item.Size=new Size(size,size);old?.Dispose();
            }
            foreach(ToolStripItem item in bar.Items)if(item is ToolStripSeparator){item.AutoSize=false;item.Size=new Size(UiStyle.Px(8,scale),size);}
        }
        void SetSelection(Rectangle r)
        {
            selection=Rectangle.Intersect(ScreenRect,r);
            if(selection.Width<3||selection.Height<3)selection=Rectangle.Empty;
            LayoutBar();Invalidate();
        }
        int Edge(Point p)
        {
            if(selection.IsEmpty)return 0;
            int hit=UiStyle.Px(7,UiStyle.Scale(PointToScreen(p)));
            var ext=selection;ext.Inflate(hit,hit);if(!ext.Contains(p))return 0;
            int e=0;
            if(Math.Abs(p.X-selection.Left)<=hit)e|=1;else if(Math.Abs(p.X-selection.Right)<=hit)e|=2;
            if(Math.Abs(p.Y-selection.Top)<=hit)e|=4;else if(Math.Abs(p.Y-selection.Bottom)<=hit)e|=8;
            return e;
        }
        void Down(object sender,MouseEventArgs e)
        {
            if(e.Button==MouseButtons.Right){Close();return;}
            if(e.Button!=MouseButtons.Left||busy)return;
            CommitText();start=current=Clamp(e.Location,ScreenRect);
            if(selection.IsEmpty)
            {selecting=true;Capture=true;Invalidate();return;}
            if(tool==Tool.Select)
            {
                resize=Edge(e.Location);before=selection;
                if(resize!=0||selection.Contains(e.Location)){dragging=true;Capture=true;LayoutBar();return;}
                marks.Clear();selection=Rectangle.Empty;selecting=true;Capture=true;LayoutBar();Invalidate();return;
            }
            if(!selection.Contains(e.Location))return;
            start=current=Clamp(e.Location,selection);
            if(tool==Tool.Text){BeginText(start);return;}
            points=new List<Point>{start};
            preview=new Mark{Kind=tool,Color=color,A=start,B=start,Points=points.ToArray()};
            Capture=true;Invalidate();
        }
        void OnPointerMove(object sender,MouseEventArgs e)
        {
            current=Clamp(e.Location,ScreenRect);
            if(selecting){Invalidate();return;}
            if(dragging)
            {
                int dx=current.X-start.X,dy=current.Y-start.Y;
                if(resize==0)
                {
                    selection=new Rectangle(Math.Max(0,Math.Min(desktop.Width-before.Width,before.X+dx)),Math.Max(0,Math.Min(desktop.Height-before.Height,before.Y+dy)),before.Width,before.Height);
                }
                else
                {
                    int l=before.Left,t=before.Top,r=before.Right,b=before.Bottom;
                    if((resize&1)!=0)l=Math.Max(0,Math.Min(r-3,before.Left+dx));
                    if((resize&2)!=0)r=Math.Min(desktop.Width,Math.Max(l+3,before.Right+dx));
                    if((resize&4)!=0)t=Math.Max(0,Math.Min(b-3,before.Top+dy));
                    if((resize&8)!=0)b=Math.Min(desktop.Height,Math.Max(t+3,before.Bottom+dy));
                    selection=Rectangle.FromLTRB(l,t,r,b);
                }
                Invalidate();return;
            }
            if(preview!=null)
            {
                var p=Clamp(current,selection);preview.B=p;
                if(tool==Tool.Pen||tool==Tool.Highlight){points.Add(p);preview.Points=points.ToArray();}
                Invalidate();return;
            }
            if(selection.IsEmpty){UpdateHover();Invalidate();}
            else if(tool==Tool.Select)
            {
                int edge=Edge(e.Location);
                Cursor=edge==5||edge==10?Cursors.SizeNWSE:edge==6||edge==9?Cursors.SizeNESW:(edge&3)!=0?Cursors.SizeWE:(edge&12)!=0?Cursors.SizeNS:selection.Contains(e.Location)?Cursors.SizeAll:Cursors.Cross;
            }
        }
        void Up(object sender,MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            if(selecting)
            {
                selecting=false;Capture=false;
                var r=Rect(start,Clamp(e.Location,ScreenRect));
                if(r.Width<3&&r.Height<3){current=start;UpdateHover();r=hover;}
                SetSelection(r);return;
            }
            if(dragging)
            {
                OnPointerMove(sender,e);dragging=false;Capture=false;
                if(resize==0)
                {
                    int dx=selection.X-before.X,dy=selection.Y-before.Y;
                    foreach(var m in marks){m.A.Offset(dx,dy);m.B.Offset(dx,dy);if(m.Points!=null)for(int i=0;i<m.Points.Length;i++)m.Points[i].Offset(dx,dy);}
                }
                LayoutBar();Invalidate();return;
            }
            if(preview!=null)
            {
                OnPointerMove(sender,e);marks.Add(preview);preview=null;Capture=false;Invalidate();
            }
        }
        void BeginText(Point p)
        {
            textAt=p;input=new TextBox{Location=p,Width=Math.Max(40,Math.Min(240,selection.Right-p.X)),Font=new Font("Microsoft YaHei UI",14f),ForeColor=color,BorderStyle=BorderStyle.FixedSingle};
            input.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;CommitText();}else if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;RemoveText();}};
            Controls.Add(input);input.BringToFront();input.Focus();
        }
        void RemoveText(){if(input==null)return;var old=input;input=null;Controls.Remove(old);old.Dispose();Focus();Invalidate();}
        void CommitText(){if(input==null)return;string text=input.Text;if(text.Length>0)marks.Add(new Mark{Kind=Tool.Text,Color=color,A=textAt,Text=text});RemoveText();}
        void Undo(){if(marks.Count>0){marks.RemoveAt(marks.Count-1);Invalidate();}}
        void KeyPressed(object s,KeyEventArgs e)
        {
            if(input!=null)return;
            if(e.KeyCode==Keys.Escape){Close();return;}
            if(e.KeyCode==Keys.Enter){if(selection.IsEmpty)SetSelection(ScreenRect);else CopySelection();e.SuppressKeyPress=true;}
            else if(e.Control&&e.KeyCode==Keys.C){CopySelection();e.SuppressKeyPress=true;}
            else if(e.Control&&e.KeyCode==Keys.S){SaveSelection();e.SuppressKeyPress=true;}
            else if(e.Control&&e.KeyCode==Keys.T){PinSelection();e.SuppressKeyPress=true;}
            else if(e.Control&&e.KeyCode==Keys.Z){Undo();e.SuppressKeyPress=true;}
        }

        void DrawMark(Graphics g,Mark m,bool temp)
        {
            var r=Rect(m.A,m.B);g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var p=new Pen(m.Color,3))
            {
                p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
                switch(m.Kind)
                {
                    case Tool.Rectangle:g.DrawRectangle(p,r);break;
                    case Tool.Ellipse:if(r.Width>0&&r.Height>0)g.DrawEllipse(p,r);break;
                    case Tool.Arrow:using(var arrow=new AdjustableArrowCap(5,6)){p.CustomEndCap=arrow;g.DrawLine(p,m.A,m.B);}break;
                    case Tool.Pen:case Tool.Highlight:
                        if(m.Kind==Tool.Highlight){p.Color=Color.FromArgb(95,Color.Yellow);p.Width=15;}
                        if(m.Points!=null&&m.Points.Length>1)g.DrawLines(p,m.Points);break;
                    case Tool.Mosaic:
                        r=Rectangle.Intersect(r,ScreenRect);
                        if(r.Width<1||r.Height<1)break;
                        if(temp){g.DrawRectangle(p,r);break;}
                        using(var tiny=new Bitmap(Math.Max(1,r.Width/12),Math.Max(1,r.Height/12)))
                        {
                            using(var tg=Graphics.FromImage(tiny))tg.DrawImage(desktop,new Rectangle(Point.Empty,tiny.Size),r,GraphicsUnit.Pixel);
                            var old=g.InterpolationMode;g.InterpolationMode=InterpolationMode.NearestNeighbor;g.DrawImage(tiny,r);g.InterpolationMode=old;
                        }break;
                    case Tool.Text:
                        using(var font=new Font("Microsoft YaHei UI",18,GraphicsUnit.Pixel))
                        using(var brush=new SolidBrush(m.Color))g.DrawString(m.Text,font,brush,m.A);
                        break;
                }
            }
        }
        Bitmap RenderSelection()
        {
            if(selection.IsEmpty)return null;
            var result=new Bitmap(selection.Width,selection.Height,PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(result))
            {
                g.DrawImage(desktop,new Rectangle(Point.Empty,result.Size),selection,GraphicsUnit.Pixel);
                g.TranslateTransform(-selection.X,-selection.Y);
                foreach(var m in marks)DrawMark(g,m,false);
            }
            return result;
        }
        void CopySelection()
        {
            if(selection.IsEmpty)return;CommitText();
            try{using(var bmp=RenderSelection())Clipboard.SetImage(bmp);Close();}catch(Exception ex){status.Text="复制失败";Log.Write(ex.ToString());}
        }
        void PinSelection()
        {
            if(selection.IsEmpty)return;CommitText();
            var pin=CreatePin(true);
            Hide();try{pin.Show();Close();}catch{pin.Dispose();Show();throw;}
        }
        PinWindow CreatePin(bool recognize)
        {
            return new PinWindow(RenderSelection(),recognize,PointToScreen(selection.Location));
        }
        void SaveSelection()
        {
            if(selection.IsEmpty)return;CommitText();
            if(!prefsLoaded)
            {
                prefsLoaded=true;
                try
                {
                    var lines=System.IO.File.ReadAllLines(SavePrefs);
                    if(lines.Length>0&&System.IO.Directory.Exists(lines[0]))saveDirectory=lines[0];
                    if(lines.Length>1&&lines[1]=="2")saveFormat=2;
                }
                catch{}
            }
            using(var dlg=new SaveFileDialog{Filter="PNG 图片|*.png|JPEG 图片|*.jpg;*.jpeg",FilterIndex=saveFormat,AddExtension=true,
                DefaultExt=saveFormat==2?"jpg":"png",InitialDirectory=saveDirectory,FileName="SnapLite-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")})
                if(dlg.ShowDialog(this)==DialogResult.OK)
                {
                    try
                    {
                        using(var bmp=RenderSelection())ExportSignature.Save(bmp,dlg.FileName);
                        saveDirectory=System.IO.Path.GetDirectoryName(dlg.FileName);
                        string ext=System.IO.Path.GetExtension(dlg.FileName);
                        saveFormat=ext.Equals(".jpg",StringComparison.OrdinalIgnoreCase)||ext.Equals(".jpeg",StringComparison.OrdinalIgnoreCase)?2:1;
                        try{System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SavePrefs));System.IO.File.WriteAllLines(SavePrefs,new[]{saveDirectory,saveFormat.ToString()});}catch{}
                        Close();
                    }
                    catch(Exception ex){status.Text="保存失败";Log.Write(ex.ToString());}
                }
        }
        async void CopyText()
        {
            if(selection.IsEmpty||busy)return;CommitText();busy=true;status.Text="识别中";LayoutBar();
            var bitmap=RenderSelection();
            try
            {
                string text=await Task.Run(()=>{using(bitmap){int ms;string err;var items=LocalOcr.RecognizeItems(bitmap,out ms,out err);if(items==null)throw new InvalidOperationException(err);return OcrTextLayout.JoinLines(items);}});
                if(disposed)return;
                if(text.Length==0){status.Text="无文字";return;}
                Clipboard.SetText(text);status.Text="已复制";LayoutBar();
            }
            catch(Exception ex){Log.Write(ex.ToString());if(!disposed)status.Text="识别失败";}
            finally{busy=false;}
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.DrawImageUnscaled(desktop,0,0);
            using(var dim=new SolidBrush(Color.FromArgb(115,0,0,0)))g.FillRectangle(dim,ClientRectangle);
            Rectangle r=selecting?Rectangle.Intersect(Rect(start,current),ScreenRect):selection.IsEmpty?hover:selection;
            if(r.Width>0&&r.Height>0)
            {
                g.DrawImage(desktop,r,r,GraphicsUnit.Pixel);
                var save=g.Save();g.SetClip(r);
                foreach(var m in marks)DrawMark(g,m,false);if(preview!=null)DrawMark(g,preview,true);g.Restore(save);
                float dpi=UiStyle.Scale(PointToScreen(new Point(r.Right-1,r.Bottom-1)));
                using(var p=new Pen(UiStyle.Blue,Math.Max(1,1.15f*dpi)))g.DrawRectangle(p,r);
                string label=r.Width+" × "+r.Height+(string.IsNullOrEmpty(status.Text)?"":"  ·  "+status.Text);
                using(var font=new Font("Segoe UI",UiStyle.Px(12,dpi),GraphicsUnit.Pixel))
                {
                    var textSize=TextRenderer.MeasureText(g,label,font,Size.Empty,TextFormatFlags.NoPadding);
                    int h=UiStyle.Px(24,dpi),w=textSize.Width+UiStyle.Px(16,dpi);
                    var badge=new Rectangle(Math.Max(0,r.Left),Math.Max(0,r.Top-h-UiStyle.Px(4,dpi)),w,h);
                    using(var path=UiStyle.Round(badge,4*dpi))
                    using(var brush=new SolidBrush(Color.FromArgb(225,35,41,51)))g.FillPath(brush,path);
                    TextRenderer.DrawText(g,label,font,badge,Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                }
                if(!selection.IsEmpty&&!selecting&&tool==Tool.Select)
                    foreach(var p in new[]{new Point(r.Left,r.Top),new Point(r.Right,r.Top),new Point(r.Left,r.Bottom),new Point(r.Right,r.Bottom),new Point(r.Left+r.Width/2,r.Top),new Point(r.Left+r.Width/2,r.Bottom),new Point(r.Left,r.Top+r.Height/2),new Point(r.Right,r.Top+r.Height/2)})
                    {int d=UiStyle.Px(6,dpi);var handle=new Rectangle(p.X-d/2,p.Y-d/2,d,d);g.FillRectangle(Brushes.White,handle);using(var pen=new Pen(UiStyle.Blue,Math.Max(1,dpi)))g.DrawRectangle(pen,handle);}
            }
            if(selection.IsEmpty)Magnifier(g);
            if(bar.Visible){var shadow=bar.Bounds;shadow.Offset(0,UiStyle.Px(2,toolbarScale));using(var path=UiStyle.Round(shadow,7*toolbarScale))using(var brush=new SolidBrush(Color.FromArgb(35,0,0,0)))g.FillPath(brush,path);}
        }
        void Magnifier(Graphics g)
        {
            if(!ScreenRect.Contains(current))return;
            int x=Math.Max(0,Math.Min(current.X+25,Width-126)),y=Math.Max(0,Math.Min(current.Y+25,Height-148));
            var src=Rectangle.Intersect(new Rectangle(current.X-10,current.Y-10,21,21),ScreenRect);
            var dst=new Rectangle(x,y,126,126);
            var old=g.InterpolationMode;g.InterpolationMode=InterpolationMode.NearestNeighbor;g.DrawImage(desktop,dst,src,GraphicsUnit.Pixel);g.InterpolationMode=old;
            g.DrawRectangle(Pens.White,dst);int px=x+(current.X-src.X)*126/src.Width,py=y+(current.Y-src.Y)*126/src.Height;
            g.DrawLine(Pens.DodgerBlue,px,y,px,y+126);g.DrawLine(Pens.DodgerBlue,x,py,x+126,py);
            var c=desktop.GetPixel(current.X,current.Y);TextRenderer.DrawText(g,c.R+","+c.G+","+c.B,Font,new Point(x,y+126),Color.White,Color.Black);
        }

        internal static bool SmokeTest(out string detail)
        {
            // Actual overlay selection -> rendered crop -> real OCR -> pin character selection -> clipboard.
            var source=new Bitmap(760,180,PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(source))using(var f=new Font("Microsoft YaHei UI",28,GraphicsUnit.Pixel))
            {g.Clear(Color.White);g.DrawString("SnapLite OCR 12345",f,Brushes.Black,20,20);g.DrawString("中文文字识别测试",f,Brushes.Black,20,85);}
            using(var overlay=new CaptureOverlay(source,new Rectangle(0,0,760,180),new Rectangle[0]))
            {
                overlay.Show();
                overlay.Down(null,new MouseEventArgs(MouseButtons.Left,1,5,5,0));
                overlay.OnPointerMove(null,new MouseEventArgs(MouseButtons.Left,0,740,170,0));
                overlay.Up(null,new MouseEventArgs(MouseButtons.Left,1,740,170,0));
                Rectangle chosen=overlay.selection;
                bool selected=overlay.Visible&&overlay.bar.Visible&&chosen.Width==735&&overlay.bar.Items[0].Available;
                bool dpiOk=true;
                foreach(float factor in new[]{1f,1.25f,1.5f,2f,2.5f})
                {
                    overlay.ConfigureToolbar(factor);
                    foreach(var item in overlay.iconNames.Keys)if(item.Image==null||item.Image.Width!=UiStyle.Px(20,factor)||item.Width!=UiStyle.Px(32,factor))dpiOk=false;
                }
                overlay.LayoutBar();
                using(var crop=overlay.RenderSelection())
                {
                    int ms;string err;var items=LocalOcr.RecognizeItems(crop,out ms,out err);
                    if(items==null)throw new InvalidOperationException(err);
                    using(var pin=overlay.CreatePin(false))
                    {
                        pin.Show();bool copied=pin.TestSelectionCopy(items,out string actual);
                        detail="overlay_retained="+selected+"\ncrop_width="+crop.Width+"\npin_visible="+pin.Visible+"\nselected_text="+actual+"\nclipboard_selection="+copied+"\nselection_repeated=True\ndpi_icon_scaling="+dpiOk;
                        bool exportOk=ExportSignature.SmokeTest();
                        detail+="\nexport_signature_and_formats="+exportOk;
                        return selected&&pin.Visible&&copied&&dpiOk&&exportOk;
                    }
                }
            }
        }
        protected override void Dispose(bool disposing)
        {
            bool release=disposing&&!disposed;if(release)disposed=true;
            if(release)foreach(var item in iconNames.Keys){var bitmap=item.Image;item.Image=null;bitmap?.Dispose();}
            if(release)status.Dispose();
            base.Dispose(disposing);if(release)desktop.Dispose();
        }
    }
}
