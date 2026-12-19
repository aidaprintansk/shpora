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

public class SheetData
{
    public string Text = "";
    public bool IsCalculator = false;
    public bool IsPicker = false;
    public int PickedColor = ColorWhite();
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
}

public class SheetManager : ApplicationContext
{
    public List<SheetData> Data = new List<SheetData>();
    readonly Dictionary<SheetData, Sheet> windows = new Dictionary<SheetData, Sheet>();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Shpora");
    bool saveWarning, readFailed;
    bool threadExiting;
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    readonly ToolStripMenuItem trayToggle = new ToolStripMenuItem("Свернуть все листки в трей");
    Icon trayIcon;
    DateTime lastTrayClick = DateTime.MinValue;
    public bool IsExiting { get; private set; }
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public SheetManager()
    {
        timer.Interval = 350;
        timer.Tick += delegate { timer.Stop(); Save(); };
        SetupTray();
        Load();
        foreach (SheetData d in Data) if (!d.Closed) Open(d);
        if (windows.Count == 0)
        {
            SheetData last = null;
            foreach (SheetData d in Data)
                if (last == null || d.ClosedAt > last.ClosedAt) last = d;
            if (last != null) Open(last); else NewSheet(null);
        }
    }
    void SetupTray()
    {
        trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        if (trayIcon == null) trayIcon = (Icon)SystemIcons.Application.Clone();
        tray.Icon = trayIcon;
        tray.Text = "Шпора";
        trayMenu.Items.Add(trayToggle);
        trayToggle.Click += delegate { ToggleAllSheets(); };
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Выход", null, delegate
        {
            if (!Save()) return;
            IsExiting = true;
            Application.Exit();
        });
        trayMenu.Opening += delegate
        {
            trayToggle.Text = AnySheetVisible() ? "Свернуть все листки в трей" : "Показать все листки";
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
        Save();
        foreach (Sheet f in new List<Sheet>(windows.Values))
            if (!f.IsDisposed) f.Hide();
        trayToggle.Text = "Показать все листки";
    }

