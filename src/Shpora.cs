using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Xml.Serialization;
using System.Xml;
using Microsoft.Win32;
using System.Threading;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.ComponentModel;

public static class SheetStorage
{
    public static void Write(Stream stream, List<SheetData> data)
    {
        XmlWriterSettings settings = new XmlWriterSettings();
        settings.NewLineHandling = NewLineHandling.Entitize;
        settings.Indent = true;
        using (XmlWriter writer = XmlWriter.Create(stream, settings))
            new XmlSerializer(typeof(List<SheetData>)).Serialize(writer, data);
    }
}

public class ChecklistTask
{
    public string Text = "";
    public bool Done = false;
}

public class SheetData
{
    public string Text = "";
    public bool IsCalculator = false;
    public bool IsPicker = false;
    public bool IsPalettes = false;
    public bool IsClipboard = false;
    public int PaletteMode=0, PalettePreset=0, PaletteHarmony=0, PaletteBase=unchecked((int)0xFF52799A);
    public bool IsDoom = false;
    public bool IsChecklist = false;
    public bool IsQr = false;
    public bool IsPress = false;
    public string PressValues, PressToolsValues;
    public bool IsImageOptimizer = false;
    public int ImageMode = 0, ImageFormat = 0, ImageQuality = 90, ImageMaxSide = 0;
    public bool ImageStrip = false;
    public int ImageCompression = -1;
    public bool ImageSameFolder = true, ImageOverwrite = false;
    public string ImageDestination = "";
    public string QrText = "";
    public bool QrRound = false, QrTransparent = false, QrWideMargin = false;
    public int QrDotMode = -1; // -1 preserves the previous shape-specific default
    public int QrInk = unchecked((int)0xFF000000), QrPaper = unchecked((int)0xFFFFFFFF), QrPixels = 1200;
    public string QrLogo = "";
    public int QrLogoPercent = 14;
    public bool QrVCard = false;
    public QrContact QrContactData = new QrContact();
    public string ChecklistTitle = "Чек-лист";
    public List<ChecklistTask> ChecklistTasks = new List<ChecklistTask>();
    public bool MoveChecklistTask(ChecklistTask task, int direction)
    {
        if (ChecklistTasks == null) return false;
        int from = ChecklistTasks.IndexOf(task), to = from + direction;
        if (from < 0 || to < 0 || to >= ChecklistTasks.Count) return false;
        ChecklistTasks.RemoveAt(from); ChecklistTasks.Insert(to, task); return true;
    }
    public string DoomExecutable = "", DoomWad = "";
    public int PickedColor = ColorWhite();
    public List<int> PickerHistory = new List<int>();
    public void AddPickerSample(Color color)
    {
        PickedColor = color.ToArgb();
        if (PickerHistory == null) PickerHistory = new List<int>();
        PickerHistory.Insert(0, PickedColor);
        if (PickerHistory.Count > 20) PickerHistory.RemoveRange(20, PickerHistory.Count - 20);
    }
    static int ColorWhite() { return Color.White.ToArgb(); }
    public string CalcResult = "";
    public string FontName = "Segoe UI";
    public float FontSize = 12;
    public int FontStyle = 0;
    public int Paper = Color.FromArgb(35, 37, 40).ToArgb();
    public int Ink = Color.FromArgb(230, 230, 230).ToArgb();
    public int X = 100, Y = 100, W = 260, H = 180;
    public bool RoundedCorners = false;
    public bool Closed = false;
    public long ClosedAt = 0;

    // New root sheets only. Keep the legacy field initializers above for
    // deserialization of old profiles whose XML may not contain colour fields.
    internal string DesignKind
    {
        get { return IsPress?"press":IsImageOptimizer?"image":IsQr?"qr":IsChecklist?"list":IsDoom?"game":IsClipboard?"clipboard":IsPalettes?"palettes":IsPicker?"picker":IsCalculator?"calc":"note"; }
    }
    internal static SheetData FreshLeaf()
    {
        var palette=ShporaDesign.Palette("note");
        return new SheetData { Paper=palette.Paper.ToArgb(),Ink=palette.Ink.ToArgb(),RoundedCorners=true };
    }
}

public class SheetManager : ApplicationContext
{
    public List<SheetData> Data = new List<SheetData>();
    readonly Dictionary<SheetData, Sheet> windows = new Dictionary<SheetData, Sheet>();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly string folder;
    readonly Func<UpdateDialog.ReleaseInfo> updateReader;
    internal readonly bool PreviewMode;
    bool saveWarning, readFailed;
    bool threadExiting;
    readonly System.Windows.Forms.Timer startupUpdateTimer = new System.Windows.Forms.Timer();
    bool startupUpdateStarted, manualUpdateChecked, updateDialogOpen;
    UpdateDialog.ReleaseInfo pendingRelease;
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    readonly ToolStripMenuItem trayToggle = new ToolStripMenuItem("Свернуть все листки");
    Icon trayIcon;
    DateTime lastTrayClick = DateTime.MinValue;
    public bool IsExiting { get; private set; }
    // Hidden in public releases until the press tools are accepted. Keep saved data intact.
    internal static readonly bool PressAvailable = false;
    internal static bool Available(SheetData d) { return d != null && (!d.IsPress || PressAvailable); }
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public SheetManager() : this(null, UpdateDialog.ReadLatest) { }

    internal SheetManager(string storageFolder, Func<UpdateDialog.ReleaseInfo> reader, bool previewMode=false)
    {
        PreviewMode=previewMode;
        folder = storageFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Shpora");
        updateReader = reader;
        ShporaLog.Write("manager.start");
        timer.Interval = 350;
        timer.Tick += delegate { timer.Stop(); Save(); };
        SetupTray();
        Load();
        ShporaLog.Write("load.done count="+Data.Count+" readFailed="+readFailed);
        foreach (SheetData d in Data) if (!d.Closed && Available(d)) Open(d);
        if (windows.Count == 0)
        {
            SheetData last = null;
            foreach (SheetData d in Data)
                if (Available(d) && (last == null || d.ClosedAt > last.ClosedAt)) last = d;
            if (last != null) Open(last); else if(PreviewMode){if(Program.ClipboardPreview)NewClipboard(null);else NewPalettes(null);} else NewSheet(null);
        }
        startupUpdateTimer.Interval = 1200;
        startupUpdateTimer.Tick += delegate { StartupUpdateTick(); };
        if(!PreviewMode)startupUpdateTimer.Start();
    }

    void StartupUpdateTick()
    {
        if (threadExiting || IsExiting || IsUpdating || manualUpdateChecked)
        { startupUpdateTimer.Stop(); pendingRelease = null; return; }
        if (!startupUpdateStarted)
        {
            startupUpdateStarted = true;
            startupUpdateTimer.Stop();
            ShporaLog.Write("update.check.begin");
            BackgroundWorker worker = new BackgroundWorker();
            worker.DoWork += delegate(object sender, DoWorkEventArgs e)
            { e.Result = updateReader(); };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
            {
                worker.Dispose();
                if (e.Error != null) ShporaLog.Error("update.check.failed",e.Error);
                else ShporaLog.Write("update.check.done");
                if (threadExiting || IsExiting || IsUpdating || manualUpdateChecked || e.Error != null) return;
                UpdateDialog.ReleaseInfo release = e.Result as UpdateDialog.ReleaseInfo;
                if (release == null || release.Version <= UpdateDialog.CurrentVersion) return;
                pendingRelease = release;
                startupUpdateTimer.Start();
            };
            worker.RunWorkerAsync();
            return;
        }
        if (pendingRelease == null || updateDialogOpen) { startupUpdateTimer.Stop(); return; }
        // Do not interrupt an active picker, font dialog or another modal operation.
        foreach (Form f in Application.OpenForms)
            if (f.Visible && !(f is Sheet)) return;
        Sheet owner = null;
        foreach (Sheet f in windows.Values)
            if (!f.IsDisposed && f.Visible && f.WindowState != FormWindowState.Minimized)
            { owner = f; break; }
        UpdateDialog.ReleaseInfo releaseInfo = pendingRelease;
        pendingRelease = null;
        startupUpdateTimer.Stop();
        DisplayUpdateDialog(owner, releaseInfo);
    }

    public void ShowUpdates(Sheet owner)
    {
        if(PreviewMode)return;
        manualUpdateChecked = true;
        pendingRelease = null;
        startupUpdateTimer.Stop();
        DisplayUpdateDialog(owner, null);
    }

    void DisplayUpdateDialog(Sheet owner, UpdateDialog.ReleaseInfo known)
    {
        if (updateDialogOpen || threadExiting || IsExiting || IsUpdating) return;
        updateDialogOpen = true;
        try
        {
            using (UpdateDialog dialog = new UpdateDialog(this, known, owner, updateReader))
            {
                if (owner == null || owner.IsDisposed || !owner.Visible)
                {
                    dialog.StartPosition = FormStartPosition.CenterScreen;
                    dialog.ShowDialog();
                }
                else dialog.ShowDialog(owner);
            }
        }
        finally { updateDialogOpen = false; }
    }

    void SetupTray()
    {
        trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        if (trayIcon == null) trayIcon = (Icon)SystemIcons.Application.Clone();
        tray.Icon = trayIcon;
        tray.Text = PreviewMode?"Шпора — "+Program.PreviewTitle:"Шпора";
        trayMenu.ShowImageMargin=false;trayMenu.ShowCheckMargin=false;
        var theme=ShporaDesign.Palette("note");
        trayMenu.BackColor=theme.Paper;trayMenu.ForeColor=theme.Ink;
        trayMenu.Renderer=new ShporaTrayRenderer(theme.Paper,theme.Ink);
        trayMenu.Items.Add(trayToggle);
        trayToggle.Click += delegate { ToggleAllSheets(); };
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Журнал логов", null, delegate { ShporaLog.Open(); });
        trayMenu.Items.Add("Выход", null, delegate
        {
            if (!Save()) return;
            IsExiting = true;
            ShporaLog.Write("tray.exit.requested");
            Application.Exit();
        });
        trayMenu.Opening += delegate
        {
            foreach(ToolStripItem item in trayMenu.Items){item.ForeColor=theme.Ink;item.BackColor=theme.Paper;}
            trayToggle.Text = AnySheetVisible() ? "Свернуть все листки" : "Показать все листки";
        };
        tray.ContextMenuStrip = trayMenu;
        tray.MouseClick += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            DateTime now = DateTime.UtcNow;
            if ((now - lastTrayClick).TotalMilliseconds < 300) return;
            lastTrayClick = now;
            ToggleAllSheets();
        };
        tray.Visible = true;
    }

    bool AnySheetVisible()
    {
        foreach (Sheet f in windows.Values)
            if (!f.IsDisposed && f.Visible) return true;
        return false;
    }

    public void HideAllSheets()
    {
        ShporaLog.Write("tray.hide.all");
        Save();
        foreach (Sheet f in new List<Sheet>(windows.Values))
            if (!f.IsDisposed) f.Hide();
        trayToggle.Text = "Показать все листки";
    }

    public void ShowAllSheets()
    {
        ShporaLog.Write("tray.show.all");
        Sheet last = null;
        foreach (Sheet f in new List<Sheet>(windows.Values))
        {
            if (f.IsDisposed) continue;
            f.WindowState = FormWindowState.Normal;
            f.Show();
            last = f;
        }
        if (last != null) last.Activate();
        trayToggle.Text = "Свернуть все листки";
    }

    void ToggleAllSheets()
    {
        if (AnySheetVisible()) HideAllSheets();
        else ShowAllSheets();
    }

    protected override void ExitThreadCore()
    {
        if (threadExiting) return;
        threadExiting = true;
        ShporaLog.Write("manager.exit updating="+IsUpdating+" userExit="+IsExiting);
        startupUpdateTimer.Stop(); startupUpdateTimer.Dispose();
        timer.Stop();
        tray.Visible = false;
        tray.Dispose();
        trayMenu.Dispose();
        if (trayIcon != null) trayIcon.Dispose();
        base.ExitThreadCore();
    }

    public void NewSheet(SheetData parent) { NewLeaf(parent, false, false); }
    public void NewCalculator(SheetData parent) { NewLeaf(parent, true, false); }
    public void NewPicker(SheetData parent) { NewLeaf(parent, false, true); }
    public void NewPalettes(SheetData parent) { NewLeaf(parent, false, false, palettes: true); }
    public void NewClipboard(SheetData parent)
    {
        foreach(SheetData item in Data)if(item.IsClipboard)
        {
            if(item.Closed)Open(item);
            else if(windows.ContainsKey(item)){Sheet f=windows[item];f.Show();f.WindowState=FormWindowState.Normal;f.Activate();}
            return;
        }
        NewLeaf(parent,false,false,clipboard: true);
    }
    public void NewDoom(SheetData parent) { NewLeaf(parent, false, false, true); }
    public void NewChecklist(SheetData parent) { NewLeaf(parent, false, false, false, true); }
    public void NewQr(SheetData parent) { NewLeaf(parent, false, false, false, false, true); }
    public void NewImageOptimizer(SheetData parent)
    {
        SheetData last = null;
        foreach (SheetData item in Data) if (item.IsImageOptimizer) last = item;
        if (last != null) { if (last.Closed) Open(last); else if (windows.ContainsKey(last)) { Sheet f=windows[last]; f.Show(); f.WindowState=FormWindowState.Normal; f.Activate(); } return; }
        NewLeaf(parent, false, false, false, false, false, true);
    }
    public void NewPress(SheetData parent) { if (PressAvailable) NewLeaf(parent, false, false, press: true); }
    void NewLeaf(SheetData parent, bool calculator, bool picker, bool doom = false, bool checklist = false, bool qr = false, bool image = false, bool press = false, bool palettes = false, bool clipboard = false)
    {
        if (checklist || qr || palettes)
        {
            // Always create a new list; closed lists are restored by name from the standard menu.
            for (int i = Data.Count - 1; i >= 0; i--)
                if (checklist ? Data[i].IsChecklist : qr ? Data[i].IsQr : Data[i].IsPalettes) { parent = Data[i]; break; }
        }
        if (calculator || picker || doom || press)
        {
            SheetData lastClosed = null, lastOpen = null;
            foreach (SheetData item in Data)
            {
                if (item.IsCalculator != calculator || item.IsPicker != picker || item.IsDoom != doom || item.IsChecklist != checklist || item.IsQr != qr || item.IsImageOptimizer != image || item.IsPress != press || item.IsPalettes != palettes || item.IsClipboard != clipboard) continue;
                if (item.Closed)
                {
                    if (lastClosed == null || item.ClosedAt > lastClosed.ClosedAt) lastClosed = item;
                }
                else lastOpen = item;
            }
            if (lastClosed != null) { Open(lastClosed); return; }
            if (lastOpen != null) parent = lastOpen;
        }
        SheetData d = SheetData.FreshLeaf();
        if (parent != null)
        {
            d.X = parent.X + 28; d.Y = parent.Y + 28;
            d.W = parent.W; d.H = parent.H;
            d.Paper = parent.Paper; d.Ink = parent.Ink;
            d.RoundedCorners = parent.RoundedCorners;
            d.FontName = parent.FontName; d.FontSize = parent.FontSize; d.FontStyle = parent.FontStyle;
        }
        d.IsCalculator = calculator;
        d.IsPicker = picker;
        d.IsPalettes = palettes;
        d.IsClipboard = clipboard;
        d.IsDoom = doom;
        d.IsChecklist = checklist;
        d.IsQr = qr;
        d.IsImageOptimizer = image;
        d.IsPress = press;
        // A newly created tool uses its own palette, except when continuing the
        // same type (preserve the user's chosen colours). Existing XML is unchanged.
        if(d.DesignKind!="note"&&(parent==null||parent.DesignKind!=d.DesignKind))
        {
            var palette=ShporaDesign.Palette(d.DesignKind);
            if(palette!=null){d.Paper=palette.Paper.ToArgb();d.Ink=palette.Ink.ToArgb();}
        }
        if (press) { d.W = 444; d.H = 608; d.RoundedCorners = true; }
        if(image){d.W=430;d.H=420;d.RoundedCorners=true;}
        if (doom && parent != null && parent.IsDoom) { d.DoomExecutable = parent.DoomExecutable; d.DoomWad = parent.DoomWad; }
        if (calculator) { d.W = Math.Max(240, d.W); d.H = Math.Max(285, d.H); }
        if(clipboard){d.W=360;d.H=310;}
        if (palettes) { d.W=parent!=null&&parent.IsPalettes?Math.Max(400,d.W):430; d.H=parent!=null&&parent.IsPalettes?Math.Max(235,d.H):240; }
        if (picker) { d.W = Math.Max(265, d.W); d.H = parent!=null&&parent.IsPicker?Math.Max(150,d.H):150; }
        if (qr) { d.W = Math.Max(360, d.W); d.H = parent!=null&&parent.IsQr?Math.Max(420,d.H):420; }
        if (checklist) { d.W = Math.Max(300, d.W); d.H = Math.Max(250, d.H); }
        if (doom) { d.W = parent!=null&&parent.IsDoom?Math.Max(320,d.W):320; d.H=parent!=null&&parent.IsDoom?Math.Max(145,d.H):145; }
        Data.Add(d); Open(d); Save();
    }
    public void Open(SheetData d)
    {
        if (!Available(d) || windows.ContainsKey(d)) return;
        ShporaLog.Write("sheet.open.begin kind="+ShporaLog.Kind(d));
        d.Closed = false;
        Sheet f = new Sheet(this, d);
        windows.Add(d, f); f.Show(); QueueSave();
        ShporaLog.Write("sheet.open kind="+ShporaLog.Kind(d)+" count="+windows.Count);
    }
    public void Closed(SheetData d)
    {
        windows.Remove(d);
        ShporaLog.Write("sheet.closed kind="+ShporaLog.Kind(d)+" remaining="+windows.Count);
        Save();
        if (windows.Count == 0) { ShporaLog.Write("manager.exit.last_sheet"); timer.Stop(); ExitThread(); }
    }
    public void QueueSave() { if (threadExiting) return; timer.Stop(); timer.Start(); }
    void Load()
    {
        string file = Path.Combine(folder, "sheets.xml");
        bool found = false;
        foreach (string candidate in new string[] { file, file + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            found = true;
            try
            {
                using (FileStream f = File.OpenRead(candidate))
                    Data = (List<SheetData>)new XmlSerializer(typeof(List<SheetData>)).Deserialize(f);
                if (Data == null) throw new InvalidDataException();
                if (candidate != file)
                {
                    if (File.Exists(file))
                        File.Copy(file, file + ".damaged-" + DateTime.UtcNow.Ticks);
                    File.Copy(candidate, file, true);
                }
                return;
            }
            catch (Exception ex) { ShporaLog.Error("load.failed",ex); }
        }
        if (found)
        {
            readFailed = true;
            MessageBox.Show("Не удалось прочитать заметки. Исходные файлы сохранены; автосохранение отключено до восстановления данных.", "Шпора");
        }
    }
    public bool IsUpdating { get; set; }
    public bool Save()
    {
        if (readFailed) { ShporaLog.Write("save.skipped.readFailed"); return false; }
        try
        {
            ShporaLog.Write("save.begin count="+Data.Count);
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "sheets.xml"), temp = file + ".tmp";
            using (FileStream f = File.Create(temp))
                SheetStorage.Write(f, Data);
            if (File.Exists(file)) File.Replace(temp, file, file + ".bak");
            else File.Move(temp, file);
            saveWarning = false;
            ShporaLog.Write("save.ok");
            return true;
        }
        catch (Exception ex)
        {
            ShporaLog.Error("save.failed",ex);
            if (!saveWarning) { saveWarning = true; MessageBox.Show("Ошибка сохранения: " + ex.Message); }
            return false;
        }
    }
    public void BackupForUpdate()
    {
        if (!Save()) throw new IOException("Не удалось сохранить заметки. Обновление отменено.");
        string backups = Path.Combine(folder, "backups");
        Directory.CreateDirectory(backups);
        File.Copy(Path.Combine(folder, "sheets.xml"), Path.Combine(backups, "sheets-before-update-" + DateTime.UtcNow.Ticks + ".xml"));
    }
    public bool StartupEnabled()
    {
        if(PreviewMode)return false;
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && String.Equals(k.GetValue("Shpora") as string,
                    "\"" + Application.ExecutablePath + "\"", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
    public void SetStartup(bool enabled)
    {
        if(PreviewMode)return;
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) k.SetValue("Shpora", "\"" + Application.ExecutablePath + "\"");
                else if (StartupEnabled()) k.DeleteValue("Shpora", false);
            }
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Автозагрузка"); }
    }
}

