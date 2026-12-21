using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using System.Collections.Generic;

internal sealed class ModernSheetMenu : Form
{
    readonly Sheet owner;
    readonly Control anchor;
    readonly Action<ModernSheetMenu,string> populate;
    readonly Panel viewport=new Panel();
    readonly Panel content=new Panel();
    readonly List<Control> rows=new List<Control>();
    readonly ToolTip hint=new ToolTip();
    readonly Font textFont=new Font("Segoe UI",10.5f,FontStyle.Regular);
    readonly Font headingFont=new Font("Segoe UI",12f,FontStyle.Bold);
    readonly Font smallFont=new Font("Segoe UI",9f);
    readonly Rectangle work;
    readonly float dpiScale;
    readonly int width, pad, gap;
    int y, available;
    bool building, actionable=true;
    Color surface, ink, muted, outline, hover;
    internal string PageName {get;private set;}

    internal ModernSheetMenu(Sheet sheet,Control origin,Action<ModernSheetMenu,string> builder)
    {
        owner=sheet;anchor=origin;populate=builder;
        using(Graphics g=sheet.CreateGraphics()) dpiScale=Math.Max(.75f,Math.Min(3f,g.DpiX/96f));
        work=Screen.FromControl(origin).WorkingArea;
        width=Math.Max(120,Math.Min(Px(324),work.Width-Px(8)));
        pad=Px(12);gap=Px(7);
        FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false;TopMost=sheet.TopMost;AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;KeyPreview=true;Font=textFont;
        Text="Меню Шпоры";
        viewport.AutoScroll=true;
        viewport.Controls.Add(content);Controls.Add(viewport);
        Deactivate+=delegate {
            // Deactivation during close or nested operations must not execute a second command.
            if(actionable && !IsDisposed && !Disposing && IsHandleCreated)
            {
                try { BeginInvoke((MethodInvoker)delegate { if(actionable && !IsDisposed && Form.ActiveForm!=this && !ContainsFocus) Dismiss(); }); }
                catch(InvalidOperationException) { }
            }
        };
        FormClosed+=delegate { actionable=false; };
    }

