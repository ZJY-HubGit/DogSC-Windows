using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;

namespace DogSC
{
    internal sealed class EditorMedia
    {
        public double Duration;
        public int Width, Height;
        public bool HasAudio, Rotated;
        public string Codec, PixelFormat, FrameRate, AverageRate, PixelAspect;
    }

    internal static class EditorRender
    {
        public static string Number(double number) { return number.ToString("0.########", CultureInfo.InvariantCulture); }

        // Arguments are passed to CreateProcess directly. Escape embedded quotes and trailing backslashes.
        public static string Quote(string s)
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

        internal static string Tool(string name)
        {
            string bundled = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name + ".exe");
            return File.Exists(bundled) ? bundled : name + ".exe";
        }

        static string Run(string name, string args, string working, Action tick)
        {
            var settings = new ProcessStartInfo(Tool(name), args) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, WorkingDirectory = working, StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8 };
            using (Process p = Process.Start(settings))
            {
                Task<string> errors = p.StandardError.ReadToEndAsync();
                Task<string> stdout = p.StandardOutput.ReadToEndAsync();
                try
                {
                    while (!p.WaitForExit(200)) if (tick != null) tick();
                    if (tick != null) tick();
                    if (p.ExitCode != 0) throw new InvalidOperationException(name + "：" + errors.Result.Trim());
                    return stdout.Result;
                }
                catch
                {
                    try { if (!p.HasExited) { p.Kill(); p.WaitForExit(); } } catch (InvalidOperationException) {}
                    throw;
                }
            }
        }

        sealed class ProbeEntry
        {
            internal long Length, LastUse;
            internal DateTime Written;
            internal Lazy<EditorMedia> Media;
        }
        static readonly Dictionary<string,ProbeEntry> probes=new Dictionary<string,ProbeEntry>(StringComparer.OrdinalIgnoreCase);
        static long lastProbeUse;

        public static EditorMedia Probe(string file)
        {
            var source=new FileInfo(file);
            if(!source.Exists)throw new FileNotFoundException("找不到素材",file);
            string path=source.FullName;
            ProbeEntry entry;
            lock(probes){
                if(!probes.TryGetValue(path,out entry) || entry.Length!=source.Length || entry.Written!=source.LastWriteTimeUtc){
                    if(entry==null && probes.Count>=128)probes.Remove(probes.OrderBy(p=>p.Value.LastUse).First().Key);
                    entry=new ProbeEntry{Length=source.Length,Written=source.LastWriteTimeUtc,Media=new Lazy<EditorMedia>(()=>ReadMedia(path))};
                    probes[path]=entry;
                }
                entry.LastUse=++lastProbeUse;
            }
            try{return entry.Media.Value;}
            catch{
                lock(probes){
                    ProbeEntry cached;
                    if(probes.TryGetValue(path,out cached) && cached==entry)probes.Remove(path);
                }
                throw;
            }
        }

        static EditorMedia ReadMedia(string file)
        {
            string xml = Run("ffprobe", "-v error -show_entries stream=codec_name,codec_type,width,height,duration,pix_fmt,r_frame_rate,avg_frame_rate,sample_aspect_ratio:stream_side_data=rotation:format=duration -of xml -i " + Quote(file), Path.GetTempPath(), null);
            var document = new XmlDocument { XmlResolver = null };
            document.LoadXml(xml);
            var video = (XmlElement)document.SelectSingleNode("//stream[@codec_type='video']");
            if (video == null) throw new InvalidDataException("主轨需要视频文件。音频可在「画面与叠加」中加入。");
            var result = new EditorMedia {
                Width = Int32.Parse(video.GetAttribute("width"), CultureInfo.InvariantCulture),
                Height = Int32.Parse(video.GetAttribute("height"), CultureInfo.InvariantCulture),
                HasAudio = document.SelectSingleNode("//stream[@codec_type='audio']") != null,
                Codec=video.GetAttribute("codec_name"), PixelFormat=video.GetAttribute("pix_fmt"),
                FrameRate=video.GetAttribute("r_frame_rate"), AverageRate=video.GetAttribute("avg_frame_rate"),PixelAspect=video.GetAttribute("sample_aspect_ratio")
            };
            var rotation = (XmlElement)video.SelectSingleNode(".//side_data[@rotation]");
            int degrees;
            if (rotation != null && Int32.TryParse(rotation.GetAttribute("rotation"), out degrees) && degrees%360 != 0)
            {
                result.Rotated=true;if(Math.Abs(degrees%180)==90){int w = result.Width; result.Width = result.Height; result.Height = w;}
            }
            var format = (XmlElement)document.SelectSingleNode("//format");
            if (!Double.TryParse(video.GetAttribute("duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out result.Duration) && format != null)
                Double.TryParse(format.GetAttribute("duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out result.Duration);
            if (!(result.Duration > 0)) throw new InvalidDataException("无法读取视频时长：" + file);
            return result;
        }

        static int Even(double n) {return Math.Max(2,(int)Math.Round(n/2)*2);}
        internal static void Dimensions(EditorProject p,EditorMedia info,out int w,out int h)
        {
            var c=p.Clips[0];double sw=Math.Max(2,info.Width*(1-(c.CropLeft+c.CropRight)/100)),sh=Math.Max(2,info.Height*(1-(c.CropTop+c.CropBottom)/100));
            double ratio=p.CanvasAspect>0?p.CanvasAspect:sw/sh;
            double height=p.Height==0?Math.Min(sh,sw/ratio):Math.Min(p.Height*(ratio>=1?1:1/ratio),p.Height*(16/9.0)/(ratio>=1?ratio:1));
            if(p.VideoCodec=="h264") height=Math.Min(height,4096/Math.Max(1,ratio));
            w=Even(height*ratio);h=Even(height);
        }
        static bool ReuseVideo(EditorProject p,EditorMedia info,int w,int h)
        {
            EditorClip c=p.Clips[0];
            return p.Clips.Count==1 && p.Quality!="compact" && c.Speed==1 && c.Start==0 && Math.Abs(c.End-info.Duration)<.00051 &&
                c.CropLeft+c.CropRight+c.CropTop+c.CropBottom==0 && !p.Effects.ClickFeedback && !p.Effects.FollowCursor &&
                p.Effects.PointerShape==CursorShape.原始录像 && p.VideoCodec==info.Codec && !info.Rotated && w==info.Width && h==info.Height &&
                info.PixelFormat=="yuv420p" && (info.PixelAspect=="" || info.PixelAspect=="1:1") &&
                info.FrameRate==p.Fps+"/1" && info.AverageRate==p.Fps+"/1";
        }

        public static void CreatePlaybackProxy(string file,string output,Action tick)
        {
            var info=Probe(file);
            string video=info.Codec=="h264" && info.PixelFormat=="yuv420p"?" -c:v copy":
                " -vf "+Quote("scale=w='min(1280,iw)':h='min(720,ih)':force_original_aspect_ratio=decrease:force_divisible_by=2,setsar=1")+
                " -c:v libx264 -preset ultrafast -crf 22 -pix_fmt yuv420p";
            Run("ffmpeg","-nostdin -v error -i "+Quote(file)+" -map 0:v:0 -map 0:a:0? "+video+" -c:a aac -ac 2 -movflags +faststart "+Quote(output),Path.GetTempPath(),tick);
        }

        static string Tempo(double speed)
        {
            var parts = new List<string>();
            while (speed > 2) { parts.Add("atempo=2"); speed /= 2; }
            while (speed < .5) { parts.Add("atempo=0.5"); speed *= 2; }
            parts.Add("atempo=" + Number(speed));
            return String.Join(",", parts);
        }

        static bool IsDifferentVolume(IOException e){int code=e.HResult&0xffff;return code==17||code==650;}
        static void Publish(string source,string destination){
            bool replace=File.Exists(destination);
            try{if(replace)File.Replace(source,destination,null);else File.Move(source,destination);return;}
            catch(IOException e){if(!IsDifferentVolume(e))throw;}
            // Windows container and redirected folders can expose child directories as separate volumes.
            if(replace){
                string stage=Path.Combine(Path.GetDirectoryName(destination),".dogsc-save-"+Guid.NewGuid().ToString("N")+".tmp");
                try{File.Copy(source,stage,false);File.Replace(stage,destination,null);}
                finally{if(File.Exists(stage))File.Delete(stage);}
                return;
            }
            bool created=false;
            try{
                using(var input=File.OpenRead(source))
                using(var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    created=true;input.CopyTo(output);output.Flush(true);
                }
            }catch{if(created)File.Delete(destination);throw;}
        }

        public static void Export(EditorProject project, string destination, Action<string> progress)
        {
            project.Validate(true);
            destination = Path.GetFullPath(destination);
            foreach (string source in project.Clips.Select(c => c.File).Concat(project.Effects.Layers.Select(l => l.File)).Concat(new[] { project.Effects.BackgroundFile, project.Effects.SubtitleFile, project.Location }))
                if (!String.IsNullOrEmpty(source) && String.Equals(Path.GetFullPath(source), destination, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请使用不同的导出文件名，避免覆盖原素材。");
            string parent = Path.GetDirectoryName(destination);
            string temporary = Path.Combine(parent, ".dogsc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            try
            {
                bool audioOnly = String.Equals(Path.GetExtension(destination), ".m4a", StringComparison.OrdinalIgnoreCase);
                var media = new Dictionary<string,EditorMedia>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in project.Clips.Select(c => c.File).Distinct(StringComparer.OrdinalIgnoreCase)) {
                    progress("读取素材：" + Path.GetFileName(path));
                    media.Add(path, Probe(path));
                }
                var first = media[project.Clips[0].File];
                int width,height;Dimensions(project,first,out width,out height);
                bool reuse=!audioOnly && ReuseVideo(project,first,width,height);
                string encoder=project.VideoCodec=="hevc"?"libx265":"libx264";
                string tag=project.VideoCodec=="hevc"?" -tag:v hvc1":"";
                int quality=project.Quality=="maximum"?14:project.Quality=="compact"?24:18;
                var list = new List<string>();
                double cursor = 0;
                for (int i = 0; i < project.Clips.Count; ++i)
                {
                    EditorClip clip = project.Clips[i];
                    EditorMedia info = media[clip.File];
                    if (clip.End > info.Duration + .12) throw new InvalidDataException("片段超出了视频时长：" + Path.GetFileName(clip.File));
                    long startFrame = (long)Math.Round(cursor * project.Fps);
                    cursor += clip.Duration;
                    long count = (long)Math.Round(cursor * project.Fps) - startFrame;
                    if (count < 1) continue;
                    string duration = Number(count / (double)project.Fps);
                    string clipName = "clip" + i.ToString("D6") + ".mkv";
                    string crop = (clip.CropTop + clip.CropBottom + clip.CropLeft + clip.CropRight == 0) ? "" :
                        ",crop=iw*" + Number(1 - (clip.CropLeft + clip.CropRight) / 100) + ":ih*" + Number(1 - (clip.CropTop + clip.CropBottom) / 100) +
                        ":iw*" + Number(clip.CropLeft/100) + ":ih*" + Number(clip.CropTop/100);
                    string vf = "setpts=(PTS-STARTPTS)/" + Number(clip.Speed) + ",fps=" + project.Fps + crop + ",scale=" + width + ":" + height +
                        ":force_original_aspect_ratio=decrease:force_divisible_by=2,pad=" + width + ":" + height + ":(ow-iw)/2:(oh-ih)/2,setsar=1,tpad=stop_mode=clone:stop_duration=" + Number(Math.Max(.15,1 / clip.Speed));
                    string motion = audioOnly ? "" : CursorMotion.Filter(clip.File, clip.Start, clip.Speed, width, height, project.Fps, project.Effects.FollowCursor, project.Effects.ClickFeedback, temporary, clip.End, info.Width, info.Height, clip, project.Effects);
                    if (!String.IsNullOrEmpty(motion)) vf += "," + motion;
                    string af = "aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,asetpts=PTS-STARTPTS," + Tempo(clip.Speed) +
                        ",volume=" + Number(clip.Volume) + ",apad";
                    string video = audioOnly ? " -vn" : reuse ? " -map 0:v:0 -c:v copy" : " -map 0:v:0 -vf " + Quote(vf) + " -c:v "+encoder+" -threads 0 -preset veryfast -crf "+quality+" -pix_fmt yuv420p";
                    string args = "-nostdin -v error -ss " + Number(clip.Start) + " -t " + Number(clip.End - clip.Start) + " -i " + Quote(clip.File) +
                        (info.HasAudio ? "" : " -f lavfi -i anullsrc=r=48000:cl=stereo") + video + " -map " + (info.HasAudio ? "0:a:0" : "1:a:0") +
                        " -af " + Quote(af) + " -t " + duration + " -c:a pcm_s16le " + clipName;
                    string message = "渲染片段 " + (i + 1) + " / " + project.Clips.Count;
                    progress(message);
                    Run("ffmpeg", args, temporary, delegate { progress(message); });
                    list.Add("file '" + clipName + "'");
                    list.Add("duration " + duration);
                }
                if (list.Count == 0) throw new InvalidOperationException("时间线短于一帧。");
                File.WriteAllLines(Path.Combine(temporary, "timeline.txt"), list, new UTF8Encoding(false));
                bool effects = audioOnly ? project.Effects.Layers.Any(l => (l.Type == "Audio" || l.Type == "Video" || l.Type == "Motion") && l.Volume > 0) : EffectsRender.Enabled(project.Effects);
                string rendered = audioOnly ? (effects ? "timeline.mka" : "audio.m4a") : "timeline.mp4";
                string muxAudio = audioOnly && effects ? " -c:a copy " : " -c:a aac -b:a 192k -movflags +faststart ";
                Run("ffmpeg", "-nostdin -v error -f concat -safe 1 -i timeline.txt " + (audioOnly ? "-vn" : "-c:v copy"+tag) + muxAudio +
                    rendered, temporary, delegate { progress("合并时间线"); });
                if (effects)
                {
                    string composition = audioOnly ? "composition.m4a" : "composition.mp4";
                    EffectsRender.Apply(Path.Combine(temporary, rendered), Path.Combine(temporary, composition), project.Effects, temporary, progress,encoder,quality);
                    rendered = composition;
                }
                progress("保存文件");
                Publish(Path.Combine(temporary, rendered),destination);
            }
            finally { try { Directory.Delete(temporary, true); } catch (IOException) {} catch (UnauthorizedAccessException) {} }
        }
    }
}
