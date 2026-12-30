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
    readonly bool lightness;
    readonly Action changed;
    Bitmap map;
    double lastHue=-1,lastSat=-1;
    internal ShporaColorField(ShporaColorModel model,bool lightness,Action changed)
    {
        this.model=model;this.lightness=lightness;this.changed=changed;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
        TabStop=true;Cursor=Cursors.Cross;
        AccessibleName=lightness?"Светлота: стрелки вверх и вниз":"Оттенок и насыщенность: стрелки";
    }
    Rectangle Area {get{return new Rectangle(2,2,Math.Max(1,Width-4),Math.Max(1,Height-4));}}
    void EnsureMap()
    {
        if(map!=null&&(!lightness||(lastHue==model.Hue&&lastSat==model.Saturation)))return;
        if(map!=null)map.Dispose();
        map=new Bitmap(lightness?1:240,128);
        for(int y=0;y<map.Height;y++)
        {
            double top=1-(double)y/(map.Height-1);
            for(int x=0;x<map.Width;x++)
                map.SetPixel(x,y,lightness?ShporaColorModel.Hsl(model.Hue,model.Saturation,top):ShporaColorModel.Hsl(x*359d/(map.Width-1),top,.5));
        }
        lastHue=model.Hue;lastSat=model.Saturation;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;g.Clear(BackColor);if(Width<6||Height<6)return;EnsureMap();
        Rectangle a=Area;g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBilinear;
        using(GraphicsPath path=PickerRoundButton.Shape(a,Math.Max(3,(int)Math.Round(6*ShporaDesign.Dpi(g)))))
        {
            GraphicsState state=g.Save();
            g.SetClip(path);g.DrawImage(map,a);g.Restore(state);
            using(Pen edge=new Pen(ModernSheetMenu.Blend(BackColor,ForeColor,42)))g.DrawPath(edge,path);
        }
        float px=lightness?a.Left+a.Width/2f:a.Left+(float)(model.Hue/359.999)*(a.Width-1);
        float py=a.Top+(float)(1-(lightness?model.Lightness:model.Saturation))*(a.Height-1);
        float r=Math.Max(5,Math.Min(9,ShporaDesign.Dpi(g)*5));
        px=Math.Max(a.Left+r,Math.Min(a.Right-r,px));py=Math.Max(a.Top+r,Math.Min(a.Bottom-r,py));
        using(Pen outer=new Pen(Color.Black,3f))using(Pen inner=new Pen(Color.White,1.5f))
        {
            if(lightness)
            {
                g.DrawLine(outer,a.Left+3,py,a.Right-3,py);g.DrawLine(inner,a.Left+3,py,a.Right-3,py);
            }
            else {g.DrawEllipse(outer,px-r,py-r,r*2,r*2);g.DrawEllipse(inner,px-r,py-r,r*2,r*2);}
        }
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
    void SelectPoint(Point p)
    {
        Rectangle a=Area;double y=1-Math.Max(0,Math.Min(1,(p.Y-a.Top)/(double)Math.Max(1,a.Height-1)));
        double x=Math.Max(0,Math.Min(1,(p.X-a.Left)/(double)Math.Max(1,a.Width-1)));
        if(lightness)model.SetHsl(model.Hue,model.Saturation,y);
        else model.SetHsl(x*359.999,y,model.Lightness);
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
        if(lightness)
        {
            if(e.KeyCode==Keys.Up||e.KeyCode==Keys.Right)l+=step;else if(e.KeyCode==Keys.Down||e.KeyCode==Keys.Left)l-=step;
            else if(e.KeyCode==Keys.Home)l=0;else if(e.KeyCode==Keys.End)l=1;else{base.OnKeyDown(e);return;}
        }
        else
        {
            if(e.KeyCode==Keys.Left)h-=e.Shift?15:1;else if(e.KeyCode==Keys.Right)h+=e.Shift?15:1;
            else if(e.KeyCode==Keys.Up)s+=step;else if(e.KeyCode==Keys.Down)s-=step;
            else if(e.KeyCode==Keys.Home)s=0;else if(e.KeyCode==Keys.End)s=1;else{base.OnKeyDown(e);return;}
        }
        model.SetHsl(h,s,l);changed();e.Handled=true;e.SuppressKeyPress=true;
    }
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void Dispose(bool disposing){if(disposing&&map!=null){map.Dispose();map=null;}base.Dispose(disposing);}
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
    readonly PickerRoundButton[] basic=new PickerRoundButton[48],custom=new PickerRoundButton[ShporaCustomColors.Count];
    readonly TextBox[] fields=new TextBox[7]; // HEX, R,G,B, H,S,L
    readonly Panel[] borders=new Panel[7];
    readonly ToolTip hint=new ToolTip();
    readonly ShporaColorField plane,light;
    readonly PickerRoundButton swatch,add,done;
    readonly Font uiFont;
    readonly float scale;
    bool syncing,changedCustoms;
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
        scale=Math.Max(.7f,Math.Min(dpi,Math.Min((work.Width-20)/480f,(work.Height-50-38*dpi)/355f)));
        uiFont=new Font("Segoe UI",10.5f*scale/dpi);Font=uiFont;
        ClientSize=new Size(Px(480),Px(355));
        LabelAt("Основные",12,5,190,20);
        LabelAt("Оттенок и насыщенность",221,5,206,20);
        LabelAt("Свои цвета",12,165,155,25);
        LabelAt("L",437,5,31,20).TextAlign=ContentAlignment.MiddleCenter;
        // Six rows, eight colours: an original deterministic RGB/HSL starter set.
        Color[] colors=BasicColors();
        for(int i=0;i<basic.Length;i++)
        {
            int n=i;basic[i]=Chip(colors[i],12+(i%8)*25,29+(i/8)*22,22,20);
            basic[i].AccessibleName="Основной "+ShporaColorModel.Hex(colors[i]);
            hint.SetToolTip(basic[i],ShporaColorModel.Hex(colors[i]));
            basic[i].Click+=delegate{model.SetRgb(colors[n]);RefreshAll(-1);};
        }
        add=ButtonAt("",184,165,26,25,false);add.GlyphId="add";add.AccessibleName="Добавить цвет в свой набор";
        add.Click+=delegate{AddCustom();};
        hint.SetToolTip(add,"Добавить текущий цвет в свой набор");
        for(int i=0;i<custom.Length;i++)
        {
            int n=i;custom[i]=Chip(customs[i]??paper,12+(i%8)*25,194+(i/8)*22,22,20);
            custom[i].Click+=delegate{slot=n;if(customs[n].HasValue)model.SetRgb(customs[n].Value);RefreshAll(-1);};
        }
        plane=new ShporaColorField(model,false,delegate{RefreshAll(-1);}){BackColor=paper,ForeColor=ink,Bounds=Rect(221,29,206,207)};
        light=new ShporaColorField(model,true,delegate{RefreshAll(-1);}){BackColor=paper,ForeColor=ink,Bounds=Rect(437,29,31,207)};
        Controls.Add(plane);Controls.Add(light);
        swatch=Chip(model.Color,12,249,61,62);swatch.TabStop=false;swatch.Cursor=Cursors.Default;swatch.AccessibleName="Выбранный цвет";
        LabelAt("HEX",83,244,115,17);
        Field(0,83,261,123,30,7,"HEX");
        LabelAt("RGB",221,241,247,17);
        Field(1,221,259,76,30,3,"Красный");Field(2,306,259,76,30,3,"Зелёный");Field(3,391,259,77,30,3,"Синий");
        LabelAt("H° / S% / L%",221,292,247,17);
        Field(4,221,309,76,30,3,"Оттенок (0–359)");Field(5,306,309,76,30,3,"Насыщенность (0–100)");Field(6,391,309,77,30,3,"Светлота (0–100)");
        done=ButtonAt("Готово",12,315,194,30,true);done.Click+=delegate{Finish();};AcceptButton=done;
        hint.SetToolTip(swatch,"Текущий цвет");
        MinimalDialogChrome.Attach(this);
        Disposed+=delegate{hint.Dispose();uiFont.Dispose();};
        RefreshAll(-1);
        Shown+=delegate{fields[0].Focus();fields[0].SelectAll();};
    }
    int Px(float n){return Math.Max(1,(int)Math.Round(n*scale));}
    Rectangle Rect(int x,int y,int w,int h){return new Rectangle(Px(x),Px(y),Px(w),Px(h));}
    Label LabelAt(string text,int x,int y,int w,int h)
    {
        var l=new Label{Text=text,Bounds=Rect(x,y,w,h),ForeColor=ForeColor,BackColor=BackColor,Font=uiFont,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};Controls.Add(l);return l;
    }
    PickerRoundButton ButtonAt(string text,int x,int y,int w,int h,bool outline)
    {
        var b=new PickerRoundButton(outline){Text=text,Bounds=Rect(x,y,w,h),Font=uiFont,ForeColor=ForeColor,BackColor=BackColor};Controls.Add(b);return b;
    }
    PickerRoundButton Chip(Color c,int x,int y,int w,int h)
    {
        var b=ButtonAt("",x,y,w,h,true);b.Swatch=true;b.BackColor=c;return b;
    }
    void Field(int i,int x,int y,int w,int h,int max,string accessible)
    {
        var p=new Panel{Bounds=Rect(x,y,w,h),BackColor=BackColor};borders[i]=p;Controls.Add(p);
        p.Paint+=delegate(object sender,PaintEventArgs e){if(p.Width<4||p.Height<4)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(GraphicsPath path=PickerRoundButton.Shape(new Rectangle(1,1,p.Width-3,p.Height-3),Px(6)))
            using(Pen pen=new Pen(ModernSheetMenu.Blend(BackColor,ForeColor,p.ContainsFocus?70:40)))e.Graphics.DrawPath(pen,path);};
        var t=new TextBox{BorderStyle=BorderStyle.None,BackColor=BackColor,ForeColor=ForeColor,Font=uiFont,TextAlign=HorizontalAlignment.Center,
            MaxLength=max,AccessibleName=accessible,CharacterCasing=i==0?CharacterCasing.Upper:CharacterCasing.Normal};
        fields[i]=t;t.Bounds=new Rectangle(Px(4),Math.Max(1,(p.Height-t.PreferredHeight)/2),Math.Max(1,p.Width-Px(8)),t.PreferredHeight);p.Controls.Add(t);
        t.GotFocus+=delegate{p.Invalidate();};t.LostFocus+=delegate{p.Invalidate();};
        t.TextChanged+=delegate{if(!syncing)InputGroup(i==0?0:i<4?1:2);};
    }
    static Color[] BasicColors()
    {
        var result=new Color[48];double[] hue={0,42,82,135,180,220,265,318};
        double[] lightness={.82,.62,.48,.34,.19};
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
            swatch.BackColor=c;swatch.Invalidate();plane.Invalidate();light.Invalidate();
            foreach(var b in basic){b.Selected=b.BackColor.ToArgb()==c.ToArgb();b.GlyphId=b.Selected?"checked":null;b.ForeColor=ShporaDesign.Contrast(b.BackColor,Color.Black)>=ShporaDesign.Contrast(b.BackColor,Color.White)?Color.Black:Color.White;b.Invalidate();}
            for(int i=0;i<custom.Length;i++)
            {
                custom[i].BackColor=customs[i]??BackColor;custom[i].Selected=i==slot;custom[i].GlyphId=null;
                custom[i].ForeColor=ShporaDesign.Contrast(custom[i].BackColor,Color.Black)>=ShporaDesign.Contrast(custom[i].BackColor,Color.White)?Color.Black:Color.White;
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
            int first=g==0?0:g==1?1:4;fields[first].Focus();hint.Show("Проверьте значение цвета",fields[first],0,fields[first].Height,1500);return false;
        }
        return true;
    }
    void Finish()
    {
        if(!ValidateFields())return;
        if(changedCustoms)
        {
            try{ShporaCustomColors.Save(file,customs);}
            catch(Exception ex){ShporaLog.Error("colors.write",ex);hint.Show("Не удалось сохранить набор",add,0,add.Height,1500);return;}
        }
        DialogResult=DialogResult.OK;Close();
    }
    internal static bool VerifyLayout(string path)
    {
        using(var d=new ShporaColorDialog(Color.FromArgb(188,206,127),Color.FromArgb(237,214,217),Color.FromArgb(107,52,66),"Базовый цвет",path))
        {
            if(d.SelectedColor.ToArgb()!=Color.FromArgb(188,206,127).ToArgb())return false;
            foreach(Control c in d.Controls)if(c.Left<0||c.Top<0||c.Right>d.ClientSize.Width||c.Bottom>d.ClientSize.Height)return false;
            d.fields[0].Text="#123456";
            if(ShporaColorModel.Hex(d.SelectedColor)!="#123456"||d.fields[1].Text!="18"||d.fields[2].Text!="52"||d.fields[3].Text!="86")return false;
            d.fields[1].Text="255";if(ShporaColorModel.Hex(d.SelectedColor)!="#FF3456")return false;
            d.fields[2].Text="999";if(ShporaColorModel.Hex(d.SelectedColor)!="#FF3456")return false;
            d.RefreshAll(-1);
            d.fields[4].Text="120";d.fields[5].Text="100";d.fields[6].Text="50";
            if(ShporaColorModel.Hex(d.SelectedColor)!="#00FF00")return false;
            int slot=d.slot;Color? prior=ShporaCustomColors.Load(path)[slot];d.AddCustom();if(!d.customs[slot].HasValue||d.customs[slot].Value.ToArgb()!=Color.Lime.ToArgb()||ShporaCustomColors.Load(path)[slot]!=prior)return false;
            ShporaCustomColors.Save(path,d.customs);return ShporaCustomColors.Load(path)[slot].HasValue;
        }
    }
}
