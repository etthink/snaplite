using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace SnapLite
{
    // Selection coordinates are always relative to the original crop, not the screen.
    internal sealed class CropTextSelection
    {
        internal sealed class Cell { internal string Text; internal RectangleF Rect; internal int Line; }
        internal readonly List<Cell> Cells=new List<Cell>();
        internal int Anchor=-1,End=-1;
        internal string AllText="";
        internal bool Selected=>Anchor>=0&&End>=0&&Anchor<Cells.Count&&End<Cells.Count;
        internal void ClearSelection(){Anchor=End=-1;}
        internal void Reset(){Cells.Clear();AllText="";ClearSelection();}
        internal void SetItems(List<OcrItem> items)
        {
            Reset();AllText=OcrTextLayout.JoinLines(items);int row=0;
            foreach(var line in OcrTextLayout.GroupRows(items))
            {
                OcrItem previous=null;
                foreach(var item in line)
                {
                    string t=item.Text.Trim();if(t.Length==0)continue;
                    if(previous!=null&&(item.Bounds.Left-previous.Bounds.Right>Math.Max(2,Math.Min(item.Bounds.Height,previous.Bounds.Height)*.28f)||
                        OcrTextLayout.MixedBoundary(previous.Text.Trim().LastChar(),t[0])||
                        (OcrTextLayout.WordChar(previous.Text.Trim().LastChar())&&OcrTextLayout.WordChar(t[0]))))
                        Cells.Add(new Cell{Text=" ",Rect=RectangleF.Empty,Line=row});
                    for(int i=0;i<t.Length;i++)
                    {
                        float w=item.Bounds.Width/t.Length;
                        RectangleF r=item.CharacterBounds!=null&&item.CharacterBounds.Length==t.Length?item.CharacterBounds[i]:
                            new RectangleF(item.Bounds.X+i*w,item.Bounds.Y,w,item.Bounds.Height);
                        Cells.Add(new Cell{Text=t.Substring(i,1),Rect=r,Line=row});
                    }
                    previous=item;
                }
                row++;
            }
        }
        internal int Hit(PointF p)
        {
            for(int i=0;i<Cells.Count;i++){var r=Cells[i].Rect;if(r.IsEmpty)continue;r.Inflate(1,1);if(r.Contains(p))return i;}
            return -1;
        }
        internal int Nearest(PointF p)
        {
            float best=float.MaxValue;int index=-1;
            for(int i=0;i<Cells.Count;i++)
            {
                var r=Cells[i].Rect;if(r.IsEmpty)continue;
                float dx=p.X-r.X-r.Width/2,dy=p.Y-r.Y-r.Height/2,d=dx*dx+dy*dy*4;
                if(d<best){best=d;index=i;}
            }
            return index;
        }
        internal string Text()
        {
            if(!Selected)return "";
            int first=Math.Min(Anchor,End),last=Math.Max(Anchor,End);var b=new StringBuilder();
            for(int i=first;i<=last;i++){if(i>first&&Cells[i].Line!=Cells[i-1].Line)b.AppendLine();b.Append(Cells[i].Text);}
            return b.ToString();
        }
        internal void Draw(Graphics g,Point offset)
        {
            if(!Selected)return;
            using(var brush=new SolidBrush(Color.FromArgb(95,45,112,235)))
                for(int i=Math.Min(Anchor,End);i<=Math.Max(Anchor,End);i++)
                {
                    var r=Cells[i].Rect;if(r.IsEmpty)continue;r.Offset(offset.X,offset.Y);g.FillRectangle(brush,r);
                }
        }
    }
}
