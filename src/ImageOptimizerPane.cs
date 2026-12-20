using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.ComponentModel;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

sealed class ImageOptimizerEngine : IDisposable
{
    readonly string root, exe, jpegtran;
    static readonly string[] formats={"","jpg","png","webp","avif"};
    public ImageOptimizerEngine()
    {
        root=Path.Combine(Path.GetTempPath(),"Shpora-images-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            using(Stream input=typeof(ImageOptimizerEngine).Assembly.GetManifestResourceStream("Shpora.Images.zip"))
            using(ZipArchive zip=new ZipArchive(input,ZipArchiveMode.Read))
                foreach(ZipArchiveEntry entry in zip.Entries)
                {
                    string p=Path.GetFullPath(Path.Combine(root,entry.FullName));
                    if(!p.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Invalid engine archive");
                    if(String.IsNullOrEmpty(entry.Name)){Directory.CreateDirectory(p);continue;}
                    Directory.CreateDirectory(Path.GetDirectoryName(p));
                    using(Stream src=entry.Open())using(Stream dst=File.Create(p))src.CopyTo(dst);
                }
            string[] engines=Directory.GetFiles(root,"magick.exe",SearchOption.AllDirectories);
            if(engines.Length!=1)throw new IOException("ImageMagick not found");
            exe=engines[0];
            string[] jpeg=Directory.GetFiles(root,"jpegtran.exe",SearchOption.AllDirectories);
            if(jpeg.Length!=1)throw new IOException("jpegtran not found");jpegtran=jpeg[0];
            // Disable external processes, network/document coders and indirect file reads.
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(exe),"policy.xml"),
                "<policymap><policy domain='delegate' rights='none' pattern='*'/><policy domain='filter' rights='none' pattern='*'/><policy domain='path' rights='none' pattern='@*'/><policy domain='coder' rights='none' pattern='*'/><policy domain='coder' rights='read|write' pattern='{JPEG,PNG,WEBP,HEIC,AVIF,ICC,ICM}'/><policy domain='resource' name='width' value='24000'/><policy domain='resource' name='height' value='24000'/><policy domain='resource' name='area' value='120MP'/><policy domain='resource' name='memory' value='384MiB'/><policy domain='resource' name='map' value='768MiB'/><policy domain='resource' name='disk' value='2GiB'/><policy domain='resource' name='list-length' value='2'/><policy domain='resource' name='thread' value='4'/></policymap>");
        }catch{Dispose();throw;}
    }
    public static string Extension(string path)
    {
        string e=Path.GetExtension(path).ToLowerInvariant().TrimStart('.');
        if(e=="jpeg")e="jpg";
        return Array.IndexOf(formats,e)>0?e:null;
    }
    static string Coder(string ext){return ext=="jpg"?"JPEG":ext=="avif"?"AVIF":ext.ToUpperInvariant();}
    static string Quote(string s){return "\""+s+"\"";}
    string Run(string args){return RunTool(exe,args);}
    string RunTool(string program,string args)
    {
        ProcessStartInfo p=new ProcessStartInfo(program,args);
        p.WorkingDirectory=root;p.UseShellExecute=false;p.CreateNoWindow=true;
        p.RedirectStandardOutput=true;p.RedirectStandardError=true;
        p.EnvironmentVariables["MAGICK_CONFIGURE_PATH"]=Path.GetDirectoryName(exe);
        p.EnvironmentVariables["MAGICK_TEMPORARY_PATH"]=root;
        using(Process proc=Process.Start(p))
        {
            Task<string> stdout=Task.Factory.StartNew(()=>proc.StandardOutput.ReadToEnd());
            Task<string> stderr=Task.Factory.StartNew(()=>proc.StandardError.ReadToEnd());
            if(!proc.WaitForExit(180000)){try{proc.Kill();}catch{}proc.WaitForExit();throw new IOException("Превышено время обработки");}
            Task.WaitAll(stdout,stderr);
            if(proc.ExitCode!=0)throw new IOException(stderr.Result.Trim().Length==0?"Ошибка кодека":stderr.Result.Trim());
            return stdout.Result.Trim();
        }
    }
    sealed class Info
    {
        public string Width,Height,Space,Opaque,DpiX,DpiY,Units,Signature,Profiles,Orientation;
        public bool Cmyk {get{return Space.Equals("CMYK",StringComparison.OrdinalIgnoreCase);}}
        public bool Icc {get{return Profiles.IndexOf("icc",StringComparison.OrdinalIgnoreCase)>=0||Profiles.IndexOf("icm",StringComparison.OrdinalIgnoreCase)>=0;}}
        public bool Transparent {get{return Opaque.Equals("False",StringComparison.OrdinalIgnoreCase);}}
        public bool HasDpi {get{return Units!="Undefined"&&DpiX!="0"&&DpiY!="0";}}
    }
    Info Read(string name,string ext)
    {
        string info=Run("identify -format "+Quote("%w|%h|%[colorspace]|%[opaque]|%x|%y|%U|%#|%[profiles]|%[orientation]\\n")+" "+Coder(ext)+":"+name);
        string[] fields=info.Trim().Split('|');
        if(fields.Length!=10||fields[9].IndexOf('\n')>=0)throw new IOException("Многостраничные и анимированные изображения не поддерживаются");
        return new Info{Width=fields[0],Height=fields[1],Space=fields[2],Opaque=fields[3],DpiX=fields[4],DpiY=fields[5],Units=fields[6],Signature=fields[7],Profiles=fields[8],Orientation=fields[9].Trim()};
    }
    static double Density(string v,string unit)
    {
        double n;if(!Double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out n))return 0;
        return unit=="PixelsPerCentimeter"?n*2.54:n;
    }
    static bool SameDensity(Info a,Info b)
    {
        return !a.HasDpi||(b.HasDpi&&Math.Abs(Density(a.DpiX,a.Units)-Density(b.DpiX,b.Units))<1&&Math.Abs(Density(a.DpiY,a.Units)-Density(b.DpiY,b.Units))<1);
    }
    static string NewFile(string dir,string name,string ext,string work)
    {
        for(int i=0;;i++){
            string output=Path.Combine(dir,name+"-opt"+(i==0?"":"-"+i)+"."+ext);
            try {
                using(FileStream target=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {try{using(Stream input=File.OpenRead(work))input.CopyTo(target);}catch{target.Dispose();File.Delete(output);throw;}}
                return output;
            }catch(IOException){if(!File.Exists(output))throw;}
        }
    }
    public sealed class Result
    {
        public string Source,Output,Message;
        public long Before,After;
        public override string ToString(){return Path.GetFileName(Source)+" — "+Message;}
    }
    public Result Optimize(string source,string destination,int mode,int format,int quality,int side,bool strip)
    {
        string ext=Extension(source);if(ext==null)throw new IOException("Неподдерживаемый формат");
        string target=format>0&&format<formats.Length?formats[format]:ext;
        string input="input."+ext, output="output."+target;
        string a=Path.Combine(root,input),b=Path.Combine(root,output);
        if(input==output)throw new IOException("Invalid output");
        File.Copy(source,a,true);
        try {
            Info before=Read(input,ext);
            Result result=new Result{Source=source,Before=new FileInfo(a).Length};
            if(before.Transparent&&target=="jpg")throw new IOException("JPEG не поддерживает прозрачность; выберите PNG, WebP или AVIF");
            if(before.Cmyk&&target!="jpg")throw new IOException("Для сохранения CMYK выберите JPEG");
            bool jpegExact=mode==0&&ext=="jpg"&&target=="jpg";
            if(jpegExact&&strip)throw new IOException("Для JPEG без потерь отключите удаление метаданных (сохраняется ориентация и ICC)");
            string args=Coder(ext)+":"+input;
            if(mode!=0||strip)args+=" -auto-orient";
            if(mode!=0&&side>0)args+=" -resize "+Quote(side+"x"+side+">");
            if(strip)args+=" +profile exif +profile xmp +profile iptc +set comment";
            if(target=="png")args+=" -define png:compression-level=9 -define png:compression-filter=5";
            else if(target=="webp")args+=mode==0?" -define webp:lossless=true -define webp:method=6 -quality 100":" -define webp:method=6 -quality "+quality;
            else if(target=="avif")args+=mode==0?" -quality 100 -define heic:chroma=444":" -quality "+quality;
            else args+=" -sampling-factor "+(mode==1?"4:4:4":"4:2:0")+" -quality "+(mode==0?100:quality)+" -interlace Plane";
            if(jpegExact)RunTool(jpegtran,"-copy all -optimize -progressive -outfile "+output+" "+input);
            else Run(args+" "+Coder(target)+":"+output);
            Info after=Read(output,target);
            if(before.Cmyk!=after.Cmyk||before.Transparent!=after.Transparent||before.Icc&&!after.Icc)
                throw new IOException("Выбранный формат не сохранил цветовую модель, ICC или прозрачность");
            if(before.Icc)
            {
                string icc1=Path.Combine(root,"before.icc"),icc2=Path.Combine(root,"after.icc");
                try{
                    Run(Coder(ext)+":"+input+" ICC:before.icc");Run(Coder(target)+":"+output+" ICC:after.icc");
                    byte[] x=File.ReadAllBytes(icc1),y=File.ReadAllBytes(icc2);
                    if(x.Length!=y.Length)throw new IOException("ICC изменён");
                    for(int i=0;i<x.Length;i++)if(x[i]!=y[i])throw new IOException("ICC изменён");
                }finally{if(File.Exists(icc1))File.Delete(icc1);if(File.Exists(icc2))File.Delete(icc2);}
            }
            if(mode==0&&(before.Width!=after.Width||before.Height!=after.Height||before.Signature!=after.Signature||
                before.Space!=after.Space||!SameDensity(before,after)||(!strip&&before.Orientation!=after.Orientation)))
            {
                if(ext==target&&!strip){result.After=result.Before;result.Message="без изменений (проверка пикселей)";return result;}
                throw new IOException("Не удалось подтвердить точное сохранение пикселей и параметров");
            }
            result.After=new FileInfo(b).Length;
            if(ext==target&&!strip&&(mode==0||side==0)&&result.After>=result.Before){result.After=result.Before;result.Message="уже оптимально";return result;}
            result.Output=NewFile(destination,Path.GetFileNameWithoutExtension(source),target,b);
            result.Message=SizeText(result.Before)+" → "+SizeText(result.After);
            if(!SameDensity(before,after))result.Message+=" (DPI изменён)";
            return result;
        }finally{if(File.Exists(a))File.Delete(a);if(File.Exists(b))File.Delete(b);}
    }
    public static string SizeText(long n){return n>=1048576?(n/1048576.0).ToString("0.##")+" МБ":(n/1024.0).ToString("0.##")+" КБ";}
    public Bitmap Preview(string path)
    {
        string ext=Extension(path);if(ext==null)throw new IOException("Неподдерживаемый формат");
        string name="preview."+ext,src=Path.Combine(root,name),dst=Path.Combine(root,"view.png");
        File.Copy(path,src,true);
        try{
            Run(Coder(ext)+":"+name+" -auto-orient -colorspace sRGB -depth 8 PNG:view.png");
            using(Bitmap bm=new Bitmap(dst))return new Bitmap(bm);
        }finally{if(File.Exists(src))File.Delete(src);if(File.Exists(dst))File.Delete(dst);}
    }
    public void Dispose(){try{if(Directory.Exists(root))Directory.Delete(root,true);}catch{}}
    public static bool SelfTest()
    {
        string dir=Path.Combine(Path.GetTempPath(),"Shpora-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try {
            using(ImageOptimizerEngine engine=new ImageOptimizerEngine())
            {
                string src=Path.Combine(dir,"sample.png");
                using(Bitmap bm=new Bitmap(240,160,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
                    using(Graphics g=Graphics.FromImage(bm)){g.Clear(Color.Transparent);g.FillRectangle(Brushes.CornflowerBlue,20,20,150,90);}
                    bm.SetResolution(300,300);bm.Save(src,System.Drawing.Imaging.ImageFormat.Png);
                }
                byte[] original=File.ReadAllBytes(src);
                Result exact=engine.Optimize(src,dir,0,2,90,0,false);
                if(exact.Before!=original.Length||!File.Exists(src))return false;
                for(int i=2;i<=3;i++){
                    Result converted=engine.Optimize(src,dir,1,i,85,120,false);
                    if(String.IsNullOrEmpty(converted.Output)||!File.Exists(converted.Output))return false;
                    using(Bitmap preview=engine.Preview(converted.Output))
                        if(preview.Width!=120||preview.Height!=80)return false;
                }
                string jpg=Path.Combine(dir,"photo.jpg");
                using(Bitmap bm=new Bitmap(320,200)){using(Graphics g=Graphics.FromImage(bm))g.Clear(Color.RoyalBlue);bm.Save(jpg,System.Drawing.Imaging.ImageFormat.Jpeg);}
                Result avif=engine.Optimize(jpg,dir,1,4,85,120,false);
                using(Bitmap av=engine.Preview(avif.Output))if(av.Width!=120||av.Height!=75)return false;
                Result j=engine.Optimize(jpg,dir,0,0,90,0,false);
                if(j.After>j.Before||j.Before<=0)return false;
                byte[] check=File.ReadAllBytes(src);if(check.Length!=original.Length)return false;
                for(int i=0;i<check.Length;i++)if(check[i]!=original[i])return false;
            }
            return true;
        }catch(Exception e){File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"image-test.log"),e.ToString());return false;}
        finally{try{Directory.Delete(dir,true);}catch{}}
    }
}

