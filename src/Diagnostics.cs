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
        if(action!=null&&!menu.ContainsAction(action))
            throw new IOException("Missing menu action: "+action);
        if(!Screen.FromControl(menu).WorkingArea.Contains(menu.Bounds))
            throw new IOException("Menu outside working area");
    }
    static void Click(Sheet sheet,string action)
    {
        if(!sheet.CurrentMenu.ClickAction(action))throw new IOException("Menu action failed: "+action);
    }

    internal static int Run()
    {
        // This directory belongs to the CI build, never the user's notes directory.
        Directory.CreateDirectory(TestRoot);
        string root=Path.Combine(TestRoot,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        ShporaLog.UseTestFolder(Path.Combine(root,"logs"));
        ShporaLog.Write("ui-test.begin");
        var sample = new List<SheetData> {
            new SheetData { Text="test note", X=40,Y=40,W=300,H=200, Paper=Color.FromArgb(239,236,215).ToArgb(),Ink=Color.FromArgb(51,48,53).ToArgb(),RoundedCorners=true },
            new SheetData { IsPress=true, RoundedCorners=true,X=380,Y=40,W=444,H=608 },
        };
        using (FileStream stream=File.Create(Path.Combine(root,"sheets.xml"))) SheetStorage.Write(stream,sample);
        var manager=new SheetManager(root,delegate {
            ShporaLog.Write("ui-test.update.reader");
            throw new IOException("simulated offline");
        });
        int tick=0, failed=0;
        Sheet note=null,press=null;
        foreach(Form f in Application.OpenForms)
        {
            Sheet sh=f as Sheet;
            if(sh==null)continue;
            if(sh.Text.IndexOf("полиграфиста",StringComparison.Ordinal)>=0)press=sh;
            else note=sh;
        }
        if(note==null||press==null)throw new IOException("Missing smoke-test sheet");
        string screenshots=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","build","menu-previews"));
        Directory.CreateDirectory(screenshots);
        var probe=new System.Windows.Forms.Timer {Interval=1000};
        probe.Tick+=delegate {
            try
            {
                tick++;
                if(tick==4) manager.HideAllSheets();
                if(tick==5) manager.ShowAllSheets();
                if(tick==7)
                {
                    foreach(Form f in Application.OpenForms)
                        if(f is Sheet && f.Text.IndexOf("полиграфиста",StringComparison.Ordinal)>=0)
                        {
                            f.Size=new Size(376,520);
                            f.Invalidate(true);
                            f.Update();
                            ((Sheet)f).CapturePressPreviews(Path.Combine(screenshots,"press"));
                        }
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
                    Require(note,"programs","Калькулятор полиграфиста");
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
                    note.CurrentMenu.Dismiss();
                    press.ShowMenuPage("main");
                }
                if(tick==19)
                {
                    Require(press,"main","Копировать расчёт");
                    press.CurrentMenu.Capture(Path.Combine(screenshots,"04-dark-main.png"));
                    Click(press,"Настройки");
                }
                if(tick==20)
                {
                    Require(press,"settings","Обновление");
                    press.CurrentMenu.Capture(Path.Combine(screenshots,"05-dark-settings.png"));
                    press.CurrentMenu.Dismiss();ShporaLog.Write("ui-test.menu.pass");
                }
                if(tick>=22)
                {
                    bool found=false;
                    foreach(Form f in Application.OpenForms)
                        if(f is Sheet && f.Visible && f.Text.IndexOf("полиграфиста",StringComparison.Ordinal)>=0) found=true;
                    if(!found || !manager.Save()) failed=1;
                    ShporaLog.Write("ui-test.idle ticks="+tick+" press.visible="+found);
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
        if(!log.Contains("ui-test.update.reader") || !log.Contains("update.check.failed") ||
           !log.Contains("save.ok") || !log.Contains("sheet.open kind=press") ||
           !log.Contains("ui-test.idle ticks=22 press.visible=True") ||
           !log.Contains("ui-test.end code=0") || !log.Contains("ui-test.menu.pass") || !log.Contains("ui-test.press.tabs.pass")) failed=4;
        if(log.Contains("test note")) failed=5;
        if(failed==0)
        {
            using(FileStream f=File.OpenRead(Path.Combine(root,"sheets.xml")))
            {
                var serializer=new System.Xml.Serialization.XmlSerializer(typeof(List<SheetData>));
                var restored=(List<SheetData>)serializer.Deserialize(f);
                if(restored.Count!=2 || restored[0].Text!="test note" || !restored[1].IsPress ||
                   string.IsNullOrEmpty(restored[1].PressValues) || string.IsNullOrEmpty(restored[1].PressToolsValues)) failed=6;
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
