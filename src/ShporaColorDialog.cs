using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

// Shared colour selection for every sheet. RGB is authoritative; HSL drives the visual controls.
internal sealed class ShporaColorModel
{
    internal Color Color {get;private set;}
    internal double Hue {get;private set;}
    internal double Saturation {get;private set;}
    internal double Lightness {get;private set;}
    internal ShporaColorModel(Color initial){SetRgb(initial);}
    internal void SetRgb(Color c)
    {
        Color=System.Drawing.Color.FromArgb(c.R,c.G,c.B);
        if(c.GetSaturation()>0)Hue=c.GetHue();
        Saturation=c.GetSaturation();Lightness=c.GetBrightness();
    }
    internal void SetHsl(double h,double s,double l)
    {
        Hue=((h%360)+360)%360;Saturation=Math.Max(0,Math.Min(1,s));Lightness=Math.Max(0,Math.Min(1,l));
        Color=Hsl(Hue,Saturation,Lightness);
    }
    static int Channel(double x){return (int)Math.Round(Math.Max(0,Math.Min(1,x))*255,MidpointRounding.AwayFromZero);}
    internal static Color Hsl(double h,double s,double l)
    {
        h=((h%360)+360)%360;s=Math.Max(0,Math.Min(1,s));l=Math.Max(0,Math.Min(1,l));
        double c=(1-Math.Abs(2*l-1))*s,x=c*(1-Math.Abs((h/60)%2-1)),r=0,g=0,b=0;
        if(h<60){r=c;g=x;}else if(h<120){r=x;g=c;}else if(h<180){g=c;b=x;}
        else if(h<240){g=x;b=c;}else if(h<300){r=x;b=c;}else{r=c;b=x;}
        double m=l-c/2;return System.Drawing.Color.FromArgb(Channel(r+m),Channel(g+m),Channel(b+m));
    }
    internal static bool ParseHex(string text,out Color c)
    {
        c=System.Drawing.Color.Empty;string s=(text??"").Trim();if(s.StartsWith("#"))s=s.Substring(1);
        int rgb;if(s.Length!=6||!Int32.TryParse(s,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out rgb))return false;
        c=System.Drawing.Color.FromArgb((rgb>>16)&255,(rgb>>8)&255,rgb&255);return true;
    }
    internal static string Hex(Color c){return PickerPane.HexCode(c);}
    internal static bool Number(string s,int max,out int n)
    {return Int32.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out n)&&n>=0&&n<=max;}
    internal static bool SelfTest()
    {
        var m=new ShporaColorModel(System.Drawing.Color.FromArgb(188,206,127));
        if(Hex(m.Color)!="#BCCE7F")return false;
        m.SetHsl(120,1,.5);if(Hex(m.Color)!="#00FF00")return false;
        m.SetHsl(359,1,0);if(Hex(m.Color)!="#000000"||m.Hue!=359)return false;
        m.SetHsl(m.Hue,m.Saturation,.5);if(m.Color.R!=255||m.Color.B==0)return false;
        m.SetRgb(System.Drawing.Color.White);if(m.Hue!=359||m.Saturation!=0||m.Lightness!=1)return false;
        Color x;int n;return ParseHex("#f2edd7",out x)&&Hex(x)=="#F2EDD7"&&!ParseHex("#12",out x)&&Number("255",255,out n)&&!Number("256",255,out n);
    }
}

