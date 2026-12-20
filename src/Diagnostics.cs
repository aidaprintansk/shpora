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

    internal static int Run()
    {
        // This directory belongs to the CI build, never the user's notes directory.
        Directory.CreateDirectory(TestRoot);
        string root=Path.Combine(TestRoot,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        ShporaLog.UseTestFolder(Path.Combine(root,"logs"));
        ShporaLog.Write("ui-test.begin");
        var sample = new List<SheetData> {
            new SheetData { Text="test note", X=40,Y=40,W=300,H=200 },
            new SheetData { IsPress=true, RoundedCorners=true,X=380,Y=40,W=444,H=608 },
        };
        using (FileStream stream=File.Create(Path.Combine(root,"sheets.xml"))) SheetStorage.Write(stream,sample);
        var manager=new SheetManager(root,delegate {
            ShporaLog.Write("ui-test.update.reader");
            throw new IOException("simulated offline");
        });
        int tick=0, failed=0;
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
                        }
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
           !log.Contains("ui-test.end code=0")) failed=4;
        if(log.Contains("test note")) failed=5;
        if(failed==0)
        {
            using(FileStream f=File.OpenRead(Path.Combine(root,"sheets.xml")))
            {
                var serializer=new System.Xml.Serialization.XmlSerializer(typeof(List<SheetData>));
                var restored=(List<SheetData>)serializer.Deserialize(f);
                if(restored.Count!=2 || restored[0].Text!="test note" || !restored[1].IsPress ||
                   string.IsNullOrEmpty(restored[1].PressValues)) failed=6;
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
