using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Forms;
using System.Drawing;
using System.Collections.Generic;

internal static class ShporaLog
{
    static readonly object Gate = new object();
    static readonly int Pid = Process.GetCurrentProcess().Id;
    static readonly Encoding Utf8 = new UTF8Encoding(false);
    static string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Shpora","logs");
    const int MaxBytes = 512 * 1024;
    internal static string FilePath { get { return Path.Combine(folder,"shpora.log"); } }
    internal static void UseTestFolder(string path) { lock(Gate) folder = path; }

    internal static void Write(string entry)
    {
        try
        {
            lock(Gate)
            {
                Directory.CreateDirectory(folder);
                string file = FilePath;
                if (File.Exists(file) && new FileInfo(file).Length >= MaxBytes)
                {
                    string previous = file+".1";
                    if (File.Exists(previous)) File.Delete(previous);
                    File.Move(file,previous);
                }
                string line = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)
                    +" pid="+Pid+" tid="+Thread.CurrentThread.ManagedThreadId+" "+entry+Environment.NewLine;
                using (FileStream f = new FileStream(file,FileMode.Append,FileAccess.Write,FileShare.ReadWrite))
                {
                    byte[] bytes = Utf8.GetBytes(line); f.Write(bytes,0,bytes.Length); f.Flush();
                }
            }
        }
        catch { /* Logging must never interrupt the application. */ }
    }

    // Do not write document text, calculation values, paths entered by the user or exception messages
    // (messages may contain those values). Type, HResult, call stack and context identify the fault.
    internal static void Error(string context, Exception error)
    {
        try
        {
            if (error == null) { Write(context+" error=<unknown>"); return; }
            int depth=0;
            while(error!=null && depth<6)
            {
                Write(context+" error="+error.GetType().FullName+" hr=0x"+error.HResult.ToString("X8")
                    +Environment.NewLine+(error.StackTrace ?? "<no stack>"));
                error=error.InnerException; depth++;
            }
        }
        catch { }
    }

    internal static void Open()
    {
        try
        {
            Write("log.open");
            if (!File.Exists(FilePath)) throw new IOException("Запись журнала недоступна.");
            Process.Start(new ProcessStartInfo("notepad.exe","\""+FilePath+"\""){UseShellExecute=true});
        }
        catch(Exception ex) { MessageBox.Show("Не удалось открыть журнал.\r\n"+FilePath+"\r\n"+ex.Message,"Шпора"); }
    }

    internal static string Kind(SheetData d)
    {
        if(d.IsPress)return "press";
        if(d.IsImageOptimizer)return "images";
        if(d.IsQr)return "qr";
        if(d.IsChecklist)return "checklist";
        if(d.IsDoom)return "doom";
        if(d.IsClipboard)return "clipboard";
        if(d.IsPalettes)return "palettes";
        if(d.IsPicker)return "picker";
        return d.IsCalculator ? "calculator" : "note";
    }
}

