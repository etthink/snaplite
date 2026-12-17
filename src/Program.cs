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
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                if (args.Length == 2 && args[0] == "--ocr-smoke-test")
                {
                    Environment.ExitCode = LocalOcr.SmokeTest(args[1]);
                    return;
                }
                if (args.Length == 2 && args[0] == "--ui-smoke-test")
                {
                    using (var test = new MainWindow(null, args[1])) Application.Run(test);
                    return;
                }
                bool first;
                using (var mutex = new Mutex(true, @"Local\SnapLite_v03", out first))
                using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SnapLite_v03_Show"))
                {
                    if (!first) { wake.Set(); return; }
                    Log.Write("Start " + Application.ExecutablePath);
                    using (var window = new MainWindow(wake, null)) Application.Run(window);
                    mutex.ReleaseMutex();
                }
            }
            catch (Exception ex)
            {
                Log.Write(ex.ToString());
                Environment.ExitCode = 1;
                if (args.Length == 2 && args[0] == "--ui-smoke-test")
                {
                    try { File.WriteAllText(args[1], ex.ToString()); } catch { }
                    return;
                }
                MessageBox.Show("轻截启动失败：" + ex.Message + "\n" + Log.PathName, "SnapLite", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    static class Log
    {
        internal static string PathName
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnapLite", "app-v03.log"); }
        }
        internal static void Write(string text)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathName));
                if (File.Exists(PathName) && new FileInfo(PathName).Length > 256000) File.Delete(PathName);
                File.AppendAllText(PathName, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine);
            }
            catch { }
        }
    }

    static class Win
    {
        internal const int WM_HOTKEY = 0x0312;
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindow(string cls, string title);
    }

    sealed class MainWindow : Form
    {
        readonly EventWaitHandle wake;
        readonly string testReport;
        RegisteredWaitHandle listener;
        NotifyIcon tray;
        Icon trayIcon;
        ContextMenuStrip trayMenu;
        Label state;
        ToolStripMenuItem shotItem, pinItem;
        bool ready, closing;
        int shotCount, pinCount;
        Keys shotKey, pinKey;
        System.Windows.Forms.Timer testTimer;

        internal MainWindow(EventWaitHandle wake, string testReport)
        {
            this.wake = wake;
            this.testReport = testReport;
            Text = "轻截 SnapLite";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            ClientSize = new Size(380, 145);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Color.White;
            state = new Label { Location = new Point(12, 10), Size = new Size(356, 60), Text = "正在启动…" };
            Controls.Add(state);
            AddButton("截图", 12, 76, 82, () => Capture());
            AddButton("贴图", 102, 76, 82, () => Pin());
            AddButton("隐藏到托盘", 192, 76, 104, () => HideToTray());
            AddButton("退出", 304, 76, 64, () => Close());
            AddButton("恢复托盘", 12, 112, 112, () => { RebuildTray(); UpdateStatus(); });
            AddButton("查看日志", 132, 112, 112, () => { try { Process.Start("notepad.exe", "\"" + Log.PathName + "\""); } catch (Exception ex) { MessageBox.Show(ex.Message); } });
            Shown += OnFirstShown;
        }

        void AddButton(string title, int x, int y, int width, Action action)
        {
            var button = new Button { Text = title, Location = new Point(x, y), Size = new Size(width, 29) };
            button.Click += (s, e) => action();
            Controls.Add(button);
        }

        void OnFirstShown(object sender, EventArgs e)
        {
            if (ready) return;
            ready = true;
            RegisterKeys();
            RebuildTray();
            UpdateStatus();
            Log.Write("Main window shown; hwnd=" + Handle);
            if (wake != null)
                listener = ThreadPool.RegisterWaitForSingleObject(wake, (s, timedOut) =>
                {
                    try { BeginInvoke((Action)(() => { if (!closing) { ShowController(); RebuildTray(); UpdateStatus(); } })); }
                    catch (InvalidOperationException) { }
                }, null, Timeout.Infinite, false);
            if (testReport != null) RunMessageTest();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (ready && !closing) { RegisterKeys(); UpdateStatus(); }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (IsHandleCreated) { Win.UnregisterHotKey(Handle, 1); Win.UnregisterHotKey(Handle, 2); }
            base.OnHandleDestroyed(e);
        }

        Keys Register(int id, params Keys[] keys)
        {
            foreach (Keys key in keys)
            {
                uint mods = 0x4000;
                if ((key & Keys.Control) != 0) mods |= 2;
                if ((key & Keys.Alt) != 0) mods |= 1;
                if ((key & Keys.Shift) != 0) mods |= 4;
                if (Win.RegisterHotKey(Handle, id, mods, (uint)(key & Keys.KeyCode)))
                {
                    Log.Write("Hotkey " + id + " = " + KeyName(key));
                    return key;
                }
                Log.Write("Hotkey unavailable " + KeyName(key) + " error=" + Marshal.GetLastWin32Error());
            }
            return Keys.None;
        }

        void RegisterKeys()
        {
            Win.UnregisterHotKey(Handle, 1);
            Win.UnregisterHotKey(Handle, 2);
            shotKey = Register(1, Keys.F7, Keys.Control | Keys.Alt | Keys.X, Keys.F1);
            pinKey = Register(2, Keys.F8, Keys.Control | Keys.Alt | Keys.V, Keys.F3);
        }

        static string KeyName(Keys key)
        {
            return key == Keys.None ? "未注册" : new KeysConverter().ConvertToString(key);
        }

        void RebuildTray()
        {
            ReleaseTray();
            try
            {
                using (var ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                    trayIcon = (Icon)(ico ?? SystemIcons.Application).Clone();
                trayMenu = new ContextMenuStrip();
                shotItem = new ToolStripMenuItem("截图", null, (s, e) => Capture());
                pinItem = new ToolStripMenuItem("贴图", null, (s, e) => Pin());
                trayMenu.Items.AddRange(new ToolStripItem[] { shotItem, pinItem,
                    new ToolStripMenuItem("运行状态", null, (s, e) => ShowController()),
                    new ToolStripSeparator(), new ToolStripMenuItem("退出", null, (s, e) => Close()) });
                tray = new NotifyIcon { Icon = trayIcon, Text = "轻截 SnapLite", ContextMenuStrip = trayMenu, Visible = true };
                tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Capture(); };
                Log.Write("NotifyIcon requested; explorer=" + (Win.FindWindow("Shell_TrayWnd", null) != IntPtr.Zero));
            }
            catch (Exception ex) { ReleaseTray(); Log.Write("Tray: " + ex); }
        }

        void ReleaseTray()
        {
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            if (trayMenu != null) { trayMenu.Dispose(); trayMenu = null; }
            if (trayIcon != null) { trayIcon.Dispose(); trayIcon = null; }
        }

        void UpdateStatus()
        {
            string a = KeyName(shotKey), b = KeyName(pinKey);
            state.Text = "截图：" + a + "    贴图：" + b + "\n" +
                (tray != null ? "托盘已请求显示；若未看到，请检查 ^ 区域。" : "托盘初始化失败，请使用本窗口。") +
                "\n贴图前先复制图片；关闭窗口即退出。";
            if (tray != null)
            {
                tray.Text = "轻截 | 截图 " + a + " | 贴图 " + b;
                shotItem.Text = "截图  " + a;
                pinItem.Text = "贴图  " + b;
            }
        }

        void HideToTray()
        {
            if (tray == null) { MessageBox.Show(this, "托盘不可用，请保留窗口。"); return; }
            Hide();
        }

        void ShowController() { Show(); WindowState = FormWindowState.Normal; Activate(); }

        bool capturing;
        void Capture()
        {
            if (testReport != null) { shotCount++; return; }
            if (capturing || closing) return;
            capturing = true;
            bool wasVisible = Visible;
            Hide();
            // Delay allows the controller and tray menu to leave the desktop.
            var timer = new System.Windows.Forms.Timer { Interval = 120 };
            timer.Tick += (s, e) =>
            {
                timer.Stop(); timer.Dispose();
                bool opened = false;
                try
                {
                    var area = SystemInformation.VirtualScreen;
                    using (var desktop = new Bitmap(area.Width, area.Height))
                    {
                        using (var g = Graphics.FromImage(desktop)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
                        using (var selector = new RegionSelector(desktop, area))
                        {
                            if (selector.ShowDialog() == DialogResult.OK)
                            {
                                var image = desktop.Clone(selector.Selection, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                                var editor = new EditorWindow(image);
                                editor.FormClosed += (sender, args) => { if (wasVisible && !closing && !Visible) ShowController(); };
                                editor.Show();
                                opened = true;
                            }
                        }
                    }
                }
                catch (Exception ex) { Log.Write(ex.ToString()); MessageBox.Show("截图失败：" + ex.Message, "轻截"); }
                finally { capturing = false; if (wasVisible && !closing && !opened) ShowController(); }
            };
            timer.Start();
        }

        void Pin()
        {
            if (testReport != null) { pinCount++; return; }
            try
            {
                if (!Clipboard.ContainsImage()) { MessageBox.Show("请先复制一张图片，再按 " + KeyName(pinKey), "轻截"); return; }
                using (var image = Clipboard.GetImage()) if (image != null) new PinWindow(new Bitmap(image)).Show();
            }
            catch (Exception ex) { Log.Write(ex.ToString()); MessageBox.Show("贴图失败：" + ex.Message); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Win.WM_HOTKEY && ready && !closing)
            {
                if (m.WParam.ToInt32() == 1) Capture();
                else if (m.WParam.ToInt32() == 2) Pin();
                return;
            }
            base.WndProc(ref m);
        }

        void RunMessageTest()
        {
            Win.PostMessage(Handle, Win.WM_HOTKEY, new IntPtr(1), IntPtr.Zero);
            Win.PostMessage(Handle, Win.WM_HOTKEY, new IntPtr(2), IntPtr.Zero);
            testTimer = new System.Windows.Forms.Timer { Interval = 500 };
            testTimer.Tick += (s, e) =>
            {
                testTimer.Stop();
                try
                {
                    bool windowsOk;
                    using (var editor = new EditorWindow(new Bitmap(100, 70)))
                    using (var pin = new PinWindow(new Bitmap(100, 70), false))
                    {
                        editor.Show(); pin.Show();
                        windowsOk = editor.Visible && pin.Visible;
                    }
                    bool ok = Visible && shotKey != Keys.None && pinKey != Keys.None && shotCount == 1 && pinCount == 1 && windowsOk && tray != null;
                    File.WriteAllText(testReport, "main_visible=" + Visible + "\nshot_key=" + KeyName(shotKey) +
                        "\npin_key=" + KeyName(pinKey) + "\nwm_hotkey_shot=" + shotCount + "\nwm_hotkey_pin=" + pinCount +
                        "\nnotifyicon_created=" + (tray != null) + "\neditor_pin_windows=" + windowsOk + "\nexplorer_present=" +
                        (Win.FindWindow("Shell_TrayWnd", null) != IntPtr.Zero) + "\npass=" + ok);
                    Environment.ExitCode = ok ? 0 : 2;
                }
                catch (Exception ex) { File.WriteAllText(testReport, ex.ToString()); Environment.ExitCode = 2; }
                Close();
            };
            testTimer.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            closing = true;
            if (listener != null) { listener.Unregister(null); listener = null; }
            if (testTimer != null) { testTimer.Stop(); testTimer.Dispose(); }
            ReleaseTray();
            foreach (Form form in new System.Collections.Generic.List<Form>(GetOtherForms())) form.Close();
            base.OnFormClosing(e);
        }

        System.Collections.Generic.IEnumerable<Form> GetOtherForms()
        {
            foreach (Form form in Application.OpenForms) if (form != this) yield return form;
        }
    }
}
