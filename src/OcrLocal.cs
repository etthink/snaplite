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

    /// <summary>本地 RapidOCR（PP-OCRv6）服务客户端：常驻 127.0.0.1:57321</summary>
    static class LocalOcr
    {
        public const int Port = 57321;
        const string Root = @"C:\Users\ThinkPad\AppData\Local\Programs\OcrEngine";

        static readonly object _lock = new object();
        static DateTime _lastTry = DateTime.MinValue;
        static bool _up;

        static string BaseUrl { get { return "http://127.0.0.1:" + Port; } }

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

        static void StartServerProcess()
        {
            string pyw = Path.Combine(Root, @"venv\Scripts\pythonw.exe");
            string script = Path.Combine(Root, "server.py");
            if (!File.Exists(pyw) || !File.Exists(script)) return;
            var psi = new ProcessStartInfo(pyw, "\"" + script + "\"");
            psi.WorkingDirectory = Root;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            Process.Start(psi);
        }

        /// <summary>确保服务可用；必要时拉起常驻进程并等待模型加载</summary>
        public static bool EnsureRunning()
        {
            if (_up && Ping(400)) return true;
            lock (_lock)
            {
                if (Ping(400)) { _up = true; return true; }
                if ((DateTime.Now - _lastTry).TotalSeconds > 20)
                {
                    _lastTry = DateTime.Now;
                    try { StartServerProcess(); } catch { }
                }
                for (int i = 0; i < 80; i++)
                {
                    if (Ping(300)) { _up = true; return true; }
                    Thread.Sleep(250);
                }
                return false;
            }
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
            _up = false;
            try
            {
                Get(BaseUrl + "/shutdown", 1500);
                return true;
            }
            catch { return false; }
        }

        /// <summary>兜底：优雅关闭没生效时，结束监听本端口的 OcrEngine 自带 pythonw 进程</summary>
        public static void KillServer()
        {
            try
            {
                if (!Ping(600)) return;

                bool listening = false;
                foreach (var ep in System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
                {
                    if (ep.Port == Port) { listening = true; break; }
                }
                if (!listening) return;

                foreach (var p in Process.GetProcessesByName("pythonw"))
                {
                    try
                    {
                        if (p.MainModule != null &&
                            p.MainModule.FileName.IndexOf("OcrEngine", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            p.Kill();
                            p.WaitForExit(1000);
                        }
                    }
                    catch { }
                }
                _up = false;
            }
            catch { }
        }
    }
}
