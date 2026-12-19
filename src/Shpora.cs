using System;
using System.IO;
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
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public SheetManager()
    {
        timer.Interval = 350;
        timer.Tick += delegate { timer.Stop(); Save(); };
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
    public void NewSheet(SheetData parent)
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
    public void Save()
    {
        if (readFailed) return;
        try
        {
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "sheets.xml"), temp = file + ".tmp";
            using (FileStream f = File.Create(temp))
                SheetStorage.Write(f, Data);
            if (File.Exists(file)) File.Replace(temp, file, file + ".bak");
            else File.Move(temp, file);
            saveWarning = false;
        }
        catch (Exception ex)
        {
            if (!saveWarning) MessageBox.Show("Ошибка сохранения: " + ex.Message);
            saveWarning = true;
        }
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
                g.DrawLine(pen, x - 5f, y, x + 5f, y);
            }
        }
        else
        {
            using (SolidBrush ink = new SolidBrush(ForeColor))
            {
                for (int i = -1; i <= 1; i++)
                    g.FillEllipse(ink, x + i * 4.5f - 1.4f, y - 1.4f, 2.8f, 2.8f);
            }
        }
    }
}

public class Sheet : Form
{
    readonly SheetManager manager;
    readonly SheetData data;
    readonly RichTextBox editor = new RichTextBox();
    readonly NoteButton button = new NoteButton(false);
    readonly NoteButton minimize = new NoteButton(true);
    readonly ToolTip hint = new ToolTip();
    ContextMenuStrip menu;
    public Sheet(SheetManager m, SheetData d)
    {
        manager = m; data = d;
        Text = "Шпора";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = true;
        MinimumSize = new Size(130, 85);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Bounds = new Rectangle(d.X, d.Y, Math.Max(130, d.W), Math.Max(85, d.H));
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
        editor.Text = d.Text ?? "";
        button.Click += ShowMenu;
        minimize.Click += delegate
        {
            RememberBounds();
            manager.Save();
            WindowState = FormWindowState.Minimized;
        };
        hint.SetToolTip(button, "Параметры");
        hint.SetToolTip(minimize, "Свернуть листок");
        Controls.Add(editor); Controls.Add(button); Controls.Add(minimize);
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
            RememberBounds(); data.Text = editor.Text;
            if (e.CloseReason == CloseReason.UserClosing)
            { data.Closed = true; data.ClosedAt = DateTime.Now.Ticks; }
            manager.Save();
        };
        FormClosed += delegate
        {
            if (menu != null) menu.Dispose();
            hint.Dispose();
            manager.Closed(data);
        };
        Shown += delegate { editor.Focus(); };
    }
    void RepositionControls()
    {
        editor.Bounds = new Rectangle(9, 24, Math.Max(10, ClientSize.Width - 18), Math.Max(10, ClientSize.Height - 33));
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
        button.BackColor = BackColor; button.ForeColor = editor.ForeColor;
        minimize.BackColor = BackColor; minimize.ForeColor = editor.ForeColor;
        button.Invalidate(); minimize.Invalidate();
        Invalidate();
    }
    void CopyText(bool selection)
    {
        string text = selection && editor.SelectionLength > 0 ? editor.SelectedText : editor.Text;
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
        menu.Items.Add("Копировать весь текст", null, delegate { CopyText(false); });
        menu.Items.Add("Добавить листок", null, delegate { manager.NewSheet(data); });
        ToolStripMenuItem restore = new ToolStripMenuItem("Закрытые листки");
        foreach (SheetData d in manager.Data)
        {
            if (!d.Closed) continue;
            SheetData item = d;
            string caption = String.IsNullOrWhiteSpace(d.Text) ? "Пустой листок" : d.Text.Replace("\r", " ").Replace("\n", " ");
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
            using (UpdateDialog update = new UpdateDialog()) update.ShowDialog(this);
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Закрыть листок", null, delegate { Close(); });
        menu.Show(button, new Point(button.Width, button.Height), ToolStripDropDownDirection.BelowLeft);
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


public class UpdateDialog : Form
{
    const string Api = "https://api.github.com/repos/aidaprintansk/shpora/releases/latest";
    const string ReleaseBase = "https://github.com/aidaprintansk/shpora/releases/download/";
    readonly Label message = new Label();
    readonly ProgressBar progress = new ProgressBar();
    readonly Button setup = new Button();
    readonly Button portable = new Button();
    readonly Button close = new Button();
    readonly Version current;
    string tag;
    bool downloading;
    bool hasUpdate;

    public UpdateDialog()
    {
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
        ClientSize = new Size(420, 190);
        message.Bounds = new Rectangle(16, 16, 388, 78);
        message.Text = "Установленная версия: " + current + "\r\nПроверяем обновления…";
        progress.Bounds = new Rectangle(16, 101, 388, 8);
        progress.Style = ProgressBarStyle.Marquee;
        setup.Text = "Скачать установщик";
        setup.Bounds = new Rectangle(16, 127, 185, 33);
        portable.Text = "Скачать portable";
        portable.Bounds = new Rectangle(210, 127, 194, 33);
        close.Text = "Закрыть";
        close.Bounds = new Rectangle(320, 164, 84, 23);
        setup.Enabled = false;
        portable.Enabled = false;
        setup.Click += delegate { Download(false); };
        portable.Click += delegate { Download(true); };
        close.Click += delegate { if (!downloading) Close(); };
        Controls.Add(message); Controls.Add(progress); Controls.Add(setup); Controls.Add(portable); Controls.Add(close);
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
                (hasUpdate ? "Доступно обновление. Выберите файл для скачивания." : "У вас актуальная версия.");
            setup.Enabled = hasUpdate;
            portable.Enabled = hasUpdate;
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
        setup.Enabled = portable.Enabled = close.Enabled = false;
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
            close.Enabled = setup.Enabled = portable.Enabled = true;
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

static class Program
{
    static int SelfTest()
    {
        if (UpdateDialog.ParseTag("v1.2.3") != new Version(1, 2, 3)) return 3;
        string testHash = new string('a', 64);
        if (UpdateDialog.ParseChecksum(testHash + "  Shpora-Setup.exe\r\n", "Shpora-Setup.exe") != testHash) return 4;
        List<SheetData> source = new List<SheetData>();
        source.Add(new SheetData { Text = "Строка 1\r\nСтрока 2", X = -250, FontSize = 15, RoundedCorners = true, Closed = true });
        XmlSerializer serializer = new XmlSerializer(typeof(List<SheetData>));
        using (MemoryStream stream = new MemoryStream())
        {
            SheetStorage.Write(stream, source);
            stream.Position = 0;
            List<SheetData> result = (List<SheetData>)serializer.Deserialize(stream);
            return result.Count == 1 && result[0].Text == source[0].Text && result[0].X == -250 && result[0].FontSize == 15 && result[0].RoundedCorners && result[0].Closed ? 0 : 1;
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--self-test") return SelfTest();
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
