using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A deliberately session-only text history. Neither text nor search terms are serialized or logged.
internal sealed class ClipboardEntry
{
    internal readonly string Text;
    internal readonly DateTime CopiedAt;
    internal ClipboardEntry(string text,DateTime time){Text=text;CopiedAt=time;}
    internal string Preview
    {
        get
        {
            string s=Text.Trim();if(s.Length==0)return "Пробельные символы";
            int n=Math.Min(180,s.Length);
            var chars=new char[n];
            for(int i=0;i<n;i++)chars[i]=Char.IsControl(s[i])?' ':s[i];
            return new string(chars)+(s.Length>n?"…":"");
        }
    }
    public override string ToString(){return Preview;}
}
internal sealed class ClipboardHistory
{
    internal const int Limit=100,MaxEntryChars=65536,MaxTotalChars=1048576;
    readonly List<ClipboardEntry> entries=new List<ClipboardEntry>();
    int total;
    internal int Count{get{return entries.Count;}}
    internal int TotalChars{get{return total;}}
    internal bool Add(string text,DateTime time)
    {
        if(String.IsNullOrEmpty(text)||text.Length>MaxEntryChars)return false;
        int previous=entries.FindIndex(e=>String.Equals(e.Text,text,StringComparison.Ordinal));
        if(previous>=0){total-=entries[previous].Text.Length;entries.RemoveAt(previous);}
        entries.Insert(0,new ClipboardEntry(text,time));total+=text.Length;
        while(entries.Count>Limit||total>MaxTotalChars){int last=entries.Count-1;total-=entries[last].Text.Length;entries.RemoveAt(last);}
        return true;
    }
    internal bool Remove(ClipboardEntry entry)
    {if(!entries.Remove(entry))return false;total-=entry.Text.Length;return true;}
    internal void Clear(){entries.Clear();total=0;}
    internal List<ClipboardEntry> Filter(string query)
    {
        if(String.IsNullOrEmpty(query))return new List<ClipboardEntry>(entries);
        return entries.FindAll(e=>e.Text.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0);
    }
    internal static bool SelfTest()
    {
        var h=new ClipboardHistory();DateTime t=DateTime.UtcNow;
        if(!h.Add("Тест\r\n строки",t)||!h.Add("  пробелы  ",t)||!h.Add("Тест\r\n строки",t)||h.Count!=2)return false;
        if(h.Filter("ТЕСТ").Count!=1||h.Filter("строки")[0].Text!="Тест\r\n строки")return false;
        if(h.Add(null,t)||h.Add(new string('x',MaxEntryChars+1),t))return false;
        var found=h.Filter("пробелы");if(found.Count!=1||!h.Remove(found[0])||h.Count!=1)return false;
        h.Clear();for(int i=0;i<Limit+10;i++)h.Add("item "+i,t);
        if(h.Count!=Limit||h.Filter("item 0").Count!=0)return false;
        h.Clear();for(int i=0;i<30;i++)h.Add(i.ToString()+new string('x',MaxEntryChars-i.ToString().Length),t);
        if(h.TotalChars>MaxTotalChars||h.Count!=MaxTotalChars/MaxEntryChars)return false;
        h.Clear();return h.Count==0&&h.TotalChars==0;
    }
}

