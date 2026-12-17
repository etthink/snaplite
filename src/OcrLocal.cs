using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace SnapLite
{
    /// <summary>一条 OCR 结果：文本 + 原图四点坐标 + 置信度</summary>
    class OcrItem
    {
        public string Text;
        public float[][] Box;
        public float Score;
        public RectangleF Bounds;
    }

    /// <summary>把 OCR 词条按版面还原成自然阅读顺序；截图直接取字与贴图“复制全部”共用。</summary>
    static class OcrTextLayout
    {
        public static List<List<OcrItem>> GroupRows(IEnumerable<OcrItem> source)
        {
            var rows = new List<List<OcrItem>>();
            var valid = new List<OcrItem>();
            if (source != null)
            {
                foreach (var it in source)
                {
                    if (it == null || it.Text == null || it.Text.Trim().Length == 0) continue;
                    if (it.Bounds.Width <= 0.5f || it.Bounds.Height <= 0.5f) continue;
                    valid.Add(it);
                }
            }
            // 垂直中心给出全序，再按行聚类、行内按 X 排序，避免容差比较器不满足传递性。
            valid.Sort(delegate(OcrItem a, OcrItem b)
            {
                float ay = a.Bounds.Y + a.Bounds.Height / 2f;
                float by = b.Bounds.Y + b.Bounds.Height / 2f;
                int c = ay.CompareTo(by);
                if (c != 0) return c;
                return a.Bounds.X.CompareTo(b.Bounds.X);
            });
            var centers = new List<float>();
            var heights = new List<float>();
            foreach (var it in valid)
            {
                float cy = it.Bounds.Y + it.Bounds.Height / 2f;
                int last = rows.Count - 1;
                if (last < 0 || Math.Abs(cy - centers[last]) > Math.Max(it.Bounds.Height, heights[last]) * 0.55f)
                {
                    rows.Add(new List<OcrItem> { it });
                    centers.Add(cy);
                    heights.Add(it.Bounds.Height);
                }
                else
                {
                    rows[last].Add(it);
                    centers[last] += (cy - centers[last]) / rows[last].Count;
                    if (it.Bounds.Height > heights[last]) heights[last] = it.Bounds.Height;
                }
            }
            foreach (var row in rows)
            {
                row.Sort(delegate(OcrItem a, OcrItem b)
                {
                    int c = a.Bounds.X.CompareTo(b.Bounds.X);
                    if (c != 0) return c;
                    return a.Bounds.Y.CompareTo(b.Bounds.Y);
                });
            }
            return rows;
        }

        public static bool WordChar(char c)
        {
            return c < 128 && (char.IsLetterOrDigit(c) || c == '%' || c == '.' || c == ')' || c == ']' || c == '/');
        }

        public static bool IsCjk(char c)
        {
            return (c >= 0x3400 && c <= 0x9FFF) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF00 && c <= 0xFFEF);
        }

        public static bool MixedBoundary(char a, char b)
        {
            bool asciiA = a < 128 && char.IsLetterOrDigit(a);
            bool asciiB = b < 128 && char.IsLetterOrDigit(b);
            return (asciiA && IsCjk(b)) || (IsCjk(a) && asciiB);
        }

        public static string JoinLines(IEnumerable<OcrItem> source)
        {
            var sb = new StringBuilder();
            foreach (var row in GroupRows(source))
            {
                if (sb.Length > 0) sb.Append("\r\n");
                OcrItem prev = null;
                foreach (var it in row)
                {
                    string t = it.Text.Trim();
                    if (prev != null)
                    {
                        float gap = it.Bounds.Left - prev.Bounds.Right;
                        float height = Math.Min(prev.Bounds.Height, it.Bounds.Height);
                        string pt = prev.Text.Trim();
                        bool visualGap = gap > Math.Max(2f, height * 0.28f);
                        bool wordBreak = pt.Length > 0 && WordChar(pt[pt.Length - 1]) && WordChar(t[0]);
                        bool mixed = pt.Length > 0 && MixedBoundary(pt[pt.Length - 1], t[0]);
                        if (visualGap || wordBreak || mixed) sb.Append(' ');
                    }
                    sb.Append(t);
                    prev = it;
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>本地 RapidOCR（PP-OCRv6）服务客户端：常驻 127.0.0.1:57321</summary>
    static class LocalOcr
    {
        public const int Port = 57321;

        static readonly object _lock = new object();
        static readonly object _workLock = new object();
        static DateTime _lastTry = DateTime.MinValue;
        static bool _up;
        static int _launchedPid;

        static string BaseUrl { get { return "http://127.0.0.1:" + Port; } }

        // 项目目录内自带离线运行时：<exe 所在目录>\ocr\python\pythonw.exe。
        static string RuntimeRootPath()
        {
            string exe = "";
            try { exe = typeof(LocalOcr).Assembly.Location; } catch { }
            string dir = string.IsNullOrEmpty(exe) ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(exe);
            return Path.Combine(dir, "ocr");
        }

        static string Get(string url, int timeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Proxy = null;
            req.KeepAlive = false;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        static string Post(string url, byte[] body, int timeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/octet-stream";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Proxy = null;
            req.KeepAlive = false;
            req.ContentLength = body.Length;
            using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        static bool Ping(int timeoutMs)
        {
            try { return Get(BaseUrl + "/ping", timeoutMs).IndexOf("\"ok\"", StringComparison.Ordinal) >= 0; }
            catch { return false; }
        }

        public static bool IsUp(int timeoutMs)
        {
            return Ping(timeoutMs);
        }

        static bool StartServerProcess()
        {
            string root = RuntimeRootPath();
            string pyw = Path.Combine(root, @"python\pythonw.exe");
            string script = Path.Combine(root, "server.py");
            if (!File.Exists(pyw) || !File.Exists(script)) return false;
            var psi = new ProcessStartInfo(pyw, "\"" + script + "\"");
            psi.WorkingDirectory = root;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            var p = Process.Start(psi);
            if (p == null) return false;
            _launchedPid = p.Id;
            p.Dispose();
            return true;
        }

        /// <summary>确保服务可用；仅在真正需要识别时调用，不做后台预热。</summary>
        public static bool EnsureRunning()
        {
            lock (_lock)
            {
                return EnsureRunningCore();
            }
        }

        static bool EnsureRunningCore()
        {
            if (_up && Ping(400)) return true;
            if (Ping(400)) { _up = true; return true; }
            // 失败后 20 秒内不重复拉起，但立即返回，不再空等几十秒。
            if ((DateTime.Now - _lastTry).TotalSeconds <= 20) return false;
            _lastTry = DateTime.Now;
            bool started = false;
            try { started = StartServerProcess(); } catch { }
            if (!started) return false;
            for (int i = 0; i < 80; i++)
            {
                if (Ping(300)) { _up = true; return true; }
                Thread.Sleep(250);
            }
            return false;
        }

        /// <summary>识别整张图，返回带原图坐标的词条；失败返回 null。识别结束立即关闭 OCR 子进程，不常驻内存。</summary>
        public static List<OcrItem> RecognizeItems(Bitmap src, out int ms, out string err)
        {
            // 多个贴图可能同时请求 OCR：串行执行，避免一个请求结束时关掉另一个仍在使用的服务。
            lock (_workLock)
            {
                try { return RecognizeItemsCore(src, out ms, out err); }
                finally
                {
                    try { Shutdown(); } catch { }
                }
            }
        }

        static List<OcrItem> RecognizeItemsCore(Bitmap src, out int ms, out string err)
        {
            ms = 0;
            err = null;
            if (src == null) { err = "图片为空"; return null; }
            if (!EnsureRunning()) { err = "本地识别服务未能启动"; return null; }

            byte[] png;
            using (var st = new MemoryStream())
            {
                src.Save(st, ImageFormat.Png);
                png = st.ToArray();
            }

            string json;
            try { json = Post(BaseUrl + "/ocr", png, 120000); }
            catch (Exception ex) { err = "请求识别服务失败：" + ex.Message; return null; }

            try
            {
                var ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 128 * 1024 * 1024;
                var root = ser.Deserialize<Dictionary<string, object>>(json);
                if (root == null) { err = "识别结果解析失败"; return null; }

                object okv;
                bool ok = root.TryGetValue("ok", out okv) && Convert.ToBoolean(okv);
                if (!ok)
                {
                    object ev;
                    err = root.TryGetValue("err", out ev) ? Convert.ToString(ev) : "识别失败";
                    return null;
                }

                object msv;
                if (root.TryGetValue("ms", out msv)) ms = Convert.ToInt32(msv);

                var list = new List<OcrItem>();
                object lv;
                if (!root.TryGetValue("lines", out lv)) return list;
                var arr = lv as IList;
                if (arr == null) return list;

                foreach (var raw in arr)
                {
                    var d = raw as Dictionary<string, object>;
                    if (d == null) continue;

                    object tv, bv, sv;
                    if (!d.TryGetValue("b", out bv)) continue;
                    var pts = bv as IList;
                    if (pts == null || pts.Count < 3) continue;

                    var ptList = new List<PointF>();
                    foreach (var item2 in pts)
                    {
                        var p = item2;
                        var xy = p as IList;
                        if (xy == null || xy.Count < 2) continue;
                        ptList.Add(new PointF(Convert.ToSingle(xy[0]), Convert.ToSingle(xy[1])));
                    }
                    if (ptList.Count < 3) continue;

                    float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                    foreach (var p in ptList)
                    {
                        if (p.X < minX) minX = p.X;
                        if (p.X > maxX) maxX = p.X;
                        if (p.Y < minY) minY = p.Y;
                        if (p.Y > maxY) maxY = p.Y;
                    }

                    var item = new OcrItem();
                    item.Text = d.TryGetValue("t", out tv) ? Convert.ToString(tv) : "";
                    item.Score = d.TryGetValue("s", out sv) ? Convert.ToSingle(sv) : 1f;
                    item.Box = new float[ptList.Count][];
                    for (int i = 0; i < ptList.Count; i++) item.Box[i] = new float[] { ptList[i].X, ptList[i].Y };
                    item.Bounds = new RectangleF(minX, minY, maxX - minX, maxY - minY);
                    if ((item.Text ?? "").Trim().Length == 0) continue;
                    list.Add(item);
                }
                return list;
            }
            catch (Exception ex)
            {
                err = "识别结果解析失败：" + ex.Message;
                return null;
            }
        }

        /// <summary>关闭本次 OCR 子进程，释放内存；每次识别结束和程序退出时调用。</summary>
        public static bool Shutdown()
        {
            lock (_lock)
            {
                _lastTry = DateTime.MinValue;
                _up = false;
                bool responded = false;
                try { Get(BaseUrl + "/shutdown", 1000); responded = true; } catch { }
                if (responded)
                {
                    // 等端口真正关闭；通常几十毫秒内完成。
                    for (int i = 0; i < 30; i++)
                    {
                        if (!Ping(80)) { _launchedPid = 0; return true; }
                        Thread.Sleep(50);
                    }
                }
                bool killed = KillServer();
                return responded || killed;
            }
        }

        /// <summary>兜底：按运行时路径精确结束本项目的 pythonw 进程，并等它退出。</summary>
        public static bool KillServer()
        {
            bool killed = false;
            try
            {
                string prefix = RuntimeRootPath().TrimEnd('\\') + "\\";
                foreach (var p in Process.GetProcessesByName("pythonw"))
                {
                    try
                    {
                        bool ours = p.Id == _launchedPid;
                        if (!ours)
                        {
                            try { ours = p.MainModule.FileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase); }
                            catch { }
                        }
                        if (ours)
                        {
                            p.Kill();
                            p.WaitForExit(1000);
                            killed = true;
                            if (p.Id == _launchedPid) _launchedPid = 0;
                        }
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
                _up = false;
            }
            catch { }
            return killed;
        }
    }
}
