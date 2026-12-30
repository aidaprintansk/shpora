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
    readonly Func<bool> canceled;
    void CheckCanceled(){if(canceled!=null&&canceled())throw new OperationCanceledException();}
    static readonly string[] formats={"","jpg","png","webp","avif"};
    public ImageOptimizerEngine(Func<bool> canceled=null)
    {
        this.canceled=canceled;CheckCanceled();
        root=Path.Combine(Path.GetTempPath(),"Shpora-images-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            using(Stream input=typeof(ImageOptimizerEngine).Assembly.GetManifestResourceStream("Shpora.Images.zip"))
            using(ZipArchive zip=new ZipArchive(input,ZipArchiveMode.Read))
                foreach(ZipArchiveEntry entry in zip.Entries)
                {
                    CheckCanceled();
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
        CheckCanceled();
        ProcessStartInfo p=new ProcessStartInfo(program,args);
        p.WorkingDirectory=root;p.UseShellExecute=false;p.CreateNoWindow=true;
        p.RedirectStandardOutput=true;p.RedirectStandardError=true;
        p.EnvironmentVariables["MAGICK_CONFIGURE_PATH"]=Path.GetDirectoryName(exe);
        p.EnvironmentVariables["MAGICK_TEMPORARY_PATH"]=root;
        using(Process proc=Process.Start(p))
        {
            Task<string> stdout=Task.Factory.StartNew(()=>proc.StandardOutput.ReadToEnd());
            Task<string> stderr=Task.Factory.StartNew(()=>proc.StandardError.ReadToEnd());
            Stopwatch clock=Stopwatch.StartNew();
            while(!proc.WaitForExit(100)){
                bool stop=canceled!=null&&canceled();if(stop||clock.ElapsedMilliseconds>=180000){try{proc.Kill();}catch{}proc.WaitForExit();Task.WaitAll(stdout,stderr);if(stop)throw new OperationCanceledException();throw new IOException("Превышено время обработки");}
            }
            Task.WaitAll(stdout,stderr);CheckCanceled();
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
            string output=Path.Combine(dir,name+"_COMPRESSED"+(i==0?"":"-"+i)+"."+ext);
            try {
                using(FileStream target=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {try{using(Stream input=File.OpenRead(work))input.CopyTo(target);}catch{target.Dispose();File.Delete(output);throw;}}
                return output;
            }catch(IOException){if(!File.Exists(output))throw;}
        }
    }
    static bool SameFile(string a,string b)
    {
        using(var sha=System.Security.Cryptography.SHA256.Create())
        using(Stream x=File.OpenRead(a))using(Stream y=File.OpenRead(b))
        {if(x.Length!=y.Length)return false;byte[] first=sha.ComputeHash(x),second=sha.ComputeHash(y);for(int i=0;i<first.Length;i++)if(first[i]!=second[i])return false;return true;}
    }
    static void ReplaceVerified(string source,string snapshot,string output)
    {
        string stage=Path.Combine(Path.GetDirectoryName(source),".shpora-"+Guid.NewGuid().ToString("N")+".tmp");
        try {
            using(Stream src=File.OpenRead(output))using(FileStream dst=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)){src.CopyTo(dst);dst.Flush(true);}
            if(!SameFile(source,snapshot))throw new IOException("Исходник изменился во время обработки");
            // Atomic replacement on supported file systems. No delete-and-move fallback.
            File.Replace(stage,source,null);
        }finally{if(File.Exists(stage))File.Delete(stage);}
    }
    static string ConvertAndReplaceVerified(string source,string snapshot,string output,string targetExtension)
    {
        string destination=Path.ChangeExtension(source,targetExtension);
        if(File.Exists(destination)||Directory.Exists(destination))throw new IOException("Файл "+Path.GetFileName(destination)+" уже существует; исходник сохранён");
        string dir=Path.GetDirectoryName(source),token=Guid.NewGuid().ToString("N");
        string stage=Path.Combine(dir,".shpora-"+token+".tmp");
        string backup=Path.Combine(dir,".shpora-original-"+token+Path.GetExtension(source));
        bool published=false,moved=false;
        try {
            using(Stream src=File.OpenRead(output))using(FileStream dst=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)){src.CopyTo(dst);dst.Flush(true);}
            if(!SameFile(stage,output))throw new IOException("Не удалось проверить сохранённые данные");
            if(!SameFile(source,snapshot))throw new IOException("Исходник изменился во время обработки");
            // Move without overwrite: protects an existing file in the new format, including a racing writer.
            File.Move(stage,destination);published=true;
            if(!SameFile(destination,output))throw new IOException("Новый файл изменился во время сохранения");
            // Keep a recoverable original until the new file and the moved source are verified.
            File.Move(source,backup);moved=true;
            if(!SameFile(backup,snapshot)||!SameFile(destination,output))throw new IOException("Файл изменился во время замены");
            File.Delete(backup);moved=false;
            return destination;
        }catch(Exception ex){
            if(moved&&File.Exists(backup)){
                try{File.Move(backup,source);moved=false;}catch{}
                if(moved)throw new IOException("Исходник сохранён в резервном файле "+backup+". "+ex.Message,ex);
            }
            if(published)throw new IOException("Новый файл создан, исходник не удалён: "+ex.Message,ex);
            throw;
        }finally{if(File.Exists(stage))File.Delete(stage);}
    }
    public sealed class Result
    {
        public string Source,Output,Message;
        public long Before,After;
        public bool Replaced;
        public override string ToString(){return Path.GetFileName(Source)+" — "+Message;}
    }
    public Result Optimize(string source,string destination,int mode,int format,int quality,int side,bool strip,bool overwrite=false,bool measureOnly=false)
    {
        CheckCanceled();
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
            if(jpegExact&&strip&&before.Orientation!="Undefined"&&before.Orientation!="TopLeft")throw new IOException("При удалении EXIF может потеряться ориентация JPEG; выберите сжатие выше 0");
            string args=Coder(ext)+":"+input;
            if(mode!=0||strip)args+=" -auto-orient";
            if(mode!=0&&side>0)args+=" -resize "+Quote(side+"x"+side+">");
            if(strip)args+=" +profile exif +profile xmp +profile iptc +set comment";
            if(target=="png")args+=" -define png:compression-level=9 -define png:compression-filter=5";
            else if(target=="webp")args+=mode==0?" -define webp:lossless=true -define webp:method=6 -quality 100":" -define webp:method=6 -quality "+quality;
            else if(target=="avif")args+=mode==0?" -quality 100 -define heic:chroma=444":" -quality "+quality;
            else args+=" -sampling-factor "+(mode==1?"4:4:4":"4:2:0")+" -quality "+(mode==0?100:quality)+" -interlace Plane";
            if(jpegExact)RunTool(jpegtran,"-copy "+(strip?"icc":"all")+" -optimize -progressive -outfile "+output+" "+input);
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
            CheckCanceled();
            if(!measureOnly&&overwrite)
            {
                if(ext==target){ReplaceVerified(source,a,b);result.Output=source;}
                else result.Output=ConvertAndReplaceVerified(source,a,b,target);
                result.Replaced=true;
            }
            else if(!measureOnly)result.Output=NewFile(destination,Path.GetFileNameWithoutExtension(source),target,b);
            result.Message=StatsText(result.Before,result.After);
            if(!SameDensity(before,after))result.Message+=" (DPI изменён)";
            return result;
        }finally{if(File.Exists(a))File.Delete(a);if(File.Exists(b))File.Delete(b);}
    }
    public static string StatsText(long before,long after){return SizeText(before)+" / "+SizeText(after)+" "+(before>0?((after-before)*100.0/before).ToString("+0.#;-0.#;0")+"%":"—");}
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
                int existing=Directory.GetFiles(dir).Length;
                Result measured=engine.Optimize(jpg,null,1,4,85,120,false,false,true);
                if(measured.Output!=null||measured.Before<=0||measured.After<=0||Directory.GetFiles(dir).Length!=existing)return false;
                Result avif=engine.Optimize(jpg,dir,1,4,85,120,false);
                if(avif.Before!=measured.Before||avif.After!=measured.After)return false;
                Result dryJpeg=engine.Optimize(jpg,null,0,0,100,0,true,false,true);
                if(dryJpeg.After<=0||dryJpeg.Output!=null)return false;
                string tagged=Path.Combine(dir,"tagged.jpg"),local=Path.Combine(engine.root,"source-tag.jpg"),localOut=Path.Combine(engine.root,"tagged.jpg");
                File.Copy(jpg,local);engine.Run("JPEG:source-tag.jpg -set comment "+Quote(new string('m',8000))+" JPEG:tagged.jpg");File.Copy(localOut,tagged);File.Delete(local);File.Delete(localOut);
                Result keep=engine.Optimize(tagged,null,1,1,90,0,false,false,true), stripped=engine.Optimize(tagged,null,1,1,90,0,true,false,true);
                if(keep.After<=stripped.After||keep.Output!=null||stripped.Output!=null)return false;
                using(Bitmap av=engine.Preview(avif.Output))if(av.Width!=120||av.Height!=75)return false;
                Result j=engine.Optimize(jpg,dir,0,0,90,0,false);
                string target=Path.Combine(dir,"replace.png");File.Copy(src,target);
                Result copy=engine.Optimize(target,dir,1,0,90,120,false);
                if(copy.Output==null||!Path.GetFileName(copy.Output).Contains("_COMPRESSED")||!SameFile(target,src))return false;
                Result replace=engine.Optimize(target,dir,1,0,90,120,false,true);
                if(!replace.Replaced||replace.Output!=target)return false;
                using(Bitmap bm=engine.Preview(target))if(bm.Width!=120||bm.Height!=80)return false;
                if(Directory.GetFiles(dir,"*.tmp").Length!=0)return false;
                string cross=Path.Combine(dir,"cross.png");File.Copy(src,cross);
                Result convertedReplace=engine.Optimize(cross,dir,1,3,85,120,false,true);
                string webp=Path.ChangeExtension(cross,"webp");
                if(!convertedReplace.Replaced||convertedReplace.Output!=webp||File.Exists(cross)||!File.Exists(webp))return false;
                using(Bitmap bm=engine.Preview(webp))if(bm.Width!=120||bm.Height!=80)return false;
                File.Copy(src,cross);string collision=Path.ChangeExtension(cross,"webp");byte[] oldWebp=File.ReadAllBytes(collision);bool refused=false;
                try{engine.Optimize(cross,dir,1,3,85,120,false,true);}catch(IOException){refused=true;}
                if(!refused||!SameFile(cross,src)||!File.Exists(collision))return false;
                byte[] afterWebp=File.ReadAllBytes(collision);if(oldWebp.Length!=afterWebp.Length)return false;for(int z=0;z<oldWebp.Length;z++)if(oldWebp[z]!=afterWebp[z])return false;
                if(Directory.GetFiles(dir,".shpora-original-*").Length!=0||Directory.GetFiles(dir,"*.tmp").Length!=0)return false;
                if(j.After>j.Before||j.Before<=0)return false;
                byte[] check=File.ReadAllBytes(src);if(check.Length!=original.Length)return false;
                for(int i=0;i<check.Length;i++)if(check[i]!=original[i])return false;
            }
            return true;
        }catch(Exception e){File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"image-test.log"),e.ToString());return false;}
        finally{try{Directory.Delete(dir,true);}catch{}}
    }
}