internal static class ClipboardNative
{
    const uint CF_UNICODETEXT=13,CF_HDROP=15;
    [DllImport("user32.dll",SetLastError=true)]internal static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll",SetLastError=true)]internal static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")]internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll",SetLastError=true)]static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll",SetLastError=true)]static extern bool CloseClipboard();
    [DllImport("user32.dll")]static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern uint RegisterClipboardFormat(string format);
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll",SetLastError=true)]static extern UIntPtr GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GlobalUnlock(IntPtr memory);
    internal sealed class Result
    {
        internal uint Sequence;
        internal bool Busy;
        internal string Text;
    }
    static bool Has(uint format){return format!=0&&IsClipboardFormatAvailable(format);}
    static bool Has(string format){return Has(RegisterClipboardFormat(format));}
    static bool AllowedFlag(string name)
    {
        uint format=RegisterClipboardFormat(name);
        if(format==0)return false;
        if(!Has(format))return true;
        IntPtr memory=GetClipboardData(format);
        if(memory==IntPtr.Zero||GlobalSize(memory).ToUInt64()<4)return false;
        IntPtr p=GlobalLock(memory);
        if(p==IntPtr.Zero)return false;
        try{return Marshal.ReadInt32(p)==1;}finally{GlobalUnlock(memory);}
    }
    // Called on a worker; no clipboard reads are made before recording is explicitly enabled.
    internal static Result Read(uint baseline)
    {
        var r=new Result{Sequence=GetClipboardSequenceNumber()};
        if(r.Sequence==baseline)return r;
        if(!OpenClipboard(IntPtr.Zero)){r.Busy=true;return r;}
        try
        {
            r.Sequence=GetClipboardSequenceNumber();
            if(r.Sequence==baseline)return r;
            // Do not request protected content or alternative representations of files.
            if(!Has(CF_UNICODETEXT)||Has(CF_HDROP)||Has("ExcludeClipboardContentFromMonitorProcessing")||
               Has("Clipboard Viewer Ignore")||!AllowedFlag("CanIncludeInClipboardHistory")||!AllowedFlag("CanUploadToCloudClipboard"))
                return r;
            IntPtr mem=GetClipboardData(CF_UNICODETEXT);if(mem==IntPtr.Zero)return r;
            ulong count=GlobalSize(mem).ToUInt64()/2;
            if(count==0)return r;
            IntPtr p=GlobalLock(mem);if(p==IntPtr.Zero)return r;
            try
            {
                int limit=(int)Math.Min(count,(ulong)ClipboardHistory.MaxEntryChars+1);int n=0;
                while(n<limit&&Marshal.ReadInt16(p,n*2)!=0)n++;
                if(n==0||n==limit||n>ClipboardHistory.MaxEntryChars)return r;
                r.Text=Marshal.PtrToStringUni(p,n);return r;
            }
            finally{GlobalUnlock(mem);}
        }
        catch{return r;}
        finally{CloseClipboard();}
    }
    // Re-copy as plain Unicode text. Mark the result as excluded from monitoring/sync.
    internal static void Copy(string text)
    {
        var data=new DataObject();data.SetData(DataFormats.UnicodeText,false,text);
        using(var excluded=new MemoryStream(new byte[]{1,0,0,0}))
        {
            data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,excluded);
            Clipboard.SetDataObject(data,true,3,60);
        }
    }
}

