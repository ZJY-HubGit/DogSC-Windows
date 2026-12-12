using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("DogSC for Windows · 便携启动器")]
[assembly: AssemblyProduct("DogSC for Windows")]
[assembly: AssemblyVersion("0.2.1.0")]
[assembly: AssemblyFileVersion("0.2.1.0")]
internal static class Portable
{
    static string VersionKey {get {using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("version"))using(var r=new StreamReader(s))return r.ReadToEnd().Trim();}}
    static string CacheRoot {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DogSC.Windows.Port","portable");}}
    static string[] Slots(string root,string key){return new[]{Path.Combine(root,key),Path.Combine(root,key+"-repair")};}
    static string Cached(string[] slots){
        return slots.FirstOrDefault(d=>File.Exists(Path.Combine(d,"complete"))&&File.Exists(Path.Combine(d,"DogSC.exe"))&&File.Exists(Path.Combine(d,"ffmpeg.exe"))&&File.Exists(Path.Combine(d,"ffprobe.exe")));
    }

    static string Expand(string directory,Action<int> progress)
    {
        string root=Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("package"))
        using(var zip=new ZipArchive(s,ZipArchiveMode.Read)){
            Directory.CreateDirectory(root);
            long total=zip.Entries.Sum(e=>e.Length),done=0;
            byte[] buffer=new byte[131072];
            foreach(var entry in zip.Entries){
                string file=Path.GetFullPath(Path.Combine(root,entry.FullName));
                if(!file.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(entry.FullName);
                if(entry.Name.Length==0){Directory.CreateDirectory(file);continue;}
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using(var input=entry.Open())using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    int count; while((count=input.Read(buffer,0,buffer.Length))>0){output.Write(buffer,0,count);done+=count;progress((int)(done*100/total));}
                    if(output.Length!=entry.Length)throw new InvalidDataException(entry.FullName);
                }
            }
        }
        return Path.Combine(root,"DogSC.exe");
    }
    static string Install(Action<int> progress)
    {
        string root=CacheRoot;
        string key=VersionKey;
        using(var mutex=new Mutex(false,@"Local\DogSCPortable-"+key)){
            try{mutex.WaitOne();}catch(AbandonedMutexException){}
            try{
                var paths=Slots(root,key);
                // Repair in a new directory to preserve any running copy.
                string slot=Cached(paths);
                if(slot!=null)return Path.Combine(slot,"DogSC.exe");
                Directory.CreateDirectory(root);
                string stage=Path.Combine(root,"unpack-"+Guid.NewGuid().ToString("N"));
                try{
                    Expand(stage,progress);
                    File.WriteAllText(Path.Combine(stage,"complete"),key);
                    slot=paths.FirstOrDefault(d=>!Directory.Exists(d));
                    if(slot==null)throw new IOException("便携组件缓存受损，请删除或移走目录后重新运行："+root);
                    Directory.Move(stage,slot);return Path.Combine(slot,"DogSC.exe");
                }finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
            }finally{mutex.ReleaseMutex();}
        }
    }
    static string Argument(string input){return "\""+Path.GetFullPath(input).TrimEnd('\\')+"\"";}
    static void Launch(string exe,string[] args){
        string argument=args.Length==1?Argument(args[0]):"";
        using(Process.Start(new ProcessStartInfo(exe,argument){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)})){}
    }
    static async Task CopyLines(Stream from,Stream to,bool close){
        var utf=new UTF8Encoding(false);
        using(var r=new StreamReader(from,utf,true,4096,true))
        using(var w=new StreamWriter(to,utf,4096,!close){AutoFlush=true}){
            string line;while((line=await r.ReadLineAsync())!=null)await w.WriteLineAsync(line);
        }
    }
    static int Mcp(string project){
        try{
            string exe=Install(delegate{});
            var launch=new ProcessStartInfo(exe,"--mcp "+Argument(project)){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(exe)};
            using(var process=Process.Start(launch)){
                var input=Task.Run(()=>CopyLines(Console.OpenStandardInput(),process.StandardInput.BaseStream,true));
                var output=CopyLines(process.StandardOutput.BaseStream,Console.OpenStandardOutput(),false);
                var errors=CopyLines(process.StandardError.BaseStream,Console.OpenStandardError(),false);
                process.WaitForExit();Task.WaitAll(output,errors);if(input.IsCompleted)input.GetAwaiter().GetResult();return process.ExitCode;
            }
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException().Message);return 1;}
    }
    [STAThread] static int Main(string[] args)
    {
        // A headless extraction mode also supports verifying the delivered binary end to end.
        if(args.Length==2&&args[0]=="--extract-to"){try{Expand(args[1],delegate{});return 0;}catch{return 1;}}
        if(args.Length==2&&args[0]=="--mcp")return Mcp(args[1]);
        string cached=Cached(Slots(CacheRoot,VersionKey));
        if(cached!=null)try{Launch(Path.Combine(cached,"DogSC.exe"),args);return 0;}catch(Exception ex){MessageBox.Show(ex.GetBaseException().Message,"DogSC");return 1;}
        Application.EnableVisualStyles();
        using(var form=new Form{Text="DogSC for Windows",ClientSize=new Size(445,99),StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,
            Font=new Font("Microsoft YaHei UI",10),MaximizeBox=false,MinimizeBox=false,ControlBox=false,Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath)}){
            form.Controls.Add(new Label{Text="正在准备 DogSC 便携组件…",Location=new Point(18,16),AutoSize=true});
            var bar=new ProgressBar{Location=new Point(18,52),Size=new Size(409,19)};form.Controls.Add(bar);
            int percent=0,code=0;
            using(var timer=new System.Windows.Forms.Timer{Interval=100}){
                timer.Tick+=delegate{bar.Value=Volatile.Read(ref percent);};
                form.Shown+=async delegate{
                    try{
                        timer.Start();string exe=await Task.Run(()=>Install(v=>Volatile.Write(ref percent,v)));
                        Launch(exe,args);
                    }catch(Exception ex){code=1;MessageBox.Show(form,ex.GetBaseException().Message,"DogSC",MessageBoxButtons.OK,MessageBoxIcon.Error);}
                    finally{timer.Stop();form.Close();}
                };
                Application.Run(form);return code;
            }
        }
    }
}