public sealed class ImageOptimizerPane : Panel
{
    readonly SheetData data; readonly Action save;
    readonly List<string> files=new List<string>();
    readonly List<ImageOptimizerEngine.Result> results=new List<ImageOptimizerEngine.Result>();
    readonly Button add=new PickerRoundButton(true), clear=new PickerRoundButton(true), start=new PickerRoundButton(true), compare=new PickerRoundButton(true);
    readonly ComboBox mode=new ComboBox(), format=new ComboBox();
    readonly NumericUpDown quality=new NumericUpDown(), side=new NumericUpDown();
    readonly CheckBox strip=new CheckBox();
    readonly ListBox list=new ListBox();
    readonly Label drop=new Label(), qualityLabel=new Label(), sideLabel=new Label(), status=new Label();
    bool busy, loading;
    public Size MinimumLeafSize {get{return new Size(Math.Max(365,TextRenderer.MeasureText("Без видимых потерь",Font).Width*2+45),Math.Max(420,RowHeight*8+125));}}
    int RowHeight {get{return Math.Max(28,Font.Height+12);}}
    public ImageOptimizerPane(SheetData sheet,Action save)
    {
        data=sheet;this.save=save;
        SetStyle(ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
        add.Text="Добавить";clear.Text="Очистить";start.Text="Сжать и сохранить";compare.Text="Сравнить";
        foreach(Button b in new Button[]{add,clear,start,compare}){b.Cursor=Cursors.Hand;b.FlatStyle=FlatStyle.Flat;b.UseVisualStyleBackColor=false;Controls.Add(b);}
        drop.Text="Перетащите изображения сюда";drop.TextAlign=ContentAlignment.MiddleCenter;drop.Cursor=Cursors.Hand;
        drop.Click+=delegate{Choose();};drop.Paint+=delegate(object sender,PaintEventArgs e){
            if(drop.Width<4||drop.Height<4)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(GraphicsPath p=PickerRoundButton.Shape(new Rectangle(1,1,drop.Width-3,drop.Height-3),8))
            using(Pen pen=new Pen(drop.ForeColor,1)){pen.DashStyle=DashStyle.Dash;e.Graphics.DrawPath(pen,p);}};
        mode.DropDownStyle=format.DropDownStyle=ComboBoxStyle.DropDownList;
        mode.Items.AddRange(new object[]{"Без потерь","Без видимых потерь","Максимальное сжатие"});
        format.Items.AddRange(new object[]{"Исходный формат","JPEG","PNG","WebP","AVIF"});
        quality.Minimum=1;quality.Maximum=100;side.Minimum=0;side.Maximum=24000;side.Increment=100;
        qualityLabel.Text="Качество, %";sideLabel.Text="Макс. сторона, px (0 = исходная)";
        qualityLabel.TextAlign=sideLabel.TextAlign=ContentAlignment.MiddleLeft;
        strip.Text="Удалить EXIF / XMP / IPTC";strip.AutoSize=false;
        list.BorderStyle=BorderStyle.None;list.HorizontalScrollbar=true;list.IntegralHeight=false;
        status.Text="JPG · PNG · WebP · AVIF";status.TextAlign=ContentAlignment.MiddleCenter;
        foreach(Control c in new Control[]{drop,list,mode,format,quality,side,qualityLabel,sideLabel,strip,status})Controls.Add(c);
        loading=true;
        mode.SelectedIndex=Math.Max(0,Math.Min(2,data.ImageMode));format.SelectedIndex=Math.Max(0,Math.Min(4,data.ImageFormat));
        quality.Value=Math.Max(1,Math.Min(100,data.ImageQuality));side.Value=Math.Max(0,Math.Min(24000,data.ImageMaxSide));strip.Checked=data.ImageStrip;loading=false;
        mode.SelectedIndexChanged+=delegate{if(!loading&&mode.SelectedIndex>0){quality.Value=mode.SelectedIndex==1?90:65;}SettingsChanged();};
        format.SelectedIndexChanged+=delegate{SettingsChanged();};quality.ValueChanged+=delegate{SettingsChanged();};side.ValueChanged+=delegate{SettingsChanged();};strip.CheckedChanged+=delegate{SettingsChanged();};
        add.Click+=delegate{Choose();};clear.Click+=delegate{files.Clear();results.Clear();RefreshFiles();};
        start.Click+=delegate{ProcessFiles();};compare.Click+=delegate{CompareResult();};list.DoubleClick+=delegate{CompareResult();};list.SelectedIndexChanged+=delegate{UpdateButtons();};
        foreach(Control c in new Control[]{this,drop,list}){c.AllowDrop=true;c.DragEnter+=delegate(object sender,DragEventArgs e){e.Effect=!busy&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;};c.DragDrop+=delegate(object sender,DragEventArgs e){if(!busy&&e.Data.GetDataPresent(DataFormats.FileDrop))AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));};}
        Resize+=delegate{Arrange();};UpdateButtons();
    }
    public void FocusInput(){add.Focus();}
    public void ShowLicenses()
    {
        using(Form dialog=new Form{Text="Лицензии оптимизатора",StartPosition=FormStartPosition.CenterParent,Size=new Size(650,500)})
        using(TextBox box=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Font=new Font("Consolas",10)})
        {
            using(Stream input=typeof(ImageOptimizerEngine).Assembly.GetManifestResourceStream("Shpora.Images.zip"))
            using(ZipArchive zip=new ZipArchive(input,ZipArchiveMode.Read))
            foreach(ZipArchiveEntry entry in zip.Entries)
            {
                string name=entry.Name.ToLowerInvariant();
                if(entry.Length>0&&entry.Length<500000&&(name.StartsWith("license")||name.StartsWith("copying")||name.StartsWith("third-party")||name.StartsWith("readme")||name.StartsWith("notice")))
                    using(StreamReader reader=new StreamReader(entry.Open()))box.AppendText(entry.FullName+"\r\n"+reader.ReadToEnd()+"\r\n\r\n");
            }
            dialog.Controls.Add(box);box.SelectionStart=0;dialog.ShowDialog(FindForm());
        }
    }
    public void ApplyStyle(Color paper,Color ink,Font font)
    {
        BackColor=paper;ForeColor=ink;Font=font;
        foreach(Control c in Controls){c.BackColor=paper;c.ForeColor=ink;c.Font=font;c.Invalidate();}
        Arrange();
    }
    void Arrange()
    {
        int w=Math.Max(20,Width),h=RowHeight,y=0,gap=5,half=(w-gap)/2;
        drop.Bounds=new Rectangle(0,y,w,h+12);y+=h+17;
        add.Bounds=new Rectangle(0,y,half,h);clear.Bounds=new Rectangle(half+gap,y,w-half-gap,h);y+=h+gap;
        int bottom=Height-(6*h+5*gap);
        list.Bounds=new Rectangle(5,y,Math.Max(10,w-10),Math.Max(30,bottom-y-4));y=Math.Max(bottom,y+34);
        mode.Bounds=new Rectangle(0,y,half,h);format.Bounds=new Rectangle(half+gap,y,w-half-gap,h);y+=h+gap;
        qualityLabel.Bounds=new Rectangle(0,y,w-100,h);quality.Bounds=new Rectangle(w-95,y,95,h);y+=h+gap;
        sideLabel.Bounds=new Rectangle(0,y,w-100,h);side.Bounds=new Rectangle(w-95,y,95,h);y+=h+gap;
        strip.Bounds=new Rectangle(0,y,w,h);y+=h+gap;
        status.Bounds=new Rectangle(0,y,w,h);y+=h+gap;
        start.Bounds=new Rectangle(0,y,Math.Max(10,w*2/3-3),h);compare.Bounds=new Rectangle(w*2/3+2,y,Math.Max(10,w-w*2/3-2),h);
    }
    void SettingsChanged()
    {
        if(loading)return;
        data.ImageMode=mode.SelectedIndex;data.ImageFormat=format.SelectedIndex;data.ImageQuality=(int)quality.Value;data.ImageMaxSide=(int)side.Value;data.ImageStrip=strip.Checked;
        save();UpdateButtons();
    }
    void UpdateButtons()
    {
        add.Enabled=clear.Enabled=mode.Enabled=format.Enabled=strip.Enabled=!busy;
        quality.Enabled=side.Enabled=!busy&&mode.SelectedIndex!=0;
        start.Enabled=!busy&&files.Count>0;
        int i=list.SelectedIndex;compare.Enabled=!busy&&i>=0&&i<results.Count&&results[i]!=null&&!String.IsNullOrEmpty(results[i].Output);
    }
    void Choose()
    {
        if(busy)return;
        using(OpenFileDialog d=new OpenFileDialog{Multiselect=true,Filter="Изображения|*.jpg;*.jpeg;*.png;*.webp;*.avif"})
            if(d.ShowDialog(FindForm())==DialogResult.OK)AddFiles(d.FileNames);
    }
    void AddFiles(string[] paths)
    {
        foreach(string p in paths){if(!File.Exists(p)||ImageOptimizerEngine.Extension(p)==null)continue;bool exists=false;foreach(string f in files)if(String.Equals(f,p,StringComparison.OrdinalIgnoreCase)){exists=true;break;}if(!exists)files.Add(p);}
        results.Clear();RefreshFiles();
    }
    void RefreshFiles()
    {
        list.Items.Clear();foreach(string p in files)list.Items.Add(Path.GetFileName(p));
        status.Text=files.Count==0?"JPG · PNG · WebP · AVIF":"Файлов: "+files.Count;
        UpdateButtons();
    }
    void ProcessFiles()
    {
        if(busy||files.Count==0)return;
        string folder;
        using(FolderBrowserDialog d=new FolderBrowserDialog{Description="Куда сохранить оптимизированные копии?"})
        {if(d.ShowDialog(FindForm())!=DialogResult.OK)return;folder=d.SelectedPath;}
        string[] input=files.ToArray();int m=mode.SelectedIndex,f=format.SelectedIndex,q=(int)quality.Value,n=(int)side.Value;bool remove=strip.Checked;
        
        results.Clear();for(int i=0;i<input.Length;i++)results.Add(null);
        busy=true;UpdateButtons();status.Text="Подготовка…";
        BackgroundWorker worker=new BackgroundWorker{WorkerReportsProgress=true};
        worker.DoWork+=delegate{
            using(ImageOptimizerEngine engine=new ImageOptimizerEngine())
                for(int i=0;i<input.Length;i++){
                    ImageOptimizerEngine.Result r;
                    try{r=engine.Optimize(input[i],folder,m,f,q,n,remove);}
                    catch(Exception ex){r=new ImageOptimizerEngine.Result{Source=input[i],Message="Ошибка: "+ex.Message};}
                    worker.ReportProgress(i,r);
                }
        };
        worker.ProgressChanged+=delegate(object sender,ProgressChangedEventArgs e){
            if(IsDisposed)return;int i=e.ProgressPercentage;ImageOptimizerEngine.Result r=(ImageOptimizerEngine.Result)e.UserState;
            results[i]=r;list.Items[i]=r.ToString();status.Text=(i+1)+" / "+input.Length;
        };
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
            worker.Dispose();if(IsDisposed)return;busy=false;
            long orig=0,after=0;int error=0;foreach(ImageOptimizerEngine.Result r in results){if(r==null||r.Before==0){error++;continue;}orig+=r.Before;after+=r.After;}
            status.Text=e.Error!=null?"Ошибка: "+e.Error.Message:ImageOptimizerEngine.SizeText(orig)+" → "+ImageOptimizerEngine.SizeText(after)+(orig>0?" ("+((after-orig)*100.0/orig).ToString("+0.#;-0.#;0")+"%)":"")+(error>0?" · ошибок: "+error:"");
            UpdateButtons();
        };
        worker.RunWorkerAsync();
    }
    void CompareResult()
    {
        if(busy||list.SelectedIndex<0||list.SelectedIndex>=results.Count)return;
        ImageOptimizerEngine.Result r=results[list.SelectedIndex];if(r==null||r.Output==null)return;
        busy=true;UpdateButtons();BackgroundWorker worker=new BackgroundWorker();
        worker.DoWork+=delegate(object sender,DoWorkEventArgs e){
            using(ImageOptimizerEngine engine=new ImageOptimizerEngine()){
                Bitmap a=engine.Preview(r.Source);try{e.Result=new Bitmap[]{a,engine.Preview(r.Output)};}catch{a.Dispose();throw;}
            }
        };
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
            worker.Dispose();if(IsDisposed){if(e.Error==null&&e.Result is Bitmap[])foreach(Bitmap b in (Bitmap[])e.Result)b.Dispose();return;}
            busy=false;UpdateButtons();if(e.Error!=null){MessageBox.Show(FindForm(),e.Error.Message,"Сравнение");return;}
            Bitmap[] images=(Bitmap[])e.Result;
            try{
                using(Form dialog=new Form{Text="Сравнение — 100%",StartPosition=FormStartPosition.CenterParent,Size=new Size(850,650),BackColor=BackColor,ForeColor=ForeColor,Font=Font})
                using(Panel scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Color.DimGray})
                using(PictureBox picture=new PictureBox{SizeMode=PictureBoxSizeMode.AutoSize,Image=images[0]})
                using(Button toggle=new PickerRoundButton(true){Dock=DockStyle.Top,Height=36,Text="Оригинал · нажмите для результата",BackColor=BackColor,ForeColor=ForeColor})
                {bool second=false;toggle.Click+=delegate{Point pos=scroll.AutoScrollPosition;second=!second;picture.Image=images[second?1:0];scroll.AutoScrollPosition=new Point(-pos.X,-pos.Y);toggle.Text=second?"Результат · нажмите для оригинала":"Оригинал · нажмите для результата";};scroll.Controls.Add(picture);dialog.Controls.Add(scroll);dialog.Controls.Add(toggle);dialog.ShowDialog(FindForm());}
            }finally{foreach(Bitmap b in images)b.Dispose();}
        };
        worker.RunWorkerAsync();
    }
}
