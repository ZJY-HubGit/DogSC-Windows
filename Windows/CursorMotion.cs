using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    public enum CursorShape { 原始录像, 白色箭头, 黑色箭头, 十字指针, 指向手势, 文本光标, 张手, 握拳, 禁止, 触控圆点, 自动, 隐藏 }
    public enum PointerClick { 涟漪扩散, 柔和光晕, 弹性双环, 聚焦微闪 }
    public partial class EffectsSettings
    {
        [Category("光标"),DisplayName("叠加指针样式"),Description("如需自定义指针，录制时请关闭录制系统指针。")]
        public CursorShape PointerShape {get;set;}
        [Category("光标"),DisplayName("指针缩放（倍）"),DefaultValue(1.0)]
        public double PointerSize {get;set;}
        [Category("光标"),DisplayName("静止隐藏（秒，0 表示持续显示）")]
        public double PointerIdle {get;set;}
        [Category("光标"),DisplayName("光标时间校准（秒）")]
        public double PointerOffset {get;set;}
        [Category("光标"),DisplayName("点击动画")] public PointerClick PointerClickStyle {get;set;}
        [Category("光标"),DisplayName("点击颜色")] public string PointerClickColor {get;set;}
        double clickScale=1,clickOpacity=.8;
        [Category("光标"),DisplayName("点击大小")] public double PointerClickScale {get{return clickScale;}set{clickScale=value;}}
        [Category("光标"),DisplayName("点击不透明度")] public double PointerClickOpacity {get{return clickOpacity;}set{clickOpacity=value;}}
    }
    internal static class CursorMotion
    {
        static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

        static string Timestamp(double time)
        {
            long cs = (long)Math.Round(Math.Max(0, time) * 100);
            return String.Format(Culture, "{0}:{1:00}:{2:00}.{3:00}", cs/360000, cs/6000%60, cs/100%60, cs%100);
        }

        internal static IEnumerable<string[]> Samples(string file)
        {
            bool json=file.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase);
            var codec=Json.Codec;
            foreach(var line in File.ReadLines(file)){
                if(!json){yield return line.Split(',');continue;}
                if(String.IsNullOrWhiteSpace(line))continue;
                var point=codec.DeserializeObject(line) as Map;
                var xy=point.Obj("location");
                if(xy!=null)yield return new[]{point.Str("time"),xy.Str("x"),xy.Str("y"),point.Str("kind")=="move"?"0":"1",point.Str("cursorAssetID")};
            }
        }
        internal static object OutputEvents(EditorProject project,Map args){
            double lower=args.Num("from",0),upper=args.Num("to",project.Duration);
            if(upper<lower)throw new ArgumentException("结束时间早于开始时间。");
            var kinds=(args.Get("kinds") as object[]??new object[]{"click"}).OfType<string>().ToArray();
            var items=new List<object>();double start=0;double? next=null;
            foreach(var clip in project.Clips){
                string path=String.IsNullOrWhiteSpace(clip.PointerFile)?Path.ChangeExtension(clip.File,".cursor.csv"):clip.PointerFile;
                if(start+clip.Duration>=lower && start<=upper && File.Exists(path)){
                    bool previous=false;bool pulses=path.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase);
                    foreach(var row in Samples(path)){
                        double source,x,y;
                        if(row.Length<4 || !Double.TryParse(row[0],NumberStyles.Float,Culture,out source)||!Double.TryParse(row[1],NumberStyles.Float,Culture,out x)||!Double.TryParse(row[2],NumberStyles.Float,Culture,out y))continue;
                        bool down=row[3]=="1"||row[3].Equals("true",StringComparison.OrdinalIgnoreCase);
                        string kind=down&&(pulses||!previous)?"click":"move";previous=down;
                        source=source/(clip.PointerTrackScale>0?clip.PointerTrackScale:1)+clip.PointerTrackOffset+project.Effects.PointerOffset;
                        if(source<clip.Start)continue;if(source>=clip.End)break;
                        double output=start+(source-clip.Start)/clip.Speed;
                        if(output<lower||output>upper||!kinds.Contains(kind))continue;
                        if(items.Count==2000){next=output;break;}
                        items.Add(new {time=output,x=x,y=y,kind=kind,sourceTime=source});
                    }
                }
                if(next.HasValue||start>upper)break;start+=clip.Duration;
            }
            return new {events=items,nextTime=next};
        }
        public static string Filter(string clipFile, double start, double speed, int w, int h, int fps,
            bool follow, bool clicks, string work, double end, int sourceWidth, int sourceHeight, EditorClip clip=null, EffectsSettings settings=null)
        {
            bool styled=settings!=null && settings.PointerShape!=CursorShape.原始录像 && settings.PointerShape!=CursorShape.隐藏;
            if (!follow && !clicks && !styled) return "";
            var csv = clip!=null && !String.IsNullOrEmpty(clip.PointerFile)?clip.PointerFile:clipFile + ".cursor.csv";
            if (!File.Exists(csv)) csv = Path.ChangeExtension(clipFile,".cursor.csv");
            if (!File.Exists(csv)) return "";
            string key = "ptr" + Guid.NewGuid().ToString("N");
            string commands = key + ".txt", subtitles = key + ".ass";
            int cw = Math.Max(2, (int)(w / 1.55 / 2)*2), ch = Math.Max(2,(int)(h / 1.55 / 2)*2);
            double left=clip==null?0:clip.CropLeft/100,top=clip==null?0:clip.CropTop/100;
            double croppedW=sourceWidth*(1-left-(clip==null?0:clip.CropRight/100)),croppedH=sourceHeight*(1-top-(clip==null?0:clip.CropBottom/100));
            double fit = Math.Min(w/croppedW,h/croppedH);
            bool down = false, any = false, first = true;
            double previous = -1, cx = 0, cy = 0;
            double lastX=0,lastY=0,lastTime=-1,moved=0;
            CursorShape lastShape=styled?settings.PointerShape:CursorShape.原始录像;
            using (var cmd = new StreamWriter(Path.Combine(work,commands),false,new UTF8Encoding(false)))
            using (var ass = new StreamWriter(Path.Combine(work,subtitles),false,new UTF8Encoding(true)))
            {
                ass.WriteLine("[Script Info]\nScriptType: v4.00+\nPlayResX: "+w+"\nPlayResY: "+h+"\n[V4+ Styles]\nFormat: Name,Fontname,Fontsize,PrimaryColour,SecondaryColour,OutlineColour,BackColour,Bold,Italic,Underline,StrikeOut,ScaleX,ScaleY,Spacing,Angle,BorderStyle,Outline,Shadow,Alignment,MarginL,MarginR,MarginV,Encoding\nStyle: Tap,Arial,16,&HFF000000,&HFFFFFFFF,&H0048E2FF,&H00000000,0,0,0,0,100,100,0,0,1,3,0,7,0,0,0,1\n[Events]\nFormat: Layer,Start,End,Style,Name,MarginL,MarginR,MarginV,Effect,Text");
                Action<double,double,double> draw=delegate(double until,double nextX,double nextY) {
                    if(!styled||lastTime<0)return;
                    if(settings.PointerIdle>0)until=Math.Min(until,moved+settings.PointerIdle);
                    if(until<=lastTime)return;
                    int size=(int)Math.Round(Math.Max(.2,Math.Min(6,settings.PointerSize>0?settings.PointerSize:1))*Math.Min(w,h)/10);
                    string fill=settings.PointerShape==CursorShape.黑色箭头?"000000":"FFFFFF",outline=fill=="000000"?"FFFFFF":"171717";
                    if(lastShape==CursorShape.隐藏)return;
                    string shape=CursorArtwork.Path(lastShape);
                    string tags=String.Format(Culture,@"{{\move({0:0},{1:0},{2:0},{3:0})\1a&H00&\1c&H{4}&\3c&H{5}&\bord1\fscx{6}\fscy{6}\p1}}",lastX,lastY,nextX,nextY,fill,outline,Math.Max(25,size));
                    ass.WriteLine("Dialogue: 1,"+Timestamp(lastTime)+","+Timestamp(until)+",Tap,,0,0,0,,"+tags+shape);
                    any=true;
                };
                foreach (string[] s in Samples(csv))
                {
                    double t,x,y;
                    if (s.Length < 4 || !Double.TryParse(s[0],NumberStyles.Float,Culture,out t) ||
                        !Double.TryParse(s[1],NumberStyles.Float,Culture,out x) || !Double.TryParse(s[2],NumberStyles.Float,Culture,out y) ||
                        !(x>=0 && x<=1 && y>=0 && y<=1 && t>=0)) continue;
                    if(clip!=null)t=t/(clip.PointerTrackScale>0?clip.PointerTrackScale:1)+clip.PointerTrackOffset;
                    if(settings!=null)t+=settings.PointerOffset;
                    if (t > end) break;
                    bool pressed = s[3].Trim()=="1" || String.Equals(s[3].Trim(),"true",StringComparison.OrdinalIgnoreCase);
                    if (t < start) { down=pressed; continue; }
                    t = (t-start)/speed;
                    x = (w-croppedW*fit)/2 + (x-left)*sourceWidth*fit;
                    y = (h-croppedH*fit)/2 + (y-top)*sourceHeight*fit;
                    if(styled){
                        if(lastTime<0 || Math.Abs(x-lastX)+Math.Abs(y-lastY)>1 || pressed!=down)moved=t;
                        draw(t,x,y);lastTime=t;lastX=x;lastY=y;
                        lastShape=settings.PointerShape==CursorShape.自动?CursorArtwork.FromAsset(s.Length>4?s[4]:""):settings.PointerShape;
                    }
                    if (clicks && pressed && !down)
                    {
                        int r=Math.Max(3,(int)(Math.Min(w,h)*.023*Math.Max(.4,Math.Min(3,settings==null?1:settings.PointerClickScale))));
                        var style=settings==null?PointerClick.涟漪扩散:settings.PointerClickStyle;
                        double duration=CursorArtwork.Duration(style);
                        string tags=CursorArtwork.AssClick(style,r,x,y,settings);
                        ass.WriteLine("Dialogue: 0,"+Timestamp(t)+","+Timestamp(t+duration)+",Tap,,0,0,0,,"+tags);
                        if(style==PointerClick.弹性双环)ass.WriteLine("Dialogue: 0,"+Timestamp(t+.045)+","+Timestamp(t+duration)+",Tap,,0,0,0,,"+CursorArtwork.AssClick(style,Math.Max(2,r*2/3),x,y,settings));
                        any=true;
                    }
                    down=pressed;
                    if (follow && (first || t - previous >= 1.0 / Math.Min(30,fps)-.001))
                    {
                        double blend= first ? 1 : 1-Math.Exp(-(t-previous)/.16);
                        cx += (Math.Max(0,Math.Min(w-cw,x-cw*.5))-cx)*blend;
                        cy += (Math.Max(0,Math.Min(h-ch,y-ch*.5))-cy)*blend;
                        cmd.WriteLine(String.Format(Culture,"{0:0.000000} crop@follow x {1}, crop@follow y {2};", first ? 0 : t,(int)cx,(int)cy));
                        previous=t;
                        first=false;
                    }
                }
                draw((end-start)/speed,lastX,lastY);
            }
            var filters = new List<string>();
            if (any) filters.Add("ass="+subtitles);
            if (!first) filters.Add("sendcmd=f="+commands+",crop@follow="+cw+":"+ch+",scale="+w+":"+h);
            return String.Join(",", filters);
        }
    }
}
