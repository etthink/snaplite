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
    // The bitmap logo is the user's original ETThink mark, resized for QR use.
    internal static class ExportSignature
    {
        internal const string Website="www.etthink.com", Email="sf@etthink.com";
        internal const string Target="http://www.etthink.com/";
        const string Logo="iVBORw0KGgoAAAANSUhEUgAAABgAAAAYCAMAAADXqc3KAAABCGlDQ1BJQ0MgUHJvZmlsZQAAeJxjYGA8wQAELAYMDLl5JUVB7k4KEZFRCuwPGBiBEAwSk4sLGHADoKpv1yBqL+viUYcLcKakFicD6Q9ArFIEtBxopAiQLZIOYWuA2EkQtg2IXV5SUAJkB4DYRSFBzkB2CpCtkY7ETkJiJxcUgdT3ANk2uTmlyQh3M/Ck5oUGA2kOIJZhKGYIYnBncAL5H6IkfxEDg8VXBgbmCQixpJkMDNtbGRgkbiHEVBYwMPC3MDBsO48QQ4RJQWJRIliIBYiZ0tIYGD4tZ2DgjWRgEL7AwMAVDQsIHG5TALvNnSEfCNMZchhSgSKeDHkMyQx6QJYRgwGDIYMZAKbWPz9HbOBQAAAAkFBMVEX//////v////7//v7//v3//vn+///+//3+/v/+/v7+/v39///8//79/v76//v+/fz8/fz8/Pf89uL86Lf44Kj31Yz0zoXp9fbh8s7j7tfb5era5KXN6LzE1eG+34mm1WzyvFfwqiitwJiUvF+Cs16AuSZ/uBR5sxbtohXtnRF7mqJXhqg/dJMuao8hXoMXVH7GISiXAAABXklEQVR42m1Sa5ODIAyMiFqftVjEqvgYB0V8/f9/d1Dbu3bm9lOyG5LMBoBfoKQVA3E9hBB8wodCjKJAAXzDT08Bbt+8rkO3YRR14gXeV5+SM2jHUbR1Erq/fIzLdWeVmMZpGpvE9/8GqGMphGiaZpjGCmL0ov1y2/ggiizLimZq4eRNR34stahoP8uOVg+SZ0++VFwdvG3p3Oe0kx3RQab5ZDnWbatF03UEwKGy76XMIYZS07vppMuujoVzKY3gv4RK0I4g28IR6aTUNeC7etXNvOi0g2AnXj7nRBvjYsaZ2mvRZiTUy2Cg8x1sHZms3Hk71YldMu1aNucYm30v8Q3U+hhEHakSUrjPZvQTDmbr8qgffGXoqgUK+BSwg/i+KnUoSI1wP69i6XYx8PXYFxbgAHJJwuQthDEwzlkYIRxm9OrZb+PdKDX/IdCORr5jIevjinEcXeA/uGH4kf0A2z0i2sR/DIcAAAAASUVORK5CYII=";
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

        internal static Rectangle CardBounds(Size size)
        {
            int shortSide=Math.Min(size.Width,size.Height);
            if(shortSide<600)return Rectangle.Empty;
            // Integer pixel modules, never interpolate QR edges. At 600px the QR is 111px including quiet zone.
            int module=Math.Min(6,Math.Max(3,(shortSide+180)/300));
            int qr=37*module,pad=2*module,margin=Math.Min(18,Math.Max(8,shortSide/90));
            int width=qr+pad*2,height=qr+pad*2+10*module;
            var r=new Rectangle(size.Width-margin-width,size.Height-margin-height,width,height);
            return r.Left<0||r.Top<0?Rectangle.Empty:r;
        }
        // Conservative free-space test. Reject local strong edges (text, tables, controls, etc.).
        // No OCR or network call during export; smooth backgrounds are allowed.
        internal static bool Quiet(Bitmap image,Rectangle r)
        {
            if(r.IsEmpty||!new Rectangle(Point.Empty,image.Size).Contains(r))return false;
            int high=0,medium=0,total=0;
            int columns=(r.Width+1)/2,rows=(r.Height+1)/2;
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
        internal static bool HasSignature(Bitmap image)
        {
            var card=CardBounds(image.Size);if(card.IsEmpty)return false;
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
            if(!HasSignature(image))return;
            var r=CardBounds(image.Size);r.Inflate(3,4);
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
                // ~18% of the data square; white margin around logo. Verified offline at 3–6 pixels/module.
                int logoSize=(int)Math.Round(29*module*.18),lx=qx+(qr-logoSize)/2,ly=qy+(qr-logoSize)/2;
                g.FillRectangle(Brushes.White,lx-module,ly-module,logoSize+2*module,logoSize+2*module);
                using(var stream=new MemoryStream(Convert.FromBase64String(Logo)))
                using(var logo=Image.FromStream(stream))
                {
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(logo,new Rectangle(lx,ly,logoSize,logoSize));
                }
                g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                // Contact rows are narrower than the QR symbol including its white margin.
                int left=qx+module,icon=4*module,space=module;
                float fontSize=3.35f*module;
                using(var fmt=new StringFormat(StringFormat.GenericTypographic))
                {
                    fmt.FormatFlags|=StringFormatFlags.NoWrap;
                    float available=qr-2*module-icon-space;
                    for(;fontSize>2*module;fontSize-=.25f)
                    {
                        using(var font=new Font("Segoe UI",fontSize,GraphicsUnit.Pixel))
                            if(Math.Max(g.MeasureString(Website,font,int.MaxValue,fmt).Width,g.MeasureString(Email,font,int.MaxValue,fmt).Width)<=available)break;
                    }
                    Color ink=Color.FromArgb(111,117,126);
                    using(var font=new Font("Segoe UI",fontSize,GraphicsUnit.Pixel))
                    using(var brush=new SolidBrush(ink))
                    using(var pen=new Pen(ink,Math.Max(.8f,module*.27f)))
                    {
                        float y=qy+qr+module*.35f;
                        using(var line=new Pen(Color.FromArgb(224,226,230),1))g.DrawLine(line,qx+module,y,qx+qr-module,y);
                        y+=module;
                        for(int row=0;row<2;row++)
                        {
                            float top=y+row*4.4f*module;
                            var glyph=new RectangleF(left,top+(4.4f*module-icon)/2,icon,icon);
                            if(row==0)
                            {
                                g.DrawEllipse(pen,glyph);g.DrawEllipse(pen,glyph.X+glyph.Width*.28f,glyph.Y,glyph.Width*.44f,glyph.Height);
                                g.DrawLine(pen,glyph.Left,glyph.Y+glyph.Height/2,glyph.Right,glyph.Y+glyph.Height/2);
                            }
                            else
                            {
                                var box=new RectangleF(glyph.X,glyph.Y+glyph.Height*.18f,glyph.Width,glyph.Height*.64f);
                                g.DrawRectangle(pen,box.X,box.Y,box.Width,box.Height);
                                g.DrawLines(pen,new[]{new PointF(box.Left,box.Top),new PointF(box.X+box.Width/2,box.Y+box.Height*.6f),new PointF(box.Right,box.Top)});
                            }
                            g.DrawString(row==0?Website:Email,font,brush,new PointF(left+icon+space,top),fmt);
                        }
                    }
                }
            }
            return true;
        }
        internal static void CopyImage(Bitmap image)
        {
            using(var copy=new Bitmap(image)){Apply(copy);System.Windows.Forms.Clipboard.SetImage(copy);}
        }
        internal static void Save(Bitmap image,string path)
        {
            using(var copy=new Bitmap(image)){Apply(copy);WriteImage(copy,path);}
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
