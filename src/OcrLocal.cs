using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Runtime.InteropServices;
using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Small;

namespace SnapLite
{
    /// <summary>一条 OCR 结果：文本 + 原图四点坐标 + 置信度</summary>
    class OcrItem
    {
        public string Text;
        public float[][] Box;
        public float Score;
        public RectangleF Bounds;
        // 与 Trim 后文本的 UTF-16 索引对应；无法对齐时为 null，保留旧选字兜底。
        public RectangleF[] CharacterBounds;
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

    /// <summary>纯 C# 离线 OCR：按需加载模型，串行推理，空闲 15 秒释放。</summary>
    static class LocalOcr
    {
        static readonly object Gate = new object();
        static readonly TimeSpan IdleTime = TimeSpan.FromSeconds(15);
        static PaddleOcrAll engine;
        static DateTime lastUseUtc;
        static Timer idleTimer;
        static bool closing;

        static void Log(string text)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnapLite");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "ocr.log");
                if (File.Exists(path) && new FileInfo(path).Length > 262144) File.Delete(path);
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + text + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        static PaddleOcrAll GetEngine()
        {
            if (closing) throw new ObjectDisposedException("LocalOcr");
            if (engine == null)
            {
                var clock = Stopwatch.StartNew();
                engine = PaddleOcrAll.Load(ChineseV6SmallModels.Default);
                Log("PP-OCRv6 Small loaded in " + clock.ElapsedMilliseconds + " ms");
            }
            return engine;
        }

        static void ReleaseEngine()
        {
            var old = engine;
            engine = null;
            if (old != null) old.Dispose();
        }

        static void ReleaseIdle(object unused)
        {
            lock (Gate)
            {
                if (closing || engine == null) return;
                TimeSpan remaining = IdleTime - (DateTime.UtcNow - lastUseUtc);
                if (remaining > TimeSpan.Zero)
                {
                    if (idleTimer != null) idleTimer.Change(remaining, Timeout.InfiniteTimeSpan);
                    return;
                }
                try { ReleaseEngine(); Log("OCR model disposed after idle"); }
                catch (Exception ex) { Log("OCR dispose failed: " + ex); }
            }
        }

