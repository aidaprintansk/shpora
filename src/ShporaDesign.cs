using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.RegularExpressions;

// Approved Shpora design tokens: ASR tool palette v1.0, program icons v1.0,
// microglyphs v1.1 + disclosure chevrons. One source for geometry and colors.
// The planned entries are reserved tokens, not program launchers.
internal static class ShporaDesign
{
    internal sealed class ToolStyle
    {
        internal readonly string Id, Label, State, Path;
        internal readonly Color Paper, Ink;
        internal ToolStyle(string id,string label,string state,string paper,string ink,string path)
        {
            Id=id;Label=label;State=state;Path=path;
            Paper=ColorTranslator.FromHtml(paper);Ink=ColorTranslator.FromHtml(ink);
        }
    }
    internal static readonly ToolStyle[] Tools={
        new ToolStyle("note", "Листок", "active", "#F2EDD7", "#450A46", "M4 3.5H20V15.5L15 20.5H4Z M15 20.5V15.5H20"),
        new ToolStyle("calc", "Калькулятор", "active", "#DDE8F6", "#243F63", "M6 3.5H18V20.5H6Z M9 6.5H15V10H9Z M9 14h.1 M15 14h.1 M9 17.5h.1 M15 17.5h.1"),
        new ToolStyle("picker", "Picker", "active", "#F2DDEB", "#642B58", "M4 20L5 16L14 7L17 10L8 19Z M13 8L17 4L20 7L16 11"),
        new ToolStyle("qr", "QR-генератор", "active", "#DCECE0", "#214C3B", "M3.5 3.5h6v6h-6Z M14.5 3.5h6v6h-6Z M3.5 14.5h6v6h-6Z M14.5 14.5v3h3v3h3 M20.5 13.5v3 M13.5 20.5h2"),
        new ToolStyle("list", "Чек-лист", "active", "#F1E0B9", "#58431B", "M4 6l2 2 3-4 M12 6h8 M4 12l2 2 3-4 M12 12h8 M4 18l2 2 3-4 M12 18h8"),
        new ToolStyle("image", "Оптимизатор изображений", "active", "#E5DFF3", "#453464", "M3.5 4.5H20.5V19.5H3.5Z M6 16l4-4 3 3 2-2 3 3 M8 8h.1"),
        new ToolStyle("game", "Игровой листок", "active", "#30343B", "#F4E9D7", "M7 6.5H17C19 6.5 20 8 20.5 10L22 15.5C22.5 18.5 20 20.5 17.5 18L15 15.5H9L6.5 18C4 20.5 1.5 18.5 2 15.5L3.5 10C4 8 5 6.5 7 6.5Z M6 11.5h5 M8.5 9v5 M16 11h.1 M19 13h.1"),
        new ToolStyle("palettes", "Палитры", "active", "#EDD6D9", "#6B3442", "M12 3.5A8.5 8.5 0 1 0 12 20.5H13.8A1.8 1.8 0 0 0 15.6 18.7C15.6 17.7 14.7 17.2 14.7 16.3C14.7 14.7 17 14.7 18 14.7C21 14.7 21 11.4 19.8 8.8A8.5 8.5 0 0 0 12 3.5Z M7 11h.15 M9.5 7.5h.15 M14 7h.15 M17 10h.15"),
        new ToolStyle("imposition", "Раскладка", "planned", "#DDE3C7", "#3E4F28", "M3.5 4.5H20.5V19.5H3.5Z M12 4.5v15 M3.5 12h17"),
        new ToolStyle("run", "Тираж", "planned", "#F4DCCA", "#703B29", "M4 4.5H20V14H4Z M4 17.5H20 M4 21H20"),
        new ToolStyle("paper-weight", "Вес бумаги", "planned", "#D4E5E7", "#254F56", "M9.5 9V6a2.5 2.5 0 0 1 5 0v3 M7.5 9H16.5L21 20H3Z"),
        new ToolStyle("units", "Перевод мм/px", "planned", "#D5DAF0", "#36416A", "M4 7H20L16.5 3.5 M20 17H4L7.5 20.5 M7.5 10.5h.1 M12 10.5h.1 M16.5 13.5h.1"),
        new ToolStyle("ruler", "Линейка", "planned", "#E3E5E9", "#3C4B55", "M3.5 7H20.5V17H3.5Z M8 7v4 M12 7v6 M16 7v4"),
        new ToolStyle("timer", "Таймер", "planned", "#F3D0C9", "#74332E", "M12 6A7.5 7.5 0 1 0 12 21A7.5 7.5 0 0 0 12 6Z M9.5 3H14.5 M12 9.5v4l3 2"),
        new ToolStyle("text-count", "Счётчик текста", "planned", "#CFE4F1", "#244D65", "M4 5h16 M4 9h12 M4 13h8 M14 16.5h6 M14 19.5h6 M16 14.5v7 M19 14.5v7"),
        new ToolStyle("clipboard", "Буфер обмена", "planned", "#E7DCD1", "#594133", "M9 5H5V21H19V5H15 M9 3H15V7H9Z M8 11h8 M8 15h8"),
        new ToolStyle("magnifier", "Экранная лупа", "planned", "#CFE8E1", "#234F49", "M10 3.5A6.5 6.5 0 1 0 10 16.5A6.5 6.5 0 0 0 10 3.5Z M15 15l5.5 5.5 M7 10h6 M10 7v6"),
    };
    static readonly Dictionary<string,string> MicroPaths=new Dictionary<string,string> {
        {"menu", "M12 7.5A4.5 4.5 0 1 0 12 16.5A4.5 4.5 0 0 0 12 7.5Z"},
        {"minimize", "M7 16H17"},
        {"close", "M7.5 7.5L16.5 16.5 M16.5 7.5L7.5 16.5"},
        {"delete", "M7 8.5H17 M10 6H14 M8 8.5L9 18H15L16 8.5"},
        {"copy", "M9 9H18V18H9Z M6 15V6H15"},
        {"back", "M14.25 7.5L9.75 12L14.25 16.5"},
        {"forward", "M9.75 7.5L14.25 12L9.75 16.5"},
        {"add", "M12 6V18 M6 12H18"},
        {"up", "M12 6V18 M8 10L12 6L16 10"},
        {"down", "M12 6V18 M8 14L12 18L16 14"},
        {"unchecked", "M12 6A6 6 0 1 0 12 18A6 6 0 0 0 12 6Z"},
        {"checked", "M12 6A6 6 0 1 0 12 18A6 6 0 0 0 12 6Z M9 12L11 14L15 10"},
        {"left", "M6 12H18 M10 8L6 12L10 16"},
        {"right", "M6 12H18 M14 8L18 12L14 16"},
        {"folder", "M5.5 7H10L12 9H18.5V18H5.5Z"},
        {"export", "M12 5V14 M8.5 10.5L12 14L15.5 10.5 M6.5 16V19H17.5V16"},
        {"update", "M17.5 10A6 6 0 1 0 18 13.5 M17.5 5.5V10H13"},
        {"expand-block", "M7.5 9.75L12 14.25L16.5 9.75"},
        {"collapse-block", "M7.5 14.25L12 9.75L16.5 14.25"},
    };
    internal static ToolStyle Palette(string id)
    {
        foreach(ToolStyle style in Tools)if(style.Id==id)return style;
        return null;
    }
    internal static string PathFor(string id)
    {
        ToolStyle tool=Palette(id);
        if(tool!=null)return tool.Path;
        string path;
        return MicroPaths.TryGetValue(id,out path)?path:null;
    }
    internal static float Dpi(Graphics g)
    {return Math.Max(.75f,Math.Min(3f,g.DpiX/96f));}
    internal static RectangleF Centered(RectangleF r,float side)
    {
        side=Math.Max(1f,Math.Min(side,Math.Min(r.Width,r.Height)));
        return new RectangleF(r.X+(r.Width-side)/2,r.Y+(r.Height-side)/2,side,side);
    }
    internal static void Draw(Graphics g,string id,RectangleF canvas,Color ink)
    {
        string path=PathFor(id);
        if(path==null||canvas.Width<=0||canvas.Height<=0)return;
        float side=Math.Min(canvas.Width,canvas.Height);
        RectangleF target=Centered(canvas,side);
        GraphicsState saved=g.Save();
        try
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(GraphicsPath shape=BuildPath(path))
            using(Pen p=new Pen(ink,Palette(id)!=null?1.75f:1.7f))
            {
                p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
                g.TranslateTransform(target.X,target.Y);
                g.ScaleTransform(side/24f,side/24f);
                g.DrawPath(p,shape);
            }
        }
        finally {g.Restore(saved);}
    }

    // Only the SVG subset used by the registry. SVG arcs use endpoint form;
    // all stored rotations are zero; relative and implicit repeats supported.
    static readonly Regex Token=new Regex(@"[MmLlHhVvCcAaZz]|[-+]?(?:\d*\.\d+|\d+\.?\d*)(?:[eE][-+]?\d+)?",RegexOptions.CultureInvariant);
    static float Number(MatchCollection tokens,ref int i)
    {
        if(i>=tokens.Count||Char.IsLetter(tokens[i].Value[0]))throw new FormatException("Incomplete Shpora icon path");
        return Single.Parse(tokens[i++].Value,CultureInfo.InvariantCulture);
    }
    static PointF ReadPoint(MatchCollection tokens,ref int i,PointF from,bool relative)
    {
        float x=Number(tokens,ref i),y=Number(tokens,ref i);
        return new PointF(x+(relative?from.X:0),y+(relative?from.Y:0));
    }
    internal static GraphicsPath BuildPath(string data)
    {
        MatchCollection tokens=Token.Matches(data);
        GraphicsPath p=new GraphicsPath();
        try
        {
            PointF current=new PointF(),start=new PointF();
            char command=' ';int i=0;
            while(i<tokens.Count)
            {
                if(Char.IsLetter(tokens[i].Value[0]))command=tokens[i++].Value[0];
                bool relative=Char.IsLower(command);char op=Char.ToUpperInvariant(command);
                PointF end,first,second;
                switch(op)
                {
                    case 'M':
                        current=ReadPoint(tokens,ref i,current,relative);start=current;
                        p.StartFigure();command=relative?'l':'L';break;
                    case 'L':
                        end=ReadPoint(tokens,ref i,current,relative);p.AddLine(current,end);current=end;break;
                    case 'H':
                        end=new PointF(Number(tokens,ref i)+(relative?current.X:0),current.Y);p.AddLine(current,end);current=end;break;
                    case 'V':
                        end=new PointF(current.X,Number(tokens,ref i)+(relative?current.Y:0));p.AddLine(current,end);current=end;break;
                    case 'C':
                        first=ReadPoint(tokens,ref i,current,relative);second=ReadPoint(tokens,ref i,current,relative);
                        end=ReadPoint(tokens,ref i,current,relative);p.AddBezier(current,first,second,end);current=end;break;
                    case 'A':
                        float rx=Number(tokens,ref i),ry=Number(tokens,ref i),rotation=Number(tokens,ref i);
                        bool large=Number(tokens,ref i)!=0,sweep=Number(tokens,ref i)!=0;
                        end=ReadPoint(tokens,ref i,current,relative);
                        if(rotation!=0)throw new FormatException("Unsupported rotated Shpora icon arc");
                        Arc(p,current,end,rx,ry,large,sweep);current=end;break;
                    case 'Z':
                        p.CloseFigure();current=start;command=' ';break;
                    default:throw new FormatException("Unsupported Shpora icon path command: "+command);
                }
            }
            return p;
        }
        catch {p.Dispose();throw;}
    }
    static void Arc(GraphicsPath p,PointF a,PointF b,double rx,double ry,bool large,bool sweep)
    {
        rx=Math.Abs(rx);ry=Math.Abs(ry);
        if(Math.Abs(a.X-b.X)<1e-6&&Math.Abs(a.Y-b.Y)<1e-6)return;
        if(rx<1e-6||ry<1e-6){p.AddLine(a,b);return;}
        double dx=(a.X-b.X)/2.0,dy=(a.Y-b.Y)/2.0;
        double scale=dx*dx/(rx*rx)+dy*dy/(ry*ry);
        if(scale>1){scale=Math.Sqrt(scale);rx*=scale;ry*=scale;}
        double rxs=rx*rx,rys=ry*ry;
        double v=(rxs*rys-rxs*dy*dy-rys*dx*dx)/(rxs*dy*dy+rys*dx*dx);
        double k=(large==sweep?-1:1)*Math.Sqrt(Math.Max(0,v));
        double cx=k*rx*dy/ry,cy=-k*ry*dx/rx;
        double start=Math.Atan2((dy-cy)/ry,(dx-cx)/rx);
        double finish=Math.Atan2((-dy-cy)/ry,(-dx-cx)/rx);
        double delta=finish-start;
        if(sweep&&delta<0)delta+=2*Math.PI;
        if(!sweep&&delta>0)delta-=2*Math.PI;
        cx+=(a.X+b.X)/2.0;cy+=(a.Y+b.Y)/2.0;
        p.AddArc((float)(cx-rx),(float)(cy-ry),(float)(2*rx),(float)(2*ry),
            (float)(start*180/Math.PI),(float)(delta*180/Math.PI));
    }

    static double Channel(byte value)
    {double c=value/255.0;return c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4);}
    static double Luminance(Color c)
    {return .2126*Channel(c.R)+.7152*Channel(c.G)+.0722*Channel(c.B);}
    internal static double Contrast(Color a,Color b)
    {
        double x=Luminance(a),y=Luminance(b);
        return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }
    internal static bool SelfTest()
    {
        HashSet<int> colors=new HashSet<int>();
        List<string> ids=new List<string>();
        foreach(ToolStyle tool in Tools)
        {
            if(!colors.Add(tool.Paper.ToArgb())||Contrast(tool.Paper,tool.Ink)<4.5)return false;
            ids.Add(tool.Id);
        }
        if(Tools.Length!=17||MicroPaths.Count!=19)return false;
        ids.AddRange(MicroPaths.Keys);
        foreach(string id in ids)
        {
            using(GraphicsPath path=BuildPath(PathFor(id)))
            {
                RectangleF bounds=path.GetBounds();
                if(path.PointCount<2||bounds.Left<0||bounds.Top<0||bounds.Right>24||bounds.Bottom>24)return false;
            }
            foreach(int size in new int[]{16,20,24,32})
            using(Bitmap bitmap=new Bitmap(size,size))
            using(Graphics g=Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);Draw(g,id,new RectangleF(0,0,size,size),Color.Black);
                bool nonempty=false;
                for(int y=0;y<size&&!nonempty;y++)for(int x=0;x<size;x++)
                    if(bitmap.GetPixel(x,y).A>0){nonempty=true;break;}
                if(!nonempty)return false;
            }
        }
        return true;
    }
}

