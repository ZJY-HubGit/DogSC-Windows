using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DogSC
{
    internal static class WhisperCaptions
    {
        const string Model = "ggml-tiny-q5_1.bin";
        static string Runtime { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"whisper-runtime"); } }
        public static bool Available { get { return File.Exists(Path.Combine(Runtime,"whisper-cli.exe")) && File.Exists(Path.Combine(Runtime,Model)); } }
        static string Q(string value) {return "\""+value+"\"";}
        public static string Transcribe(string wave,string language,Action<string> status,CancellationToken cancellation)
        {return Recognize(wave,language,status,cancellation,false);}
        internal static string Timed(string wave,string language)
        {return Recognize(wave,language,null,CancellationToken.None,true);}
        static string Recognize(string wave,string language,Action<string> status,CancellationToken cancellation,bool words)
        {
            if(!Available) throw new FileNotFoundException("找不到随附 Whisper 识别器或语音模型。");
            if(!File.Exists(wave)) throw new FileNotFoundException("找不到识别音轨。",wave);
            if(!Regex.IsMatch(language??"", "^(auto|[a-z]{2,3})$")) throw new ArgumentException("不支持的语种。");
            string folder=Path.GetDirectoryName(Path.GetFullPath(wave));
            string prefix=Path.Combine(folder,"whisper-"+Guid.NewGuid().ToString("N"));
            string file=prefix+(words?".json":".srt");
            var pi=new ProcessStartInfo(Path.Combine(Runtime,"whisper-cli.exe"),"-m "+Model+" -f "+Q(Path.GetFullPath(wave))+" -l "+language+(words?" -ml 1 -sow -ojf":" -osrt")+" -of "+Q(prefix)+" -pp -ng -t "+Math.Max(1,Math.Min(Environment.ProcessorCount/2,8)))
            {WorkingDirectory=Runtime,CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true,StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8};
            try
            {
                cancellation.ThrowIfCancellationRequested();
                using(var process=new Process {StartInfo=pi})
                {
                    var errors=new StringBuilder();
                    object sync=new object(); string progress="正在使用 Whisper 离线识别…";
                    process.OutputDataReceived+=delegate {};
                    process.ErrorDataReceived+=delegate(object sender, DataReceivedEventArgs e){
                        if(e.Data==null) return;
                        lock(sync) {
                            if(errors.Length>6000) errors.Remove(0,3000);
                            errors.AppendLine(e.Data);
                            var m=Regex.Match(e.Data,@"progress\s*=\s*(\d+)%");
                            if(m.Success) progress="Whisper 识别 "+m.Groups[1].Value+"%";
                        }
                    };
                    process.Start();
                    try
                    {
                        process.BeginErrorReadLine();process.BeginOutputReadLine();
                        while(!process.WaitForExit(200))
                        {
                            cancellation.ThrowIfCancellationRequested();
                            string text;lock(sync)text=progress;if(status!=null)status(text);
                        }
                        process.WaitForExit(); cancellation.ThrowIfCancellationRequested();
                        if(process.ExitCode!=0 || !File.Exists(file))
                            throw new InvalidOperationException("Whisper 识别失败。\n"+errors.ToString().Trim());
                        return File.ReadAllText(file,Encoding.UTF8).Trim();
                    }
                    finally {if(!process.HasExited){process.Kill();process.WaitForExit();}}
                }
            }
            finally {if(File.Exists(file))File.Delete(file);}
        }
    }
}
