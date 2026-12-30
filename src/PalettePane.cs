using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

// Original local five-colour collections and deterministic HSL harmony.
// No network service, copyrighted palette catalogue, or device profile is required.
internal static class PaletteEngine
{
    internal sealed class Preset
    {
        internal readonly string Name;
        internal readonly string[] Hex;
        internal Preset(string name,params string[] hex){Name=name;Hex=hex;}
        internal Color[] Colors(){return Array.ConvertAll(Hex,delegate(string s){return ColorTranslator.FromHtml(s);});}
    }
    internal static readonly Preset[] Presets={
        new Preset("Лён и мох","#F5EBDD","#D5C9AE","#A4A78B","#6D8066","#34483D"),
        new Preset("Терракота","#F4E6D8","#E2B49B","#BC765D","#8C4B3D","#513B36"),
        new Preset("Северное утро","#EDF2EC","#D2E0DF","#9BB9BC","#638892","#314B5C"),
        new Preset("Сумерки","#E4DBEA","#B6A2C0","#786A9A","#4C496F","#262D48"),
        new Preset("Песок и море","#F5E9CE","#D3B98B","#A5B9B2","#5D8F8A","#315B65"),
        new Preset("Кофейня","#F0E4D3","#D7B89A","#AF896E","#775B4B","#3D3330"),
        new Preset("Лавандовый сад","#F3ECF2","#D7C8DF","#A79ABB","#84988F","#4B6460"),
        new Preset("Утренний туман","#F0F2F1","#D5DBD9","#A8B5B5","#70848A","#394D55"),
        new Preset("Ягодный чай","#F6E1DF","#E1B7BC","#C68198","#8C4868","#522B45"),
        new Preset("Мягкий свет","#FFF3D7","#F5DA9E","#D1AE6D","#8F8868","#4E6258"),
        new Preset("Морская глубина","#E5F0E6","#B6D7CC","#73B3A9","#337C7E","#234B5B"),
        new Preset("Графит и латунь","#EEE8DA","#C7B78E","#9C875D","#66696B","#363B40"),
        new Preset("Персиковое утро","#FCEDDE","#F4C8AB","#DC9686","#9F6A75","#625268"),
        new Preset("Ботаника","#E9ECD7","#C8D1A4","#8DAD81","#597E5E","#314C43"),
        new Preset("Зимний сад","#F4EAE7","#D9C6CC","#B3B7C7","#778E9C","#3E586A"),
        new Preset("Тихий закат","#F6E8D9","#E6B893","#C98972","#7A718C","#46546C")
    };
    internal static readonly string[] Harmonies={"Аналоговая","Комплементарная","Триада","Раздельная комплементарная","Монохром"};
    internal static int Wrap(int i,int count){int n=i%count;return n<0?n+count:n;}
    internal static Color Opaque(int argb){Color c=Color.FromArgb(argb);return Color.FromArgb(c.R,c.G,c.B);}
    static double Clamp(double x,double low,double high){return Math.Max(low,Math.Min(high,x));}
    static int Channel(double x){return (int)Math.Round(Clamp(x,0,1)*255,MidpointRounding.AwayFromZero);}
    internal static Color Hsl(double h,double s,double l)
    {
        h=((h%360)+360)%360;s=Clamp(s,0,1);l=Clamp(l,0,1);
        double c=(1-Math.Abs(2*l-1))*s,x=c*(1-Math.Abs((h/60)%2-1)),r=0,g=0,b=0;
        if(h<60){r=c;g=x;}else if(h<120){r=x;g=c;}else if(h<180){g=c;b=x;}
        else if(h<240){g=x;b=c;}else if(h<300){r=x;b=c;}else{r=c;b=x;}
        double m=l-c/2;return Color.FromArgb(Channel(r+m),Channel(g+m),Channel(b+m));
    }
    internal static bool TryHex(string text,out Color c)
    {
        c=Color.Empty;string s=(text??"").Trim();if(s.StartsWith("#"))s=s.Substring(1);
        int rgb;if(s.Length!=6||!Int32.TryParse(s,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out rgb))return false;
        c=Color.FromArgb((rgb>>16)&255,(rgb>>8)&255,rgb&255);return true;
    }
    internal static Color[] Generate(Color input,int harmony)
    {
        Color basis=Color.FromArgb(input.R,input.G,input.B);
        double h=basis.GetHue(),s=basis.GetSaturation(),l=basis.GetBrightness();
        int mode=Wrap(harmony,Harmonies.Length);
        // Achromatic input has no useful hue: keep the scheme achromatic.
        if(s<.025||mode==4)
        {
            if(l<.04)return new[]{Hsl(h,s*.65,.82),Hsl(h,s*.85,.48),basis,Hsl(h,s,.24),Hsl(h,s*.8,.12)};
            if(l>.96)return new[]{Hsl(h,s*.65,.86),Hsl(h,s*.85,.64),basis,Hsl(h,s,.42),Hsl(h,s*.8,.20)};
            return new[]{Hsl(h,s*.65,l+(1-l)*.76),Hsl(h,s*.85,l+(1-l)*.38),basis,
                Hsl(h,s,l*.66),Hsl(h,s*.8,l*.33)};
        }
        double[] shifts;
        if(mode==0)shifts=new[]{-42d,-21d,0d,21d,42d};
        else if(mode==1)shifts=new[]{0d,0d,0d,180d,180d};
        else if(mode==2)shifts=new[]{-120d,-120d,0d,120d,120d};
        else shifts=new[]{150d,150d,0d,210d,210d};
        // Use the exact input as the middle swatch; adjust lightness, not the user's seed.
        double[] light={Clamp(l+(1-l)*.62,.12,.94),Clamp(l+(1-l)*.28,.10,.9),l,
            Clamp(l*.72,.13,.86),Clamp(l*.42,.10,.76)};
        double[] saturation={s*.55,s*.8,s,Clamp(s*.9+.05,.08,.92),s*.8};
        Color[] result=new Color[5];
        for(int i=0;i<5;i++)result[i]=i==2?basis:Hsl(h+shifts[i],saturation[i],light[i]);
        return result;
    }
    internal static string Hex(Color c){return PickerPane.HexCode(c);}
    internal static string Copy(Color[] colors){return String.Join(Environment.NewLine,Array.ConvertAll(colors,Hex));}
    internal static bool SelfTest()
    {
        Color c;
        if(!TryHex(" #a1B2c3 ",out c)||Hex(c)!="#A1B2C3"||TryHex("#12345",out c)||TryHex("nothex",out c)||TryHex("#ABCDEF00",out c))return false;
        if(Hex(Hsl(0,1,.5))!="#FF0000"||Hex(Hsl(120,1,.5))!="#00FF00"||Hex(Hsl(240,1,.5))!="#0000FF")return false;
        HashSet<string> names=new HashSet<string>();
        foreach(Preset p in Presets)
        {
            if(p.Hex.Length!=5||!names.Add(p.Name))return false;
            HashSet<int> seen=new HashSet<int>();foreach(Color color in p.Colors())if(!seen.Add(color.ToArgb())||color.A!=255)return false;
        }
        Color seed=Color.FromArgb(82,121,154);
        for(int i=0;i<Harmonies.Length;i++)
        {
            Color[] a=Generate(seed,i),b=Generate(seed,i);
            if(a.Length!=5||a[2].ToArgb()!=seed.ToArgb()||Copy(a)!=Copy(b))return false;
            HashSet<int> seen=new HashSet<int>();foreach(Color color in a)if(!seen.Add(color.ToArgb())||color.A!=255)return false;
        }
        foreach(Color c2 in Generate(Color.DarkGray,0))if(c2.R!=c2.G||c2.G!=c2.B)return false;
        foreach(Color extreme in new[]{Color.Black,Color.White}){HashSet<int> seen=new HashSet<int>();foreach(Color color in Generate(extreme,4))if(!seen.Add(color.ToArgb()))return false;}
        return Presets.Length==16&&Wrap(-1,Presets.Length)==Presets.Length-1&&Copy(Generate(seed,0)).Split(new[]{Environment.NewLine},StringSplitOptions.None).Length==5;
    }
}

