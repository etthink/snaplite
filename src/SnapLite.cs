using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SnapLite
{
    #region Win32 / DPI

    static class Native
    {
        public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8;
        public const int WM_HOTKEY = 0x0312;
        public const uint GA_ROOT = 2;
        public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int nIndex);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT r, int size);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Max(0.1f, Math.Min(radius * 2f, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Rectangle VirtualScreen
        {
            get
            {
                int x = GetSystemMetrics(76), y = GetSystemMetrics(77);
                int w = GetSystemMetrics(78), h = GetSystemMetrics(79);
                if (w <= 0 || h <= 0) { var b = SystemInformation.VirtualScreen; return b; }
                return new Rectangle(x, y, w, h);
            }
        }
    }

    #endregion

    #region 程序入口与应用上下文

    static class Program
    {
        public static float Scale = 1f;

        // 单实例保护：同一路径重复启动时只保留一个进程，第二次启动改为唤醒并提示
        const string MutexName = "Local\\SnapLite_SingleInstance";
        internal const string HintEventName = "Local\\SnapLite_ShowHint";
        static Mutex instanceLock;

        [STAThread]
        static void Main()
        {
            bool isFirst;
            instanceLock = new Mutex(true, MutexName, out isFirst);
            if (!isFirst)
            {
                SignalFirstInstance();
                return;
            }

            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); }
            catch { try { Native.SetProcessDPIAware(); } catch { } }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                Scale = Math.Max(1f, g.DpiX / 96f);
            }

            WarmOcr();
            Application.Run(new App());
        }

        // 后台预热本地 OCR 服务，避免首次选字时等待模型加载
        public static void WarmOcr()
        {
            ThreadPool.QueueUserWorkItem(delegate { try { Thread.Sleep(10000); LocalOcr.WarmIfAllowed(); } catch { } });
        }

        // 已有实例在跑：通知它弹一个托盘提示，然后自己退出
        static void SignalFirstInstance()
        {
            try
            {
                using (var ev = EventWaitHandle.OpenExisting(HintEventName))
                {
                    ev.Set();
                }
            }
            catch
            {
                MessageBox.Show("轻截图已经在运行了，图标在任务栏右下角的托盘里（可能折叠在 ^ 中）。",
                    "轻截图", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    class App : ApplicationContext
    {
        public static NotifyIcon Tray;
        static Icon trayIcon;
        readonly HostForm host;
        string shotKey = "未注册", pinKey = "未注册";

        static readonly string[] ShotCands = new string[] {
            "F1|0|112", "F7|0|118", "F9|0|120", "Ctrl+Alt+X|3|88", "Ctrl+Shift+X|6|88", "Ctrl+Alt+F1|3|112" };
        static readonly string[] PinCands = new string[] {
            "F3|0|114", "F8|0|119", "F10|0|121", "Ctrl+Alt+V|3|86", "Ctrl+Alt+P|3|80", "Ctrl+Alt+F2|3|113" };

        public App()
        {
            host = new HostForm();
            IntPtr h = host.Handle;
            // 让宿主窗口真正可见（在屏幕外、透明、无任务栏），否则托盘右键菜单会被系统立刻关闭
            try { host.Show(); host.Visible = true; } catch { }
            shotKey = Register(h, 1, ShotCands);
            pinKey = Register(h, 2, PinCands);
            host.Hotkey += OnHotkey;
            BuildTray();
            StartHintListener();
        }

        // 监听“重复启动”信号：第二次双击 exe 时不再起新进程，只在这里给个提醒
        void StartHintListener()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    using (var ev = new EventWaitHandle(false, EventResetMode.AutoReset, Program.HintEventName))
                    {
                        while (true)
                        {
                            ev.WaitOne();
                            try
                            {
                                if (host != null && host.IsHandleCreated)
                                {
                                    host.BeginInvoke((MethodInvoker)delegate
                                    {
                                        Notify("轻截图已经在运行", "托盘里已经有了（可能折叠在 ^ 中），" + shotKey + " 截图 / " + pinKey + " 贴图");
                                    });
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            });
        }

        static string Register(IntPtr h, int id, string[] cands)
        {
            foreach (var c in cands)
            {
                var p = c.Split('|');
                uint mod, vk;
                if (p.Length < 3) continue;
                if (!uint.TryParse(p[1], out mod) || !uint.TryParse(p[2], out vk)) continue;
                if (Native.RegisterHotKey(h, id, mod, vk)) return p[0];
            }
            return "未注册";
        }

        void OnHotkey(int id)
        {
            if (id == 1) DoShot();
            else if (id == 2) DoPinFromClipboard();
        }

        static void Notify(string title, string text)
        {
            if (Tray == null) return;
            Tray.ShowBalloonTip(2000, title, text, ToolTipIcon.None);
        }

        static string SaveDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "轻截"); }
        }

        static Icon BuildIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (var b = new SolidBrush(Color.FromArgb(0x2B, 0x6C, 0xF0)))
                        g.FillEllipse(b, 0, 0, 31, 31);
                    using (var p = new Pen(Color.White, 2.4f))
                    {
                        p.LineJoin = LineJoin.Round;
                        g.DrawRectangle(p, 8, 11, 16, 12);
                        g.DrawLine(p, 8, 7, 13, 7);
                        g.DrawLine(p, 13, 7, 15, 11);
                    }
                    using (var b2 = new SolidBrush(Color.White)) g.FillEllipse(b2, 13, 14, 6, 6);
                }
                IntPtr h = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(h)) return (Icon)temp.Clone();
                }
                finally { Native.DestroyIcon(h); }
            }
        }

        static DateTime _lastTrayClick = DateTime.MinValue;

        /// <summary>退出：注销热键、释放托盘与识别引擎，然后彻底结束进程（不留后台）</summary>
        void ExitApp()
        {
            try
            {
                Tray.Visible = false;
                Tray.ContextMenuStrip = null;
                Tray.Dispose();
                if (trayIcon != null) { trayIcon.Dispose(); trayIcon = null; }
            }
            catch { }

            try
            {
                Native.UnregisterHotKey(host.Handle, 1);
                Native.UnregisterHotKey(host.Handle, 2);
            }
            catch { }

            try
            {
                var t = new Thread(delegate()
                {
                    try { LocalOcr.Shutdown(); } catch { }
                });
                t.IsBackground = true;
                t.Start();
                t.Join(7000);
            }
            catch { }

            Environment.Exit(0);
        }

        void BuildTray()
        {
            Tray = new NotifyIcon();
            trayIcon = BuildIcon();
            Tray.Icon = trayIcon;
            Tray.Text = "轻截 SnapLite";

            var menu = new ContextMenuStrip();
            menu.Font = new Font("Microsoft YaHei UI", 9f);

            var miShot = new ToolStripMenuItem("截图   " + shotKey);
            miShot.Click += delegate { DoShot(); };
            menu.Items.Add(miShot);

            var miPin = new ToolStripMenuItem("贴图   " + pinKey);
            miPin.Click += delegate { DoPinFromClipboard(); };
            menu.Items.Add(miPin);

            menu.Items.Add(new ToolStripSeparator());

            var miDir = new ToolStripMenuItem("打开保存文件夹");
            miDir.Click += delegate
            {
                try { Directory.CreateDirectory(SaveDir); Process.Start(SaveDir); } catch { }
            };
            menu.Items.Add(miDir);

            var miUnload = new ToolStripMenuItem("释放识别引擎（省内存）");
            miUnload.Click += delegate
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    bool ok = LocalOcr.Shutdown();
                    Notify("已释放识别引擎", ok ? "下次选字会自动重新加载" : "服务未在运行");
                });
            };
            menu.Items.Add(miUnload);

            menu.Items.Add(new ToolStripSeparator());

            var miExit = new ToolStripMenuItem("退出并结束进程");
            miExit.Click += delegate { ExitApp(); };
            menu.Items.Add(miExit);

            // 左键单击图标 = 截图（不用双击）；右键 = 原生弹出菜单
            Tray.ContextMenuStrip = menu;
            Tray.MouseUp += delegate(object s, MouseEventArgs e)
            {
                try
                {
                    if (e.Button != MouseButtons.Left) return;
                    // 双击会被系统拆成两次单击，用时间闸挡掉第二次
                    int guardMs = Math.Max(450, SystemInformation.DoubleClickTime + 50);
                    if ((DateTime.Now - _lastTrayClick).TotalMilliseconds < guardMs) return;
                    _lastTrayClick = DateTime.Now;
                    DoShot();
                }
                catch { }
            };
            Tray.BalloonTipClicked += delegate { };

            Tray.Text = ("轻截 · 截图 " + shotKey + " · 贴图 " + pinKey);
            if (Tray.Text.Length > 62) Tray.Text = "轻截 SnapLite";
            Tray.Visible = true;

            if (shotKey == "未注册" || pinKey == "未注册")
            {
                Notify("热键被占用", "截图/贴图热键都被其他程序占用了，可从托盘菜单点击使用。");
            }
        }

        void DoShot()
        {
            try
            {
                var vs = Native.VirtualScreen;
                var shot = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(shot))
                {
                    g.CopyFromScreen(vs.Left, vs.Top, 0, 0, vs.Size, CopyPixelOperation.SourceCopy);
                }
                var f = new CaptureForm(shot, vs);
                f.Show();
                f.Activate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("截图失败：" + ex.Message, "轻截", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void DoPinFromClipboard()
        {
            try
            {
                if (Clipboard.ContainsImage())
                {
                    var img = Clipboard.GetImage();
                    if (img != null)
                    {
                        var f = new PinForm(new Bitmap(img));
                        f.Show();
                        return;
                    }
                }
                if (Clipboard.ContainsText())
                {
                    string t = Clipboard.GetText();
                    if (t.Length > 0)
                    {
                        var f = new PinForm(RenderText(t));
                        f.Show();
                        return;
                    }
                }
                Notify("贴图", "剪贴板里没有图片或文字。");
            }
            catch (Exception ex)
            {
                Notify("贴图失败", ex.Message);
            }
        }

        static Bitmap RenderText(string text)
        {
            float s = Program.Scale;
            using (var font = new Font("Microsoft YaHei UI", 11f))
            {
                int maxW = (int)(600 * s);
                var lines = text.Replace("\r\n", "\n").Split('\n');
                int w = 0, h = 0;
                var measured = new List<SizeF>();
                using (var bmp = new Bitmap(10, 10))
                using (var g = Graphics.FromImage(bmp))
                {
                    // MeasureString 在给定 maxW 时会计算自动换行后的实际高度。
                    foreach (var ln in lines)
                    {
                        var sz = g.MeasureString(ln.Length == 0 ? " " : ln, font, maxW);
                        measured.Add(sz);
                        if ((int)Math.Ceiling(sz.Width) > w) w = (int)Math.Ceiling(sz.Width);
                        h += (int)Math.Ceiling(sz.Height);
                    }
                }

                int pad = (int)(12 * s);
                var outBmp = new Bitmap(Math.Max(w + pad * 2, 60), Math.Max(h + pad * 2, 40));
                using (var g2 = Graphics.FromImage(outBmp))
                {
                    g2.Clear(Color.White);
                    g2.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                    float y = pad;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        // 绘制框固定为 maxW，与测量时的换行宽度一致；高度按实际行数分配。
                        g2.DrawString(lines[i], font, Brushes.Black, new RectangleF(pad, y, maxW, measured[i].Height + 2f));
                        y += measured[i].Height;
                    }
                }
                return outBmp;
            }
        }
    }

    /// <summary>隐藏消息窗口，接收全局热键</summary>
    class HostForm : Form
    {
        public event Action<int> Hotkey;

        public HostForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            WindowState = FormWindowState.Normal;
            Opacity = 0;
            Size = new Size(1, 1);
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-4000, -4000);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                var h = Hotkey;
                if (h != null) h(id);
                return;
            }
            base.WndProc(ref m);
        }
    }

    #endregion

    #region 截图 + 标注主窗体

    enum ToolMode { None, Rect, Ellipse, Arrow, Pen, Highlight, Mosaic, Text }

    class CaptureForm : Form
    {
        readonly Bitmap screen;
        readonly Rectangle vs;
        readonly float s = Program.Scale;
        readonly Font uiFont;
        readonly Font labelFont;

        bool selecting = true;
        bool mouseDown;
        bool hasSel;
        Point p0;          // 屏幕坐标
        Rectangle sel;     // 屏幕坐标
        Rectangle winHit = Rectangle.Empty;
        readonly List<Rectangle> winRects = new List<Rectangle>();

        Bitmap working;
        readonly List<Bitmap> history = new List<Bitmap>();
        readonly List<Point> path = new List<Point>();

        ToolMode tool = ToolMode.None;
        Color curColor = Color.FromArgb(0xE8, 0x3B, 0x3B);
        int lineW;

        class BarItem
        {
            public int W;
            public string Icon;
            public string Tip;
            public ToolMode Tool = ToolMode.None;
            public Color Swatch = Color.Empty;
            public Action Act;
            public Rectangle Bounds;
        }

        readonly List<BarItem> barItems = new List<BarItem>();
        Rectangle barRect = Rectangle.Empty;
        int hoverIndex = -1;

        public CaptureForm(Bitmap shot, Rectangle virtScreen)
        {
            screen = shot;
            vs = virtScreen;
            lineW = (int)Math.Round(3 * s);
            uiFont = new Font("Microsoft YaHei UI", 9f * Math.Min(s, 1.6f));
            labelFont = new Font("Microsoft YaHei UI", 9f * Math.Min(s, 1.6f));

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = vs;
            TopMost = true;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            BackColor = Color.Black;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            CollectWindows();
        }

        void CollectWindows()
        {
            winRects.Clear();
            uint myPid = (uint)Process.GetCurrentProcess().Id;
            int sz = Marshal.SizeOf(typeof(Native.RECT));
            Native.EnumWindows(delegate (IntPtr h, IntPtr lp)
            {
                try
                {
                    if (!Native.IsWindowVisible(h)) return true;
                    uint pid;
                    Native.GetWindowThreadProcessId(h, out pid);
                    if (pid == myPid) return true;
                    Native.RECT r;
                    if (Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out r, sz) != 0)
                    {
                        if (!Native.GetWindowRect(h, out r)) return true;
                    }
                    int w = r.Right - r.Left, hh = r.Bottom - r.Top;
                    if (w < 16 || hh < 16) return true;
                    var rect = new Rectangle(r.Left, r.Top, w, hh);
                    if (!rect.IntersectsWith(vs)) return true;
                    winRects.Add(rect);
                }
                catch { }
                return true;
            }, IntPtr.Zero);
        }

        Rectangle HitWindow(Point p)
        {
            Rectangle best = Rectangle.Empty;
            long area = long.MaxValue;
            for (int i = 0; i < winRects.Count; i++)
            {
                var r = winRects[i];
                if (r.Contains(p))
                {
                    long a = (long)r.Width * r.Height;
                    if (a < area) { area = a; best = r; }
                }
            }
            return best;
        }

        Point ToClientPt(Point screenPt)
        {
            return new Point(screenPt.X - vs.X, screenPt.Y - vs.Y);
        }

        Rectangle ToClientRect(Rectangle r)
        {
            return new Rectangle(r.X - vs.X, r.Y - vs.Y, r.Width, r.Height);
        }

        Point ToScreenPt(Point clientPt)
        {
            return new Point(clientPt.X + vs.X, clientPt.Y + vs.Y);
        }

        Point ToLocal(Point screenPt)
        {
            return new Point(screenPt.X - sel.X, screenPt.Y - sel.Y);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            Focus();
        }

        #region 绘制

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(screen, 0, 0, Width, Height);

            if (selecting)
            {
                using (var dim = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
                    g.FillRectangle(dim, 0, 0, Width, Height);

                if (!mouseDown && winHit != Rectangle.Empty)
                {
                    var r = ToClientRect(winHit);
                    using (var b = new SolidBrush(Color.FromArgb(50, 0x2B, 0x6C, 0xF0)))
                        g.FillRectangle(b, r);
                    using (var p = new Pen(Color.FromArgb(0x2B, 0x6C, 0xF0), 2 * s))
                        g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                }

                if (hasSel && sel.Width > 0 && sel.Height > 0)
                {
                    var r = ToClientRect(sel);
                    var st = g.Save();
                    g.SetClip(r);
                    g.DrawImage(screen, 0, 0, Width, Height);
                    g.Restore(st);
                    using (var p = new Pen(Color.White, 1.4f))
                        g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                    for (int i = 0; i < 4; i++)
                    {
                        float hx = (i % 2 == 0) ? r.Left : r.Right;
                        float hy = (i < 2) ? r.Top : r.Bottom;
                        g.FillRectangle(Brushes.White, hx - 3 * s, hy - 3 * s, 6 * s, 6 * s);
                    }
                }
            }
            else
            {
                var r = ToClientRect(sel);
                using (var dim = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                {
                    using (var reg = new Region(new Rectangle(0, 0, Width, Height)))
                    {
                        reg.Exclude(r);
                        g.FillRegion(dim, reg);
                    }
                }
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(working, r);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;

                DrawPreview(g);

                using (var p = new Pen(Color.FromArgb(0x2B, 0x6C, 0xF0), 1.4f))
                    g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);

                DrawBar(g);
            }
        }

        Pen MakePen(Color c, int w, bool dashed)
        {
            var p = new Pen(c, w);
            p.LineJoin = LineJoin.Round;
            p.StartCap = LineCap.Round;
            p.EndCap = LineCap.Round;
            if (dashed) p.DashStyle = DashStyle.Dash;
            return p;
        }

        void DrawPreview(Graphics g)
        {
            if (!mouseDown || tool == ToolMode.None || path.Count == 0) return;
            var origin = ToClientRect(sel).Location;
            Point a = new Point(path[0].X + origin.X, path[0].Y + origin.Y);
            Point b = new Point(path[path.Count - 1].X + origin.X, path[path.Count - 1].Y + origin.Y);

            switch (tool)
            {
                case ToolMode.Rect:
                    using (var p = MakePen(curColor, lineW, true)) g.DrawRectangle(p, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                    break;
                case ToolMode.Ellipse:
                    using (var p = MakePen(curColor, lineW, true)) g.DrawEllipse(p, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                    break;
                case ToolMode.Arrow:
                    using (var p = MakePen(curColor, lineW, true)) DrawArrow(g, p, a, b);
                    break;
                case ToolMode.Pen:
                    using (var p = MakePen(curColor, lineW, false)) DrawPath(g, p, origin);
                    break;
                case ToolMode.Highlight:
                    using (var p = MakePen(Color.FromArgb(90, curColor), (int)(lineW * 4.5f), false)) DrawPath(g, p, origin);
                    break;
                case ToolMode.Mosaic:
                    using (var p = MakePen(Color.White, 1, true)) g.DrawRectangle(p, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                    break;
                case ToolMode.Text:
                    break;
            }
        }

        void DrawPath(Graphics g, Pen p, Point origin)
        {
            if (path.Count < 2) return;
            var pts = new Point[path.Count];
            for (int i = 0; i < path.Count; i++) pts[i] = new Point(path[i].X + origin.X, path[i].Y + origin.Y);
            g.DrawLines(p, pts);
        }

        static void DrawArrow(Graphics g, Pen p, Point a, Point b)
        {
            double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
            float len = (float)Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            if (len < 2) return;
            float head = Math.Min(len * 0.45f, p.Width * 4.2f + 6);
            float spread = (float)(Math.PI / 7);
            var p1 = new PointF((float)(b.X - head * Math.Cos(ang - spread)), (float)(b.Y - head * Math.Sin(ang - spread)));
            var p2 = new PointF((float)(b.X - head * Math.Cos(ang + spread)), (float)(b.Y - head * Math.Sin(ang + spread)));
            g.DrawLine(p, a, b);
            using (var br = new SolidBrush(p.Color))
            {
                g.FillPolygon(br, new PointF[] { new PointF(b.X, b.Y), p1, p2 });
            }
        }

        #endregion

        #region 鼠标交互

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) { if (!selecting) Close(); return; }

            var sp = ToScreenPt(e.Location);
            if (selecting)
            {
                mouseDown = true;
                p0 = sp;
                path.Clear();
                path.Add(ToLocal(sp));
                hasSel = true;
                sel = new Rectangle(sp.X, sp.Y, 0, 0);
                Invalidate();
            }
            else
            {
                if (BarClick(e.Location)) return;
                if (!sel.Contains(sp))
                {
                    return;
                }
                if (tool == ToolMode.None) return;
                mouseDown = true;
                p0 = sp;
                path.Clear();
                path.Add(ToLocal(sp));
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var sp = ToScreenPt(e.Location);

            if (selecting)
            {
                if (!mouseDown)
                {
                    var w = HitWindow(sp);
                    if (w != winHit) { winHit = w; Invalidate(); }
                    return;
                }
                int x = Math.Min(p0.X, sp.X), y = Math.Min(p0.Y, sp.Y);
                int w2 = Math.Abs(sp.X - p0.X), h2 = Math.Abs(sp.Y - p0.Y);
                sel = new Rectangle(x, y, w2, h2);
                hasSel = true;
                Invalidate();
            }
            else if (mouseDown)
            {
                var lp = ToLocal(sp);
                if (tool == ToolMode.Pen || tool == ToolMode.Highlight)
                {
                    if (path.Count == 0 || Math.Abs(path[path.Count - 1].X - lp.X) + Math.Abs(path[path.Count - 1].Y - lp.Y) > 1)
                        path.Add(lp);
                }
                else
                {
                    if (path.Count == 1) path.Add(lp);
                    else path[path.Count - 1] = lp;
                }
                Invalidate();
            }
            else
            {
                int idx = HitBar(e.Location);
                if (idx == -2) idx = -1;
                if (idx != hoverIndex)
                {
                    hoverIndex = idx;
                    Cursor = (idx >= 0) ? Cursors.Hand : Cursors.Cross;
                    Invalidate();
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            var sp = ToScreenPt(e.Location);

            if (selecting)
            {
                mouseDown = false;
                if (sel.Width >= 6 && sel.Height >= 6)
                {
                    EnterEdit();
                }
                else if (winHit != Rectangle.Empty)
                {
                    sel = winHit;
                    EnterEdit();
                }
                else if (hasSel && sel.Width < 6 && sel.Height < 6)
                {
                    Close();
                }
                Invalidate();
                return;
            }

            if (!mouseDown) return;
            mouseDown = false;
            CommitShape();
        }

        void EnterEdit()
        {
            selecting = false;
            winHit = Rectangle.Empty;
            hasSel = true;
            if (sel.Width < 2 || sel.Height < 2) return;
            working = new Bitmap(sel.Width, sel.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(working))
            {
                g.DrawImage(screen, new Rectangle(0, 0, sel.Width, sel.Height), sel, GraphicsUnit.Pixel);
            }
            BuildBar();
            Invalidate();
        }

        void CommitShape()
        {
            if (working == null || path.Count == 0) { path.Clear(); return; }
            Point a = path[0];
            Point b = path[path.Count - 1];

            if (tool == ToolMode.Text)
            {
                TextInput ti = new TextInput(curColor, s);
                if (ti.ShowDialog(this) == DialogResult.OK && ti.Value.Length > 0)
                {
                    PushHistory();
                    using (var g = Graphics.FromImage(working))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                        using (var f = new Font("Microsoft YaHei UI", 11f * s * 1.4f, FontStyle.Bold))
                        using (var br = new SolidBrush(curColor))
                        {
                            g.DrawString(ti.Value, f, br, a.X, a.Y);
                        }
                    }
                }
                path.Clear();
                Invalidate();
                return;
            }

            int dx = Math.Abs(b.X - a.X), dy = Math.Abs(b.Y - a.Y);
            if (dx < 2 && dy < 2) { path.Clear(); Invalidate(); return; }

            PushHistory();
            using (var g = Graphics.FromImage(working))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                switch (tool)
                {
                    case ToolMode.Rect:
                        using (var p = MakePen(curColor, lineW, false))
                            g.DrawRectangle(p, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), dx, dy);
                        break;
                    case ToolMode.Ellipse:
                        using (var p = MakePen(curColor, lineW, false))
                            g.DrawEllipse(p, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), dx, dy);
                        break;
                    case ToolMode.Arrow:
                        using (var p = MakePen(curColor, lineW, false)) DrawArrow(g, p, a, b);
                        break;
                    case ToolMode.Pen:
                        using (var p = MakePen(curColor, lineW, false))
                        {
                            var pts = new Point[path.Count];
                            for (int i = 0; i < path.Count; i++) pts[i] = path[i];
                            if (pts.Length == 1)
                                using (var dot = new SolidBrush(curColor))
                                    g.FillEllipse(dot, pts[0].X - lineW / 2f, pts[0].Y - lineW / 2f, lineW, lineW);
                            else g.DrawLines(p, pts);
                        }
                        break;
                    case ToolMode.Highlight:
                        using (var p = MakePen(Color.FromArgb(95, curColor), (int)(lineW * 4.5f), false))
                        {
                            var pts = new Point[path.Count];
                            for (int i = 0; i < path.Count; i++) pts[i] = path[i];
                            if (pts.Length > 1) g.DrawLines(p, pts);
                        }
                        break;
                    case ToolMode.Mosaic:
                        ApplyMosaic(g, new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), dx, dy));
                        break;
                }
            }
            path.Clear();
            Invalidate();
        }

        void ApplyMosaic(Graphics g, Rectangle rc)
        {
            rc.Intersect(new Rectangle(0, 0, working.Width, working.Height));
            if (rc.Width < 2 || rc.Height < 2) return;
            int block = Math.Max(6, (int)(10 * s));
            using (var bb = new Bitmap(working))
            {
                for (int y = rc.Top; y < rc.Bottom; y += block)
                {
                    for (int x = rc.Left; x < rc.Right; x += block)
                    {
                        int w = Math.Min(block, rc.Right - x);
                        int h = Math.Min(block, rc.Bottom - y);
                        Color c = AverageColor(bb, new Rectangle(x, y, w, h));
                        using (var br = new SolidBrush(c)) g.FillRectangle(br, x, y, w, h);
                    }
                }
            }
        }

        static Color AverageColor(Bitmap bmp, Rectangle rc)
        {
            long r = 0, gg = 0, b = 0, n = 0;
            int step = Math.Max(1, Math.Min(rc.Width, rc.Height) / 6);
            for (int y = rc.Top; y < rc.Bottom; y += step)
            {
                for (int x = rc.Left; x < rc.Right; x += step)
                {
                    Color c = bmp.GetPixel(x, y);
                    r += c.R; gg += c.G; b += c.B; n++;
                }
            }
            if (n == 0) return Color.Gray;
            return Color.FromArgb((int)(r / n), (int)(gg / n), (int)(b / n));
        }

        void PushHistory()
        {
            try
            {
                history.Add((Bitmap)working.Clone());
                if (history.Count > 25)
                {
                    history[0].Dispose();
                    history.RemoveAt(0);
                }
            }
            catch { }
        }

        void Undo()
        {
            if (history.Count == 0) return;
            var b = history[history.Count - 1];
            history.RemoveAt(history.Count - 1);
            using (var g = Graphics.FromImage(working))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(b, 0, 0, working.Width, working.Height);
                g.CompositingMode = CompositingMode.SourceOver;
            }
            b.Dispose();
            Invalidate();
        }

        #endregion

        #region 工具栏

        readonly List<BarItem> paletteItems = new List<BarItem>();
        Rectangle paletteRect = Rectangle.Empty;
        bool paletteOpen;
        static readonly Color[] PaletteColors = new Color[] {
            Color.FromArgb(0xE8, 0x3B, 0x3B), Color.FromArgb(0xF2, 0xA9, 0x1B),
            Color.FromArgb(0x2E, 0xC1, 0x4E), Color.FromArgb(0x2B, 0x6C, 0xF0),
            Color.White, Color.Black
        };

        void AddButton(string icon, string tip, int w, ToolMode m, Action act)
        {
            BarItem it = new BarItem();
            it.Icon = icon;
            it.Tip = tip;
            it.W = w;
            it.Tool = m;
            it.Act = act;
            barItems.Add(it);
        }

        void BuildBar()
        {
            barItems.Clear();
            paletteItems.Clear();
            paletteOpen = false;
            paletteRect = Rectangle.Empty;
            AddButton("rect", "矩形", 32, ToolMode.Rect, null);
            AddButton("ellipse", "椭圆", 32, ToolMode.Ellipse, null);
            AddButton("arrow", "箭头", 32, ToolMode.Arrow, null);
            AddButton("pen", "画笔", 32, ToolMode.Pen, null);
            AddButton("highlight", "荧光笔", 32, ToolMode.Highlight, null);
            AddButton("mosaic", "马赛克", 32, ToolMode.Mosaic, null);
            AddButton("text", "文字", 32, ToolMode.Text, null);
            AddButton("undo", "撤销", 32, ToolMode.None, delegate { Undo(); });
            AddButton("color", "颜色", 36, ToolMode.None, delegate
            {
                paletteOpen = !paletteOpen;
                hoverIndex = -1;
                LayoutPalette();
                Invalidate();
            });
            AddButton("save", "保存", 32, ToolMode.None, delegate { DoSave(); });
            AddButton("copy", "复制", 32, ToolMode.None, delegate { DoCopy(); });
            AddButton("pin", "贴图", 32, ToolMode.None, delegate { DoPin(); });
            AddButton("cancel", "取消", 32, ToolMode.None, delegate { Close(); });
            foreach (var c in PaletteColors)
            {
                BarItem sw = new BarItem();
                sw.Swatch = c;
                paletteItems.Add(sw);
            }
            LayoutBar();
            SetTool(ToolMode.Rect);
        }

        void LayoutBar()
        {
            int pad = (int)(4 * s);
            int gap = (int)(2 * s);
            int bh = (int)(32 * s);
            int x = pad;
            for (int i = 0; i < barItems.Count; i++)
            {
                BarItem it = barItems[i];
                int w = (int)(it.W * s);
                it.Bounds = new Rectangle(x, pad, w, bh);
                x += w + gap;
            }
            int maxW = x - gap + pad;
            int totalH = bh + pad * 2;

            Rectangle r = ToClientRect(sel);
            int gy = (int)(8 * s);
            int bx = r.X + (r.Width - maxW) / 2;
            int by = r.Bottom + gy;
            if (by + totalH > Height - 2) by = r.Top - totalH - gy;
            if (by < 2) by = Math.Max(2, Math.Min(Height - totalH - 2, r.Bottom - totalH - gy));
            if (bx + maxW > Width - 2) bx = Width - maxW - 2;
            if (bx < 2) bx = 2;

            barRect = new Rectangle(bx, by, maxW, totalH);
            for (int i = 0; i < barItems.Count; i++)
            {
                Rectangle bb = barItems[i].Bounds;
                barItems[i].Bounds = new Rectangle(bb.X + bx, bb.Y + by, bb.Width, bb.Height);
            }
            LayoutPalette();
        }

        void LayoutPalette()
        {
            if (!paletteOpen)
            {
                paletteRect = Rectangle.Empty;
                return;
            }
            int gap = (int)(2 * s);
            int pad = (int)(6 * s);
            int slotW = (int)(34 * s);
            int slotH = (int)(32 * s);
            int w = pad * 2 + slotW * paletteItems.Count + gap * (paletteItems.Count - 1);
            int h = slotH + pad * 2;
            int px = barRect.Right - w;
            if (px < 2) px = 2;
            if (px + w > Width - 2) px = Width - w - 2;
            int py = barRect.Top - h - (int)(6 * s);
            if (py < 2) py = barRect.Bottom + (int)(6 * s);
            if (py + h > Height - 2) py = Math.Max(2, barRect.Top - h - (int)(6 * s));
            paletteRect = new Rectangle(px, py, w, h);
            for (int i = 0; i < paletteItems.Count; i++)
                paletteItems[i].Bounds = new Rectangle(px + pad + i * (slotW + gap), py + pad, slotW, slotH);
        }

        static Color BlendInk(Color c, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B);
        }

        void DrawBarIcon(Graphics g, BarItem it, Color ink)
        {
            float u = s;
            Rectangle b = it.Bounds;
            float x = b.X + (b.Width - 18f * u) / 2f;
            float y = b.Y + (b.Height - 18f * u) / 2f;
            if (it.Icon == "color")
            {
                using (var br = new SolidBrush(curColor))
                    g.FillEllipse(br, x + 2.3f * u, y + 2.3f * u, 13.4f * u, 13.4f * u);
                using (var ring = new Pen(Color.FromArgb(115, 95, 105, 120), 1.1f * u))
                    g.DrawEllipse(ring, x + 2.3f * u, y + 2.3f * u, 13.4f * u, 13.4f * u);
                return;
            }
            using (var pen = new Pen(ink, 1.65f * u))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                switch (it.Icon)
                {
                    case "rect":
                        using (var path = Native.RoundRect(new RectangleF(x + 3.2f * u, y + 4.2f * u, 11.6f * u, 9.8f * u), 1.8f * u))
                            g.DrawPath(pen, path);
                        break;
                    case "ellipse":
                        g.DrawEllipse(pen, x + 3f * u, y + 4.2f * u, 12f * u, 9.8f * u);
                        break;
                    case "arrow":
                        g.DrawLine(pen, x + 4.2f * u, y + 13.8f * u, x + 13.8f * u, y + 4.2f * u);
                        g.DrawLine(pen, x + 13.8f * u, y + 4.2f * u, x + 8.5f * u, y + 4.2f * u);
                        g.DrawLine(pen, x + 13.8f * u, y + 4.2f * u, x + 13.8f * u, y + 9.5f * u);
                        break;
                    case "pen":
                        g.DrawPolygon(pen, new PointF[] {
                            new PointF(x + 3.1f * u, y + 14.9f * u), new PointF(x + 4.9f * u, y + 9.6f * u),
                            new PointF(x + 11.8f * u, y + 2.7f * u), new PointF(x + 15.3f * u, y + 6.2f * u),
                            new PointF(x + 8.4f * u, y + 13.1f * u)
                        });
                        g.DrawLine(pen, x + 10.4f * u, y + 4.1f * u, x + 13.9f * u, y + 7.6f * u);
                        break;
                    case "highlight":
                        using (var soft = new Pen(BlendInk(ink, 105), 5.4f * u))
                        {
                            soft.StartCap = LineCap.Round;
                            soft.EndCap = LineCap.Round;
                            g.DrawLine(soft, x + 5.6f * u, y + 11.4f * u, x + 12.4f * u, y + 4.6f * u);
                        }
                        using (var nib = new Pen(ink, 1.35f * u))
                        {
                            nib.StartCap = LineCap.Round;
                            nib.EndCap = LineCap.Round;
                            g.DrawLine(nib, x + 3.4f * u, y + 14.4f * u, x + 5.8f * u, y + 12f * u);
                        }
                        break;
                    case "mosaic":
                        using (var br = new SolidBrush(ink))
                        {
                            float cell = 3.1f * u, step = 4.05f * u, sx = x + 2.9f * u, sy = y + 3.1f * u;
                            for (int rr = 0; rr < 3; rr++)
                                for (int cc = 0; cc < 3; cc++)
                                    if (((rr + cc) & 1) == 0) g.FillRectangle(br, sx + cc * step, sy + rr * step, cell, cell);
                        }
                        break;
                    case "text":
                        g.DrawLine(pen, x + 4.2f * u, y + 4.2f * u, x + 13.8f * u, y + 4.2f * u);
                        g.DrawLine(pen, x + 9f * u, y + 4.2f * u, x + 9f * u, y + 14.3f * u);
                        g.DrawLine(pen, x + 6.6f * u, y + 14.3f * u, x + 11.4f * u, y + 14.3f * u);
                        break;
                    case "undo":
                        g.DrawArc(pen, x + 3f * u, y + 5f * u, 11f * u, 9f * u, 0f, -180f);
                        g.DrawLine(pen, x + 3f * u, y + 9.5f * u, x + 6.8f * u, y + 6f * u);
                        g.DrawLine(pen, x + 3f * u, y + 9.5f * u, x + 6.8f * u, y + 13f * u);
                        break;
                    case "save":
                        g.DrawLine(pen, x + 9f * u, y + 3f * u, x + 9f * u, y + 11f * u);
                        g.DrawLine(pen, x + 9f * u, y + 11f * u, x + 5.3f * u, y + 7.3f * u);
                        g.DrawLine(pen, x + 9f * u, y + 11f * u, x + 12.7f * u, y + 7.3f * u);
                        g.DrawLine(pen, x + 4.2f * u, y + 12.2f * u, x + 4.2f * u, y + 14.6f * u);
                        g.DrawLine(pen, x + 4.2f * u, y + 14.6f * u, x + 13.8f * u, y + 14.6f * u);
                        g.DrawLine(pen, x + 13.8f * u, y + 14.6f * u, x + 13.8f * u, y + 12.2f * u);
                        break;
                    case "copy":
                        using (var back = Native.RoundRect(new RectangleF(x + 3.2f * u, y + 3.2f * u, 8.6f * u, 10f * u), 1.5f * u))
                            g.DrawPath(pen, back);
                        using (var front = Native.RoundRect(new RectangleF(x + 6.4f * u, y + 5.6f * u, 8.4f * u, 9.6f * u), 1.5f * u))
                        using (var pb = new SolidBrush(Color.FromArgb(248, 250, 252)))
                        {
                            g.FillPath(pb, front);
                            g.DrawPath(pen, front);
                        }
                        break;
                    case "pin":
                        g.DrawEllipse(pen, x + 4.4f * u, y + 2.3f * u, 9.2f * u, 9.2f * u);
                        g.DrawLine(pen, x + 5.8f * u, y + 10.1f * u, x + 9f * u, y + 14.7f * u);
                        g.DrawLine(pen, x + 9f * u, y + 14.7f * u, x + 12.2f * u, y + 10.1f * u);
                        using (var dot = new SolidBrush(ink))
                            g.FillEllipse(dot, x + 7.4f * u, y + 5.3f * u, 3.2f * u, 3.2f * u);
                        break;
                    case "cancel":
                        g.DrawLine(pen, x + 4.5f * u, y + 4.5f * u, x + 13.5f * u, y + 13.5f * u);
                        g.DrawLine(pen, x + 13.5f * u, y + 4.5f * u, x + 4.5f * u, y + 13.5f * u);
                        break;
                }
            }
        }

        void DrawPalette(Graphics g)
        {
            if (!paletteOpen || paletteRect.Width <= 0) return;
            using (var path = Native.RoundRect(paletteRect, 6f * s))
            using (var bg = new SolidBrush(Color.FromArgb(246, 250, 250, 252)))
                g.FillPath(bg, path);
            for (int i = 0; i < paletteItems.Count; i++)
            {
                BarItem sw = paletteItems[i];
                bool over = hoverIndex == 100 + i;
                if (over)
                {
                    RectangleF hb = new RectangleF(sw.Bounds.X + 1, sw.Bounds.Y + 1, sw.Bounds.Width - 2, sw.Bounds.Height - 2);
                    using (var hp = Native.RoundRect(hb, 5f * s))
                    using (var hs = new SolidBrush(Color.FromArgb(205, 228, 237, 252)))
                        g.FillPath(hs, hp);
                }
                float d = 15f * s;
                float cx = sw.Bounds.X + sw.Bounds.Width / 2f, cy = sw.Bounds.Y + sw.Bounds.Height / 2f;
                using (var sb = new SolidBrush(sw.Swatch))
                    g.FillEllipse(sb, cx - d / 2f, cy - d / 2f, d, d);
                bool on = sw.Swatch.ToArgb() == curColor.ToArgb();
                using (var ring = new Pen(on ? Color.FromArgb(0x2B, 0x6C, 0xF0) : Color.FromArgb(105, 130, 140, 155), on ? 2f * s : 1f * s))
                    g.DrawEllipse(ring, cx - d / 2f - (on ? 1.8f * s : 0), cy - d / 2f - (on ? 1.8f * s : 0), d + (on ? 3.6f * s : 0), d + (on ? 3.6f * s : 0));
            }
        }

        void DrawBar(Graphics g)
        {
            if (barRect.Width <= 0 || barRect.Height <= 0) return;
            var oldMode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Native.RoundRect(barRect, 6f * s))
            using (var bgb = new SolidBrush(Color.FromArgb(246, 250, 250, 252)))
                g.FillPath(bgb, path);
            for (int i = 0; i < barItems.Count; i++)
            {
                BarItem it = barItems[i];
                bool active = it.Tool != ToolMode.None && it.Tool == tool;
                bool hover = i == hoverIndex;
                if (active || hover)
                {
                    RectangleF hb = new RectangleF(it.Bounds.X + 1, it.Bounds.Y + 1, it.Bounds.Width - 2, it.Bounds.Height - 2);
                    using (var hp = Native.RoundRect(hb, 5f * s))
                    using (var hs = new SolidBrush(active ? Color.FromArgb(225, 228, 237, 250) : Color.FromArgb(190, 236, 239, 244)))
                        g.FillPath(hs, hp);
                }
                Color ink = active ? Color.FromArgb(0x2B, 0x6C, 0xF0) : (hover ? Color.FromArgb(38, 42, 50) : Color.FromArgb(82, 88, 98));
                if (it.Icon == "undo" && history.Count == 0) ink = Color.FromArgb(175, 180, 188);
                DrawBarIcon(g, it, ink);
            }
            DrawPalette(g);
            g.SmoothingMode = oldMode;
        }

        int HitBar(Point clientPt)
        {
            if (paletteOpen)
            {
                for (int i = 0; i < paletteItems.Count; i++)
                    if (paletteItems[i].Bounds.Contains(clientPt)) return 100 + i;
                if (paletteRect.Contains(clientPt)) return -1;
            }
            if (barRect.Width <= 0 || !barRect.Contains(clientPt)) return -2;
            for (int i = 0; i < barItems.Count; i++)
                if (barItems[i].Bounds.Contains(clientPt)) return i;
            return -1;
        }

        bool BarClick(Point clientPt)
        {
            if (paletteOpen && !paletteRect.Contains(clientPt) && !barRect.Contains(clientPt))
            {
                paletteOpen = false;
                paletteRect = Rectangle.Empty;
                hoverIndex = -1;
                Invalidate();
                return true;
            }
            int idx = HitBar(clientPt);
            if (idx == -2) return false;
            if (idx < 0)
            {
                if (paletteOpen) { paletteOpen = false; paletteRect = Rectangle.Empty; hoverIndex = -1; Invalidate(); }
                return true;
            }
            if (idx >= 100)
            {
                curColor = paletteItems[idx - 100].Swatch;
                paletteOpen = false;
                paletteRect = Rectangle.Empty;
                hoverIndex = -1;
                Invalidate();
                return true;
            }
            BarItem it = barItems[idx];
            if (paletteOpen && it.Icon != "color") { paletteOpen = false; paletteRect = Rectangle.Empty; }
            if (it.Tool != ToolMode.None) { SetTool(it.Tool); return true; }
            if (it.Act != null) it.Act();
            return true;
        }

        void SetTool(ToolMode m)
        {
            tool = m;
            paletteOpen = false;
            paletteRect = Rectangle.Empty;
            hoverIndex = -1;
            Cursor = Cursors.Cross;
            Invalidate();
        }

        #endregion

        #region 输出动作

        Bitmap Snapshot()
        {
            if (working == null) return null;
            return (Bitmap)working.Clone();
        }

        void PushToast(string text)
        {
            if (App.Tray != null)
            {
                App.Tray.ShowBalloonTip(1500, "轻截", text, ToolTipIcon.None);
            }
        }

        void DoSave()
        {
            try
            {
                var img = Snapshot();
                if (img == null) return;
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "轻截");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "Screenshot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                img.Save(file, ImageFormat.Png);
                try { Clipboard.SetImage(img); } catch { }
                PushToast("已保存并复制：" + Path.GetFileName(file));
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("保存失败：" + ex.Message, "轻截");
            }
        }

        void DoCopy()
        {
            try
            {
                var img = Snapshot();
                if (img == null) return;
                Clipboard.SetImage(img);
                PushToast("已复制到剪贴板");
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("复制失败：" + ex.Message, "轻截");
            }
        }

        void DoPin()
        {
            var img = Snapshot();
            if (img == null) return;
            var f = new PinForm(img);
            f.Show();
            Close();
        }

        void DoOcr()
        {
            var img = Snapshot();
            if (img == null) return;
            var f = new OcrForm(img);
            f.Show();
            Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                if (!selecting && tool != ToolMode.None && mouseDown == false)
                {
                    Close();
                }
                else Close();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Z)) { Undo(); return true; }
            if (keyData == (Keys.Control | Keys.S)) { DoSave(); return true; }
            if (keyData == (Keys.Control | Keys.C)) { DoCopy(); return true; }
            if (keyData == (Keys.Control | Keys.T)) { DoPin(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (screen != null) screen.Dispose(); } catch { }
                try { if (working != null) working.Dispose(); } catch { }
                try { foreach (var b in history) b.Dispose(); } catch { }
                try { uiFont.Dispose(); labelFont.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }

        #endregion
    }

    #endregion

    #region 文字输入框

    class TextInput : Form
    {
        public string Value = "";
        readonly TextBox box;

        public TextInput(Color color, float s)
        {
            Text = "输入文字";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9.5f);
            ClientSize = new Size((int)(400 * s), (int)(110 * s));

            box = new TextBox();
            box.Multiline = true;
            box.Font = new Font("Microsoft YaHei UI", 11f * s);
            box.ForeColor = color;
            box.Bounds = new Rectangle((int)(12 * s), (int)(12 * s), (int)(376 * s), (int)(50 * s));
            Controls.Add(box);

            var ok = new Button();
            ok.Text = "确定";
            ok.Bounds = new Rectangle((int)(244 * s), (int)(70 * s), (int)(70 * s), (int)(28 * s));
            ok.DialogResult = DialogResult.OK;
            Controls.Add(ok);

            var cancel = new Button();
            cancel.Text = "取消";
            cancel.Bounds = new Rectangle((int)(320 * s), (int)(70 * s), (int)(70 * s), (int)(28 * s));
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
            box.KeyDown += delegate (object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && !e.Shift) { DialogResult = DialogResult.OK; Close(); }
            };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            box.Focus();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Value = box.Text.Trim();
            base.OnFormClosing(e);
        }
    }

    #endregion

    #region 贴图窗口

    class PinForm : Form
    {
        readonly Bitmap img;
        readonly float s = Program.Scale;
        bool dragging;
        Point dragOffset;
        float zoom = 1f;

        // 文字层：贴图弹出后自动识别，鼠标指上去即 I 型光标，直接拖选
        List<OcrItem> ocrItems;
        List<List<Cell>> lines;
        bool ocrLoading;
        bool textSel = true;
        Cell anchor;
        Cell current;
        bool selDrag;
        bool hasSel;

        // 文本菜单
        bool menuOn;
        Rectangle menuRect;
        int menuHover = -1;
        static readonly string[] MenuItems = new string[] { "复制", "全部", "关闭" };

        string tip;
        DateTime tipAt;
        System.Windows.Forms.Timer tipTimer;

        class Cell
        {
            public int Line;
            public int Flat;
            public RectangleF Rect;
            public string Ch;
            public bool WordStart;
        }

        public PinForm(Bitmap bmp)
        {
            img = bmp;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            BackColor = Color.Black;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            float maxW = Screen.PrimaryScreen.WorkingArea.Width * 0.9f;
            float maxH = Screen.PrimaryScreen.WorkingArea.Height * 0.9f;
            float k = 1f;
            if (img.Width > maxW) k = Math.Min(k, maxW / img.Width);
            if (img.Height > maxH) k = Math.Min(k, maxH / img.Height);
            zoom = k;
            ClientSize = new Size(Math.Max((int)(img.Width * k), 20), Math.Max((int)(img.Height * k), 20));

            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int x = Cursor.Position.X - ClientSize.Width / 2;
            int y = Cursor.Position.Y - ClientSize.Height / 2;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            if (x + Width > wa.Right) x = wa.Right - Width;
            if (y + Height > wa.Bottom) y = wa.Bottom - Height;
            Location = new Point(x, y);

            Cursor = Cursors.SizeAll;
            BuildMenu();
            Shown += delegate { StartOcr(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        void BuildMenu()
        {
            var m = new ContextMenuStrip();
            m.Font = new Font("Microsoft YaHei UI", 9f);

            var copy = new ToolStripMenuItem("复制图像");
            copy.Click += delegate { try { Clipboard.SetImage(img); } catch { } };
            m.Items.Add(copy);

            var copyText = new ToolStripMenuItem("复制全部文字  Shift+C");
            copyText.Click += delegate { CopyAll(); };
            m.Items.Add(copyText);

            m.Items.Add(new ToolStripSeparator());

            var sel = new ToolStripMenuItem("文本可选择  E");
            sel.Checked = textSel;
            sel.Click += delegate { textSel = !textSel; sel.Checked = textSel; hasSel = false; menuOn = false; Cursor = Cursors.SizeAll; ShowTip(textSel ? "可选中文字" : "已关闭文字选择"); Invalidate(); };
            m.Items.Add(sel);

            var save = new ToolStripMenuItem("保存为 PNG");
            save.Click += delegate
            {
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "轻截");
                    Directory.CreateDirectory(dir);
                    string f2 = Path.Combine(dir, "Pin_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                    img.Save(f2, ImageFormat.Png);
                    if (App.Tray != null) App.Tray.ShowBalloonTip(1500, "轻截", "已保存：" + Path.GetFileName(f2), ToolTipIcon.None);
                }
                catch (Exception ex) { MessageBox.Show("保存失败：" + ex.Message, "轻截"); }
            };
            m.Items.Add(save);

            m.Items.Add(new ToolStripSeparator());

            var reset = new ToolStripMenuItem("还原大小");
            reset.Click += delegate { SetZoom(1f); };
            m.Items.Add(reset);

            var op = new ToolStripMenuItem("不透明度");
            int[] vals = new int[] { 100, 85, 70, 50 };
            foreach (var v in vals)
            {
                int vv = v;
                var item = new ToolStripMenuItem(vv + "%");
                item.Click += delegate { Opacity = vv / 100.0; };
                op.DropDownItems.Add(item);
            }
            m.Items.Add(op);

            m.Items.Add(new ToolStripSeparator());

            var close = new ToolStripMenuItem("关闭贴图");
            close.Click += delegate { Close(); };
            m.Items.Add(close);

            ContextMenuStrip = m;
        }

        void SetZoom(float z)
        {
            if (z < 0.1f) z = 0.1f;
            if (z > 4f) z = 4f;
            zoom = z;
            ClientSize = new Size(Math.Max((int)(img.Width * zoom), 12), Math.Max((int)(img.Height * zoom), 12));
            Invalidate();
        }

        #region 文字层

        static bool WordChar(char c)
        {
            return c < 128 && (char.IsLetterOrDigit(c) || c == '%' || c == '.' || c == ')' || c == ']' || c == '/');
        }

        void BuildTextModel()
        {
            lines = new List<List<Cell>>();
            if (ocrItems == null || ocrItems.Count == 0) return;

            var sorted = new List<OcrItem>(ocrItems);
            sorted.Sort(delegate (OcrItem a, OcrItem b)
            {
                float ay = a.Bounds.Y + a.Bounds.Height / 2f;
                float by = b.Bounds.Y + b.Bounds.Height / 2f;
                float tol = Math.Max(a.Bounds.Height, b.Bounds.Height) * 0.6f;
                if (Math.Abs(ay - by) > tol) return ay.CompareTo(by);
                return a.Bounds.X.CompareTo(b.Bounds.X);
            });

            int flat = 0;
            List<Cell> cur = null;
            float lastY = float.MinValue;
            foreach (var it in sorted)
            {
                string t = it.Text == null ? "" : it.Text.Trim();
                if (t.Length == 0) continue;
                RectangleF b = it.Bounds;
                if (b.Width <= 0.5f || b.Height <= 0.5f) continue;
                float cy = b.Y + b.Height / 2f;
                if (cur == null || Math.Abs(cy - lastY) > b.Height * 0.6f)
                {
                    cur = new List<Cell>();
                    lines.Add(cur);
                    lastY = cy;
                }
                float cw = b.Width / t.Length;
                for (int i = 0; i < t.Length; i++)
                {
                    Cell c = new Cell();
                    c.Line = lines.Count - 1;
                    c.Flat = flat++;
                    float cx = b.X + cw * i;
                    float cwid = (i == t.Length - 1) ? (b.Right - cx) : cw;
                    c.Rect = new RectangleF(cx, b.Y, cwid, b.Height);
                    c.Ch = t.Substring(i, 1);
                    c.WordStart = (i == 0);
                    cur.Add(c);
                }
            }
        }

        Cell HitCell(PointF p)
        {
            if (lines == null) return null;
            for (int li = 0; li < lines.Count; li++)
            {
                var ln = lines[li];
                for (int i = 0; i < ln.Count; i++)
                {
                    RectangleF r = ln[i].Rect;
                    r.Inflate(1.5f, 1.5f);
                    if (p.X >= r.Left && p.X <= r.Right && p.Y >= r.Top && p.Y <= r.Bottom) return ln[i];
                }
            }
            return null;
        }

        int SelA()
        {
            if (anchor == null || current == null) return int.MaxValue;
            return Math.Min(anchor.Flat, current.Flat);
        }

        int SelB()
        {
            if (anchor == null || current == null) return int.MinValue;
            return Math.Max(anchor.Flat, current.Flat);
        }

        RectangleF SelBounds()
        {
            float x1 = float.MaxValue, y1 = float.MaxValue, x2 = float.MinValue, y2 = float.MinValue;
            if (lines == null || !hasSel) return RectangleF.Empty;
            int a = SelA(), b = SelB();
            foreach (var ln in lines)
                foreach (var c in ln)
                {
                    if (c.Flat < a || c.Flat > b) continue;
                    if (c.Rect.Left < x1) x1 = c.Rect.Left;
                    if (c.Rect.Top < y1) y1 = c.Rect.Top;
                    if (c.Rect.Right > x2) x2 = c.Rect.Right;
                    if (c.Rect.Bottom > y2) y2 = c.Rect.Bottom;
                }
            if (x2 < x1) return RectangleF.Empty;
            return ImgToClient(new RectangleF(x1, y1, x2 - x1, y2 - y1));
        }

        string SelText()
        {
            if (!hasSel || lines == null || anchor == null || current == null) return "";
            int a = SelA(), b = SelB();
            var sb = new StringBuilder();
            Cell prev = null;
            foreach (var ln in lines)
                foreach (var c in ln)
                {
                    if (c.Flat < a || c.Flat > b) continue;
                    if (prev != null)
                    {
                        if (c.Line != prev.Line) sb.Append("\r\n");
                        else if (c.WordStart && WordChar(prev.Ch[0]) && WordChar(c.Ch[0])) sb.Append(' ');
                    }
                    sb.Append(c.Ch);
                    prev = c;
                }
            return sb.ToString();
        }

        string AllText()
        {
            if (lines == null) return "";
            var sb = new StringBuilder();
            for (int li = 0; li < lines.Count; li++)
            {
                if (li > 0) sb.Append("\r\n");
                Cell prev = null;
                foreach (var c in lines[li])
                {
                    if (prev != null && c.WordStart && WordChar(prev.Ch[0]) && WordChar(c.Ch[0])) sb.Append(' ');
                    sb.Append(c.Ch);
                    prev = c;
                }
            }
            return sb.ToString();
        }

        void StartOcr()
        {
            if (ocrLoading || ocrItems != null) return;
            ocrLoading = true;
            tip = "正在识别文字…";
            tipAt = DateTime.Now;
            Cursor = Cursors.AppStarting;
            Invalidate();
            var bmp = (Bitmap)img.Clone();
            ThreadPool.QueueUserWorkItem(delegate
            {
                int ms = 0;
                string err = null;
                List<OcrItem> list = null;
                try { list = LocalOcr.RecognizeItems(bmp, out ms, out err); }
                catch (Exception ex) { err = ex.Message; }
                try { bmp.Dispose(); } catch { }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        ocrLoading = false;
                        ocrItems = list;
                        BuildTextModel();
                        if (list == null) ShowTip("文字识别不可用：" + (err ?? "未知错误"));
                        else if (lines == null || lines.Count == 0) ShowTip("图里没有识别到文字");
                        else ShowTip("文字可直接拖选，Alt+拖动移动贴图");
                        UpdateCursorFromMouse();
                        Invalidate();
                    });
                }
                catch { }
            });
        }

        #endregion

        #region 文本菜单

        void ShowMenu()
        {
            int itemW = (int)(44 * s);
            int h = (int)(26 * s);
            int w = itemW * MenuItems.Length + (int)(4 * s);
            RectangleF sel = SelBounds();
            int x = (int)sel.Right + (int)(4 * s);
            int y = (int)sel.Bottom + (int)(4 * s);
            if (x + w > ClientSize.Width - 2) x = Math.Max(2, (int)sel.Right - w);
            if (y + h > ClientSize.Height - 2) y = Math.Max(2, (int)sel.Top - h - (int)(4 * s));
            if (x < 2) x = 2;
            if (y < 2) y = 2;
            menuRect = new Rectangle(x, y, w, h);
            menuOn = true;
            menuHover = -1;
            Invalidate();
        }

        int MenuHit(Point p)
        {
            if (!menuOn || !menuRect.Contains(p)) return -1;
            int itemW = (int)(44 * s);
            int idx = (p.X - menuRect.X - (int)(2 * s)) / Math.Max(1, itemW);
            if (idx < 0 || idx >= MenuItems.Length) return -1;
            return idx;
        }

        void MenuClick(int idx)
        {
            menuOn = false;
            menuHover = -1;
            if (idx == 0) CopySel();
            else if (idx == 1) CopyAll();
            else if (idx == 2) { Close(); return; }
            Invalidate();
        }

        void DrawMenu(Graphics g)
        {
            if (!menuOn) return;
            var oldMode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = Native.RoundRect(menuRect, 5f * s))
            using (var b = new SolidBrush(Color.FromArgb(246, 250, 250, 252)))
                g.FillPath(b, shape);
            var old = g.TextRenderingHint;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            int itemW = (int)(44 * s);
            using (var f = new Font("Microsoft YaHei UI", 9f))
            using (var sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                for (int i = 0; i < MenuItems.Length; i++)
                {
                    RectangleF r = new RectangleF(menuRect.X + (int)(2 * s) + itemW * i + 1, menuRect.Y + (int)(2 * s) + 1, itemW - 2, menuRect.Height - (int)(4 * s) - 2);
                    if (i == menuHover)
                    {
                        using (var hp = Native.RoundRect(r, 4f * s))
                        using (var hb = new SolidBrush(Color.FromArgb(225, 228, 237, 250)))
                            g.FillPath(hb, hp);
                    }
                    using (var fb = new SolidBrush(i == menuHover ? Color.FromArgb(0x2B, 0x6C, 0xF0) : Color.FromArgb(72, 78, 88)))
                        g.DrawString(MenuItems[i], f, fb, r, sf);
                }
            }
            g.TextRenderingHint = old;
            g.SmoothingMode = oldMode;
        }

        #endregion

        void CopySel()
        {
            string t = SelText();
            if (t.Length == 0) { ShowTip("没有选中文字"); return; }
            try { Clipboard.SetText(t); ShowTip("已复制 " + t.Length + " 字"); }
            catch (Exception ex) { ShowTip("复制失败：" + ex.Message); }
        }

        void CopyAll()
        {
            if (ocrLoading) { ShowTip("正在识别，稍等一下"); return; }
            string t = AllText();
            if (t.Length == 0) { ShowTip("图里没有识别到文字"); return; }
            try { Clipboard.SetText(t); ShowTip("已复制全部 " + t.Length + " 字"); }
            catch (Exception ex) { ShowTip("复制失败：" + ex.Message); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = zoom >= 1f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(img, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));

            if (hasSel && lines != null)
            {
                int a = SelA(), b = SelB();
                using (var br = new SolidBrush(Color.FromArgb(96, 0x2B, 0x6C, 0xF0)))
                    foreach (var ln in lines)
                        foreach (var c in ln)
                            if (c.Flat >= a && c.Flat <= b) g.FillRectangle(br, ImgToClient(c.Rect));
            }

            using (var p = new Pen(Color.FromArgb(0x2B, 0x6C, 0xF0), 1))
                g.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);

            DrawMenu(g);

            if (tip != null && tip.Length > 0)
            {
                using (var f = new Font("Microsoft YaHei UI", 7.5f))
                {
                    var sz = g.MeasureString(tip, f);
                    float pad = 5f * s;
                    var rc = new RectangleF(6f * s, 6f * s, sz.Width + pad * 2f, sz.Height + pad);
                    using (var br = new SolidBrush(Color.FromArgb(215, 18, 18, 18)))
                        g.FillRectangle(br, rc);
                    using (var br = new SolidBrush(Color.White))
                        g.DrawString(tip, f, br, rc.X + pad, rc.Y + pad / 2f);
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            if (menuOn && menuRect.Contains(e.Location))
            {
                MenuClick(MenuHit(e.Location));
                return;
            }
            if (menuOn) { menuOn = false; Invalidate(); }

            bool ignoreText = (Control.ModifierKeys & Keys.Alt) == Keys.Alt;
            PointF ip = new PointF(e.X / zoom, e.Y / zoom);
            Cell hit = (textSel && !ignoreText) ? HitCell(ip) : null;

            if (hit != null)
            {
                Activate();
                anchor = hit;
                current = hit;
                hasSel = true;
                selDrag = true;
                Invalidate();
                return;
            }

            if (hasSel) { hasSel = false; anchor = null; current = null; Invalidate(); }
            dragging = true;
            dragOffset = new Point(Cursor.Position.X - Location.X, Cursor.Position.Y - Location.Y);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            PointF ip = new PointF(e.X / zoom, e.Y / zoom);

            if (selDrag)
            {
                Cell c = HitCell(ip);
                if (c != null && c.Flat != current.Flat) { current = c; Invalidate(); }
                Cursor = Cursors.IBeam;
                return;
            }
            if (dragging)
            {
                Location = new Point(Cursor.Position.X - dragOffset.X, Cursor.Position.Y - dragOffset.Y);
                return;
            }
            if (menuOn)
            {
                int h = MenuHit(e.Location);
                if (h != menuHover) { menuHover = h; Invalidate(); }
            }

            bool ignoreText = (Control.ModifierKeys & Keys.Alt) == Keys.Alt;
            bool overText = textSel && !ignoreText && HitCell(ip) != null;
            Cursor cr = overText ? Cursors.IBeam : Cursors.SizeAll;
            if (Cursor != cr) Cursor = cr;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;

            if (selDrag)
            {
                selDrag = false;
                if (hasSel && anchor != null && current != null && anchor.Flat != current.Flat) ShowMenu();
                else { hasSel = false; anchor = null; current = null; Invalidate(); }
                return;
            }
            dragging = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            PointF ip = new PointF(e.X / zoom, e.Y / zoom);
            bool ignoreText = (Control.ModifierKeys & Keys.Alt) == Keys.Alt;
            if (textSel && !ignoreText && HitCell(ip) != null) return;
            Close();
        }

        RectangleF ImgToClient(RectangleF r)
        {
            return new RectangleF(r.X * zoom, r.Y * zoom, r.Width * zoom, r.Height * zoom);
        }

        // 识别完成时按当前真实鼠标位置刷新光标，不必等用户再动一下鼠标
        void UpdateCursorFromMouse()
        {
            try
            {
                Point sp = PointToClient(Cursor.Position);
                bool inside = ClientRectangle.Contains(sp);
                bool ignoreText = (Control.ModifierKeys & Keys.Alt) == Keys.Alt;
                bool overText = inside && textSel && !ignoreText
                    && HitCell(new PointF(sp.X / zoom, sp.Y / zoom)) != null;
                Cursor = overText ? Cursors.IBeam : Cursors.SizeAll;
            }
            catch { }
        }

        void ShowTip(string t)
        {
            tip = t;
            tipAt = DateTime.Now;
            if (tipTimer == null)
            {
                tipTimer = new System.Windows.Forms.Timer();
                tipTimer.Interval = 400;
                tipTimer.Tick += delegate
                {
                    if (tip != null && (DateTime.Now - tipAt).TotalSeconds > 3.5)
                    {
                        tip = null;
                        tipTimer.Stop();
                    }
                    Invalidate();
                };
            }
            tipTimer.Start();
            Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                if (menuOn) { menuOn = false; Invalidate(); return true; }
                if (hasSel) { hasSel = false; anchor = null; current = null; Invalidate(); return true; }
                return true;
            }
            if (keyData == Keys.E && !menuOn)
            {
                textSel = !textSel;
                if (!textSel) { hasSel = false; anchor = null; current = null; Cursor = Cursors.SizeAll; }
                ShowTip(textSel ? "可选中文字" : "已关闭文字选择，Alt+拖动仍可移动");
                Invalidate();
                return true;
            }
            if (keyData == (Keys.Control | Keys.A) && lines != null && lines.Count > 0)
            {
                hasSel = true;
                anchor = lines[0][0];
                current = lines[lines.Count - 1][lines[lines.Count - 1].Count - 1];
                Invalidate();
                return true;
            }
            if (keyData == (Keys.Shift | Keys.C))
            {
                CopyAll();
                return true;
            }
            if (keyData == (Keys.Control | Keys.C))
            {
                if (hasSel) CopySel();
                else { try { Clipboard.SetImage(img); ShowTip("已复制图像"); } catch { } }
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            float step = e.Delta > 0 ? 1.1f : (1f / 1.1f);
            SetZoom(zoom * step);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (tipTimer != null) tipTimer.Dispose(); } catch { }
                try { img.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }


    #endregion

    #region 识别结果窗口

    class OcrForm : Form
    {
        readonly TextBox box;
        readonly Label info;

        public OcrForm(Bitmap src)
        {
            float s = Program.Scale;
            Text = "识别文字";
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9.5f);
            ClientSize = new Size((int)(Math.Min(760, Screen.PrimaryScreen.WorkingArea.Width * 0.6)), (int)(420 * s));
            MinimumSize = new Size((int)(360 * s), (int)(220 * s));

            box = new TextBox();
            box.Multiline = true;
            box.ScrollBars = ScrollBars.Both;
            box.WordWrap = false;
            box.Font = new Font("Microsoft YaHei UI", 10.5f * Math.Min(s, 1.5f));
            box.Dock = DockStyle.Fill;
            box.Text = "正在识别…";

            var bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = (int)(44 * s);

            info = new Label();
            info.Text = "识别中…";
            info.AutoSize = true;
            info.Location = new Point((int)(12 * s), (int)(14 * s));
            bottom.Controls.Add(info);

            var btnCopy = new Button();
            btnCopy.Text = "复制全部";
            btnCopy.Size = new Size((int)(90 * s), (int)(28 * s));
            btnCopy.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnCopy.Location = new Point(bottom.Width - (int)(200 * s), (int)(8 * s));
            btnCopy.Click += delegate
            {
                try { if (box.Text.Length > 0) Clipboard.SetText(box.Text); info.Text = "已复制到剪贴板"; }
                catch { }
            };

            var btnClose = new Button();
            btnClose.Text = "关闭";
            btnClose.Size = new Size((int)(80 * s), (int)(28 * s));
            btnClose.Click += delegate { Close(); };

            bottom.Controls.Add(btnCopy);
            bottom.Controls.Add(btnClose);
            bottom.Resize += delegate
            {
                btnCopy.Location = new Point(bottom.Width - (int)(190 * s), (int)(8 * s));
                btnClose.Location = new Point(bottom.Width - (int)(92 * s), (int)(8 * s));
            };

            Controls.Add(box);
            Controls.Add(bottom);

            var work = (Bitmap)src.Clone();
            src.Dispose();

            ThreadPool.QueueUserWorkItem(delegate (object st)
            {
                string text = "";
                int ms = 0, lines = 0;
                try
                {
                    text = OcrWrap.Recognize(work, out ms, out lines);
                    if (text.Length == 0) text = "（未识别到文字）";
                }
                catch (Exception ex)
                {
                    text = "识别失败：" + ex.Message;
                }
                try { work.Dispose(); } catch { }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        box.Text = text;
                        info.Text = string.Format("用时 {0} ms，{1} 行，{2} 字符", ms, lines, text.Length);
                    });
                }
                catch { }
            });
        }
    }

    #endregion
}