internal sealed class ShporaColorField : Control
{
    readonly ShporaColorModel model;
    readonly bool hueStrip;
    readonly Action changed;
    Bitmap map;
    double lastHue=-1;
    internal ShporaColorField(ShporaColorModel model,bool hueStrip,Action changed)
    {
        this.model=model;this.hueStrip=hueStrip;this.changed=changed;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
        TabStop=true;Cursor=hueStrip?Cursors.Hand:Cursors.Cross;
        AccessibleName=hueStrip?"Оттенок — стрелки влево и вправо":"Насыщенность и светлота — стрелки";
    }
    Rectangle Area {get{return new Rectangle(2,2,Math.Max(1,Width-4),Math.Max(1,Height-4));}}
    void EnsureMap()
    {
        if(map!=null&&(hueStrip||lastHue==model.Hue))return;
        if(map!=null)map.Dispose();
        int w=hueStrip?360:240,h=hueStrip?24:144;
        map=new Bitmap(w,h,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var data=map.LockBits(new Rectangle(0,0,w,h),System.Drawing.Imaging.ImageLockMode.WriteOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var row=new int[w];
            for(int y=0;y<h;y++)
            {
                double l=1-y/(double)(h-1);
                Color neutral=ShporaColorModel.Hsl(model.Hue,0,l),saturated=ShporaColorModel.Hsl(model.Hue,1,l);
                for(int x=0;x<w;x++)
                {
                    if(hueStrip)row[x]=ShporaColorModel.Hsl(x*359.999/(w-1),1,.5).ToArgb();
                    else
                    {
                        double s=x/(double)(w-1);
                        row[x]=Color.FromArgb((int)Math.Round(neutral.R+(saturated.R-neutral.R)*s),(int)Math.Round(neutral.G+(saturated.G-neutral.G)*s),(int)Math.Round(neutral.B+(saturated.B-neutral.B)*s)).ToArgb();
                    }
                }
                System.Runtime.InteropServices.Marshal.Copy(row,0,IntPtr.Add(data.Scan0,y*data.Stride),w);
            }
        }
        finally{map.UnlockBits(data);}
        lastHue=model.Hue;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;g.Clear(BackColor);if(Width<6||Height<6)return;EnsureMap();
        Rectangle a=Area;g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBilinear;
        using(GraphicsPath path=PickerRoundButton.Shape(a,Math.Max(4,(int)Math.Round(8*ShporaDesign.Dpi(g)))))
        {
            GraphicsState state=g.Save();
            g.SetClip(path);g.DrawImage(map,a);g.Restore(state);
            using(Pen edge=new Pen(ModernSheetMenu.Blend(BackColor,ForeColor,22)))g.DrawPath(edge,path);
        }
        float px=a.Left+(float)(hueStrip?model.Hue/359.999:model.Saturation)*(a.Width-1);
        float py=hueStrip?a.Top+a.Height/2f:a.Top+(float)(1-model.Lightness)*(a.Height-1);
        float r=Math.Max(5,Math.Min(10,ShporaDesign.Dpi(g)*6));
        px=Math.Max(a.Left+r,Math.Min(a.Right-r,px));py=Math.Max(a.Top+r,Math.Min(a.Bottom-r,py));
        // A single, high-contrast selection ring stays legible on every colour.
        using(Pen outer=new Pen(Color.FromArgb(100,Color.Black),3.7f))using(Pen inner=new Pen(Color.White,2f))
        {g.DrawEllipse(outer,px-r,py-r,r*2,r*2);g.DrawEllipse(inner,px-r,py-r,r*2,r*2);}
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
    void SelectPoint(Point p)
    {
        Rectangle a=Area;
        double y=1-Math.Max(0,Math.Min(1,(p.Y-a.Top)/(double)Math.Max(1,a.Height-1)));
        double x=Math.Max(0,Math.Min(1,(p.X-a.Left)/(double)Math.Max(1,a.Width-1)));
        if(hueStrip)model.SetHsl(x*359.999,model.Saturation,model.Lightness);
        else model.SetHsl(model.Hue,x,y);
        changed();
    }
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){Focus();Capture=true;SelectPoint(e.Location);}}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture&&e.Button==MouseButtons.Left)SelectPoint(e.Location);}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(e.Button==MouseButtons.Left){SelectPoint(e.Location);Capture=false;}}
    protected override bool IsInputKey(Keys keyData)
    {Keys k=keyData&Keys.KeyCode;return k==Keys.Left||k==Keys.Right||k==Keys.Up||k==Keys.Down||k==Keys.Home||k==Keys.End||base.IsInputKey(keyData);}
    protected override void OnKeyDown(KeyEventArgs e)
    {
        double h=model.Hue,s=model.Saturation,l=model.Lightness,step=e.Shift ? .05 : .01;
        if(hueStrip)
        {
            if(e.KeyCode==Keys.Right||e.KeyCode==Keys.Up)h+=e.Shift?15:1;
            else if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Down)h-=e.Shift?15:1;
            else if(e.KeyCode==Keys.Home)h=0;else if(e.KeyCode==Keys.End)h=359;else{base.OnKeyDown(e);return;}
        }
        else
        {
            if(e.KeyCode==Keys.Left)s-=step;else if(e.KeyCode==Keys.Right)s+=step;
            else if(e.KeyCode==Keys.Up)l+=step;else if(e.KeyCode==Keys.Down)l-=step;
            else if(e.KeyCode==Keys.Home)l=0;else if(e.KeyCode==Keys.End)l=1;else{base.OnKeyDown(e);return;}
        }
        model.SetHsl(h,s,l);changed();e.Handled=true;e.SuppressKeyPress=true;
    }
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void Dispose(bool disposing){if(disposing&&map!=null){map.Dispose();map=null;}base.Dispose(disposing);}
}

