using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DogSC
{
    internal sealed class CapturePlan {
        internal Rectangle Bounds;
        internal IntPtr Window;
        internal string Camera, MicId, Encoder, Title, Codec; internal int MaxHeight;
        internal bool CameraOnly, Microphone, SystemAudio, Pointer, Trace, AutoEncoder;
        internal int Fps;
    }

    internal static class CaptureTools {
        internal static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        internal static string Number(double n) { return n.ToString("0.######",Inv); }
        internal static string Quote(string s)
        {
            var builder = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in s)
            {
                if (c == '\\') { slashes++; continue; }
                builder.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
                builder.Append(c);
                slashes = 0;
            }
            return builder.Append('\\', slashes * 2).Append('"').ToString();
        }
        internal static ProcessStartInfo Tool(string exe,string args) {
            return new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,exe+".exe"),args) {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,StandardErrorEncoding=Encoding.UTF8 };
        }
        internal static string Run(string exe,string args, bool output, CancellationToken token=default(CancellationToken),int timeout=0,string workingDirectory=null) {
            var info=Tool(exe,args); if(workingDirectory!=null)info.WorkingDirectory=workingDirectory; info.RedirectStandardOutput=output;
            var errors=new StringBuilder();
            using(var p=new Process {StartInfo=info}) {
                p.ErrorDataReceived+=delegate(object s,DataReceivedEventArgs e) {
                    if(e.Data!=null) lock(errors) { if(errors.Length>8192) errors.Remove(0,4096); errors.AppendLine(e.Data); }
                };
                token.ThrowIfCancellationRequested();
                p.Start(); p.BeginErrorReadLine();
                var stdout=output?p.StandardOutput.ReadToEndAsync():null;
                var elapsed=Stopwatch.StartNew();
                try {
                    while(!p.WaitForExit(100)){
                        token.ThrowIfCancellationRequested();
                        if(timeout>0 && elapsed.ElapsedMilliseconds>timeout)throw new IOException(exe+" 启动超时");
                    }
                    p.WaitForExit();token.ThrowIfCancellationRequested();
                } catch {
                    if(!p.HasExited)try{p.Kill();p.WaitForExit();}catch(InvalidOperationException){}
                    throw;
                }
                string result=output?stdout.Result:"";
                if(p.ExitCode!=0) throw new IOException(errors.ToString());
                return result;
            }
        }
        internal static double Duration(string file) {
            return double.Parse(Run("ffprobe","-v error -show_entries format=duration -of csv=p=0 "+Quote(file),true).Trim(),Inv);
        }
    }

    internal sealed class CaptureVideo : IDisposable {
        internal Process Process;
        internal string File; internal string Error {get {lock(log) return log.ToString();}}
        readonly StringBuilder log=new StringBuilder();
        internal bool ProRes; internal double StartUtc;
        int frameRate,encodedFrames;long outputMicros;bool complete;
        internal double RecordedDuration(){
            if(complete && encodedFrames>0 && frameRate>0){
                double span=encodedFrames/(double)frameRate;
                if(Math.Abs(span-outputMicros/1000000.0)<=2.0/frameRate)return span;
            }
            return CaptureTools.Duration(File);
        }
        internal bool Exited {get {return Process!=null && Process.HasExited;}}
        readonly ManualResetEvent frame=new ManualResetEvent(false);
        internal CaptureVideo(string file) { File=file; }
        internal void Start(string args, int fps, string encoder, string format="H.264",int maxHeight=0) {
            frameRate=fps;
            string codec=encoder=="NVIDIA"?"h264_nvenc -preset p2 -tune ll -bf 0 -rc vbr -cq 22 -b:v 0":encoder=="Intel"?"h264_qsv -preset veryfast -bf 0 -async_depth 2 -look_ahead 0 -global_quality 23":encoder=="AMD"?"h264_amf -usage lowlatency -quality speed -rc cqp -qp_i 22 -qp_p 22":"libx264 -threads 0 -preset ultrafast -tune zerolatency -crf 21";
            bool hevc=format=="HEVC"; ProRes=format=="ProRes";
            if(hevc){codec=codec.Replace("h264_","hevc_");if(codec.StartsWith("libx264"))codec="libx265 -preset ultrafast -tune zerolatency -crf 24";}
            if(ProRes)codec="prores_ks -profile:v 2 -threads 8";
            string filter="pad=ceil(iw/2)*2:ceil(ih/2)*2";
            if(maxHeight>0)filter+=","+"scale=-2:'min(ih,"+maxHeight+")'";
            var info=CaptureTools.Tool("ffmpeg","-hide_banner -loglevel info -y -nostats -stats_period 0.1 -progress pipe:1 "+args+
                " -map 0:v:0 -an -vf "+CaptureTools.Quote(filter)+" -pix_fmt "+(ProRes?"yuv422p10le":"yuv420p")+" -r "+fps+" -fps_mode cfr -c:v "+codec+
                (Path.GetExtension(File)==".mkv"?" -f matroska":" -movflags +hybrid_fragmented+frag_keyframe -frag_duration 2000000")+" "+CaptureTools.Quote(File));
            info.RedirectStandardInput=true; info.RedirectStandardOutput=true;
            Process=new Process { StartInfo=info };
            Process.ErrorDataReceived+=delegate(object s,DataReceivedEventArgs e) {
                if(e.Data==null)return;
                var match=Regex.Match(e.Data,@"Duration:.*?start:\s*(\d{10}\.\d+)");
                double start;
                if(match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float,CaptureTools.Inv,out start) && Math.Abs(start-CaptureAudio.UtcNow())<120) StartUtc=start;
                lock(log) { if(log.Length>8192)log.Remove(0,4096); log.AppendLine(e.Data); }
            };
            Process.OutputDataReceived+=delegate(object s,DataReceivedEventArgs e) {
                string line=e.Data;
                if(line==null)return;
                if(line.StartsWith("frame=",StringComparison.Ordinal)){
                    if(int.TryParse(line.Substring(6),out encodedFrames) && encodedFrames>0)frame.Set();
                }else if(line.StartsWith("out_time_us=",StringComparison.Ordinal)){
                    long.TryParse(line.Substring(12),out outputMicros);
                }else if(line=="progress=end")complete=true;
            };
            StartUtc=CaptureAudio.UtcNow(); Process.Start(); Process.BeginErrorReadLine(); Process.BeginOutputReadLine();
        }
        internal void WaitReady(int attempts=150,CancellationToken token=default(CancellationToken)) {
            for(int i=0; i<attempts; i++) { token.ThrowIfCancellationRequested(); if(Exited) throw new IOException("视频设备启动失败。\n"+Error); if(frame.WaitOne(100))return; }
            throw new IOException("等待视频输入超时。请检查设备、摄像头权限或选择软件编码。\n"+Error);
        }
        internal void RequestStop() {
            if(Process!=null && !Exited)try { Process.StandardInput.WriteLine("q"); Process.StandardInput.Flush(); } catch(IOException) {}
        }
        internal void Finish() {
            if(Process==null)return;
            if(!Process.WaitForExit(10000)) { Process.Kill(); Process.WaitForExit(); throw new IOException("视频输入无响应。\n"+Error); }
            Process.WaitForExit();
            if(Process.ExitCode!=0) throw new IOException(Error);
        }
        public void Dispose() {
            if(Process!=null) { try { if(!Process.HasExited) { RequestStop(); if(!Process.WaitForExit(3000)) Process.Kill(); }
                Process.WaitForExit(); } catch(InvalidOperationException) {} Process.Dispose(); Process=null; } frame.Close();
        }
    }

    internal sealed class CaptureSegment : IDisposable {
        readonly CapturePlan plan;
        internal readonly string Folder;
        internal CaptureVideo Main, Camera;
        internal List<CaptureAudio> Audio=new List<CaptureAudio>();
        internal CaptureLiveAudio LiveAudio;
        internal string EncodedAudio;
        internal List<double> Markers=new List<double>();
        internal StreamWriter Trace;
        internal double Duration; internal string Method; internal string Title {get{return plan.Title;}}
        internal CaptureSegment(CapturePlan plan, string folder) { this.plan=plan; Folder=folder; Directory.CreateDirectory(folder); }
        CaptureVideo OpenVideo(string filename,string source,int attempts,bool allowSoftware,CancellationToken token) {
            bool main=filename.StartsWith("main.",StringComparison.Ordinal);
            var video=new CaptureVideo(Path.Combine(Folder,filename));
            try {video.Start(source,plan.Fps,plan.Encoder,main?plan.Codec:"H.264",main?plan.MaxHeight:0);video.WaitReady(attempts,token);return video;}
            catch(IOException){
                video.Dispose();
                if(!allowSoftware || !plan.AutoEncoder || plan.Encoder=="软件 H.264")throw;
            }
            catch {video.Dispose();throw;}
            video=new CaptureVideo(Path.Combine(Folder,filename));
            try{
                token.ThrowIfCancellationRequested();video.Start(source,plan.Fps,"软件 H.264",main?plan.Codec:"H.264",main?plan.MaxHeight:0);video.WaitReady(attempts,token);
                plan.Encoder="软件 H.264";return video;
            }catch{video.Dispose();throw;}
        }
        internal void Start(CancellationToken token=default(CancellationToken)) {
            if(plan.Codec=="ProRes")plan.Encoder="ProRes 422";
            if(plan.Encoder=="自动"){plan.AutoEncoder=true;
                plan.Encoder="软件 H.264";
                foreach(var pair in new[]{new[]{"NVIDIA","h264_nvenc"},new[]{"Intel","h264_qsv"},new[]{"AMD","h264_amf"}}){
                    try{CaptureTools.Run("ffmpeg","-v error -nostdin -f lavfi -i color=s=640x360 -frames:v 1 -c:v "+pair[1]+" -f null -",false,token,4500);
                        plan.Encoder=pair[0];break;}
                    catch(IOException){}
                }
            }
            if(plan.Microphone) Audio.Add(new CaptureAudio(Path.Combine(Folder,"mic.pcm"),plan.MicId,false));
            if(plan.SystemAudio) Audio.Add(new CaptureAudio(Path.Combine(Folder,"system.pcm"),null,true));
            foreach(var a in Audio){token.ThrowIfCancellationRequested();a.Start();}
            string cam="-thread_queue_size 32 -probesize 32 -analyzeduration 0 -f dshow -rtbufsize 96M -use_wallclock_as_timestamps 1 -i "+CaptureTools.Quote("video="+plan.Camera);
            if(!plan.CameraOnly && plan.Camera!=null) {
                Camera=OpenVideo("camera.mkv",cam,150,true,token);
            }
            Rectangle b=plan.Window==IntPtr.Zero?plan.Bounds:CaptureNative.ClientBounds(plan.Window);
            string desktop="-thread_queue_size 16 -probesize 32 -analyzeduration 0 -f gdigrab -framerate "+plan.Fps+" -draw_mouse "+(plan.Pointer?1:0)+" ";
            desktop+=plan.Window==IntPtr.Zero? "-offset_x "+b.X+" -offset_y "+b.Y+" -video_size "+b.Width+"x"+b.Height+" -i desktop":"-video_size "+b.Width+"x"+b.Height+" -i hwnd=0x"+plan.Window.ToInt64().ToString("X");
            
            string source=plan.CameraOnly || plan.Window!=IntPtr.Zero?null:CaptureDesktop.DuplicationSource(b,plan.Fps,plan.Pointer);
            string mainFile=Audio.Count>0?"main.mkv":plan.Codec=="ProRes"?"main.mov":"main.mp4";
            if(source!=null){
                try{Main=OpenVideo(mainFile,source,45,false,token);Method="DXGI";}catch(IOException){}
            }
            if(Main==null){
                Main=OpenVideo(mainFile,plan.CameraOnly?cam:desktop,150,true,token);Method=plan.CameraOnly?"DirectShow":"GDI";
            }
            if(Audio.Count>0)LiveAudio=CaptureLiveAudio.TryStart(Audio,Main.StartUtc,Folder);
            if(!plan.CameraOnly && plan.Trace)Trace=new StreamWriter(Path.Combine(Folder,"trace.csv"),false,new UTF8Encoding(false));
        }
        internal void Stop() {
            try{FinishCapture();}
            finally{if(LiveAudio!=null){LiveAudio.Dispose();LiveAudio=null;}}
        }
        void FinishCapture(){
            Main.RequestStop(); if(Camera!=null)Camera.RequestStop();
            foreach(var a in Audio)a.Stop();
            if(Trace!=null){Trace.Dispose();Trace=null;}
            Main.Finish(); if(Camera!=null)Camera.Finish();
            foreach(var a in Audio)if(a.Error!=null)throw new IOException(a.Error.Message);
            Duration=Main.RecordedDuration();
            if(LiveAudio!=null)EncodedAudio=LiveAudio.Complete(Duration);
        }
        internal void PrepareMain(string output,CancellationToken token) {
            if(EncodedAudio!=null){
                try{
                    CaptureTools.Run("ffmpeg","-v error -y -i "+CaptureTools.Quote(Main.File)+" -i "+CaptureTools.Quote(EncodedAudio)+" -map 0:v:0 -map 1:a:0 -c copy -t "+CaptureTools.Number(Duration)+" "+CaptureTools.Quote(output),false,token);
                    return;
                }catch(IOException){/* The original device PCM remains available for a full mix. */}
            }
            RenderRaw(output,true,token);
        }
        internal void RenderRaw(string output,bool video,CancellationToken token){
            string args=video?"-i "+CaptureTools.Quote(Main.File):"";
            var filters=new List<string>(); int index=0;
            foreach(var a in Audio) {
                index++;
                double offset=Main.StartUtc-a.StartUtc;
                args+=" -f "+a.Format+" -ar "+a.Rate+" -ac "+a.Channels+(offset>0?" -ss "+CaptureTools.Number(offset):"")+" -i "+CaptureTools.Quote(a.Path);
                filters.Add("["+(video?index:index-1)+":a]aresample=48000,aformat=channel_layouts=stereo,"+
                    (offset<0?"adelay="+Math.Round(-1000*offset).ToString(CaptureTools.Inv)+":all=1,":"")+"apad[a"+index+"]");
            }
            if(index>0) {
                string labels=String.Concat(Enumerable.Range(1,index).Select(i=>"[a"+i+"]"));
                filters.Add(labels+(index==1?"anull":"amix=inputs="+index+":normalize=0,alimiter=limit=0.95:latency=1")+"[mix]");
                args+=" -filter_complex "+CaptureTools.Quote(String.Join(";",filters))+(video?" -map 0:v:0":"")+" -map \"[mix]\" "+(video?"-c:a aac -b:a 192k":"-c:a alac")+" -t "+CaptureTools.Number(Duration);
            } else args+=" -map 0:v:0";
            CaptureTools.Run("ffmpeg","-v error -y "+args+" -c:v copy "+CaptureTools.Quote(output),false,token);
        }
        internal void PrepareCamera(string output,bool standalone,CancellationToken token) {
            double offset=Main.StartUtc-Camera.StartUtc;
            // A single MP4 can present a cut between keyframes via its edit list.
            // Joined segments cannot carry independent preroll, and missing frames need padding.
            if(standalone && offset>=0 && Camera.RecordedDuration()+0.001>=Duration+offset){
                try{
                    CaptureTools.Run("ffmpeg","-v error -y -ss "+CaptureTools.Number(offset)+" -i "+CaptureTools.Quote(Camera.File)+" -t "+CaptureTools.Number(Duration)+" -map 0:v:0 -c:v copy -use_editlist 1 "+CaptureTools.Quote(output),false,token);
                    return;
                }catch(IOException){}
            }
            string pad="tpad=stop_mode=clone:stop_duration="+CaptureTools.Number(Duration)+(offset<0?":start_mode=clone:start_duration="+CaptureTools.Number(-offset):"");
            CaptureTools.Run("ffmpeg","-v error -y "+(offset>0?"-ss "+CaptureTools.Number(offset)+" ":"")+"-i "+CaptureTools.Quote(Camera.File)+
                " -vf "+pad+" -t "+CaptureTools.Number(Duration)+" -an -c:v libx264 -preset veryfast -crf 21 -pix_fmt yuv420p "+CaptureTools.Quote(output),false,token);
        }
        public void Dispose() {
            if(LiveAudio!=null){LiveAudio.Dispose();LiveAudio=null;}
            if(Trace!=null)Trace.Dispose();
            if(Main!=null)Main.Dispose();
            if(Camera!=null)Camera.Dispose();
            foreach(var a in Audio)a.Dispose();
        }
    }

    internal static class CaptureExport {
        internal static string Export(string folder, List<CaptureSegment> segments,CancellationToken token=default(CancellationToken)) {
            if(segments==null || segments.Count==0)throw new IOException("没有可保存的录制片段。");
            var first=segments[0];
            string extension=first.Main.ProRes?".mov":".mp4";
            string final=Path.Combine(folder,(String.IsNullOrEmpty(first.Title)?"录制":first.Title)+extension);
            bool single=segments.Count==1;
            bool hasCamera=first.Camera!=null;
            if(segments.Any(s=>(s.Camera!=null)!=hasCamera))throw new IOException("摄像头轨道不完整，请检查各片段的素材。");
            bool hasAudio=first.Audio.Count>0;
            if(segments.Any(s=>(s.Audio.Count>0)!=hasAudio))throw new IOException("录制声音轨道不完整，请检查各片段的素材。");
            string staging=Path.Combine(folder,".dogsc-pending-"+Guid.NewGuid().ToString("N"));
            var auxiliary=new List<KeyValuePair<string,string>>();
            var published=new List<string>();
            Directory.CreateDirectory(staging);
            try {
                var parts=new List<string>(); var cameras=new List<string>();
                double elapsed=0;
                bool traces=segments.Any(s=>File.Exists(Path.Combine(s.Folder,"trace.csv")));
                string markerFile=Path.Combine(staging,"markers.txt");
                string traceFile=Path.Combine(staging,"cursor.csv");
                auxiliary.Add(new KeyValuePair<string,string>(markerFile,Path.ChangeExtension(final,".markers.txt")));
                if(traces)auxiliary.Add(new KeyValuePair<string,string>(traceFile,Path.ChangeExtension(final,".cursor.csv")));
                using(var markers=new StreamWriter(markerFile))
                using(var trace=traces?new StreamWriter(traceFile,false,new UTF8Encoding(false)):null){
                    if(trace!=null)trace.WriteLine("time,x,y,left");
                    foreach(var s in segments){
                        token.ThrowIfCancellationRequested();
                        string part=s.Main.File;
                        // Audio-free segments can be joined directly. A single closed MP4/MOV is already deliverable.
                        if(single && (hasAudio || !Path.GetExtension(part).Equals(extension,StringComparison.OrdinalIgnoreCase))){
                            part=Path.Combine(staging,"video"+extension);
                            s.PrepareMain(part,token);
                        }
                        parts.Add(part);
                        if(hasCamera){
                            string cam=single?Path.Combine(staging,"camera.mp4"):Path.Combine(s.Folder,"cam-part.mp4");
                            s.PrepareCamera(cam,single,token);cameras.Add(cam);
                        }
                        foreach(var t in s.Markers)markers.WriteLine(CaptureTools.Number(elapsed+Math.Max(0,Math.Min(s.Duration,t-s.Main.StartUtc))));
                        string path=Path.Combine(s.Folder,"trace.csv");
                        if(trace!=null && File.Exists(path)){
                            foreach(string line in File.ReadLines(path)){
                                int comma=line.IndexOf(',');double time;
                                if(comma<0 || !double.TryParse(line.Substring(0,comma),NumberStyles.Float,CaptureTools.Inv,out time))continue;
                                time-=s.Main.StartUtc;
                                if(time>=0 && time<=s.Duration)trace.WriteLine(CaptureTools.Number(elapsed+time)+line.Substring(comma));
                            }
                        }
                        elapsed+=s.Duration;
                    }
                }
                if(hasCamera){
                    string camera=single?cameras[0]:Join(staging,"camera",cameras,".mp4",token);
                    auxiliary.Add(new KeyValuePair<string,string>(camera,Path.ChangeExtension(final,".camera.mp4")));
                }
                string main=single?parts[0]:hasAudio?JoinWithAudio(staging,segments,parts,extension,token):Join(staging,"main",parts,extension,token);
                token.ThrowIfCancellationRequested();
                // A consumer can open the main video as soon as it appears. Publish it last without overwriting any files.
                foreach(var item in auxiliary){File.Move(item.Key,item.Value);published.Add(item.Value);}
                File.Move(main,final);
            }catch{
                foreach(string path in published)DeleteFile(path);
                throw;
            }finally{
                try{foreach(string file in Directory.EnumerateFiles(staging))DeleteFile(file);}
                catch(IOException){}catch(UnauthorizedAccessException){}
                DeleteEmpty(staging);
            }
            foreach(var s in segments){
                foreach(var name in new[]{"camera.mkv","main.mkv","main.mov","main.mp4","mic.pcm","system.pcm","trace.csv","part.mp4","part.mov","cam-part.mp4","live.m4a"})DeleteFile(Path.Combine(s.Folder,name));
                DeleteEmpty(s.Folder);
            }
            return final;
        }
        static void DeleteFile(string path){try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}}
        static void DeleteEmpty(string dir){try{Directory.Delete(dir);}catch(IOException){}catch(UnauthorizedAccessException){}}
        static string ConcatInput(string staging,string name,List<string> files){
            // Generated directory and file names are ASCII. The list is interpreted relative to its own directory.
            string list=Path.Combine(staging,name+".list");
            File.WriteAllLines(list,files.Select(f=>"file '../"+Path.GetFileName(Path.GetDirectoryName(f))+"/"+Path.GetFileName(f)+"'"),new UTF8Encoding(false));
            return "-f concat -safe 0 -protocol_whitelist file -i "+CaptureTools.Quote(list);
        }
        static string Join(string staging,string name,List<string> files,string extension,CancellationToken token){
            string output=Path.Combine(staging,name+extension);
            CaptureTools.Run("ffmpeg","-v error -y "+ConcatInput(staging,name,files)+" -map 0 -c copy "+CaptureTools.Quote(output),false,token);
            return output;
        }
        sealed class AudioPart {
            internal string File;
            internal long Samples;
        }
        static string JoinWithAudio(string staging,List<CaptureSegment> segments,List<string> videos,string extension,CancellationToken token){
            string video=ConcatInput(staging,"video",videos),output=Path.Combine(staging,"main"+extension);
            bool useLive=segments.Any(s=>s.EncodedAudio!=null);
            for(;;){
                var parts=new List<AudioPart>();
                foreach(var seg in segments){
                    string audio=useLive?seg.EncodedAudio:null;
                    if(audio==null){
                        audio=Path.Combine(staging,"segment-"+parts.Count+".m4a");
                        seg.RenderRaw(audio,false,token);
                    }
                    parts.Add(new AudioPart{File=audio,Samples=(long)Math.Round(seg.Duration*48000)});
                }
                try{
                    // The MP4 edit list removes priming from each independent AAC stream.
                    // Decode each separately, cut at an exact sample, and encode the joined audio once.
                    // Bounded groups keep long pause/resume sessions within Windows command-line limits.
                    int group=0;
                    while(parts.Count>16){
                        var next=new List<AudioPart>();
                        for(int i=0;i<parts.Count;i+=16){
                            var batch=parts.GetRange(i,Math.Min(16,parts.Count-i));
                            string chunk=Path.Combine(staging,"group-"+(group++)+".m4a");
                            StitchAudio(batch,null,chunk,token);
                            next.Add(new AudioPart{File=chunk,Samples=batch.Sum(p=>p.Samples)});
                        }
                        parts=next;
                    }
                    StitchAudio(parts,video,output,token);
                    return output;
                }catch(IOException){if(!useLive)throw;useLive=false;}
            }
        }
        static void StitchAudio(List<AudioPart> parts,string video,string output,CancellationToken token){
            var args=new StringBuilder(video??"");var filters=new List<string>();
            var labels=new StringBuilder();
            for(int i=0;i<parts.Count;i++){
                args.Append(" -i ").Append(CaptureTools.Quote(parts[i].File));
                string label="[s"+i+"]";labels.Append(label);
                filters.Add("["+(i+(video==null?0:1))+":a]aresample=48000,apad,atrim=end_sample="+parts[i].Samples+",asetpts=PTS-STARTPTS"+label);
            }
            filters.Add(labels+"concat=n="+parts.Count+":v=0:a=1[out]");
            string maps=video==null?" -map \"[out]\" -c:a alac":" -map 0:v:0 -map \"[out]\" -c:v copy -c:a aac -b:a 192k";
            CaptureTools.Run("ffmpeg","-v error -y "+args+" -filter_complex "+CaptureTools.Quote(String.Join(";",filters))+maps+" "+CaptureTools.Quote(output),false,token);
        }
    }
}