public class Sheet : Form
{
    readonly SheetManager manager;
    readonly SheetData data;
    readonly RichTextBox editor = new RichTextBox();
    readonly CalculatorPane calculator;
    readonly PickerPane picker;
    readonly PalettePane palettes;
    readonly ClipboardPane clipboardPane;
    readonly DoomPane doom;
    readonly ChecklistPane checklist;
    readonly QrPane qr;
    readonly PressPane pressPane;
    readonly ImageOptimizerPane imageOptimizer;
    readonly NavigationButton button = new NavigationButton(NavigationGlyph.Settings, false);
    readonly NavigationButton minimize = new NavigationButton(NavigationGlyph.Minimize, false);
    readonly ToolTip hint = new ToolTip();
    ModernSheetMenu menu;
    DateTime menuClosedAt=DateTime.MinValue;
    public Sheet(SheetManager m, SheetData d)
    {
        manager = m; data = d;
        if(d.IsPress || d.IsQr || d.IsImageOptimizer || d.IsPalettes || d.IsClipboard)SetStyle(ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
        Text = d.IsClipboard ? "Шпора — Буфер обмена" : d.IsPalettes ? "Шпора — Палитры" : d.IsPress ? "Шпора — Калькулятор полиграфиста" : d.IsImageOptimizer ? "Шпора — Оптимизатор изображений" : d.IsQr ? "Шпора — QR" : d.IsChecklist ? "Шпора — " + (String.IsNullOrWhiteSpace(d.ChecklistTitle) ? "Чек-лист" : d.ChecklistTitle) : d.IsDoom ? "Шпора — DOOM" : (d.IsPicker ? "Шпора — Picker" : (d.IsCalculator ? "Шпора — калькулятор" : "Шпора"));
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = true;
        MinimumSize = d.IsClipboard ? new Size(310,220) : d.IsPalettes ? new Size(340,200) : d.IsPress ? new Size(376,520) : d.IsImageOptimizer ? new Size(365,400) : d.IsQr ? new Size(310, 360) : d.IsChecklist ? new Size(240, 190) : d.IsDoom ? new Size(280, 140) : (d.IsPicker ? new Size(160, 82) : (d.IsCalculator ? new Size(210, 250) : new Size(130, 85)));
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Bounds = new Rectangle(d.X, d.Y, Math.Max(MinimumSize.Width, d.W), Math.Max(MinimumSize.Height, d.H));
        bool visible = false;
        foreach (Screen screen in Screen.AllScreens)
        {
            Rectangle r = Rectangle.Intersect(Bounds, screen.WorkingArea);
            if (r.Width >= 40 && r.Height >= 25) visible = true;
        }
        if (!visible)
        {
            Rectangle r = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(r.Left + 40, r.Top + 40);
        }
        editor.BorderStyle = BorderStyle.None;
        editor.Multiline = true; editor.WordWrap = true;
        editor.ScrollBars = RichTextBoxScrollBars.Vertical;
        editor.DetectUrls = false; editor.AcceptsTab = true;
        editor.Text = d.IsCalculator || d.IsPicker || d.IsDoom || d.IsChecklist || d.IsQr || d.IsImageOptimizer || d.IsPress || d.IsPalettes || d.IsClipboard ? "" : (d.Text ?? "");
        if (d.IsCalculator) calculator = new CalculatorPane(d, manager.QueueSave, delegate(bool selection) { CopyText(selection); });
        if (d.IsClipboard) clipboardPane = new ClipboardPane();
        if (d.IsPalettes) palettes = new PalettePane(d, manager.QueueSave);
        if (d.IsPicker) picker = new PickerPane(d, SelectScreenColor, manager.Save);
        if (d.IsDoom) doom = new DoomPane(d, manager.Save);
        if (d.IsChecklist) checklist = new ChecklistPane(d, manager.QueueSave, delegate { Text = "Шпора — " + (String.IsNullOrWhiteSpace(d.ChecklistTitle) ? "Чек-лист" : d.ChecklistTitle); });
        if (d.IsPress) pressPane = new PressPane(d, manager.QueueSave);
        if (d.IsQr) qr = new QrPane(d, manager.QueueSave);
        if (d.IsImageOptimizer) imageOptimizer = new ImageOptimizerPane(d, manager.QueueSave);
        button.Click += ShowMenu;
        minimize.Click += delegate
        {
            RememberBounds();
            manager.Save();
            WindowState = FormWindowState.Minimized;
        };
        hint.SetToolTip(button, "Меню");
        hint.SetToolTip(minimize, "Свернуть листок");
        if (pressPane != null) Controls.Add(pressPane);
        else if (imageOptimizer != null) Controls.Add(imageOptimizer);
        else if (qr != null) Controls.Add(qr);
        else if (checklist != null) Controls.Add(checklist);
        else if (doom != null) Controls.Add(doom);
        else if (clipboardPane != null) Controls.Add(clipboardPane);
        else if (palettes != null) Controls.Add(palettes);
        else if (picker != null) Controls.Add(picker);
        else if (calculator != null) Controls.Add(calculator);
        else Controls.Add(editor);
        Controls.Add(button); Controls.Add(minimize);
        ApplyStyle(); RepositionControls();
        editor.TextChanged += delegate { data.Text = editor.Text; manager.QueueSave(); };
        editor.MouseDown += delegate(object sender, MouseEventArgs e)
        { if (e.Button == MouseButtons.Middle) CopyText(true); };
        editor.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Control && e.Shift && e.KeyCode == Keys.C)
            { CopyText(false); e.SuppressKeyPress = true; }
        };
        VisibleChanged += delegate { if(!Visible && menu!=null&&!menu.IsDisposed) menu.Dismiss(); };
        Move += delegate { RememberBounds(); };
        Resize += delegate { if (WindowState == FormWindowState.Normal) RepositionControls(); RememberBounds(); };
        ResizeEnd += delegate { if(qr!=null){qr.Refresh();Invalidate(true);Update();} };
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if(menu!=null&&!menu.IsDisposed)menu.Dismiss();
            ShporaLog.Write("sheet.closing kind="+ShporaLog.Kind(data)+" reason="+e.CloseReason);
            if (doom != null) doom.BeforeSheetClose();
            if(clipboardPane!=null)clipboardPane.StopCapture();
            RememberBounds(); if (calculator == null && picker == null && doom == null && checklist == null && qr == null && imageOptimizer == null && pressPane == null && palettes == null && clipboardPane==null) data.Text = editor.Text;
            if (e.CloseReason == CloseReason.UserClosing && !manager.IsUpdating && !manager.IsExiting)
            { data.Closed = true; data.ClosedAt = DateTime.Now.Ticks; }
            manager.Save();
        };
        FormClosed += delegate
        {
            if (menu != null && !menu.IsDisposed) menu.Dismiss();
            if (calculator != null || picker != null || doom != null || checklist != null || qr != null || imageOptimizer != null || pressPane != null || palettes != null || clipboardPane!=null) editor.Dispose();
            hint.Dispose();
            manager.Closed(data);
        };
        Shown += delegate { if (pressPane != null) pressPane.FocusInput(); else if (imageOptimizer != null) imageOptimizer.FocusInput(); else if (qr != null) qr.FocusInput(); else if (checklist != null) checklist.FocusInput(); else if (doom != null) doom.Focus(); else if (clipboardPane != null) clipboardPane.FocusInput(); else if (palettes != null) palettes.FocusInput(); else if (picker != null) picker.Focus(); else if (calculator != null) calculator.FocusInput(); else editor.Focus(); };
    }
    void RepositionControls()
    {
        Rectangle content = new Rectangle(9, 24, Math.Max(10, ClientSize.Width - 18), Math.Max(10, ClientSize.Height - 33));
        if (pressPane != null) pressPane.Bounds = content;
        else if (imageOptimizer != null) imageOptimizer.Bounds = content;
        else if (qr != null) qr.Bounds = content;
        else if (checklist != null) checklist.Bounds = content;
        else if (doom != null) doom.Bounds = content;
        else if (clipboardPane != null) clipboardPane.Bounds = content;
        else if (palettes != null) palettes.Bounds = content;
        else if (picker != null) picker.Bounds = content;
        else if (calculator != null) calculator.Bounds = content;
        else editor.Bounds = content;
        button.Bounds = new Rectangle(ClientSize.Width - 31, 3, 25, 21);
        minimize.Bounds = new Rectangle(ClientSize.Width - 57, 3, 25, 21);
        ApplyCorners();
        Invalidate();
    }
    void RememberBounds()
    {
        if (WindowState != FormWindowState.Normal) return;
        if (Left <= -30000 || Top <= -30000) return;
        data.X = Left; data.Y = Top; data.W = Width; data.H = Height;
        manager.QueueSave();
    }
    void ApplyStyle()
    {
        BackColor = Color.FromArgb(data.Paper);
        editor.BackColor = BackColor; editor.ForeColor = Color.FromArgb(data.Ink);
        try { editor.Font = new Font(data.FontName, data.FontSize, (FontStyle)data.FontStyle); }
        catch { editor.Font = new Font("Segoe UI", 12); }
        if (calculator != null)
        {
            calculator.ApplyStyle(BackColor, editor.ForeColor, editor.Font);
            MinimumSize = calculator.MinimumLeafSize;
        }
        if(clipboardPane!=null){clipboardPane.ApplyStyle(BackColor,editor.ForeColor,editor.Font);MinimumSize=clipboardPane.MinimumLeafSize;}
        if (palettes != null) { palettes.ApplyStyle(BackColor,editor.ForeColor,editor.Font); MinimumSize=palettes.MinimumLeafSize; }
        if (picker != null)
        {
            picker.ApplyStyle(BackColor, editor.ForeColor, editor.Font);
            MinimumSize = picker.MinimumLeafSize;
        }
        if (pressPane != null) pressPane.ApplyStyle(BackColor,editor.ForeColor);
        if (imageOptimizer != null) { imageOptimizer.ApplyStyle(BackColor,editor.ForeColor,editor.Font); MinimumSize=imageOptimizer.MinimumLeafSize; }
        if (qr != null) { qr.ApplyStyle(BackColor, editor.ForeColor, editor.Font); MinimumSize = qr.MinimumLeafSize; }
        if (checklist != null) { checklist.ApplyStyle(BackColor, editor.ForeColor, editor.Font); MinimumSize = checklist.MinimumLeafSize; }
        if (doom != null) { doom.ApplyStyle(BackColor, editor.ForeColor, editor.Font); MinimumSize = doom.MinimumLeafSize; }
        button.BackColor = BackColor; button.ForeColor = editor.ForeColor;
        minimize.BackColor = BackColor; minimize.ForeColor = editor.ForeColor;
        button.Invalidate(); minimize.Invalidate();
        Invalidate();
    }
    void CopyText(bool selection)
    {
        if (doom != null || imageOptimizer != null) return;
        if(clipboardPane!=null){clipboardPane.CopySelected();return;}
        if (pressPane != null) { pressPane.CopyResult(); return; }
        if (qr != null) { qr.CopyImage(); return; }
        string text = palettes != null ? palettes.CopyContent() : checklist != null ? checklist.CopyContent() : picker != null ? PickerPane.HexCode(Color.FromArgb(data.PickedColor)) : calculator == null ?
            (selection && editor.SelectionLength > 0 ? editor.SelectedText : editor.Text) :
            (selection && calculator.Input.SelectionLength > 0 ? calculator.Input.SelectedText : data.CalcResult);
        if (String.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); hint.Show("Скопировано", button, 0, 25, 900); }
        catch { hint.Show("Буфер обмена занят", button, 0, 25, 900); }
    }
    internal Color MenuInk { get { return editor.ForeColor; } }
    internal bool Represents(SheetData item) { return Object.ReferenceEquals(data,item); }
    internal ModernSheetMenu CurrentMenu { get { return menu; } }

    void ShowMenu(object sender, EventArgs e)
    {
        if(menu!=null&&!menu.IsDisposed){menu.Dismiss();return;}
        if((DateTime.UtcNow-menuClosedAt).TotalMilliseconds<180)return;
        ShowMenuPage("main");
    }

    internal void ShowMenuPage(string page)
    {
        if(IsDisposed||Disposing||!Visible)return;
        if(menu!=null&&!menu.IsDisposed)menu.Dismiss();
        var popup=new ModernSheetMenu(this,button,PopulateMenu);
        menu=popup;
        popup.FormClosed+=delegate {
            if(menu==popup)menu=null;
            menuClosedAt=DateTime.UtcNow;
            ShporaLog.Write("menu.closed");
        };
        try
        {
            popup.ShowPage(page);
            popup.Show(this);
            popup.Activate();
            ShporaLog.Write("menu.open page="+page);
        }
        catch
        {
            popup.Dispose();
            if(menu==popup)menu=null;
            throw;
        }
    }

    void PickMenuFont()
    {
        using(FontChoiceDialog dialog=new FontChoiceDialog(editor.Font,BackColor,MenuInk))
        {
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            data.FontName=dialog.FamilyName;
            data.FontStyle=(int)dialog.ChosenStyle;
            ApplyStyle();manager.Save();
        }
    }
    void PickCustomFontSize()
    {
        using(Form dialog=new Form{Text="Размер шрифта",StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,BackColor=BackColor,ForeColor=MenuInk,Font=new Font("Segoe UI",10.5f),ClientSize=new Size(260,104)})
        using(NumericUpDown value=new NumericUpDown{Minimum=1,Maximum=512,DecimalPlaces=2,Increment=.5m,Value=Math.Max(1m,Math.Min(512m,(decimal)editor.Font.SizeInPoints)),Bounds=new Rectangle(16,12,174,30),BackColor=BackColor,ForeColor=MenuInk,AccessibleName="Размер шрифта в пунктах"})
        using(Label unit=new Label{Text="pt",Bounds=new Rectangle(198,12,44,30),TextAlign=ContentAlignment.MiddleLeft})
        using(PickerRoundButton ok=new PickerRoundButton(true){Text="Готово",Bounds=new Rectangle(16,60,228,32),BackColor=BackColor,ForeColor=MenuInk,DialogResult=DialogResult.OK})
        {
            dialog.Controls.AddRange(new Control[]{value,unit,ok});dialog.AcceptButton=ok;
            MinimalDialogChrome.Attach(dialog);
            if(dialog.ShowDialog(this)==DialogResult.OK)ChangeFontSize((float)value.Value);
        }
    }
    void ChangeFontSize(float size)
    {
        data.FontSize=size;ApplyStyle();manager.Save();
    }
    string CopyLabel()
    {
        // Value-centric tools expose copying on their actual values, not a second menu command.
        if(doom!=null||imageOptimizer!=null||picker!=null||calculator!=null||palettes!=null||clipboardPane!=null)return null;
        return pressPane!=null?"Копировать расчёт":qr!=null?"Копировать QR":checklist!=null?"Копировать список":"Копировать текст";
    }
    void PopulateMenu(ModernSheetMenu popup,string page)
    {
        switch(page)
        {
            case "settings":
                popup.Header("Настройки");
                popup.Caption("Шрифт и размер");
                popup.Pair(editor.Font.Name,delegate {popup.Run(PickMenuFont,"settings");},
                    editor.Font.Size.ToString("0.#",CultureInfo.CurrentCulture)+" pt",delegate {popup.Navigate("sizes");});
                popup.Row("Цвет шрифта",delegate {popup.Run(delegate {PickColor(false);},"settings");},"swatch",true,false,true,Color.FromArgb(data.Ink));
                popup.Row("Цвет листка",delegate {popup.Run(delegate {PickColor(true);},"settings");},"swatch",true,false,true,Color.FromArgb(data.Paper));
                popup.Row("Скруглённые углы",delegate {
                    data.RoundedCorners=!data.RoundedCorners;ApplyCorners();Invalidate();manager.Save();popup.RefreshPage();
                },data.RoundedCorners?"checked":"unchecked",true,false);
                if(!manager.PreviewMode)popup.Row("Запускать вместе с Windows",delegate {
                    // Registry access can show an error dialog. Close first and reload the actual setting.
                    popup.Run(delegate {manager.SetStartup(!manager.StartupEnabled());},"settings");
                },manager.StartupEnabled()?"checked":"unchecked",true,false);
                if(doom!=null||qr!=null||imageOptimizer!=null)
                {
                    popup.Caption("Текущий инструмент");
                    if(doom!=null)
                    {
                        if(doom.IsRunning)popup.Row("Завершить игру",delegate {popup.Run(doom.CloseGame);});
                        else
                        {
                            popup.Row(doom.SettingsExpanded?"Скрыть файлы игры":"Файлы игры",delegate {popup.Run(doom.ToggleSettings);},doom.SettingsExpanded?"collapse-block":"expand-block",true,false);
                            popup.Row("Лицензии игры",delegate {popup.Run(doom.ShowLicenses);});
                        }
                    }
                    if(qr!=null)
                    {
                        popup.Row("Стандартное поле QR (4 модуля)",delegate {qr.ToggleWideMargin();popup.RefreshPage();},
                            data.QrWideMargin?"checked":"unchecked",true,false,data.QrRound);
                        popup.Row("Лицензия ZXing.Net",delegate {popup.Run(qr.ShowLicense);});
                    }
                    if(imageOptimizer!=null)
                    {
                        popup.Row("Изменить размер…",delegate {popup.Run(imageOptimizer.ChangeMaxSide);});
                        popup.Row("Лицензии оптимизатора",delegate {popup.Run(imageOptimizer.ShowLicenses);});
                    }
                }
                if(!manager.PreviewMode)popup.Row("Обновление",delegate {popup.Run(delegate {manager.ShowUpdates(this);});},"update",true,false);
                popup.Footer(manager.PreviewMode?Program.PreviewTitle+" · "+UpdateDialog.CurrentVersion:"Версия "+UpdateDialog.CurrentVersion);
                return;
            case "sizes":
                popup.Header("Размер шрифта","settings");
                popup.Caption("Пункты");
                float[] sizes={8,9,10,11,12,14,16,18,20,24,28,32,36,48,60};
                foreach(float size in sizes)
                {
                    float value=size;
                    popup.Row(value.ToString("0",CultureInfo.InvariantCulture)+" pt",delegate {
                        ChangeFontSize(value);popup.Navigate("settings");
                    },Math.Abs(editor.Font.Size-value)<.05f?"checked":"unchecked",true,false);
                }
                popup.Row("Другой размер…",delegate {popup.Run(PickCustomFontSize,"settings");});
                return;
            case "programs":
                popup.Header("Программы");
                if(SheetManager.PressAvailable)popup.Row("Калькулятор полиграфиста",delegate {popup.Run(delegate {manager.NewPress(data);});},"press",true,false);
                popup.Row("Оптимизатор изображений",delegate {popup.Run(delegate {manager.NewImageOptimizer(data);});},"image",true,false);
                popup.Row("QR-генератор",delegate {popup.Run(delegate {manager.NewQr(data);});},"qr",true,false);
                popup.Row("Чек-лист",delegate {popup.Run(delegate {manager.NewChecklist(data);});},"list",true,false);
                popup.Row("Калькулятор",delegate {popup.Run(delegate {manager.NewCalculator(data);});},"calc",true,false);
                popup.Row("Picker",delegate {popup.Run(delegate {manager.NewPicker(data);});},"picker",true,false);
                popup.Row("Палитры",delegate {popup.Run(delegate {manager.NewPalettes(data);});},"palettes",true,false);
                popup.Row("Буфер обмена",delegate {popup.Run(delegate {manager.NewClipboard(data);});},"clipboard",true,false);
                popup.Row("DOOM",delegate {popup.Run(delegate {manager.NewDoom(data);});},"game",true,false);
                return;
            case "closed":
                popup.Header("Закрытые листки");
                bool any=false;
                foreach(SheetData d in manager.Data)
                {
                    if(!d.Closed||!SheetManager.Available(d))continue;
                    any=true;
                    SheetData item=d;
                    string caption=String.IsNullOrWhiteSpace(d.Text)?"Пустой листок":d.Text.Replace("\r"," ").Replace("\n"," ");
                    if(d.IsCalculator)caption="Калькулятор: "+(String.IsNullOrWhiteSpace(d.Text)?"новый":d.Text);
                    if(d.IsPicker)caption="Picker: "+PickerPane.HexCode(Color.FromArgb(d.PickedColor));
                    if(d.IsClipboard)caption="Буфер обмена";
                    if(d.IsPalettes)caption="Палитры: "+(d.PaletteMode==1?PaletteEngine.Harmonies[PaletteEngine.Wrap(d.PaletteHarmony,PaletteEngine.Harmonies.Length)]:PaletteEngine.Presets[PaletteEngine.Wrap(d.PalettePreset,PaletteEngine.Presets.Length)].Name);
                    if(d.IsDoom)caption="DOOM — запуск игры";
                    if(d.IsPress)caption="Калькулятор полиграфиста";
                    if(d.IsImageOptimizer)caption="Оптимизатор изображений";
                    if(d.IsQr)caption="QR: "+(d.QrVCard&&d.QrContactData!=null?d.QrContactData.DisplayName:(String.IsNullOrWhiteSpace(d.QrText)?"пустой":d.QrText.Replace("\r"," ").Replace("\n"," ")));
                    if(d.IsChecklist)caption="Чек-лист: "+(String.IsNullOrWhiteSpace(d.ChecklistTitle)?"без названия":d.ChecklistTitle);
                    if(caption.Length>100)caption=caption.Substring(0,100)+"…";
                    popup.Row(caption,delegate {popup.Run(delegate {manager.Open(item);});},item.DesignKind,true,false);
                }
                if(!any)popup.Footer("Закрытых листков нет");
                return;
            default:
                popup.Row("Настройки",delegate {popup.Navigate("settings");},null,true,false);
                popup.Row("Добавить листок",delegate {popup.Run(delegate {manager.NewSheet(data);});},"add",true,false);
                popup.Row("Программы",delegate {popup.Navigate("programs");},null,true,false);
                popup.Row("Свернуть все листки",delegate {popup.Run(manager.HideAllSheets);},"minimize",true,false);
                popup.Row("Закрытые листки",delegate {popup.Navigate("closed");},null,true,false);
                string copyLabel=CopyLabel();
                if(copyLabel!=null)popup.Row(copyLabel,delegate {popup.Run(delegate {CopyText(false);});},"copy",true,false);
                popup.Row("Журнал логов",delegate {popup.Run(ShporaLog.Open);},null,true,false);
                popup.Row("Закрыть листок",delegate {popup.Run(Close);},"close",true,false);
                return;
        }
    }
    void SelectScreenColor()
    {
        if (picker == null) return;
        try
        {
            Color chosen;
            if (ScreenPicker.TryPick(picker, out chosen))
            {
                data.AddPickerSample(chosen);
                picker.RefreshColor();
                manager.Save();
            }
        }
        catch (Exception ex) { MessageBox.Show("Не удалось выбрать цвет: " + ex.Message, "Picker"); }
        finally { if (!IsDisposed) picker.RefreshColor(); }
    }
    void PickColor(bool paper)
    {
        using (ShporaColorDialog dialog = new ShporaColorDialog(Color.FromArgb(paper ? data.Paper : data.Ink),BackColor,editor.ForeColor,paper?"Цвет листка":"Цвет шрифта"))
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                if (paper) data.Paper = dialog.SelectedColor.ToArgb(); else data.Ink = dialog.SelectedColor.ToArgb();
                ApplyStyle(); manager.Save();
            }
        }
    }
    static GraphicsPath RoundedPath(Rectangle bounds, int radius)
    {
        GraphicsPath path = new GraphicsPath();
        int diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (diameter < 2)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
    void ApplyCorners()
    {
        if (WindowState != FormWindowState.Normal) return;
        if (!data.RoundedCorners)
        {
            if (Region != null) Region = null;
            return;
        }
        using (GraphicsPath path = RoundedPath(ClientRectangle, 12))
            Region = new Region(path);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (ClientSize.Width < 2 || ClientSize.Height < 2) return;
        using (Pen p = new Pen(Color.FromArgb(75, editor.ForeColor)))
        {
            if (data.RoundedCorners)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = RoundedPath(new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1), 12))
                    e.Graphics.DrawPath(p, path);
            }
            else e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x84 || m.Result.ToInt32() != 1) return;
        long pos = m.LParam.ToInt64();
        Point p = PointToClient(new Point((short)(pos & 0xFFFF), (short)((pos >> 16) & 0xFFFF)));
        int edge = 7;
        bool l = p.X < edge, r = p.X >= ClientSize.Width - edge, t = p.Y < edge, b = p.Y >= ClientSize.Height - edge;
        int hit = 1;
        if (t && l) hit = 13; else if (t && r) hit = 14; else if (b && l) hit = 16; else if (b && r) hit = 17;
        else if (l) hit = 10; else if (r) hit = 11; else if (t) hit = 12; else if (b) hit = 15; else if (p.Y < 24) hit = 2;
        m.Result = new IntPtr(hit);
    }
}