internal sealed class PaletteChip : Button
{
    Color sample;
    bool hovered,pressed;
    internal Color Sample {get{return sample;}set{sample=value;AccessibleName="Копировать "+PaletteEngine.Hex(value);Invalidate();}}
    internal PaletteChip()
    {
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;Cursor=Cursors.Hand;TabStop=true;
    }
    protected override void OnMouseEnter(EventArgs e){hovered=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){hovered=pressed=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left)pressed=true;base.OnMouseDown(e);Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;base.OnMouseUp(e);Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)pressed=false;base.OnMouseCaptureChanged(e);Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){pressed=false;base.OnLostFocus(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;g.Clear(BackColor);if(Width<4||Height<4)return;
        g.SmoothingMode=SmoothingMode.AntiAlias;float dpi=ShporaDesign.Dpi(g);
        int textHeight=Math.Max(Font.Height+5,23),body=Math.Max(1,Height-textHeight-2);
        Rectangle box=new Rectangle(1,1,Math.Max(1,Width-2),body);
        using(GraphicsPath path=PickerRoundButton.Shape(box,Math.Max(3,(int)Math.Round(8*dpi))))
        using(Brush fill=new SolidBrush(sample))
        using(Pen border=new Pen(ModernSheetMenu.Blend(BackColor,ForeColor,24),Math.Max(1,dpi)))
        {g.FillPath(fill,path);g.DrawPath(border,path);}
        if(hovered||pressed||(Focused&&ShowFocusCues))
        {
            Color icon=ShporaDesign.Contrast(sample,Color.Black)>=ShporaDesign.Contrast(sample,Color.White)?Color.Black:Color.White;
            ShporaDesign.Draw(g,"copy",ShporaDesign.Centered(box,24*dpi),icon);
        }
        Rectangle label=new Rectangle(0,body+3,Width,textHeight);
        TextRenderer.DrawText(g,PaletteEngine.Hex(sample),Font,label,ForeColor,TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(1,1,Math.Max(1,Width-2),Math.Max(1,Height-2)));
    }
}