// Flat, softly rounded colour samples; only an empty or selected slot needs an outline.
internal sealed class ShporaColorSample : Button
{
    internal Color? Sample {get;set;}
    internal bool Selected;
    bool hover;
    internal ShporaColorSample()
    {
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;Cursor=Cursors.Hand;TabStop=true;
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;g.Clear(BackColor);if(Width<6||Height<6)return;
        g.SmoothingMode=SmoothingMode.AntiAlias;float dpi=ShporaDesign.Dpi(g);
        int inset=Selected?Math.Max(2,(int)Math.Round(2*dpi)):1;
        Rectangle fill=new Rectangle(inset,inset,Width-2*inset-1,Height-2*inset-1);
        using(GraphicsPath p=PickerRoundButton.Shape(fill,Math.Max(3,(int)Math.Round(7*dpi))))
        {
            if(Sample.HasValue)using(Brush b=new SolidBrush(Sample.Value))g.FillPath(b,p);
            if(!Sample.HasValue||ShporaDesign.Contrast(Sample.Value,BackColor)<1.17||hover)
                using(Pen pen=new Pen(ModernSheetMenu.Blend(BackColor,ForeColor,hover?60:25),Math.Max(1,dpi)))g.DrawPath(pen,p);
        }
        if(Selected){using(GraphicsPath p=PickerRoundButton.Shape(new Rectangle(1,1,Width-3,Height-3),Math.Max(3,(int)Math.Round(8*dpi))))
            using(Pen pen=new Pen(ForeColor,Math.Max(1.5f,dpi*1.5f)))g.DrawPath(pen,p);}
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
}


internal static class ShporaCustomColors
{
    internal const int Count=16;
    internal static Color?[] Load(string file)
    {
        var colors=new Color?[Count];
        try
        {
            if(File.Exists(file))
            {
                string[] lines=File.ReadAllLines(file);
                for(int i=0;i<Math.Min(Count,lines.Length);i++){Color c;if(ShporaColorModel.ParseHex(lines[i],out c))colors[i]=c;}
            }
        }
        catch(Exception ex){ShporaLog.Error("colors.read",ex);}
        return colors;
    }
    internal static void Save(string file,Color?[] colors)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            var lines=new string[Count];for(int i=0;i<Count;i++)lines[i]=colors[i].HasValue?ShporaColorModel.Hex(colors[i].Value):"-";
            File.WriteAllLines(temp,lines);
            if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

internal sealed class ShporaColorDialog : Form
{
    readonly ShporaColorModel model;
    readonly string file;
    readonly Color?[] customs;
    readonly ShporaColorSample[] basic=new ShporaColorSample[48],custom=new ShporaColorSample[ShporaCustomColors.Count];
    readonly TextBox[] fields=new TextBox[7]; // HEX, R,G,B, H,S,L
    readonly Panel[] borders=new Panel[7];
    readonly ToolTip hint=new ToolTip();
    readonly ShporaColorField plane,hue;
    readonly ShporaColorSample swatch;
    readonly PickerRoundButton colorTab,setsTab,rgbTab,hslTab,add,done;
    readonly Panel sets;
    readonly Font uiFont;
    readonly float scale;
    bool syncing,changedCustoms,showSets,showHsl;
    int slot;
    internal Color SelectedColor {get{return model.Color;}}
    internal ShporaColorDialog(Color current,Color paper,Color ink,string title="Цвет",string customPath=null)
    {
        model=new ShporaColorModel(current);file=customPath??Path.Combine(Program.ProfileFolder,"custom-colors.txt");
        customs=ShporaCustomColors.Load(file);slot=Array.FindIndex(customs,c=>!c.HasValue);if(slot<0)slot=0;
        Text=title;StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;AutoScaleMode=AutoScaleMode.None;
        BackColor=paper;ForeColor=ink;
        float dpi;using(Graphics g=Graphics.FromHwnd(IntPtr.Zero))dpi=Math.Max(.75f,Math.Min(3,g.DpiX/96f));
        Rectangle work=Screen.FromPoint(Cursor.Position).WorkingArea;
        scale=Math.Max(.7f,Math.Min(dpi,Math.Min((work.Width-20)/400f,(work.Height-50-38*dpi)/354f)));
        uiFont=new Font("Segoe UI",10.5f*scale/dpi);Font=uiFont;
        ClientSize=new Size(Px(400),Px(354));
        colorTab=ButtonAt(this,"Цвет",12,5,184,30,true);
        setsTab=ButtonAt(this,"Наборы",204,5,184,30,true);
        colorTab.Click+=delegate{SetPage(false);};setsTab.Click+=delegate{SetPage(true);};
        plane=new ShporaColorField(model,false,delegate{RefreshAll(-1);}){BackColor=paper,ForeColor=ink,Bounds=Rect(12,43,376,138)};
        hue=new ShporaColorField(model,true,delegate{RefreshAll(-1);}){BackColor=paper,ForeColor=ink,Bounds=Rect(12,190,376,26)};
        hint.SetToolTip(plane,"Насыщенность по горизонтали, светлота по вертикали");
        hint.SetToolTip(hue,"Оттенок");
        Controls.Add(plane);Controls.Add(hue);
        sets=new Panel{Bounds=Rect(12,42,376,175),BackColor=paper,ForeColor=ink};Controls.Add(sets);
        LabelAt(sets,"Основные цвета",0,0,372,20);
        Color[] colors=BasicColors();
        for(int i=0;i<basic.Length;i++)
        {
            int n=i;basic[i]=Chip(sets,colors[i],(i%8)*47,22+(i/8)*17,44,15);
            basic[i].AccessibleName="Основной "+ShporaColorModel.Hex(colors[i]);
            hint.SetToolTip(basic[i],ShporaColorModel.Hex(colors[i]));
            basic[i].Click+=delegate{model.SetRgb(colors[n]);RefreshAll(-1);};
        }
        LabelAt(sets,"Свои цвета",0,125,290,24);
        add=ButtonAt(sets,"",344,125,30,25,false);add.GlyphId="add";add.AccessibleName="Добавить цвет в свой набор";
        add.Click+=delegate{AddCustom();};hint.SetToolTip(add,"Добавить текущий цвет в выбранный слот");
        for(int i=0;i<custom.Length;i++)
        {
            int n=i;custom[i]=Chip(sets,customs[i],(i%16)*23,151,20,22);
            custom[i].Click+=delegate{slot=n;if(customs[n].HasValue)model.SetRgb(customs[n].Value);RefreshAll(-1);};
        }
        swatch=Chip(this,model.Color,12,226,39,35);swatch.TabStop=false;swatch.Cursor=Cursors.Default;swatch.AccessibleName="Выбранный цвет";
        Field(0,57,226,139,35,7,"HEX",null);
        rgbTab=ButtonAt(this,"RGB",205,226,87,35,true);hslTab=ButtonAt(this,"HSL",301,226,87,35,true);
        rgbTab.Click+=delegate{SetNumericMode(false);};hslTab.Click+=delegate{SetNumericMode(true);};
        Field(1,12,269,118,35,3,"Красный","R");Field(2,141,269,118,35,3,"Зелёный","G");Field(3,270,269,118,35,3,"Синий","B");
        Field(4,12,269,118,35,3,"Оттенок (0–359)","H°");Field(5,141,269,118,35,3,"Насыщенность (0–100)","S%");Field(6,270,269,118,35,3,"Светлота (0–100)","L%");
        done=ButtonAt(this,"Готово",12,312,376,34,true);done.Selected=true;done.Click+=delegate{Finish();};AcceptButton=done;
        hint.SetToolTip(swatch,"Текущий цвет");
        MinimalDialogChrome.Attach(this);
        Disposed+=delegate{hint.Dispose();uiFont.Dispose();};
        RefreshAll(-1);SetPage(false);SetNumericMode(false);
        Shown+=delegate{plane.Focus();};
    }
    int Px(float n){return Math.Max(1,(int)Math.Round(n*scale));}
    Rectangle Rect(int x,int y,int w,int h){return new Rectangle(x==0?0:Px(x),y==0?0:Px(y),Px(w),Px(h));}
    Label LabelAt(Control parent,string text,int x,int y,int w,int h)
    {
        var l=new Label{Text=text,Bounds=Rect(x,y,w,h),ForeColor=ForeColor,BackColor=BackColor,Font=uiFont,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};parent.Controls.Add(l);return l;
    }
    PickerRoundButton ButtonAt(Control parent,string text,int x,int y,int w,int h,bool outline)
    {
        var b=new PickerRoundButton(outline){Text=text,Bounds=Rect(x,y,w,h),Font=uiFont,ForeColor=ForeColor,BackColor=BackColor};parent.Controls.Add(b);return b;
    }
    ShporaColorSample Chip(Control parent,Color? c,int x,int y,int w,int h)
    {
        var b=new ShporaColorSample{Sample=c,Bounds=Rect(x,y,w,h),Font=uiFont,ForeColor=ForeColor,BackColor=BackColor};parent.Controls.Add(b);return b;
    }
    internal void SetPage(bool palette)
    {
        showSets=palette;sets.Visible=palette;plane.Visible=hue.Visible=!palette;
        colorTab.Selected=!palette;setsTab.Selected=palette;colorTab.Invalidate();setsTab.Invalidate();
    }
    internal void SetNumericMode(bool hsl)
    {
        // Preserve the last valid colour; presentation changes never recalculate RGB.
        showHsl=hsl;
        for(int i=1;i<=6;i++)borders[i].Visible=hsl?i>=4:i<=3;
        rgbTab.Selected=!hsl;hslTab.Selected=hsl;rgbTab.Invalidate();hslTab.Invalidate();
    }
    void Field(int i,int x,int y,int w,int h,int max,string accessible,string prefix)
    {
        var p=new Panel{Bounds=Rect(x,y,w,h),BackColor=BackColor};borders[i]=p;Controls.Add(p);
        p.Paint+=delegate(object sender,PaintEventArgs e){if(p.Width<4||p.Height<4)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(GraphicsPath path=PickerRoundButton.Shape(new Rectangle(1,1,p.Width-3,p.Height-3),Px(7)))
            using(Pen pen=new Pen(ModernSheetMenu.Blend(BackColor,ForeColor,p.ContainsFocus?70:28)))e.Graphics.DrawPath(pen,path);};
        int left=prefix==null?Px(5):Px(39);
        if(prefix!=null)
        {
            var l=new Label{Text=prefix,Bounds=new Rectangle(Px(9),Px(3),Px(30),Math.Max(1,p.Height-Px(6))),ForeColor=ModernSheetMenu.Blend(BackColor,ForeColor,78),BackColor=BackColor,Font=uiFont,TextAlign=ContentAlignment.MiddleLeft};
            p.Controls.Add(l);
        }
        var t=new TextBox{BorderStyle=BorderStyle.None,BackColor=BackColor,ForeColor=ForeColor,Font=uiFont,TextAlign=HorizontalAlignment.Center,
            MaxLength=max,AccessibleName=accessible,CharacterCasing=i==0?CharacterCasing.Upper:CharacterCasing.Normal};
        fields[i]=t;t.Bounds=new Rectangle(left,Math.Max(1,(p.Height-t.PreferredHeight)/2),Math.Max(1,p.Width-left-Px(8)),t.PreferredHeight);p.Controls.Add(t);
        t.GotFocus+=delegate{p.Invalidate();};t.LostFocus+=delegate{p.Invalidate();};
        t.TextChanged+=delegate{if(!syncing)InputGroup(i==0?0:i<4?1:2);};
    }
    static Color[] BasicColors()
    {
        var result=new Color[48];double[] hue={0,42,82,135,180,220,265,318};
        double[] lightness={.82,.62,.48,.34,.19};
        // Display in horizontal lightness order within hue groups; same 48 colours as before.
        for(int y=0;y<5;y++)for(int x=0;x<8;x++)result[y*8+x]=ShporaColorModel.Hsl(hue[x],y==0?.62:.87,lightness[y]);
        for(int x=0;x<8;x++){int gray=(int)Math.Round(255*x/7d);result[40+x]=Color.FromArgb(gray,gray,gray);}
        return result;
    }
    bool ReadGroup(int group,out int a,out int b,out int c)
    {
        a=b=c=0;
        if(group==0){Color rgb;if(!ShporaColorModel.ParseHex(fields[0].Text,out rgb))return false;a=rgb.R;b=rgb.G;c=rgb.B;return true;}
        int first=group==1?1:4;
        return ShporaColorModel.Number(fields[first].Text,group==1?255:359,out a)&&
            ShporaColorModel.Number(fields[first+1].Text,group==1?255:100,out b)&&ShporaColorModel.Number(fields[first+2].Text,group==1?255:100,out c);
    }
    void InputGroup(int group)
    {
        int a,b,c;if(!ReadGroup(group,out a,out b,out c))return;
        if(group==2)model.SetHsl(a,b/100d,c/100d);else model.SetRgb(Color.FromArgb(a,b,c));
        RefreshAll(group);
    }
    void RefreshAll(int keepGroup)
    {
        syncing=true;
        try
        {
            Color c=model.Color;
            if(keepGroup!=0)fields[0].Text=ShporaColorModel.Hex(c);
            if(keepGroup!=1){fields[1].Text=c.R.ToString();fields[2].Text=c.G.ToString();fields[3].Text=c.B.ToString();}
            if(keepGroup!=2){fields[4].Text=Math.Min(359,(int)Math.Round(model.Hue)).ToString();fields[5].Text=((int)Math.Round(model.Saturation*100)).ToString();fields[6].Text=((int)Math.Round(model.Lightness*100)).ToString();}
            swatch.Sample=c;swatch.Invalidate();plane.Invalidate();hue.Invalidate();
            foreach(var b in basic){b.Selected=b.Sample.HasValue&&b.Sample.Value.ToArgb()==c.ToArgb();b.Invalidate();}
            for(int i=0;i<custom.Length;i++)
            {
                custom[i].Sample=customs[i];custom[i].Selected=i==slot;
                string name=customs[i].HasValue?ShporaColorModel.Hex(customs[i].Value):"Свободный цвет "+(i+1);
                if(i==slot)name+=" — слот для добавления";
                custom[i].AccessibleName=name;hint.SetToolTip(custom[i],name);custom[i].Invalidate();
            }
        }
        finally{syncing=false;}
    }
    void AddCustom(){if(!ValidateFields())return;customs[slot]=model.Color;changedCustoms=true;slot=(slot+1)%customs.Length;RefreshAll(-1);}
    bool ValidateFields()
    {
        int a,b,c;
        for(int g=0;g<3;g++)if(!ReadGroup(g,out a,out b,out c))
        {
            if(g!=0)SetNumericMode(g==2);
            int invalid=g==0?0:g==1?1:4;
            if(g!=0)
            {
                int first=invalid,n;
                for(int i=first;i<first+3;i++)if(!ShporaColorModel.Number(fields[i].Text,g==1?255:i==4?359:100,out n)){invalid=i;break;}
            }
            fields[invalid].Focus();fields[invalid].SelectAll();hint.Show("Проверьте значение цвета",fields[invalid],0,fields[invalid].Height,1500);return false;
        }
        return true;
    }
    void Finish()
    {
        if(!ValidateFields())return;
        if(changedCustoms)
        {
            try{ShporaCustomColors.Save(file,customs);}
            catch(Exception ex){ShporaLog.Error("colors.write",ex);SetPage(true);hint.Show("Не удалось сохранить набор",add,0,add.Height,1500);return;}
        }
        DialogResult=DialogResult.OK;Close();
    }
    static bool Fits(Control parent)
    {
        foreach(Control c in parent.Controls)
            if(c.Left<0||c.Top<0||c.Right>parent.ClientSize.Width||c.Bottom>parent.ClientSize.Height||!Fits(c))return false;
        return true;
    }
    internal static bool VerifyLayout(string path)
    {
        using(var d=new ShporaColorDialog(Color.FromArgb(188,206,127),Color.FromArgb(237,214,217),Color.FromArgb(107,52,66),"Базовый цвет",path))
        {
            if(d.SelectedColor.ToArgb()!=Color.FromArgb(188,206,127).ToArgb()||!Fits(d)||d.showSets||d.showHsl)return false;
            d.SetPage(true);if(!d.showSets||d.SelectedColor.ToArgb()!=Color.FromArgb(188,206,127).ToArgb())return false;
            d.SetPage(false);d.SetNumericMode(true);
            if(!d.showHsl||d.SelectedColor.ToArgb()!=Color.FromArgb(188,206,127).ToArgb())return false;
            d.SetNumericMode(false);
            d.fields[0].Text="#123456";
            if(ShporaColorModel.Hex(d.SelectedColor)!="#123456"||d.fields[1].Text!="18"||d.fields[2].Text!="52"||d.fields[3].Text!="86")return false;
            d.fields[1].Text="255";if(ShporaColorModel.Hex(d.SelectedColor)!="#FF3456")return false;
            d.fields[2].Text="999";if(ShporaColorModel.Hex(d.SelectedColor)!="#FF3456")return false;
            d.RefreshAll(-1);d.SetNumericMode(true);
            d.fields[4].Text="120";d.fields[5].Text="100";d.fields[6].Text="50";
            if(ShporaColorModel.Hex(d.SelectedColor)!="#00FF00")return false;
            int slot=d.slot;Color? prior=ShporaCustomColors.Load(path)[slot];d.SetPage(true);d.AddCustom();if(!d.customs[slot].HasValue||d.customs[slot].Value.ToArgb()!=Color.Lime.ToArgb()||ShporaCustomColors.Load(path)[slot]!=prior)return false;
            ShporaCustomColors.Save(path,d.customs);return ShporaCustomColors.Load(path)[slot].HasValue;
        }
    }
}