static class ImageUi
{
    public static Color Mix(Color a,Color b,double t){return Color.FromArgb((int)(a.R+(b.R-a.R)*t),(int)(a.G+(b.G-a.G)*t),(int)(a.B+(b.B-a.B)*t));}
    public static void DrawText(Graphics g,string text,Font font,Rectangle r,Color color,TextFormatFlags flags)
    {TextRenderer.DrawText(g,text,font,r,color,flags|TextFormatFlags.NoPadding);}
}
sealed class ImageOption : PickerRoundButton
{
    public ImageOption():base(true){}
}
sealed class ImageTick : CheckBox
{
    bool hovered;
    protected override void OnMouseEnter(EventArgs e){hovered=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){hovered=false;base.OnMouseLeave(e);Invalidate();}
    public ImageTick(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);Cursor=Cursors.Hand;AutoSize=false;}
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
        if(Enabled&&hovered&&Width>3&&Height>3)using(GraphicsPath path=PickerRoundButton.Shape(new Rectangle(1,1,Width-2,Height-2),6))using(Brush b=new SolidBrush(ModernSheetMenu.Blend(BackColor,ForeColor,9)))g.FillPath(b,path);
        Color ink=Enabled?ForeColor:ImageUi.Mix(BackColor,ForeColor,.35);
        int d=Math.Max(12,Math.Min(24,Height-2));
        ShporaDesign.Draw(g,Checked?"checked":"unchecked",ShporaDesign.Centered(new RectangleF(0,0,d+4,Height),d),ink);
        ImageUi.DrawText(g,Text,Font,new Rectangle(d+10,0,Math.Max(1,Width-d-10),Height),Enabled?ForeColor:ink,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
}
sealed class ImageCompressionSlider : Control
{
    int value;
    public event EventHandler ValueChanged;
    public ImageCompressionSlider(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);TabStop=true;Cursor=Cursors.Hand;AccessibleName="Степень сжатия, 0 — без потерь";}
    public int Value{get{return value;}set{int n=Math.Max(0,Math.Min(100,value));if(n==this.value)return;this.value=n;Invalidate();if(ValueChanged!=null)ValueChanged(this,EventArgs.Empty);}}
    int Radius{get{return Math.Max(12,Math.Min(17,Height/2-2));}}
    public static Color ThumbColor(int n)
    {
        Color[] colors={Color.FromArgb(155,205,83),Color.FromArgb(246,227,75),Color.FromArgb(249,183,75),Color.FromArgb(236,120,54),Color.FromArgb(222,54,46)};
        int[] stops={0,10,40,65,85};
        for(int i=1;i<stops.Length;i++)if(n<=stops[i])return ImageUi.Mix(colors[i-1],colors[i],(n-stops[i-1])/(double)(stops[i]-stops[i-1]));
        return colors[4];
    }
    void Change(int x){Value=(int)Math.Round(100.0*(x-Radius)/Math.Max(1,Width-2*Radius));}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){Focus();Capture=true;Change(e.X);}}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture&&e.Button==MouseButtons.Left)Change(e.X);}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);Capture=false;}
    protected override bool IsInputKey(Keys k){return k==Keys.Left||k==Keys.Right||k==Keys.Home||k==Keys.End||base.IsInputKey(k);}
    protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Right||e.KeyCode==Keys.Home||e.KeyCode==Keys.End){Value=e.KeyCode==Keys.Home?0:e.KeyCode==Keys.End?100:Value+(e.KeyCode==Keys.Left?-1:1);e.Handled=true;}base.OnKeyDown(e);}
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;int r=Radius,y=Height/2,x=r+(int)Math.Round((Width-2*r)*Value/100.0);
        using(Pen p=new Pen(ModernSheetMenu.Blend(BackColor,ForeColor,36),2f)){p.StartCap=p.EndCap=LineCap.Round;g.DrawLine(p,r,y,Width-r,y);}
        using(Pen p=new Pen(ForeColor,2f)){p.StartCap=p.EndCap=LineCap.Round;if(x>r)g.DrawLine(p,r,y,x,y);}
        Color thumb=ModernSheetMenu.Blend(BackColor,ForeColor,14);
        using(Brush b=new SolidBrush(thumb))g.FillEllipse(b,x-r,y-r,2*r,2*r);
        using(Pen p=new Pen(ForeColor,1.3f))g.DrawEllipse(p,x-r,y-r,2*r,2*r);
        using(Font f=new Font(Font.FontFamily,Math.Min(Font.Size,10.5f),FontStyle.Regular))ImageUi.DrawText(g,Value.ToString(),f,new Rectangle(x-r,y-r,2*r,2*r),ForeColor,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
}
sealed class ImageFileCard : Control
{
    public List<string> Rows=new List<string>();
    public List<string> Stats=new List<string>(), Details=new List<string>();
    public event Action AddRequested, ClearRequested, RemoveRequested, SelectionChanged;
    int offset, selected=-1, hover=-1; public bool Busy;
    public int SelectedIndex{get{return selected;}set{selected=Rows.Count==0?-1:Math.Max(0,Math.Min(Rows.Count-1,value));if(selected>=0){if(selected<offset)offset=selected;else if(selected>=offset+VisibleRows)offset=selected-VisibleRows+1;}Invalidate();if(SelectionChanged!=null)SelectionChanged();}}
    public ImageFileCard(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);TabStop=true;AccessibleName="Загрузка и список изображений";}
    int HeaderClearWidth{get{return Math.Min(Math.Max(60,TextRenderer.MeasureText("Очистить",Font).Width+12),Math.Max(60,Width/2));}}
    int HeaderActionWidth{get{return Math.Max(30,Font.Height+10);}}
    int HeaderClearX{get{return Width-HeaderClearWidth;}}
    int HeaderAddX{get{return HeaderClearX-HeaderActionWidth;}}
    int HeaderRemoveX{get{return HeaderAddX-HeaderActionWidth;}}
    int Row{get{return Math.Max(Font.Height+4,20);}}
    int VisibleRows{get{return Math.Max(1,(Height-35)/Row);}}
    public void SetRows(List<string> rows,List<string> stats){Rows=rows;Stats=stats;Details=new List<string>(rows);offset=0;SelectedIndex=rows.Count==0?-1:0;Invalidate();}
    public void SetStat(int i,string value,string detail){if(i<0||i>=Stats.Count)return;Stats[i]=value;Details[i]=detail;Invalidate();}
    int HeaderActionAt(Point p)
    {
        if(Busy||!ClientRectangle.Contains(p))return -1;
        if(Rows.Count==0)return 1;
        if(p.Y>=30)return -1;
        if(p.X>=HeaderClearX)return 2;
        if(p.X>=HeaderAddX)return 1;
        return p.X>=HeaderRemoveX&&selected>=0?0:-1;
    }
    public string ActionHint(Point p)
    {
        int action=HeaderActionAt(p);
        return action==0?"Убрать из списка (исходный файл сохраняется)":action==1?"Добавить изображения":action==2?"Очистить список (исходные файлы сохраняются)":null;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);int next=HeaderActionAt(e.Location);
        Cursor=next>=0?Cursors.Hand:Cursors.Default;
        if(next!=hover){hover=next;Invalidate();}
    }
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=-1;Invalidate();}
    public int RowAt(Point p){if(p.Y<30||p.X>Width-14)return -1;int i=offset+(p.Y-30)/Row;return i>=0&&i<Rows.Count?i:-1;}
    public void RemoveRow(int i){if(i<0||i>=Rows.Count)return;Rows.RemoveAt(i);Stats.RemoveAt(i);Details.RemoveAt(i);offset=Math.Max(0,Math.Min(offset,Math.Max(0,Rows.Count-VisibleRows)));SelectedIndex=Rows.Count==0?-1:Math.Min(i,Rows.Count-1);Invalidate();Update();}
    protected override void OnMouseWheel(MouseEventArgs e){base.OnMouseWheel(e);offset=Math.Max(0,Math.Min(Math.Max(0,Rows.Count-VisibleRows),offset-Math.Sign(e.Delta)*3));Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);if(Busy||e.Button!=MouseButtons.Left)return;Focus();
        int action=HeaderActionAt(e.Location);
        if(action>=0){if(action==0&&RemoveRequested!=null)RemoveRequested();else if(action==1&&AddRequested!=null)AddRequested();else if(action==2&&ClearRequested!=null)ClearRequested();return;}
        if(Rows.Count==0||e.Y<30)return;
        if(e.X>Width-14&&Rows.Count>VisibleRows){offset=Math.Max(0,Math.Min(Rows.Count-VisibleRows,(e.Y-32)*(Rows.Count-VisibleRows)/Math.Max(1,Height-36)));Invalidate();return;}
        int i=offset+(e.Y-30)/Row;if(i>=0&&i<Rows.Count)SelectedIndex=i;
    }
    protected override bool IsInputKey(Keys k){return k==Keys.Up||k==Keys.Down||k==Keys.Delete||base.IsInputKey(k);}
    protected override void OnKeyDown(KeyEventArgs e){base.OnKeyDown(e);if(Busy)return;if(e.KeyCode==Keys.Delete&&selected>=0){if(RemoveRequested!=null)RemoveRequested();e.Handled=true;e.SuppressKeyPress=true;}else if(e.KeyCode==Keys.Enter&&Rows.Count==0){if(AddRequested!=null)AddRequested();e.Handled=true;}if(Rows.Count>0&&(e.KeyCode==Keys.Up||e.KeyCode==Keys.Down)){SelectedIndex=Math.Max(0,Math.Min(Rows.Count-1,selected+(e.KeyCode==Keys.Up?-1:1)));offset=Math.Max(0,Math.Min(selected,Math.Max(offset,selected-VisibleRows+1)));Invalidate();e.Handled=true;}}
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;g.Clear(BackColor);if(Width<5||Height<5)return;g.SmoothingMode=SmoothingMode.AntiAlias;
        Color surface=ImageUi.Mix(BackColor,ForeColor,.16);
        using(GraphicsPath p=PickerRoundButton.Shape(new Rectangle(1,1,Width-2,Height-2),12))using(Brush b=new SolidBrush(surface))g.FillPath(b,p);
        if(Rows.Count==0){
            const string caption="Перетащите изображения\nили нажмите для загрузки";
            var flags=TextFormatFlags.HorizontalCenter|TextFormatFlags.WordBreak;
            int tw=Math.Max(1,Width-16),th=TextRenderer.MeasureText(caption,Font,new Size(tw,10000),flags).Height;
            int d=Math.Max(20,Math.Min(34,Height-th-14)),top=Math.Max(3,(Height-d-5-th)/2);
            ShporaDesign.Draw(g,"add",new RectangleF((Width-d)/2f,top,d,d),Busy?ImageUi.Mix(surface,ForeColor,.35):ForeColor);
            ImageUi.DrawText(g,caption,Font,new Rectangle(8,top+d+5,tw,Math.Max(1,Height-top-d-8)),ForeColor,flags);return;
        }
        ImageUi.DrawText(g,"Файлов: "+Rows.Count,Font,new Rectangle(11,2,Math.Max(1,HeaderRemoveX-15),26),ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        if(!Busy&&hover>=0)
        {
            Rectangle bounds=hover==0?new Rectangle(HeaderRemoveX,1,HeaderActionWidth,28):hover==1?new Rectangle(HeaderAddX,1,HeaderActionWidth,28):new Rectangle(HeaderClearX,1,Math.Max(1,HeaderClearWidth-5),28);
            using(GraphicsPath p=PickerRoundButton.Shape(bounds,7))using(Brush b=new SolidBrush(ImageUi.Mix(surface,ForeColor,.12)))g.FillPath(b,p);
        }
        var addBox=new RectangleF(HeaderAddX,0,HeaderActionWidth,30);
        var removeBox=new RectangleF(HeaderRemoveX,0,HeaderActionWidth,30);
        float glyphSize=24*ShporaDesign.Dpi(g);
        Color actionInk=Busy?ImageUi.Mix(surface,ForeColor,.35):ForeColor;
        ShporaDesign.Draw(g,"add",ShporaDesign.Centered(addBox,glyphSize),actionInk);
        ShporaDesign.Draw(g,"close",ShporaDesign.Centered(removeBox,glyphSize),selected>=0?actionInk:ImageUi.Mix(surface,ForeColor,.35));
        ImageUi.DrawText(g,"Очистить",Font,new Rectangle(HeaderClearX,0,Math.Max(1,HeaderClearWidth-5),30),actionInk,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        offset=Math.Max(0,Math.Min(offset,Math.Max(0,Rows.Count-VisibleRows)));
        for(int k=0;k<VisibleRows&&offset+k<Rows.Count;k++){int i=offset+k;Rectangle r=new Rectangle(7,30+k*Row,Math.Max(1,Width-24),Row);if(i==selected)using(Brush b=new SolidBrush(ImageUi.Mix(surface,ForeColor,.12)))using(GraphicsPath p=PickerRoundButton.Shape(r,4))g.FillPath(b,p);r.Inflate(-4,0);
            string stats=i<Stats.Count?Stats[i]:"";
            using(Font small=new Font(Font.FontFamily,Math.Max(7f,Font.Size*.86f),Font.Style)){
                int statWidth=Math.Min(Math.Max(0,r.Width-35),Math.Max(TextRenderer.MeasureText("999 КБ / 999 КБ -99%",small).Width,TextRenderer.MeasureText(stats,small).Width+3));
                Rectangle nameBox=new Rectangle(r.X,r.Y,Math.Max(1,r.Width-statWidth-5),r.Height),statsBox=new Rectangle(r.Right-statWidth,r.Y,statWidth,r.Height);
                ImageUi.DrawText(g,Rows[i],Font,nameBox,ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
                ImageUi.DrawText(g,stats,small,statsBox,ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.Right|TextFormatFlags.EndEllipsis);
            }}
        if(Rows.Count>VisibleRows){int track=Height-37,len=Math.Max(16,track*VisibleRows/Rows.Count),top=32+(track-len)*offset/Math.Max(1,Rows.Count-VisibleRows);using(Pen p=new Pen(ImageUi.Mix(surface,ForeColor,.3),2))g.DrawLine(p,Width-8,32,Width-8,Height-5);using(Pen p=new Pen(ForeColor,2.5f)){p.StartCap=p.EndCap=LineCap.Round;g.DrawLine(p,Width-8,top,Width-8,top+len);}}
    }
}

static class ImageFolderPicker
{
    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    interface FileDialog
    {
        [System.Runtime.InteropServices.PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(uint count,IntPtr specs);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr handler,out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(ShellItem item);
        void SetFolder(ShellItem item);
        void GetFolder(out ShellItem item);
        void GetCurrentSelection(out ShellItem item);
        void SetFileName([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)]string name);
        void GetFileName(out IntPtr name);
        void SetTitle([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)]string title);
        void SetOkButtonLabel([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)]string label);
        void SetFileNameLabel([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)]string label);
        void GetResult(out ShellItem item);
    }
    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    interface ShellItem
    {
        void BindToHandler(IntPtr context,ref Guid handler,ref Guid riid,out IntPtr result);
        void GetParent(out ShellItem parent);
        void GetDisplayName(uint sigdn,out IntPtr result);
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,PreserveSig=true)]
    static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,[System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Interface)]out ShellItem item);
    static void Release(object o){if(o!=null&&System.Runtime.InteropServices.Marshal.IsComObject(o))System.Runtime.InteropServices.Marshal.ReleaseComObject(o);}
    public static string Pick(Form parent,string initial)
    {
        FileDialog dialog=null;ShellItem folder=null,result=null;IntPtr ptr=IntPtr.Zero;
        try{
            Type t=Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"));
            dialog=(FileDialog)Activator.CreateInstance(t);uint opts;dialog.GetOptions(out opts);dialog.SetOptions(opts|0x20u|0x40u|0x800u);
            dialog.SetTitle("Папка для оптимизированных копий");dialog.SetOkButtonLabel("Выбрать папку");
            if(Directory.Exists(initial)){Guid iid=typeof(ShellItem).GUID;if(SHCreateItemFromParsingName(initial,IntPtr.Zero,ref iid,out folder)==0)dialog.SetFolder(folder);}
            int hr=dialog.Show(parent==null?IntPtr.Zero:parent.Handle);if(hr==unchecked((int)0x800704C7))return null;if(hr!=0)System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
            dialog.GetResult(out result);result.GetDisplayName(0x80058000u,out ptr);
            return System.Runtime.InteropServices.Marshal.PtrToStringUni(ptr);
        }finally{if(ptr!=IntPtr.Zero)System.Runtime.InteropServices.Marshal.FreeCoTaskMem(ptr);Release(result);Release(folder);Release(dialog);}
    }
}