public sealed class PalettePane : Panel
{
    readonly SheetData data;
    readonly Action save;
    readonly ToolTip hint=new ToolTip();
    readonly Random rng=new Random(Guid.NewGuid().GetHashCode());
    readonly PickerRoundButton collection=new PickerRoundButton(true){Text="Коллекция",AccessibleName="Готовые палитры"},
        generator=new PickerRoundButton(true){Text="Генератор",AccessibleName="Генератор гармоний"},
        previous=new PickerRoundButton(false){GlyphId="back",AccessibleName="Предыдущая"},
        next=new PickerRoundButton(false){GlyphId="forward",AccessibleName="Следующая"},
        seed=new PickerRoundButton(true){Swatch=true,AccessibleName="Выбрать базовый цвет"},
        random=new PickerRoundButton(true){Text="Случайная",AccessibleName="Случайный базовый цвет"},
        copy=new PickerRoundButton(false){GlyphId="copy",Text="Копировать палитру",AccessibleName="Копировать все пять HEX"};
    readonly Label caption=new Label();
    readonly Panel hexFrame=new Panel();
    readonly TextBox hex=new TextBox();
    readonly PaletteChip[] chips=new PaletteChip[5];
    Color[] current;
    bool syncing,arranging;
    int beforeGeneratorHeight,autoGeneratorHeight;