// Shared visual primitive for tool actions. Only actual selection tiles keep an idle fill.
class PickerRoundButton : Button
{
    readonly bool outline;
    bool hovered,pressed;
    internal string GlyphId;
    internal bool GlyphTrailing,Swatch,Selected,Quiet;
    public PickerRoundButton(bool outline)
    {
        this.outline=outline;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;Cursor=Cursors.Hand;
    }
    public static GraphicsPath Shape(Rectangle r,int radius)
    {
        int d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
        if(d<2){var p=new GraphicsPath();p.AddRectangle(r);return p;}
        return ModernSheetMenu.Round(r,radius);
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
        Graphics g=e.Graphics;g.Clear(Parent==null?BackColor:Parent.BackColor);
        if(Width<3||Height<3||Quiet)return;
        g.SmoothingMode=SmoothingMode.AntiAlias;float dpi=ShporaDesign.Dpi(g);
        Color fg=Enabled?ForeColor:ModernSheetMenu.Blend(BackColor,ForeColor,40);
        bool active=Enabled&&(hovered||pressed||(Focused&&ShowFocusCues));
        Color fill=Swatch?BackColor:ModernSheetMenu.Blend(BackColor,ForeColor,Selected?18:active?(pressed?15:9):0);
        Rectangle r=new Rectangle(1,1,Width-2,Height-2);
        using(GraphicsPath path=Shape(r,Math.Max(3,(int)Math.Round(8*dpi))))
        using(Brush b=new SolidBrush(fill))
        {
            g.FillPath(b,path);
            if(outline||(Swatch&&(Selected||active)))
            {
                Color stroke=Swatch&&ShporaDesign.Contrast(BackColor,fg)<3? (ShporaDesign.Contrast(BackColor,Color.White)>ShporaDesign.Contrast(BackColor,Color.Black)?Color.White:Color.Black):fg;
                using(Pen pen=new Pen(Swatch?stroke:ModernSheetMenu.Blend(BackColor,stroke,40),Swatch&&Selected?Math.Max(2,2*dpi):Math.Max(1,dpi)))g.DrawPath(pen,path);
            }
        }
        Rectangle textBox=new Rectangle(3,0,Math.Max(1,Width-6),Height);
        if(GlyphId!=null)
        {
            int side=Math.Min(Width,Math.Max(22,(int)Math.Round(24*dpi)));
            Rectangle glyphBox=String.IsNullOrEmpty(Text)?ClientRectangle:new Rectangle(GlyphTrailing?Width-side-2:2,0,side,Height);
            ShporaDesign.Draw(g,GlyphId,ShporaDesign.Centered(glyphBox,24*dpi),fg);
            if(!String.IsNullOrEmpty(Text)){if(!GlyphTrailing)textBox.X+=side;textBox.Width=Math.Max(1,textBox.Width-side);}
        }
        if(!String.IsNullOrEmpty(Text))
        {
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix;
            flags|=TextAlign==ContentAlignment.MiddleLeft?TextFormatFlags.Left:TextAlign==ContentAlignment.MiddleRight?TextFormatFlags.Right:TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(g,Text,Font,textBox,fg,flags);
        }
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(2,2,Math.Max(1,Width-4),Math.Max(1,Height-4)));
    }
}

public sealed class PickerPane : Panel
{
    readonly SheetData data;
    readonly Action pick;
    readonly Func<bool> save;
    readonly PickerRoundButton swatch = new PickerRoundButton(false){Swatch=true};
    readonly PickerRoundButton hex = new PickerRoundButton(false){GlyphId="copy",GlyphTrailing=true},
        rgb = new PickerRoundButton(false){GlyphId="copy",GlyphTrailing=true}, cmyk = new PickerRoundButton(false){GlyphId="copy",GlyphTrailing=true};
    readonly PickerRoundButton clear = new PickerRoundButton(false){GlyphId="delete"};
    readonly List<Button> samples = new List<Button>();
    readonly ToolTip hint = new ToolTip();

    public PickerPane(SheetData sheet, Action pick, Func<bool> save)
    {
        data = sheet; this.pick = pick; this.save = save;
        if (data.PickerHistory == null) data.PickerHistory = new List<int>();
        if (data.PickerHistory.Count > 20) data.PickerHistory.RemoveRange(20, data.PickerHistory.Count - 20);
        Configure(swatch, "Взять пробу", delegate { this.pick(); });
        Configure(hex, "Копировать HEX", delegate { Copy(HexCode(Color.FromArgb(data.PickedColor)), hex); });
        Configure(rgb, "Копировать RGB", delegate { Copy(RgbCode(Color.FromArgb(data.PickedColor)), rgb); });
        Configure(cmyk, "Копировать CMYK", delegate { Copy(CmykCode(Color.FromArgb(data.PickedColor)), cmyk); });
        Configure(clear, "Очистить историю", delegate
        {
            data.PickerHistory.Clear(); RefreshColor(); this.save();
        });
        swatch.Text = "";
        swatch.FlatAppearance.BorderSize = 1;
        for (int i = 0; i < 20; i++)
        {
            Button button = new PickerRoundButton(false){Swatch=true};
            int index = i;
            Configure(button, "Проба " + (i + 1), delegate
            {
                if (index >= data.PickerHistory.Count) return;
                data.PickedColor = data.PickerHistory[index]; RefreshColor(); this.save();
            });
            button.FlatAppearance.BorderSize = 1;
            samples.Add(button);
        }
        Resize += delegate { Arrange(); };
        Disposed += delegate { hint.Dispose(); };
        RefreshColor();
    }

    void Configure(Button b, string title, Action action)
    {
        b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0;
        b.UseVisualStyleBackColor = false; b.Cursor = Cursors.Hand;
        b.TabStop = true; b.AccessibleName = title; b.TextAlign = ContentAlignment.MiddleLeft;
        b.Click += delegate { action(); };
        hint.SetToolTip(b, title); Controls.Add(b);
    }

    void Copy(string value, Control target)
    {
        try { Clipboard.SetText(value); hint.Show("Скопировано", target, 0, target.Height, 800); }
        catch { hint.Show("Буфер обмена занят", target, 0, target.Height, 800); }
    }

    public IntPtr SwatchHandle { get { return swatch.Handle; } }
    public static string HexCode(Color color)
    {
        return String.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
    }
    public static string RgbCode(Color c)
    {
        return String.Format(CultureInfo.InvariantCulture, "{0}, {1}, {2}", c.R, c.G, c.B);
    }
    public static string CmykCode(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double k = 1 - Math.Max(r, Math.Max(g, b));
        if (k >= 1) return "0, 0, 0, 100";
        return String.Format(CultureInfo.InvariantCulture, "{0:F0}, {1:F0}, {2:F0}, {3:F0}",
            100 * (1-r-k)/(1-k), 100 * (1-g-k)/(1-k), 100 * (1-b-k)/(1-k), 100 * k);
    }
    int RowHeight { get { return Math.Max(23, TextRenderer.MeasureText("M", hex.Font).Height + 4); } }
    public static int HistoryColumns(int contentWidth, int chip)
    {
        return Math.Max(1, (contentWidth-2)/(chip+2));
    }

    public static int HistoryRows(int count, int contentWidth, int chip)
    {
        int columns = HistoryColumns(contentWidth, chip);
        return (Math.Max(0,count)+columns-1)/columns;
    }

