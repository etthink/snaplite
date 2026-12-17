using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SnapLite
{
    sealed class PinWindow : Form
    {
        sealed class Cell { internal string Text; internal RectangleF Rect; internal int Line; }
        readonly Bitmap image;
        readonly List<Cell> cells=new List<Cell>();
        string allText="", tip="正在识别…";
        float zoom=1f;
        int anchor=-1, end=-1;
        bool selecting,moving, closed, loading;
        Point mouseStart, locationStart;
        ContextMenuStrip menu;
        ToolStripMenuItem copyImageItem,saveItem,copySelectedItem,copyAllItem,closeItem;
        Font menuFont;
        float menuScale;
        bool saving;
        Rectangle copyBar;
        bool pressingCopy;
        System.Windows.Forms.Timer tipTimer;
        readonly bool runOcr;
        internal PinWindow(Bitmap bmp,bool runOcr=true,Point? at=null)
        {
            image=bmp;this.runOcr=runOcr;
            // The pin owns this bitmap. Apply once, then use the same pixels for all image output.
            ExportSignature.Apply(image);
            FormBorderStyle=FormBorderStyle.None;TopMost=true;ShowInTaskbar=false;DoubleBuffered=true;KeyPreview=true;
            StartPosition=at.HasValue?FormStartPosition.Manual:FormStartPosition.CenterScreen;
            var screen=Screen.FromPoint(at??Cursor.Position).WorkingArea;
            zoom=Math.Min(1f,Math.Min((float)(screen.Width-40)/bmp.Width,(float)(screen.Height-40)/bmp.Height));
            ResizeImage();
            if(at.HasValue)Location=new Point(Math.Max(screen.Left,Math.Min(screen.Right-Width,at.Value.X)),Math.Max(screen.Top,Math.Min(screen.Bottom-Height,at.Value.Y)));
            menu=new ContextMenuStrip{ShowImageMargin=true,ShowCheckMargin=false,Renderer=new UiStyle.MenuRenderer(),
                BackColor=Color.White,ForeColor=UiStyle.Ink,Padding=new Padding(4)};
            copyImageItem=MenuItem("复制图片","Ctrl+Shift+C",CopyImage);
            saveItem=MenuItem("保存图片","Ctrl+S",()=>Defer(SaveImage));
            copySelectedItem=MenuItem("复制选中文字","Ctrl+C",CopySelection);
            copyAllItem=MenuItem("复制全部文字","Shift+C",CopyAll);
            closeItem=MenuItem("关闭贴图","Esc",()=>Defer(Close));
            menu.Items.AddRange(new ToolStripItem[]{copyImageItem,saveItem,new ToolStripSeparator(),
                copySelectedItem,copyAllItem,new ToolStripSeparator(),closeItem});
            menu.Opening+=(s,e)=>
            {
                copySelectedItem.Enabled=anchor>=0&&end>=0;
                copyAllItem.Enabled=allText.Length>0;
                copyImageItem.ShortcutKeyDisplayString=copySelectedItem.Enabled?"Ctrl+Shift+C":"Ctrl+C";
                ConfigureMenu(UiStyle.Scale(Cursor.Position));
            };
            ContextMenuStrip=menu;
            Shown+=(s,e)=>{if(this.runOcr)Recognize();else tip="";};
            MouseDown+=OnDown;MouseMove+=OnMove;MouseUp+=OnUp;
            MouseDoubleClick+=(s,e)=>{if(e.Button==MouseButtons.Left&&Hit(e.Location)<0)Close();};
            MouseWheel+=(s,e)=>{copyBar=Rectangle.Empty;zoom=Math.Max(0.15f,Math.Min(4,zoom*(e.Delta>0?1.12f:1/1.12f)));ResizeImage();};
            KeyDown+=(s,e)=>
            {
                if(e.KeyCode==Keys.Escape)Close();
                else if(e.Control&&e.KeyCode==Keys.C){if(anchor>=0)CopySelection();else CopyImage();}
                else if(e.Shift&&e.KeyCode==Keys.C)CopyAll();
                else if(e.Control&&e.KeyCode==Keys.A&&cells.Count>0){anchor=0;end=cells.Count-1;Invalidate();}
            };
        }
        ToolStripMenuItem MenuItem(string title,string shortcut,Action action)
        {
            var item=new ToolStripMenuItem(title){ShortcutKeyDisplayString=shortcut,ShowShortcutKeys=true,
                ImageScaling=ToolStripItemImageScaling.None,AutoSize=true};
            item.Click+=(s,e)=>{if(!closed)action();};
            return item;
        }
        void ConfigureMenu(float dpi)
        {
            if(Math.Abs(menuScale-dpi)<.001f)return;
            menuScale=dpi;menu.SuspendLayout();
            try
            {
                var oldFont=menuFont;
                menuFont=new Font("Microsoft YaHei UI",UiStyle.Px(13,dpi),GraphicsUnit.Pixel);
                menu.Font=menuFont;oldFont?.Dispose();
                menu.Tag=dpi;menu.Padding=new Padding(UiStyle.Px(4,dpi));
                menu.ImageScalingSize=new Size(UiStyle.Px(18,dpi),UiStyle.Px(18,dpi));
                var items=new[]{copyImageItem,saveItem,copySelectedItem,copyAllItem,closeItem};
                var icons=new[]{"复制图片","保存","复制文字","全部文字","取消"};
                for(int i=0;i<items.Length;i++)
                {
                    var old=items[i].Image;
                    items[i].Image=UiStyle.Icon(icons[i],UiStyle.Px(18,dpi),i==4?Color.FromArgb(180,75,75):UiStyle.Ink);
                    items[i].Padding=new Padding(UiStyle.Px(7,dpi),UiStyle.Px(5,dpi),UiStyle.Px(13,dpi),UiStyle.Px(5,dpi));
                    old?.Dispose();
                }
            }
            finally{menu.ResumeLayout(true);}
        }
        void Defer(Action action)
        {
            if(closed||!IsHandleCreated)return;
            BeginInvoke((Action)(()=>{if(!closed)action();}));
        }
        void CopyImage()
        {
            try{string mode=ExportSignature.CopyImage(image);ShowTip(mode=="below_600"?"已复制图片 · 短边不足600px":mode=="footer"?"已复制图片 · 底部已加二维码":"已复制图片 · 带二维码");}
            catch(Exception ex){ShowTip("复制失败");Log.Write(ex.ToString());}
        }
        void SaveImage()
        {
            if(closed||saving)return;saving=true;
            try{if(ImageOutput.SaveWithDialog(this,image))ShowTip("已保存图片");}
            catch(Exception ex){ShowTip("保存失败");Log.Write(ex.ToString());}
            finally{saving=false;}
        }
        void ResizeImage()
        {
            ClientSize=new Size(Math.Max(12,(int)(image.Width*zoom)),Math.Max(12,(int)(image.Height*zoom)));Invalidate();
        }
        async void Recognize()
        {
            if(loading)return;loading=true;
            var copy=new Bitmap(image);
            try
            {
                var items=await Task.Run(()=>{
                    using(copy){ExportSignature.MaskSignatureForOcr(copy);int ms;string err;var result=LocalOcr.RecognizeItems(copy,out ms,out err);
                    if(result==null)throw new InvalidOperationException(err);return result;}
                });
                if(closed||IsDisposed)return;
                SetItems(items);
                tip=cells.Count==0?"未识别到文字":"文字处选字 · 空白处移动";
                if(!selecting&&!moving)Cursor=Hit(PointToClient(Cursor.Position))>=0?Cursors.IBeam:Cursors.SizeAll;
                Invalidate();
                ShowTip(tip);
            }
            catch(Exception ex){if(!closed){tip="识别失败："+ex.Message;Invalidate();}Log.Write(ex.ToString());}
            finally{loading=false;}
        }
        void SetItems(List<OcrItem> items)
        {
            cells.Clear();anchor=end=-1;copyBar=Rectangle.Empty;
                allText=OcrTextLayout.JoinLines(items);
                int row=0;
                foreach(var line in OcrTextLayout.GroupRows(items))
                {
                    OcrItem previous=null;
                    foreach(var item in line)
                    {
                        string t=item.Text.Trim();if(t.Length==0)continue;
                        if(previous!=null && (item.Bounds.Left-previous.Bounds.Right>Math.Max(2,Math.Min(item.Bounds.Height,previous.Bounds.Height)*.28f) ||
                            OcrTextLayout.MixedBoundary(previous.Text.Trim().LastChar(),t[0]) ||
                            (OcrTextLayout.WordChar(previous.Text.Trim().LastChar())&&OcrTextLayout.WordChar(t[0]))))
                            cells.Add(new Cell{Text=" ",Rect=RectangleF.Empty,Line=row});
                        for(int i=0;i<t.Length;i++)
                        {
                            float w=item.Bounds.Width/t.Length;
                            var rect=item.CharacterBounds!=null&&item.CharacterBounds.Length==t.Length?item.CharacterBounds[i]:new RectangleF(item.Bounds.X+i*w,item.Bounds.Y,w,item.Bounds.Height);
                            cells.Add(new Cell{Text=t.Substring(i,1),Rect=rect,Line=row});
                        }
                        previous=item;
                    }
                    row++;
                }

        }
        internal bool TestSelectionCopy(List<OcrItem> items,out string copied)
        {
            SetItems(items);
            int i=cells.FindIndex(c=>c.Text=="S"&&!c.Rect.IsEmpty);
            if(i<0||i+3>=cells.Count){copied="";return false;}
            Point Center(Cell c)=>new Point((int)((c.Rect.X+c.Rect.Width/2)*zoom),(int)((c.Rect.Y+c.Rect.Height/2)*zoom));
            var a=Center(cells[i]);var b=Center(cells[i+3]);
            void Drag(Point from,Point to)
            {
                OnDown(this,new MouseEventArgs(MouseButtons.Left,1,from.X,from.Y,0));
                OnMove(this,new MouseEventArgs(MouseButtons.Left,0,to.X,to.Y,0));
                OnUp(this,new MouseEventArgs(MouseButtons.Left,1,to.X,to.Y,0));
            }
            Drag(a,b);
            if(copyBar.IsEmpty||!ClientRectangle.Contains(copyBar)){copied="missing copy bar";return false;}
            Clipboard.SetText("initial");
            Point button=new Point(copyBar.Left+copyBar.Width/2,copyBar.Top+copyBar.Height/2);
            OnDown(this,new MouseEventArgs(MouseButtons.Left,1,button.X,button.Y,0));
            OnUp(this,new MouseEventArgs(MouseButtons.Left,1,button.X,button.Y,0));
            bool mouseCopied=Clipboard.GetText()=="Snap"&&copyBar.IsEmpty;
            Drag(b,a);Clipboard.SetText("initial");
            Message msg=Message.Create(Handle,0x0100,new IntPtr((int)Keys.C),IntPtr.Zero);
            bool handled=ProcessCmdKey(ref msg,Keys.Control|Keys.C);
            copied=Clipboard.GetText();
            bool keyboardCopied=handled&&copied=="Snap"&&copyBar.IsEmpty;
            for(int n=0;n<12;n++){Drag(a,b);if(copyBar.IsEmpty)return false;copyBar=Rectangle.Empty;}
            Drag(a,b);
            return mouseCopied&&keyboardCopied&&!copyBar.IsEmpty;
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(keyData==(Keys.Control|Keys.Shift|Keys.C)){CopyImage();return true;}
            if(keyData==(Keys.Control|Keys.C)){if(anchor>=0)CopySelection();else CopyImage();return true;}
            if(keyData==(Keys.Control|Keys.S)){Defer(SaveImage);return true;}
            if(keyData==(Keys.Shift|Keys.C)){CopyAll();return true;}
            if(keyData==Keys.Escape&&!copyBar.IsEmpty){copyBar=Rectangle.Empty;Invalidate();return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }
        void ShowTip(string text)
        {
            if(closed)return;
            tip=text;
            if(tipTimer==null)
            {
                tipTimer=new System.Windows.Forms.Timer{Interval=1800};
                tipTimer.Tick+=(s,e)=>{tipTimer.Stop();if(!closed){tip="";Invalidate();}};
            }
            tipTimer.Stop();tipTimer.Start();Invalidate();
        }
        void LayoutCopyBar()
        {
            copyBar=Rectangle.Empty;
            if(anchor<0||end<0)return;
            float dpi=UiStyle.Scale(PointToScreen(Point.Empty));
            int w=Math.Min(ClientSize.Width,UiStyle.Px(76,dpi)),h=UiStyle.Px(28,dpi);
            if(w<UiStyle.Px(48,dpi)||ClientSize.Height<h)return;
            RectangleF selected=RectangleF.Empty;
            for(int i=Math.Min(anchor,end);i<=Math.Max(anchor,end);i++)
            {
                var r=cells[i].Rect;
                if(!r.IsEmpty)selected=selected.IsEmpty?r:RectangleF.Union(selected,r);
            }
            if(selected.IsEmpty)return;
            int x=Math.Max(0,Math.Min(ClientSize.Width-w,(int)(selected.Right*zoom)-w));
            int y=(int)Math.Ceiling(selected.Bottom*zoom)+UiStyle.Px(4,dpi);
            if(y+h>ClientSize.Height)y=(int)(selected.Top*zoom)-h-UiStyle.Px(4,dpi);
            y=Math.Max(0,Math.Min(ClientSize.Height-h,y));
            copyBar=new Rectangle(x,y,w,h);
        }
        int Hit(Point p)
        {
            PointF q=new PointF(p.X/zoom,p.Y/zoom);
            for(int i=0;i<cells.Count;i++){var r=cells[i].Rect;if(r.IsEmpty)continue;r.Inflate(1,1);if(r.Contains(q))return i;}
            return -1;
        }
        int Nearest(Point p)
        {
            float best=float.MaxValue;int idx=-1;float x=p.X/zoom,y=p.Y/zoom;
            for(int i=0;i<cells.Count;i++){var r=cells[i].Rect;if(r.IsEmpty)continue;float dx=x-r.X-r.Width/2,dy=y-r.Y-r.Height/2;float d=dx*dx+dy*dy*4;if(d<best){best=d;idx=i;}}
            return idx;
        }
        void OnDown(object s,MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            if(!copyBar.IsEmpty&&copyBar.Contains(e.Location)&&(ModifierKeys&Keys.Alt)==0){pressingCopy=true;Capture=true;return;}
            copyBar=Rectangle.Empty;Invalidate();
            int hit=Hit(e.Location);
            if(hit>=0&&(ModifierKeys&Keys.Alt)==0){anchor=end=hit;selecting=true;Invalidate();}
            else {if((ModifierKeys&Keys.Alt)==0){anchor=end=-1;Invalidate();}moving=true;mouseStart=Cursor.Position;locationStart=Location;}
            Capture=true;
        }
        void OnMove(object s,MouseEventArgs e)
        {
            if(pressingCopy||(!copyBar.IsEmpty&&copyBar.Contains(e.Location)&&(ModifierKeys&Keys.Alt)==0)){Cursor=Cursors.Hand;return;}
            if(selecting){int i=Nearest(e.Location);if(i>=0)end=i;Invalidate();}
            else if(moving){Point p=Cursor.Position;Location=new Point(locationStart.X+p.X-mouseStart.X,locationStart.Y+p.Y-mouseStart.Y);}
            else Cursor=Hit(e.Location)>=0&&(ModifierKeys&Keys.Alt)==0?Cursors.IBeam:Cursors.SizeAll;
        }
        void OnUp(object s,MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            if(pressingCopy)
            {
                pressingCopy=false;Capture=false;
                if(copyBar.Contains(e.Location))CopySelection();
                return;
            }
            bool wasSelecting=selecting;selecting=moving=false;Capture=false;
            if(wasSelecting&&anchor>=0)
            {
                int hit=Nearest(e.Location);if(hit>=0)end=hit;
                LayoutCopyBar();Invalidate();
            }
        }
        void CopySelection()
        {
            if(anchor<0||end<0)return;int first=Math.Min(anchor,end),last=Math.Max(anchor,end);var text=new StringBuilder();
            for(int i=first;i<=last;i++){if(i>first&&cells[i].Line!=cells[i-1].Line)text.AppendLine();text.Append(cells[i].Text);}
            try{if(text.Length>0){Clipboard.SetText(text.ToString());copyBar=Rectangle.Empty;anchor=end=-1;ShowTip("已复制");}}catch(Exception ex){ShowTip("复制失败");Log.Write(ex.ToString());}
        }
        void CopyAll(){try{if(allText.Length>0)Clipboard.SetText(allText);}catch(Exception ex){MessageBox.Show(ex.Message);}}
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(image,ClientRectangle);
            if(anchor>=0&&end>=0)
            {
                using(var brush=new SolidBrush(Color.FromArgb(100,40,110,245)))
                    for(int i=Math.Min(anchor,end);i<=Math.Max(anchor,end);i++){var r=cells[i].Rect;if(!r.IsEmpty)e.Graphics.FillRectangle(brush,r.X*zoom,r.Y*zoom,r.Width*zoom,r.Height*zoom);}
            }
            if(tip.Length>0)TextRenderer.DrawText(e.Graphics,tip,Font,new Point(3,3),Color.FromArgb(30,30,30),Color.White);
            if(!copyBar.IsEmpty)
            {
                UiStyle.Panel(e.Graphics,copyBar,Color.White,UiStyle.Scale(PointToScreen(Point.Empty)));
                TextRenderer.DrawText(e.Graphics,"复制",Font,copyBar,Color.FromArgb(39,103,215),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            }
        }
        internal static bool TestImageMenu(out string detail)
        {
            var checks=new List<string>();
            bool ok=true;
            void Check(string name,bool pass){checks.Add(name+"="+pass);ok&=pass;}
            using(var raw=new Bitmap(1000,700))
            {
                using(var g=Graphics.FromImage(raw))g.Clear(Color.White);
                using(var pin=new PinWindow(new Bitmap(raw),false))
                {
                    pin.Show();
                    Check("pin_signature",ExportSignature.HasSignature(pin.image));
                    Check("pin_idempotent",!ExportSignature.Apply(pin.image));
                    foreach(float scale in new[]{1f,1.25f,1.5f,2f,2.5f})
                    {
                        pin.ConfigureMenu(scale);
                        bool icons=true;
                        foreach(var item in new[]{pin.copyImageItem,pin.saveItem,pin.copySelectedItem,pin.copyAllItem,pin.closeItem})
                            icons&=item.Image!=null&&item.Image.Width==UiStyle.Px(18,scale);
                        Check("menu_icons_"+scale,icons);
                    }
                    for(int i=0;i<3;i++)
                    {
                        // Show and close using the same menu instance. Check state immediately
                        // after Show (other active windows can dismiss a menu while pumping).
                        pin.Activate();
                        pin.menu.Show(pin,new Point(8,8));
                        Check("menu_open_"+i,pin.menu.Visible);
                        Check("menu_items_"+i,pin.saveItem.Available&&!pin.copySelectedItem.Enabled);
                        pin.copyImageItem.PerformClick();
                        pin.menu.Close();
                        Application.DoEvents();
                        using(var copied=Clipboard.GetImage())
                        {
                            Check("clipboard_exists_"+i,copied!=null);
                            if(copied!=null)
                                using(var bitmap=new Bitmap(copied))
                                {
                                    Check("clipboard_dimensions_"+i,bitmap.Size==raw.Size);
                                    Check("clipboard_signature_"+i,ExportSignature.HasSignature(bitmap));
                                    Check("clipboard_idempotent_"+i,!ExportSignature.Apply(bitmap));
                                }
                        }
                    }
                    // Force image copy even after text selection; check both standard bitmap and PNG payload.
                    pin.anchor=pin.end=0;
                    Message msg=Message.Create(pin.Handle,0x0100,new IntPtr((int)Keys.C),IntPtr.Zero);
                    Check("force_image_copy_shortcut",pin.ProcessCmdKey(ref msg,Keys.Control|Keys.Shift|Keys.C));
                    Check("clipboard_png_present",Clipboard.GetDataObject().GetDataPresent("PNG",false));
                    using(var lastCopy=Clipboard.GetImage())
                    {if(lastCopy==null)Check("force_image_signature",false);else using(var bmp=new Bitmap(lastCopy))Check("force_image_signature",ExportSignature.HasSignature(bmp));}
                    string path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"SnapLite-pin-"+Guid.NewGuid().ToString("N")+".png");
                    try
                    {
                        ExportSignature.Save(pin.image,path);
                        using(var saved=(Bitmap)Image.FromFile(path))
                        {
                            Check("saved_dimensions",saved.Size==raw.Size);
                            Check("saved_signature",ExportSignature.HasSignature(saved));
                            Check("saved_idempotent",!ExportSignature.Apply(saved));
                        }
                    }
                    finally{if(System.IO.File.Exists(path))System.IO.File.Delete(path);}
                    Check("raw_unmodified",!ExportSignature.HasSignature(raw));
                }
            }
            detail=string.Join("\n",checks);
            return ok;
        }
        protected override void Dispose(bool disposing)
        {
            bool release = disposing && !closed;
            if (release){closed=true;if(tipTimer!=null){tipTimer.Stop();tipTimer.Dispose();tipTimer=null;}}
            if(release&&menu!=null){menu.Close();ContextMenuStrip=null;}
            base.Dispose(disposing);
            if(release)
            {
                image.Dispose();
                if(menu!=null)
                {
                    foreach(ToolStripItem item in menu.Items){var bitmap=item.Image;item.Image=null;bitmap?.Dispose();}
                    menu.Dispose();
                }
                menuFont?.Dispose();
            }
        }
    }
    static class TextUtil{internal static char LastChar(this string s){return s[s.Length-1];}}
}
