using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SnapLite
{
    // Native clipboard handles are transferred to Windows, not retained by a disposed Bitmap
    // or a managed delayed-rendering object. PNG and CF_DIB contain identical final pixels.
    internal static class NativeImageClipboard
    {
        const uint CF_DIB=8,GMEM_MOVEABLE=2;
        [DllImport("user32.dll",SetLastError=true)] static extern bool OpenClipboard(IntPtr hwnd);
        [DllImport("user32.dll",SetLastError=true)] static extern bool CloseClipboard();
        [DllImport("user32.dll",SetLastError=true)] static extern bool EmptyClipboard();
        [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetClipboardData(uint format,IntPtr handle);
        [DllImport("user32.dll",SetLastError=true)] static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr GlobalAlloc(uint flags,UIntPtr size);
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr GlobalFree(IntPtr handle);
        [DllImport("kernel32.dll",SetLastError=true)] static extern UIntPtr GlobalSize(IntPtr handle);

        sealed class ClipboardOwner : NativeWindow, IDisposable
        {
            internal ClipboardOwner(){CreateHandle(new CreateParams{Caption="SnapLite clipboard owner"});}
            public void Dispose(){DestroyHandle();}
        }
        static void Open(IntPtr owner)
        {
            for(int i=0;i<10;i++){if(OpenClipboard(owner))return;Thread.Sleep(35);}
            throw new InvalidOperationException("剪贴板正被其他程序占用");
        }
        static IntPtr Allocate(byte[] data)
        {
            var handle=GlobalAlloc(GMEM_MOVEABLE,(UIntPtr)data.Length);
            if(handle==IntPtr.Zero)throw new OutOfMemoryException("clipboard allocation");
            var pointer=GlobalLock(handle);
            if(pointer==IntPtr.Zero){GlobalFree(handle);throw new InvalidOperationException("clipboard lock");}
            try{Marshal.Copy(data,0,pointer,data.Length);}
            finally{GlobalUnlock(handle);}
            return handle;
        }
        static byte[] Encode(Bitmap image,ImageFormat format)
        {
            using(var s=new MemoryStream()){image.Save(s,format);return s.ToArray();}
        }
        internal static void Write(Bitmap image)
        {
            byte[] bmp=Encode(image,ImageFormat.Bmp),png=Encode(image,ImageFormat.Png);
            if(bmp.Length<54||bmp[0]!=66||bmp[1]!=77||BitConverter.ToInt32(bmp,10)!=54||
                BitConverter.ToInt16(bmp,28)!=24)throw new InvalidOperationException("Unexpected 24-bit DIB layout");
            var dib=new byte[bmp.Length-14];Buffer.BlockCopy(bmp,14,dib,0,dib.Length);
            uint pngFormat=RegisterClipboardFormat("PNG");
            if(pngFormat==0)throw new InvalidOperationException("PNG clipboard registration failed");
            IntPtr hdib=IntPtr.Zero,hpng=IntPtr.Zero;
            try
            {
                hdib=Allocate(dib);hpng=Allocate(png);
                using(var owner=new ClipboardOwner())
                {
                    Open(owner.Handle);
                    try
                    {
                        if(!EmptyClipboard())throw new InvalidOperationException("Cannot clear clipboard");
                        if(SetClipboardData(CF_DIB,hdib)==IntPtr.Zero)throw new InvalidOperationException("Cannot publish DIB");
                        hdib=IntPtr.Zero;
                        if(SetClipboardData(pngFormat,hpng)==IntPtr.Zero)throw new InvalidOperationException("Cannot publish PNG");
                        hpng=IntPtr.Zero;
                    }
                    finally{CloseClipboard();}
                }
            }
            finally{if(hdib!=IntPtr.Zero)GlobalFree(hdib);if(hpng!=IntPtr.Zero)GlobalFree(hpng);}
        }
        static byte[] Read(uint format)
        {
            var handle=GetClipboardData(format);
            if(handle==IntPtr.Zero)return null;
            int length=checked((int)GlobalSize(handle).ToUInt64());
            if(length<=0)return null;
            var pointer=GlobalLock(handle);if(pointer==IntPtr.Zero)return null;
            try{var bytes=new byte[length];Marshal.Copy(pointer,bytes,0,length);return bytes;}
            finally{GlobalUnlock(handle);}
        }
        // Decode the real clipboard bytes for both formats independently after ownership
        // and all source bitmaps have been released.
        internal static bool TestPayloads(out Size size)
        {
            size=Size.Empty;
            byte[] png,dib;
            using(var owner=new ClipboardOwner())
            {
                Open(owner.Handle);
                try{png=Read(RegisterClipboardFormat("PNG"));dib=Read(CF_DIB);}
                finally{CloseClipboard();}
            }
            if(png==null||dib==null||dib.Length<40)return false;
            var bmp=new byte[dib.Length+14];bmp[0]=66;bmp[1]=77;
            Buffer.BlockCopy(BitConverter.GetBytes(bmp.Length),0,bmp,2,4);
            Buffer.BlockCopy(BitConverter.GetBytes(54),0,bmp,10,4);
            Buffer.BlockCopy(dib,0,bmp,14,dib.Length);
            using(var ps=new MemoryStream(png))
            using(var bs=new MemoryStream(bmp))
            using(var pi=new Bitmap(ps))
            using(var bi=new Bitmap(bs))
            {
                size=pi.Size;
                if(pi.Size!=bi.Size||!ExportSignature.HasSignature(pi)||!ExportSignature.HasSignature(bi))return false;
                for(int y=0;y<pi.Height;y+=7)for(int x=0;x<pi.Width;x+=7)
                    if(pi.GetPixel(x,y).ToArgb()!=bi.GetPixel(x,y).ToArgb())return false;
                return true;
            }
        }
    }
}
