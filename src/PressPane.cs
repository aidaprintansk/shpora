using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

// Decimal millimetres. Gap is additional clear space between bleed rectangles.
internal sealed class PressPlan
{
    internal sealed class Grid
    {
        internal int Columns, Rows;
        internal decimal X, Y, W, H;
        internal int Count { get { return Columns * Rows; } }
        internal string Shape { get { return Columns + " × " + Rows; } }
    }

    internal decimal SheetW, SheetH, Margin, Bleed, Gap, TrimW, TrimH;
    internal Grid First, Second;
    internal int Count, Sheets, Extra, Quantity;
    internal decimal NetGrams, StockGrams;
    internal string Pattern { get { return First.Shape + (Second == null ? "" : " + " + Second.Shape); } }

    internal static decimal Mass(decimal w, decimal h, decimal gsm, int count)
    {
        return w * h * gsm * count / 1000000m;
    }

    internal static decimal ConvertSize(decimal value, decimal dpi, bool toPixels)
    {
        return toPixels ? Decimal.Round(value * dpi / 25.4m, 0, MidpointRounding.AwayFromZero)
                        : value * 25.4m / dpi;
    }

    static int Fit(decimal space, decimal pitch)
    {
        return (int)Decimal.Floor(space / pitch);
    }

    // One cut divides the printable area into two rectangular grids.
    // Scan both horizontal and vertical cuts. Prefer a uniform grid on ties.
    void Scan(bool across)
    {
        decimal width = (across ? SheetH : SheetW) - 2 * Margin + Gap;
        decimal height = (across ? SheetW : SheetH) - 2 * Margin + Gap;
        decimal a = (across ? TrimH : TrimW) + 2 * Bleed + Gap;
        decimal b = (across ? TrimW : TrimH) + 2 * Bleed + Gap;
        int n = Fit(width, a), m = Fit(width, b), rows = Fit(height, b);
        if (n == 0 || m == 0) return;
        for (int i = 1; i <= rows; i++)
        {
            int j = Fit(height - i * b, a);
            if (j == 0 || i * n + j * m <= Count) continue;
            First = Block(n, i, a, b, 0, across);
            Second = Block(m, j, b, a, i * b, across);
            Count = First.Count + Second.Count;
        }
    }

    Grid Block(int columns, int rows, decimal w, decimal h, decimal offset, bool across)
    {
        return new Grid {
            Columns = across ? rows : columns, Rows = across ? columns : rows,
            X = Margin + (across ? offset : 0), Y = Margin + (across ? 0 : offset),
            W = (across ? h : w) - Gap, H = (across ? w : h) - Gap
        };
    }

    void Uniform(decimal w, decimal h)
    {
        decimal a = w + 2 * Bleed + Gap, b = h + 2 * Bleed + Gap;
        int cols = Fit(SheetW - 2 * Margin + Gap, a);
        int rows = Fit(SheetH - 2 * Margin + Gap, b);
        if (cols * rows <= Count) return;
        First = Block(cols, rows, a, b, 0, false);
        Count = First.Count;
    }

    // Mode: 0 mixed allowed, 1 best uniform, 2 original, 3 rotated.
    internal static PressPlan Calculate(decimal sw, decimal sh, decimal w, decimal h,
        decimal margin, decimal bleed, decimal gap, int quantity, int extra, decimal gsm, int mode)
    {
        PressPlan p = new PressPlan { SheetW = sw, SheetH = sh, TrimW = w, TrimH = h,
            Margin = margin, Bleed = bleed, Gap = gap, Quantity = quantity, Extra = extra };
        if (2 * margin >= sw || 2 * margin >= sh) return p;
        if (mode != 3) p.Uniform(w, h);
        if (mode != 2) p.Uniform(h, w);
        if (mode == 0 && w != h && p.Count > 0) { p.Scan(false); p.Scan(true); }
        if (p.Count > 0)
        {
            p.Sheets = 1 + (quantity - 1) / p.Count;
            p.NetGrams = Mass(w, h, gsm, quantity);
            p.StockGrams = Mass(sw, sh, gsm, p.Sheets + extra);
        }
        return p;
    }
}