    int Px(int n) { return Math.Max(1,(int)Math.Round(n*dpiScale)); }
    static double Lum(Color c)
    {
        Func<int,double> channel=delegate(int n) { double v=n/255.0;return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4); };
        return .2126*channel(c.R)+.7152*channel(c.G)+.0722*channel(c.B);
    }
    internal static Color Blend(Color a,Color b,int amount)
    {
        return Color.FromArgb((a.R*(100-amount)+b.R*amount)/100,(a.G*(100-amount)+b.G*amount)/100,(a.B*(100-amount)+b.B*amount)/100);
    }
    static double Contrast(Color a,Color b)
    {
        double x=Lum(a),z=Lum(b); return (Math.Max(x,z)+.05)/(Math.Min(x,z)+.05);
    }
    internal static void ResolvePalette(Color paper,Color preferred,out Color surface,out Color ink,out Color muted,out Color outline,out Color hover)
    {
        surface=Blend(paper,Lum(paper)>.45?Color.Black:Color.White,5);
        ink=Contrast(surface,preferred)>=4.5?preferred:(Contrast(surface,Color.Black)>Contrast(surface,Color.White)?Color.Black:Color.White);
        muted=Blend(ink,surface,27);outline=Blend(surface,ink,40);hover=Blend(surface,ink,11);
    }
    void Palette()
    {
        ResolvePalette(owner.BackColor,owner.MenuInk,out surface,out ink,out muted,out outline,out hover);
        BackColor=viewport.BackColor=content.BackColor=surface;
        ForeColor=ink;
    }
    internal void ShowPage(string page)
    {
        if(IsDisposed||Disposing||!actionable)return;
        PageName=page;Text=page=="settings"?"Настройки Шпоры":page=="programs"?"Программы Шпоры":"Меню Шпоры";
        building=true;SuspendLayout();viewport.SuspendLayout();
        try
        {
            viewport.AutoScrollPosition=Point.Empty;
            foreach(Control c in new List<Control>(rows)) {hint.SetToolTip(c,null);content.Controls.Remove(c);c.Dispose();}
            rows.Clear();
            Palette();
            available=width-2-2*pad;
            y=pad;
            populate(this,page);
            int desired=Math.Max(Px(70),y-gap+pad+2);
            int height=Math.Min(desired,Math.Max(Px(70),work.Height-Px(8)));
            int scroll=desired>height?SystemInformation.VerticalScrollBarWidth:0;
            ClientSize=new Size(width,height);
            viewport.SetBounds(1,1,width-2,height-2);
            content.SetBounds(0,0,width-2-scroll,desired-2);
            viewport.AutoScrollMinSize=new Size(0,desired-2);
            if(scroll>0)
                foreach(Control c in rows)
                {
                    if(c.Left==pad && c.Width>Px(100))c.Width=Math.Max(Px(30),c.Width-scroll);
                    else if(c.Left>pad && c is Label)c.Width=Math.Max(Px(30),c.Width-scroll);
                    else if(c.Left>pad && c is Button)c.Left=Math.Max(pad,c.Left-scroll);
                }
            using(GraphicsPath path=Round(new Rectangle(0,0,Width,Height),Px(12))) Region=new Region(path);
            Position();
        }
        finally { building=false;viewport.ResumeLayout();ResumeLayout(); }
        Invalidate(true);
        // Keep the focus on an actual keyboard-operable control, without stealing focus from other windows.
        if(Visible) Focus();
    }
    void Position()
    {
        Point p=anchor.PointToScreen(new Point(anchor.Width,anchor.Height+Px(5)));
        int x=Math.Max(work.Left,Math.Min(p.X-Width,work.Right-Width));
        int top=p.Y;
        if(top+Height>work.Bottom)
        {
            Point above=anchor.PointToScreen(Point.Empty);
            if(above.Y-Height-Px(5)>=work.Top)top=above.Y-Height-Px(5);
            else top=work.Bottom-Height;
        }
        Location=new Point(x,Math.Max(work.Top,Math.Min(top,work.Bottom-Height)));
    }

    void Add(Control c,int x,int top,int w,int h)
    {
        c.SetBounds(x,top,Math.Max(1,w),Math.Max(1,h));c.TabIndex=rows.Count;
        rows.Add(c);content.Controls.Add(c);
    }
    internal void Header(string title,string back="main")
    {
        var b=new NavigationButton(NavigationGlyph.Back,true,dpiScale){BackColor=surface,ForeColor=ink};
        b.Click+=delegate{if(actionable&&!building)Navigate(back);};
        hint.SetToolTip(b,"Назад");
        Add(b,pad,y,Px(30),Px(34));
        var l=new Label{Text=title,ForeColor=ink,BackColor=surface,Font=headingFont,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        Add(l,pad+Px(36),y,available-Px(36),Px(34));y+=Px(34)+gap;
    }
    internal void Caption(string label)
    {
        var l=new Label{Text=label,ForeColor=muted,BackColor=surface,Font=smallFont,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        Add(l,pad,y,available,Px(20));y+=Px(20)+Px(2);
    }
    internal void Footer(string label)
    {
        var l=new Label{Text=label,ForeColor=muted,BackColor=surface,Font=smallFont,TextAlign=ContentAlignment.MiddleCenter};
        Add(l,pad,y,available,Px(22));y+=Px(22)+gap;
    }
    MenuTile Button(string title,string accessible,string icon,Color swatch,bool border,bool left,Action action)
    {
        var b=new MenuTile(title,icon,swatch,border,left,surface,ink,outline,hover,dpiScale);
        b.Font=textFont;b.AccessibleName=accessible??title;
        if(action!=null)b.Click+=delegate { if(actionable&&!building)action(); };
        if(accessible!=null)hint.SetToolTip(b,accessible);
        return b;
    }
    internal void Row(string title,Action action,string icon=null,bool left=false,bool border=true,bool enabled=true,Color swatch=default(Color))
    {
        var b=Button(title,null,icon,swatch,border,left,action);b.Enabled=enabled;
        Add(b,pad,y,available,Px(icon==null?38:43));y+=Px(icon==null?38:43)+gap;
    }
    internal void Pair(string a,Action aAction,string b,Action bAction)
    {
        int small=Px(72),big=available-small-gap;
        Add(Button(a,null,null,Color.Empty,true,false,aAction),pad,y,big,Px(38));
        Add(Button(b,null,null,Color.Empty,true,false,bAction),pad+big+gap,y,small,Px(38));
        y+=Px(38)+gap;
    }
    internal void Navigate(string page)
    {
        if(actionable&&!IsDisposed&&IsHandleCreated)
        {
            BeginInvoke((MethodInvoker)delegate {if(actionable&&!IsDisposed)ShowPage(page);});
        }
    }
    internal void Run(Action operation,string returnPage=null)
    {
        if(!actionable||IsDisposed)return;
        actionable=false;
        // First return to the message loop; the click handler's control can then be disposed safely.
        try
        {
            owner.BeginInvoke((MethodInvoker)delegate {
                if(!IsDisposed)Close();
                if(owner.IsDisposed||owner.Disposing)return;
                operation();
                if(returnPage!=null&&!owner.IsDisposed&&!owner.Disposing)owner.ShowMenuPage(returnPage);
            });
        }
        catch(InvalidOperationException) {Dismiss();}
    }
    internal void RefreshPage() {Navigate(PageName);}
    internal void Dismiss()
    {
        if(IsDisposed||Disposing)return;
        actionable=false;
        Close();
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(keyData==Keys.Escape){Dismiss();return true;}
        if(keyData==Keys.Up||keyData==Keys.Down)
        {
            Control current=null;
            foreach(Control c in rows)if(c.Focused){current=c;break;}
            content.SelectNextControl(current,keyData==Keys.Down,true,true,true);
            return true;
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using(Pen p=new Pen(outline))
        using(GraphicsPath path=Round(new Rectangle(0,0,Width-1,Height-1),Px(12)))
        {e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.DrawPath(p,path);}
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){actionable=false;hint.Dispose();}
        base.Dispose(disposing);
        if(disposing){textFont.Dispose();headingFont.Dispose();smallFont.Dispose();}
    }
    internal static GraphicsPath Round(Rectangle r,int radius)
    {
        GraphicsPath p=new GraphicsPath();
        int d=Math.Max(1,Math.Min(2*radius,Math.Min(r.Width,r.Height)));
        p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
    }
    internal bool HasBackGlyph()
    {
        foreach(Control c in rows){NavigationButton b=c as NavigationButton;if(b!=null&&b.Glyph==NavigationGlyph.Back)return true;}
        return false;
    }
    internal bool ContainsAction(string caption)
    {
        foreach(Control c in rows)if(c is Button&&c.Text==caption)return true;
        return false;
    }
    internal bool ClickAction(string caption)
    {
        foreach(Control c in rows)if(c is Button&&c.Text==caption&&c.Enabled){((Button)c).PerformClick();return true;}
        return false;
    }
    internal void Capture(string path)
    {
        using(Bitmap b=new Bitmap(Width,Height))
        {DrawToBitmap(b,new Rectangle(0,0,Width,Height));b.Save(path,System.Drawing.Imaging.ImageFormat.Png);}
    }
}

internal sealed class MenuTile : Button
{
    readonly string icon;
    readonly Color swatch,surface,ink,outline,hover;
    readonly bool border,left;
    readonly float scale;
    bool over,down;
    internal MenuTile(string label,string symbol,Color sample,bool framed,bool alignedLeft,
        Color paper,Color foreground,Color stroke,Color hoverColor,float dpi)
    {
        icon=symbol;swatch=sample;border=framed;left=alignedLeft;surface=paper;ink=foreground;outline=stroke;hover=hoverColor;scale=dpi;
        Text=label;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;
        BackColor=surface;ForeColor=ink;Cursor=Cursors.Hand;TabStop=true;AutoSize=false;
    }
    int Px(int n){return Math.Max(1,(int)Math.Round(n*scale));}
    protected override void OnMouseEnter(EventArgs e){over=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){over=false;down=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left)down=true;base.OnMouseDown(e);Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){down=false;base.OnMouseUp(e);Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){down=false;base.OnLostFocus(e);Invalidate();}
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        if(Width<3||Height<3)return;
        var g=e.Graphics;g.Clear(surface);g.SmoothingMode=SmoothingMode.AntiAlias;
        Color fg=Enabled?ink:outline;
        using(GraphicsPath path=ModernSheetMenu.Round(new Rectangle(0,0,Width-1,Height-1),Px(8)))
        {
            if(Enabled&&(over||down||Focused))
            {using(var brush=new SolidBrush(hover))g.FillPath(brush,path);}
            if(border||Focused)
            {using(var pen=new Pen(Focused?fg:outline,Focused?Math.Max(1,scale):1))g.DrawPath(pen,path);}
        }
        int start=Px(10);
        if(icon!=null)
        {
            int side=Px(31),top=(Height-side)/2;
            if(!swatch.IsEmpty)
            {
                using(GraphicsPath path=ModernSheetMenu.Round(new Rectangle(start,top,side,side),Px(7)))
                using(Brush brush=new SolidBrush(swatch))
                using(Pen pen=new Pen(outline))
                {g.FillPath(brush,path);g.DrawPath(pen,path);}
            }
            else
            {
                if(icon!="checked"&&icon!="unchecked")
                {
                    using(GraphicsPath path=ModernSheetMenu.Round(new Rectangle(start,top,side,side),Px(8)))
                    using(Brush brush=new SolidBrush(hover))g.FillPath(brush,path);
                }
                var saved=g.Save();g.TranslateTransform(start,top);g.ScaleTransform(side/32f,side/32f);
                using(Pen pen=new Pen(fg,1.7f))
                {pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;DrawIcon(g,pen,icon);}
                g.Restore(saved);
            }
            start+=side+Px(10);
        }
        var flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
        flags|=left||icon!=null?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter;
        TextRenderer.DrawText(g,Text,Font,new Rectangle(start,0,Math.Max(1,Width-start-Px(10)),Height),fg,flags);
    }
    static void DrawIcon(Graphics g,Pen p,string name)
    {
        switch(name)
        {
            case "press":
                g.DrawRectangle(p,9,5,14,9);g.DrawRectangle(p,6,12,20,10);g.DrawRectangle(p,10,19,12,8);g.DrawLine(p,11,23,21,23);g.DrawLine(p,22,16,24,16);break;
            case "image":
                g.DrawRectangle(p,6,7,20,18);g.DrawEllipse(p,10,10,4,4);
                g.DrawLines(p,new Point[]{new Point(7,22),new Point(14,15),new Point(18,19),new Point(21,16),new Point(25,21)});break;
            case "qr":
                g.DrawRectangle(p,6,6,7,7);g.DrawRectangle(p,19,6,7,7);g.DrawRectangle(p,6,19,7,7);
                g.DrawLine(p,19,18,19,22);g.DrawLine(p,19,22,23,22);g.DrawLine(p,23,22,23,26);g.DrawLine(p,26,17,26,19);g.DrawLine(p,17,26,19,26);break;
            case "list":
                for(int i=0;i<3;i++){int y=7+i*8;g.DrawLines(p,new Point[]{new Point(6,y+2),new Point(8,y+4),new Point(12,y)});g.DrawLine(p,16,y+2,26,y+2);}break;
            case "calc":
                g.DrawRectangle(p,8,4,16,24);g.DrawRectangle(p,11,7,10,5);
                for(int y=16;y<=24;y+=4)for(int x=12;x<=20;x+=4)g.DrawLine(p,x,y,x+.7f,y);break;
            case "picker":
                g.DrawLines(p,new Point[]{new Point(10,25),new Point(7,25),new Point(7,22),new Point(18,11),new Point(22,15),new Point(10,25)});
                g.DrawLines(p,new Point[]{new Point(17,10),new Point(21,6),new Point(26,11),new Point(22,15)});break;
            case "game":
                g.DrawArc(p,4,9,24,16,180,180);g.DrawArc(p,4,16,10,9,0,180);g.DrawArc(p,18,16,10,9,0,180);
                g.DrawLine(p,14,21,18,21);g.DrawLine(p,8,16,14,16);g.DrawLine(p,11,13,11,19);
                g.DrawEllipse(p,21,14,1.5f,1.5f);g.DrawEllipse(p,24,17,1.5f,1.5f);break;
            case "checked":
            case "unchecked":
                g.DrawEllipse(p,7,7,18,18);
                if(name=="checked")g.DrawLines(p,new Point[]{new Point(11,16),new Point(15,20),new Point(23,10)});break;
            case "copy":
                g.DrawRectangle(p,7,6,13,16);g.DrawRectangle(p,12,11,13,16);break;
            case "note":
                g.DrawRectangle(p,8,5,16,22);g.DrawLine(p,11,10,21,10);g.DrawLine(p,11,15,21,15);g.DrawLine(p,11,20,17,20);break;
            case "log":
                g.DrawRectangle(p,7,5,18,22);for(int y=10;y<=22;y+=4)g.DrawLine(p,11,y,21,y);break;
            default:g.DrawRectangle(p,8,8,16,16);break;
        }
    }
}