    public Size MinimumLeafSize
    {
        get
        {
            int row = RowHeight, chip = row + 2, side = 3 * row;
            int text = Math.Max(TextRenderer.MeasureText(hex.Text,hex.Font).Width,
                Math.Max(TextRenderer.MeasureText(rgb.Text,rgb.Font).Width,TextRenderer.MeasureText(cmyk.Text,cmyk.Font).Width));
            int minWidth = Math.Max(180,side+12+text+49);
            int contentWidth = Math.Max(minWidth-18,ClientSize.Width)-row-5;
            int rows=HistoryRows(data.PickerHistory.Count,contentWidth,chip);
            int historyHeight=rows==0?0:10+rows*chip+(rows-1)*2;
            return new Size(minWidth,3*row+4+historyHeight+33);
        }
    }

    void Arrange()
    {
        int row = RowHeight;
        int side = row * 3;
        swatch.Bounds = new Rectangle(2, 1, side, side);
        int x = side + 12, w = Math.Max(5, ClientSize.Width - x);
        hex.Bounds = new Rectangle(x, 1, w, row);
        rgb.Bounds = new Rectangle(x, row+1, w, row);
        cmyk.Bounds = new Rectangle(x, row*2+1, w, row);
        int start=side+11;
        clear.Bounds=new Rectangle(Math.Max(2,ClientSize.Width-row-2),start,row,row+2);
        int chip=row+2, gap=2;
        int columns=HistoryColumns(ClientSize.Width-row-5,chip);
        for(int i=0;i<samples.Count;i++)
            samples[i].Bounds=new Rectangle(2+i%columns*(chip+gap),start+i/columns*(chip+gap),chip,chip);
        Form owner=FindForm();
        if(owner!=null)
        {
            Size min=MinimumLeafSize;
            if(owner.MinimumSize!=min) owner.MinimumSize=min;
        }
    }

    public void ApplyStyle(Color paper, Color ink, Font font)
    {
        BackColor = paper; ForeColor = ink;
        foreach (Control c in Controls)
        {
            Button btn = (Button)c; btn.BackColor = paper; btn.ForeColor = ink; btn.Font = font;
            btn.FlatAppearance.MouseOverBackColor = paper; btn.FlatAppearance.MouseDownBackColor = paper;
            btn.FlatAppearance.BorderColor = ink;
        }
        RefreshColor(); Arrange();
    }
    void SetSwatch(Button b, Color c)
    {
        b.BackColor = c; b.FlatAppearance.MouseOverBackColor = c; b.FlatAppearance.MouseDownBackColor = c;
    }
    public void RefreshColor()
    {
        Color color = Color.FromArgb(data.PickedColor);
        SetSwatch(swatch, color);
        hex.Text = HexCode(color);
        rgb.Text = "RGB " + RgbCode(color).Replace(", ", ".");
        cmyk.Text = "CMYK " + CmykCode(color).Replace(", ", ".");
        for (int i = 0; i < samples.Count; i++)
        {
            bool exists = i < data.PickerHistory.Count;
            samples[i].Enabled = exists;
            samples[i].Visible = exists;
            Color c = exists ? Color.FromArgb(data.PickerHistory[i]) : BackColor;
            SetSwatch(samples[i], c);
            ((PickerRoundButton)samples[i]).Selected=exists&&c.ToArgb()==data.PickedColor;
            samples[i].Invalidate();
            hint.SetToolTip(samples[i], exists ? HexCode(c) : "Нет пробы");
        }
        clear.Visible=clear.Enabled=data.PickerHistory.Count>0;
        Arrange(); Invalidate();
    }
}

sealed class ScreenPicker : Form
{
    readonly Bitmap image;
    readonly Rectangle swatch;
    readonly Rectangle screenArea;
    readonly Rectangle ownerArea;
    Point pixel;
    bool hasPixel;
    Color selected;
    [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out NativeRect rect);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    static Rectangle WindowRect(IntPtr handle)
    {
        NativeRect r;
        return GetWindowRect(handle, out r) ? Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom) : Rectangle.Empty;
    }

    public static bool TryPick(PickerPane pane, out Color result)
    {
        result = Color.Empty;
        IntPtr previous = IntPtr.Zero;
        try
        {
            try { previous = SetThreadDpiAwarenessContext(new IntPtr(-4)); }
            catch (EntryPointNotFoundException) { }
            Rectangle area = new Rectangle(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
            if (area.Width <= 0 || area.Height <= 0 || (long)area.Width * area.Height > 100000000)
                throw new InvalidOperationException("Слишком большая область экрана.");
            Rectangle preview = WindowRect(pane.SwatchHandle), owner = WindowRect(pane.FindForm().Handle);
            preview.Offset(-area.X,-area.Y); owner.Offset(-area.X,-area.Y);
            using (Bitmap capture = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(capture))
                    g.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);
                using (ScreenPicker overlay = new ScreenPicker(area, capture, preview, owner))
                {
                    if (overlay.ShowDialog() != DialogResult.OK) return false;
                    result = overlay.selected;
                    return true;
                }
            }
        }
        finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }

    ScreenPicker(Rectangle area, Bitmap capture, Rectangle preview, Rectangle owner)
    {
        image = capture; swatch = preview; screenArea = area; ownerArea = owner;
        Text = "Picker — нажмите на цвет; Esc для отмены";
        AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual; ShowInTaskbar = false; TopMost = true;
        KeyPreview = true; DoubleBuffered = true; Cursor = Cursors.Cross; Bounds = area;
        KeyDown += delegate(object sender, KeyEventArgs e)
        { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };
        Shown += delegate { Track(PointToClient(Cursor.Position)); };
        MouseMove += delegate(object sender, MouseEventArgs e) { Track(e.Location); };
        MouseDown += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; Close(); return; }
            if (e.Button != MouseButtons.Left) return;
            Point p = ToPixel(e.Location);
            if (ownerArea.Contains(p)) return;
            selected = image.GetPixel(p.X, p.Y);
            DialogResult = DialogResult.OK; Close();
        };
    }

    Point ToPixel(Point p)
    {
        return new Point(
            Math.Max(0, Math.Min(image.Width - 1, (int)((long)p.X * image.Width / Math.Max(1, ClientSize.Width)))),
            Math.Max(0, Math.Min(image.Height - 1, (int)((long)p.Y * image.Height / Math.Max(1, ClientSize.Height)))));
    }
    Rectangle DisplayRect(Rectangle r)
    {
        return new Rectangle(r.X * ClientSize.Width / image.Width, r.Y * ClientSize.Height / image.Height,
            Math.Max(1,r.Width * ClientSize.Width/image.Width), Math.Max(1,r.Height*ClientSize.Height/image.Height));
    }
    Rectangle Lens(Point p)
    {
        Point screen = new Point(screenArea.X + p.X, screenArea.Y + p.Y);
        Rectangle monitor = Screen.FromPoint(screen).Bounds;
        monitor.Offset(-screenArea.X,-screenArea.Y);
        Rectangle available = DisplayRect(monitor);
        Rectangle point = DisplayRect(new Rectangle(p.X,p.Y,1,1));
        const int size = 120, height = 120;
        int x = point.X + 24, y = point.Y + 24;
        if (x + size > available.Right) x = point.X - size - 24;
        if (y + height > available.Bottom) y = point.Y - height - 24;
        x = Math.Max(available.Left, Math.Min(x, available.Right-size));
        y = Math.Max(available.Top, Math.Min(y, available.Bottom-height));
        Rectangle r = new Rectangle(x,y,size,height);
        if (r.IntersectsWith(DisplayRect(ownerArea)))
        {
            Rectangle alternate = new Rectangle(point.X-size-24,y,size,height);
            if (available.Contains(alternate) && !alternate.IntersectsWith(DisplayRect(ownerArea))) r=alternate;
        }
        return r;
    }
    void Track(Point mouse)
    {
        Point next = ToPixel(mouse);
        if (hasPixel && next == pixel) return;
        if (hasPixel) Invalidate(Lens(pixel));
        pixel = next; hasPixel = !ownerArea.Contains(pixel);
        Invalidate(DisplayRect(swatch));
        if (hasPixel) Invalidate(Lens(pixel));
    }
    protected override void OnPaintBackground(PaintEventArgs e) {}
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        if (image.Width == ClientSize.Width && image.Height == ClientSize.Height) g.DrawImageUnscaled(image, 0, 0);
        else { g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(image, ClientRectangle); }
        if (!hasPixel) return;
        Color current = image.GetPixel(pixel.X,pixel.Y);
        Rectangle preview = DisplayRect(swatch); preview.Inflate(-2,-2);
        if (preview.Width > 0 && preview.Height > 0)
        {
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = PickerRoundButton.Shape(preview, Math.Max(4,Math.Min(10,preview.Height/7))))
            using (SolidBrush fill = new SolidBrush(current)) g.FillPath(fill,path);
            g.Restore(state);
        }
        Rectangle lens = Lens(pixel);
        Rectangle circle = new Rectangle(lens.X+1,lens.Y+1,lens.Width-2,lens.Height-2);
        GraphicsState saved = g.Save();
        using(GraphicsPath clip = new GraphicsPath())
        {
            clip.AddEllipse(circle);
            g.SetClip(clip,CombineMode.Intersect);
            int sx=lens.X+5, sy=lens.Y+5;
            g.FillEllipse(Brushes.Black,circle);
            using (SolidBrush fill = new SolidBrush(Color.Black))
            {
                for(int y=0;y<11;y++) for(int x=0;x<11;x++)
                {
                    int px=pixel.X+x-5, py=pixel.Y+y-5;
                    fill.Color = px>=0 && py>=0 && px<image.Width && py<image.Height ? image.GetPixel(px,py) : current;
                    // Extend the edge pixels to cover the circular clip completely.
                    int dx=sx+x*10, dy=sy+y*10, w=10, h=10;
                    if(x==0){dx-=5;w+=5;} if(x==10)w+=5;
                    if(y==0){dy-=5;h+=5;} if(y==10)h+=5;
                    g.FillRectangle(fill,dx,dy,w,h);
                }
            }
            g.DrawRectangle(Pens.Black,sx+49,sy+49,12,12);
            using(Pen border=new Pen(Color.White,2)) g.DrawRectangle(border,sx+50,sy+50,10,10);
        }
        g.Restore(saved);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(Pen rim=new Pen(Color.Black,2)) g.DrawEllipse(rim,circle);
    }
}

static class DoomBundle
{
    const string EngineResource="Shpora.Doom.Engine.zip", DataResource="Shpora.Doom.Data.zip",
        SourceResource="Shpora.Doom.Source.zip", NoticeResource="Shpora.Doom.Notices.txt";
    const string BundleName="chocolate-3.1.1-freedoom-0.13.0";