internal sealed class PressPane : Panel
{
    readonly SheetData sheet;
    readonly Action save;
    readonly ToolTip hint = new ToolTip();
    readonly Button[] tabs = new Button[4];
    readonly Button stock, trim, mode, copy, reverse, advancedButton, toQuantity, fromLayout, weightStock, weightTrim;
    readonly TextBox[] fields;
    readonly Label[] labels;
    readonly Label headline = new Label(), details = new Label();
    readonly Proof proof = new Proof();
    readonly Font regular = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
    readonly Font bold = new Font("Segoe UI", 23, FontStyle.Bold, GraphicsUnit.Pixel);
    readonly string[] modes = { "Авто · смешанная", "Одна сетка", "Без поворота", "Поворот 90°" };
    // First fourteen slots are unchanged from 1.6.2. The remaining fields
    // are the independent yield and paper dimensions.
    readonly string[] defaults = {
        "320","450","90","50","5","2","0","1000","300","0","100","210","297","300","24","320","450"
    };
    readonly string[] titles = {
        "Ширина, мм","Высота, мм","Ширина, мм","Высота, мм","Поля, мм","Вылет, мм","Зазор, мм",
        "Тираж, шт.","Плотность, г/м²","Запас, листов","Количество, шт.","Ширина, мм","Высота, мм","DPI",
        "Штук на листе","Ширина, мм","Высота, мм"
    };
    int tab, rotation;
    bool fromPixels, ready, expanded;
    string summary = "";
    Color soft, line;

