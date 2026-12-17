using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SnapLite
{
    internal static class ImageOutput
    {
        static string directory=Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        static int format=1;
        static bool loaded;
        static readonly string Prefs=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SnapLite","save-preferences.txt");
        static void Load()
        {
            if(loaded)return;loaded=true;
            try
            {
                var lines=File.ReadAllLines(Prefs);
                if(lines.Length>0&&Directory.Exists(lines[0]))directory=lines[0];
                if(lines.Length>1&&lines[1]=="2")format=2;
            }
            catch{}
        }
        internal static bool SaveWithDialog(IWin32Window owner,Bitmap image)
        {
            Load();
            using(var dlg=new SaveFileDialog{Filter="PNG 图片|*.png|JPEG 图片|*.jpg;*.jpeg",
                FilterIndex=format,AddExtension=true,DefaultExt=format==2?"jpg":"png",InitialDirectory=directory,
                FileName="SnapLite-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")})
            {
                if(dlg.ShowDialog(owner)!=DialogResult.OK)return false;
                ExportSignature.Save(image,dlg.FileName);
                directory=Path.GetDirectoryName(dlg.FileName);
                string ext=Path.GetExtension(dlg.FileName);
                format=ext.Equals(".jpg",StringComparison.OrdinalIgnoreCase)||ext.Equals(".jpeg",StringComparison.OrdinalIgnoreCase)?2:1;
                try{Directory.CreateDirectory(Path.GetDirectoryName(Prefs));File.WriteAllLines(Prefs,new[]{directory,format.ToString()});}catch{}
                return true;
            }
        }
    }
}
