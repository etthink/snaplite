using System;
using System.Drawing;
using System.Collections.Generic;
namespace SnapLite {
    class CiTests {
        static OcrItem Item(string s, float x, float y) {
            return new OcrItem { Text=s, Bounds=new RectangleF(x,y,30,12), Score=1f };
        }
        static int Main() {
            var input = new List<OcrItem> { Item("third",0,50), Item("second",70,0), Item("first",0,0), Item("",5,50) };
            var rows = OcrTextLayout.GroupRows(input);
            if (rows.Count!=2 || rows[0].Count!=2 || rows[0][0].Text!="first" || rows[0][1].Text!="second" || rows[1][0].Text!="third") return 1;
            if (!OcrTextLayout.IsCjk('中') || OcrTextLayout.IsCjk('A')) return 2;
            Console.WriteLine("OCR layout tests passed");
            return 0;
        }
    }
}