    public void ShowAllSheets()
    {
        Sheet last = null;
        foreach (Sheet f in new List<Sheet>(windows.Values))
        {
            if (f.IsDisposed) continue;
            f.WindowState = FormWindowState.Normal;
            f.Show();
            last = f;
        }
        if (last != null) last.Activate();
        trayToggle.Text = "Свернуть все листки в трей";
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
    void NewLeaf(SheetData parent, bool calculator, bool picker)
    {
        SheetData d = new SheetData();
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
        if (calculator) { d.W = Math.Max(240, d.W); d.H = Math.Max(285, d.H); }
        if (picker) { d.W = 220; d.H = 90; }
        Data.Add(d); Open(d); Save();
    }
    public void Open(SheetData d)
    {
        if (windows.ContainsKey(d)) return;
        d.Closed = false;
        Sheet f = new Sheet(this, d);
        windows.Add(d, f); f.Show(); QueueSave();
    }
    public void Closed(SheetData d)
    {
        windows.Remove(d); Save();
        if (windows.Count == 0) { timer.Stop(); ExitThread(); }
    }
    public void QueueSave() { timer.Stop(); timer.Start(); }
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
            catch { }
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
        if (readFailed) return false;
        try
        {
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "sheets.xml"), temp = file + ".tmp";
            using (FileStream f = File.Create(temp))
                SheetStorage.Write(f, Data);
            if (File.Exists(file)) File.Replace(temp, file, file + ".bak");
            else File.Move(temp, file);
            saveWarning = false;
            return true;
        }
        catch (Exception ex)
        {
            if (!saveWarning) MessageBox.Show("Ошибка сохранения: " + ex.Message);
            saveWarning = true;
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

// Paint our own small glyphs rather than relying on font metrics or themes.
sealed class NoteButton : Button
{
    readonly bool isMinimize;
    bool hovered;

    public NoteButton(bool minimize)
    {
        isMinimize = minimize;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        TabStop = false;
        Cursor = Cursors.Hand;
        Text = "";
        AccessibleName = minimize ? "Свернуть листок" : "Параметры";
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hovered = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (hovered)
        {
            using (SolidBrush hover = new SolidBrush(Color.FromArgb(22, ForeColor)))
                g.FillRectangle(hover, ClientRectangle);
        }
        float x = ClientSize.Width / 2f, y = ClientSize.Height / 2f;
        if (isMinimize)
        {
            using (Pen pen = new Pen(ForeColor, 1.8f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, x - 5f, y + 4f, x + 5f, y + 4f);
            }
        }
        else
        {
            using (Pen pen = new Pen(ForeColor, 1.6f))
                g.DrawEllipse(pen, x - 4.5f, y - 4.5f, 9f, 9f);
        }
    }
}

public class Sheet : Form
{
    readonly SheetManager manager;
    readonly SheetData data;
    readonly RichTextBox editor = new RichTextBox();
    readonly CalculatorPane calculator;
    readonly PickerPane picker;
    readonly NoteButton button = new NoteButton(false);
    readonly NoteButton minimize = new NoteButton(true);
    readonly ToolTip hint = new ToolTip();
    ContextMenuStrip menu;
    public Sheet(SheetManager m, SheetData d)
    {
        manager = m; data = d;
        Text = d.IsPicker ? "Шпора — Picker" : (d.IsCalculator ? "Шпора — калькулятор" : "Шпора");
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = true;
        MinimumSize = d.IsPicker ? new Size(160, 82) : (d.IsCalculator ? new Size(210, 250) : new Size(130, 85));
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
        editor.Text = d.IsCalculator || d.IsPicker ? "" : (d.Text ?? "");
        if (d.IsCalculator) calculator = new CalculatorPane(d, manager.QueueSave, delegate(bool selection) { CopyText(selection); });
        if (d.IsPicker) picker = new PickerPane(d, SelectScreenColor, delegate { CopyText(false); });
        button.Click += ShowMenu;
        minimize.Click += delegate
        {
            RememberBounds();
            manager.Save();
            WindowState = FormWindowState.Minimized;
        };
        hint.SetToolTip(button, "Параметры");
        hint.SetToolTip(minimize, "Свернуть листок");
        if (picker != null) Controls.Add(picker);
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
        Move += delegate { RememberBounds(); };
        Resize += delegate { if (WindowState == FormWindowState.Normal) RepositionControls(); RememberBounds(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            RememberBounds(); if (calculator == null && picker == null) data.Text = editor.Text;
            if (e.CloseReason == CloseReason.UserClosing && !manager.IsUpdating && !manager.IsExiting)
            { data.Closed = true; data.ClosedAt = DateTime.Now.Ticks; }
            manager.Save();
        };
        FormClosed += delegate
        {
            if (menu != null) menu.Dispose();
            if (calculator != null || picker != null) editor.Dispose();
            hint.Dispose();
            manager.Closed(data);
        };
        Shown += delegate { if (picker != null) picker.Focus(); else if (calculator != null) calculator.FocusInput(); else editor.Focus(); };
    }
    void RepositionControls()
    {
        Rectangle content = new Rectangle(9, 24, Math.Max(10, ClientSize.Width - 18), Math.Max(10, ClientSize.Height - 33));
        if (picker != null) picker.Bounds = content;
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
        if (picker != null)
        {
            picker.ApplyStyle(BackColor, editor.ForeColor, editor.Font);
            MinimumSize = picker.MinimumLeafSize;
        }
        button.BackColor = BackColor; button.ForeColor = editor.ForeColor;
        minimize.BackColor = BackColor; minimize.ForeColor = editor.ForeColor;
        button.Invalidate(); minimize.Invalidate();
        Invalidate();
    }
    void CopyText(bool selection)
    {
        string text = picker != null ? PickerPane.HexCode(Color.FromArgb(data.PickedColor)) : calculator == null ?
            (selection && editor.SelectionLength > 0 ? editor.SelectedText : editor.Text) :
            (selection && calculator.Input.SelectionLength > 0 ? calculator.Input.SelectedText : data.CalcResult);
        if (String.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); hint.Show("Скопировано", button, 0, 25, 900); }
        catch { hint.Show("Буфер обмена занят", button, 0, 25, 900); }
    }
    void ShowMenu(object sender, EventArgs e)
    {
        if (menu != null) menu.Dispose();
        menu = new ContextMenuStrip();
        menu.Items.Add("Шрифт и размер...", null, delegate
        {
            using (FontDialog f = new FontDialog())
            {
                f.Font = editor.Font; f.ShowEffects = false;
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    data.FontName = f.Font.Name; data.FontSize = f.Font.Size;
                    data.FontStyle = (int)f.Font.Style; ApplyStyle(); manager.Save();
                }
            }
        });
        menu.Items.Add("Цвет шрифта...", null, delegate { PickColor(false); });
        menu.Items.Add("Цвет листка...", null, delegate { PickColor(true); });
        ToolStripMenuItem corners = new ToolStripMenuItem("Скруглённые углы");
        corners.Checked = data.RoundedCorners;
        corners.Click += delegate
        {
            data.RoundedCorners = !data.RoundedCorners;
            ApplyCorners();
            Invalidate();
            manager.Save();
        };
        menu.Items.Add(corners);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(picker != null ? "Копировать HEX" : (calculator == null ? "Копировать весь текст" : "Копировать результат"), null, delegate { CopyText(false); });
        menu.Items.Add("Добавить листок", null, delegate { manager.NewSheet(data); });
        ToolStripMenuItem programs = new ToolStripMenuItem("Программы");
        programs.DropDownItems.Add("Калькулятор", null, delegate { manager.NewCalculator(data); });
        programs.DropDownItems.Add("Picker", null, delegate { manager.NewPicker(data); });
        menu.Items.Add(programs);
        menu.Items.Add("Свернуть все листки в трей", null, delegate { manager.HideAllSheets(); });
        ToolStripMenuItem restore = new ToolStripMenuItem("Закрытые листки");
        foreach (SheetData d in manager.Data)
        {
            if (!d.Closed) continue;
            SheetData item = d;
            string caption = String.IsNullOrWhiteSpace(d.Text) ? "Пустой листок" : d.Text.Replace("\r", " ").Replace("\n", " ");
            if (d.IsCalculator) caption = "Калькулятор: " + (String.IsNullOrWhiteSpace(d.Text) ? "новый" : d.Text);
            if (d.IsPicker) caption = "Picker: " + PickerPane.HexCode(Color.FromArgb(d.PickedColor));
            if (caption.Length > 38) caption = caption.Substring(0, 38) + "...";
            restore.DropDownItems.Add(caption, null, delegate { manager.Open(item); });
        }
        restore.Enabled = restore.DropDownItems.Count > 0; menu.Items.Add(restore);
        menu.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem startup = new ToolStripMenuItem("Запускать вместе с Windows");
        startup.Checked = manager.StartupEnabled();
        startup.Click += delegate { manager.SetStartup(!manager.StartupEnabled()); };
        menu.Items.Add(startup);
        menu.Items.Add("Проверить обновления...", null, delegate
        {
            using (UpdateDialog update = new UpdateDialog(manager)) update.ShowDialog(this);
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Закрыть листок", null, delegate { Close(); });
        menu.Show(button, new Point(button.Width, button.Height), ToolStripDropDownDirection.BelowLeft);
    }
    void SelectScreenColor()
    {
        if (picker == null) return;
        try
        {
            Hide();
            Color chosen;
            if (ScreenPicker.TryPick(out chosen))
            {
                data.PickedColor = chosen.ToArgb();
                picker.RefreshColor();
                manager.Save();
            }
        }
        catch (Exception ex) { MessageBox.Show("Не удалось выбрать цвет: " + ex.Message, "Picker"); }
        finally { if (!IsDisposed) { Show(); Activate(); } }
    }
    void PickColor(bool paper)
    {
        using (ColorDialog dialog = new ColorDialog())
        {
            dialog.FullOpen = true; dialog.Color = Color.FromArgb(paper ? data.Paper : data.Ink);
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                if (paper) data.Paper = dialog.Color.ToArgb(); else data.Ink = dialog.Color.ToArgb();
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




public sealed class PickerPane : Panel
{
    readonly SheetData data;
    readonly Button swatch = new Button();
    readonly Button hex = new Button();
    readonly ToolTip hint = new ToolTip();

    public PickerPane(SheetData sheet, Action pick, Action copy)
    {
        data = sheet;
        swatch.FlatStyle = FlatStyle.Flat;
        swatch.FlatAppearance.BorderSize = 1;
        swatch.UseVisualStyleBackColor = false;
        swatch.Cursor = Cursors.Hand;
        swatch.AccessibleName = "Выбрать цвет на экране";
        swatch.Click += delegate { pick(); };
        hint.SetToolTip(swatch, "Выбрать цвет на экране (Esc — отмена)");
        hex.FlatStyle = FlatStyle.Flat;
        hex.FlatAppearance.BorderSize = 0;
        hex.UseVisualStyleBackColor = false;
        hex.TextAlign = ContentAlignment.MiddleLeft;
        hex.Padding = new Padding(3, 0, 0, 0);
        hex.Cursor = Cursors.Hand;
        hex.AccessibleName = "Копировать HEX";
        hex.Click += delegate { copy(); };
        hint.SetToolTip(hex, "Копировать HEX");
        Controls.Add(swatch); Controls.Add(hex);
        Resize += delegate { Arrange(); };
        Disposed += delegate { hint.Dispose(); };
        RefreshColor();
    }

    public static string HexCode(Color color)
    {
        return String.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
    }

    public Size MinimumLeafSize
    {
        get
        {
            int side = Math.Max(34, TextRenderer.MeasureText("M", hex.Font).Height + 8);
            int textWidth = TextRenderer.MeasureText("#FFFFFF", hex.Font).Width + 18;
            return new Size(Math.Max(160, side + textWidth + 26), Math.Max(82, side + 38));
        }
    }

    void Arrange()
    {
        int side = Math.Max(20, Math.Min(Math.Max(34, TextRenderer.MeasureText("M", hex.Font).Height + 8), ClientSize.Height - 4));
        int top = Math.Max(0, (ClientSize.Height - side) / 2);
        swatch.Bounds = new Rectangle(3, top, side, side);
        hex.Bounds = new Rectangle(side + 10, top, Math.Max(16, ClientSize.Width - side - 10), side);
    }

    public void ApplyStyle(Color paper, Color ink, Font font)
    {
        BackColor = paper;
        hex.BackColor = paper; hex.ForeColor = ink; hex.Font = font;
        hex.FlatAppearance.MouseOverBackColor = paper;
        hex.FlatAppearance.MouseDownBackColor = paper;
        swatch.FlatAppearance.BorderColor = ink;
        RefreshColor();
        Arrange();
    }

    public void RefreshColor()
    {
        Color color = Color.FromArgb(data.PickedColor);
        swatch.BackColor = color;
        swatch.FlatAppearance.MouseOverBackColor = color;
        swatch.FlatAppearance.MouseDownBackColor = color;
        hex.Text = HexCode(color);
        swatch.Invalidate(); hex.Invalidate();
    }
}

sealed class ScreenPicker : Form
{
    readonly Bitmap image;
    Color selected;
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    public static bool TryPick(out Color result)
    {
        result = Color.Empty;
        IntPtr previous = IntPtr.Zero;
        try
        {
            try { previous = SetThreadDpiAwarenessContext(new IntPtr(-4)); }
            catch (EntryPointNotFoundException) { }
            try { DwmFlush(); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            Thread.Sleep(70);
            Rectangle area = new Rectangle(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
            if (area.Width <= 0 || area.Height <= 0 || (long)area.Width * area.Height > 100000000)
                throw new InvalidOperationException("Слишком большая область экрана.");
            using (Bitmap capture = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(capture))
                    g.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);
                using (ScreenPicker overlay = new ScreenPicker(area, capture))
                {
                    if (overlay.ShowDialog() != DialogResult.OK) return false;
                    result = overlay.selected;
                    return true;
                }
            }
        }
        finally
        {
            if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
        }
    }

    ScreenPicker(Rectangle area, Bitmap capture)
    {
        image = capture;
        Text = "Picker — нажмите на цвет; Esc для отмены";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        Bounds = area;
        KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
        };
        MouseDown += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; Close(); return; }
            if (e.Button != MouseButtons.Left) return;
            int x = Math.Max(0, Math.Min(image.Width - 1, (int)((long)e.X * image.Width / Math.Max(1, ClientSize.Width))));
            int y = Math.Max(0, Math.Min(image.Height - 1, (int)((long)e.Y * image.Height / Math.Max(1, ClientSize.Height))));
            Color pixel = image.GetPixel(x, y);
            selected = Color.FromArgb(pixel.R, pixel.G, pixel.B);
            DialogResult = DialogResult.OK;
            Close();
        };
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // Frozen screen capture is painted in one pass below.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (image.Width == ClientSize.Width && image.Height == ClientSize.Height)
            e.Graphics.DrawImageUnscaled(image, 0, 0);
        else
        {
            e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(image, ClientRectangle);
        }
    }
}

public sealed class CalculatorPane : Panel
{
    readonly SheetData data;
    readonly Action changed;
    readonly Action<bool> copy;
    readonly TableLayoutPanel table = new TableLayoutPanel();
    readonly TableLayoutPanel keys = new TableLayoutPanel();
    readonly Button result = new Button();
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
        result.TabStop = false;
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
            Button b = new Button();
            b.Text = key;
            b.Dock = DockStyle.Fill;
            b.Margin = new Padding(1);
            b.Padding = new Padding(0);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.UseVisualStyleBackColor = false;
            b.TabStop = false;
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
            result.Text = "Ошибка: " + ex.Message;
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
    readonly Label message = new Label();
    readonly ProgressBar progress = new ProgressBar();
    readonly SheetManager manager;
    readonly Button apply = new Button();
    readonly Button setup = new Button();
    readonly Button portable = new Button();
    readonly Button close = new Button();
    readonly Version current;
    string tag;
    bool downloading;
    bool hasUpdate;

    public UpdateDialog(SheetManager owner)
    {
        manager = owner;
        Version installed = typeof(UpdateDialog).Assembly.GetName().Version;
        current = new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));
        Text = "Обновление Шпоры";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        TopMost = true;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(420, 231);
        message.Bounds = new Rectangle(16, 16, 388, 78);
        message.Text = "Установленная версия: " + current + "\r\nПроверяем обновления…";
        progress.Bounds = new Rectangle(16, 101, 388, 8);
        progress.Style = ProgressBarStyle.Marquee;
        apply.Text = "Обновить";
        apply.Bounds = new Rectangle(16, 120, 388, 36);
        apply.Font = new Font("Segoe UI", 11, FontStyle.Bold);
        apply.Enabled = false;
        apply.Click += delegate { AutomaticUpdate(); };
        setup.Text = "Скачать установщик";
        setup.Bounds = new Rectangle(16, 163, 185, 30);
        portable.Text = "Скачать portable";
        portable.Bounds = new Rectangle(210, 163, 194, 30);
        close.Text = "Закрыть";
        close.Bounds = new Rectangle(320, 201, 84, 23);
        setup.Enabled = false;
        portable.Enabled = false;
        setup.Click += delegate { Download(false); };
        portable.Click += delegate { Download(true); };
        close.Click += delegate { if (!downloading) Close(); };
        Controls.Add(message); Controls.Add(progress); Controls.Add(apply); Controls.Add(setup); Controls.Add(portable); Controls.Add(close);
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        { if (downloading && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        Shown += delegate { Check(); };
    }

    sealed class ReleaseClient : WebClient
    {
        public ReleaseClient()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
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

    void Check()
    {
        BackgroundWorker worker = new BackgroundWorker();
        worker.DoWork += delegate(object sender, DoWorkEventArgs e)
        {
            using (ReleaseClient client = new ReleaseClient())
            {
                string json = client.DownloadString(Api);
                Dictionary<string, object> release = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                string latest = Convert.ToString(release["tag_name"]);
                ParseTag(latest);
                e.Result = latest;
            }
        };
        worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
        {
            worker.Dispose();
            if (IsDisposed || Disposing) return;
            progress.Visible = false;
            if (e.Error != null)
            {
                message.Text = "Установленная версия: " + current + "\r\nНе удалось проверить обновления. Проверьте подключение к интернету и повторите попытку.";
                return;
            }
            tag = (string)e.Result;
            Version latest = ParseTag(tag);
            hasUpdate = latest > current;
            message.Text = "Установленная версия: " + current + "\r\nПоследняя версия: " + latest + "\r\n" +
                (hasUpdate ? "Доступно обновление. Нажмите «Обновить»." : "У вас актуальная версия.");
            apply.Enabled = hasUpdate;
            setup.Enabled = hasUpdate;
            portable.Enabled = hasUpdate;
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
    static int SelfTest()
    {
        if (PickerPane.HexCode(Color.FromArgb(26, 43, 252)) != "#1A2BFC") return 8;
        if (ExpressionCalculator.Evaluate("2+3*4") != 14m ||
            ExpressionCalculator.Evaluate("(2+3)×4") != 20m ||
            ExpressionCalculator.Evaluate("-2,5×4+10%") != -9.9m ||
            ExpressionCalculator.Evaluate("0.1+0.2") != 0.3m) return 5;
        try { ExpressionCalculator.Evaluate("4/0"); return 6; }
        catch (DivideByZeroException) { }
        try { ExpressionCalculator.Evaluate("(1+2"); return 7; }
        catch (FormatException) { }
        if (UpdateDialog.ParseTag("v1.2.3") != new Version(1, 2, 3)) return 3;
        string testHash = new string('a', 64);
        if (UpdateDialog.ParseChecksum(testHash + "  Shpora-Setup.exe\r\n", "Shpora-Setup.exe") != testHash) return 4;
        List<SheetData> source = new List<SheetData>();
        source.Add(new SheetData { Text = "Строка 1\r\nСтрока 2", X = -250, FontSize = 15, RoundedCorners = true, Closed = true });
        source.Add(new SheetData { IsCalculator = true, Text = "2+3", CalcResult = "5" });
        source.Add(new SheetData { IsPicker = true, PickedColor = Color.FromArgb(26, 43, 252).ToArgb() });
        XmlSerializer serializer = new XmlSerializer(typeof(List<SheetData>));
        using (MemoryStream stream = new MemoryStream())
        {
            SheetStorage.Write(stream, source);
            stream.Position = 0;
            List<SheetData> result = (List<SheetData>)serializer.Deserialize(stream);
            return result.Count == 3 && result[2].IsPicker && PickerPane.HexCode(Color.FromArgb(result[2].PickedColor)) == "#1A2BFC" && result[1].IsCalculator && result[1].Text == "2+3" && result[1].CalcResult == "5" && !result[0].IsCalculator && result[0].Text == source[0].Text && result[0].X == -250 && result[0].FontSize == 15 && result[0].RoundedCorners && result[0].Closed ? 0 : 1;
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--self-test") return SelfTest();
        if (args.Length == 6 && args[0] == "--apply-update") return UpdateAgent.Run(args);
        bool first;
        using (Mutex mutex = new Mutex(true, @"Local\ShporaNotes", out first))
        {
            if (!first) { MessageBox.Show("Шпора уже запущена."); return 0; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SheetManager());
        }
        return 0;
    }
}