public sealed class ImageOptimizerPane : Panel
{
    readonly SheetData data; readonly Action save;
    readonly List<string> files=new List<string>();
    readonly List<ImageOptimizerEngine.Result> results=new List<ImageOptimizerEngine.Result>();
    readonly List<ImageOptimizerEngine.Result> previewResults=new List<ImageOptimizerEngine.Result>();
    readonly ImageFileCard card=new ImageFileCard();
    readonly ImageCompressionSlider compression=new ImageCompressionSlider();
    readonly ImageOption[] formats=new ImageOption[5];
    readonly ImageOption start=new ImageOption();
    readonly PickerRoundButton saveOptions=new PickerRoundButton(false){GlyphId="expand-block",TextAlign=ContentAlignment.MiddleLeft,AccessibleName="Настройки сохранения"};
    readonly PickerRoundButton browse=new PickerRoundButton(false){GlyphId="folder",AccessibleName="Выбрать папку"};
    readonly ImageTick strip=new ImageTick(), same=new ImageTick(), overwrite=new ImageTick();
    readonly Label title=new Label(), status=new Label();
    readonly Panel pathFrame=new Panel();
    readonly TextBox path=new TextBox();
    readonly ToolTip hint=new ToolTip();
    bool busy, loading, savingExpanded;
    int beforeExpandHeight,autoExpandHeight;
    readonly System.Windows.Forms.Timer measureTimer=new System.Windows.Forms.Timer();
    BackgroundWorker measureWorker;
    int measureGeneration;
    string measureKey="";
    int row {get{return Math.Max(28,Font.Height+11);}}
    int gap {get{return Math.Max(6,Font.Height/2);}}
    int CardMinimumHeight{get{return Math.Max(92,2*Font.Height+56);}}
    int FormatMin(int index){return TextRenderer.MeasureText(formats[index].Text,Font).Width+10;}
    int TailHeight(bool custom){int h=row,g=gap;return h-4+Math.Max(30,h)+g+3*(h+g)+(savingExpanded?2*(h-3)+(custom?h+g:0):0)+h+4+g+h;}
    public Size MinimumLeafSize {get{
        int width=24+18+4*gap;for(int i=0;i<5;i++)width+=FormatMin(i);
        return new Size(Math.Max(360,width),Math.Max(360,33+24+CardMinimumHeight+gap+TailHeight(!same.Checked)));
    }}
    void UpdateMinimum(){Form owner=FindForm();if(owner!=null&&owner.MinimumSize!=MinimumLeafSize)owner.MinimumSize=MinimumLeafSize;}
    void ToggleSaving(){
        Form owner=FindForm();if(!savingExpanded&&owner!=null)beforeExpandHeight=owner.Height;
        savingExpanded=!savingExpanded;RefreshSaving();UpdateMinimum();Arrange();
        if(owner!=null){if(savingExpanded)autoExpandHeight=owner.Height>beforeExpandHeight?owner.Height:0;
            else if(autoExpandHeight>0&&owner.Height==autoExpandHeight)owner.Height=Math.Max(owner.MinimumSize.Height,beforeExpandHeight);}
        if(!savingExpanded)autoExpandHeight=0;
    }
    void RefreshSaving(){
        saveOptions.GlyphId=savingExpanded?"collapse-block":"expand-block";
        saveOptions.Text=overwrite.Checked?"Сохранение · перезапись (!)":same.Checked?"Сохранение · исходная папка":"Сохранение · другая папка";
        saveOptions.AccessibleName=(savingExpanded?"Свернуть: ":"Раскрыть: ")+saveOptions.Text;
        same.Visible=overwrite.Visible=savingExpanded;
        pathFrame.Visible=browse.Visible=savingExpanded&&!same.Checked;
        saveOptions.Invalidate();
    }
    public ImageOptimizerPane(SheetData sheet,Action save)
    {
        data=sheet;this.save=save;
        SetStyle(ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
        title.TextAlign=ContentAlignment.MiddleLeft;status.TextAlign=ContentAlignment.MiddleCenter;status.AutoEllipsis=true;
        start.Text="Сжать и сохранить";strip.Text="Удалить метаданные";same.Text="Сохранить в ту же директорию";overwrite.Text="С перезаписью исходника";
        foreach(Control c in new Control[]{card,title,compression,strip,saveOptions,same,overwrite,start,status,pathFrame,browse})Controls.Add(c);
        path.BorderStyle=BorderStyle.None;path.AccessibleName="Путь к папке сохранения";pathFrame.Controls.Add(path);
        pathFrame.Paint+=delegate(object sender,PaintEventArgs e){if(pathFrame.Width<4||pathFrame.Height<4)return;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(GraphicsPath p=PickerRoundButton.Shape(new Rectangle(1,1,pathFrame.Width-3,pathFrame.Height-3),6))using(Pen pen=new Pen(ForeColor,1))e.Graphics.DrawPath(pen,p);};
        string[] labels={"Исходный","JPG","PNG","WebP","AVIF"};
        loading=true;
        for(int i=0;i<5;i++){int index=i;formats[i]=new ImageOption{Text=labels[i]};formats[i].Click+=delegate{data.ImageFormat=index;SettingsChanged();};Controls.Add(formats[i]);}
        hint.SetToolTip(formats[0],"Сохранить исходный формат");formats[0].AccessibleName="Исходный формат";
        data.ImageFormat=Math.Max(0,Math.Min(4,data.ImageFormat));
        compression.Value=data.ImageCompression<0?(data.ImageMode==0?0:Math.Max(1,100-data.ImageQuality)):Math.Max(0,Math.Min(100,data.ImageCompression));
        strip.Checked=data.ImageStrip;same.Checked=data.ImageSameFolder;overwrite.Checked=data.ImageOverwrite&&same.Checked;
        path.Text=data.ImageDestination??"";savingExpanded=!same.Checked||overwrite.Checked;loading=false;
        saveOptions.Click+=delegate{ToggleSaving();};hint.SetToolTip(saveOptions,"Папка и перезапись исходников");
        compression.ValueChanged+=delegate{SettingsChanged();};
        strip.CheckedChanged+=delegate{SettingsChanged();};same.CheckedChanged+=delegate{if(!same.Checked)overwrite.Checked=false;if(!same.Checked&&String.IsNullOrWhiteSpace(path.Text)&&files.Count>0)path.Text=Path.GetDirectoryName(files[0]);SettingsChanged();Arrange();};
        overwrite.CheckedChanged+=delegate{SettingsChanged();};path.TextChanged+=delegate{SettingsChanged();};
        browse.Click+=delegate{ChooseDirectory();};start.Click+=delegate{ProcessFiles();};
        card.AddRequested+=Choose;card.ClearRequested+=delegate{files.Clear();results.Clear();RefreshFiles();};card.RemoveRequested+=RemoveSelected;
        card.SelectionChanged+=delegate{hint.Hide(card);};
        string hoverHint=null;
        card.MouseMove+=delegate(object sender,MouseEventArgs e){int i=card.RowAt(e.Location);string next=card.ActionHint(e.Location)??(i>=0&&i<card.Rows.Count?card.Rows[i]+"\n"+card.Stats[i]+"\n"+card.Details[i]:"");if(next==hoverHint)return;hoverHint=next;hint.Hide(card);hint.SetToolTip(card,next);};
        card.MouseLeave+=delegate{hoverHint=null;hint.Hide(card);hint.SetToolTip(card,"");};
        card.MouseDown+=delegate{hint.Hide(card);};
        foreach(Control c in new Control[]{this,card}){c.AllowDrop=true;c.DragEnter+=delegate(object sender,DragEventArgs e){e.Effect=!busy&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;};c.DragDrop+=delegate(object sender,DragEventArgs e){if(!busy&&e.Data.GetDataPresent(DataFormats.FileDrop))AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));};}
        hint.SetToolTip(overwrite,"Только в папке исходника. При смене формата сохраняется файл с новым расширением без суффикса, затем удаляется старый. Совпадающий файл не заменяется. Требуется подтверждение.");hint.SetToolTip(compression,"0 — без потерь; 10 — минимальное; 40 — среднее; 65 — сильное; 85 — экстремальное. PNG остаётся без потерь.");
        hint.SetToolTip(strip,"Удаляет EXIF, XMP, IPTC и комментарии: GPS, данные камеры и другие служебные сведения. Обычно экономия небольшая; ICC-профиль сохраняется.\nДля архива оригиналов лучше не включать.");
        hint.SetToolTip(browse,"Выбрать папку");hint.SetToolTip(path,"Вставьте путь к существующей папке (Ctrl+V).");
        measureTimer.Interval=450;measureTimer.Tick+=delegate{measureTimer.Stop();BeginMeasure();};
        Resize+=delegate{Arrange();};Disposed+=delegate{CancelMeasure();measureTimer.Dispose();hint.Dispose();};SettingsChanged();RefreshFiles();
    }
    public void FocusInput(){card.Focus();}
    public void ApplyStyle(Color paper,Color ink,Font font)
    {
        BackColor=paper;ForeColor=ink;Font=font;
        foreach(Control c in Controls){c.BackColor=paper;c.ForeColor=ink;c.Font=font;c.Invalidate();}
        path.BackColor=paper;path.ForeColor=ink;path.Font=font;Arrange();
    }
    void Arrange()
    {
        int pad=12,w=Math.Max(20,Width-2*pad),h=row,g=gap;
        bool custom=!same.Checked;
        int tail=TailHeight(custom);
        int cardH=Math.Max(CardMinimumHeight,Height-tail-2*pad-g);
        int y=pad;card.Bounds=new Rectangle(pad,y,w,cardH);y+=cardH+g;
        title.Bounds=new Rectangle(pad,y,w,h-4);y+=h-4;
        compression.Bounds=new Rectangle(pad,y,w,Math.Max(30,h));y+=Math.Max(30,h)+g;
        int needed=4*g;for(int i=0;i<5;i++)needed+=FormatMin(i);
        int extra=Math.Max(0,w-needed),x=pad;
        for(int i=0;i<5;i++){int bw=i==4?Math.Max(1,pad+w-x):FormatMin(i)+extra/5;formats[i].Bounds=new Rectangle(x,y,bw,h);x+=bw+g;}y+=h+g;
        strip.Bounds=new Rectangle(pad,y,w,h);y+=h+g;
        saveOptions.Bounds=new Rectangle(pad,y,w,h);y+=h+g;
        if(savingExpanded){
            same.Bounds=new Rectangle(pad,y,w,h-3);y+=h-3;
            overwrite.Bounds=new Rectangle(pad,y,w,h-3);y+=h-3;
            if(custom){y+=g;pathFrame.Bounds=new Rectangle(pad,y,Math.Max(10,w-h-g),h);path.Bounds=new Rectangle(7,Math.Max(2,(h-path.PreferredHeight)/2),Math.Max(1,pathFrame.Width-14),path.PreferredHeight);browse.Bounds=new Rectangle(pad+w-h,y,h,h);y+=h;}
        }
        start.Bounds=new Rectangle(pad,y,w,h+4);y+=h+4+g;
        status.Bounds=new Rectangle(pad,y,w,Math.Max(0,Math.Min(h,Height-y-2)));
    }
    void SettingsChanged()
    {
        if(loading)return;
        if(!same.Checked&&overwrite.Checked){overwrite.Checked=false;return;}
        data.ImageCompression=compression.Value;data.ImageMode=compression.Value==0?0:compression.Value<40?1:2;data.ImageQuality=Math.Max(1,100-compression.Value);
        data.ImageStrip=strip.Checked;data.ImageSameFolder=same.Checked;data.ImageOverwrite=overwrite.Checked;data.ImageDestination=path.Text;
        string kind=compression.Value==0?"без потерь":compression.Value<=10?"минимальное":compression.Value<65?"среднее":compression.Value<85?"сильное":"экстремальное";
        title.Text="Степень сжатия · "+kind+(data.ImageMaxSide>0&&compression.Value!=0?" · ≤ "+data.ImageMaxSide+" px":"");
        RefreshSaving();UpdateMinimum();Arrange();save();UpdateButtons();
        string key=data.ImageMode+":"+data.ImageFormat+":"+data.ImageQuality+":"+(data.ImageMode==0?0:data.ImageMaxSide)+":"+data.ImageStrip;
        if(key!=measureKey){measureKey=key;ScheduleMeasure();}
    }
    void UpdateButtons()
    {
        card.Busy=busy;compression.Enabled=strip.Enabled=same.Enabled=path.Enabled=browse.Enabled=!busy;
        overwrite.Enabled=!busy&&same.Checked;
        for(int i=0;i<5;i++){formats[i].Enabled=!busy;formats[i].Selected=data.ImageFormat==i;formats[i].Invalidate();}
        start.Enabled=!busy&&files.Count>0;start.Invalidate();overwrite.Invalidate();card.Invalidate();
    }
    void Choose()
    {
        if(busy)return;
        using(OpenFileDialog d=new OpenFileDialog{Multiselect=true,Filter="Изображения|*.jpg;*.jpeg;*.png;*.webp;*.avif"})
        {if(files.Count>0)d.InitialDirectory=Path.GetDirectoryName(files[0]);if(d.ShowDialog(FindForm())==DialogResult.OK)AddFiles(d.FileNames);}
    }
    void ChooseDirectory()
    {
        if(busy)return;
        string initial=Directory.Exists(path.Text)?path.Text:files.Count>0?Path.GetDirectoryName(files[0]):"";
        try{string chosen=ImageFolderPicker.Pick(FindForm(),initial);if(!String.IsNullOrEmpty(chosen))path.Text=chosen;}
        catch(Exception ex){MessageBox.Show(FindForm(),"Не удалось открыть выбор папки. Вставьте путь вручную.\n"+ex.Message,"Сохранение");path.Focus();}
    }
    void AddFiles(string[] paths)
    {
        foreach(string p in paths){if(!File.Exists(p)||ImageOptimizerEngine.Extension(p)==null)continue;bool exists=false;foreach(string f in files)if(String.Equals(f,p,StringComparison.OrdinalIgnoreCase)){exists=true;break;}if(!exists)files.Add(p);}
        if(!same.Checked&&String.IsNullOrWhiteSpace(path.Text)&&files.Count>0)path.Text=Path.GetDirectoryName(files[0]);
        results.Clear();RefreshFiles();
    }
    void RemoveSelected()
    {
        if(busy)return;
        int index=card.SelectedIndex;if(index<0||index>=files.Count)return;
        // Only the in-memory queue is edited. Never delete or rename the original.
        CancelMeasure();int oldCount=files.Count;
        bool haveSaved=results.Count==oldCount,havePreview=previewResults.Count==oldCount;
        files.RemoveAt(index);if(haveSaved)results.RemoveAt(index);else results.Clear();
        if(havePreview)previewResults.RemoveAt(index);else previewResults.Clear();
        card.RemoveRow(index);UpdateButtons();
        if(files.Count==0){status.Text="";return;}
        if(haveSaved){ShowTotals(results);return;}
        if(!havePreview){for(int i=0;i<files.Count;i++)previewResults.Add(null);}
        bool pending=false;foreach(var r in previewResults)if(r==null){pending=true;break;}
        if(pending){status.Text="Расчёт…";measureTimer.Start();}else ShowTotals(previewResults);
    }
    void RefreshFiles()
    {
        List<string> rows=new List<string>(),stats=new List<string>();foreach(string p in files){rows.Add(Path.GetFileName(p));stats.Add(PendingStat(p));}
        card.SetRows(rows,stats);status.Text="";UpdateButtons();ScheduleMeasure();
    }

    static string PendingStat(string p){try{return ImageOptimizerEngine.SizeText(new FileInfo(p).Length)+" / …";}catch{return "…";}}
    static string ResultStat(ImageOptimizerEngine.Result r,string p)
    {
        if(r==null||r.Before<=0){try{return ImageOptimizerEngine.SizeText(new FileInfo(p).Length)+" / ошибка";}catch{return "Ошибка";}}
        return ImageOptimizerEngine.StatsText(r.Before,r.After);
    }
    void CancelMeasure()
    {
        measureGeneration++;measureTimer.Stop();
        if(measureWorker!=null)measureWorker.CancelAsync();
    }
    void ScheduleMeasure()
    {
        CancelMeasure();previewResults.Clear();
        if(busy||files.Count==0)return;
        results.Clear();for(int i=0;i<files.Count;i++)previewResults.Add(null);
        for(int i=0;i<files.Count&&i<card.Rows.Count;i++)card.SetStat(i,PendingStat(files[i]),"Ожидание расчёта");
        status.Text="Расчёт…";measureTimer.Start();
    }
    void BeginMeasure()
    {
        if(IsDisposed||busy||files.Count==0)return;
        if(measureWorker!=null){measureTimer.Start();return;}
        string[] input=files.ToArray();int gen=measureGeneration,m=data.ImageMode,f=data.ImageFormat,q=data.ImageQuality,n=data.ImageMaxSide;bool remove=strip.Checked;
        BackgroundWorker worker=new BackgroundWorker{WorkerReportsProgress=true,WorkerSupportsCancellation=true};measureWorker=worker;
        ImageOptimizerEngine.Result[] values=previewResults.Count==input.Length?previewResults.ToArray():new ImageOptimizerEngine.Result[input.Length];
        worker.DoWork+=delegate(object sender,DoWorkEventArgs e)
        {
            try{
                using(ImageOptimizerEngine engine=new ImageOptimizerEngine(()=>worker.CancellationPending))
                for(int i=0;i<input.Length;i++){
                    if(worker.CancellationPending){e.Cancel=true;return;}
                    if(values[i]!=null)continue;
                    ImageOptimizerEngine.Result r;
                    try{r=engine.Optimize(input[i],null,m,f,q,n,remove,false,true);}
                    catch(OperationCanceledException){e.Cancel=true;return;}
                    catch(Exception ex){r=new ImageOptimizerEngine.Result{Source=input[i],Message="Ошибка: "+ex.Message};}
                    if(worker.CancellationPending){e.Cancel=true;return;}
                    worker.ReportProgress(i,r);
                }
            }catch(OperationCanceledException){e.Cancel=true;}
        };
        worker.ProgressChanged+=delegate(object sender,ProgressChangedEventArgs e)
        {
            if(IsDisposed||busy||gen!=measureGeneration)return;
            int i=e.ProgressPercentage;var r=(ImageOptimizerEngine.Result)e.UserState;values[i]=r;if(i<previewResults.Count)previewResults[i]=r;
            card.SetStat(i,ResultStat(r,input[i]),r.Message);
            status.Text="Расчёт "+(i+1)+" / "+input.Length;
        };
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e)
        {
            if(measureWorker==worker)measureWorker=null;worker.Dispose();
            if(IsDisposed||busy||gen!=measureGeneration||e.Cancelled)return;
            if(e.Error!=null){status.Text="Не удалось рассчитать: "+e.Error.Message;return;}
            ShowTotals(values);
        };
        worker.RunWorkerAsync();
    }
    void ShowTotals(IEnumerable<ImageOptimizerEngine.Result> values)
    {
        long before=0,after=0;int errors=0;
        foreach(var r in values){if(r==null||r.Before<=0){errors++;continue;}before+=r.Before;after+=r.After;}
        status.Text=(before>0?ImageOptimizerEngine.StatsText(before,after):"Нет результата")+(errors>0?" · ошибок: "+errors:"");
    }
    public void ChangeMaxSide()
    {
        if(busy)return;
        using(Form dialog=new Form{Text="Максимальная сторона",StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,BackColor=BackColor,ForeColor=ForeColor,Font=Font,ClientSize=new Size(310,112)})
        using(Label label=new Label{Text="0 — исходный размер (в пикселях)",Bounds=new Rectangle(12,9,286,25),ForeColor=ForeColor})
        using(TextBox field=new TextBox{Text=data.ImageMaxSide.ToString(),Bounds=new Rectangle(12,35,286,26),BackColor=BackColor,ForeColor=ForeColor,BorderStyle=BorderStyle.FixedSingle})
        using(ImageOption ok=new ImageOption{Text="Готово",Bounds=new Rectangle(90,70,130,30),BackColor=BackColor,ForeColor=ForeColor})
        {ok.Click+=delegate{int n;if(!Int32.TryParse(field.Text,out n)||n<0||n>24000){MessageBox.Show(dialog,"Укажите число от 0 до 24000.");return;}data.ImageMaxSide=n;SettingsChanged();dialog.DialogResult=DialogResult.OK;};dialog.Controls.Add(label);dialog.Controls.Add(field);dialog.Controls.Add(ok);dialog.AcceptButton=ok;MinimalDialogChrome.Attach(dialog);dialog.ShowDialog(FindForm());}
    }
    void ProcessFiles()
    {
        if(busy||files.Count==0)return;
        bool sourceDir=same.Checked,replace=overwrite.Checked&&sourceDir;
        string folder="";
        if(!sourceDir){try{folder=Path.GetFullPath(path.Text.Trim().Trim('"'));if(!Directory.Exists(folder))throw new IOException();}catch{MessageBox.Show(FindForm(),"Вставьте путь к существующей папке или выберите её.","Сохранение");path.Focus();return;}}
        if(replace&&MessageBox.Show(FindForm(),"Заменить исходные файлы ("+files.Count+")? При смене формата исходник будет удалён только после проверки нового файла с прежним именем и новым расширением. Если такой файл уже существует, исходник сохранится. Потери качества необратимы.","Перезапись исходников",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        string[] input=files.ToArray();int m=data.ImageMode,f=data.ImageFormat,q=data.ImageQuality,n=data.ImageMaxSide;bool remove=strip.Checked;
        CancelMeasure();previewResults.Clear();results.Clear();for(int i=0;i<input.Length;i++)results.Add(null);
        busy=true;UpdateButtons();status.Text="Подготовка…";
        BackgroundWorker worker=new BackgroundWorker{WorkerReportsProgress=true};
        worker.DoWork+=delegate{
            using(ImageOptimizerEngine engine=new ImageOptimizerEngine())
                for(int i=0;i<input.Length;i++){
                    ImageOptimizerEngine.Result r;
                    try{r=engine.Optimize(input[i],sourceDir?Path.GetDirectoryName(input[i]):folder,m,f,q,n,remove,replace);}
                    catch(Exception ex){r=new ImageOptimizerEngine.Result{Source=input[i],Message="Ошибка: "+ex.Message};}
                    worker.ReportProgress(i,r);
                }
        };
        worker.ProgressChanged+=delegate(object sender,ProgressChangedEventArgs e){
            if(IsDisposed)return;int i=e.ProgressPercentage;ImageOptimizerEngine.Result r=(ImageOptimizerEngine.Result)e.UserState;
            results[i]=r;if(r.Replaced&&!String.IsNullOrEmpty(r.Output)){files[i]=r.Output;card.Rows[i]=Path.GetFileName(r.Output);}
            card.SetStat(i,ResultStat(r,input[i]),r.Message);status.Text=(i+1)+" / "+input.Length;
        };
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
            worker.Dispose();if(IsDisposed)return;busy=false;
            long orig=0,after=0;int error=0;foreach(ImageOptimizerEngine.Result r in results){if(r==null||r.Before==0){error++;continue;}orig+=r.Before;after+=r.After;}
            status.Text=e.Error!=null?"Ошибка: "+e.Error.Message:ImageOptimizerEngine.SizeText(orig)+" → "+ImageOptimizerEngine.SizeText(after)+(orig>0?" ("+((after-orig)*100.0/orig).ToString("+0.#;-0.#;0")+"%)":"")+(error>0?" · ошибок: "+error:"");
            UpdateButtons();
        };
        worker.RunWorkerAsync();
    }
    public static bool VerifyLayout()
    {
        using(ImageOptimizerPane p=new ImageOptimizerPane(new SheetData(),delegate{}))
        using(Font f=new Font("Segoe UI",12)){
            p.ApplyStyle(Color.Beige,Color.Black,f);
            p.Size=new Size(p.MinimumLeafSize.Width-18,p.MinimumLeafSize.Height-33);
            if(p.savingExpanded||p.same.Visible||p.overwrite.Visible||p.saveOptions.Bottom>p.start.Top)return false;
            for(int i=0;i<5;i++)if(p.formats[i].Width<p.FormatMin(i))return false;
            p.ToggleSaving();
            foreach(bool source in new bool[]{true,false}){
                p.same.Checked=source;p.data.ImageFormat=3;p.SettingsChanged();p.Size=new Size(p.MinimumLeafSize.Width-18,p.MinimumLeafSize.Height-33);p.Arrange();
                if(p.overwrite.Enabled!=source)return false;
                foreach(Control c in new Control[]{p.card,p.compression,p.formats[4],p.start,p.same,p.overwrite,p.status})if(c.Right>p.Width||c.Bottom>p.Height||c.Top<0)return false;
                if(!source&&(p.pathFrame.Bottom>p.Height||p.browse.Right>p.Width))return false;
                for(int i=0;i<5;i++)if(p.formats[i].Width<p.FormatMin(i))return false;
            }
            p.ToggleSaving();if(p.savingExpanded||p.pathFrame.Visible||p.same.Visible)return false;
            foreach(float fontSize in new[]{10f,16f,20f})using(Font sampleFont=new Font("Segoe UI",fontSize)){
                p.ApplyStyle(Color.Beige,Color.Black,sampleFont);p.Size=new Size(p.MinimumLeafSize.Width-18,p.MinimumLeafSize.Height-33);
                for(int i=0;i<5;i++)if(p.formats[i].Width<p.FormatMin(i))return false;
                if(p.start.Bottom>p.Height||p.saveOptions.Bottom>p.start.Top)return false;
                p.ToggleSaving();p.Size=new Size(p.MinimumLeafSize.Width-18,p.MinimumLeafSize.Height-33);
                if(p.pathFrame.Bottom>p.start.Top||p.start.Bottom>p.Height)return false;
                p.ToggleSaving();p.ApplyStyle(Color.Beige,Color.Black,f);
            }
            string first=Path.GetTempFileName(),second=Path.GetTempFileName();
            try{
                File.WriteAllText(second,"original");p.files.Add(first);p.files.Add(second);p.RefreshFiles();p.card.SelectedIndex=1;
                p.previewResults[0]=new ImageOptimizerEngine.Result{Source=first,Before=100,After=50};p.previewResults[1]=new ImageOptimizerEngine.Result{Source=second,Before=200,After=100};p.card.SetStat(0,"retained","test");
                p.RemoveSelected();
                if(p.files.Count!=1||p.files[0]!=first||p.card.Rows.Count!=1||p.card.Stats.Count!=1||p.card.SelectedIndex!=0||p.card.Stats[0]!="retained"||p.previewResults.Count!=1||p.previewResults[0].After!=50||p.measureTimer.Enabled||File.ReadAllText(second)!="original")return false;
                p.RemoveSelected();if(p.files.Count!=0||p.card.Rows.Count!=0||p.card.SelectedIndex!=-1||!File.Exists(first))return false;
            }finally{File.Delete(first);File.Delete(second);}
        }
        return true;
    }
    public void ShowLicenses()
    {
        var text=new System.Text.StringBuilder();
        using(Stream input=typeof(ImageOptimizerEngine).Assembly.GetManifestResourceStream("Shpora.Images.zip"))
        using(ZipArchive zip=new ZipArchive(input,ZipArchiveMode.Read))
            foreach(ZipArchiveEntry entry in zip.Entries)
            {
                string name=entry.Name.ToLowerInvariant();
                if(entry.Length>0&&entry.Length<500000&&(name.StartsWith("license")||name.StartsWith("copying")||name.StartsWith("third-party")||name.StartsWith("readme")||name.StartsWith("notice")))
                    using(StreamReader reader=new StreamReader(entry.Open()))text.Append(entry.FullName+"\r\n"+reader.ReadToEnd()+"\r\n\r\n");
            }
        using(Form dialog=ShporaTextDialog.Create("Лицензии оптимизатора",text.ToString(),BackColor,ForeColor))dialog.ShowDialog(FindForm());
    }
}