internal sealed class ClipboardCapture : IDisposable
{
    sealed class Listener : NativeWindow,IDisposable
    {
        readonly Action update;
        bool registered;
        internal Listener(Action update){this.update=update;}
        internal bool Start()
        {
            try
            {
                CreateHandle(new CreateParams{Caption="Shpora Clipboard Listener",Parent=new IntPtr(-3)});
                registered=ClipboardNative.AddClipboardFormatListener(Handle);
                if(!registered)DestroyHandle();
                return registered;
            }
            catch{Dispose();return false;}
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x031D){update();return;}
            base.WndProc(ref m);
        }
        public void Dispose()
        {
            if(registered){ClipboardNative.RemoveClipboardFormatListener(Handle);registered=false;}
            if(Handle!=IntPtr.Zero)DestroyHandle();
        }
    }
    readonly Control owner;
    readonly Action<string> received;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=65};
    Listener listener;
    bool active,disposed,inFlight;
    int epoch,retries;
    uint seen;
    internal bool Active{get{return active;}}
    internal ClipboardCapture(Control owner,Action<string> receive)
    {this.owner=owner;received=receive;timer.Tick+=delegate{Tick();};}
    internal bool Start()
    {
        if(disposed||!owner.IsHandleCreated)return false;
        if(active)return true;
        listener=new Listener(delegate{if(active){retries=0;Schedule();}});
        if(!listener.Start()){listener.Dispose();listener=null;return false;}
        // Do not import anything already in the system clipboard when recording begins.
        seen=ClipboardNative.GetClipboardSequenceNumber();epoch++;retries=0;active=true;return true;
    }
    void Schedule(){if(active&&!inFlight&&!disposed){timer.Stop();timer.Start();}}
    void Tick()
    {
        timer.Stop();if(!active||disposed||inFlight)return;
        if(ClipboardNative.GetClipboardSequenceNumber()==seen)return;
        inFlight=true;int started=epoch;uint baseline=seen;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            ClipboardNative.Result result;
            try{result=ClipboardNative.Read(baseline);}catch{result=new ClipboardNative.Result{Sequence=ClipboardNative.GetClipboardSequenceNumber()};}
            try{owner.BeginInvoke((MethodInvoker)delegate{Complete(started,result);});}catch(InvalidOperationException){}catch(System.ComponentModel.InvalidAsynchronousStateException){}
        });
    }
    void Complete(int started,ClipboardNative.Result r)
    {
        inFlight=false;if(disposed||!active)return;
        if(started!=epoch){Schedule();return;}
        if(r.Busy&&++retries<6){Schedule();return;}
        retries=0;
        // A failed lock eventually skips this sequence; the next Windows notification still works.
        seen=r.Sequence;
        if(!r.Busy&&r.Text!=null)received(r.Text);
        if(ClipboardNative.GetClipboardSequenceNumber()!=seen)Schedule();
    }
    internal void DiscardPending(){epoch++;timer.Stop();retries=0;seen=ClipboardNative.GetClipboardSequenceNumber();}
    internal void Stop()
    {
        active=false;epoch++;timer.Stop();
        if(listener!=null){listener.Dispose();listener=null;}
    }
    public void Dispose()
    {if(disposed)return;Stop();disposed=true;timer.Dispose();}
}