    static Stream OpenResource(string name)
    {
        Stream stream=typeof(DoomBundle).Assembly.GetManifestResourceStream(name);
        if(stream==null) throw new IOException("Не найден компонент игрового комплекта: "+name);
        return stream;
    }
    static bool HasEntry(string archive,string filename)
    {
        using(Stream stream=OpenResource(archive))
        using(System.IO.Compression.ZipArchive zip=new System.IO.Compression.ZipArchive(stream,System.IO.Compression.ZipArchiveMode.Read))
            foreach(System.IO.Compression.ZipArchiveEntry e in zip.Entries)
                if(String.Equals(e.Name,filename,StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    public static bool VerifyResources()
    {
        try
        {
            using(Stream src=OpenResource(SourceResource))
            using(Stream notices=OpenResource(NoticeResource))
                if(src.Length==0 || notices.Length==0) return false;
            return HasEntry(EngineResource,"chocolate-doom.exe") && HasEntry(DataResource,"freedoom2.wad");
        }
        catch {return false;}
    }
    static void CopyResource(string name,string destination)
    {
        using(Stream input=OpenResource(name))
        using(FileStream output=File.Create(destination)) input.CopyTo(output);
    }
    static void Extract(string name,string target)
    {
        Directory.CreateDirectory(target);
        string root=Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        using(Stream stream=OpenResource(name))
        using(System.IO.Compression.ZipArchive zip=new System.IO.Compression.ZipArchive(stream,System.IO.Compression.ZipArchiveMode.Read))
        {
            long expanded=0;
            foreach(System.IO.Compression.ZipArchiveEntry entry in zip.Entries)
            {
                expanded+=entry.Length;
                if(expanded>500000000L) throw new InvalidDataException("Слишком большой игровой архив.");
                string path=Path.GetFullPath(Path.Combine(root,entry.FullName.Replace('/',Path.DirectorySeparatorChar)));
                if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Недопустимый путь игрового архива.");
                if(String.IsNullOrEmpty(entry.Name)){Directory.CreateDirectory(path);continue;}
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(Stream input=entry.Open())
                using(FileStream output=new FileStream(path,FileMode.CreateNew,FileAccess.Write)) input.CopyTo(output);
            }
        }
    }
    static string Find(string root,string name)
    {
        if(!Directory.Exists(root)) return null;
        string[] files=Directory.GetFiles(root,name,SearchOption.AllDirectories);
        return files.Length==1?files[0]:null;
    }
    static string[] Paths(string dir)
    {
        string exe=Find(Path.Combine(dir,"engine"),"chocolate-doom.exe");
        string wad=Find(Path.Combine(dir,"data"),"freedoom2.wad");
        if(exe==null||wad==null||!File.Exists(Path.Combine(dir,"chocolate-doom-source.zip"))||
            !File.Exists(Path.Combine(dir,"THIRD-PARTY-NOTICES.txt"))) return null;
        return new string[]{exe,wad,dir};
    }
    public static string[] Ensure()
    {
        string root=Path.Combine(Program.ProfileFolder,"games");
        Directory.CreateDirectory(root);
        string dir=Path.Combine(root,BundleName);
        string[] existing=Paths(dir);
        if(existing!=null) return existing;
        string staging=Path.Combine(root,BundleName+"-staging-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        // Keep upstream binaries, notices, and corresponding engine source available together.
        Extract(EngineResource,Path.Combine(staging,"engine"));
        Extract(DataResource,Path.Combine(staging,"data"));
        CopyResource(SourceResource,Path.Combine(staging,"chocolate-doom-source.zip"));
        CopyResource(NoticeResource,Path.Combine(staging,"THIRD-PARTY-NOTICES.txt"));
        if(Paths(staging)==null) throw new IOException("Неполный игровой комплект.");
        if(Directory.Exists(dir)) dir=Path.Combine(root,BundleName+"-repair-"+Guid.NewGuid().ToString("N"));
        Directory.Move(staging,dir);
        return Paths(dir);
    }
}

sealed class ChecklistMark : CheckBox
{
    bool hovered;
    public ChecklistMark()
    {
        AutoSize=false; AccessibleName="Выполнено"; Cursor=Cursors.Hand;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        CheckedChanged+=delegate{Invalidate();};
    }
    protected override void OnMouseEnter(EventArgs e){hovered=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){hovered=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
        if(Enabled&&hovered&&Width>3&&Height>3)using(GraphicsPath path=PickerRoundButton.Shape(new Rectangle(1,1,Width-2,Height-2),6))using(Brush b=new SolidBrush(ModernSheetMenu.Blend(BackColor,ForeColor,9)))g.FillPath(b,path);
        ShporaDesign.Draw(g,Checked?"checked":"unchecked",ShporaDesign.Centered(ClientRectangle,24*ShporaDesign.Dpi(g)),ForeColor);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
}

sealed class ChecklistAction : PickerRoundButton
{
    public ChecklistAction(int kind,string label):base(false)
    {
        GlyphId=kind==0?"close":kind==1?"up":"down";AccessibleName=label;
    }
}

public sealed class ChecklistPane : Panel
{
    readonly SheetData data;
    readonly Action changed, titleChanged;
    readonly TextBox title=new TextBox();
    readonly Label count=new Label();
    readonly PickerRoundButton add=new PickerRoundButton(false){GlyphId="add",AccessibleName="Добавить задачу"};
    readonly FlowLayoutPanel list=new FlowLayoutPanel();
    readonly List<Row> rows=new List<Row>();
    readonly ToolTip hint=new ToolTip();
    Color ink,paper;
    bool layingOut;

    public ChecklistPane(SheetData d,Action save,Action rename)
    {
        data=d;changed=save;titleChanged=rename;
        if(data.ChecklistTasks==null)data.ChecklistTasks=new List<ChecklistTask>();
        data.ChecklistTasks.RemoveAll(delegate(ChecklistTask t){return t==null;});
        if(data.ChecklistTasks.Count==0)data.ChecklistTasks.Add(new ChecklistTask());
        title.BorderStyle=BorderStyle.None;title.AccessibleName="Название чек-листа";
        title.Text=data.ChecklistTitle??"Чек-лист";
        title.TextChanged+=delegate{data.ChecklistTitle=title.Text;changed();titleChanged();};
        title.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;FocusInput();}};
        count.TextAlign=ContentAlignment.MiddleRight;
        list.FlowDirection=FlowDirection.TopDown;list.WrapContents=false;list.AutoScroll=true;
        list.Padding=new Padding(0);list.Margin=new Padding(0);
        Controls.AddRange(new Control[]{title,count,add,list});
        add.Click+=delegate{AddTask(data.ChecklistTasks.Count);};hint.SetToolTip(add,"Добавить задачу");
        hint.SetToolTip(title,"Название списка");
        Resize+=delegate{Arrange();};
        list.ClientSizeChanged+=delegate{LayoutRows();};
        Disposed+=delegate{hint.Dispose();};
        paper=BackColor;ink=ForeColor;RebuildRows();Arrange();
    }
    int H{get{return Math.Max(25,TextRenderer.MeasureText("M",Font).Height+8);}}
    public Size MinimumLeafSize
    {
        get{return new Size(Math.Max(245,H*4+130),Math.Max(130,H*3+45));}
    }
    Color MutedInk
    {
        get{return Color.FromArgb((ink.R*2+paper.R)/3,(ink.G*2+paper.G)/3,(ink.B*2+paper.B)/3);}
    }
    public void ApplyStyle(Color background,Color foreground,Font font)
    {
        paper=background;ink=foreground;BackColor=paper;ForeColor=ink;Font=font;
        foreach(Control c in Controls){c.BackColor=paper;c.ForeColor=ink;c.Font=font;}
        count.ForeColor=MutedInk;
        foreach(Row row in rows)row.ApplyStyle();
        Arrange();
    }
    void Arrange()
    {
        int h=H,w=Math.Max(1,ClientSize.Width-8);
        int cw=Math.Min(w/3,Math.Max(46,TextRenderer.MeasureText(count.Text,Font).Width+4));
        int action=Math.Max(24,h);
        title.Bounds=new Rectangle(4,4+Math.Max(0,(h-title.PreferredHeight)/2),Math.Max(1,w-cw-action-10),title.PreferredHeight);
        count.Bounds=new Rectangle(4+w-cw-action-3,4,cw,h);
        add.Bounds=new Rectangle(4+w-action,4,action,h);
        list.Bounds=new Rectangle(4,h+13,w,Math.Max(1,ClientSize.Height-h-18));
        LayoutRows();
    }
    void LayoutRows()
    {
        if(layingOut||list.IsDisposed)return;layingOut=true;
        list.SuspendLayout();
        try
        {
            int width=Math.Max(30,list.Width-2), height=0;
            foreach(Row row in rows){row.Measure(width);height+=row.Height+row.Margin.Vertical;}
            if(height>list.Height)
            {
                width=Math.Max(30,list.Width-SystemInformation.VerticalScrollBarWidth-2);
                foreach(Row row in rows)row.Measure(width);
            }
        }
        finally{list.ResumeLayout(true);layingOut=false;}
    }
    void RefreshCount()
    {
        int done=0;foreach(ChecklistTask task in data.ChecklistTasks)if(task.Done)done++;
        count.Text=done.ToString()+"/"+data.ChecklistTasks.Count.ToString();RefreshActions();Arrange();
    }
    void RefreshActions()
    {
        for(int i=0;i<rows.Count;i++)rows[i].SetActions(i>0,i<rows.Count-1);
    }
    void RefreshRowActionsSoon(bool preferFocus)
    {
        if(!IsHandleCreated||IsDisposed||Disposing)return;
        try{BeginInvoke((MethodInvoker)delegate{
            if(IsDisposed||Disposing)return;
            Row current=null;
            if(preferFocus)foreach(Row row in rows)if(row.ContainsFocus){current=row;break;}
            if(current==null&&list.ClientRectangle.Contains(list.PointToClient(Cursor.Position)))
                foreach(Row row in rows)if(row.Visible&&row.ClientRectangle.Contains(row.PointToClient(Cursor.Position))){current=row;break;}
            if(current==null)foreach(Row row in rows)if(row.ContainsFocus){current=row;break;}
            foreach(Row row in rows)row.SetActionVisibility(row==current);
        });}
        catch(InvalidOperationException){}
    }
    public void FocusInput()
    {
        if(rows.Count>0)rows[0].FocusText();
    }
    void RebuildRows()
    {
        list.SuspendLayout();
        foreach(Row row in rows){list.Controls.Remove(row);row.Dispose();}
        rows.Clear();
        foreach(ChecklistTask t in data.ChecklistTasks){Row row=new Row(this,t);rows.Add(row);list.Controls.Add(row);}
        list.ResumeLayout(true);RefreshCount();
    }
    void AddTask(int index)
    {
        index=Math.Max(0,Math.Min(index,data.ChecklistTasks.Count));
        ChecklistTask task=new ChecklistTask();data.ChecklistTasks.Insert(index,task);
        Row row=new Row(this,task);rows.Insert(index,row);list.Controls.Add(row);list.Controls.SetChildIndex(row,index);
        RefreshCount();changed();list.ScrollControlIntoView(row);row.FocusText();
    }
    void MoveTask(ChecklistTask task,int delta)
    {
        int old=data.ChecklistTasks.IndexOf(task);
        if(!data.MoveChecklistTask(task,delta))return;
        int index=old+delta;Row row=rows[old];
        rows.RemoveAt(old);rows.Insert(index,row);list.Controls.SetChildIndex(row,index);
        RefreshActions();LayoutRows();changed();list.ScrollControlIntoView(row);row.FocusText();
    }
    void RemoveTask(ChecklistTask task)
    {
        int index=data.ChecklistTasks.IndexOf(task);if(index<0)return;
        data.ChecklistTasks.RemoveAt(index);Row row=rows[index];
        rows.RemoveAt(index);list.Controls.Remove(row);row.Dispose();
        if(rows.Count==0){AddTask(0);return;}
        RefreshCount();changed();rows[Math.Min(index,rows.Count-1)].FocusText();
    }
    internal static bool VerifyLayout(SheetData sample)
    {
        using(ChecklistPane pane=new ChecklistPane(sample,delegate{},delegate{}))
        {
            pane.Size=new Size(300,220);
            if(pane.rows.Count!=2||pane.count.Text!="1/2"||
               pane.list.Bottom>pane.ClientSize.Height||pane.list.Top<=pane.count.Bottom||
               pane.title.Right>pane.count.Left||pane.count.Right>pane.add.Left||pane.add.GlyphId!="add")return false;
            if(!pane.CopyContent().Contains("☑ Макет")||!pane.CopyContent().Contains("☐ Печать"))return false;
            if(pane.rows[0].CanMoveUp||!pane.rows[0].CanMoveDown||pane.rows[1].CanMoveDown||!pane.rows[0].ActionsQuiet||!pane.rows[1].ActionsQuiet)return false;
        }
        using(ChecklistPane empty=new ChecklistPane(new SheetData(),delegate{},delegate{}))
        {
            empty.Size=new Size(300,220);
            if(empty.rows.Count!=1||empty.count.Text!="0/1")return false;
            empty.add.PerformClick();if(empty.rows.Count!=2||empty.count.Text!="0/2")return false;
            empty.RemoveTask(empty.data.ChecklistTasks[1]);empty.RemoveTask(empty.data.ChecklistTasks[0]);
            return empty.rows.Count==1&&empty.data.ChecklistTasks.Count==1&&empty.count.Text=="0/1";
        }
    }
    public string CopyContent()
    {
        System.Text.StringBuilder result=new System.Text.StringBuilder();
        if(!String.IsNullOrWhiteSpace(data.ChecklistTitle))result.AppendLine(data.ChecklistTitle);
        foreach(ChecklistTask task in data.ChecklistTasks)result.AppendLine((task.Done?"☑ ":"☐ ")+(task.Text??""));
        return result.ToString().TrimEnd();
    }
    sealed class Row : Panel
    {
        readonly ChecklistPane owner;
        readonly ChecklistTask task;
        readonly ChecklistMark mark=new ChecklistMark();
        readonly TextBox input=new TextBox();
        readonly ChecklistAction remove=new ChecklistAction(0,"Удалить задачу"),
            up=new ChecklistAction(1,"Переместить выше"),down=new ChecklistAction(2,"Переместить ниже");
        public Row(ChecklistPane pane,ChecklistTask item)
        {
            owner=pane;task=item;Margin=new Padding(0,0,0,5);
            mark.Checked=task.Done;input.Text=task.Text??"";
            input.Multiline=true;input.WordWrap=true;input.BorderStyle=BorderStyle.None;
            input.ScrollBars=ScrollBars.None;input.AccessibleName="Текст задачи";
            Controls.AddRange(new Control[]{mark,input,remove,up,down});
            owner.hint.SetToolTip(remove,"Удалить задачу");
            owner.hint.SetToolTip(up,"Переместить выше");
            owner.hint.SetToolTip(down,"Переместить ниже");
            remove.Click+=delegate{owner.RemoveTask(task);};
            up.Click+=delegate{owner.MoveTask(task,-1);};down.Click+=delegate{owner.MoveTask(task,1);};
            mark.CheckedChanged+=delegate{task.Done=mark.Checked;ApplyStyle();owner.RefreshCount();owner.changed();};
            input.TextChanged+=delegate{task.Text=input.Text;owner.LayoutRows();owner.changed();};
            input.KeyDown+=delegate(object sender,KeyEventArgs e)
            {
                if(e.KeyCode==Keys.Enter&&!e.Shift){e.SuppressKeyPress=true;owner.AddTask(owner.data.ChecklistTasks.IndexOf(task)+1);}
                else if(e.Alt&&(e.KeyCode==Keys.Up||e.KeyCode==Keys.Down)){e.SuppressKeyPress=true;owner.MoveTask(task,e.KeyCode==Keys.Up?-1:1);}
            };
            foreach(Control c in new Control[]{this,mark,input,remove,up,down})
            {
                c.MouseEnter+=delegate{owner.RefreshRowActionsSoon(false);};c.MouseLeave+=delegate{owner.RefreshRowActionsSoon(false);};
                c.GotFocus+=delegate{owner.RefreshRowActionsSoon(true);};c.LostFocus+=delegate{owner.RefreshRowActionsSoon(true);};
            }
            ApplyStyle();SetActionVisibility(false);
        }
        internal void SetActionVisibility(bool active)
        {
            foreach(ChecklistAction button in new[]{remove,up,down}){button.Quiet=!active;button.Invalidate();}
        }
        internal bool ActionsQuiet{get{return remove.Quiet&&up.Quiet&&down.Quiet;}}
        public bool CanMoveUp { get { return up.Enabled; } }
        public bool CanMoveDown { get { return down.Enabled; } }
        public void SetActions(bool canUp,bool canDown){up.Enabled=canUp;down.Enabled=canDown;}
        public void FocusText(){input.Focus();input.SelectionStart=input.TextLength;}
        public void ApplyStyle()
        {
            BackColor=owner.paper;ForeColor=owner.ink;Font=owner.Font;
            foreach(Control c in Controls){c.BackColor=owner.paper;c.ForeColor=owner.ink;c.Font=owner.Font;}
            input.ForeColor=task.Done?owner.MutedInk:owner.ink;
            mark.Invalidate();
        }
        public void Measure(int width)
        {
            int h=owner.H,c=Math.Max(22,h-2),icon=Math.Max(17,h*3/4);
            int right=3*icon+4, tw=Math.Max(10,width-c-8-right);
            int measured=TextRenderer.MeasureText(String.IsNullOrEmpty(input.Text)?"M":input.Text,input.Font,new Size(tw,100000),
                TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPadding).Height+5;
            int textTop=Math.Max(1,(h-input.Font.Height)/2);
            Size=new Size(width,Math.Max(h,measured+textTop+1));
            mark.Bounds=new Rectangle(0,0,c,c);
            input.Bounds=new Rectangle(c+5,textTop,tw,Math.Max(h-textTop,measured));
            int x=width-3*icon;
            remove.Bounds=new Rectangle(x,0,icon,h);
            up.Bounds=new Rectangle(x+icon,0,icon,h);
            down.Bounds=new Rectangle(x+2*icon,0,icon,h);
        }
    }
}

public sealed class DoomPane : Panel
{
    readonly SheetData data;
    readonly Func<bool> save;
    readonly Label title=new Label(), engineLabel=new Label(), wadLabel=new Label(), status=new Label();
    readonly TextBox engine=new TextBox(), wad=new TextBox();
    readonly PickerRoundButton browseEngine=new PickerRoundButton(false){GlyphId="folder"}, browseWad=new PickerRoundButton(false){GlyphId="folder"},
        play=new PickerRoundButton(true), defaultGame=new PickerRoundButton(true);
    readonly Panel host=new Panel();
    readonly ToolTip hint=new ToolTip();
    readonly System.Windows.Forms.Timer poll=new System.Windows.Forms.Timer();
    Process game;
    IntPtr gameWindow=IntPtr.Zero;
    int originalStyle, originalExStyle, polls;
    Size idleSize, autoGameSize;
    bool preparing, configuring, attached;

    const int GWL_STYLE=-16,GWL_EXSTYLE=-20;
    const int WS_CHILD=0x40000000,WS_VISIBLE=0x10000000;
    const int WS_POPUP=unchecked((int)0x80000000),WS_CAPTION=0x00C00000,WS_THICKFRAME=0x00040000;
    const int WS_SYSMENU=0x00080000,WS_MINIMIZEBOX=0x00020000,WS_MAXIMIZEBOX=0x00010000,WS_EX_APPWINDOW=0x00040000;
    const uint SWP_FRAMECHANGED=0x0020,SWP_NOACTIVATE=0x0010,SWP_SHOWWINDOW=0x0040;
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child,IntPtr parent);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window,int index,int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,uint msg,IntPtr wparam,IntPtr lparam);

    public DoomPane(SheetData sheet,Func<bool> persist)
    {
        data=sheet;save=persist;
        title.Text="DOOM / Freedoom"; title.AutoEllipsis=true;
        engineLabel.Text="Движок (.exe)";wadLabel.Text="Игровой файл (.wad)";
        engine.ReadOnly=wad.ReadOnly=true;
        engine.BorderStyle=wad.BorderStyle=BorderStyle.FixedSingle;
        browseEngine.AccessibleName="Выбрать движок";browseWad.AccessibleName="Выбрать игровой файл";
        hint.SetToolTip(browseEngine,browseEngine.AccessibleName);hint.SetToolTip(browseWad,browseWad.AccessibleName);play.Text="Играть";
        defaultGame.Text="Встроенная игра";
        foreach(Button button in new Button[]{browseEngine,browseWad,play,defaultGame})
        {
            button.FlatStyle=FlatStyle.Flat;button.UseVisualStyleBackColor=false;button.Cursor=Cursors.Hand;
        }
        status.AutoEllipsis=true;
        host.BackColor=Color.Black;host.Visible=false;host.TabStop=true;
        Controls.AddRange(new Control[]{host,title,engineLabel,wadLabel,engine,wad,browseEngine,browseWad,play,defaultGame,status});
        browseEngine.Click+=delegate{Choose(true);};
        browseWad.Click+=delegate{Choose(false);};
        defaultGame.Click+=delegate{data.DoomExecutable="";data.DoomWad="";save();RefreshUi();};
        play.Click+=delegate{Prepare(true);};
        Resize+=delegate{Arrange();};
        host.Resize+=delegate{UpdateViewportShape();FitGame();Invalidate();};
        poll.Interval=120;poll.Tick+=delegate{ObserveGame();};
        Disposed+=delegate
        {
            poll.Stop();poll.Dispose();hint.Dispose();
            BeforeSheetClose();
        };
        RefreshUi();status.Text="Готово к запуску";
    }

    int H{get{return Math.Max(24,TextRenderer.MeasureText("M",Font).Height+7);}}
    public Size MinimumLeafSize
    {
        get{return new Size(Math.Max(300,TextRenderer.MeasureText("Встроенная игра",Font).Width+50),
            configuring?H*10+80:game!=null?Math.Max(240,H*4+65):Math.Max(140,H*3+64));}
    }

    void RefreshUi()
    {
        bool running=game!=null;
        title.Visible=!running;status.Visible=!running;play.Visible=!running;
        bool settings=!running&&configuring&&!preparing;
        engineLabel.Visible=wadLabel.Visible=engine.Visible=wad.Visible=browseEngine.Visible=browseWad.Visible=defaultGame.Visible=settings;
        host.Visible=running;
        play.Enabled=!preparing;
        engine.Text=data.DoomExecutable??"";wad.Text=data.DoomWad??"";
        hint.SetToolTip(engine,engine.Text);hint.SetToolTip(wad,wad.Text);
        Arrange();
        Form owner=FindForm();
        if(owner!=null&&owner.MinimumSize!=MinimumLeafSize)owner.MinimumSize=MinimumLeafSize;
    }
    internal static bool VerifyLayout()
    {
        using(DoomPane pane=new DoomPane(new SheetData(),delegate{return true;}))
        {
            pane.Size=new Size(400,340);
            if(pane.play.Bottom>pane.ClientSize.Height||pane.browseEngine.GlyphId!="folder"||pane.browseWad.GlyphId!="folder")return false;
            pane.ToggleSettings();
            pane.Size=new Size(400,pane.MinimumLeafSize.Height);
            if(!pane.SettingsExpanded||pane.defaultGame.Bottom>=pane.ClientSize.Height)return false;
            pane.host.Size=new Size(200,150);
            pane.UpdateViewportShape();
            return pane.host.Region!=null&&!pane.host.Region.IsVisible(0,0)&&pane.host.Region.IsVisible(100,75);
        }
    }

    public bool IsRunning { get { return game!=null; } }
    public bool SettingsExpanded { get { return configuring; } }
    public void ShowLicenses(){Prepare(false);}
    public void ToggleSettings()
    {
        if(game!=null||preparing)return;
        configuring=!configuring;RefreshUi();
    }
    public void CloseGame() { RequestGameClose(); }

    int ViewportRadius { get { return Math.Max(6,Math.Min(12,H/3)); } }
    void UpdateViewportShape()
    {
        if(host.Width<2||host.Height<2)return;
        using(GraphicsPath path=PickerRoundButton.Shape(host.ClientRectangle,ViewportRadius))
            host.Region=new Region(path);
    }
    void Arrange()
    {
        int h=H, margin=4, w=Math.Max(20,ClientSize.Width-2*margin),btn=h+10;
        if(game!=null)
        {
            // Leave just the leaf header and a rounded, evenly inset game viewport.
            host.Bounds=new Rectangle(2,2,Math.Max(1,ClientSize.Width-4),Math.Max(1,ClientSize.Height-4));
            FitGame();Invalidate();return;
        }
        title.Bounds=new Rectangle(margin,margin,w,h);
        status.Bounds=new Rectangle(margin,margin+h+5,w,h);
        play.Bounds=new Rectangle(margin,margin+2*h+13,w,h+8);
        int y=margin+3*h+30;
        engineLabel.Bounds=new Rectangle(margin,y,w,h);
        engine.Bounds=new Rectangle(margin,y+h,Math.Max(5,w-btn-5),h);
        browseEngine.Bounds=new Rectangle(margin+w-btn,y+h,btn,h);
        wadLabel.Bounds=new Rectangle(margin,y+2*h+5,w,h);
        wad.Bounds=new Rectangle(margin,y+3*h+5,Math.Max(5,w-btn-5),h);
        browseWad.Bounds=new Rectangle(margin+w-btn,y+3*h+5,btn,h);
        defaultGame.Bounds=new Rectangle(margin,y+4*h+12,w,h);
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if(game==null||host.Width<2||host.Height<2)return;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        Rectangle r=host.Bounds;r.Inflate(1,1);
        using(GraphicsPath path=PickerRoundButton.Shape(r,ViewportRadius+1))
        using(Pen pen=new Pen(Color.FromArgb(110,ForeColor),1f))
            e.Graphics.DrawPath(pen,path);
    }
    public void ApplyStyle(Color paper,Color ink,Font font)
    {
        BackColor=paper;ForeColor=ink;Font=font;
        foreach(Control c in Controls)
        {
            if(c==host)continue;
            c.Font=font;c.BackColor=paper;c.ForeColor=ink;
            Button b=c as Button;if(b!=null)b.FlatAppearance.BorderColor=ink;
        }
        UpdateViewportShape();Arrange();
    }
    void Choose(bool executable)
    {
        using(OpenFileDialog dialog=new OpenFileDialog())
        {
            dialog.Title=executable?"Укажите установленный совместимый движок":"Укажите собственный IWAD";
            dialog.Filter=executable?"Приложение Windows (*.exe)|*.exe":"Игровой файл WAD (*.wad)|*.wad";
            dialog.CheckFileExists=true;dialog.Multiselect=false;
            string current=executable?data.DoomExecutable:data.DoomWad;
            if(!String.IsNullOrEmpty(current)&&File.Exists(current))dialog.FileName=current;
            if(dialog.ShowDialog(FindForm())!=DialogResult.OK)return;
            if(executable)data.DoomExecutable=dialog.FileName;else data.DoomWad=dialog.FileName;
            save();RefreshUi();
        }
    }
    internal static string BuildArguments(string wadPath)
    {
        if(String.IsNullOrWhiteSpace(wadPath)||wadPath.IndexOf('"')>=0||
            !String.Equals(Path.GetExtension(wadPath),".wad",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Укажите файл .wad.");
        return "-iwad \""+Path.GetFullPath(wadPath)+"\" -window -width 640 -height 480";
    }
    void Prepare(bool launch)
    {
        if(preparing||game!=null)return;
        if(launch&&File.Exists(data.DoomExecutable)&&File.Exists(data.DoomWad))
        {StartGame(data.DoomExecutable,data.DoomWad);return;}
        preparing=true;status.Text="Подготавливаем встроенную игру…";RefreshUi();
        BackgroundWorker worker=new BackgroundWorker();
        worker.DoWork+=delegate(object sender,DoWorkEventArgs e){e.Result=DoomBundle.Ensure();};
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e)
        {
            worker.Dispose();if(IsDisposed||Disposing)return;
            preparing=false;RefreshUi();
            if(e.Error!=null)
            {status.Text="Не удалось подготовить игру";MessageBox.Show(FindForm(),e.Error.Message,"DOOM");return;}
            string[] paths=(string[])e.Result;
            if(launch)StartGame(File.Exists(data.DoomExecutable)?data.DoomExecutable:paths[0],File.Exists(data.DoomWad)?data.DoomWad:paths[1]);
            else
            {
                status.Text="Комплект готов";
                try{Process.Start("explorer.exe","\""+paths[2]+"\"");}catch(Exception ex){MessageBox.Show(ex.Message);}
            }
        };
        worker.RunWorkerAsync();
    }
    void StartGame(string executable,string wadFile)
    {
        if(game!=null)return;
        try
        {
            string exe=Path.GetFullPath(executable),file=Path.GetFullPath(wadFile);
            if(!File.Exists(exe)||!File.Exists(file)||
                !String.Equals(Path.GetExtension(exe),".exe",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Не найдены EXE и WAD.");
            ProcessStartInfo info=new ProcessStartInfo(exe,BuildArguments(file));
            info.WorkingDirectory=Path.GetDirectoryName(exe);info.UseShellExecute=false;
            game=Process.Start(info);
            if(game==null)throw new IOException("Движок не запущен.");
            configuring=false;polls=0;attached=false;gameWindow=IntPtr.Zero;
            status.Text="Подключаем игровое окно…";
            Form owner=FindForm();idleSize=owner==null?Size.Empty:owner.Size;autoGameSize=Size.Empty;
            RefreshUi();
            if(owner!=null&&(idleSize.Width<480||idleSize.Height<380))
            {owner.Size=new Size(Math.Max(480,owner.Width),Math.Max(380,owner.Height));autoGameSize=owner.Size;}
            poll.Start();
        }
        catch(Exception ex){status.Text="Ошибка запуска";MessageBox.Show(FindForm(),ex.Message,"DOOM");}
    }
    void ObserveGame()
    {
        if(game==null){poll.Stop();return;}
        bool done;
        try{done=game.HasExited;}catch{done=true;}
        if(done)
        {
            poll.Stop();game.Dispose();game=null;gameWindow=IntPtr.Zero;attached=false;
            status.Text="Игра завершена";RefreshUi();RestoreIdleSize();return;
        }
        if(attached)
        {
            if(IsWindow(gameWindow)&&GetParent(gameWindow)==host.Handle)return;
            attached=false;gameWindow=IntPtr.Zero;
        }
        if(++polls>120)
        {
            FailEmbedding();
            return;
        }
        try
        {
            game.Refresh();IntPtr window=game.MainWindowHandle;
            if(window==IntPtr.Zero||!IsWindow(window))return;
            gameWindow=window;
            originalStyle=GetWindowLong(window,GWL_STYLE);originalExStyle=GetWindowLong(window,GWL_EXSTYLE);
            int style=(originalStyle&~(WS_POPUP|WS_CAPTION|WS_THICKFRAME|WS_SYSMENU|WS_MINIMIZEBOX|WS_MAXIMIZEBOX))|WS_CHILD|WS_VISIBLE;
            SetWindowLong(window,GWL_STYLE,style);
            SetWindowLong(window,GWL_EXSTYLE,originalExStyle&~WS_EX_APPWINDOW);
            SetParent(window,host.Handle);
            if(GetParent(window)!=host.Handle)
            {
                SetWindowLong(window,GWL_STYLE,originalStyle);SetWindowLong(window,GWL_EXSTYLE,originalExStyle);
                FailEmbedding();return;
            }
            attached=true;status.Text="Игра в листке";FitGame();
        }
        catch{status.Text="Ожидаем игровое окно…";}
    }
    void FailEmbedding()
    {
        BeforeSheetClose();poll.Stop();RefreshUi();RestoreIdleSize();
        status.Text="Не удалось встроить игру";
        MessageBox.Show(FindForm(),"Не удалось открыть игру внутри листка. Игра остановлена, чтобы не открывать отдельное окно.","DOOM");
    }
    void RestoreIdleSize()
    {
        Form owner=FindForm();if(owner!=null&&!autoGameSize.IsEmpty&&owner.Size==autoGameSize)owner.Size=idleSize;
        idleSize=autoGameSize=Size.Empty;
    }
    void FitGame()
    {
        if(!attached||gameWindow==IntPtr.Zero||!IsWindow(gameWindow))return;
        SetWindowPos(gameWindow,IntPtr.Zero,0,0,Math.Max(1,host.ClientSize.Width),Math.Max(1,host.ClientSize.Height),
            SWP_FRAMECHANGED|SWP_NOACTIVATE|SWP_SHOWWINDOW);
    }
    void RequestGameClose()
    {
        if(game==null)return;
        IntPtr window=gameWindow;
        if(window==IntPtr.Zero){try{game.Refresh();window=game.MainWindowHandle;}catch{}}
        if(window!=IntPtr.Zero&&IsWindow(window))
        {PostMessage(window,0x0010,IntPtr.Zero,IntPtr.Zero);status.Text="Завершение игры…";}
        else status.Text="Дождитесь открытия окна";
    }
    public void BeforeSheetClose()
    {
        if(game==null)return;
        try
        {
            RequestGameClose();
            if(!game.WaitForExit(700))game.Kill();
        }
        catch {}
        finally{game.Dispose();game=null;attached=false;gameWindow=IntPtr.Zero;}
    }
}

public sealed class CalculatorPane : Panel
{
    readonly SheetData data;
    readonly Action changed;
    readonly Action<bool> copy;
    readonly TableLayoutPanel table = new TableLayoutPanel();
    readonly TableLayoutPanel keys = new TableLayoutPanel();
    readonly PickerRoundButton result = new PickerRoundButton(false){GlyphId="copy",GlyphTrailing=true};
    readonly List<Button> keyButtons = new List<Button>();
    readonly ToolTip hint = new ToolTip();
    public readonly TextBox Input = new TextBox();

    public CalculatorPane(SheetData d, Action changed, Action<bool> copy)
    {
        data = d; this.changed = changed; this.copy = copy;
        table.Dock = DockStyle.Fill;
        table.Margin = new Padding(0);
        table.Padding = new Padding(0);
        table.RowCount = 3; table.ColumnCount = 1;
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        Input.BorderStyle = BorderStyle.None;
        Input.Dock = DockStyle.Fill;
        Input.Margin = new Padding(2, 4, 2, 0);
        Input.TextAlign = HorizontalAlignment.Right;
        Input.MaxLength = 512;
        Input.Text = data.Text ?? "";
        Input.AccessibleName = "Выражение калькулятора";
        hint.SetToolTip(Input, "Введите выражение и нажмите Enter или =");
        result.Dock = DockStyle.Fill;
        result.Margin = new Padding(0, 1, 0, 3);
        result.FlatStyle = FlatStyle.Flat;
        result.FlatAppearance.BorderSize = 0;
        result.UseVisualStyleBackColor = false;
        result.TextAlign = ContentAlignment.MiddleRight;
        result.AutoEllipsis = true;
        result.TabStop = true;
        result.AccessibleName = "Результат — нажмите для копирования";
        result.Click += delegate { copy(false); };
        hint.SetToolTip(result, "Нажмите для копирования результата");
        ShowResult(data.CalcResult);

        keys.Dock = DockStyle.Fill;
        keys.Margin = new Padding(0);
        keys.RowCount = 5; keys.ColumnCount = 4;
        for (int c = 0; c < 4; c++) keys.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        for (int r = 0; r < 5; r++) keys.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
        string[] labels = { "C", "(", ")", "⌫", "7", "8", "9", "÷", "4", "5", "6", "×", "1", "2", "3", "−", "0", ",", "=", "+" };
        for (int i = 0; i < labels.Length; i++)
        {
            string key = labels[i];
            Button b = new PickerRoundButton(true);
            b.Text = key;
            b.Dock = DockStyle.Fill;
            b.Margin = new Padding(1);
            b.Padding = new Padding(0);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.UseVisualStyleBackColor = false;
            b.TabStop = true;
            b.Click += delegate { Press(key); };
            keyButtons.Add(b);
            keys.Controls.Add(b, i % 4, i / 4);
        }
        table.Controls.Add(Input, 0, 0);
        table.Controls.Add(result, 0, 1);
        table.Controls.Add(keys, 0, 2);
        Controls.Add(table);

        Input.TextChanged += delegate
        {
            data.Text = Input.Text;
            data.CalcResult = "";
            ShowResult("");
            changed();
        };
        Input.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            { Calculate(); e.SuppressKeyPress = true; }
            else if (e.Control && e.Shift && e.KeyCode == Keys.C)
            { copy(false); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape)
            { Press("C"); e.SuppressKeyPress = true; }
        };
        Input.KeyPress += delegate(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == '=') { Calculate(); e.Handled = true; }
        };
        Input.MouseDown += delegate(object sender, MouseEventArgs e)
        { if (e.Button == MouseButtons.Middle) copy(true); };
        Disposed += delegate { hint.Dispose(); };
    }

    public Size MinimumLeafSize
    {
        get
        {
            int row = Math.Max(Input.PreferredHeight + 8, 30);
            int keyHeight = Math.Max(29, TextRenderer.MeasureText("0", keys.Font).Height + 8);
            int keyWidth = Math.Max(44, TextRenderer.MeasureText("⌫", keys.Font).Width + 12);
            return new Size(Math.Max(210, keyWidth * 4 + 22), Math.Max(250, row * 2 + keyHeight * 5 + 36));
        }
    }

    static Color Blend(Color paper, Color ink, int percent)
    {
        return Color.FromArgb((paper.R * (100-percent) + ink.R * percent) / 100,
            (paper.G * (100-percent) + ink.G * percent) / 100,
            (paper.B * (100-percent) + ink.B * percent) / 100);
    }

    public void ApplyStyle(Color paper, Color ink, Font font)
    {
        BackColor = table.BackColor = keys.BackColor = paper;
        ForeColor = ink;
        Font = font;
        Input.Font = result.Font = font;
        Input.BackColor = result.BackColor = paper;
        Input.ForeColor = result.ForeColor = ink;
        result.FlatAppearance.MouseOverBackColor = Blend(paper, ink, 8);
        result.FlatAppearance.MouseDownBackColor = Blend(paper, ink, 18);
        int row = Math.Max(Input.PreferredHeight + 8, 30);
        table.RowStyles[0].Height = row;
        table.RowStyles[1].Height = row;
        keys.Font = font;
        foreach (Button b in keyButtons)
        {
            b.Font = font; b.ForeColor = ink;
            b.BackColor = Blend(paper, ink, b.Text == "=" ? 22 : 6);
            b.FlatAppearance.BorderColor = Blend(paper, ink, 17);
            b.FlatAppearance.MouseOverBackColor = Blend(paper, ink, 15);
            b.FlatAppearance.MouseDownBackColor = Blend(paper, ink, 27);
        }
    }

    public void FocusInput() { Input.Focus(); Input.SelectionStart = Input.TextLength; }

    void ShowResult(string value)
    {
        result.Text = String.IsNullOrEmpty(value) ? "= " : "= " + value;
        result.GlyphId=String.IsNullOrEmpty(value)?null:"copy";result.Invalidate();
    }

    void Press(string key)
    {
        if (key == "=") Calculate();
        else if (key == "C")
        {
            Input.Clear();
            data.CalcResult = "";
            ShowResult("");
            changed();
        }
        else if (key == "⌫")
        {
            if (Input.SelectionLength > 0) Input.SelectedText = "";
            else if (Input.SelectionStart > 0)
            {
                int index = Input.SelectionStart;
                Input.Select(index - 1, 1);
                Input.SelectedText = "";
            }
        }
        else Input.SelectedText = key;
        Input.Focus();
    }

    void Calculate()
    {
        try
        {
            decimal value = ExpressionCalculator.Evaluate(Input.Text);
            data.CalcResult = value.ToString("G29", CultureInfo.CurrentCulture);
            ShowResult(data.CalcResult);
        }
        catch (Exception ex)
        {
            data.CalcResult = "";
            result.Text = "Ошибка: " + ex.Message;result.GlyphId=null;result.Invalidate();
        }
        changed();
    }
}

static class ExpressionCalculator
{
    public static decimal Evaluate(string expression)
    {
        if (String.IsNullOrWhiteSpace(expression)) throw new FormatException("пустое выражение");
        if (expression.Length > 512) throw new FormatException("слишком длинное выражение");
        Parser p = new Parser(expression);
        decimal value = p.Expression();
        if (!p.End) throw new FormatException("проверьте выражение");
        return value;
    }
    sealed class Parser
    {
        readonly string s;
        int pos;
        public Parser(string text) { s = text; }
        void Skip() { while (pos < s.Length && Char.IsWhiteSpace(s[pos])) pos++; }
        public bool End { get { Skip(); return pos == s.Length; } }
        bool Take(char c)
        {
            Skip();
            if (pos >= s.Length || s[pos] != c) return false;
            pos++; return true;
        }
        public decimal Expression()
        {
            decimal left = Term();
            while (true)
            {
                if (Take('+')) left += Term();
                else if (Take('-') || Take('−')) left -= Term();
                else return left;
            }
        }
        decimal Term()
        {
            decimal left = Unary();
            while (true)
            {
                if (Take('*') || Take('×')) left *= Unary();
                else if (Take('/') || Take('÷')) left /= Unary();
                else return left;
            }
        }
        decimal Unary()
        {
            if (Take('+')) return Unary();
            if (Take('-') || Take('−')) return -Unary();
            decimal value = Primary();
            while (Take('%')) value /= 100;
            return value;
        }
        decimal Primary()
        {
            if (Take('('))
            {
                decimal nested = Expression();
                if (!Take(')')) throw new FormatException("закройте скобку");
                return nested;
            }
            Skip();
            int start = pos;
            bool sep = false;
            while (pos < s.Length)
            {
                char c = s[pos];
                if (c >= '0' && c <= '9') pos++;
                else if ((c == '.' || c == ',') && !sep) { sep = true; pos++; }
                else break;
            }
            decimal number;
            if (pos == start || !Decimal.TryParse(s.Substring(start, pos-start).Replace(',', '.'),
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number))
                throw new FormatException("ожидалось число");
            return number;
        }
    }
}

public class UpdateDialog : Form
{
    const string Api = "https://api.github.com/repos/aidaprintansk/shpora/releases/latest";
    const string ReleaseBase = "https://github.com/aidaprintansk/shpora/releases/download/";
    readonly Label message = new Label(), title = new Label(), noteCaption = new Label();
    readonly TextBox notes = new TextBox();
    readonly Panel noteFrame = new Panel();
    readonly ProgressBar progress = new ProgressBar();
    readonly SheetManager manager;
    readonly MenuTile apply, setup, portable;
    readonly NavigationButton close;
    readonly Font textFont, headingFont, actionFont;
    readonly ToolTip hint = new ToolTip();
    readonly Func<ReleaseInfo> reader;
    readonly Sheet themeSource;
    readonly Version current;
    readonly float scale;
    readonly Color surface, ink, muted, outline, hover;
    Point dragPoint;
    bool dragging;
    string tag;
    bool downloading;
    bool hasUpdate;

    internal sealed class ReleaseInfo
    {
        public string Tag, Notes;
        public Version Version;
    }
    internal static Version CurrentVersion
    {
        get
        {
            Version installed = typeof(UpdateDialog).Assembly.GetName().Version;
            return new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));
        }
    }
    public UpdateDialog(SheetManager owner) : this(owner, null, null, ReadLatest) {}
    internal UpdateDialog(SheetManager owner, ReleaseInfo known, Sheet appearance, Func<ReleaseInfo> checkReader)
    {
        manager=owner;reader=checkReader??new Func<ReleaseInfo>(ReadLatest);current=CurrentVersion;
        bool themed=appearance!=null&&!appearance.IsDisposed;
        themeSource=themed?appearance:null;
        Rectangle work=(themed?Screen.FromControl(appearance):Screen.PrimaryScreen).WorkingArea;
        float dpi;
        using(Graphics g=themed?appearance.CreateGraphics():Graphics.FromHwnd(IntPtr.Zero))
            dpi=Math.Max(.75f,Math.Min(3f,g.DpiX/96f));
        scale=Math.Max(.60f,Math.Min(dpi,Math.Min((work.Width-16)/480f,(work.Height-16)/450f)));
        float fontScale=scale/dpi;
        textFont=new Font("Segoe UI",10.5f*fontScale);
        headingFont=new Font("Segoe UI",12f*fontScale,FontStyle.Bold);
        actionFont=new Font("Segoe UI",11f*fontScale,FontStyle.Bold);
        Color paper=themed?appearance.BackColor:Color.FromArgb(35,37,40);
        Color preferred=themed?appearance.MenuInk:Color.FromArgb(230,230,230);
        ModernSheetMenu.ResolvePalette(paper,preferred,out surface,out ink,out muted,out outline,out hover);
        Text="Обновление Шпоры";
        FormBorderStyle=FormBorderStyle.None;AutoScaleMode=AutoScaleMode.None;
        ShowInTaskbar=false;StartPosition=FormStartPosition.CenterParent;TopMost=true;
        DoubleBuffered=true;KeyPreview=true;BackColor=surface;ForeColor=ink;Font=textFont;
        ClientSize=new Size(Px(480),Px(450));
        int pad=Px(14), w=ClientSize.Width-2*pad, end=ClientSize.Height-pad;
        title.Text=Text;title.Font=headingFont;title.ForeColor=ink;title.TextAlign=ContentAlignment.MiddleLeft;
        title.SetBounds(pad,pad,w-Px(46),Px(34));
        title.Cursor=Cursors.SizeAll;
        title.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left){dragPoint=Cursor.Position;dragging=true;title.Capture=true;}};
        title.MouseMove+=delegate{
            if(!dragging)return;
            Point point=Cursor.Position;Rectangle bounds=Screen.FromPoint(point).WorkingArea;
            Location=new Point(Math.Max(bounds.Left,Math.Min(Left+point.X-dragPoint.X,bounds.Right-Width)),
                Math.Max(bounds.Top,Math.Min(Top+point.Y-dragPoint.Y,bounds.Bottom-Height)));
            dragPoint=point;
        };
        title.MouseUp+=delegate{dragging=false;title.Capture=false;};
        title.MouseCaptureChanged+=delegate{if(!title.Capture)dragging=false;};
        close=new NavigationButton(NavigationGlyph.Close,true,scale) {BackColor=surface,ForeColor=ink};
        close.Click+=delegate{if(!downloading)Close();};
        close.AccessibleName="Закрыть окно обновлений";close.TabIndex=3;
        hint.SetToolTip(close,"Закрыть");
        close.SetBounds(ClientSize.Width-pad-Px(38),pad,Px(38),Px(34));

        message.ForeColor=ink;message.TextAlign=ContentAlignment.TopLeft;message.AutoEllipsis=true;
        message.SetBounds(pad,Px(56),w,Px(67));
        message.TextChanged+=delegate{hint.SetToolTip(message,message.Text);};
        message.Text="Установленная версия: "+current+"\r\nПроверяем обновления…";
        noteCaption.Text="Что нового";noteCaption.ForeColor=muted;noteCaption.TextAlign=ContentAlignment.MiddleLeft;
        noteCaption.SetBounds(pad,Px(124),w,Px(22));

        Color notePaper=ModernSheetMenu.Blend(surface,ink,7);
        noteFrame.BackColor=notePaper;
        int noteTop=Px(150), buttonsTop=end-Px(84);
        noteFrame.SetBounds(pad,noteTop,w,buttonsTop-noteTop-Px(17));
        using(GraphicsPath path=ModernSheetMenu.Round(new Rectangle(0,0,noteFrame.Width,noteFrame.Height),Px(8)))noteFrame.Region=new Region(path);
        noteFrame.Paint+=delegate(object sender,PaintEventArgs e){
            using(Pen border=new Pen(outline))
            using(GraphicsPath path=ModernSheetMenu.Round(new Rectangle(0,0,noteFrame.Width-1,noteFrame.Height-1),Px(8)))
            {e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.DrawPath(border,path);}
        };
        notes.Multiline=true;notes.ReadOnly=true;notes.WordWrap=true;notes.BorderStyle=BorderStyle.None;
        notes.ScrollBars=ScrollBars.Vertical;notes.BackColor=notePaper;notes.ForeColor=ink;notes.TabIndex=4;
        notes.SetBounds(Px(10),Px(9),noteFrame.Width-Px(20),noteFrame.Height-Px(18));
        notes.Text="Описание изменений появится после проверки.";
        noteFrame.Controls.Add(notes);
        progress.Bounds=new Rectangle(pad,buttonsTop-Px(12),w,Px(5));
        progress.Style=ProgressBarStyle.Marquee;progress.MarqueeAnimationSpeed=24;
        apply=MakeTile("Обновить",true,actionFont,AutomaticUpdate,ink);
        apply.SetBounds(pad,buttonsTop,w,Px(40));apply.TabIndex=0;
        setup=MakeTile("Скачать установщик",true,textFont,delegate{Download(false);},outline);
        portable=MakeTile("Скачать portable",true,textFont,delegate{Download(true);},outline);
        int half=(w-Px(8))/2;
        setup.SetBounds(pad,end-Px(36),half,Px(36));setup.TabIndex=1;
        portable.SetBounds(pad+half+Px(8),end-Px(36),w-half-Px(8),Px(36));portable.TabIndex=2;
        apply.Enabled=setup.Enabled=portable.Enabled=false;
        Controls.Add(title);Controls.Add(close);Controls.Add(message);Controls.Add(noteCaption);Controls.Add(noteFrame);Controls.Add(progress);
        Controls.Add(apply);Controls.Add(setup);Controls.Add(portable);
        using(GraphicsPath path=ModernSheetMenu.Round(new Rectangle(0,0,Width,Height),Px(12)))Region=new Region(path);
        FormClosing+=delegate(object sender,FormClosingEventArgs e)
        {if(downloading&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        Shown+=delegate{
            Location=new Point(Math.Max(work.Left,Math.Min(Left,work.Right-Width)),Math.Max(work.Top,Math.Min(Top,work.Bottom-Height)));
            if(known==null)Check();else ShowRelease(known);
        };
    }
    int Px(int n){return Math.Max(1,(int)Math.Round(n*scale));}
    MenuTile MakeTile(string text,bool framed,Font font,Action action,Color stroke)
    {
        var b=new MenuTile(text,text=="Обновить"?"update":"export",Color.Empty,framed,true,surface,ink,stroke,hover,scale);
        b.Font=font;b.AccessibleName=text;b.Click+=delegate{action();};return b;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using(Pen p=new Pen(outline))
        using(GraphicsPath path=ModernSheetMenu.Round(new Rectangle(0,0,Width-1,Height-1),Px(12)))
        {e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.DrawPath(p,path);}
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(keyData==Keys.Escape){if(!downloading)Close();return true;}
        return base.ProcessCmdKey(ref msg,keyData);
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing)hint.Dispose();
        base.Dispose(disposing);
        if(disposing){textFont.Dispose();headingFont.Dispose();actionFont.Dispose();}
    }

    internal bool PreviewReady {get{return !progress.Visible;}}
    internal void VerifyPreview(bool update,bool offline,string path)
    {
        Sheet sheet=(Owner as Sheet)??themeSource;
        Color expected,expectedInk,expectedMuted,expectedOutline,expectedHover;
        ModernSheetMenu.ResolvePalette(sheet==null?Color.FromArgb(35,37,40):sheet.BackColor,
            sheet==null?Color.FromArgb(230,230,230):sheet.MenuInk,
            out expected,out expectedInk,out expectedMuted,out expectedOutline,out expectedHover);
        if(FormBorderStyle!=FormBorderStyle.None||Region==null||BackColor.ToArgb()!=expected.ToArgb()||
           !Screen.FromControl(this).WorkingArea.Contains(Bounds)||close.Glyph!=NavigationGlyph.Close||close.Text!="×"||!close.Enabled||close.Top>=message.Top||close.Right<ClientSize.Width-Px(20)||
           apply.Enabled!=update||setup.Enabled!=update||portable.Enabled!=update||notes.Height<Px(50)||
           noteFrame.Bottom>apply.Top||apply.Bottom>setup.Top||
           (offline&&!message.Text.Contains("Не удалось проверить"))||(update&&!message.Text.Contains("Доступно обновление")))
            throw new InvalidOperationException("Update dialog layout/state");
        foreach(Control c in Controls)if(c is Button&&c.Text=="Позже")throw new InvalidOperationException("Later button still exists");
        using(Bitmap bitmap=new Bitmap(Width,Height))
        {DrawToBitmap(bitmap,new Rectangle(0,0,Width,Height));bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);}
        close.PerformClick();
    }

    sealed class ReleaseClient : WebClient
    {
        public ReleaseClient()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Encoding = System.Text.Encoding.UTF8;
            Headers[HttpRequestHeader.UserAgent] = "Shpora-Windows";
            Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
        }
        protected override WebRequest GetWebRequest(Uri address)
        {
            WebRequest request = base.GetWebRequest(address);
            request.Timeout = 20000;
            HttpWebRequest http = request as HttpWebRequest;
            if (http != null) http.ReadWriteTimeout = 20000;
            return request;
        }
    }

    internal static Version ParseTag(string value)
    {
        if (value == null || !Regex.IsMatch(value, @"\Av[0-9]+\.[0-9]+\.[0-9]+\z"))
            throw new InvalidDataException("Неизвестный формат версии.");
        return Version.Parse(value.Substring(1));
    }

    internal static string ParseChecksum(string manifest, string file)
    {
        foreach (string line in manifest.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            Match match = Regex.Match(line, @"\A([a-fA-F0-9]{64})[ \t]+\*?(.+)\z");
            if (match.Success && String.Equals(match.Groups[2].Value.Trim(), file, StringComparison.Ordinal))
                return match.Groups[1].Value;
        }
        throw new InvalidDataException("Контрольная сумма файла не найдена.");
    }

    internal static string ChangesSince(string content, Version current, Version latest)
    {
        if (String.IsNullOrEmpty(content)) return "";
        MatchCollection headings = Regex.Matches(content, @"(?m)^##[ \t]+v?([0-9]+\.[0-9]+\.[0-9]+)[ \t]*\r?$");
        List<KeyValuePair<Version,string>> sections = new List<KeyValuePair<Version,string>>();
        bool hasLatest = false;
        for (int i=0; i<headings.Count; i++)
        {
            Version ver;
            if (!Version.TryParse(headings[i].Groups[1].Value, out ver)) continue;
            if (ver == latest) hasLatest = true;
            if (ver <= current || ver > latest) continue;
            int start = headings[i].Index + headings[i].Length;
            int end = i+1 < headings.Count ? headings[i+1].Index : content.Length;
            string changes = content.Substring(start,end-start).Trim();
            if (changes.Length > 0) sections.Add(new KeyValuePair<Version,string>(ver,changes));
        }
        if (!hasLatest) return "";
        sections.Sort(delegate(KeyValuePair<Version,string> x, KeyValuePair<Version,string> y)
        { return y.Key.CompareTo(x.Key); });
        List<string> blocks = new List<string>();
        foreach (KeyValuePair<Version,string> section in sections)
            blocks.Add("Версия " + section.Key + "\r\n" + section.Value);
        return String.Join("\r\n\r\n",blocks.ToArray());
    }

    internal static string PlainNotes(string body)
    {
        if (String.IsNullOrWhiteSpace(body)) return "Описание изменений не опубликовано.";
        string text = Regex.Replace(body.Trim(), @"(?m)^#{1,6}\s+", "");
        text = Regex.Replace(text, @"\[([^\]\r\n]+)\]\(https?://[^)\r\n]+\)", "$1");
        text = text.Replace("**","").Replace("\r\n","\n").Replace("\n","\r\n");
        return text.Length > 16000 ? text.Substring(0,16000) + "\r\n…" : text;
    }

    internal static ReleaseInfo ReadLatest()
    {
        using (ReleaseClient client = new ReleaseClient())
        {
            string json = client.DownloadString(Api);
            Dictionary<string, object> release = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            string tag = Convert.ToString(release["tag_name"]);
            Version latest = ParseTag(tag);
            object body;
            string changelog = release.TryGetValue("body",out body) ? Convert.ToString(body) : "";
            if (latest > CurrentVersion)
            {
                try
                {
                    client.Headers[HttpRequestHeader.Accept] = "text/plain";
                    string raw = client.DownloadString("https://raw.githubusercontent.com/aidaprintansk/shpora/" + tag + "/CHANGELOG.md");
                    string changes = ChangesSince(raw,CurrentVersion,latest);
                    if (!String.IsNullOrEmpty(changes)) changelog = changes;
                }
                catch (WebException) { }
            }
            return new ReleaseInfo { Tag=tag, Version=latest, Notes=PlainNotes(changelog) };
        }
    }

    void ShowRelease(ReleaseInfo release)
    {
        progress.Visible = false;
        tag = release.Tag;
        Version latest = release.Version;
        hasUpdate = latest > current;
        message.Text = "Установленная версия: " + current + "\r\nПоследняя версия: " + latest + "\r\n" +
            (hasUpdate ? "Доступно обновление." : "У вас актуальная версия.");
        notes.Text = release.Notes;
        notes.SelectionStart = 0;
        // The top-right cross always dismisses the dialog.
        apply.Enabled = hasUpdate;
        setup.Enabled = hasUpdate;
        portable.Enabled = hasUpdate;
    }

    void Check()
    {
        BackgroundWorker worker = new BackgroundWorker();
        worker.DoWork += delegate(object sender, DoWorkEventArgs e) { e.Result = reader(); };
        worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
        {
            worker.Dispose();
            if (IsDisposed || Disposing) return;
            progress.Visible = false;
            if (e.Error != null)
            {
                ShporaLog.Error("update.manual.check.failed",e.Error);
                message.Text = "Установленная версия: " + current + "\r\nНе удалось проверить обновления. Проверьте подключение к интернету и повторите попытку.";
                notes.Text = "";
                return;
            }
            ShowRelease((ReleaseInfo)e.Result);
        };
        worker.RunWorkerAsync();
    }

    void AutomaticUpdate()
    {
        if (!hasUpdate || downloading || tag == null) return;
        string target = Application.ExecutablePath;
        bool installed = UpdateAgent.IsInstalled(target);
        string asset = installed ? "Shpora-Setup.exe" : "Shpora-Portable.exe";
        string releaseTag = tag;
        downloading = true;
        apply.Enabled = setup.Enabled = portable.Enabled = close.Enabled = false;
        progress.Visible = true;
        message.Text = "Скачиваем обновление и проверяем SHA-256…";
        BackgroundWorker worker = new BackgroundWorker();
        worker.DoWork += delegate(object sender, DoWorkEventArgs e)
        {
            string staging = Path.Combine(Path.GetTempPath(), "Shpora-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            string payload = Path.Combine(staging, asset);
            string expected;
            using (ReleaseClient client = new ReleaseClient())
            {
                client.Headers[HttpRequestHeader.Accept] = "*/*";
                string url = ReleaseBase + releaseTag + "/";
                expected = ParseChecksum(client.DownloadString(url + "SHA256SUMS.txt"), asset);
                client.DownloadFile(url + asset, payload);
            }
            UpdateAgent.VerifyFile(payload, expected);
            e.Result = new string[] { payload, expected };
        };
        worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
        {
            worker.Dispose();
            if (IsDisposed || Disposing) return;
            downloading = false;
            progress.Visible = false;
            if (e.Error != null)
            {
                message.Text = "Не удалось скачать обновление:\r\n" + e.Error.Message;
                close.Enabled = apply.Enabled = setup.Enabled = portable.Enabled = true;
                return;
            }
            try
            {
                string[] result = (string[])e.Result;
                manager.BackupForUpdate();
                UpdateAgent.Launch(target, installed, result[0], result[1]);
                manager.IsUpdating = true;
                ShporaLog.Write("update.install.exit");
                message.Text = "Заметки сохранены. Устанавливаем обновление…";
                Application.Exit();
            }
            catch (Exception ex)
            {
                message.Text = "Обновление не запущено:\r\n" + ex.Message;
                close.Enabled = apply.Enabled = setup.Enabled = portable.Enabled = true;
            }
        };
        worker.RunWorkerAsync();
    }

    void Download(bool standalone)
    {
        if (!hasUpdate || downloading || tag == null) return;
        string asset = standalone ? "Shpora-Portable.exe" : "Shpora-Setup.exe";
        string destination;
        using (SaveFileDialog dialog = new SaveFileDialog())
        {
            dialog.Title = "Сохранить обновление";
            dialog.FileName = Path.GetFileNameWithoutExtension(asset) + "-" + tag + ".exe";
            dialog.Filter = "Приложение Windows (*.exe)|*.exe";
            dialog.DefaultExt = "exe";
            dialog.AddExtension = true;
            dialog.OverwritePrompt = true;
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            destination = dialog.FileName;
        }
        downloading = true;
        apply.Enabled = setup.Enabled = portable.Enabled = close.Enabled = false;
        progress.Visible = true;
        message.Text = "Скачиваем " + asset + " и проверяем SHA-256…";
        string releaseTag = tag;
        BackgroundWorker worker = new BackgroundWorker();
        worker.DoWork += delegate
        {
            string temp = Path.Combine(Path.GetDirectoryName(destination), ".shpora-" + Guid.NewGuid().ToString("N") + ".part");
            try
            {
                string expected;
                using (ReleaseClient client = new ReleaseClient())
                {
                    client.Headers[HttpRequestHeader.Accept] = "*/*";
                    string url = ReleaseBase + releaseTag + "/";
                    expected = ParseChecksum(client.DownloadString(url + "SHA256SUMS.txt"), asset);
                    client.DownloadFile(url + asset, temp);
                }
                string actual;
                using (SHA256 sha = SHA256.Create())
                using (FileStream f = File.OpenRead(temp))
                    actual = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
                if (!String.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Контрольная сумма не совпадает. Файл не сохранён.");
                if (File.Exists(destination)) File.Replace(temp, destination, null);
                else File.Move(temp, destination);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        };
        worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
        {
            worker.Dispose();
            if (IsDisposed || Disposing) return;
            downloading = false;
            progress.Visible = false;
            close.Enabled = apply.Enabled = setup.Enabled = portable.Enabled = true;
            if (e.Error != null)
                message.Text = "Не удалось скачать обновление:\r\n" + e.Error.Message;
            else
            {
                message.Text = "Файл скачан и проверен:\r\n" + Path.GetFileName(destination) + "\r\nЗапустите его вручную для обновления.";
                if (MessageBox.Show(this, "Открыть папку со скачанным файлом?", "Обновление скачано", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    try { Process.Start("explorer.exe", "/select,\"" + destination + "\""); }
                    catch (Exception ex) { MessageBox.Show(this, ex.Message); }
                }
            }
        };
        worker.RunWorkerAsync();
    }
}


static class UpdateAgent
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{BAFC4E30-BA6A-48C0-84EE-151CD8855FC7}_is1";

    public static bool IsInstalled(string target)
    {
        string normal = Path.GetFullPath(target);
        string standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Shpora\Shpora.exe");
        if (String.Equals(normal, standard, StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UninstallKey))
            {
                string location = k == null ? null : k.GetValue("InstallLocation") as string;
                return !String.IsNullOrEmpty(location) &&
                    String.Equals(normal, Path.GetFullPath(Path.Combine(location, "Shpora.exe")), StringComparison.OrdinalIgnoreCase);
            }
        }
        catch { return false; }
    }

    public static void VerifyFile(string path, string expected)
    {
        if (expected == null || !Regex.IsMatch(expected, @"\A[a-fA-F0-9]{64}\z"))
            throw new InvalidDataException("Некорректная контрольная сумма.");
        string actual;
        using (SHA256 sha = SHA256.Create())
        using (FileStream f = File.OpenRead(path))
            actual = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
        if (!String.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Контрольная сумма не совпадает. Установка отменена.");
    }

    static string Quote(string value)
    {
        if (value.IndexOf('"') >= 0) throw new ArgumentException("Некорректный путь.");
        return "\"" + value + "\"";
    }

    public static void Launch(string target, bool installed, string payload, string expected)
    {
        VerifyFile(payload, expected);
        string helper = Path.Combine(Path.GetDirectoryName(payload), "Shpora-Updater.exe");
        File.Copy(target, helper, false);
        string arguments = "--apply-update " + Process.GetCurrentProcess().Id + " " +
            (installed ? "setup" : "portable") + " " + Quote(target) + " " + Quote(payload) + " " + expected;
        using (Process p = Process.Start(new ProcessStartInfo(helper, arguments) { UseShellExecute = false }))
        {
            if (p == null) throw new IOException("Не удалось запустить обновление.");
        }
    }

    public static int Run(string[] args)
    {
        string target = args[3], payload = args[4], expected = args[5];
        bool canRestart = false;
        try
        {
            bool installed = args[2] == "setup";
            if (!installed && args[2] != "portable") throw new ArgumentException("Неизвестный тип обновления.");
            int parentId = Int32.Parse(args[1]);
            try
            {
                using (Process parent = Process.GetProcessById(parentId))
                    if (!parent.WaitForExit(90000)) throw new IOException("Старая Шпора не завершилась. Закройте её и попробуйте ещё раз.");
            }
            catch (ArgumentException) { }
            canRestart = true;
            VerifyFile(payload, expected);
            if (installed)
            {
                string installDir = Path.GetDirectoryName(target);
                string flags = "/SILENT /NORESTART /SP- /DIR=" + Quote(installDir);
                using (Process installer = Process.Start(new ProcessStartInfo(payload, flags) { UseShellExecute = true }))
                {
                    if (installer == null) throw new IOException("Установщик не запущен.");
                    installer.WaitForExit();
                    if (installer.ExitCode != 0) throw new IOException("Установщик завершился с кодом " + installer.ExitCode + ".");
                }
            }
            else
            {
                string staged = target + ".update-" + Guid.NewGuid().ToString("N");
                string previous = target + ".previous-" + DateTime.UtcNow.Ticks;
                try
                {
                    File.Copy(payload, staged, false);
                    VerifyFile(staged, expected);
                    File.Replace(staged, target, previous);
                }
                finally
                {
                    if (File.Exists(staged)) File.Delete(staged);
                }
            }
            if (!File.Exists(target)) throw new IOException("Новая программа не найдена.");
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось обновить Шпору. Резервная копия заметок сохранена.\r\n" + ex.Message,
                "Обновление Шпоры", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            if (canRestart && File.Exists(target))
            {
                try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
                catch { }
            }
            return 1;
        }
    }
}

static class Program
{
    internal static bool IsPreview {get;private set;}
    internal static string ProfileFolder {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),IsPreview?(ClipboardPreview?"Shpora-Clipboard-Preview":"Shpora-Palettes-Preview"):"Shpora");}}
    internal static string PreviewTitle {get{return ClipboardPreview?"Тест буфера":"Тест палитр";}}