// Shared line glyphs for window chrome. Visual marks are small; hit areas
// remain large and accessible. There is deliberately no idle frame.
internal enum NavigationGlyph { Minimize, Settings, Back, Close }

internal sealed class NavigationButton : Button
{
    readonly float fixedScale;
    bool hovered, pressed;
    internal NavigationGlyph Glyph {get;private set;}
    internal NavigationButton(NavigationGlyph glyph,bool keyboard=true,float scale=0f)
    {
        Glyph=glyph;fixedScale=scale;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;
        Cursor=Cursors.Hand;TabStop=keyboard;AutoSize=false;
        switch(glyph)
        {
            case NavigationGlyph.Minimize:Text="−";AccessibleName="Свернуть листок";break;
            case NavigationGlyph.Settings:Text="○";AccessibleName="Параметры";break;
            case NavigationGlyph.Back:Text="‹";AccessibleName="Назад";break;
            default:Text="×";AccessibleName="Закрыть";break;
        }
    }
    protected override void OnMouseEnter(EventArgs e){hovered=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){hovered=pressed=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left)pressed=true;base.OnMouseDown(e);Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;base.OnMouseUp(e);Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)pressed=false;base.OnMouseCaptureChanged(e);Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){pressed=false;base.OnLostFocus(e);Invalidate();}
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;g.Clear(BackColor);
        if(Width<3||Height<3)return;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float nominal=fixedScale>0f?fixedScale:Math.Max(.75f,Math.Min(3f,g.DpiX/96f));
        float s=Math.Max(.45f,Math.Min(nominal,Math.Min(Width,Height)/15f));
        if(Enabled&&(hovered||pressed||(TabStop&&Focused)))
        {
            using(Brush shade=new SolidBrush(ModernSheetMenu.Blend(BackColor,ForeColor,pressed?15:9)))
            using(GraphicsPath path=ModernSheetMenu.Round(new Rectangle(1,1,Width-2,Height-2),Math.Max(2,(int)Math.Round(6*s))))
                g.FillPath(shade,path);
        }
        Color ink=Enabled?ForeColor:ModernSheetMenu.Blend(BackColor,ForeColor,38);
        float x=Width/2f,y=Height/2f;
        using(Pen p=new Pen(ink,Math.Max(1f,1.7f*s)))
        {
            p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
            switch(Glyph)
            {
                case NavigationGlyph.Minimize:
                    g.DrawLine(p,x-5*s,y+4*s,x+5*s,y+4*s);break;
                case NavigationGlyph.Settings:
                    g.DrawEllipse(p,x-4.5f*s,y-4.5f*s,9*s,9*s);break;
                case NavigationGlyph.Back:
                    g.DrawLines(p,new PointF[]{new PointF(x+2.25f*s,y-4.5f*s),new PointF(x-2.25f*s,y),new PointF(x+2.25f*s,y+4.5f*s)});break;
                case NavigationGlyph.Close:
                    g.DrawLine(p,x-4.5f*s,y-4.5f*s,x+4.5f*s,y+4.5f*s);
                    g.DrawLine(p,x-4.5f*s,y+4.5f*s,x+4.5f*s,y-4.5f*s);break;
            }
        }
    }
}