internal sealed class ClipboardPane : Panel
{
    readonly ClipboardHistory history=new ClipboardHistory();
    readonly ClipboardCapture capture;
    readonly PickerRoundButton record=new PickerRoundButton(true){GlyphId="unchecked",Text="Запись"},
        clear=new PickerRoundButton(true){GlyphId="delete",Text="Очистить"},
        copy=new PickerRoundButton(false){GlyphId="copy",AccessibleName="Копировать выбранную запись"},
        remove=new PickerRoundButton(false){GlyphId="delete",AccessibleName="Удалить выбранную запись"};
    readonly Panel searchFrame=new Panel();
    readonly TextBox search=new TextBox();
    readonly ListBox list=new ListBox();
    readonly Label empty=new Label(),status=new Label();
    readonly ToolTip hint=new ToolTip();
    bool refreshing,arranging;
    bool syntheticRecording;
    internal ClipboardPane()
    {
        SetStyle(ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
        capture=new ClipboardCapture(this,Receive);
        search.BorderStyle=BorderStyle.None;search.AccessibleName="Поиск по истории";searchFrame.Controls.Add(search);
        search.HandleCreated+=delegate{Cue(search.Handle,0x1501,IntPtr.Zero,"Поиск");};
        searchFrame.Paint+=delegate(object sender,PaintEventArgs e){
            if(searchFrame.Width<4||searchFrame.Height<4)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(GraphicsPath path=PickerRoundButton.Shape(new Rectangle(1,1,searchFrame.Width-3,searchFrame.Height-3),7))
            using(Pen p=new Pen(ModernSheetMenu.Blend(BackColor,ForeColor,search.ContainsFocus?70:32)))e.Graphics.DrawPath(p,path);
        };
        search.GotFocus+=delegate{searchFrame.Invalidate();};search.LostFocus+=delegate{searchFrame.Invalidate();};
        search.TextChanged+=delegate{RefreshRows(null);};
        list.BorderStyle=BorderStyle.None;list.DrawMode=DrawMode.OwnerDrawFixed;list.IntegralHeight=false;list.AccessibleName="История буфера обмена";
        list.DrawItem+=DrawRow;list.SelectedIndexChanged+=delegate{if(!refreshing)RefreshActions();};
        list.KeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.KeyCode==Keys.Enter||(e.Control&&e.KeyCode==Keys.C)){CopySelected();e.Handled=e.SuppressKeyPress=true;}
            else if(e.KeyCode==Keys.Delete){RemoveSelected();e.Handled=e.SuppressKeyPress=true;}
        };
        list.DoubleClick+=delegate{if(list.IndexFromPoint(list.PointToClient(Cursor.Position))>=0)CopySelected();};
        empty.TextAlign=ContentAlignment.MiddleCenter;empty.AutoEllipsis=false;
        status.TextAlign=ContentAlignment.MiddleLeft;status.AutoEllipsis=true;
        Controls.AddRange(new Control[]{record,clear,searchFrame,list,empty,status,copy,remove});
        record.Click+=delegate{Toggle();};clear.Click+=delegate{ConfirmClear();};
        copy.Click+=delegate{CopySelected();};remove.Click+=delegate{RemoveSelected();};
        hint.SetToolTip(clear,"Очистить всю историю Шпоры (не системный буфер)");
        hint.SetToolTip(copy,"Копировать выбранный текст (Enter)");
        hint.SetToolTip(remove,"Удалить выбранную запись (Delete)");
        Resize+=delegate{Arrange();};
        Disposed+=delegate{capture.Dispose();history.Clear();hint.Dispose();};
        ApplyStyle(BackColor,ForeColor,Font);RefreshRows(null);
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageW")]
    static extern IntPtr Cue(IntPtr hwnd,int message,IntPtr wparam,string text);
    bool Recording{get{return capture.Active||syntheticRecording;}}
    ClipboardEntry Selected{get{return list.SelectedItem as ClipboardEntry;}}
    void Toggle()
    {
        if(capture.Active){capture.Stop();}
        else if(!capture.Start())hint.Show("Не удалось включить запись",record,0,record.Height,1400);
        RefreshActions();
    }
    internal void StopCapture(){capture.Stop();}
    void Receive(string text)
    {
        ClipboardEntry selected=Selected;
        if(history.Add(text,DateTime.Now))RefreshRows(selected);
    }
    internal int HistoryCount{get{return history.Count;}}
    internal void InjectSample(string text){Receive(text);}
    internal void SetPreviewRecording(bool enabled){syntheticRecording=enabled;RefreshActions();}
    internal void FocusInput(){if(history.Count==0)record.Focus();else search.Focus();}
    void RefreshRows(ClipboardEntry retain)
    {
        if(refreshing)return;refreshing=true;
        try
        {
            list.BeginUpdate();list.Items.Clear();
            foreach(ClipboardEntry e in history.Filter(search.Text))list.Items.Add(e);
            int i=retain==null?-1:list.Items.IndexOf(retain);
            if(i<0&&list.Items.Count>0)i=0;
            list.SelectedIndex=i;
        }
        finally{list.EndUpdate();refreshing=false;}
        RefreshActions();
    }
    void RefreshActions()
    {
        bool running=Recording;
        record.GlyphId=running?"checked":"unchecked";record.Selected=running;record.AccessibleName=running?"Приостановить запись":"Включить запись";
        hint.SetToolTip(record,running?"Запись включена. Щёлкните для паузы.":"Записывать новый скопированный текст в память до закрытия листка");
        clear.Enabled=history.Count>0;
        empty.Visible=list.Items.Count==0;list.Visible=list.Items.Count>0;
        empty.Text=history.Count>0?"Ничего не найдено":running?"Скопируйте текст":"Включите запись";
        copy.Visible=remove.Visible=Selected!=null;
        status.Text=history.Count==0?"Только в памяти · до закрытия":history.Count+" / "+ClipboardHistory.Limit+" · в памяти";
        status.AccessibleName=history.Count+" записей. История только в памяти до закрытия.";
        record.Invalidate();clear.Invalidate();list.Invalidate();
    }
    void DrawRow(object sender,DrawItemEventArgs e)
    {
        if(e.Index<0||e.Index>=list.Items.Count)return;
        ClipboardEntry entry=(ClipboardEntry)list.Items[e.Index];
        Graphics g=e.Graphics;using(Brush background=new SolidBrush(BackColor))g.FillRectangle(background,e.Bounds);
        Rectangle b=new Rectangle(e.Bounds.X+1,e.Bounds.Y+1,Math.Max(1,e.Bounds.Width-4),Math.Max(1,e.Bounds.Height-3));
        bool selected=(e.State&DrawItemState.Selected)!=0;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(GraphicsPath path=PickerRoundButton.Shape(b,7))
        using(Brush fill=new SolidBrush(ModernSheetMenu.Blend(BackColor,ForeColor,selected?15:4)))g.FillPath(fill,path);
        var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter;
        int timeWidth=TextRenderer.MeasureText("23:59",Font).Width+12;
        Rectangle title=new Rectangle(b.Left+8,b.Top,Math.Max(1,b.Width-timeWidth-18),b.Height);
        Rectangle time=new Rectangle(b.Right-timeWidth,b.Top,timeWidth-8,b.Height);
        TextRenderer.DrawText(g,entry.Preview,Font,title,ForeColor,flags);
        TextRenderer.DrawText(g,entry.CopiedAt.ToString("HH:mm"),Font,time,ModernSheetMenu.Blend(BackColor,ForeColor,63),flags|TextFormatFlags.Right);
        if((e.State&DrawItemState.Focus)!=0&&list.Focused)ControlPaint.DrawFocusRectangle(g,b);
    }
    internal void CopySelected()
    {
        ClipboardEntry entry=Selected;if(entry==null)return;
        try{ClipboardNative.Copy(entry.Text);hint.Show("Скопировано",copy,0,copy.Height,800);}
        catch{hint.Show("Буфер обмена занят",copy,0,copy.Height,1000);}
    }
    void RemoveSelected()
    {
        ClipboardEntry item=Selected;if(item!=null&&history.Remove(item))RefreshRows(null);
    }
    void ConfirmClear()
    {
        if(history.Count==0)return;
        using(Form dialog=new Form{Text="Очистить историю",StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,BackColor=BackColor,ForeColor=ForeColor,Font=new Font("Segoe UI",10.5f),ClientSize=new Size(310,105)})
        using(Label label=new Label{Text="Системный буфер обмена не изменится.",Bounds=new Rectangle(16,8,278,43),TextAlign=ContentAlignment.MiddleLeft,BackColor=BackColor,ForeColor=ForeColor})
        using(PickerRoundButton ok=new PickerRoundButton(true){Text="Очистить",GlyphId="delete",Bounds=new Rectangle(16,60,278,32),BackColor=BackColor,ForeColor=ForeColor,DialogResult=DialogResult.OK})
        {
            dialog.Controls.AddRange(new Control[]{label,ok});dialog.AcceptButton=ok;MinimalDialogChrome.Attach(dialog);
            if(dialog.ShowDialog(FindForm())==DialogResult.OK){capture.DiscardPending();history.Clear();RefreshRows(null);}
        }
    }
    int H{get{return Math.Max(29,Font.Height+12);}}
    int Gap{get{return Math.Max(5,Font.Height/4);}}
    internal Size MinimumLeafSize
    {
        get
        {
            int w=Math.Max(310,TextRenderer.MeasureText("Запись",Font).Width+TextRenderer.MeasureText("Очистить",Font).Width+105);
            return new Size(w,33+4*H+4*Gap+8);
        }
    }
    internal void ApplyStyle(Color paper,Color ink,Font font)
    {
        BackColor=paper;ForeColor=ink;Font=font;
        foreach(Control c in Controls){c.BackColor=paper;c.ForeColor=ink;c.Font=font;c.Invalidate();}
        search.BackColor=paper;search.ForeColor=ink;search.Font=font;
        status.ForeColor=ModernSheetMenu.Blend(paper,ink,65);empty.ForeColor=ModernSheetMenu.Blend(paper,ink,72);
        list.ItemHeight=H+6;Arrange();
    }
    void Arrange()
    {
        if(arranging||list==null)return;arranging=true;
        try
        {
            int h=H,g=Gap,w=Math.Max(1,ClientSize.Width-8),x=4,y=4,a=Math.Max(1,(w-g)/2);
            record.Bounds=new Rectangle(x,y,a,h);clear.Bounds=new Rectangle(x+a+g,y,Math.Max(1,w-a-g),h);y+=h+g;
            searchFrame.Bounds=new Rectangle(x,y,w,h);
            search.Bounds=new Rectangle(8,Math.Max(1,(h-search.PreferredHeight)/2),Math.Max(1,w-16),search.PreferredHeight);y+=h+g;
            int footer=Math.Max(y+1,ClientSize.Height-h-4),lh=Math.Max(1,footer-y-g);
            list.Bounds=empty.Bounds=new Rectangle(x,y,w,lh);
            int bw=Math.Max(28,h);
            remove.Bounds=new Rectangle(x+w-bw,footer,bw,h);copy.Bounds=new Rectangle(x+w-2*bw-g,footer,bw,h);
            status.Bounds=new Rectangle(x,footer,Math.Max(1,w-2*bw-2*g),h);
        }
        finally{arranging=false;}
    }
    // Only the disposable GitHub runner exercises the physical clipboard; local layout tests never read it.
    internal static bool VerifyNativeCapture()
    {
        if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true")return true;
        using(var form=new Form{Size=new Size(360,300)})
        using(var pane=new ClipboardPane{Dock=DockStyle.Fill})
        {
            form.Controls.Add(pane);form.Show();Application.DoEvents();
            Clipboard.SetText("synthetic-before-start");
            if(!pane.capture.Start())return false;
            Pump(180);if(pane.HistoryCount!=0)return false;
            Clipboard.SetText("synthetic-clipboard-capture");
            if(!WaitFor(delegate{return pane.HistoryCount==1;},2500)||pane.history.Filter("synthetic-clipboard-capture").Count!=1)return false;
            ClipboardNative.Copy("synthetic-protected-content");
            Pump(500);if(pane.HistoryCount!=1)return false;
            pane.capture.Stop();Clipboard.SetText("synthetic-after-stop");Pump(300);
            if(pane.HistoryCount!=1)return false;
            form.Close();return true;
        }
    }
    static void Pump(int milliseconds)
    {DateTime end=DateTime.UtcNow.AddMilliseconds(milliseconds);while(DateTime.UtcNow<end){Application.DoEvents();System.Threading.Thread.Sleep(15);}}
    static bool WaitFor(Func<bool> condition,int milliseconds)
    {DateTime end=DateTime.UtcNow.AddMilliseconds(milliseconds);while(DateTime.UtcNow<end){if(condition())return true;Pump(30);}return condition();}
    internal static bool VerifyLayout()
    {
        using(var pane=new ClipboardPane())
        {
            pane.InjectSample("Тестовая строка");pane.InjectSample("Ссылка https://example.invalid/");
            foreach(float size in new[]{10f,12f,16f,20f})using(Font f=new Font("Segoe UI",size))
            {
                pane.ApplyStyle(Color.Beige,Color.Black,f);
                Size min=pane.MinimumLeafSize;pane.Size=new Size(min.Width-18,min.Height-33);pane.Arrange();
                foreach(Control c in pane.Controls)if(c.Left<0||c.Top<0||c.Right>pane.Width||c.Bottom>pane.Height)return false;
                if(pane.list.Bottom>pane.status.Top||pane.copy.Left<pane.status.Right)return false;
                pane.ApplyStyle(Color.Beige,Color.Black,SystemFonts.DefaultFont);
            }
            pane.search.Text="ссылка";
            if(pane.list.Items.Count!=1||pane.Selected==null||!pane.Selected.Text.StartsWith("Ссылка"))return false;
            pane.RemoveSelected();if(pane.HistoryCount!=1||pane.list.Items.Count!=0)return false;
            pane.search.Clear();if(pane.list.Items.Count!=1)return false;
            pane.history.Clear();pane.RefreshRows(null);
            return pane.HistoryCount==0&&pane.list.Items.Count==0;
        }
    }
}
