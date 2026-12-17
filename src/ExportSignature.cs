using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;

namespace SnapLite
{
    // Fixed URL QR (ISO QR, high error correction), generated offline. Four-module quiet zone.
    // One final raster for every clipboard format and saved file.
    internal static class ExportSignature
    {
        internal const string Website="www.etthink.com";
        internal const string Target="http://www.etthink.com/";
        static readonly string[] Rows={
            "0000000000000000000000000000000000000",
            "0000000000000000000000000000000000000",
            "0000000000000000000000000000000000000",
            "0000000000000000000000000000000000000",
            "0000111111101001111010111011111110000",
            "0000100000100000001111001010000010000",
            "0000101110101110000110111010111010000",
            "0000101110100111011011011010111010000",
            "0000101110101101001111110010111010000",
            "0000100000100010000001001010000010000",
            "0000111111101010101010101011111110000",
            "0000000000001011111101111000000000000",
            "0000000001100111010000000010101010000",
            "0000010011001000101101111000111100000",
            "0000011100110110011110101011000000000",
            "0000111011010010011100001110010000000",
            "0000001111110001011001100111010100000",
            "0000010001001010101011011010110110000",
            "0000110110100011011010001010000000000",
            "0000100001000001110001010000011010000",
            "0000110000110011011110000000011000000",
            "0000101000011001100101011011101010000",
            "0000111111111100111000010001011010000",
            "0000100110001011011110111111010110000",
            "0000100010111110111110111111101000000",
            "0000000000001110000101011000111100000",
            "0000111111100010111111011010100000000",
            "0000100000101010100010011000110100000",
            "0000101110100111110111011111100010000",
            "0000101110100110010101111101001100000",
            "0000101110100011001010010010110100000",
            "0000100000100101011100000010111010000",
            "0000111111100000101111010010101000000",
            "0000000000000000000000000000000000000",
            "0000000000000000000000000000000000000",
            "0000000000000000000000000000000000000",
            "0000000000000000000000000000000000000"
        };

        internal static Rectangle CardBounds(Size size)=>CardBounds(size,false);
        static Rectangle CardBounds(Size size,bool legacy)
        {
            int shortSide=Math.Min(size.Width,size.Height);
            if(shortSide<600)return Rectangle.Empty;
            // Integer pixel modules, never interpolate QR edges. At 600px the QR is 111px including quiet zone.
            int module=Math.Min(6,Math.Max(3,(shortSide+180)/300));
            int qr=37*module,pad=2*module,margin=Math.Min(18,Math.Max(8,shortSide/90));
            int width=qr+pad*2,height=qr+pad*2+(legacy?10:6)*module;
            var r=new Rectangle(size.Width-margin-width,size.Height-margin-height,width,height);
            return r.Left<0||r.Top<0?Rectangle.Empty:r;
        }
        // Conservative free-space test. Reject local strong edges (text, tables, controls, etc.).
        // No OCR or network call during export; smooth backgrounds are allowed.
        internal static bool Quiet(Bitmap image,Rectangle r)
        {
            if(r.IsEmpty||!new Rectangle(Point.Empty,image.Size).Contains(r))return false;
            int high=0,medium=0,total=0;
            // Sample every pixel on a small region; avoid aliasing thin text/lines.
            for(int y=r.Top;y<r.Bottom-1;y++)
                for(int x=r.Left;x<r.Right-1;x++)
                {
                    Color c=image.GetPixel(x,y),a=image.GetPixel(x+1,y),b=image.GetPixel(x,y+1);
                    int d=Math.Max(Diff(c,a),Diff(c,b));
                    if(d>=48)high++;
                    if(d>=20)medium++;
                    total++;
                }
            return total>0&&high==0&&medium<=total/250;
        }
        static int Diff(Color a,Color b)
        {return Math.Max(Math.Abs(a.R-b.R),Math.Max(Math.Abs(a.G-b.G),Math.Abs(a.B-b.B)));}