        static byte[] ToBgr(Bitmap src)
        {
            int width = src.Width, height = src.Height;
            int rowBytes = checked(width * 3);
            byte[] bgr = new byte[checked(rowBytes * height)];
            using (var rgb = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(rgb))
                {
                    g.Clear(Color.White);
                    g.DrawImage(src, new Rectangle(0, 0, width, height), 0, 0, width, height, GraphicsUnit.Pixel);
                }
                var data = rgb.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    for (int y = 0; y < height; y++)
                        Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), bgr, y * rowBytes, rowBytes);
                }
                finally { rgb.UnlockBits(data); }
            }
            return bgr;
        }

        static RectangleF Bounds(float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4, int w, int h)
        {
            float l = Math.Max(0, Math.Min(Math.Min(x1, x2), Math.Min(x3, x4)));
            float t = Math.Max(0, Math.Min(Math.Min(y1, y2), Math.Min(y3, y4)));
            float r = Math.Min(w, Math.Max(Math.Max(x1, x2), Math.Max(x3, x4)));
            float b = Math.Min(h, Math.Max(Math.Max(y1, y2), Math.Max(y3, y4)));
            if (float.IsNaN(l) || float.IsNaN(t) || float.IsNaN(r) || float.IsNaN(b) || r <= l || b <= t)
                return RectangleF.Empty;
            return RectangleF.FromLTRB(l, t, r, b);
        }

        static RectangleF[] CharacterRects(PaddleOcrLine line, int w, int h)
        {
            // CTC token 的几何框是估算结果，并非逐字检测；仅在文本完全对齐时使用。
            try
            {
                var boxes = line.EstimateCharacterBoxes();
                var text = new StringBuilder();
                var rects = new List<RectangleF>();
                foreach (var box in boxes)
                {
                    string token = box.Text ?? "";
                    if (token.Length == 0) continue;
                    RectangleF rect = Bounds(box.X1, box.Y1, box.X2, box.Y2, box.X3, box.Y3, box.X4, box.Y4, w, h);
                    if (rect.IsEmpty) return null;
                    text.Append(token);
                    float step = rect.Width / token.Length;
                    for (int i = 0; i < token.Length; i++)
                        rects.Add(new RectangleF(rect.X + i * step, rect.Y, step, rect.Height));
                }
                string joined = text.ToString();
                if (!string.Equals(joined.Trim(), line.Text.Trim(), StringComparison.Ordinal)) return null;
                int first = joined.Length - joined.TrimStart().Length;
                return rects.GetRange(first, joined.Trim().Length).ToArray();
            }
            catch (Exception ex) { Log("Character alignment unavailable: " + ex.Message); return null; }
        }

        public static List<OcrItem> RecognizeItems(Bitmap src, out int ms, out string err)
        {
            ms = 0;
            err = null;
            if (src == null) { err = "图片为空"; return null; }
            lock (Gate)
            {
                var clock = Stopwatch.StartNew();
                try
                {
                    if (idleTimer != null) idleTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    int w = src.Width, h = src.Height;
                    byte[] bgr = ToBgr(src);
                    var ocr = GetEngine();
                    var result = ocr.Run(bgr, w, h, options: new PaddleOcrRunOptions { ReturnCtcAlignment = true });
                    var list = new List<OcrItem>();
                    foreach (var line in result.Lines)
                    {
                        if (string.IsNullOrWhiteSpace(line.Text)) continue;
                        var b = line.Box;
                        RectangleF rect = Bounds(b.X1, b.Y1, b.X2, b.Y2, b.X3, b.Y3, b.X4, b.Y4, w, h);
                        if (rect.IsEmpty) continue;
                        list.Add(new OcrItem
                        {
                            Text = line.Text, Score = line.RecognitionScore, Bounds = rect,
                            Box = new[] { new[] { b.X1, b.Y1 }, new[] { b.X2, b.Y2 }, new[] { b.X3, b.Y3 }, new[] { b.X4, b.Y4 } },
                            CharacterBounds = CharacterRects(line, w, h)
                        });
                    }
                    ms = (int)Math.Min(int.MaxValue, clock.ElapsedMilliseconds);
                    Log("OCR success: " + list.Count + " lines, " + ms + " ms (including model loading when cold)");
                    return list;
                }
                catch (Exception ex)
                {
                    err = "本地 OCR 失败：" + ex.Message;
                    Log("OCR failed: " + ex);
                    try { ReleaseEngine(); } catch { }
                    return null;
                }
                finally
                {
                    lastUseUtc = DateTime.UtcNow;
                    if (engine != null && !closing)
                    {
                        if (idleTimer == null) idleTimer = new Timer(ReleaseIdle, null, Timeout.Infinite, Timeout.Infinite);
                        idleTimer.Change(IdleTime, Timeout.InfiniteTimeSpan);
                    }
                }
            }
        }

        public static bool Shutdown()
        {
            lock (Gate)
            {
                closing = true;
                if (idleTimer != null) { idleTimer.Dispose(); idleTimer = null; }
                try { ReleaseEngine(); return true; }
                catch (Exception ex) { Log("OCR shutdown failed: " + ex); return false; }
            }
        }

        // 无托盘、无热键、无剪贴板的自动化验收入口。
        public static int SmokeTest(string report)
        {
            try
            {
                using (var bmp = new Bitmap(760, 180, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    using (var font = new Font("Microsoft YaHei UI", 28, FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        g.Clear(Color.White);
                        g.DrawString("SnapLite OCR 12345", font, Brushes.Black, 20, 20);
                        g.DrawString("中文文字识别测试", font, Brushes.Black, 20, 85);
                    }
                    int cold, warm; string error;
                    var first = RecognizeItems(bmp, out cold, out error);
                    if (first == null) throw new InvalidOperationException(error);
                    var second = RecognizeItems(bmp, out warm, out error);
                    if (second == null) throw new InvalidOperationException(error);
                    string result = OcrTextLayout.JoinLines(second);
                    int aligned = 0;
                    foreach (var item in second)
                        if (item.CharacterBounds != null && item.CharacterBounds.Length == item.Text.Trim().Length) aligned++;
                    bool pass = result.IndexOf("12345", StringComparison.Ordinal) >= 0 &&
                        result.Contains("中文") && aligned > 0;
                    File.WriteAllText(report, "cold_ms=" + cold + "\nwarm_ms=" + warm + "\naligned_lines=" + aligned + "\n" + result, Encoding.UTF8);
                    return pass ? 0 : 2;
                }
            }
            catch (Exception ex) { try { File.WriteAllText(report, ex.ToString(), Encoding.UTF8); } catch { } return 2; }
            finally { Shutdown(); }
        }
    }
}