#if SHPORA_CLIPBOARD_PREVIEW
    const bool PreviewBuild=true;
    internal static readonly bool ClipboardPreview=true;
#elif SHPORA_PALETTES_PREVIEW
    const bool PreviewBuild=true;
    internal static readonly bool ClipboardPreview=false;
#else
    const bool PreviewBuild=false;
    internal static readonly bool ClipboardPreview=false;
#endif
    static int SelfTest()
    {
        if(!ShporaDesign.SelfTest()) return 21;

        if(!PaletteEngine.SelfTest()||!PalettePane.VerifyLayout()) return 24;
        if(!ShporaColorModel.SelfTest()) return 25;
        if(!ClipboardHistory.SelfTest()||!ClipboardPane.VerifyLayout())return 26;
        if (PickerPane.HexCode(Color.FromArgb(26, 43, 252)) != "#1A2BFC") return 8;
        if (PickerPane.HistoryRows(20, 200, 25) != 3 || PickerPane.HistoryRows(4, 200, 25) != 1 || PickerPane.HistoryRows(0, 100, 25) != 0) return 10;
        if (ExpressionCalculator.Evaluate("2+3*4") != 14m ||
            ExpressionCalculator.Evaluate("(2+3)×4") != 20m ||
            ExpressionCalculator.Evaluate("-2,5×4+10%") != -9.9m ||
            ExpressionCalculator.Evaluate("0.1+0.2") != 0.3m) return 5;
        try { ExpressionCalculator.Evaluate("4/0"); return 6; }
        catch (DivideByZeroException) { }
        try { ExpressionCalculator.Evaluate("(1+2"); return 7; }
        catch (FormatException) { }
        if (UpdateDialog.ParseTag("v1.2.3") != new Version(1, 2, 3)) return 3;
        string changes = UpdateDialog.ChangesSince("## 1.2.3\n- A\n## 1.2.2\n- B\n## 1.2.1\n- C",new Version(1,2,1),new Version(1,2,3));
        if (!changes.Contains("- A") || !changes.Contains("- B") || changes.Contains("- C") ||
            UpdateDialog.ChangesSince("## 1.2.2\n- B",new Version(1,2,1),new Version(1,2,3)) != "") return 11;
        string testHash = new string('a', 64);
        if (UpdateDialog.ParseChecksum(testHash + "  Shpora-Setup.exe\r\n", "Shpora-Setup.exe") != testHash) return 4;
        List<SheetData> source = new List<SheetData>();
        source.Add(new SheetData { Text = "Строка 1\r\nСтрока 2", X = -250, FontSize = 15, RoundedCorners = true, Closed = true });
        source.Add(new SheetData { IsCalculator = true, Text = "2+3", CalcResult = "5" });
        SheetData samplePicker = new SheetData { IsPicker = true };
        for (int i = 0; i < 22; i++) samplePicker.AddPickerSample(Color.FromArgb(i, 20, 30));
        samplePicker.AddPickerSample(Color.FromArgb(26,43,252));
        source.Add(samplePicker);
        source.Add(new SheetData { IsDoom = true, DoomExecutable = @"fixtures\engine.exe", DoomWad = @"fixtures\mygame.wad" });
        SheetData firstList = new SheetData { IsChecklist = true, ChecklistTitle = "Заказы" };
        ChecklistTask t1 = new ChecklistTask { Text = "Макет", Done = true };
        ChecklistTask t2 = new ChecklistTask { Text = "Печать", Done = false };
        firstList.ChecklistTasks.Add(t1);firstList.ChecklistTasks.Add(t2);
        SheetData secondList = new SheetData { IsChecklist = true, ChecklistTitle = "Дом" };
        secondList.ChecklistTasks.Add(new ChecklistTask { Text = "Задача", Done = false });
        if(!firstList.MoveChecklistTask(t2,-1)||firstList.MoveChecklistTask(t2,-1)||secondList.ChecklistTasks.Count!=1)return 15;
        if(!ChecklistPane.VerifyLayout(firstList))return 16;
        source.Add(firstList);source.Add(secondList);
        source.Add(new SheetData { IsQr=true, QrText="https://example.invalid/", QrRound=true, QrTransparent=true, QrPixels=2400, QrInk=Color.DarkGreen.ToArgb(), QrVCard=true, QrLogoPercent=19, QrWideMargin=true, QrDotMode=1, QrContactData=new QrContact{First="Тест",Last="Контакт",Phone="000"} });
        if (!QrDesign.SelfTest()) return 17;
        if (!ImageOptimizerEngine.SelfTest()) return 18;
        if (!ImageOptimizerPane.VerifyLayout()) return 19;
        if (!QrPane.VerifyCompactLayout()) return 23;
        source.Add(new SheetData { IsImageOptimizer=true, ImageMode=2, ImageFormat=3,ImageQuality=74,ImageMaxSide=1800,ImageStrip=true, ImageCompression=26, ImageSameFolder=false, ImageOverwrite=true, ImageDestination=@"fixtures\images" });
        if (!PressPane.SelfTest()) return 20;
        source.Add(new SheetData { IsPress = true, PressValues = "320|450|90|50|5|2,5" });
        source.Add(new SheetData { IsPalettes=true, PaletteMode=1, PalettePreset=4, PaletteHarmony=2, PaletteBase=unchecked((int)0xFF123456) });
        source.Add(new SheetData { IsClipboard=true });
        if (!DoomBundle.VerifyResources()) return 13;
        if (!DoomPane.VerifyLayout()) return 14;
        if (!DoomPane.BuildArguments(@"fixtures\my game.wad").StartsWith("-iwad \"")) return 12;
        if (samplePicker.PickerHistory.Count != 20 || PickerPane.CmykCode(Color.Black) != "0, 0, 0, 100" || PickerPane.RgbCode(Color.Red) != "255, 0, 0") return 9;
        XmlSerializer serializer = new XmlSerializer(typeof(List<SheetData>));
        using (MemoryStream stream = new MemoryStream())
        {
            SheetStorage.Write(stream, source);
            stream.Position = 0;
            List<SheetData> result = (List<SheetData>)serializer.Deserialize(stream);
            return result.Count == 11 && result[10].IsClipboard && String.IsNullOrEmpty(result[10].Text) && !result[0].IsClipboard && !result[0].IsPalettes && result[9].IsPalettes && result[9].PaletteMode==1 && result[9].PalettePreset==4 && result[9].PaletteHarmony==2 && result[9].PaletteBase==source[9].PaletteBase && result[8].IsPress && result[8].PressValues == source[8].PressValues && result[7].IsImageOptimizer && result[7].ImageMode==2 && result[7].ImageFormat==3 && result[7].ImageQuality==74 && result[7].ImageMaxSide==1800 && result[7].ImageStrip && result[7].ImageCompression==26 && !result[7].ImageSameFolder && result[7].ImageOverwrite && result[7].ImageDestination==@"fixtures\images" && result[6].IsQr && result[6].QrText=="https://example.invalid/" && result[6].QrRound && result[6].QrTransparent && result[6].QrPixels==2400 && result[6].QrInk==Color.DarkGreen.ToArgb() && result[6].QrVCard && result[6].QrLogoPercent==19 && result[6].QrWideMargin && result[6].QrDotMode==1 && result[6].QrContactData.First=="Тест" && result[6].QrContactData.Phone=="000" && result[4].IsChecklist && result[4].ChecklistTitle=="Заказы" &&
                result[4].ChecklistTasks.Count==2 && result[4].ChecklistTasks[0].Text=="Печать" && !result[4].ChecklistTasks[0].Done &&
                result[4].ChecklistTasks[1].Text=="Макет" && result[4].ChecklistTasks[1].Done &&
                result[5].IsChecklist && result[5].ChecklistTitle=="Дом" && result[5].ChecklistTasks.Count==1 &&
                result[5].ChecklistTasks[0].Text=="Задача" && !result[5].ChecklistTasks[0].Done && result[3].IsDoom && result[3].DoomExecutable == @"fixtures\engine.exe" && result[3].DoomWad == @"fixtures\mygame.wad" && result[2].IsPicker && result[2].PickerHistory.Count == 20 && result[2].PickerHistory[0] == result[2].PickedColor && PickerPane.HexCode(Color.FromArgb(result[2].PickedColor)) == "#1A2BFC" && result[1].IsCalculator && result[1].Text == "2+3" && result[1].CalcResult == "5" && !result[0].IsCalculator && result[0].Text == source[0].Text && result[0].X == -250 && result[0].FontSize == 15 && result[0].RoundedCorners && result[0].Closed ? 0 : 1;
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        bool selfTest=args.Length==1 && args[0]=="--self-test";
        bool uiTest=args.Length==1 && args[0]=="--ui-test";
        bool updater=args.Length==6 && args[0]=="--apply-update";
        IsPreview=PreviewBuild&&!selfTest&&!uiTest;
        if(IsPreview&&updater)return 1;
        if(IsPreview)ShporaLog.UseTestFolder(Path.Combine(ProfileFolder,"logs"));
        if(selfTest||uiTest) ShporaLog.UseTestFolder(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","build","test-logs")));
        AppDomain.CurrentDomain.UnhandledException += delegate(object sender,UnhandledExceptionEventArgs e)
        {
            ShporaLog.Error("fatal.unhandled terminating="+e.IsTerminating,e.ExceptionObject as Exception);
        };
        AppDomain.CurrentDomain.ProcessExit += delegate { ShporaLog.Write("process.exit"); };
        try
        {
            ShporaLog.Write("process.start version="+UpdateDialog.CurrentVersion+" mode="+(selfTest?"self-test":uiTest?"ui-test":updater?"updater":IsPreview?(ClipboardPreview?"clipboard-preview":"palettes-preview"):"normal"));
            QrLibrary.InstallResolver();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            if(selfTest) { int code=SelfTest(); ShporaLog.Write("self-test.exit code="+code); return code; }
            if(updater) { int code=UpdateAgent.Run(args); ShporaLog.Write("updater.exit code="+code); return code; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if(uiTest) return UiRegression.Run();
            bool first;
            using (Mutex mutex = new Mutex(true, IsPreview?(ClipboardPreview?@"Local\ShporaClipboardPreview":@"Local\ShporaPalettesPreview"):@"Local\ShporaNotes", out first))
            {
                if (!first) { ShporaLog.Write("process.duplicate"); MessageBox.Show(IsPreview?Program.PreviewTitle+" уже запущен.":"Шпора уже запущена."); return 0; }
                Application.Run(IsPreview?new SheetManager(ProfileFolder,delegate{return null;},true):new SheetManager());
            }
            ShporaLog.Write("process.normal_exit");
            return 0;
        }
        catch(Exception ex)
        {
            ShporaLog.Error("fatal.main",ex);
            if(!selfTest&&!uiTest)
                MessageBox.Show("Шпора завершилась из-за ошибки. Подробности в журнале:\r\n"+ShporaLog.FilePath,"Шпора",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}