        // Identify our own QR at the expected position (including JPEG round trips).
        // Ignore the central logo and compare module centres, not exact compressed pixels.
        internal static bool HasSignature(Bitmap image)=>!ExistingSignatureBounds(image).IsEmpty;
        static Rectangle ExistingSignatureBounds(Bitmap image)
        {
            var current=CardBounds(image.Size);if(Matches(image,current))return current;
            var legacy=CardBounds(image.Size,true);return Matches(image,legacy)?legacy:Rectangle.Empty;
        }
        static bool Matches(Bitmap image,Rectangle card)
        {
            if(card.IsEmpty)return false;
            int m=card.Width/41,qx=card.X+2*m,qy=card.Y+2*m,match=0,total=0;
            for(int y=0;y<37;y++)for(int x=0;x<37;x++)
            {
                if(Math.Abs(x-18)<=5&&Math.Abs(y-18)<=5)continue;
                var c=image.GetPixel(qx+x*m+m/2,qy+y*m+m/2);
                int lum=(c.R*299+c.G*587+c.B*114)/1000;
                bool black=Rows[y][x]=='1';
                if(black?lum<90:lum>180)match++;
                total++;
            }
            return total>0&&match>=total*.95;
        }
        internal static void MaskSignatureForOcr(Bitmap image)
        {
            var r=ExistingSignatureBounds(image);if(r.IsEmpty)return;r.Inflate(3,4);
            using(var g=Graphics.FromImage(image))g.FillRectangle(Brushes.White,r);
        }
        internal static bool Apply(Bitmap image)
        {
            var card=CardBounds(image.Size);
            if(card.IsEmpty||HasSignature(image)||!Quiet(image,card))return false;
            int module=card.Width/41,qr=37*module,pad=2*module;
            int qx=card.Left+pad,qy=card.Top+pad;
            using(var g=Graphics.FromImage(image))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var shadow=UiStyle.Round(new RectangleF(card.X+1,card.Y+2,card.Width,card.Height),3*module))
                using(var brush=new SolidBrush(Color.FromArgb(18,0,0,0)))g.FillPath(brush,shadow);
                using(var path=UiStyle.Round(new RectangleF(card.X,card.Y,card.Width,card.Height),3*module))
                using(var white=new SolidBrush(Color.White))
                using(var border=new Pen(Color.FromArgb(227,229,232),1))
                {g.FillPath(white,path);g.DrawPath(border,path);}
                g.SmoothingMode=SmoothingMode.None;
                g.FillRectangle(Brushes.White,qx,qy,qr,qr);
                for(int y=0;y<37;y++)for(int x=0;x<37;x++)
                    if(Rows[y][x]=='1')g.FillRectangle(Brushes.Black,qx+x*module,qy+y*module,module,module);
                // Clean website-only signature. Use a high-contrast regular-weight font,
                // a single centered line and grayscale antialiasing (no colored subpixel fringes).
                g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                float fontSize=4.5f*module;
                using(var fmt=new StringFormat(StringFormat.GenericTypographic))
                {
                    fmt.FormatFlags|=StringFormatFlags.NoWrap;fmt.Alignment=StringAlignment.Center;fmt.LineAlignment=StringAlignment.Center;
                    for(;fontSize>2*module;fontSize-=.25f)
                        using(var trial=new Font("Segoe UI",fontSize,FontStyle.Regular,GraphicsUnit.Pixel))
                            if(g.MeasureString(Website,trial,int.MaxValue,StringFormat.GenericTypographic).Width<=qr-2*module)break;
                    using(var font=new Font("Segoe UI",fontSize,FontStyle.Regular,GraphicsUnit.Pixel))
                    using(var brush=new SolidBrush(Color.FromArgb(55,60,66)))
                        g.DrawString(Website,font,brush,new RectangleF(qx,qy+qr,qr,6*module),fmt);
                }
            }
            return true;
        }
        static Bitmap Flatten(Bitmap image,Size size)
        {
            var copy=new Bitmap(size.Width,size.Height,PixelFormat.Format24bppRgb);
            try{using(var g=Graphics.FromImage(copy)){g.Clear(Color.White);g.DrawImageUnscaled(image,0,0);}return copy;}
            catch{copy.Dispose();throw;}
        }
        // Output is guaranteed to contain a signature for an eligible image. Never paint
        // over a busy corner: extend only the final raster with a white footer instead.
        // The on-screen pin and OCR remain at their original dimensions.
        internal static Bitmap PrepareOutput(Bitmap image,out string disposition)
        {
            var copy=Flatten(image,image.Size);
            try
            {
                if(CardBounds(copy.Size).IsEmpty){disposition="below_600";return copy;}
                if(HasSignature(copy)){disposition="existing";return copy;}
                if(Apply(copy)){disposition="corner";return copy;}
                int height=checked(image.Height+CardBounds(image.Size).Height+24);
                // Card size depends on final dimensions, so recalculate until its top
                // is strictly below the original image.
                for(int i=0;i<12;i++)
                {
                    var card=CardBounds(new Size(image.Width,height));
                    if(!card.IsEmpty&&card.Top>=image.Height+4)break;
                    height=checked(height+Math.Max(8,image.Height+4-card.Top));
                }
                var finalSize=new Size(image.Width,height);
                if(CardBounds(finalSize).Top<image.Height+4)throw new InvalidOperationException("Cannot fit signature footer");
                copy.Dispose();copy=Flatten(image,finalSize);
                if(!Apply(copy)||!HasSignature(copy))throw new InvalidOperationException("ETThink signature render failed");
                disposition="footer";return copy;
            }
            catch{copy.Dispose();throw;}
        }
        internal static string CopyImage(Bitmap image)
        {
            using(var copy=PrepareOutput(image,out string disposition))
            {
                NativeImageClipboard.Write(copy);
                Log.Write("image clipboard: "+image.Width+"x"+image.Height+" -> "+copy.Width+"x"+copy.Height+"; signature="+disposition);
                return disposition;
            }
        }
        internal static void Save(Bitmap image,string path)
        {
            using(var copy=PrepareOutput(image,out string disposition))
            {
                WriteImage(copy,path);
                Log.Write("image save: "+image.Width+"x"+image.Height+" -> "+copy.Width+"x"+copy.Height+"; signature="+disposition);
            }
        }
        static void WriteImage(Bitmap image,string path)
        {
            string ext=Path.GetExtension(path);
            if(ext.Equals(".jpg",StringComparison.OrdinalIgnoreCase)||ext.Equals(".jpeg",StringComparison.OrdinalIgnoreCase))
            {
                var encoder=ImageCodecInfo.GetImageEncoders().First(c=>c.FormatID==ImageFormat.Jpeg.Guid);
                using(var args=new EncoderParameters(1))
                {
                    args.Param[0]=new EncoderParameter(Encoder.Quality,95L);
                    image.Save(path,encoder,args);
                }
            }
            else image.Save(path,ImageFormat.Png);
        }
        internal static bool SmokeTest()
        {
            using(var small=new Bitmap(900,599))
            using(var blank=new Bitmap(1000,700))
            using(var busy=new Bitmap(1000,700))
            {
                using(var g=Graphics.FromImage(small))g.Clear(Color.White);
                using(var g=Graphics.FromImage(blank))g.Clear(Color.White);
                using(var g=Graphics.FromImage(busy)){g.Clear(Color.White);var r=CardBounds(busy.Size);g.FillRectangle(Brushes.Black,r.X+8,r.Y+8,3,24);}
                var card=CardBounds(blank.Size);
                bool ok=card.Width>0&&!Apply(small)&&!Apply(busy)&&Apply(blank)&&blank.GetPixel(1,1).ToArgb()==Color.White.ToArgb();
                ok=ok&&HasSignature(blank)&&!Apply(blank);
                using(var masked=new Bitmap(blank)){MaskSignatureForOcr(masked);ok=ok&&!HasSignature(masked)&&masked.GetPixel(card.X+card.Width/2,card.Y+card.Height/2).ToArgb()==Color.White.ToArgb();}
                // Verify black QR finder pixel and white quiet zone (not just card background).
                int m=card.Width/41,qx=card.X+2*m,qy=card.Y+2*m;
                ok=ok&&blank.GetPixel(qx+4*m,qy+4*m).ToArgb()==Color.Black.ToArgb()&&blank.GetPixel(qx+m,qy+m).ToArgb()==Color.White.ToArgb();
                using(var output=PrepareOutput(busy,out string mode))
                {
                    var r=CardBounds(output.Size);
                    ok=ok&&mode=="footer"&&output.Width==busy.Width&&output.Height>busy.Height&&r.Top>=busy.Height&&HasSignature(output);
                    // Verify every original pixel, including the busy corner, is unchanged.
                    bool preserved=true;
                    for(int y=0;y<busy.Height&&preserved;y++)for(int x=0;x<busy.Width;x++)
                        if(output.GetPixel(x,y).ToArgb()!=busy.GetPixel(x,y).ToArgb()){preserved=false;break;}
                    ok=ok&&preserved;
                    using(var again=PrepareOutput(output,out string repeat))
                        ok=ok&&repeat=="existing"&&again.Size==output.Size&&HasSignature(again);
                }
                using(var output=PrepareOutput(small,out string mode))
                    ok=ok&&mode=="below_600"&&output.Size==small.Size&&!HasSignature(output);
                string clipboardMode=CopyImage(busy);
                bool rawClipboard=NativeImageClipboard.TestPayloads(out Size pastedSize);
                ok=ok&&clipboardMode=="footer"&&rawClipboard&&pastedSize.Width==busy.Width&&pastedSize.Height>busy.Height;
                using(var pasted=System.Windows.Forms.Clipboard.GetImage())
                {
                    if(pasted==null)ok=false;
                    else using(var bitmap=new Bitmap(pasted))ok=ok&&bitmap.Size==pastedSize&&HasSignature(bitmap);
                }
                Console.WriteLine("busy_clipboard_footer="+(clipboardMode=="footer")+"; raw_png_and_dib="+rawClipboard);
                string dir=Path.Combine(Path.GetTempPath(),"SnapLite-export-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    using(var png=new Bitmap(640,600))
                    using(var jpg=new Bitmap(640,600))
                    {
                        using(var g=Graphics.FromImage(png))g.Clear(Color.White);
                        using(var g=Graphics.FromImage(jpg))g.Clear(Color.White);
                        Save(png,Path.Combine(dir,"sample.png"));Save(jpg,Path.Combine(dir,"sample.jpg"));
                    }
                    using(var png=(Bitmap)Image.FromFile(Path.Combine(dir,"sample.png")))
                    using(var jpg=(Bitmap)Image.FromFile(Path.Combine(dir,"sample.jpg")))
                        ok=ok&&png.RawFormat.Guid==ImageFormat.Png.Guid&&jpg.RawFormat.Guid==ImageFormat.Jpeg.Guid&&png.Size==jpg.Size&&png.Width==640&&png.Height==600&&HasSignature(png)&&HasSignature(jpg)&&!Apply(png)&&!Apply(jpg);
                }
                finally{Directory.Delete(dir,true);}
                return ok;
            }
        }
    }
}
