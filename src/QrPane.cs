using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Reflection;

static class QrLibrary
{
    static Assembly loaded;
    public static void InstallResolver()
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e)
        {
            if(!String.Equals(new AssemblyName(e.Name).Name,"zxing",StringComparison.OrdinalIgnoreCase))return null;
            if(loaded!=null)return loaded;
            using(Stream input=typeof(QrLibrary).Assembly.GetManifestResourceStream("Shpora.Qr.ZXing.dll"))
            {
                if(input==null)return null;
                using(MemoryStream output=new MemoryStream()){input.CopyTo(output);loaded=Assembly.Load(output.ToArray());return loaded;}
            }
        };
    }
}

public sealed class QrContact
{
    public string First="",Last="",Company="",Job="",Phone="",Email="",Website="",Address="";
    public string DisplayName
    {
        get { string n=((First??"")+" "+(Last??"")).Trim();return n.Length==0?(Company??"").Trim():n; }
    }
    static string Escape(string value)
    {return (value??"").Trim().Replace("\\","\\\\").Replace("\r\n","\n").Replace("\r","\n").Replace("\n","\\n").Replace(";","\\;").Replace(",","\\,");}
    static void Add(StringBuilder sb,string property,string value)
    {if(!String.IsNullOrWhiteSpace(value))sb.Append(property).Append(':').Append(Escape(value)).Append("\r\n");}
    public string Payload()
    {
        if(String.IsNullOrWhiteSpace(DisplayName))return "";
        StringBuilder sb=new StringBuilder("BEGIN:VCARD\r\nVERSION:3.0\r\n");
        sb.Append("N:").Append(Escape(Last)).Append(';').Append(Escape(First)).Append(";;;\r\n");
        Add(sb,"FN",DisplayName);Add(sb,"ORG",Company);Add(sb,"TITLE",Job);
        Add(sb,"TEL;TYPE=CELL",Phone);Add(sb,"EMAIL;TYPE=INTERNET",Email);
        if(!String.IsNullOrWhiteSpace(Website))
        {
            string url=Website.Trim().Replace("\r","").Replace("\n","");
            if(url.IndexOf("://",StringComparison.Ordinal)<0)url="https://"+url;
            sb.Append("URL:").Append(url).Append("\r\n");
        }
        if(!String.IsNullOrWhiteSpace(Address))sb.Append("ADR;TYPE=WORK:;;").Append(Escape(Address)).Append(";;;;\r\n");
        return sb.Append("END:VCARD\r\n").ToString();
    }
}

sealed class QrContactDialog : Form
{
    readonly TextBox[] fields=new TextBox[8];
    public QrContact Contact {get;private set;}
    public QrContactDialog(QrContact contact,Color paper,Color ink,Font font)
    {
        Text="Контактная визитка";StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;ShowInTaskbar=false;
        BackColor=paper;ForeColor=ink;Font=font;
        int h=Math.Max(30,TextRenderer.MeasureText("M",font).Height+13);
        int w=Math.Max(420,TextRenderer.MeasureText("Организация",font).Width*3+100);
        ClientSize=new Size(w,8*(h+6)+h+32);
        string[] labels={"Имя","Фамилия","Организация","Должность","Телефон","E-mail","Сайт","Адрес"};
        string[] values={contact.First,contact.Last,contact.Company,contact.Job,contact.Phone,contact.Email,contact.Website,contact.Address};
        int labelWidth=Math.Max(110,TextRenderer.MeasureText("Организация",font).Width+15);
        for(int i=0;i<fields.Length;i++)
        {
            int y=12+i*(h+6);
            Label label=new Label{Text=labels[i],Bounds=new Rectangle(12,y,labelWidth,h),TextAlign=ContentAlignment.MiddleLeft,ForeColor=ink};
            Panel frame=new Panel{Bounds=new Rectangle(12+labelWidth,y,w-labelWidth-24,h),BackColor=paper};
            frame.Paint+=delegate(object sender,PaintEventArgs e)
            {
                Panel p=(Panel)sender;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                using(GraphicsPath path=PickerRoundButton.Shape(new Rectangle(1,1,p.Width-2,p.Height-2),6))
                using(Pen pen=new Pen(ink,1f))e.Graphics.DrawPath(pen,path);
            };
            TextBox box=new TextBox{Text=values[i]??"",BorderStyle=BorderStyle.None,BackColor=paper,ForeColor=ink,Font=font,AccessibleName=labels[i],MaxLength=250};
            box.Bounds=new Rectangle(7,Math.Max(2,(h-box.PreferredHeight)/2),frame.Width-14,box.PreferredHeight);
            fields[i]=box;frame.Controls.Add(box);Controls.Add(label);Controls.Add(frame);
        }
        int by=12+8*(h+6);
        Button ok=new PickerRoundButton(true){Text="Готово",Bounds=new Rectangle(12,by,w-24,h),BackColor=paper,ForeColor=ink};
        Controls.Add(ok);AcceptButton=ok;
        ok.Click+=delegate
        {
            QrContact result=new QrContact{First=fields[0].Text,Last=fields[1].Text,Company=fields[2].Text,Job=fields[3].Text,Phone=fields[4].Text,Email=fields[5].Text,Website=fields[6].Text,Address=fields[7].Text};
            if(String.IsNullOrWhiteSpace(result.DisplayName)){MessageBox.Show(this,"Введите имя или организацию.","Визитка");return;}
            Contact=result;DialogResult=DialogResult.OK;Close();
        };
        MinimalDialogChrome.Attach(this);
    }
}

sealed class QrLogoSlider : Control
{
    int value=14;
    public event EventHandler ValueChanged;
    public QrLogoSlider()
    {
        AccessibleName="Размер логотипа, проценты от матрицы";TabStop=true;Cursor=Cursors.Hand;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Selectable|ControlStyles.ResizeRedraw,true);
    }
    public int Value
    {
        get{return value;}
        set{int v=Math.Max(8,Math.Min(25,value));if(v==this.value)return;this.value=v;Invalidate();if(ValueChanged!=null)ValueChanged(this,EventArgs.Empty);}
    }
    void FromX(int x){Value=8+(int)Math.Round(17.0*(x-9)/Math.Max(1,Width-18));}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){Focus();Capture=true;FromX(e.X);}}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture&&e.Button==MouseButtons.Left)FromX(e.X);}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);Capture=false;}
    protected override bool IsInputKey(Keys key){return key==Keys.Left||key==Keys.Right||base.IsInputKey(key);}
    protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Right){Value+=e.KeyCode==Keys.Left?-1:1;e.Handled=true;}base.OnKeyDown(e);}
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
        int y=Height/2,x=9+(int)Math.Round((Width-18)*(Value-8)/17.0);
        using(Pen p=new Pen(Color.FromArgb(95,ForeColor),2f)){p.StartCap=p.EndCap=LineCap.Round;g.DrawLine(p,9,y,Width-9,y);}
        using(Pen p=new Pen(ForeColor,2f)){p.StartCap=p.EndCap=LineCap.Round;g.DrawLine(p,9,y,x,y);}
        using(SolidBrush b=new SolidBrush(BackColor))g.FillEllipse(b,x-5,y-5,10,10);
        using(Pen p=new Pen(ForeColor,1.5f))g.DrawEllipse(p,x-5,y-5,10,10);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
}