internal static class UiRegression
{
    internal static string TestRoot
    {
        get { return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","build","ui-test")); }
    }

    static void Require(Sheet sheet,string page,string action)
    {
        ModernSheetMenu menu=sheet.CurrentMenu;
        if(menu==null||menu.IsDisposed||!menu.Visible||menu.PageName!=page)
            throw new IOException("Unexpected menu page: "+page);
        if(page!="main"&&!menu.HasBackGlyph())throw new IOException("Menu back variant missing");
        if(action!=null&&!menu.ContainsAction(action))
            throw new IOException("Missing menu action: "+action);
        if(!Screen.FromControl(menu).WorkingArea.Contains(menu.Bounds))
            throw new IOException("Menu outside working area");
    }
    static void Click(Sheet sheet,string action)
    {
        if(!sheet.CurrentMenu.ClickAction(action))throw new IOException("Menu action failed: "+action);
    }

    static void CaptureForm(Form f,string path)
    {
        using(Bitmap bitmap=new Bitmap(f.Width,f.Height))
        {f.DrawToBitmap(bitmap,new Rectangle(0,0,f.Width,f.Height));bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);}
    }
    static void RequireSheetGlyphs(Sheet sheet)
    {
        NavigationButton settings=null,minimize=null;
        foreach(Control c in sheet.Controls)
        {
            NavigationButton b=c as NavigationButton;
            if(b==null)continue;
            if(b.Glyph==NavigationGlyph.Settings)settings=b;
            if(b.Glyph==NavigationGlyph.Minimize)minimize=b;
        }
        if(settings==null||minimize==null||settings.Top!=minimize.Top||settings.Left<=minimize.Left||
            settings.Right>sheet.ClientSize.Width||settings.FlatAppearance.BorderSize!=0||minimize.FlatAppearance.BorderSize!=0)
            throw new IOException("Note navigation geometry");
    }
    static void CheckDialogChrome(Form dialog,Sheet owner,string path)
    {
        NavigationButton close=null;
        foreach(Control c in dialog.Controls)
        {
            NavigationButton b=c as NavigationButton;
            if(b!=null&&b.Glyph==NavigationGlyph.Close)close=b;
        }
        if(dialog.FormBorderStyle!=FormBorderStyle.None||dialog.Region==null||close==null||close.Left<dialog.ClientSize.Width/2||
            close.FlatAppearance.BorderSize!=0||!close.TabStop||dialog.CancelButton!=close)
            throw new IOException("Dialog navigation geometry");
        bool captured=false;
        dialog.Shown+=delegate{dialog.BeginInvoke((MethodInvoker)delegate{
            CaptureForm(dialog,path);captured=true;close.PerformClick();
        });};
        if(dialog.ShowDialog(owner)!=DialogResult.Cancel||!captured)throw new IOException("Dialog close did not cancel");
    }
    static void CheckFreshLeaf(SheetManager manager,SheetData parent,string path)
    {
        int count=manager.Data.Count;
        manager.NewSheet(parent);
        if(manager.Data.Count!=count+1)throw new IOException("New leaf missing");
        SheetData created=manager.Data[count];
        int paper=parent==null?Color.FromArgb(242,237,215).ToArgb():parent.Paper;
        int ink=parent==null?Color.FromArgb(69,10,70).ToArgb():parent.Ink;
        bool rounded=parent==null||parent.RoundedCorners;
        if(created.Paper!=paper||created.Ink!=ink||created.RoundedCorners!=rounded)
            throw new IOException("New leaf palette mismatch");
        Sheet createdForm=null;
        foreach(Form f in Application.OpenForms)
        {
            Sheet sh=f as Sheet;
            if(sh!=null&&sh.Represents(created)){createdForm=sh;break;}
        }
        if(createdForm==null||createdForm.BackColor.ToArgb()!=paper||createdForm.MenuInk.ToArgb()!=ink)
            throw new IOException("New leaf appearance mismatch");
        if(path!=null)CaptureForm(createdForm,path);
        createdForm.Close();
        manager.Data.Remove(created);
        if(!manager.Save())throw new IOException("Test profile save");
    }
    static Sheet FindSheet(SheetData data)
    {
        foreach(Form f in Application.OpenForms)
        { Sheet sh=f as Sheet;if(sh!=null&&sh.Represents(data))return sh; }
        throw new IOException("Missing tool sheet");
    }
    static void CheckToolDefaults(SheetManager manager,SheetData parent,string screenshots)
    {
        string[] ids={"calc","picker","qr","list","image","game","palettes","clipboard"};
        Action<SheetData>[] create={manager.NewCalculator,manager.NewPicker,manager.NewQr,manager.NewChecklist,manager.NewImageOptimizer,manager.NewDoom,manager.NewPalettes,manager.NewClipboard};
        for(int i=0;i<ids.Length;i++)
        {
            int count=manager.Data.Count;
            create[i](parent);
            if(manager.Data.Count!=count+1)throw new IOException("Tool not created: "+ids[i]);
            SheetData data=manager.Data[count];
            var style=ShporaDesign.Palette(ids[i]);
            Sheet sheet=FindSheet(data);
            if(data.DesignKind!=ids[i]||data.Paper!=style.Paper.ToArgb()||data.Ink!=style.Ink.ToArgb()||
               sheet.BackColor.ToArgb()!=data.Paper||sheet.MenuInk.ToArgb()!=data.Ink)
                throw new IOException("Tool palette: "+ids[i]);
            sheet.Refresh();
            CaptureForm(sheet,Path.Combine(screenshots,"12-tool-"+ids[i]+".png"));
            if(ids[i]=="palettes")foreach(Control c in sheet.Controls)if(c is PalettePane){var p=(PalettePane)c;p.SetMode(1);p.SetBase(Color.FromArgb(82,121,154));p.ChangePage(2);sheet.Refresh();CaptureForm(sheet,Path.Combine(screenshots,"12-tool-palettes-generator.png"));}
            if(ids[i]=="clipboard")
            {
                manager.NewClipboard(parent);if(manager.Data.Count!=count+1)throw new IOException("Clipboard singleton");
                foreach(Control c in sheet.Controls)if(c is ClipboardPane)
                {
                    var p=(ClipboardPane)c;p.InjectSample("Макет согласован");p.InjectSample("Тираж 500 шт. · бумага 170 г/м²");p.InjectSample("https://example.invalid/");p.InjectSample("Подготовить PDF к печати");p.SetPreviewRecording(true);
                    sheet.Refresh();CaptureForm(sheet,Path.Combine(screenshots,"12-tool-clipboard-history.png"));
                }
                if(!String.IsNullOrEmpty(data.Text)||!manager.Save())throw new IOException("Clipboard content leaked to note data");
            }
            sheet.ShowMenuPage("main");
            ModernSheetMenu menu=sheet.CurrentMenu;
            if(menu==null||menu.ActionIcon("Добавить листок")!="add"||
               menu.ActionIcon("Свернуть все листки")!="minimize"||menu.ActionIcon("Закрыть листок")!="close")
                throw new IOException("Menu action icons: "+ids[i]);
            if((ids[i]=="calc"&&menu.ContainsAction("Копировать результат"))||
               (ids[i]=="picker"&&menu.ContainsAction("Копировать HEX"))||
               (ids[i]=="palettes"&&(menu.ContainsAction("Копировать палитру")||menu.ContainsAction("Копировать текст")))||
               (ids[i]=="clipboard"&&menu.ContainsAction("Копировать текст")))
                throw new IOException("Duplicate copy action: "+ids[i]);
            if(ids[i]=="qr"&&menu.ActionIcon("Копировать QR")!="copy")
                throw new IOException("QR copy action missing");
            if(ids[i]=="list"&&menu.ActionIcon("Копировать список")!="copy")
                throw new IOException("Checklist copy action missing");
            menu.Capture(Path.Combine(screenshots,"13-menu-"+ids[i]+".png"));
            menu.Dismiss();
            sheet.Close();
            data.Paper=Color.FromArgb(240,230,224).ToArgb();
            data.Ink=Color.FromArgb(47,51,59).ToArgb();
            manager.Open(data);sheet=FindSheet(data);
            if(sheet.BackColor.ToArgb()!=data.Paper||sheet.MenuInk.ToArgb()!=data.Ink)
                throw new IOException("Custom colour lost: "+ids[i]);
            if(ids[i]=="clipboard")foreach(Control c in sheet.Controls)if(c is ClipboardPane&&((ClipboardPane)c).HistoryCount!=0)throw new IOException("Clipboard history retained after close");
            sheet.Close();manager.Data.Remove(data);
        }
        if(!manager.Save())throw new IOException("Tool test profile save");
        ShporaLog.Write("ui-test.tool.palette.pass");
        ShporaLog.Write("ui-test.action.audit.pass");
    }
    internal static int Run()
    {
        // This directory belongs to the CI build, never the user's notes directory.
        Directory.CreateDirectory(TestRoot);
        string root=Path.Combine(TestRoot,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        ShporaLog.UseTestFolder(Path.Combine(root,"logs"));
        ShporaLog.Write("ui-test.begin");
        if(!ClipboardPane.VerifyNativeCapture())throw new IOException("Clipboard notification or protection test failed");
        ShporaLog.Write("ui-test.clipboard.native.pass");
        var sample = new List<SheetData> {
            new SheetData { Text="test note", X=40,Y=40,W=300,H=200, Paper=Color.FromArgb(239,236,215).ToArgb(),Ink=Color.FromArgb(51,48,53).ToArgb(),RoundedCorners=true },
            new SheetData { Text="test dark note", RoundedCorners=true,X=380,Y=40,W=376,H=520 },
            new SheetData { IsPress=true, RoundedCorners=true,X=380,Y=40,W=444,H=608, PressValues="320|450|90|50|5|2|0|1000|300|0|100|210|297|300|0|0|0",PressToolsValues="preview-parameters" },
            new SheetData { IsPress=true, Closed=true, ClosedAt=1234, PressValues="closed-press-parameters" },
        };
        using (FileStream stream=File.Create(Path.Combine(root,"sheets.xml"))) SheetStorage.Write(stream,sample);
        int reads=0;
        var manager=new SheetManager(root,delegate {
            ShporaLog.Write("ui-test.update.reader");
            if(Interlocked.Increment(ref reads)==1)
            {
                Version now=UpdateDialog.CurrentVersion, next=new Version(now.Major,now.Minor,now.Build+1);
                return new UpdateDialog.ReleaseInfo {Tag="v"+next,Version=next,
                    Notes="Версия "+next+"\r\n- Пример списка изменений.\r\n- Проверка обновления в новом интерфейсе."};
            }
            throw new IOException("simulated offline");
        });
        int tick=0, failed=0, startupWait=0, manualWait=0;
        bool startupChecked=false, manualChecked=false;
        Sheet note=null,dark=null;
        foreach(Form f in Application.OpenForms)
        {
            Sheet sh=f as Sheet;
            if(sh==null)continue;
            if(sh.Text.IndexOf("полиграфиста",StringComparison.Ordinal)>=0)throw new IOException("Disabled press tool started");
            if(sh.BackColor.ToArgb()==sample[0].Paper)note=sh;
            else dark=sh;
        }
        if(note==null||dark==null)throw new IOException("Missing smoke-test sheet");
        string screenshots=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","build","menu-previews"));
        Directory.CreateDirectory(screenshots);
        var probe=new System.Windows.Forms.Timer {Interval=1000};
        probe.Tick+=delegate {
            try
            {
                if(!startupChecked)
                {
                    UpdateDialog update=null;
                    foreach(Form f in Application.OpenForms)if(f is UpdateDialog&&f.Visible)update=(UpdateDialog)f;
                    if(update==null||!update.PreviewReady)
                    {if(++startupWait>12)throw new IOException("Startup update dialog timed out");return;}
                    update.VerifyPreview(true,false,Path.Combine(screenshots,"06-update-available.png"));
                    startupChecked=true;ShporaLog.Write("ui-test.update.startup.pass");return;
                }
                if(tick==20&&!manualChecked)
                {
                    UpdateDialog update=null;
                    foreach(Form f in Application.OpenForms)if(f is UpdateDialog&&f.Visible)update=(UpdateDialog)f;
                    if(update==null||!update.PreviewReady)
                    {if(++manualWait>12)throw new IOException("Manual update dialog timed out");return;}
                    update.VerifyPreview(false,true,Path.Combine(screenshots,"07-update-dark-offline.png"));
                    manualChecked=true;ShporaLog.Write("ui-test.update.manual.pass");return;
                }
                tick++;
                if(tick==4) manager.HideAllSheets();
                if(tick==5) manager.ShowAllSheets();
                if(tick==7)
                {
                    manager.Open(manager.Data[2]);
                    manager.Open(manager.Data[3]);
                    manager.NewPress(manager.Data[0]);
                    if(manager.Data.Count!=4)throw new IOException("Disabled press tool created");
                    foreach(Form f in Application.OpenForms)
                        if(f is Sheet && f.Text.IndexOf("полиграфиста",StringComparison.Ordinal)>=0)
                            throw new IOException("Disabled press tool reopened");
                    dark.Size=new Size(376,520);
                    dark.Refresh();
                    CheckFreshLeaf(manager,null,Path.Combine(screenshots,"11-fresh-leaf.png"));
                    CheckFreshLeaf(manager,manager.Data[0],null);
                    ShporaLog.Write("ui-test.default.palette.pass");
                    CheckToolDefaults(manager,manager.Data[0],screenshots);
                    RequireSheetGlyphs(note);RequireSheetGlyphs(dark);
                    CaptureForm(note,Path.Combine(screenshots,"08-navigation-note.png"));
                    using(QrContactDialog contact=new QrContactDialog(new QrContact{First="Тест"},note.BackColor,note.MenuInk,note.Font))
                        CheckDialogChrome(contact,note,Path.Combine(screenshots,"09-navigation-contact.png"));
                    using(FontChoiceDialog fontDialog=new FontChoiceDialog(note.Font,note.BackColor,note.MenuInk))
                        CheckDialogChrome(fontDialog,note,Path.Combine(screenshots,"14-font-family.png"));
                    string colorStore=Path.Combine(root,"custom-colors.txt");
                    if(!ShporaColorDialog.VerifyLayout(colorStore))throw new IOException("Color dialog layout or persistence");
                    foreach(string id in new[]{"palettes","qr","note"})
                    {
                        var style=ShporaDesign.Palette(id);
                        using(var colorDialog=new ShporaColorDialog(Color.FromArgb(188,206,127),style.Paper,style.Ink,id=="palettes"?"Базовый цвет":id=="qr"?"Цвет QR":"Цвет листка",colorStore))
                            CheckDialogChrome(colorDialog,note,Path.Combine(screenshots,"16-color-dialog-"+id+".png"));
                    }
                    var paletteStyle=ShporaDesign.Palette("palettes");
                    using(var colorSets=new ShporaColorDialog(Color.FromArgb(188,206,127),paletteStyle.Paper,paletteStyle.Ink,"Базовый цвет",colorStore))
                    {
                        colorSets.SetPage(true);colorSets.SetNumericMode(true);
                        CheckDialogChrome(colorSets,note,Path.Combine(screenshots,"16-color-dialog-sets.png"));
                    }
                    ShporaLog.Write("ui-test.color-dialog.pass");
                    using(Form license=ShporaTextDialog.Create("Лицензии","Тестовый текст",note.BackColor,note.MenuInk))
                        CheckDialogChrome(license,note,Path.Combine(screenshots,"15-license.png"));
                    using(Form sizeDialog=new Form{Text="Максимальная сторона",ClientSize=new Size(310,112),BackColor=dark.BackColor,ForeColor=dark.MenuInk})
                    {
                        Label content=new Label{Text="0 — исходный размер (в пикселях)",Bounds=new Rectangle(12,9,286,25)};
                        sizeDialog.Controls.Add(content);int originalY=content.Top;
                        MinimalDialogChrome.Attach(sizeDialog);
                        if(content.Top<=originalY)throw new IOException("Dialog header overlapped content");
                        CheckDialogChrome(sizeDialog,dark,Path.Combine(screenshots,"10-navigation-size.png"));
                    }
                    ShporaLog.Write("ui-test.navigation.pass");
                }
                if(tick==8) note.ShowMenuPage("main");
                if(tick==9)
                {
                    Require(note,"main","Журнал логов");
                    note.CurrentMenu.Capture(Path.Combine(screenshots,"01-light-main.png"));
                    Click(note,"Программы");
                }
                if(tick==10)
                {
                    Require(note,"programs","QR-генератор");
                    Require(note,"programs","Буфер обмена");
                    if(note.CurrentMenu.ContainsAction("Калькулятор полиграфиста"))throw new IOException("Disabled press launcher exposed");
                    if(!note.CurrentMenu.ContainsAction("DOOM")||!note.CurrentMenu.ContainsAction("QR-генератор"))
                        throw new IOException("Missing program");
                    note.CurrentMenu.Capture(Path.Combine(screenshots,"02-light-programs.png"));
                    Click(note,"‹");
                }
                if(tick==11){Require(note,"main","Настройки");Click(note,"Настройки");}
                if(tick==12)
                {
                    Require(note,"settings","Обновление");
                    note.CurrentMenu.Capture(Path.Combine(screenshots,"03-light-settings.png"));
                    Click(note,"12 pt");
                }
                if(tick==13){Require(note,"sizes","16 pt");Click(note,"16 pt");}
                if(tick==14)
                {
                    Require(note,"settings","16 pt");
                    if(manager.Data[0].FontSize!=16)throw new IOException("Size not saved");
                    Click(note,"16 pt");
                }
                if(tick==15){Require(note,"sizes","12 pt");Click(note,"12 pt");}
                if(tick==16){Require(note,"settings","12 pt");Click(note,"‹");}
                if(tick==17){Require(note,"main","Закрытые листки");Click(note,"Закрытые листки");}
                if(tick==18)
                {
                    Require(note,"closed",null);
                    if(note.CurrentMenu.ContainsAction("Калькулятор полиграфиста"))throw new IOException("Disabled press archive exposed");
                    note.CurrentMenu.Dismiss();
                    dark.ShowMenuPage("main");
                }
                if(tick==19)
                {
                    Require(dark,"main","Копировать текст");
                    dark.CurrentMenu.Capture(Path.Combine(screenshots,"04-dark-main.png"));
                    Click(dark,"Настройки");
                }
                if(tick==20)
                {
                    Require(dark,"settings","Обновление");
                    dark.CurrentMenu.Capture(Path.Combine(screenshots,"05-dark-settings.png"));
                    ShporaLog.Write("ui-test.menu.pass");
                    Click(dark,"Обновление");
                }
                if(tick>=22)
                {
                    bool found=false;
                    foreach(Form f in Application.OpenForms)
                        if(f is Sheet && f.Text.IndexOf("полиграфиста",StringComparison.Ordinal)>=0)found=true;
                    if(found || !note.Visible || !dark.Visible || !manager.Save()) failed=1;
                    ShporaLog.Write("ui-test.idle ticks="+tick+" press.visible="+found);
                    if(!found)ShporaLog.Write("ui-test.press.suppressed");
                    probe.Stop();
                    Application.Exit();
                }
            }
            catch(Exception ex)
            {
                failed=2;ShporaLog.Error("ui-test.tick",ex);
                probe.Stop();Application.Exit();
            }
        };
        using(probe) { probe.Start(); Application.Run(manager); }
        if(tick<22) failed=3;
        ShporaLog.Write("ui-test.end code="+failed);
        string log=File.ReadAllText(ShporaLog.FilePath);
        if(!log.Contains("ui-test.update.reader") || !log.Contains("update.check.done") ||
           !log.Contains("update.manual.check.failed") || !log.Contains("ui-test.update.startup.pass") || !log.Contains("ui-test.update.manual.pass") ||
           !log.Contains("save.ok") || log.Contains("sheet.open kind=press") ||
           !log.Contains("ui-test.idle ticks=22 press.visible=False") || !log.Contains("ui-test.press.suppressed") ||
           !log.Contains("ui-test.end code=0") || !log.Contains("ui-test.menu.pass") || !log.Contains("ui-test.navigation.pass") || !log.Contains("ui-test.default.palette.pass") || !log.Contains("ui-test.tool.palette.pass") || !log.Contains("ui-test.action.audit.pass") || !log.Contains("ui-test.color-dialog.pass") || !log.Contains("ui-test.clipboard.native.pass")) failed=4;
        if(log.Contains("test note")) failed=5;
        if(failed==0)
        {
            using(FileStream f=File.OpenRead(Path.Combine(root,"sheets.xml")))
            {
                var serializer=new System.Xml.Serialization.XmlSerializer(typeof(List<SheetData>));
                var restored=(List<SheetData>)serializer.Deserialize(f);
                if(restored.Count!=4 || restored[0].Text!="test note" || restored[1].Text!="test dark note" ||
                   restored[0].Paper!=sample[0].Paper || restored[0].Ink!=sample[0].Ink || restored[1].Paper!=sample[1].Paper || restored[1].Ink!=sample[1].Ink ||
                   !restored[2].IsPress || restored[2].Closed || restored[2].PressValues!=sample[2].PressValues ||
                   restored[2].PressToolsValues!="preview-parameters" || !restored[3].IsPress ||
                   !restored[3].Closed || restored[3].ClosedAt!=1234 || restored[3].PressValues!="closed-press-parameters") failed=6;
            }
        }
        // Verify bounded rotation without generating thousands of entries.
        if(failed==0)
        {
            File.AppendAllText(ShporaLog.FilePath,new string('X',512*1024));
            ShporaLog.Write("ui-test.rotation");
            if(!File.Exists(ShporaLog.FilePath+".1") ||
               !File.ReadAllText(ShporaLog.FilePath).Contains("ui-test.rotation")) failed=7;
        }
        File.WriteAllText(Path.Combine(TestRoot,"result.txt"),"idle=22s; exit="+failed);
        return failed;
    }
}

