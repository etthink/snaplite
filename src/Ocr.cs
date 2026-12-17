using System;
using System.Drawing;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace SnapLite
{
    /// <summary>系统自带 Windows.Media.Ocr 封装（离线，支持简体中文）</summary>
    static class OcrWrap
    {
        /// <summary>对外统一入口：优先本地 RapidOCR，失败回退系统 OCR</summary>
        public static string Recognize(Bitmap src, out int elapsedMs, out int lineCount)
        {
            int ms = 0;
            string err = null;
            List<OcrItem> items = LocalOcr.RecognizeItems(src, out ms, out err);
            if (items != null)
            {
                var sb = new StringBuilder();
                foreach (var it in items) sb.AppendLine(it.Text);
                elapsedMs = ms;
                lineCount = items.Count;
                return sb.ToString().Trim();
            }
            return RecognizeSystem(src, out elapsedMs, out lineCount);
        }
        [DllImport("combase.dll")] static extern int RoInitialize(int initType);
        [DllImport("combase.dll")] static extern void RoUninitialize();

        static T Wait<T>(IAsyncOperation<T> op)
        {
            if (op.Status == AsyncStatus.Completed) return op.GetResults();
            using (var mre = new ManualResetEventSlim(false))
            {
                op.Completed = delegate (IAsyncOperation<T> o, AsyncStatus s) { mre.Set(); };
                mre.Wait();
            }
            return op.GetResults();
        }

        static bool IsCjk(char c)
        {
            return (c >= 0x4E00 && c <= 0x9FFF) || (c >= 0x3000 && c <= 0x303F) || (c >= 0xFF00 && c <= 0xFFEF) || (c >= 0x3400 && c <= 0x4DBF);
        }

        /// <summary>识别位图中的文字，返回按行组织的文本</summary>
        public static string RecognizeSystem(Bitmap src, out int elapsedMs, out int lineCount)
        {
            elapsedMs = 0; lineCount = 0;
            RoInitialize(1);
            try
            {
                int max = 4000;
                try { max = (int)OcrEngine.MaxImageDimension; } catch { }
                if (max <= 0) max = 4000;

                Bitmap work = src;
                bool own = false;
                if (src.Width > max || src.Height > max)
                {
                    double k = Math.Min((double)max / src.Width, (double)max / src.Height);
                    work = new Bitmap(src, new System.Drawing.Size((int)(src.Width * k), (int)(src.Height * k)));
                    own = true;
                }

                byte[] bytes;
                using (var ms = new MemoryStream())
                {
                    work.Save(ms, ImageFormat.Png);
                    bytes = ms.ToArray();
                }
                if (own) work.Dispose();

                var ras = new InMemoryRandomAccessStream();
                var writer = new DataWriter(ras.GetOutputStreamAt(0));
                writer.WriteBytes(bytes);
                Wait(writer.StoreAsync());
                Wait(writer.FlushAsync());
                ras.Seek(0);

                var decoder = Wait(BitmapDecoder.CreateAsync(ras));
                var sb = Wait(decoder.GetSoftwareBitmapAsync());

                OcrEngine engine = null;
                try { engine = OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN")); }
                catch { }
                if (engine == null) engine = OcrEngine.TryCreateFromLanguage(new Language("zh-CN"));
                if (engine == null) engine = OcrEngine.TryCreateFromUserProfileLanguages();
                if (engine == null) throw new Exception("系统 OCR 引擎不可用，请检查「设置-时间和语言-语言」中是否安装了中文语言包");

                var sw = System.Diagnostics.Stopwatch.StartNew();
                var result = Wait(engine.RecognizeAsync(sb));
                sw.Stop();
                elapsedMs = (int)sw.ElapsedMilliseconds;

                var outSb = new StringBuilder();
                foreach (var line in result.Lines)
                {
                    var lb = new StringBuilder();
                    foreach (var w in line.Words)
                    {
                        if (w.Text != null && w.Text.Length > 0)
                        {
                            if (lb.Length > 0 && !IsCjk(lb[lb.Length - 1]) && !IsCjk(w.Text[0])) lb.Append(' ');
                            lb.Append(w.Text);
                        }
                    }
                    string t = lb.ToString();
                    if (t.Length > 0) { outSb.AppendLine(t); lineCount++; }
                }
                return outSb.ToString().Trim();
            }
            finally
            {
                RoUninitialize();
            }
        }
    }
}