    internal PressPane(SheetData data, Action changed)
    {
        sheet=data; save=changed; DoubleBuffered=true; Font=regular;
        fields=new TextBox[defaults.Length]; labels=new Label[fields.Length];
        string[] extraState=(data.PressToolsValues??"").Split('|');
        string[] old=extraState.Length==fields.Length+3?extraState:(data.PressValues??"").Split('|');
        bool legacy=old.Length==17, current=old.Length==fields.Length+3;
        if(legacy)
        {
            int previous=Index(old[14],3);
            tab=previous==0?0:previous+1;
            rotation=Index(old[15],4); fromPixels=old[16]=="1";
        }
        else if(current)
        {
            tab=Index(old[fields.Length],4);
            rotation=Index(old[fields.Length+1],4); fromPixels=old[fields.Length+2]=="1";
        }
        for(int i=0;i<fields.Length;i++)
        {
            string value=current||(legacy&&i<14)?old[i]:defaults[i];
            if(legacy&&i>=15)value=old[i-15];
            labels[i]=new Label {Text=titles[i],TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
            fields[i]=new TextBox {BorderStyle=BorderStyle.FixedSingle,MaxLength=12,
                TextAlign=HorizontalAlignment.Center,TabIndex=i+20,Text=value,Font=regular};
            fields[i].TextChanged+=delegate{Changed();};
            fields[i].Enter+=delegate(object sender,EventArgs e){((TextBox)sender).SelectAll();};
            fields[i].KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyCode==Keys.Enter){SelectNextControl((Control)sender,true,true,true,true);e.SuppressKeyPress=true;}
            };
            Controls.Add(labels[i]);Controls.Add(fields[i]);
        }
        if(legacy)
        {
            try{fields[14].Text=CalculateLayout().Count.ToString(CultureInfo.InvariantCulture);}
            catch(FormatException){fields[14].Text="";}
        }
        tabs[0]=MakeButton("Раскладка",delegate{Switch(0);});
        tabs[1]=MakeButton("Тираж",delegate{Switch(1);});
        tabs[2]=MakeButton("Вес бумаги",delegate{Switch(2);});
        tabs[3]=MakeButton("мм ⇄ px",delegate{Switch(3);});
        for(int i=0;i<tabs.Length;i++)tabs[i].TabIndex=i;
        stock=MakeButton("Лист ▾",delegate{Formats(tab==2?15:0);});
        trim=MakeButton("Изделие ▾",delegate{Formats(2);});
        mode=MakeButton("",ChooseMode);
        advancedButton=MakeButton("",delegate{expanded=!expanded;Switch(0);});
        toQuantity=MakeButton("В расчёт тиража  →",delegate{TransferYield(true);});
        fromLayout=MakeButton("Из раскладки",delegate{TransferYield(false);});
        weightStock=MakeButton("Листы тиража",delegate{TransferWeight(false);});
        weightTrim=MakeButton("Готовый тираж",delegate{TransferWeight(true);});
        copy=MakeButton("Копировать расчёт",CopyResult);
        reverse=MakeButton("",Reverse);
        hint.SetToolTip(fields[4],"Одинаковое непечатное поле с каждой стороны листа");
        hint.SetToolTip(fields[5],"Вылет за линию реза с каждой стороны изделия");
        hint.SetToolTip(fields[6],"Дополнительное расстояние между вылетами изделий");
        hint.SetToolTip(fields[9],"Дополнительные целые листы на приладку и брак");
        hint.SetToolTip(fields[14],"Количество изделий на одном печатном листе");
        hint.SetToolTip(proof,"Светлая область — изделие, цветная кайма — вылет. Показан полный лист.");
        hint.SetToolTip(mode,"Разрешённая ориентация изделий");
        hint.SetToolTip(weightStock,"Подставить формат печатного листа и количество листов с запасом");
        hint.SetToolTip(weightTrim,"Подставить обрезной формат и заказанное количество изделий");
        headline.Font=bold; headline.TextAlign=ContentAlignment.MiddleCenter;
        details.TextAlign=ContentAlignment.MiddleCenter; headline.AutoEllipsis=details.AutoEllipsis=true;
        Controls.Add(headline);Controls.Add(details);Controls.Add(proof);
        ready=true; Switch(tab);
    }

    static int Index(string s,int max)
    {
        int n;return Int32.TryParse(s,out n)&&n>=0&&n<max?n:0;
    }
    Button MakeButton(string title,Action run)
    {
        Button b=new PressButton{Text=title,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,
            UseVisualStyleBackColor=false,Margin=System.Windows.Forms.Padding.Empty};
        b.Click+=delegate{run();};Controls.Add(b);return b;
    }
    Color Tint(int amount)
    {
        Color a=BackColor,b=ForeColor;
        return Color.FromArgb((a.R*(100-amount)+b.R*amount)/100,
            (a.G*(100-amount)+b.G*amount)/100,(a.B*(100-amount)+b.B*amount)/100);
    }
    internal void ApplyStyle(Color paper,Color ink)
    {
        BackColor=paper;ForeColor=ink;soft=Tint(8);line=Tint(25);
        foreach(Control c in Controls)
        {
            Button b=c as Button;
            if(b!=null)
            {
                b.BackColor=soft;b.ForeColor=ink;b.FlatAppearance.BorderColor=line;
                b.FlatAppearance.MouseOverBackColor=Tint(16);
            }
            if(c is TextBox){c.BackColor=soft;c.ForeColor=ink;}
        }
        StyleTabs();proof.Invalidate();Invalidate(true);
    }
    void StyleTabs()
    {
        for(int i=0;i<tabs.Length;i++)
        {
            tabs[i].BackColor=i==tab?ForeColor:soft;
            tabs[i].ForeColor=i==tab?BackColor:ForeColor;
            tabs[i].FlatAppearance.MouseOverBackColor=i==tab?Tint(85):Tint(16);
            tabs[i].Invalidate();
        }
    }

    void Switch(int index)
    {
        tab=index;ShporaLog.Write("press.tab index="+index);
        SuspendLayout();
        for(int i=0;i<fields.Length;i++)
        {
            bool show=tab==0?(i<4||(expanded&&i>=4&&i<=6)):
                tab==1?(i==7||i==9||i==14):
                tab==2?(i==8||i==10||i==15||i==16):(i>=11&&i<=13);
            labels[i].Visible=fields[i].Visible=show;
        }
        labels[11].Text=fromPixels?"Ширина, px":"Ширина, мм";
        labels[12].Text=fromPixels?"Высота, px":"Высота, мм";
        trim.Visible=proof.Visible=advancedButton.Visible=toQuantity.Visible=tab==0;
        mode.Visible=tab==0&&expanded;
        stock.Visible=tab==0||tab==2;
        fromLayout.Visible=tab==1;
        weightStock.Visible=weightTrim.Visible=tab==2;
        reverse.Visible=tab==3;
        reverse.Text=fromPixels?"Пиксели → мм    ⇄":"Миллиметры → px    ⇄";
        StyleTabs();FitWindow();Arrange();ResumeLayout();Changed();
    }

    void FitWindow()
    {
        Form owner=FindForm();
        if(owner==null)return;
        Size min=new Size(376,tab==0?(expanded?535:470):350);
        if(owner.MinimumSize!=min)owner.MinimumSize=min;
        if(owner.Width<min.Width||owner.Height<min.Height)
            owner.Size=new Size(Math.Max(owner.Width,min.Width),Math.Max(owner.Height,min.Height));
    }
    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);if(ready)FitWindow();
    }
    internal void FocusInput(){fields[tab==0?2:tab==1?7:tab==2?10:11].Focus();}
    protected override void OnResize(EventArgs e){base.OnResize(e);if(ready)Arrange();}
    void Place(int i,int x,int y,int width)
    {
        labels[i].SetBounds(x,y,width,19);
        fields[i].SetBounds(x,y+20,width,24);
    }
    void Arrange()
    {
        int w=Math.Max(350,ClientSize.Width-8),col=(w-12)/3,half=(w-6)/2;
        int bottom=Math.Max(tab==0?(expanded?502:437):317,ClientSize.Height);
        int start=4;
        for(int i=0;i<4;i++)
        {
            int next=4+(w+4)*(i+1)/4;
            tabs[i].SetBounds(start,2,next-start-4,32);start=next;
        }
        stock.SetBounds(4,58,col,30);
        if(tab==0)
        {
            Place(0,4+col+6,40,col);Place(1,4+2*(col+6),40,col);
            trim.SetBounds(4,104,col,30);
            Place(2,4+col+6,86,col);Place(3,4+2*(col+6),86,col);
            advancedButton.SetBounds(4,136,w,29);
            if(expanded)
            {
                for(int i=4;i<=6;i++)Place(i,4+(i-4)*(col+6),169,col);
                mode.SetBounds(4,219,w,29);
            }
            int top=expanded?254:171;
            int y=bottom-108;
            proof.SetBounds(4,top,w,Math.Max(24,y-top-3));
            headline.SetBounds(4,y,w,32);
            details.SetBounds(4,y+32,w,35);
            toQuantity.SetBounds(4,bottom-35,half,31);
            copy.SetBounds(4+half+6,bottom-35,w-half-6,31);
        }
        else
        {
            if(tab==1)
            {
                Place(7,4,43,half);Place(14,4+half+6,43,w-half-6);
                Place(9,4,95,half);fromLayout.SetBounds(4+half+6,114,w-half-6,28);
            }
            else if(tab==2)
            {
                Place(15,4+col+6,40,col);Place(16,4+2*(col+6),40,col);
                Place(8,4,88,half);Place(10,4+half+6,88,w-half-6);
                weightStock.SetBounds(4,138,half,28);weightTrim.SetBounds(4+half+6,138,w-half-6,28);
            }
            else
            {
                reverse.SetBounds(4,43,w,32);
                for(int i=11;i<=13;i++)Place(i,4+(i-11)*(col+6),88,col);
            }
            int top=tab==2?172:148;
            int y=top+Math.Max(0,(bottom-40-top-87)/2);
            headline.SetBounds(4,y,w,33);details.SetBounds(4,y+34,w,53);
            copy.SetBounds(4,bottom-35,w,31);
        }
    }
    void Popup(Button anchor,string[] options,Action<int> select)
    {
        ContextMenuStrip menu=new ContextMenuStrip();
        for(int i=0;i<options.Length;i++)
        {
            int k=i;menu.Items.Add(options[k],null,delegate{select(k);});
        }
        menu.Closed+=delegate{
            if(!IsDisposed&&IsHandleCreated)
            {
                try{BeginInvoke((MethodInvoker)delegate{menu.Dispose();});}
                catch(InvalidOperationException){menu.Dispose();}
            }
            else menu.Dispose();
        };
        menu.Show(anchor,new Point(0,anchor.Height));
    }
    void ChooseMode()
    {
        ShporaLog.Write("press.menu.rotation");
        Popup(mode,modes,delegate(int i){rotation=i;Changed();});
    }
    void Formats(int offset)
    {
        ShporaLog.Write("press.menu.formats kind="+(offset==2?"trim":"sheet"));
        string[] formats={"А0","А1","А2","А3","А4","А5","А6","А7","А8","SRA3","SRA2","RA3","B2","B1","Визитка","Евровизитка","Еврофлаер","Открытка"};
        int[] widths={841,594,420,297,210,148,105,74,52,320,450,305,500,707,90,85,99,100};
        int[] heights={1189,841,594,420,297,210,148,105,74,450,640,430,707,1000,50,55,210,150};
        string[] list=new string[formats.Length+1];list[0]="Поменять ширину и высоту";
        for(int i=0;i<formats.Length;i++)list[i+1]=formats[i]+"   "+widths[i]+" × "+heights[i];
        Popup(offset==2?trim:stock,list,delegate(int i){
            string x=fields[offset].Text,y=fields[offset+1].Text;
            ready=false;
            fields[offset].Text=i==0?y:widths[i-1].ToString();
            fields[offset+1].Text=i==0?x:heights[i-1].ToString();
            ready=true;Changed();
        });
    }
    static readonly CultureInfo Ru=CultureInfo.GetCultureInfo("ru-RU");
    static string N(decimal x){return x.ToString("0.####",Ru);}
    static string Weight(decimal grams)
    {
        return grams>=1000?N(grams/1000)+" кг":grams<.0001m?"<0,0001 г":N(grams)+" г";
    }
    decimal Read(int i,decimal min,decimal max,bool integer)
    {
        string s=fields[i].Text.Trim().Replace(',','.');
        decimal x;
        if(!Decimal.TryParse(s,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out x)||
            x<min||x>max||(integer&&x!=Decimal.Truncate(x)))
        {
            string name=(i<2||i>=15?"Лист · ":i<4?"Изделие · ":"")+labels[i].Text;
            throw new FormatException(name+"\n"+(integer?"Целое число от ":"Значение от ")+N(min)+" до "+N(max));
        }
        return x;
    }
    decimal Dimension(int i){return Read(i,1,5000,false);}
    void Changed()
    {
        if(!ready)return;
        mode.Text="Поворот  ·  "+modes[rotation]+"  ▾";
        // Show actual hidden allowances, even when those inputs are collapsed.
        advancedButton.Text=expanded?"Скрыть параметры  ▴":
            "Поля "+ShortValue(4)+"  ·  вылет "+ShortValue(5)+"  ·  зазор "+ShortValue(6)+" мм  ▾";
        string[] values=new string[fields.Length+3];
        for(int i=0;i<fields.Length;i++)
            values[i]=System.Text.RegularExpressions.Regex.IsMatch(fields[i].Text,@"\A[0-9., ]{0,12}\z")?fields[i].Text:"";
        values[fields.Length]=tab.ToString();values[fields.Length+1]=rotation.ToString();values[fields.Length+2]=fromPixels?"1":"0";
        string state=String.Join("|",values);
        string[] compatible=new string[17];
        Array.Copy(values,compatible,14);
        compatible[14]=(tab<=1?0:tab-1).ToString();
        compatible[15]=rotation.ToString();compatible[16]=fromPixels?"1":"0";
        string oldState=String.Join("|",compatible);
        if(sheet.PressToolsValues!=state||sheet.PressValues!=oldState)
        {sheet.PressToolsValues=state;sheet.PressValues=oldState;save();}
        proof.Plan=null;summary="";
        try
        {
            if(tab==3)ConvertRaster();
            else if(tab==2)Paper();
            else if(tab==1)Quantity();
            else LayoutRun();
        }
        catch(FormatException error){headline.Text="Проверьте параметры";details.Text=error.Message;}
        copy.Enabled=summary.Length!=0;toQuantity.Enabled=tab==0&&proof.Plan!=null&&proof.Plan.Count>0;
        hint.SetToolTip(headline,summary);hint.SetToolTip(details,summary);
        proof.Invalidate();
    }
    string ShortValue(int i)
    {
        // Never truncate a value into a misleading number.
        return fields[i].Text.Length<=5?fields[i].Text:"…";
    }
    PressPlan CalculateLayout()
    {
        return PressPlan.Calculate(Dimension(0),Dimension(1),Dimension(2),Dimension(3),
            Read(4,0,2500,false),Read(5,0,500,false),Read(6,0,500,false),1,0,1,rotation);
    }
    void LayoutRun()
    {
        PressPlan p=CalculateLayout();proof.Plan=p;
        if(p.Count==0)
        {
            headline.Text="Изделие не помещается";
            details.Text="Проверьте размеры, поля и поворот.";
            return;
        }
        string shape=p.Pattern+(p.Second!=null?" · смешанная":p.First.W==p.TrimW+2*p.Bleed?"":" · 90°");
        headline.Text=p.Count+" шт. на листе";
        details.Text=shape+"   /   "+modes[rotation]+"\nС вылетами "+N(p.TrimW+2*p.Bleed)+" × "+N(p.TrimH+2*p.Bleed)+" мм";
        summary="Лист "+N(p.SheetW)+" × "+N(p.SheetH)+" мм\nИзделие "+N(p.TrimW)+" × "+N(p.TrimH)+" мм\n"+
            "Поля "+N(p.Margin)+" мм, вылет "+N(p.Bleed)+" мм, зазор "+N(p.Gap)+" мм\n"+headline.Text+"\n"+details.Text;
    }
    int QuantityCount(){return (int)Read(7,1,100000000,true);}
    int ExtraCount(){return (int)Read(9,0,1000000,true);}
    int YieldCount(){return (int)Read(14,1,25000000,true);}
    static int SheetsFor(int quantity,int perSheet){return 1+(quantity-1)/perSheet;}
    void Quantity()
    {
        int quantity=QuantityCount(),perSheet=YieldCount(),extra=ExtraCount(),sheets=SheetsFor(quantity,perSheet);
        long capacity=(long)sheets*perSheet;
        headline.Text=(sheets+extra)+" лист.";
        details.Text="В печать "+sheets+" + запас "+extra+" лист.\n"+capacity+" шт. без запаса  ·  излишек "+(capacity-quantity)+" шт.";
        summary="Тираж "+quantity+" шт. · "+perSheet+" шт./лист\n"+headline.Text+"\n"+details.Text;
    }
    void TransferYield(bool switchTab)
    {
        try
        {
            PressPlan p=CalculateLayout();
            if(p.Count==0)throw new FormatException("Изделие не помещается на листе.");
            fields[14].Text=p.Count.ToString(CultureInfo.InvariantCulture);
            if(switchTab){Switch(1);FocusInput();}
        }
        catch(FormatException e){hint.Show(e.Message,switchTab?toQuantity:fromLayout,5,0,2500);}
    }
    void TransferWeight(bool finished)
    {
        Button anchor=finished?weightTrim:weightStock;
        try
        {
            int offset=finished?2:0;
            Dimension(offset);Dimension(offset+1);
            int count=finished?QuantityCount():SheetsFor(QuantityCount(),YieldCount())+ExtraCount();
            ready=false;
            fields[15].Text=fields[offset].Text;fields[16].Text=fields[offset+1].Text;fields[10].Text=count.ToString(CultureInfo.InvariantCulture);
            ready=true;Changed();
        }
        catch(FormatException e){hint.Show(e.Message,anchor,5,0,2500);}
    }
    void Paper()
    {
        decimal w=Dimension(15),h=Dimension(16),gsm=Read(8,1,5000,false);
        int count=(int)Read(10,1,101000000,true);
        decimal unit=PressPlan.Mass(w,h,gsm,1);
        headline.Text=Weight(unit*count);
        details.Text="Один экземпляр "+Weight(unit)+"\nОбщая площадь "+N(w*h*count/1000000m)+" м²";
        summary="Бумага: "+count+" шт. · "+N(w)+" × "+N(h)+" мм · "+N(gsm)+" г/м²\n"+headline.Text+"\n"+details.Text;
    }
    void ConvertRaster()
    {
        decimal w=Read(11,fromPixels?1m:.001m,fromPixels?100000000m:100000m,fromPixels);
        decimal h=Read(12,fromPixels?1m:.001m,fromPixels?100000000m:100000m,fromPixels);
        decimal dpi=Read(13,1,20000,false);
        decimal x=PressPlan.ConvertSize(w,dpi,!fromPixels),y=PressPlan.ConvertSize(h,dpi,!fromPixels);
        if(x==0||y==0)throw new FormatException("Сторона меньше половины пикселя.\nУвеличьте размер или DPI.");
        headline.Text=N(x)+" × "+N(y)+(fromPixels?" мм":" px");
        details.Text=N(w)+" × "+N(h)+(fromPixels?" px":" мм")+"   ·   "+N(dpi)+" DPI"+
            (fromPixels?"\nРазмер при печати":"\nС округлением до целого пикселя");
        summary=details.Text.Split('\n')[0]+" → "+headline.Text;
    }
    void Reverse()
    {
        ShporaLog.Write("press.converter.reverse");
        if(summary.Length>0)
        {
            decimal dpi=Read(13,1,20000,false);ready=false;
            for(int i=11;i<=12;i++)fields[i].Text=N(PressPlan.ConvertSize(Read(i,0,100000000,false),dpi,!fromPixels));
            ready=true;
        }
        fromPixels=!fromPixels;Switch(3);
    }
    internal void CopyResult()
    {
        if(summary.Length==0)return;
        try{Clipboard.SetText(summary.Replace("\n",Environment.NewLine));hint.Show("Скопировано",copy,5,0,900);}
        catch(System.Runtime.InteropServices.ExternalException){hint.Show("Буфер обмена занят",copy,5,0,1200);}
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(keyData==(Keys.Control|Keys.Shift|Keys.C)){CopyResult();return true;}
        return base.ProcessCmdKey(ref msg,keyData);
    }

    // Capture actual WinForms controls after exercising the primary navigation.
    internal void CapturePreviews(string folder)
    {
        int previous=tab;bool oldExpanded=expanded;
        Form owner=FindForm();Size original=owner==null?Size:owner.Size;
        System.IO.Directory.CreateDirectory(folder);
        string[] names={"01-layout.png","02-quantity.png","03-paper.png","04-converter.png"};
        for(int i=0;i<tabs.Length;i++)
        {
            if(i==0){expanded=false;Switch(0);}else tabs[i].PerformClick();
            if(owner!=null)owner.Size=new Size(400,i==0?520:365);
            if(tab!=i||summary.Length==0)throw new InvalidOperationException("Press navigation failed "+i);
            if(i==0&&(fields[7].Visible||fields[4].Visible||proof.Bottom>headline.Top))throw new InvalidOperationException("Layout is not compact");
            if(i!=0&&proof.Visible)throw new InvalidOperationException("Unexpected proof");
            Capture(System.IO.Path.Combine(folder,names[i]));
        }
        Switch(0);advancedButton.PerformClick();
        if(!fields[4].Visible||!mode.Visible)throw new InvalidOperationException("Advanced parameters not visible");
        Capture(System.IO.Path.Combine(folder,"05-layout-advanced.png"));
        expanded=oldExpanded;Switch(previous);if(owner!=null)owner.Size=original;
        ShporaLog.Write("ui-test.press.tabs.pass");
    }
    void Capture(string path)
    {
        Refresh();
        using(Bitmap bitmap=new Bitmap(Width,Height)){DrawToBitmap(bitmap,new Rectangle(0,0,Width,Height));bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);}
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing&&ready){ShporaLog.Write("press.dispose");ready=false;hint.Dispose();}
        base.Dispose(disposing);
        if(disposing){regular.Dispose();bold.Dispose();}
    }

    sealed class PressButton:Button
    {
        bool over;
        internal PressButton()
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        }
        protected override void OnMouseEnter(EventArgs e){over=true;base.OnMouseEnter(e);Invalidate();}
        protected override void OnMouseLeave(EventArgs e){over=false;base.OnMouseLeave(e);Invalidate();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            if(Width<3||Height<3)return;
            Graphics g=e.Graphics;g.Clear(Parent==null?BackColor:Parent.BackColor);g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var path=ModernSheetMenu.Round(new Rectangle(0,0,Width-1,Height-1),7))
            using(var brush=new SolidBrush(Enabled&&over?FlatAppearance.MouseOverBackColor:BackColor))
            using(var pen=new Pen(Focused?ForeColor:FlatAppearance.BorderColor))
            {
                g.FillPath(brush,path);g.DrawPath(pen,path);
            }
            TextRenderer.DrawText(g,Text,Font,new Rectangle(3,0,Math.Max(1,Width-6),Height),
                Enabled?ForeColor:FlatAppearance.BorderColor,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
        }
    }

    sealed class Proof : Control
    {
        internal PressPlan Plan;
        internal Proof() { DoubleBuffered = true; ResizeRedraw = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            PressPlan p = Plan;
            if (p == null || Width < 10 || Height < 10) return;
            float s = Math.Min((Width-6)/(float)p.SheetW,(Height-6)/(float)p.SheetH);
            float w = s*(float)p.SheetW, h = s*(float)p.SheetH;
            Graphics g = e.Graphics;
            g.TranslateTransform((Width-w)/2,(Height-h)/2);
            g.FillRectangle(Brushes.White,0,0,w,h);
            g.DrawRectangle(Pens.Gray,0,0,w,h);
            float border = s*(float)p.Margin;
            if (w>2*border && h>2*border)
                g.DrawRectangle(Pens.Silver,border,border,w-2*border,h-2*border);
            DrawGrid(g,p,p.First,s,Color.FromArgb(78,128,118));
            DrawGrid(g,p,p.Second,s,Color.FromArgb(178,113,59));
        }

        static void DrawGrid(Graphics g, PressPlan p, PressPlan.Grid grid, float scale, Color color)
        {
            if (grid == null) return;
            float x = scale*(float)grid.X, y = scale*(float)grid.Y;
            float w = scale*(float)grid.W, h = scale*(float)grid.H;
            float gap = scale*(float)p.Gap, bleed = scale*(float)p.Bleed;
            using (Brush edge = new SolidBrush(color))
            using (Brush inside = new SolidBrush(Color.FromArgb(175,Color.White)))
            using (Pen pen = new Pen(color))
            {
                // Very dense patterns get a solid footprint, never millions of draw calls.
                if (grid.Count > 5000 || w < 1 || h < 1)
                {
                    g.FillRectangle(edge,x,y,(w+gap)*grid.Columns-gap,(h+gap)*grid.Rows-gap);
                    return;
                }
                for (int r=0; r<grid.Rows; r++)
                    for (int c=0; c<grid.Columns; c++)
                    {
                        float left=x+c*(w+gap), top=y+r*(h+gap);
                        g.FillRectangle(edge,left,top,w,h);
                        g.FillRectangle(inside,left+bleed,top+bleed,Math.Max(0,w-2*bleed),Math.Max(0,h-2*bleed));
                        g.DrawRectangle(pen,left,top,w,h);
                    }
            }
        }
    }

    internal static bool SelfTest()
    {
        PressPlan p = PressPlan.Calculate(320,450,90,50,5,2,0,1000,3,300,0);
        if (p.Count != 24 || p.Sheets != 42 || p.NetGrams != 1350 || p.StockGrams != 1944) return false;
        p = PressPlan.Calculate(320,450,90,50,5,2,2,46,0,300,0);
        if (p.Count != 23 || p.Sheets != 2 || p.Second == null) return false;
        if (PressPlan.Calculate(320,450,90,50,5,2,2,46,0,300,1).Count != 21) return false;
        if (PressPlan.Calculate(450,320,50,90,5,2,2,46,0,300,0).Count != 23) return false;
        if (PressPlan.Calculate(100,50,50,100,0,0,0,1,0,80,2).Count != 0) return false;
        if (PressPlan.Calculate(100,50,50,100,0,0,0,1,0,80,3).Count != 1) return false;
        if (PressPlan.Calculate(100,50,10,10,25,0,0,1,0,80,0).Count != 0) return false;
        if (PressPlan.Calculate(100,50,49.5m,50,0,0,1,2,0,80,2).Count != 2) return false;
        if (PressPlan.Calculate(100,50,49.51m,50,0,0,1,2,0,80,2).Count != 1) return false;
        if (PressPlan.Mass(210,297,80,500) != 2494.8m) return false;
        if (PressPlan.ConvertSize(210,300,true) != 2480 || PressPlan.ConvertSize(297,300,true) != 3508 ||
            PressPlan.ConvertSize(300,300,false) != 25.4m || PressPlan.ConvertSize(12.7m,301,true) != 151) return false;

        SheetData state=new SheetData();
        using(PressPane pane=new PressPane(state,delegate{}))
        {
            pane.Size=new Size(358,487);
            pane.ApplyStyle(Color.Black,Color.White);
            if(pane.proof.Plan==null||pane.proof.Plan.Count!=24||pane.proof.Bottom>pane.headline.Top)return false;
            if(pane.fields[7].Visible||pane.fields[4].Visible)return false;
            pane.fields[6].Text="2,0";
            if(pane.proof.Plan.Count!=23)return false;
            pane.fields[7].Text="0";
            if(!pane.copy.Enabled||pane.proof.Plan.Count!=23)return false;
            pane.TransferYield(true);
            if(pane.tab!=1||pane.fields[14].Text!="23"||pane.copy.Enabled||pane.proof.Visible)return false;
            pane.fields[7].Text="1000";pane.fields[9].Text="3";
            if(pane.headline.Text!="47 лист.")return false;
            pane.fields[14].Text="24";
            if(pane.headline.Text!="45 лист.")return false;
            pane.Switch(2);
            pane.TransferWeight(false);
            if(pane.headline.Text!="1,944 кг"||pane.fields[10].Text!="45")return false;
            pane.TransferWeight(true);
            if(pane.headline.Text!="1,35 кг"||pane.fields[10].Text!="1000")return false;
            pane.fields[15].Text="210";pane.fields[16].Text="297";
            if(pane.fields[0].Text!="320"||pane.fields[1].Text!="450")return false;
            pane.Switch(3);
            if(!pane.headline.Text.Contains("2480"))return false;
            pane.Reverse();
            if(!pane.fromPixels||pane.fields[12].Text!="3508")return false;
        }
        using(PressPane restored=new PressPane(state,delegate{}))
            if(restored.tab!=3||!restored.fromPixels||restored.fields[6].Text!="2,0"||
               restored.fields[15].Text!="210"||restored.fields[14].Text!="24"||state.PressValues.Split('|').Length!=17)return false;
        SheetData old=new SheetData {PressValues="450|320|50|90|5|2|2|46|300|3|100|210|297|300|1|0|0"};
        using(PressPane migrated=new PressPane(old,delegate{}))
            if(migrated.tab!=2||migrated.fields[15].Text!="450"||migrated.fields[16].Text!="320"||
               migrated.fields[14].Text!="23"||migrated.fields[9].Text!="3")return false;
        return true;
    }
}