sealed class QrDesign
{
    readonly bool[,] matrix, protect;
    readonly SheetData data;
    public readonly int Modules, Units, Quiet;
    readonly bool roundDots;
    public readonly bool RoundFinders;
    public readonly string Payload;
    readonly Color ink, paper;
    public QrDesign(SheetData d,int roundGap=1,bool allowRoundFinders=true)
    {
        data=d;
        Payload=d.QrVCard?(d.QrContactData==null?"":d.QrContactData.Payload()):(d.QrText??"");
        if(String.IsNullOrEmpty(Payload))throw new ArgumentException("Введите данные");
        var hints=new Dictionary<ZXing.EncodeHintType,object>();
        hints[ZXing.EncodeHintType.CHARACTER_SET]="UTF-8";
        hints[ZXing.EncodeHintType.ERROR_CORRECTION]=ZXing.QrCode.Internal.ErrorCorrectionLevel.H;
        hints[ZXing.EncodeHintType.MARGIN]=0;
        var bits=new ZXing.QrCode.QRCodeWriter().encode(Payload,ZXing.BarcodeFormat.QR_CODE,0,0,hints);
        Modules=bits.Width;
        matrix=new bool[Modules,Modules];protect=new bool[Modules,Modules];
        for(int y=0;y<Modules;y++)for(int x=0;x<Modules;x++)
        {
            matrix[x,y]=bits[x,y];
            protect[x,y]=x==6||y==6||(x<9&&y<9)||(x>=Modules-8&&y<9)||(x<9&&y>=Modules-8);
        }
        // Keep alignment patterns square as well as finder and timing patterns.
        for(int y=2;y<Modules-2;y++)for(int x=2;x<Modules-2;x++)
        {
            bool match=true;
            for(int dy=-2;dy<=2&&match;dy++)for(int dx=-2;dx<=2;dx++)
            {
                int dist=Math.Max(Math.Abs(dx),Math.Abs(dy));
                if(matrix[x+dx,y+dy]!=(dist==2||dist==0)){match=false;break;}
            }
            if(match)for(int dy=-2;dy<=2;dy++)for(int dx=-2;dx<=2;dx++)protect[x+dx,y+dy]=true;
        }
        roundDots=d.QrDotMode==1||(d.QrDotMode<0&&d.QrRound);
        RoundFinders=roundDots&&allowRoundFinders;
        Quiet=d.QrRound&&!d.QrWideMargin?Math.Max(1,Math.Min(5,roundGap)):4;
        Units=d.QrRound?(int)Math.Ceiling((Modules+2*Quiet)*Math.Sqrt(2.0))+2:Modules+8;
        ink=Color.FromArgb(d.QrInk);paper=Color.FromArgb(d.QrPaper);
    }
    static string Hex(Color c){return String.Format(CultureInfo.InvariantCulture,"#{0:X2}{1:X2}{2:X2}",c.R,c.G,c.B);}
    static string Num(double n){return n.ToString("0.####",CultureInfo.InvariantCulture);}
    bool Dot(int x,int y){return roundDots&&!protect[x,y];}
    bool Finder(int x,int y)
    {
        return (x<7&&y<7)||(x>=Modules-7&&y<7)||(x<7&&y>=Modules-7);
    }
    IEnumerable<Point> FinderOrigins()
    {
        yield return new Point(0,0);yield return new Point(Modules-7,0);yield return new Point(0,Modules-7);
    }
    void DrawRoundFinders(Graphics g,Brush fore,int start,int step)
    {
        if(!RoundFinders)return;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        foreach(Point p in FinderOrigins())
        {
            float x=start+p.X*step,y=start+p.Y*step;
            using(GraphicsPath ring=new GraphicsPath(FillMode.Alternate))
            {
                ring.AddEllipse(x,y,7*step,7*step);
                ring.AddEllipse(x+step,y+step,5*step,5*step);
                g.FillPath(fore,ring);
            }
            g.FillEllipse(fore,x+2*step,y+2*step,3*step,3*step);
        }
    }
    double LogoUnits {get{return Math.Max(1.6,Modules*Math.Max(8,Math.Min(25,data.QrLogoPercent))/100.0);}}
    // Artwork only: no data outside the protected square. Compact style has a reduced quiet zone.
    IEnumerable<Point> Decoration()
    {
        if(!data.QrRound)yield break;
        double radius=Units/2.0-.65,center=(Modules-1)/2.0;
        int span=Units;
        for(int y=-span;y<Modules+span;y++)for(int x=-span;x<Modules+span;x++)
        {
            if(x>=-Quiet&&x<Modules+Quiet&&y>=-Quiet&&y<Modules+Quiet)continue;
            double dx=x-center,dy=y-center,dist=Math.Sqrt(dx*dx+dy*dy);
            if(dist>radius-(roundDots ? .48 : .72))continue;
            // Deliberately non-data circular mosaic, dense near the edge; no square locators.
            int hash=unchecked((x+847)*73856093^(y+931)*19349663)&0x7fffffff;
            if(hash%100<(dist>radius-1.8?78:60))yield return new Point(x,y);
        }
    }
    Bitmap LoadLogo()
    {
        if(String.IsNullOrEmpty(data.QrLogo))return null;
        using(MemoryStream ms=new MemoryStream(Convert.FromBase64String(data.QrLogo)))
        using(Image image=Image.FromStream(ms))return new Bitmap(image);
    }
    static RectangleF LogoRect(float x,float y,float n,Image logo)
    {
        float scale=Math.Min(n/logo.Width,n/logo.Height);float w=logo.Width*scale,h=logo.Height*scale;
        return new RectangleF(x+(n-w)/2,y+(n-h)/2,w,h);
    }
    public Bitmap Render(int pixels)
    {
        if(pixels<Units||pixels>8192)throw new ArgumentException("Неподходящий размер изображения");
        int step=Math.Max(1,pixels/Units),start=(pixels-Modules*step)/2;
        Bitmap image=new Bitmap(pixels,pixels,PixelFormat.Format32bppArgb);
        image.SetResolution(300,300);
        using(Graphics g=Graphics.FromImage(image))
        using(SolidBrush fore=new SolidBrush(ink))
        using(SolidBrush back=new SolidBrush(paper))
        {
            g.Clear(Color.Transparent);
            if(!data.QrTransparent)
            {
                if(data.QrRound){g.SmoothingMode=SmoothingMode.AntiAlias;g.FillEllipse(back,0,0,pixels,pixels);}
                else g.FillRectangle(back,0,0,pixels,pixels);
            }
            for(int y=0;y<Modules;y++)for(int x=0;x<Modules;x++)if(matrix[x,y]&&(!RoundFinders||!Finder(x,y)))
            {
                int px=start+x*step,py=start+y*step;
                if(Dot(x,y))
                {g.SmoothingMode=SmoothingMode.AntiAlias;g.FillEllipse(fore,px+step*.015f,py+step*.015f,step*.97f,step*.97f);}
                else {g.SmoothingMode=SmoothingMode.None;g.FillRectangle(fore,px,py,step,step);}
            }
            DrawRoundFinders(g,fore,start,step);
            if(data.QrRound)
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                foreach(Point dot in Decoration())
                {
                    float x=start+dot.X*step,y=start+dot.Y*step;
                    if(roundDots){g.SmoothingMode=SmoothingMode.AntiAlias;g.FillEllipse(fore,x+step*.015f,y+step*.015f,step*.97f,step*.97f);}
                    else{g.SmoothingMode=SmoothingMode.None;g.FillRectangle(fore,x,y,step,step);}
                }
            }
            using(Bitmap logo=LoadLogo())if(logo!=null)
            {
                float n=(float)(LogoUnits*step), pos=(pixels-n)/2;
                g.SmoothingMode=SmoothingMode.None;
                using(SolidBrush baseColor=new SolidBrush(data.QrTransparent?Color.White:paper))
                    g.FillRectangle(baseColor,pos-step,pos-step,n+2*step,n+2*step);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawImage(logo,LogoRect(pos,pos,n,logo));
            }
        }
        return image;
    }
    public string Svg(int pixels)
    {
        double start=(Units-Modules)/2.0;
        StringBuilder sb=new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"").Append(pixels).Append("\" height=\"").Append(pixels).Append("\" viewBox=\"0 0 ").Append(Units).Append(" ").Append(Units).Append("\">\n");
        if(!data.QrTransparent)
        {
            if(data.QrRound)sb.Append("<circle cx=\"").Append(Num(Units/2.0)).Append("\" cy=\"").Append(Num(Units/2.0)).Append("\" r=\"").Append(Num(Units/2.0)).Append("\" fill=\"").Append(Hex(paper)).Append("\"/>\n");
            else sb.Append("<rect width=\"100%\" height=\"100%\" fill=\"").Append(Hex(paper)).Append("\"/>\n");
        }
        sb.Append("<g fill=\"").Append(Hex(ink)).Append("\">\n");
        for(int y=0;y<Modules;y++)for(int x=0;x<Modules;x++)if(matrix[x,y]&&(!RoundFinders||!Finder(x,y)))
        {
            double px=start+x,py=start+y;
            if(Dot(x,y))sb.Append("<circle cx=\"").Append(Num(px+.5)).Append("\" cy=\"").Append(Num(py+.5)).Append("\" r=\"0.485\"/>\n");
            else sb.Append("<rect x=\"").Append(Num(px)).Append("\" y=\"").Append(Num(py)).Append("\" width=\"1\" height=\"1\"/>\n");
        }
        if(RoundFinders)foreach(Point finder in FinderOrigins())
        {
            string cx=Num(start+finder.X+3.5),cy=Num(start+finder.Y+3.5);
            sb.Append("<circle cx=\"").Append(cx).Append("\" cy=\"").Append(cy).Append("\" r=\"3\" fill=\"none\" stroke=\"").Append(Hex(ink)).Append("\" stroke-width=\"1\"/>\n");
            sb.Append("<circle cx=\"").Append(cx).Append("\" cy=\"").Append(cy).Append("\" r=\"1.5\"/>\n");
        }
        foreach(Point dot in Decoration())
        {
            if(roundDots)sb.Append("<circle cx=\"").Append(Num(start+dot.X+.5)).Append("\" cy=\"").Append(Num(start+dot.Y+.5)).Append("\" r=\"0.485\"/>\n");
            else sb.Append("<rect x=\"").Append(Num(start+dot.X)).Append("\" y=\"").Append(Num(start+dot.Y)).Append("\" width=\"1\" height=\"1\"/>\n");
        }
        sb.Append("</g>\n");
        using(Bitmap logo=LoadLogo())if(logo!=null)
        {
            double n=LogoUnits,pos=(Units-n)/2;
            sb.Append("<rect x=\"").Append(Num(pos-1)).Append("\" y=\"").Append(Num(pos-1)).Append("\" width=\"").Append(Num(n+2)).Append("\" height=\"").Append(Num(n+2)).Append("\" fill=\"").Append(Hex(data.QrTransparent?Color.White:paper)).Append("\"/>\n");
            sb.Append("<image x=\"").Append(Num(pos)).Append("\" y=\"").Append(Num(pos)).Append("\" width=\"").Append(Num(n)).Append("\" height=\"").Append(Num(n)).Append("\" preserveAspectRatio=\"xMidYMid meet\" xlink:href=\"data:image/png;base64,").Append(data.QrLogo).Append("\"/>\n");
        }
        return sb.Append("</svg>\n").ToString();
    }
    public static bool Verify(Bitmap image,string expected)
    {
        using(Bitmap solid=new Bitmap(image.Width,image.Height,PixelFormat.Format24bppRgb))
        {
            using(Graphics g=Graphics.FromImage(solid)){g.Clear(Color.White);g.InterpolationMode=InterpolationMode.NearestNeighbor;g.DrawImage(image,new Rectangle(0,0,image.Width,image.Height),0,0,image.Width,image.Height,GraphicsUnit.Pixel);}
            var reader=new ZXing.BarcodeReader();
            reader.Options.TryHarder=true;
            reader.Options.PossibleFormats=new List<ZXing.BarcodeFormat>{ZXing.BarcodeFormat.QR_CODE};
            var result=reader.Decode(solid);
            return result!=null&&String.Equals(result.Text,expected,StringComparison.Ordinal);
        }
    }
    public static bool VerifyTilted(Bitmap image,string expected)
    {
        int n=(int)Math.Ceiling(image.Width*1.25);
        using(Bitmap angled=new Bitmap(n,n,PixelFormat.Format24bppRgb))
        {
            using(Graphics g=Graphics.FromImage(angled))
            {
                g.Clear(Color.White);g.TranslateTransform(n/2f,n/2f);g.RotateTransform(12f);
                g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                g.DrawImage(image,new RectangleF(-image.Width/2f,-image.Height/2f,image.Width,image.Height),new RectangleF(0,0,image.Width,image.Height),GraphicsUnit.Pixel);
            }
            return Verify(angled,expected);
        }
    }
    int PreviewPixels {get{return Units*Math.Max(6,(int)Math.Ceiling(480.0/Units));}}
    bool VerifyRobust(Bitmap preview)
    {
        if(!Verify(preview,Payload))return false;
        if(!data.QrRound&&!RoundFinders)return true;
        int small=Math.Max(280,Units*4);
        using(Bitmap b=Render(small))
        {
            if(!Verify(b,Payload)||!VerifyTilted(b,Payload))return false;
        }
        int target=data.QrPixels>=128&&data.QrPixels<=1600&&data.QrPixels>=Units*3?data.QrPixels:Math.Max(720,Units*6);
        using(Bitmap b=Render(target))if(!Verify(b,Payload))return false;
        return true;
    }
    public static QrDesign CreateVerified(SheetData d,out Bitmap bitmap,out bool valid)
    {
        bitmap=null;valid=false;QrDesign last=null;
        int first=d.QrRound&&!d.QrWideMargin?1:4,lastGap=d.QrRound&&!d.QrWideMargin?4:first;
        bool preferRound=d.QrDotMode==1||(d.QrDotMode<0&&d.QrRound);
        // Prefer circular locators for dot style. Try successively larger clear zones before falling back to squares.
        int passes=preferRound?2:1;
        for(int pass=0;pass<passes;pass++)
        for(int gap=first;gap<=lastGap;gap++)
        {
            if(bitmap!=null){bitmap.Dispose();bitmap=null;}
            last=new QrDesign(d,gap,pass==0);
            bitmap=last.Render(last.PreviewPixels);
            valid=last.VerifyRobust(bitmap);
            if(valid)return last;
        }
        return last;
    }
    public static bool SelfTest()
    {
        string stage="initial";
        try
        {
            var d=new SheetData{IsQr=true,QrText="https://aidaprint.ru/ — печать, QR 2026"};
            foreach(bool round in new bool[]{false,true})
            foreach(bool transparent in new bool[]{false,true})
            foreach(int dotMode in new int[]{0,1})
            {
                stage="round="+round+", transparent="+transparent+", dots="+dotMode;
                d.QrRound=round;d.QrTransparent=transparent;d.QrDotMode=dotMode;
                Bitmap rendered;bool ok;QrDesign design=CreateVerified(d,out rendered,out ok);
                using(rendered)if(!ok)throw new InvalidOperationException("QR did not decode at "+stage);
                using(Bitmap b=design.Render(600))if(!Verify(b,d.QrText))throw new InvalidOperationException("QR at export size did not decode at "+stage);
                string svg=design.Svg(1200);
                System.Xml.XmlDocument xml=new System.Xml.XmlDocument();xml.LoadXml(svg);
                if(xml.DocumentElement.LocalName!="svg")throw new InvalidOperationException("SVG root");
                if(dotMode==1&&!svg.Contains("r=\"0.485\""))throw new InvalidOperationException("No circular modules");
            }
            stage="logo";d.QrRound=false;d.QrTransparent=false;d.QrDotMode=0;
            using(Bitmap icon=new Bitmap(24,24))using(MemoryStream ms=new MemoryStream())
            {
                using(Graphics g=Graphics.FromImage(icon)){g.Clear(Color.White);g.FillEllipse(Brushes.DarkGreen,2,2,20,20);}
                icon.Save(ms,ImageFormat.Png);d.QrLogo=Convert.ToBase64String(ms.ToArray());
            }
            QrDesign logoDesign=new QrDesign(d);
            using(Bitmap b=logoDesign.Render(600))if(!Verify(b,d.QrText))throw new InvalidOperationException("QR did not decode at logo");
            if(!logoDesign.Svg(1200).Contains("data:image/png;base64,"))throw new InvalidOperationException("Logo missing in SVG");
            stage="logo size";d.QrLogoPercent=10;
            string smallLogo=new QrDesign(d).Svg(1200);d.QrLogoPercent=20;
            if(smallLogo==new QrDesign(d).Svg(1200))throw new InvalidOperationException("Logo size unchanged");
            stage="short circular with logo";d.QrText="aidaprint.ru";d.QrRound=true;d.QrLogoPercent=14;d.QrDotMode=1;
            Bitmap shortBitmap;bool shortOk;QrDesign shortLogo=CreateVerified(d,out shortBitmap,out shortOk);
            using(shortBitmap)if(!shortOk)throw new InvalidOperationException("Circular QR with logo did not decode");
            using(Bitmap b=shortLogo.Render(600))if(!Verify(b,shortLogo.Payload))throw new InvalidOperationException("Circular QR with logo at export size did not decode");
            stage="max logo";d.QrLogoPercent=25;
            Bitmap maxLogo;bool maxOk;QrDesign maxDesign=CreateVerified(d,out maxLogo,out maxOk);
            using(maxLogo)if(!maxOk)throw new InvalidOperationException("Logo 25 percent did not decode");
            stage="short circular";d.QrLogo="";
            Bitmap shortPlain;bool plainOk;QrDesign shortDesign=CreateVerified(d,out shortPlain,out plainOk);
            using(shortPlain)if(!plainOk||shortDesign.Quiet>=4)throw new InvalidOperationException("Compact circular QR did not decode");
            if(!shortDesign.RoundFinders)throw new InvalidOperationException("Round finders did not decode for short QR");
            if(!shortDesign.Svg(1200).Contains("stroke-width=\"1\""))throw new InvalidOperationException("Circular finders absent in SVG");
            int decorations=0;foreach(Point dot in shortDesign.Decoration())decorations++;
            if(decorations==0)throw new InvalidOperationException("Decoration missing");
            d.QrWideMargin=true;Bitmap safeImage;bool safeOk;QrDesign safe=CreateVerified(d,out safeImage,out safeOk);
            using(safeImage)if(safe.Quiet!=4||!safeOk)throw new InvalidOperationException("Standard quiet zone failed");
            d.QrWideMargin=false;
            stage="vCard";d.QrVCard=true;d.QrRound=false;d.QrDotMode=0;
            d.QrContactData=new QrContact{First="Тест",Last="Контакт",Company="Тест, Печать",Phone="000",Email="test@example.invalid",Website="example.test",Address="Город; офис"};
            QrDesign contactDesign=new QrDesign(d);
            using(Bitmap b=contactDesign.Render(840))if(!Verify(b,contactDesign.Payload))throw new InvalidOperationException("vCard did not decode");
            if(!contactDesign.Payload.Contains("BEGIN:VCARD\r\nVERSION:3.0")||!contactDesign.Payload.Contains("ORG:Тест\\, Печать")||!contactDesign.Payload.Contains("URL:https://example.test"))throw new InvalidOperationException("Bad vCard payload");
            stage="resize preview";if(!QrPreview.VerifyResize())throw new InvalidOperationException("Preview redraw geometry failed");
            return true;
        }
        catch(Exception ex)
        {
            try{File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"qr-test.log"),stage+"\r\n"+ex.ToString());}catch{}
            return false;
        }
    }
}

