using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace DogSC
{
    public static class EffectsRender
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string N(double n) { return n.ToString("0.########", Inv); }
        static int Even(double n) { return Math.Max(2, (int)Math.Round(n / 2.0) * 2); }
        static bool Finite(double n) { return !Double.IsNaN(n) && !Double.IsInfinity(n); }
        static void Range(double value, double min, double max, string name)
        {
            if (!Finite(value) || value < min || value > max)
                throw new ArgumentException(name + "应在 " + N(min) + " 至 " + N(max) + " 之间。");
        }
        static bool Generated(EffectLayer l) {return l.Type=="Audio" && String.IsNullOrEmpty(l.File) && !String.IsNullOrWhiteSpace(l.Notes);}
        static void Require(string file)
        {
            if (!File.Exists(file)) throw new FileNotFoundException("找不到素材：" + file);
        }
        public static bool Enabled(EffectsSettings s)
        {
            return s != null && (s.Padding != 0 || s.Radius != 0 || s.Border != 0 || s.Shadow || s.Intro != 0 || s.Opening!=null&&s.Opening.Enabled || s.Tilt != 0 || !String.IsNullOrEmpty(s.Mockup) ||
                s.Layers.Count > 0 || s.Moves.Count > 0 || s.SceneKeys.Count > 0 || !String.IsNullOrWhiteSpace(s.SubtitleText) || !String.IsNullOrEmpty(s.SubtitleFile));
        }
        public static void Validate(EffectsSettings s)
        {
            SceneMotion.Validate(s);
            if(s.Opening!=null)s.Opening.Normalize();
            Range(s.Padding, 0, 45, "留白"); Range(s.Radius, 0, 8192, "画面圆角"); Range(s.Border, 0, 512, "边框"); Range(s.Tilt,-30,30,"水平透视");
            Range(s.Intro,0,600,"开场时长"); ColorTranslator.FromHtml(s.Background);
            if (!String.IsNullOrWhiteSpace(s.BackgroundFile)) Require(s.BackgroundFile);
            foreach (var l in s.Layers)
            {
                if(l.BuiltinDesign && l.Type=="Motion") l.File=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"motion-runtime","design.html");
                if (l.Type != "Blur" && l.Type != "Spot" && !Generated(l)) Require(l.File);
                Range(l.Width,1,400,"轨道宽度"); Range(l.Height,1,100,"轨道高度");
                Range(l.X,-100,200,"轨道水平位置"); Range(l.Y,-100,200,"轨道垂直位置");
                Range(l.Rate,0.125,100,"速度"); Range(l.Volume,0,4,"音量"); Range(l.Radius,0,8192,"蒙版圆角");
                Range(l.CameraSmoothing,0,1,"摄像头磨皮");Range(l.CameraWhitening,0,1,"摄像头美白");
                Range(l.Fade,0,600,"淡入时间"); Range(l.Start,0,864000,"开始位置"); Range(l.SourceStart,0,864000,"素材入点"); Range(l.Duration,0,864000,"持续时间");
            }
            foreach (var m in s.Moves)
            {
                Range(m.Start,0,864000,"运镜开始"); Range(m.Duration,0.001,864000,"运镜持续时间");
                Range(m.Zoom,1,8,"运镜倍率"); Range(m.X,0,100,"焦点 X"); Range(m.Y,0,100,"焦点 Y"); Range(m.Ease,0,600,"运镜缓动"); Range(m.ExitEase,-1,600,"退出时长");
            }
            if (String.IsNullOrWhiteSpace(s.SubtitleText) && !String.IsNullOrWhiteSpace(s.SubtitleFile)) Require(s.SubtitleFile);
            ValidateCaptions(SubtitleSource(s));
        }
        static string SubtitleSource(EffectsSettings s)
        {
            return !String.IsNullOrWhiteSpace(s.SubtitleText) ? s.SubtitleText : String.IsNullOrWhiteSpace(s.SubtitleFile) ? "" : File.ReadAllText(s.SubtitleFile);
        }

        sealed class Cue { public double Start, End; public string Text; }
        static double ParseTime(string text)
        {
            var t=text.Replace(",",".").Split(':');
            return int.Parse(t[0],Inv)*3600 + int.Parse(t[1],Inv)*60 + double.Parse(t[2],Inv);
        }
        static List<Cue> ParseCaptions(string text)
        {
            var list=new List<Cue>(); if(String.IsNullOrWhiteSpace(text)) return list;
            string[] blocks=Regex.Split(text.Trim().Replace("\r\n","\n").Replace("\r","\n"),@"\n[ \t]*\n+");
            foreach(string block in blocks)
            {
                var m=Regex.Match(block,@"^(?:\d+\s*\n)?\s*(\d+:[0-5]\d:[0-5]\d[.,]\d{1,3})\s*-->\s*(\d+:[0-5]\d:[0-5]\d[.,]\d{1,3})[^\n]*\n([\s\S]+)$");
                if(!m.Success) throw new FormatException("第 "+(list.Count+1)+" 条字幕的时间格式有误，应为 00:00:01,000 --> 00:00:03,000。");
                var c = new Cue {Start=ParseTime(m.Groups[1].Value),End=ParseTime(m.Groups[2].Value),Text=m.Groups[3].Value};
                if(c.End<=c.Start) throw new FormatException("字幕结束时间必须晚于开始时间。");
                list.Add(c);
            }
            return list;
        }
        public static string SrtTime(double t)
        {
            var elapsed=TimeSpan.FromSeconds(Math.Max(0,t));
            return String.Format(Inv,"{0:00}:{1:00}:{2:00},{3:000}",(long)elapsed.TotalHours,elapsed.Minutes,elapsed.Seconds,elapsed.Milliseconds);
        }
        public static int SubtitleCount(string text) { try { return ParseCaptions(text).Count; } catch(FormatException) {return 0;} }
        public static double LastSubtitleEnd(string text) { double last=0; try {foreach(var c in ParseCaptions(text)) last=Math.Max(last,c.End);} catch(FormatException) {} return last; }
        public static void ValidateCaptions(string text) { ParseCaptions(text); }
        static string AssTime(double time)
        {
            int cs=(int)Math.Round(time*100);
            return String.Format(Inv,"{0}:{1:00}:{2:00}.{3:00}",cs/360000,cs/6000%60,cs/100%60,cs%100);
        }
        static void WriteAss(string dir,EffectsSettings s,int width,int height,double fps)
        {
            var ass = new StringBuilder();
            ass.AppendLine("[Script Info]\nScriptType: v4.00+\nScaledBorderAndShadow: yes\nWrapStyle: 0");
            ass.AppendLine("PlayResX: "+width+"\nPlayResY: "+height);
            ass.AppendLine("[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding");
            string font = Regex.Replace(s.SubtitleFont ?? "", @"[,\r\n]", " ");
            if(String.IsNullOrWhiteSpace(font)) font="Microsoft YaHei";
            ass.AppendLine("Style: Main,"+font+","+N(Math.Max(8, Math.Min(72,s.SubtitleSize))*height/288.0)+",&H00FFFFFF,&H00FFFFFF,&H00131313,&H80000000,-1,0,0,0,100,100,0,0,1,"+N(Math.Max(1,height/430.0))+",1,"+(s.SubtitleTop?"8":"2")+","+width/20+","+width/20+","+height/20+",1");
            ass.AppendLine("[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");
            foreach(var c in ParseCaptions(SubtitleSource(s)))
            {
                if(s.SubtitleStyle!=null){new CaptionLayout(s.SubtitleStyle,c.Text,width,height,s.SubtitleTop).AppendAss(ass,c.Start,c.End,fps);continue;}
                string literal=c.Text.Replace("\\","\\\u200b").Replace("{","｛").Replace("}","｝").Replace("\n","\\N");
                ass.AppendLine("Dialogue: 0,"+AssTime(c.Start)+","+AssTime(c.End)+",Main,,0,0,0,,"+(s.SubtitleFade?"{\\fad(145,130)}":"")+literal);
            }
            File.WriteAllText(Path.Combine(dir,"caption.ass"),ass.ToString(),new UTF8Encoding(true));
        }

        static string Tool(string name)
        {
            foreach(string sub in new[]{"","tools","bin"})
            {
                string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,sub,name+".exe");
                if(File.Exists(path)) return path;
            }
            return name+".exe";
        }
        static string Quote(string token)
        {
            if(token.Contains("\"")) throw new ArgumentException("无效的文件路径");
            return "\"" + token + "\"";
        }
        static string Run(string tool,List<string> args,string dir,Action<string> progress)
        {
            var cmd = new List<string>(); foreach(var a in args) cmd.Add(Quote(a));
            var si = new ProcessStartInfo(Tool(tool),String.Join(" ",cmd.ToArray())) { UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=dir, RedirectStandardError=true, RedirectStandardOutput=true, StandardErrorEncoding=Encoding.UTF8, StandardOutputEncoding=Encoding.UTF8 };
            using(var p=new Process {StartInfo=si})
            {
                var errors=new StringBuilder(); var output=new StringBuilder(); string status="画面合成中";
                p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { if(e.Data!=null) lock(errors) { if(errors.Length>12000) errors.Remove(0,6000); errors.AppendLine(e.Data); } };
                p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                    if(e.Data==null) return;
                    lock(output) {
                        if(tool=="ffprobe") output.AppendLine(e.Data);
                        else if(e.Data.StartsWith("out_time=")) status="画面合成  "+e.Data.Substring(9);
                    }
                };
                p.Start();
                try
                {
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    while(!p.WaitForExit(300)) if(progress!=null) {string current; lock(output) current=status; progress(current);}
                    p.WaitForExit();
                }
                catch { if(!p.HasExited) {p.Kill(); p.WaitForExit();} throw; }
                if(p.ExitCode!=0) throw new InvalidOperationException(tool+" 执行失败。\n"+errors.ToString().Trim());
                return output.ToString();
            }
        }
        sealed class MediaInfo
        {
            public int Width, Height; public bool Audio; public double Duration, VideoDuration, Fps;
            public string Rate="30";
        }
        static MediaInfo Probe(string file,string dir)
        {
            var result=new MediaInfo(); var doc=new XmlDocument();
            doc.LoadXml(Run("ffprobe",new List<string>{"-v","error","-show_entries","format=duration:stream=width,height,codec_type,avg_frame_rate,duration","-of","xml",file},dir,null));
            foreach(XmlElement st in doc.SelectNodes("//stream"))
            {
                if(st.GetAttribute("codec_type")=="audio") result.Audio=true;
                if(st.GetAttribute("codec_type")!="video" || result.Width!=0) continue;
                int.TryParse(st.GetAttribute("width"),out result.Width); int.TryParse(st.GetAttribute("height"), out result.Height);
                double.TryParse(st.GetAttribute("duration"),NumberStyles.Float,Inv,out result.VideoDuration);
                string rate=st.GetAttribute("avg_frame_rate"); var parts=rate.Split('/'); double top,bottom;
                if(parts.Length==2 && double.TryParse(parts[0],out top) && double.TryParse(parts[1],out bottom) && bottom>0 && top>0 && top/bottom<=240)
                {result.Rate=rate; result.Fps=top/bottom;}
            }
            var format=(XmlElement)doc.SelectSingleNode("//format");
            if(format!=null) double.TryParse(format.GetAttribute("duration"), NumberStyles.Float, Inv,out result.Duration);
            if(result.Fps==0) result.Fps=30;
            return result;
        }

        static GraphicsPath Rounded(float x,float y,float w,float h,float r)
        {
            var path=new GraphicsPath(); float d=Math.Min(Math.Min(w,h),2*r);
            if(d<=1) path.AddRectangle(new RectangleF(x,y,w,h));
            else
            {
                path.AddArc(x,y,d,d,180,90); path.AddArc(x+w-d,y,d,d,270,90);
                path.AddArc(x+w-d,y+h-d,d,d,0,90); path.AddArc(x,y+h-d,d,d,90,90); path.CloseFigure();
            }
            return path;
        }
        static void Mask(string path,int w,int h,int radius)
        {
            using(var bmp=new Bitmap(w,h,PixelFormat.Format24bppRgb))
            using(var g=Graphics.FromImage(bmp))
            using(var shape=Rounded(0,0,w,h,radius))
            {
                g.Clear(Color.Black); g.SmoothingMode=SmoothingMode.AntiAlias; g.FillPath(Brushes.White,shape); bmp.Save(path,ImageFormat.Png);
            }
        }
        static void Canvas(string path,int w,int h,int cw,int ch,EffectsSettings s,bool chrome=false,bool backgroundOnly=false)
        {
            int x=(w-cw)/2, y=(h-ch)/2;
            using(var bmp=new Bitmap(w,h,chrome?PixelFormat.Format32bppArgb:PixelFormat.Format24bppRgb))
            using(var g=Graphics.FromImage(bmp))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias; g.Clear(chrome?Color.Transparent:ColorTranslator.FromHtml(s.Background));
                if(!chrome)EffectsArtwork.Pattern(g,w,h,s.PatternId,s.PatternScale,s.PatternOpacity,0,false);
                if(!chrome && !String.IsNullOrEmpty(s.BackgroundFile)) using(var im=Image.FromFile(s.BackgroundFile))
                {
                    double k=Math.Max(w/(double)im.Width,h/(double)im.Height);
                    var rect=new RectangleF((float)((w-im.Width*k)/2),(float)((h-im.Height*k)/2),(float)(im.Width*k),(float)(im.Height*k));
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic; g.DrawImage(im,rect);
                }
                if(!backgroundOnly && s.Shadow)
                {
                    int spread=Math.Max(4,h/28);
                    for(int i=spread;i>0;i--) using(var b=new SolidBrush(Color.FromArgb(Math.Min(60,225/spread),Color.Black)))
                    using(var shape=Rounded(x-i,y-i+h/70,cw+2*i,ch+2*i,s.Radius+i)) g.FillPath(b,shape);
                }
                if(!backgroundOnly && s.Border>0) using(var shape=Rounded(x-s.Border,y-s.Border,cw+2*s.Border,ch+2*s.Border,s.Radius+s.Border))
                    g.FillPath(Brushes.DimGray,shape);
                if(!backgroundOnly)EffectsArtwork.Chrome(g,w,h,cw,ch,s);
                bmp.Save(path,ImageFormat.Png);
            }
        }
        internal sealed class Graph
        {
            public List<string> Args=new List<string> {"-hide_banner","-loglevel","error","-y","-filter_complex_threads","2"};
            public List<string> Nodes=new List<string>(); public int InputCount;
            public string AddInput(string file,bool still,string rate)
            {
                if(still) Args.AddRange(new[]{"-framerate",rate});
                Args.AddRange(new[]{"-i",file}); return (InputCount++).ToString(Inv);
            }
            public string Node(string body) { string id="f"+Nodes.Count; Nodes.Add(body+"["+id+"]"); return "["+id+"]"; }
            public string Masked(string dir,string video,int w,int h,int radius,string rate)
            {
                if(radius<=0) return video;
                string path=Path.Combine(dir,"mask"+InputCount+".png"); Mask(path,w,h,radius);
                var mask=Node("["+AddInput(path,true,rate)+":v]format=gray");
                string pixels="pixels"+Nodes.Count, original="original"+Nodes.Count;
                Nodes.Add(video+"split["+pixels+"]["+original+"]");
                var alpha=Node("["+original+"]alphaextract");
                var clipped=Node(alpha+mask+"blend=all_mode=multiply");
                return Node("["+pixels+"]"+clipped+"alphamerge");
            }
        }
        static string Taper(EffectMove m)
        {
            double release=m.ExitEase<0?m.Ease:m.ExitEase; if(m.Ease<=0 && release<=0) return "between(it,"+N(m.Start)+","+N(m.Start+m.Duration)+")";
            string e=N(Math.Max(.000001,Math.Min(m.Ease,m.Duration/2))),outEase=N(Math.Max(.000001,Math.Min(release,m.Duration/2))); string a="clip(min((it-"+N(m.Start)+")/"+e+",("+N(m.Start+m.Duration)+"-it)/"+outEase+"),0,1)";
            return "(0.5-0.5*cos(PI*"+a+"))";
        }
        static string Motion(Graph g,string v,EffectsSettings s,MediaInfo info)
        {
            if(s.Moves.Count>0)
            {
                string z="1", x="0.5", y="0.5";
                for(int i=s.Moves.Count-1;i>=0;i--)
                {
                    var m=s.Moves[i]; string active="between(it,"+N(m.Start)+","+N(m.Start+m.Duration)+")";
                    z="if("+active+",1+"+N(m.Zoom-1)+"*"+Taper(m)+","+z+")";
                    x="if("+active+","+N(m.X/100)+","+x+")"; y="if("+active+","+N(m.Y/100)+","+y+")";
                }
                v=g.Node(v+"zoompan=z='"+z+"':x='clip(iw*("+x+")-iw/zoom/2,0,iw-iw/zoom)':y='clip(ih*("+y+")-ih/zoom/2,0,ih-ih/zoom)':d=1:s="+info.Width+"x"+info.Height+":fps="+info.Rate);
            }
            return v;
        }
        static string Frame(Graph g,string dir,string v,MediaInfo info,EffectsSettings s)
        {
            int w=info.Width,h=info.Height;
            bool animated=s.SceneKeys.Exists(k=>k.Track==SceneTrack.屏幕)||OpeningSequence.Track(s,"屏幕")!=null;
            if(String.IsNullOrEmpty(s.Mockup) && !animated && s.Padding==0 && s.Radius==0 && !s.Shadow && s.Border==0 && s.Tilt==0) return v;
            int pad=(int)Math.Round(Math.Min(w,h)*s.Padding/100),cw=Even(w-2*pad),ch=Even(h*(double)cw/w);
            if(ch>h-2*pad) {ch=Even(h-2*pad); cw=Even(w*(double)ch/h);}
            bool moving=EffectsArtwork.Dynamic(s.PatternId) && String.IsNullOrEmpty(s.BackgroundFile);
            bool videoBackground=LoopingWallpaper.IsVideo(s.BackgroundFile);
            string bg;
            if(videoBackground){
                g.Args.AddRange(new[]{"-stream_loop","-1"});
                bg=g.Node("["+g.AddInput(s.BackgroundFile,false,info.Rate)+":v]setpts=PTS-STARTPTS,fps="+info.Rate+",scale="+w+":"+h+":force_original_aspect_ratio=increase,crop="+w+":"+h+",setsar=1,format=yuv420p");
            }else{
                string canvas=Path.Combine(dir,"frame.png"); Canvas(canvas,w,h,cw,ch,s,false,animated||moving);
                bg=g.Node("["+g.AddInput(canvas,true,info.Rate)+":v]loop=loop=-1:size=1:start=0,setpts=N/("+info.Rate+"*TB),format=yuv420p");
            }
            if(moving)
            {
                bg=g.Node(bg+"zoompan=z=1.08:x='(iw-iw/zoom)*(0.5+0.5*sin(it*0.29))':y='(ih-ih/zoom)*(0.5+0.5*cos(it*0.29))':d=1:s="+w+"x"+h+":fps="+info.Rate);
            }
            if((moving||videoBackground)&&!animated){string plate=Path.Combine(dir,"backplate.png");Canvas(plate,w,h,cw,ch,s,true);
                bg=g.Node(bg+"["+g.AddInput(plate,true,info.Rate)+":v]overlay=0:0");}
            if(animated){
                string decoration=Path.Combine(dir,"chrome.png");Canvas(decoration,w,h,cw,ch,s,true);
                return SceneMotion.Screen(g,dir,v,w,h,cw,ch,info.Rate,info.VideoDuration>0?info.VideoDuration:info.Duration,s,bg,decoration);
            }
            v=g.Node(v+"scale="+cw+":"+ch+",setsar=1,format=yuva420p");
            v=g.Masked(dir,v,cw,ch,s.Radius,info.Rate);
            if(s.Tilt!=0)
            {
                // Compress the far edge, then clip its silhouette with a transparent polygon.
                double a=Math.Abs(s.Tilt)/100; string left=s.Tilt>0?"0":N(a), right=s.Tilt>0?N(a):"0";
                v=g.Node(v+"perspective=x0=0:y0=H*"+left+":x1=W:y1=H*"+right+":x2=0:y2=H*(1-"+left+"):x3=W:y3=H*(1-"+right+"):sense=destination");
                string path=Path.Combine(dir,"perspective-mask.png");
                using(var bmp=new Bitmap(cw,ch,PixelFormat.Format24bppRgb))
                using(var draw=Graphics.FromImage(bmp))
                {
                    draw.Clear(Color.Black); draw.SmoothingMode=SmoothingMode.AntiAlias;
                    float yl=(float)(ch*(s.Tilt<0?a:0)),yr=(float)(ch*(s.Tilt>0?a:0));
                    draw.FillPolygon(Brushes.White,new[]{new PointF(0,yl),new PointF(cw,yr),new PointF(cw,ch-yr),new PointF(0,ch-yl)});
                    bmp.Save(path,ImageFormat.Png);
                }
                // Compose transparently over the same-sized base before restricting perspective edges.
                var alpha=g.Node("["+g.AddInput(path,true,info.Rate)+":v]format=gray");
                string rgb="rgb"+g.Nodes.Count, orig="org"+g.Nodes.Count;
                g.Nodes.Add(v+"split["+rgb+"]["+orig+"]");
                var old=g.Node("["+orig+"]alphaextract");
                var combined=g.Node(old+alpha+"blend=all_mode=multiply");
                v=g.Node("["+rgb+"]"+combined+"alphamerge");
            }
            return g.Node(bg+v+"overlay=x=(W-w)/2:y=(H-h)/2:shortest=1");
        }
        static string Region(Graph g,string v,EffectLayer l,MediaInfo inf,double seconds)
        {
            int w=Math.Min(inf.Width,Even(inf.Width*l.Width/100)),h=Math.Min(inf.Height,Even(inf.Height*l.Height/100));
            int x=Math.Max(0, Math.Min(inf.Width-w,(int)(inf.Width*l.X/100-w*.5))),y=Math.Max(0,Math.Min(inf.Height-h,(int)(inf.Height*l.Y/100-h*.5)));
            string active="enable='between(t,"+N(l.Start)+","+N(l.Start+seconds)+")'";
            string main="base"+g.Nodes.Count,region="region"+g.Nodes.Count;
            g.Nodes.Add(v+"split["+main+"]["+region+"]");
            var portion=g.Node("["+region+"]crop="+w+":"+h+":"+x+":"+y+(l.Type=="Blur"?",gblur=sigma=12":""));
            string baseVideo="["+main+"]";
            if(l.Type=="Spot") baseVideo=g.Node(baseVideo+"eq=brightness=-0.35:"+active);
            return g.Node(baseVideo+portion+"overlay="+x+":"+y+":"+active);
        }

        static string Tempo(double rate)
        {
            var steps=new List<string>();
            while(rate<0.5) {steps.Add("atempo=0.5");rate*=2;}
            while(rate>2) {steps.Add("atempo=2");rate/=2;}
            if(Math.Abs(rate-1)>0.000001) steps.Add("atempo="+N(rate));
            return steps.Count==0?"":","+String.Join(",",steps.ToArray());
        }
        static string LayerVideo(Graph g,string dir,string id,MediaInfo meta,MediaInfo baseInfo,string v,EffectLayer l,double seconds,Action<string> progress=null,OpeningTrack opening=null)
        {
            int w=Even(baseInfo.Width*l.Width/100), h=Even(w*(double)meta.Height/meta.Width);
            string scale="scale="+w+":"+h;
            if(l.Fill)
            {
                w=baseInfo.Width; h=baseInfo.Height;
                scale="scale="+w+":"+h+":force_original_aspect_ratio=increase,crop="+w+":"+h;
            }
            string source="["+id+":v]";
            if(l.Type=="Image") source=g.Node(source+"loop=loop=-1:size=1:start=0,setpts=N/("+baseInfo.Rate+"*TB)");
            string item=g.Node(source+"trim=start="+N(l.SourceStart)+":duration="+N(seconds*l.Rate)+",setpts=(PTS-STARTPTS)/"+N(l.Rate)+",fps="+baseInfo.Rate);
            item=CameraBeautyRender.Apply(g,item,dir,l,meta.Width,meta.Height,seconds,baseInfo.Rate,progress);
            item=g.Node(item+scale+",setsar=1,format=yuva420p");
            item=g.Masked(dir,item,w,h,l.Radius,baseInfo.Rate);
            if(l.Fade>0)
            {
                double fade=Math.Min(seconds/2,l.Fade);
                item=g.Node(item+"fade=t=in:st=0:d="+N(fade)+":alpha=1,fade=t=out:st="+N(seconds-fade)+":d="+N(fade)+":alpha=1");
            }
            string x=l.Fill?"(W-w)/2":"W*"+N(l.X/100)+"-w/2", y=l.Fill?"(H-h)/2":"H*"+N(l.Y/100)+"-h/2";
            if(opening!=null && l.Start<opening.End){
                item=opening.Opacity(g,item,w,h,baseInfo.Rate,l.Start);
                string factor=opening.ScaleExpr("(t+"+N(l.Start)+")");
                item=g.Node(item+"scale=w='max(2,2*round(iw*"+factor+"/2))':h='max(2,2*round(ih*"+factor+"/2))':eval=frame,setsar=1");
                x+="+W*"+opening.Offset(true,"t");y+="+H*"+opening.Offset(false,"t");
            }
            item=g.Node(item+"setpts=PTS+"+N(l.Start)+"/TB");
            return g.Node(v+item+"overlay=x='"+x+"':y='"+y+"':eof_action=pass:repeatlast=0:enable='gte(t,"+N(l.Start)+")'");
        }
        static string LayerAudio(Graph g,string id,EffectLayer l,double seconds)
        {
            string effects="atrim=start="+N(l.SourceStart)+":duration="+N(seconds*l.Rate)+",asetpts=PTS-STARTPTS,aresample=48000,aformat=channel_layouts=stereo"+Tempo(l.Rate)+",apad,atrim=duration="+N(seconds)+",volume="+N(l.Volume);
            if(l.Fade>0)
            {
                double fade=Math.Min(seconds/2,l.Fade);
                effects+=",afade=t=in:st=0:d="+N(fade)+",afade=t=out:st="+N(seconds-fade)+":d="+N(fade);
            }
            return g.Node("["+id+":a:0]"+effects+",adelay="+(long)Math.Round(l.Start*1000)+":all=1");
        }
        public static void Apply(string source,string output,EffectsSettings settings,string workingDirectory,Action<string> progress,string videoEncoder="libx264",int quality=18)
        {
            if(settings==null) throw new ArgumentNullException("settings");
            string speechCaptions=settings.Layers.Exists(l=>l.Duck)?SubtitleSource(settings):"";
            bool audioOnly=String.Equals(Path.GetExtension(output),".m4a",StringComparison.OrdinalIgnoreCase);
            if(audioOnly)
            {
                var sounds=new EffectsSettings();
                foreach(var l in settings.Layers)
                    if((l.Type=="Audio" || l.Type=="Video" || l.Type=="Motion") && l.Volume>0) sounds.Layers.Add(l);
                settings=sounds;
            }
            Validate(settings); source=Path.GetFullPath(source); output=Path.GetFullPath(output);
            string dir=Path.Combine(Path.GetFullPath(workingDirectory),"effects-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var info=Probe(source,dir);
                if((!audioOnly && (info.Width<2 || info.Height<2)) || info.Duration<=0) throw new InvalidDataException("主轨缺少可用的视频流。");
                double duration=info.VideoDuration>0?info.VideoDuration:info.Duration;
                var g=new Graph(); g.Args.AddRange(new[]{"-nostdin","-reinit_filter","0"}); g.AddInput(source,false,info.Rate); string v="[0:v:0]";
                v=Motion(g,v,settings,info); v=Frame(g,dir,v,info,settings);
                var audio=new List<string>(); var ducked=new List<EffectLayer>();
                foreach(var l in settings.Layers)
                {
                    if(l.Start>=duration) continue;
                    double seconds=Math.Min(l.Duration>0?l.Duration:duration,duration-l.Start);
                    if(l.Type=="Blur" || l.Type=="Spot") {v=Region(g,v,l,info,seconds); continue;}
                    if(l.Type=="Motion")
                    {
                        if(l.Volume>0)
                        {
                            string score=Path.Combine(dir,"score"+g.InputCount+".wav");
                            if(MotionScore.Write(l.File,score))
                            {
                                string track=g.AddInput(score,false,info.Rate);audio.Add(LayerAudio(g,track,l,seconds));ducked.Add(l.Duck?l:null);
                            }
                        }
                        if(audioOnly)continue;
                        int width=l.Fill?info.Width:Math.Min(info.Width,Even(info.Width*l.Width/100));
                        int height=Even(info.Height*(double)width/info.Width);
                        string mov=Path.Combine(dir,"motion"+g.InputCount+".mov");
                        MotionBrowser.Render(l,mov,dir,Tool("ffmpeg"),width,height,seconds,info.Fps,progress);
                        string motionId=g.AddInput(mov,false,info.Rate);
                        var appearance=new EffectLayer {Type="Video", X=l.X, Y=l.Y, Width=l.Width, Fill=l.Fill, Radius=l.Radius, Fade=l.Fade, Start=l.Start};
                        v=LayerVideo(g,dir,motionId,new MediaInfo{Width=width,Height=height},info,v,appearance,seconds);
                        continue;
                    }
                    string file;
                    if(Generated(l))
                    {
                        file=Path.Combine(dir,"sound"+g.InputCount+".wav");
                        GeneratedAudio.Write(l.Notes,file);
                    }
                    else file=Path.GetFullPath(l.File);
                    var meta=Probe(file,dir);
                    if(l.Type!="Image" && meta.Duration>0)
                    {
                        if(l.SourceStart>=meta.Duration) throw new InvalidDataException("素材入点超出长度："+l.File);
                        seconds=Math.Min(seconds,(meta.Duration-l.SourceStart)/l.Rate);
                    }
                    string id=g.AddInput(file,l.Type=="Image",info.Rate);
                    if(!audioOnly && l.Type!="Audio")
                    {
                        if(meta.Width<=0 || meta.Height<=0) throw new InvalidDataException("素材没有视频或图像："+l.File);
                        v=l.IsCamera && (l.CameraBase!=null || settings.SceneKeys.Exists(k=>k.Track==SceneTrack.摄像头) || OpeningSequence.Track(settings,"摄像头")!=null) ?
                            SceneMotion.Camera(g,v,id,meta.Width,meta.Height,info.Width,info.Height,info.Rate,seconds,l,settings,dir,info.Fps,progress) :
                            LayerVideo(g,dir,id,meta,info,v,l,seconds,progress,l.Type=="Image"?OpeningSequence.Track(settings,"贴图"):null);
                    }
                    if(l.Type=="Audio" && !meta.Audio) throw new InvalidDataException("素材没有音轨："+l.File);
                    if(l.Type!="Image" && meta.Audio && l.Volume>0)
                    {
                        audio.Add(LayerAudio(g,id,l,seconds)); ducked.Add(l.Duck?l:null);
                    }
                }
                if(!String.IsNullOrWhiteSpace(SubtitleSource(settings))) {WriteAss(dir,settings,info.Width,info.Height,info.Fps); v=g.Node(v+"ass=filename=caption.ass");}
                if(settings.Opening==null && settings.Intro>0) v=g.Node(v+"fade=t=in:d="+N(settings.Intro));
                string a=null;
                if(audio.Count>0)
                {
                    a=info.Audio?g.Node("[0:a:0]aresample=48000,aformat=channel_layouts=stereo,apad,atrim=duration="+N(duration)):
                        g.Node("anullsrc=r=48000:cl=stereo,atrim=duration="+N(duration));
                    if(ducked.Exists(layer=>layer!=null)){
                        var cues=ParseCaptions(speechCaptions).ConvertAll(c=>new[]{c.Start,c.End});
                        for(int i=0;i<audio.Count;i++){var layer=ducked[i];if(layer==null)continue;
                            var envelope=new SpeechDucking(layer,layer.Duration>0?Math.Min(duration,layer.Start+layer.Duration):duration,cues);
                            if(!envelope.Active)continue;
                            string file=Path.Combine(dir,"duck-"+i+".wav");envelope.WriteGain(file,duration);
                            string gain=g.Node("["+g.AddInput(file,false,info.Rate)+":a]aresample=48000,pan=stereo|c0=c0|c1=c0,aformat=sample_fmts=flt");
                            audio[i]=g.Node(audio[i]+gain+"amultiply");
                        }
                    }
                    a=g.Node(a+String.Join("",audio.ToArray())+"amix=inputs="+(audio.Count+1)+":duration=first:normalize=0,alimiter=limit=0.95:level=0:latency=1");
                }
                bool copyVideo=v=="[0:v:0]";
                if(g.Nodes.Count>0)
                {
                    File.WriteAllText(Path.Combine(dir,"graph.txt"),String.Join(";\n",g.Nodes.ToArray()),new UTF8Encoding(false));
                    g.Args.AddRange(new[]{"-/filter_complex","graph.txt"});
                }
                if(!audioOnly) g.Args.AddRange(new[]{"-map",copyVideo?"0:v:0":v});
                if(a!=null) g.Args.AddRange(new[]{"-map",a,"-c:a","aac","-b:a","192k"});
                else if(info.Audio) g.Args.AddRange(audioOnly?new[]{"-map","0:a:0","-c:a","aac","-b:a","192k"}:new[]{"-map","0:a:0","-c:a","copy"});
                if(audioOnly) g.Args.Add("-vn"); else if(copyVideo) g.Args.AddRange(new[]{"-c:v","copy"});
                else g.Args.AddRange(new[]{"-c:v",videoEncoder,"-preset","veryfast","-crf",quality.ToString(Inv),"-pix_fmt","yuv420p"});
                if(!audioOnly && videoEncoder=="libx265") g.Args.AddRange(new[]{"-tag:v","hvc1"});
                g.Args.AddRange(new[]{"-t",N(duration),"-movflags","+faststart","-progress","pipe:1","-f",audioOnly?"ipod":"mp4",output});
                Run("ffmpeg",g.Args,dir,progress);
            }
            finally
            {
                // Chromium may release child profile files just after Browser.close completes.
                for(int attempt=0;attempt<8 && Directory.Exists(dir);attempt++)
                    try { Directory.Delete(dir,true); }
                    catch(IOException) {Thread.Sleep(100);}
                    catch(UnauthorizedAccessException) {Thread.Sleep(100);}
            }
        }
    }
}