    internal PalettePane(SheetData sheet,Action changed)
    {
        data=sheet;save=changed;
        SetStyle(ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
        data.PaletteMode=data.PaletteMode==1?1:0;
        data.PalettePreset=PaletteEngine.Wrap(data.PalettePreset,PaletteEngine.Presets.Length);
        data.PaletteHarmony=PaletteEngine.Wrap(data.PaletteHarmony,PaletteEngine.Harmonies.Length);
        data.PaletteBase=PaletteEngine.Opaque(data.PaletteBase).ToArgb();
        caption.TextAlign=ContentAlignment.MiddleCenter;caption.AutoEllipsis=false;
        hex.BorderStyle=BorderStyle.None;hex.MaxLength=7;hex.CharacterCasing=CharacterCasing.Upper;
        hex.AccessibleName="Базовый цвет HEX";hex.TextAlign=HorizontalAlignment.Center;hexFrame.Controls.Add(hex);
        hexFrame.Paint+=delegate(object sender,PaintEventArgs e){
            if(hexFrame.Width<4||hexFrame.Height<4)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(GraphicsPath p=PickerRoundButton.Shape(new Rectangle(1,1,hexFrame.Width-3,hexFrame.Height-3),7))
            using(Pen stroke=new Pen(ModernSheetMenu.Blend(BackColor,ForeColor,40)))e.Graphics.DrawPath(stroke,p);
        };
        Controls.AddRange(new Control[]{collection,generator,seed,hexFrame,random,previous,caption,next,copy});
        for(int i=0;i<chips.Length;i++)
        {
            int index=i;chips[i]=new PaletteChip();Controls.Add(chips[i]);
            chips[i].Click+=delegate{CopyText(PaletteEngine.Hex(current[index]),chips[index]);};
        }
        // Visual order is also the keyboard tab order.
        collection.TabIndex=0;generator.TabIndex=1;seed.TabIndex=2;hexFrame.TabIndex=3;random.TabIndex=4;
        previous.TabIndex=5;next.TabIndex=6;copy.TabIndex=12;
        for(int i=0;i<chips.Length;i++)chips[i].TabIndex=7+i;
        collection.Click+=delegate{SetMode(0);};generator.Click+=delegate{SetMode(1);};
        previous.Click+=delegate{ChangePage(-1);};next.Click+=delegate{ChangePage(1);};
        seed.Click+=delegate{ChooseBase();};
        random.Click+=delegate{SetBase(PaletteEngine.Hsl(rng.NextDouble()*360,.42+rng.NextDouble()*.38,.35+rng.NextDouble()*.32));};
        copy.Click+=delegate{CopyText(CopyContent(),copy);};
        hex.TextChanged+=delegate{Color value;if(!syncing&&PaletteEngine.TryHex(hex.Text,out value)){data.PaletteBase=value.ToArgb();RefreshPalette(false);save();}};
        hex.Leave+=delegate{SyncHex();};
        hex.KeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.KeyCode!=Keys.Enter)return;e.SuppressKeyPress=true;
            Color value;if(PaletteEngine.TryHex(hex.Text,out value))SetBase(value);else hint.Show("Шесть шестнадцатеричных цифр",hex,0,hex.Height,1100);
        };
        hint.SetToolTip(seed,"Выбрать базовый цвет");hint.SetToolTip(hex,"Введите HEX, например #52799A");
        hint.SetToolTip(random,"Создать новую палитру от случайного базового цвета");
        hint.SetToolTip(copy,"Копировать все пять HEX-кодов");
        Resize+=delegate{Arrange();};Disposed+=delegate{hint.Dispose();};
        ApplyStyle(BackColor,ForeColor,Font);RefreshPalette(true);
    }
    int H{get{return Math.Max(27,Font.Height+10);}}
    int Gap{get{return Math.Max(4,Font.Height/4);}}
    int ChipWidth{get{return TextRenderer.MeasureText("#ABCDEF",Font).Width+10;}}
    int ChipHeight{get{return Math.Max(80,H*3);}}
    internal Size MinimumLeafSize
    {
        get
        {
            int h=H,g=Gap,maxTitle=0;
            foreach(string item in PaletteEngine.Harmonies)maxTitle=Math.Max(maxTitle,TextRenderer.MeasureText(item,Font).Width);
            foreach(var item in PaletteEngine.Presets)maxTitle=Math.Max(maxTitle,TextRenderer.MeasureText(item.Name+" · 16/16",Font).Width);
            int w=Math.Max(340,Math.Max(5*ChipWidth+4*g+26,maxTitle+2*h+26+2*g));
            int height=33+8+3*h+ChipHeight+3*g+(data.PaletteMode==1?h+g:0);
            return new Size(w,height);
        }
    }
    internal void ApplyStyle(Color paper,Color ink,Font font)
    {
        BackColor=paper;ForeColor=ink;Font=font;
        foreach(Control item in Controls){item.BackColor=paper;item.ForeColor=ink;item.Font=font;item.Invalidate();}
        hex.BackColor=paper;hex.ForeColor=ink;hex.Font=font;
        if(current!=null)RefreshPalette(true);Arrange();
    }
    internal void FocusInput(){if(data.PaletteMode==1)hex.Focus();else previous.Focus();}
    void UpdateMinimum(){Form owner=FindForm();if(owner!=null&&owner.MinimumSize!=MinimumLeafSize)owner.MinimumSize=MinimumLeafSize;}
    internal void SetMode(int mode)
    {
        mode=mode==1?1:0;if(mode==data.PaletteMode)return;
        Form owner=FindForm();if(mode==1&&owner!=null)beforeGeneratorHeight=owner.Height;
        data.PaletteMode=mode;RefreshPalette(true);UpdateMinimum();Arrange();
        if(owner!=null)
        {
            if(mode==1)autoGeneratorHeight=owner.Height>beforeGeneratorHeight?owner.Height:0;
            else if(autoGeneratorHeight>0&&owner.Height==autoGeneratorHeight)owner.Height=Math.Max(owner.MinimumSize.Height,beforeGeneratorHeight);
        }
        if(mode==0)autoGeneratorHeight=0;save();
    }
    internal void ChangePage(int delta)
    {
        if(data.PaletteMode==1)data.PaletteHarmony=PaletteEngine.Wrap(data.PaletteHarmony+delta,PaletteEngine.Harmonies.Length);
        else data.PalettePreset=PaletteEngine.Wrap(data.PalettePreset+delta,PaletteEngine.Presets.Length);
        RefreshPalette(true);save();
    }
    internal void SetBase(Color value)
    {data.PaletteBase=Color.FromArgb(value.R,value.G,value.B).ToArgb();RefreshPalette(true);save();}
    void ChooseBase()
    {
        using(ColorDialog dialog=new ColorDialog{FullOpen=true,Color=PaletteEngine.Opaque(data.PaletteBase)})
            if(dialog.ShowDialog(FindForm())==DialogResult.OK)SetBase(dialog.Color);
    }
    void SyncHex()
    {
        syncing=true;try{hex.Text=PaletteEngine.Hex(PaletteEngine.Opaque(data.PaletteBase));}finally{syncing=false;}
    }
    void RefreshPalette(bool sync)
    {
        bool generated=data.PaletteMode==1;
        collection.Selected=!generated;generator.Selected=generated;collection.Invalidate();generator.Invalidate();
        seed.Visible=hexFrame.Visible=random.Visible=generated;
        seed.BackColor=PaletteEngine.Opaque(data.PaletteBase);seed.ForeColor=ForeColor;seed.Invalidate();
        if(sync)SyncHex();
        if(generated)
        {
            caption.Text=PaletteEngine.Harmonies[data.PaletteHarmony];
            current=PaletteEngine.Generate(PaletteEngine.Opaque(data.PaletteBase),data.PaletteHarmony);
        }
        else
        {
            var preset=PaletteEngine.Presets[data.PalettePreset];
            caption.Text=preset.Name+" · "+(data.PalettePreset+1)+"/"+PaletteEngine.Presets.Length;
            current=preset.Colors();
        }
        previous.AccessibleName=generated?"Предыдущая гармония":"Предыдущая палитра";
        next.AccessibleName=generated?"Следующая гармония":"Следующая палитра";
        hint.SetToolTip(previous,previous.AccessibleName);hint.SetToolTip(next,next.AccessibleName);
        for(int i=0;i<chips.Length;i++){chips[i].Sample=current[i];hint.SetToolTip(chips[i],"Копировать "+PaletteEngine.Hex(current[i]));}
        Arrange();
    }
    void Arrange()
    {
        if(arranging||chips[4]==null)return;arranging=true;
        try{
            int h=H,g=Gap,w=Math.Max(1,ClientSize.Width-8),x=4,y=4,a=(w-g)/2;
            collection.Bounds=new Rectangle(x,y,a,h);generator.Bounds=new Rectangle(x+a+g,y,Math.Max(1,w-a-g),h);y+=h+g;
            if(data.PaletteMode==1)
            {
                int bw=Math.Min(w/2,Math.Max(100,TextRenderer.MeasureText(random.Text,Font).Width+18));
                seed.Bounds=new Rectangle(x,y,h,h);
                hexFrame.Bounds=new Rectangle(seed.Right+g,y,Math.Max(1,w-h-2*g-bw),h);
                hex.Bounds=new Rectangle(6,Math.Max(1,(h-hex.PreferredHeight)/2),Math.Max(1,hexFrame.Width-12),hex.PreferredHeight);
                random.Bounds=new Rectangle(x+w-bw,y,bw,h);y+=h+g;
            }
            previous.Bounds=new Rectangle(x,y,h,h);next.Bounds=new Rectangle(x+w-h,y,h,h);
            caption.Bounds=new Rectangle(previous.Right+g,y,Math.Max(1,w-2*h-2*g),h);y+=h+g;
            int cw=Math.Max(1,(w-4*g)/5),cx=x;
            int ch=Math.Max(ChipHeight,ClientSize.Height-y-h-g-4);
            for(int i=0;i<5;i++){int width=i==4?Math.Max(1,x+w-cx):cw;chips[i].Bounds=new Rectangle(cx,y,width,ch);cx+=width+g;}
            y+=ch+g;copy.Bounds=new Rectangle(x,y,w,h);
        }finally{arranging=false;}
    }
    internal string CopyContent(){return PaletteEngine.Copy(current);}
    void CopyText(string text,Control target)
    {
        try{Clipboard.SetText(text);hint.Show("Скопировано",target,0,target.Height,800);}
        catch{hint.Show("Буфер обмена занят",target,0,target.Height,800);}
    }
    internal static bool VerifyLayout()
    {
        SheetData state=new SheetData{IsPalettes=true};
        using(PalettePane p=new PalettePane(state,delegate{}))
        {
            foreach(float size in new[]{10f,12f,16f,20f})using(Font f=new Font("Segoe UI",size))
            {
                p.ApplyStyle(Color.Beige,Color.Black,f);
                for(int mode=0;mode<2;mode++)
                {
                    p.SetMode(mode);p.Size=new Size(p.MinimumLeafSize.Width-18,p.MinimumLeafSize.Height-33);p.Arrange();
                    if(p.seed.Visible!=(mode==1)||p.hexFrame.Visible!=(mode==1)||p.random.Visible!=(mode==1))return false;
                    if(p.copy.Bottom>p.Height||p.previous.Right>p.caption.Left||p.caption.Right>p.next.Left)return false;
                    if(TextRenderer.MeasureText(p.caption.Text,p.Font).Width>p.caption.Width+2)return false;
                    foreach(PaletteChip chip in p.chips)if(chip.Right>p.Width||chip.Bottom>p.copy.Top||chip.Width<p.ChipWidth)return false;
                }
                p.ApplyStyle(Color.Beige,Color.Black,SystemFonts.DefaultFont);
            }
            p.SetMode(0);string first=p.CopyContent();p.ChangePage(-1);if(state.PalettePreset!=PaletteEngine.Presets.Length-1||p.CopyContent()==first)return false;
            p.ChangePage(1);if(p.CopyContent()!=first)return false;
            p.SetMode(1);p.SetBase(Color.FromArgb(82,121,154));p.ChangePage(1);
            string generated=p.CopyContent();p.SetMode(0);if(p.CopyContent()!=first)return false;
            p.SetMode(1);if(p.CopyContent()!=generated||p.current[2].ToArgb()!=state.PaletteBase)return false;
        }
        return true;
    }
}