sealed class QrPreview : Control
{
    Bitmap bitmap;
    public QrPreview(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
    public void SetImage(Bitmap b){if(bitmap!=null)bitmap.Dispose();bitmap=b;Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        if(bitmap==null)return;
        int n=Math.Min(Width,Height)-4;if(n<1)return;
        Rectangle r=new Rectangle((Width-n)/2,(Height-n)/2,n,n);
        using(SolidBrush white=new SolidBrush(Color.White))e.Graphics.FillRectangle(white,r);
        using(SolidBrush gray=new SolidBrush(Color.FromArgb(229,229,229)))
        {
            int tile=8;
            for(int y=r.Top;y<r.Bottom;y+=tile)for(int x=r.Left;x<r.Right;x+=tile)
                if(((x-r.Left)/tile+(y-r.Top)/tile)%2==0)e.Graphics.FillRectangle(gray,x,y,Math.Min(tile,r.Right-x),Math.Min(tile,r.Bottom-y));
        }
        e.Graphics.InterpolationMode=InterpolationMode.NearestNeighbor;e.Graphics.PixelOffsetMode=PixelOffsetMode.Half;
        e.Graphics.DrawImage(bitmap,r,0,0,bitmap.Width,bitmap.Height,GraphicsUnit.Pixel);
    }
    internal static bool VerifyResize()
    {
        using(QrPreview view=new QrPreview())
        {
            view.BackColor=Color.FromArgb(210,205,225);
            Bitmap mark=new Bitmap(48,48);using(Graphics g=Graphics.FromImage(mark))g.Clear(Color.Black);
            view.SetImage(mark);
            view.Size=new Size(120,120);
            using(Bitmap old=new Bitmap(120,120))view.DrawToBitmap(old,new Rectangle(0,0,120,120));
            view.Size=new Size(320,180);
            using(Bitmap current=new Bitmap(320,180))
            {
                view.DrawToBitmap(current,new Rectangle(0,0,320,180));
                return view.GetStyle(ControlStyles.ResizeRedraw)&&current.GetPixel(2,90).ToArgb()==view.BackColor.ToArgb()&&current.GetPixel(160,90).ToArgb()==Color.Black.ToArgb();
            }
        }
    }
    protected override void Dispose(bool disposing){if(disposing&&bitmap!=null){bitmap.Dispose();bitmap=null;}base.Dispose(disposing);}
}

sealed class QrBufferedPanel : Panel
{
    public QrBufferedPanel(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
}

public sealed class QrPane : Panel
{
    readonly SheetData data;
    readonly Action changed;
    readonly TextBox input=new TextBox(),size=new TextBox();
    readonly Panel field=new QrBufferedPanel();
    readonly QrPreview preview=new QrPreview();
    readonly PickerRoundButton square=new PickerRoundButton(true), round=new PickerRoundButton(true),
        fg=new PickerRoundButton(true){Swatch=true},bg=new PickerRoundButton(true){Swatch=true},trans=new PickerRoundButton(false){TextAlign=ContentAlignment.MiddleLeft},
        logo=new PickerRoundButton(true),png=new PickerRoundButton(true){GlyphId="export"},svg=new PickerRoundButton(true){GlyphId="export"};
    readonly Button textMode=new PickerRoundButton(true),cardMode=new PickerRoundButton(true),editCard=new PickerRoundButton(true),blocks=new PickerRoundButton(true),dots=new PickerRoundButton(true);
    readonly PickerRoundButton appearance=new PickerRoundButton(false){GlyphId="expand-block",Text="Оформление",TextAlign=ContentAlignment.MiddleLeft,AccessibleName="Раскрыть оформление"};
    readonly Label status=new Label(),px=new Label(),contactInfo=new Label(),logoSize=new Label();
    readonly QrLogoSlider logoSlider=new QrLogoSlider();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    readonly ToolTip hint=new ToolTip();
    Color ink,paper;
    QrDesign design;
    bool valid,loading,appearanceExpanded;
    int beforeExpandHeight,autoExpandHeight;
    public QrPane(SheetData d,Action save)
    {
        data=d;changed=save;loading=true;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        if(data.QrContactData==null)data.QrContactData=new QrContact();
        data.QrLogoPercent=Math.Max(8,Math.Min(25,data.QrLogoPercent));logoSlider.Value=data.QrLogoPercent;
        input.Multiline=true;input.WordWrap=true;input.ScrollBars=ScrollBars.None;input.BorderStyle=BorderStyle.None;
        input.AccessibleName="Текст или ссылка";input.MaxLength=4096;input.Text=d.QrText??"";
        size.BorderStyle=BorderStyle.None;size.TextAlign=HorizontalAlignment.Right;size.MaxLength=4;size.Text=Math.Max(128,Math.Min(8192,d.QrPixels)).ToString();
        size.AccessibleName="Размер PNG в пикселях";px.Text="px";px.TextAlign=ContentAlignment.MiddleLeft;
        textMode.Text="Текст / ссылка";cardMode.Text="Визитка";editCard.Text="Изменить";
        contactInfo.AutoEllipsis=true;contactInfo.TextAlign=ContentAlignment.MiddleLeft;
        logoSize.TextAlign=ContentAlignment.MiddleLeft;
        field.Controls.AddRange(new Control[]{input,contactInfo,editCard});
        field.Paint+=delegate(object sender,PaintEventArgs e)
        {
            if(field.Width<3||field.Height<3)return;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(GraphicsPath path=PickerRoundButton.Shape(new Rectangle(1,1,field.Width-2,field.Height-2),7))
            using(Pen pen=new Pen(ink,1f))e.Graphics.DrawPath(pen,path);
        };
        square.Text="Квадрат";round.Text="Круг";blocks.Text="Квадратики";dots.Text="Точки";fg.Text="Цвет кода";bg.Text="Фон кода";trans.Text="Прозрачный";logo.Text="Лого";
        png.Text="PNG";svg.Text="SVG";status.AutoEllipsis=true;status.TextAlign=ContentAlignment.MiddleCenter;
        foreach(Button b in new Button[]{square,round,blocks,dots,fg,bg,trans,logo,png,svg,textMode,cardMode,editCard})
        {b.FlatStyle=FlatStyle.Flat;b.UseVisualStyleBackColor=false;b.Cursor=Cursors.Hand;}
        Controls.AddRange(new Control[]{textMode,cardMode,field,appearance,square,round,blocks,dots,fg,bg,trans,logo,logoSize,logoSlider,preview,status,size,px,png,svg});
        appearance.Click+=delegate{ToggleAppearance();};
        hint.SetToolTip(appearance,"Цвет, форма, прозрачность и логотип");
        hint.SetToolTip(input,"Текст или ссылка для QR-кода");
        hint.SetToolTip(fg,"Цвет модулей QR-кода");hint.SetToolTip(bg,"Цвет фона");
        hint.SetToolTip(trans,"Включить или отключить прозрачный фон");
        hint.SetToolTip(logo,"Добавить или убрать логотип");
        hint.SetToolTip(logoSlider,"Размер логотипа: 8–25% ширины матрицы QR");
        hint.SetToolTip(cardMode,"Создать контактную визитку vCard");
        hint.SetToolTip(size,"Размер PNG от 128 до 8192 пикселей (300 dpi)");
        hint.SetToolTip(png,"Сохранить PNG");hint.SetToolTip(svg,"Сохранить векторный SVG");
        input.TextChanged+=delegate{data.QrText=input.Text;Changed();};
        textMode.Click+=delegate{data.QrVCard=false;Changed();FocusInput();};
        cardMode.Click+=delegate
        {
            if(data.QrVCard)return;
            if(String.IsNullOrWhiteSpace(data.QrContactData.DisplayName))EditContact();
            else {data.QrVCard=true;Changed();}
        };
        editCard.Click+=delegate{EditContact();};
        logoSlider.ValueChanged+=delegate{data.QrLogoPercent=logoSlider.Value;Changed();};
        size.TextChanged+=delegate{int p;if(Int32.TryParse(size.Text,out p)&&p>=128&&p<=8192){data.QrPixels=p;if(!loading)changed();}};
        square.Click+=delegate{data.QrRound=false;Changed();};
        round.Click+=delegate{data.QrRound=true;Changed();};
        blocks.Click+=delegate{data.QrDotMode=0;Changed();};
        dots.Click+=delegate{data.QrDotMode=1;Changed();};
        fg.Click+=delegate{Pick(false);};bg.Click+=delegate{Pick(true);};
        trans.Click+=delegate{data.QrTransparent=!data.QrTransparent;Changed();};
        logo.Click+=delegate{if(String.IsNullOrEmpty(data.QrLogo))ChooseLogo();else{data.QrLogo="";Changed();}};
        png.Click+=delegate{Export(false);};svg.Click+=delegate{Export(true);};
        timer.Interval=250;timer.Tick+=delegate{timer.Stop();Generate();};
        Resize+=delegate{Arrange();};
        Disposed+=delegate{timer.Stop();timer.Dispose();hint.Dispose();};
        loading=false;ApplyStyle(BackColor,ForeColor,Font);Generate();
    }
    int H{get{return Math.Max(26,TextRenderer.MeasureText("M",Font).Height+8);}}
    public Size MinimumLeafSize{get{
        int options=appearanceExpanded?4+(String.IsNullOrEmpty(data.QrLogo)?0:1):0;
        int height=33+4+(H+5)+(2*H+9)+(H+5)+options*(H+5)+100+2*H+11;
        return new Size(Math.Max(310,(TextRenderer.MeasureText("Прозрачный",Font).Width+30)*2+42),Math.Max(360,height));
    }}
    void UpdateMinimum(){Form owner=FindForm();if(owner!=null&&owner.MinimumSize!=MinimumLeafSize)owner.MinimumSize=MinimumLeafSize;}
    void ToggleAppearance()
    {
        Form owner=FindForm();if(!appearanceExpanded&&owner!=null)beforeExpandHeight=owner.Height;
        appearanceExpanded=!appearanceExpanded;RefreshStyle();UpdateMinimum();Arrange();
        if(owner!=null)
        {
            if(appearanceExpanded)autoExpandHeight=owner.Height>beforeExpandHeight?owner.Height:0;
            else if(autoExpandHeight>0&&owner.Height==autoExpandHeight)owner.Height=Math.Max(owner.MinimumSize.Height,beforeExpandHeight);
        }
        if(!appearanceExpanded)autoExpandHeight=0;
    }
    public void FocusInput(){if(data.QrVCard)editCard.Focus();else{input.Focus();input.SelectionStart=input.TextLength;}}
    static Color Mix(Color a,Color b){return Color.FromArgb((a.R*4+b.R)/5,(a.G*4+b.G)/5,(a.B*4+b.B)/5);}
    public void ApplyStyle(Color background,Color foreground,Font font)
    {
        paper=background;ink=foreground;BackColor=paper;ForeColor=ink;Font=font;
        foreach(Control c in Controls){c.BackColor=paper;c.ForeColor=ink;c.Font=font;}
        foreach(Control item in field.Controls){item.BackColor=paper;item.ForeColor=ink;item.Font=font;}
        RefreshStyle();Arrange();
    }
    void RefreshStyle()
    {
        textMode.BackColor=data.QrVCard?paper:Mix(paper,ink);
        cardMode.BackColor=data.QrVCard?Mix(paper,ink):paper;
        input.Visible=!data.QrVCard;contactInfo.Visible=editCard.Visible=data.QrVCard;
        QrContact contact=data.QrContactData;
        contactInfo.Text=String.IsNullOrWhiteSpace(contact.DisplayName)?"Контакт не заполнен":contact.DisplayName+
            (String.IsNullOrWhiteSpace(contact.Phone)?"":"\r\n"+contact.Phone);
        logoSize.Text="Лого "+data.QrLogoPercent+"%";
        appearance.GlyphId=appearanceExpanded?"collapse-block":"expand-block";
        appearance.AccessibleName=appearanceExpanded?"Свернуть оформление":"Раскрыть оформление";appearance.Invalidate();
        foreach(Control option in new Control[]{square,round,blocks,dots,fg,bg,trans,logo})option.Visible=appearanceExpanded;
        logoSize.Visible=logoSlider.Visible=appearanceExpanded&&!String.IsNullOrEmpty(data.QrLogo);
        square.BackColor=data.QrRound?paper:Mix(paper,ink);round.BackColor=data.QrRound?Mix(paper,ink):paper;
        bool dotMode=data.QrDotMode==1||(data.QrDotMode<0&&data.QrRound);
        blocks.BackColor=dotMode?paper:Mix(paper,ink);dots.BackColor=dotMode?Mix(paper,ink):paper;
        hint.SetToolTip(round,data.QrWideMargin?"Круг — стандартное поле 4 модуля":"Круг — компактное поле; стандартное поле можно включить в меню ○");
        trans.BackColor=paper;trans.GlyphId=data.QrTransparent?"checked":"unchecked";trans.Invalidate();
        logo.Text=String.IsNullOrEmpty(data.QrLogo)?"Лого":"Убрать лого";
        logo.GlyphId=String.IsNullOrEmpty(data.QrLogo)?"add":"close";logo.Invalidate();
        fg.BackColor=Color.FromArgb(data.QrInk);bg.BackColor=Color.FromArgb(data.QrPaper);
        fg.ForeColor=ShporaDesign.Contrast(fg.BackColor,Color.White)>ShporaDesign.Contrast(fg.BackColor,Color.Black)?Color.White:Color.Black;
        bg.ForeColor=ShporaDesign.Contrast(bg.BackColor,Color.White)>ShporaDesign.Contrast(bg.BackColor,Color.Black)?Color.White:Color.Black;
        hint.SetToolTip(fg,"Цвет кода: "+ColorTranslator.ToHtml(Color.FromArgb(data.QrInk)));
        hint.SetToolTip(bg,"Цвет фона: "+ColorTranslator.ToHtml(Color.FromArgb(data.QrPaper)));
        fg.Invalidate();bg.Invalidate();field.Invalidate();
    }
    void Arrange()
    {
        SuspendLayout();field.SuspendLayout();
        try
        {
        int h=H,w=Math.Max(1,ClientSize.Width-8),x=4,y=4,gap=5;
        int a=(w-gap)/2;
        textMode.Bounds=new Rectangle(x,y,a,h);cardMode.Bounds=new Rectangle(x+a+gap,y,w-a-gap,h);
        y+=h+gap;
        field.Bounds=new Rectangle(x,y,w,h*2+4);input.Bounds=new Rectangle(7,5,Math.Max(1,field.Width-14),Math.Max(1,field.Height-10));
        int editWidth=Math.Min(field.Width/2,Math.Max(86,TextRenderer.MeasureText(editCard.Text,Font).Width+15));
        contactInfo.Bounds=new Rectangle(7,3,Math.Max(1,field.Width-editWidth-15),field.Height-6);
        editCard.Bounds=new Rectangle(field.Width-editWidth-5,(field.Height-h)/2,editWidth,h);
        y=field.Bottom+gap;appearance.Bounds=new Rectangle(x,y,w,h);y+=h+gap;
        if(appearanceExpanded)
        {
            square.Bounds=new Rectangle(x,y,a,h);round.Bounds=new Rectangle(x+a+gap,y,w-a-gap,h);
            y+=h+gap;blocks.Bounds=new Rectangle(x,y,a,h);dots.Bounds=new Rectangle(x+a+gap,y,w-a-gap,h);
            y+=h+gap;fg.Bounds=new Rectangle(x,y,a,h);bg.Bounds=new Rectangle(x+a+gap,y,w-a-gap,h);
            y+=h+gap;trans.Bounds=new Rectangle(x,y,a,h);logo.Bounds=new Rectangle(x+a+gap,y,w-a-gap,h);y+=h+gap;
            if(!String.IsNullOrEmpty(data.QrLogo))
            {
                int lw=Math.Max(83,TextRenderer.MeasureText("Лого 25%",Font).Width+4);
                logoSize.Bounds=new Rectangle(x,y,lw,h);logoSlider.Bounds=new Rectangle(x+lw+5,y,Math.Max(20,w-lw-5),h);y+=h+gap;
            }
        }
        int bottom=ClientSize.Height-4;
        int exportY=Math.Max(y+h+103,bottom-h);
        int sizeWidth=Math.Max(45,TextRenderer.MeasureText("8192",Font).Width+6),pxWidth=TextRenderer.MeasureText("px",Font).Width+3;
        size.Bounds=new Rectangle(x,exportY+(h-size.PreferredHeight)/2,sizeWidth,size.PreferredHeight);px.Bounds=new Rectangle(size.Right+2,exportY,pxWidth,h);
        int bx=px.Right+gap,remaining=Math.Max(2,x+w-bx),bw=(remaining-gap)/2;
        png.Bounds=new Rectangle(bx,exportY,Math.Max(1,bw),h);svg.Bounds=new Rectangle(bx+bw+gap,exportY,Math.Max(1,remaining-bw-gap),h);
        status.Bounds=new Rectangle(x,exportY-h-3,w,h);
        int top=y;preview.Bounds=new Rectangle(x,top,w,Math.Max(1,status.Top-top-3));
        }
        finally{field.ResumeLayout(false);ResumeLayout(false);Invalidate(true);}
    }
    internal static bool VerifyCompactLayout()
    {
        using(QrPane p=new QrPane(new SheetData(),delegate{}))
        {
            foreach(float size in new[]{10f,12f,16f,20f})using(Font f=new Font("Segoe UI",size))
            {
                p.ApplyStyle(Color.Beige,Color.Black,f);
                p.Size=new Size(p.MinimumLeafSize.Width-18,p.MinimumLeafSize.Height-33);
                if(p.appearanceExpanded||p.square.Visible||p.logo.Visible||p.status.Top<=p.preview.Top||p.png.Bottom>p.Height)return false;
                p.ToggleAppearance();p.Size=new Size(p.MinimumLeafSize.Width-18,p.MinimumLeafSize.Height-33);
                if(!p.appearanceExpanded||!p.square.Visible||!p.logo.Visible||p.logo.Bottom>p.preview.Top||p.png.Bottom>p.Height)return false;
                p.ToggleAppearance();if(p.appearanceExpanded||p.square.Visible)return false;
            }
            return true;
        }
    }
    public void ToggleWideMargin(){data.QrWideMargin=!data.QrWideMargin;Changed();}
    void Changed()
    {
        if(loading)return;changed();RefreshStyle();UpdateMinimum();Arrange();
        timer.Stop();timer.Start();valid=false;status.Text="";png.Enabled=svg.Enabled=false;
    }
    void EditContact()
    {
        using(QrContactDialog dialog=new QrContactDialog(data.QrContactData,paper,ink,Font))
        {
            if(dialog.ShowDialog(FindForm())!=DialogResult.OK)return;
            data.QrContactData=dialog.Contact;data.QrVCard=true;Changed();
        }
    }
    void Pick(bool background)
    {
        using(ShporaColorDialog dialog=new ShporaColorDialog(Color.FromArgb(background?data.QrPaper:data.QrInk),paper,ink,background?"Фон QR":"Цвет QR"))
        {
            if(dialog.ShowDialog(FindForm())!=DialogResult.OK)return;
            if(background)data.QrPaper=dialog.SelectedColor.ToArgb();else data.QrInk=dialog.SelectedColor.ToArgb();
            Changed();
        }
    }
    void ChooseLogo()
    {
        using(OpenFileDialog dialog=new OpenFileDialog())
        {
            dialog.Filter="Изображения (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg";
            if(dialog.ShowDialog(FindForm())!=DialogResult.OK)return;
            try
            {
                using(Image image=Image.FromFile(dialog.FileName))
                {
                    float scale=Math.Min(1f,Math.Min(256f/image.Width,256f/image.Height));
                    using(Bitmap b=new Bitmap(Math.Max(1,(int)(image.Width*scale)),Math.Max(1,(int)(image.Height*scale)),PixelFormat.Format32bppArgb))
                    using(MemoryStream ms=new MemoryStream())
                    {
                        using(Graphics g=Graphics.FromImage(b)){g.Clear(Color.Transparent);g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(image,0,0,b.Width,b.Height);}
                        b.Save(ms,ImageFormat.Png);data.QrLogo=Convert.ToBase64String(ms.ToArray());
                    }
                }
                Changed();
            }
            catch(Exception e){MessageBox.Show(FindForm(),e.Message,"QR");}
        }
    }
    void Generate()
    {
        valid=false;design=null;png.Enabled=svg.Enabled=false;
        if(data.QrVCard?String.IsNullOrWhiteSpace(data.QrContactData.DisplayName):String.IsNullOrEmpty(data.QrText)){preview.SetImage(null);status.Text=data.QrVCard?"Заполните визитку":"Введите текст или ссылку";return;}
        try
        {
            Bitmap b;design=QrDesign.CreateVerified(data,out b,out valid);preview.SetImage(b);
            status.Text=valid?(data.QrTransparent?"✓ На белом фоне":"✓ Код считывается"):(String.IsNullOrEmpty(data.QrLogo)?"Не считывается — измените оформление":"Не считывается — уменьшите лого");
            bool wantsRound=data.QrDotMode==1||(data.QrDotMode<0&&data.QrRound);
            string info=design.Quiet<4?"Компактное поле: "+design.Quiet+" мод. Проверены разные размеры и наклон. Проверьте камерой; для печати доступно поле 4 модуля в меню ○.":"Стандартная защитная зона 4 модуля. Проверьте на готовом макете.";
            if(wantsRound&&!design.RoundFinders)info+=" Круглые реперы не прошли проверку; сохранены квадратные.";
            if(valid&&wantsRound&&!design.RoundFinders)status.Text="✓ Считывается (квадратные реперы)";
            hint.SetToolTip(status,info);
            png.Enabled=svg.Enabled=valid;
        }
        catch{preview.SetImage(null);status.Text="Не удалось создать QR — проверьте текст";}
    }
    bool Ready(out int pixels)
    {
        pixels=data.QrPixels;
        if(timer.Enabled){timer.Stop();Generate();}
        if(!valid||design==null){MessageBox.Show(FindForm(),"Сначала создайте считываемый QR-код.","QR");return false;}
        if(!Int32.TryParse(size.Text,out pixels)||pixels<128||pixels>8192||pixels<design.Units*3)
        {MessageBox.Show(FindForm(),"Выберите больший размер в пикселях (128–8192, не менее 3 пикселей на модуль).","QR");return false;}
        return true;
    }
    void Export(bool vector)
    {
        int pixels;if(!Ready(out pixels))return;
        using(SaveFileDialog dialog=new SaveFileDialog())
        {
            dialog.Filter=vector?"SVG (*.svg)|*.svg":"PNG (*.png)|*.png";dialog.FileName="QR";dialog.AddExtension=true;dialog.OverwritePrompt=true;
            if(dialog.ShowDialog(FindForm())!=DialogResult.OK)return;
            try
            {
                if(vector)File.WriteAllText(dialog.FileName,design.Svg(pixels),new UTF8Encoding(false));
                else using(Bitmap b=design.Render(pixels))
                {
                    if(!QrDesign.Verify(b,design.Payload)){MessageBox.Show(FindForm(),"Код в этом размере не считывается. Увеличьте размер.","QR");return;}
                    b.Save(dialog.FileName,ImageFormat.Png);
                }
                status.Text="Сохранено";
            }
            catch(Exception e){MessageBox.Show(FindForm(),e.Message,"QR");}
        }
    }
    public void CopyImage()
    {
        int pixels;if(!Ready(out pixels))return;
        try{using(Bitmap b=design.Render(pixels)){if(!QrDesign.Verify(b,design.Payload))return;Clipboard.SetImage(b);}status.Text="QR скопирован";}
        catch(Exception e){MessageBox.Show(FindForm(),e.Message,"QR");}
    }
    public void ShowLicense()
    {
        using(Stream stream=typeof(QrPane).Assembly.GetManifestResourceStream("Shpora.Qr.License"))
        using(StreamReader reader=new StreamReader(stream))
        using(Form dialog=ShporaTextDialog.Create("ZXing.Net — Apache 2.0",reader.ReadToEnd(),paper,ink))
            dialog.ShowDialog(FindForm());
    }

}