// Applies the same close glyph to small, application-owned dialogs.
// System file, font and colour dialogs are left to Windows.
internal static class MinimalDialogChrome
{
    internal static NavigationButton Attach(Form form)
    {
        string caption=form.Text;
        Size previous=form.ClientSize;
        float scale;
        using(Graphics g=Graphics.FromHwnd(IntPtr.Zero))scale=Math.Max(.75f,Math.Min(3f,g.DpiX/96f));
        int header=Math.Max(36,(int)Math.Round(38*scale)), side=Math.Max(30,(int)Math.Round(32*scale)), pad=Math.Max(10,(int)Math.Round(10*scale));
        form.FormBorderStyle=FormBorderStyle.None;form.AutoScaleMode=AutoScaleMode.None;
        form.ClientSize=new Size(previous.Width,previous.Height+header);
        foreach(Control c in form.Controls)c.Top+=header;
        var titleFont=new Font("Segoe UI",10.5f,FontStyle.Bold);
        var title=new Label{Text=caption,Font=titleFont,ForeColor=form.ForeColor,BackColor=form.BackColor,TextAlign=ContentAlignment.MiddleLeft,
            AutoEllipsis=true,Cursor=Cursors.SizeAll,Bounds=new Rectangle(pad,0,Math.Max(1,form.ClientSize.Width-3*pad-side),header)};
        var close=new NavigationButton(NavigationGlyph.Close,true,scale){BackColor=form.BackColor,ForeColor=form.ForeColor,AccessibleName="Закрыть окно",
            Bounds=new Rectangle(form.ClientSize.Width-pad-side,(header-side)/2,side,side)};
        close.Click+=delegate{form.DialogResult=DialogResult.Cancel;form.Close();};
        if(form.CancelButton==null)form.CancelButton=close;
        Point anchor=Point.Empty;bool dragging=false;
        title.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left){anchor=Cursor.Position;dragging=true;title.Capture=true;}};
        title.MouseMove+=delegate{
            if(!dragging)return;Point now=Cursor.Position;
            Rectangle work=Screen.FromPoint(now).WorkingArea;
            form.Location=new Point(Math.Max(work.Left,Math.Min(form.Left+now.X-anchor.X,work.Right-form.Width)),
                Math.Max(work.Top,Math.Min(form.Top+now.Y-anchor.Y,work.Bottom-form.Height)));
            anchor=now;
        };
        title.MouseUp+=delegate{dragging=false;title.Capture=false;};
        title.MouseCaptureChanged+=delegate{if(!title.Capture)dragging=false;};
        form.Controls.Add(title);form.Controls.Add(close);
        var hint=new ToolTip();hint.SetToolTip(close,"Закрыть");
        form.Disposed+=delegate{hint.Dispose();titleFont.Dispose();};
        using(GraphicsPath path=ModernSheetMenu.Round(new Rectangle(0,0,form.Width,form.Height),Math.Max(7,(int)Math.Round(12*scale))))form.Region=new Region(path);
        form.Paint+=delegate(object sender,PaintEventArgs e){
            using(Pen pen=new Pen(ModernSheetMenu.Blend(form.BackColor,form.ForeColor,40)))
            using(GraphicsPath path=ModernSheetMenu.Round(new Rectangle(0,0,form.Width-1,form.Height-1),Math.Max(7,(int)Math.Round(12*scale))))
            {e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.DrawPath(pen,path);}
        };
        form.Shown+=delegate {
            Rectangle work=Screen.FromControl(form).WorkingArea;
            form.Location=new Point(Math.Max(work.Left,Math.Min(form.Left,work.Right-form.Width)),Math.Max(work.Top,Math.Min(form.Top,work.Bottom-form.Height)));
        };
        return close;
    }
}
