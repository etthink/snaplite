using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SnapLite
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            string report = args.Length == 2 ? args[1] : null;
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                if (report != null && args[0] == "--ocr-smoke-test")
                { Environment.ExitCode = LocalOcr.SmokeTest(report); return; }
                if (report != null && args[0] == "--ui-smoke-test")
                { using (var app = new TrayApp(null, report)) Application.Run(app); return; }

                bool first;
                using (var mutex = new Mutex(true, @"Local\SnapLite_v03", out first))
                using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SnapLite_v03_Show"))
                {
                    if (!first) { wake.Set(); return; }
                    Log.Write("Start " + Application.ExecutablePath);
                    using (var app = new TrayApp(wake, null)) Application.Run(app);
                    mutex.ReleaseMutex();
                }
            }
            catch (Exception ex)
            {
                Log.Write(ex.ToString());
                Environment.ExitCode = 1;
                if (report != null) { try { File.WriteAllText(report, ex.ToString()); } catch {} return; }
                MessageBox.Show("轻截启动失败：" + ex.Message + "\n" + Log.PathName, "轻截", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    static class Log
    {
        internal static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnapLite", "app-v03.log");
        internal static void Write(string text)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathName));
                if (File.Exists(PathName) && new FileInfo(PathName).Length > 256000) File.Delete(PathName);
                File.AppendAllText(PathName, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine);
            }
            catch {}
        }
    }

    static class Win
    {
        internal const int WM_HOTKEY=0x0312, WM_WAKE=0x8002;
        [DllImport("user32.dll", SetLastError=true)] internal static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern IntPtr FindWindow(string cls,string title);
        internal delegate bool EnumProc(IntPtr hwnd,IntPtr p);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumProc callback,IntPtr p);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr h,out Rect r);
        [DllImport("user32.dll")] internal static extern IntPtr GetShellWindow();
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern int GetWindowTextLength(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] internal struct Rect {internal int L,T,R,B;}
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr h,int a,out Rect r,int n);
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr h,int a,out int v,int n);
        internal static Rectangle[] WindowRects(Rectangle desktop)
        {
            var list=new System.Collections.Generic.List<Rectangle>();
            var shell=GetShellWindow();
            EnumWindows((h,p)=>{
                if(h==shell || !IsWindowVisible(h)||IsIconic(h)||GetWindowTextLength(h)==0)return true;
                try {int cloaked;if(DwmGetWindowAttribute(h,14,out cloaked,4)==0&&cloaked!=0)return true;}catch{}
                Rect r;
                try{if(DwmGetWindowAttribute(h,9,out r,16)!=0&&!GetWindowRect(h,out r))return true;}catch{if(!GetWindowRect(h,out r))return true;}
                var b=Rectangle.Intersect(desktop,Rectangle.FromLTRB(r.L,r.T,r.R,r.B));
                if(b.Width>16&&b.Height>16){b.Offset(-desktop.X,-desktop.Y);list.Add(b);}
                return true;
            },IntPtr.Zero);
            return list.ToArray();
        }
    }

    // Stable message-only HWND. It has no visible Form, taskbar button or controller.
    sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        internal event Action<int> Key;
        internal event Action Wake;
        internal HotkeyWindow(){CreateHandle(new CreateParams{Caption="SnapLite.Hotkeys",Parent=new IntPtr(-3)});}
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==Win.WM_HOTKEY){Key?.Invoke(m.WParam.ToInt32());return;}
            if(m.Msg==Win.WM_WAKE){Wake?.Invoke();return;}
            base.WndProc(ref m);
        }
        public void Dispose(){if(Handle!=IntPtr.Zero){Win.UnregisterHotKey(Handle,1);Win.UnregisterHotKey(Handle,2);DestroyHandle();}}
    }

    sealed class TrayApp : ApplicationContext
    {
        readonly HotkeyWindow host;
        readonly string report;
        RegisteredWaitHandle listener;
        NotifyIcon tray;
        Icon icon;
        ContextMenuStrip menu;
        Keys shotKey,pinKey;
        CaptureOverlay overlay;
        bool closing,capturing;
        int shotCount,pinCount;
        System.Windows.Forms.Timer delay,test;
        internal TrayApp(EventWaitHandle wake,string report)
        {
            this.report=report;
            host=new HotkeyWindow();
            host.Key+=id=>{if(id==1)StartCapture();else if(id==2)PinClipboard();};
            host.Wake+=()=>{if(!closing){RebuildTray();Notify("截图 "+Name(shotKey)+" · 贴图 "+Name(pinKey));}};
            shotKey=Register(1,Keys.F7,Keys.Control|Keys.Alt|Keys.X,Keys.F1);
            pinKey=Register(2,Keys.F8,Keys.Control|Keys.Alt|Keys.V,Keys.F3);
            RebuildTray();
            if(wake!=null)listener=ThreadPool.RegisterWaitForSingleObject(wake,(s,t)=>Win.PostMessage(host.Handle,Win.WM_WAKE,IntPtr.Zero,IntPtr.Zero),null,Timeout.Infinite,false);
            if(report!=null)
            {
                Win.PostMessage(host.Handle,Win.WM_HOTKEY,new IntPtr(1),IntPtr.Zero);
                Win.PostMessage(host.Handle,Win.WM_HOTKEY,new IntPtr(2),IntPtr.Zero);
                test=new System.Windows.Forms.Timer{Interval=400};test.Tick+=(s,e)=>RunTest();test.Start();
            }
        }
        static string Name(Keys k)=>k==Keys.None?"未注册":new KeysConverter().ConvertToString(k);
        Keys Register(int id,params Keys[] keys)
        {
            foreach(var k in keys)
            {
                uint m=0x4000;
                if((k&Keys.Control)!=0)m|=2;if((k&Keys.Alt)!=0)m|=1;if((k&Keys.Shift)!=0)m|=4;
                if(Win.RegisterHotKey(host.Handle,id,m,(uint)(k&Keys.KeyCode))){Log.Write("Hotkey "+id+"="+Name(k));return k;}
                Log.Write("Hotkey unavailable "+Name(k)+" error="+Marshal.GetLastWin32Error());
            }
            return Keys.None;
        }
        void ReleaseTray()
        {
            if(tray!=null){tray.Visible=false;tray.Dispose();tray=null;}
            if(menu!=null){menu.Dispose();menu=null;}
            if(icon!=null){icon.Dispose();icon=null;}
        }
        void RebuildTray()
        {
            ReleaseTray();
            using(var original=Icon.ExtractAssociatedIcon(Application.ExecutablePath))icon=(Icon)(original??SystemIcons.Application).Clone();
            menu=new ContextMenuStrip();
            menu.Items.Add("截图  "+Name(shotKey),null,(s,e)=>StartCapture());
            menu.Items.Add("贴图  "+Name(pinKey),null,(s,e)=>PinClipboard());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出",null,(s,e)=>ExitThread());
            tray=new NotifyIcon{Icon=icon,Text="轻截 | "+Name(shotKey)+" 截图 | "+Name(pinKey)+" 贴图",ContextMenuStrip=menu,Visible=true};
            tray.MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left)StartCapture();};
            Log.Write("NotifyIcon requested");
        }
        void Notify(string text){if(tray!=null)tray.ShowBalloonTip(1500,"轻截",text,ToolTipIcon.None);}
        void StartCapture()
        {
            if(report!=null){shotCount++;return;}
            if(closing||capturing)return;
            capturing=true;
            delay=new System.Windows.Forms.Timer{Interval=100};
            delay.Tick+=(s,e)=>{
                delay.Stop();delay.Dispose();delay=null;
                Bitmap bmp=null;
                try
                {
                    var bounds=SystemInformation.VirtualScreen;
                    var windows=Win.WindowRects(bounds);
                    bmp=new Bitmap(bounds.Width,bounds.Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    using(var g=Graphics.FromImage(bmp))g.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size);
                    overlay=new CaptureOverlay(bmp,bounds,windows);
                    bmp=null;
                    overlay.FormClosed+=(a,b)=>{overlay=null;capturing=false;};
                    overlay.Show();overlay.Activate();
                }
                catch(Exception ex){bmp?.Dispose();if(overlay!=null){overlay.Dispose();overlay=null;}capturing=false;Log.Write(ex.ToString());Notify("截图失败："+ex.Message);}
            };
            delay.Start();
        }
        void PinClipboard()
        {
            if(report!=null){pinCount++;return;}
            try
            {
                if(!Clipboard.ContainsImage()){Notify("请先复制图片");return;}
                using(var bmp=Clipboard.GetImage())if(bmp!=null)new PinWindow(new Bitmap(bmp)).Show();
            }
            catch(Exception ex){Log.Write(ex.ToString());Notify("贴图失败："+ex.Message);}
        }
        void RunTest()
        {
            test.Stop();
            try
            {
                bool noMain=Application.OpenForms.Count==0;
                string detail;
                bool flow=CaptureOverlay.SmokeTest(out detail);
                bool ok=noMain&&shotKey!=Keys.None&&pinKey!=Keys.None&&shotCount==1&&pinCount==1&&tray!=null&&flow;
                File.WriteAllText(report,"no_main_window="+noMain+"\nshot_key="+Name(shotKey)+"\npin_key="+Name(pinKey)+
                    "\nwm_hotkey_shot="+shotCount+"\nwm_hotkey_pin="+pinCount+"\nnotifyicon_created="+(tray!=null)+"\n"+detail+"\npass="+ok);
                Environment.ExitCode=ok?0:2;
            }
            catch(Exception ex){File.WriteAllText(report,ex.ToString());Environment.ExitCode=2;}
            ExitThread();
        }
        protected override void ExitThreadCore()
        {
            if(closing)return;closing=true;
            listener?.Unregister(null);
            if(delay!=null){delay.Stop();delay.Dispose();delay=null;}
            if(test!=null){test.Stop();test.Dispose();test=null;}
            var forms=new System.Collections.Generic.List<Form>();
            foreach(Form f in Application.OpenForms)forms.Add(f);
            foreach(var f in forms)f.Close();
            ReleaseTray();host.Dispose();
            base.ExitThreadCore();
        }
    }
}
