using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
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

    /// <summary>本地 RapidOCR（PP-OCRv6）服务客户端：常驻 127.0.0.1:57321</summary>
    static class LocalOcr
    {
        public const int Port = 57321;
        const string BundleResourceName = "SnapLite.OcrRuntime";
        const string BundleRevision = "1";
        const string ReadyMarker = ".ready";

        static readonly object _lock = new object();
        static readonly object _extractLock = new object();
        static DateTime _lastTry = DateTime.MinValue;
        static bool _up;
        static volatile bool _releasedByUser;
        static string _root;
        static int _launchedPid;

        static string BaseUrl { get { return "http://127.0.0.1:" + Port; } }

        static bool HasEmbeddedRuntime()
        {
            try
            {
                foreach (var n in typeof(LocalOcr).Assembly.GetManifestResourceNames())
                    if (n == BundleResourceName) return true;
            }
            catch { }
            return false;
        }

        // 源码版使用项目目录下的 ocr；单文件版使用内嵌运行时，首次识别时解压到本地应用数据目录。
        static string RuntimeRootPath()
        {
            if (HasEmbeddedRuntime())
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(Path.Combine(local, "SnapLite"), "ocr-runtime-" + BundleRevision);
            }
            string exe = "";
            try { exe = typeof(LocalOcr).Assembly.Location; } catch { }
            string dir = string.IsNullOrEmpty(exe) ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(exe);
            return Path.Combine(dir, "ocr");
        }

        static string EnsureRuntimeRoot()
        {
            if (_root != null && Directory.Exists(_root)) return _root;
            string root = RuntimeRootPath();
            if (!HasEmbeddedRuntime())
            {
                _root = root;
                return root;
            }

            lock (_extractLock)
            {
                if (_root != null && Directory.Exists(_root)) return _root;
                string ready = Path.Combine(root, ReadyMarker);
                if (File.Exists(ready) && File.ReadAllText(ready).Trim() == BundleRevision
                    && File.Exists(Path.Combine(root, "server.py"))
                    && File.Exists(Path.Combine(root, @"python\pythonw.exe")))
                {
                    _root = root;
                    return root;
                }

                string parent = Path.GetDirectoryName(root);
                Directory.CreateDirectory(parent);
                string temp = root + ".tmp-" + Process.GetCurrentProcess().Id + "-" + Guid.NewGuid().ToString("N");
                Directory.CreateDirectory(temp);
                try
                {
                    using (var stream = typeof(LocalOcr).Assembly.GetManifestResourceStream(BundleResourceName))
                    {
                        if (stream == null) throw new InvalidDataException("缺少内嵌 OCR 运行时");
                        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
                        {
                            string tempPrefix = Path.GetFullPath(temp) + Path.DirectorySeparatorChar;
                            foreach (var entry in archive.Entries)
                            {
                                string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                                string full = Path.GetFullPath(Path.Combine(temp, relative));
                                if (!full.StartsWith(tempPrefix, StringComparison.OrdinalIgnoreCase))
                                    throw new InvalidDataException("OCR 运行时压缩包路径无效");
                                if (entry.Name.Length == 0)
                                {
                                    Directory.CreateDirectory(full);
                                    continue;
                                }
                                Directory.CreateDirectory(Path.GetDirectoryName(full));
                                using (var input = entry.Open())
                                using (var output = File.Create(full))
                                    input.CopyTo(output, 1024 * 1024);
                            }
                        }
                    }
                    File.WriteAllText(Path.Combine(temp, ReadyMarker), BundleRevision);
                    if (Directory.Exists(root)) Directory.Delete(root, true);
                    Directory.Move(temp, root);
                    _root = root;
                    return root;
                }
                catch
                {
                    try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
                    throw;
                }
            }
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
            string root = EnsureRuntimeRoot();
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

        /// <summary>确保服务可用；仅由首次识别调用，会解除此前的“释放”状态。</summary>
        public static bool EnsureRunning()
        {
            lock (_lock)
            {
                _releasedByUser = false;
                return EnsureRunningCore();
            }
        }

        /// <summary>后台预热；用户已主动释放时不再把服务拉起。</summary>
        public static bool WarmIfAllowed()
        {
            lock (_lock)
            {
                if (_releasedByUser) return false;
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

        /// <summary>识别整张图，返回带原图坐标的词条；失败返回 null</summary>
        public static List<OcrItem> RecognizeItems(Bitmap src, out int ms, out string err)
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

        /// <summary>关闭常驻服务，释放内存；下次识别会自动重新拉起</summary>
        public static bool Shutdown()
        {
            _releasedByUser = true;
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
                        if (!Ping(80)) return true;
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
