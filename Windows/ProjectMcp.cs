using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    internal static class ProjectMcp
    {
        internal static readonly string[] Definitions = new string[] {
            "project_summary|Read the duration, frame rate and counts.",
            "timeline_get|List indexed main clips, layers, zooms and markers.",
            "media_list|List the project media bin and referenced source files. Filter by kind.|kind:string,scope:string",
            "media_import|Reference a local file or a list of files in the project media bin.|path:string,paths:strings",
            "app_help|Read the Windows port's built-in guide, or the section containing a topic.|topic:string",
            "pointer_events|List recorded clicks and optionally moves at output times, with x and y normalized to the recording. Use the next time to page through longer tracks.|from:number,to:number,kinds:strings",
            "settings_get|Read output and canvas settings.",
            "subtitles_get|Read subtitles as SRT, or set format to cues for IDs, text and output times.|format:string",
            "subtitles_set|Replace subtitles. Supply timed SRT or cues [{start,end,text,secondary?}].|srt:string,cues:array",
            "subtitles_style|Set subtitle typography, plate, secondary language and entrance.|font:string,size:integer,top:boolean,fade:boolean,fontScale:number,bottomMargin:number,backgroundOpacity:number,showsSecondary:boolean,entrance:string",
            "timeline_set_clip|Set source in/out, speed or volume of a zero-based main track clip.|index:integer!,start:number,end:number,speed:number,volume:number",
            "timeline_split|Split a main track clip at an output-time position (seconds).|time:number!",
            "timeline_add_audio|Add an audio layer from a local absolute path.|path:string!,start:number!,volume:number,duck:boolean",
            "timeline_add_video|Add a video overlay, coordinates and width are fractions of canvas.|path:string!,start:number!,x:number,y:number,width:number,volume:number",
            "timeline_add_sticker|Add an image layer at output times.|path:string!,start:number!,end:number!,x:number,y:number,width:number",
            "highlight_add|Place a timed highlight, x/y are centre fractions.|start:number!,end:number!,x:number,y:number,width:number,height:number",
            "motion3d_add|Tilt and zoom the screen around a normalized anchor and optionally apply focus blur.|start:number!,end:number!,x:number,y:number,rotationX:number,rotationY:number,rotationZ:number,scale:number,perspective:number,blur:number",
            "zoom_add|Add a timed zoom with normalized focal point.|start:number!,end:number!,scale:number!,x:number,y:number",
            "music_compose|Compose original pitched notes or sound effects. notes is a JSON string encoding [{hz,duration,gain}]. Hertz 0 is a rest, durations in seconds, gain 0..1. The layer is editable.|start:number!,notes:string!,volume:number,duck:boolean",
            "motion_design|Create original animated titles and shapes. elements is a JSON string encoding an ordered list. Each element has kind (text,rect,ellipse), text, color (#RRGGBB), start,end in local seconds, x,y,toX,toY,width,height,size (fractions), and rotation in degrees. Later elements render in front.|start:number!,end:number!,elements:string!",
            "settings_set|Set canvas and export properties.|fps:integer,height:integer,padding:number,radius:integer,shadow:boolean,follow:boolean,clicks:boolean",
            "audio_export|Export program audio to a new local M4A file.|path:string!"
        }.Concat(SpeechMcp.Definitions).ToArray();
        internal static bool ReadOnly(string n){return n.EndsWith("_get")||n=="project_summary"||n=="media_list"||n=="audio_export"||n=="app_help"||n=="pointer_events"||SpeechMcp.ReadOnly(n);}
        internal static object Schema(string def)
        {
            var d=def.Split('|');var props=new Map();var required=new List<string>();
            if(d.Length>2)foreach(var raw in d[2].Split(',')){
                var arg=raw.TrimEnd('!').Split(':');props[arg[0]]=arg[1]=="array"||arg[1]=="strings"?(object)new{type="array",items=new{type=arg[1]=="strings"?"string":"object"}}:new {type=arg[1]};
                if(raw.EndsWith("!"))required.Add(arg[0]);
            }
            return new {name=d[0],description=d[1],inputSchema=new {type="object",properties=props,required=required.ToArray(),additionalProperties=false}};
        }
        static double Value(Map a,string k,double fallback,double min,double max)
        {
            if(a.Get(k)==null)return fallback;
            double n=a.Num(k,Double.NaN);
            if(!(n>=min&&n<=max))throw new ArgumentException("参数越界："+k);return n;
        }
        internal static object Call(EditorProject p,string n,Map a)
        {
            string definition=Definitions.FirstOrDefault(d=>d.Split('|')[0]==n);
            if(definition==null)throw new ArgumentException("未知操作 "+n);
            var fields=definition.Split('|');var args=fields.Length>2?fields[2].Split(','):new string[0];
            foreach(var f in args.Where(f=>f.EndsWith("!")))if(a.Get(f.Split(':')[0])==null) throw new ArgumentException("缺少参数 "+f.Split(':')[0]);
            if(a.Keys.Except(args.Select(f=>f.Split(':')[0])).Any())throw new ArgumentException("操作包含未声明的参数。");
            if(SpeechMcp.Handles(n))return SpeechMcp.Call(p,n,a);
            var fx=p.Effects;
            bool retime=n=="timeline_set_clip"||n=="timeline_split";if(retime)p.CaptureTimelineLinks();
            switch(n){
            case "project_summary":return new {duration=p.Duration,clips=p.Clips.Count,layers=fx.Layers.Count,frameRate=p.Fps};
            case "timeline_get":return new {clips=p.Clips.Select((c,i)=>new {index=i,file=Path.GetFileName(c.File),start=c.Start,end=c.End,speed=c.Speed,volume=c.Volume}).ToArray(),
                layers=fx.Layers.Select(l=>new {l.Type,file=Path.GetFileName(l.File),l.Start,l.Duration}).ToArray(),zooms=fx.Moves,markers=p.Markers};
            case "app_help":
                string guide=File.ReadAllText(Path.Combine(Path.GetDirectoryName(typeof(ProjectMcp).Assembly.Location),"使用说明.txt"));
                string topic=a.Str("topic");return topic.Length==0?(object)guide:guide.Replace("\r\n","\n").Split(new[]{"\n\n"},StringSplitOptions.RemoveEmptyEntries).Where(s=>s.IndexOf(topic,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            case "pointer_events":return CursorMotion.OutputEvents(p,a);
            case "media_list":
                if(!new[]{"project","all"}.Contains(a.Str("scope","project")))throw new ArgumentException("此版本支持项目素材箱。");
                string filter=a.Str("kind");if(filter=="animation")filter="Motion";
                return new {assets=p.Assets.Where(v=>filter.Length==0||String.Equals(v.Kind,filter,StringComparison.OrdinalIgnoreCase)).Select(v=>new {v.Kind,v.Name,v.File,missing=!File.Exists(v.File)}).ToArray(),sources=p.Clips.Select(c=>c.File).Distinct().ToArray()};
            case "media_import":
                var paths=(a.Get("paths") as object[]??new object[0]).OfType<string>().ToList();if(!String.IsNullOrWhiteSpace(a.Str("path")))paths.Add(a.Str("path"));
                if(paths.Count==0)throw new ArgumentException("请提供素材路径。");
                foreach(string file in paths)if(!Path.IsPathRooted(file)||!File.Exists(file))throw new FileNotFoundException("找不到素材",file);
                foreach(string file in paths)p.RememberAsset(file);break;
            case "settings_get":return new {fps=p.Fps,height=p.Height,padding=fx.Padding,radius=fx.Radius,shadow=fx.Shadow,follow=fx.FollowCursor,clicks=fx.ClickFeedback};
            case "subtitles_get":return SpeechMcp.Subtitles(fx,a.Str("format","srt"));
            case "subtitles_set":
                if(!a.ContainsKey("srt")&&!a.ContainsKey("cues"))throw new ArgumentException("请提供 SRT 或字幕列表。");
                string srt=a.Str("srt");
                if(a.ContainsKey("cues")){
                    var text=new StringBuilder();int i=0;foreach(var cue in a.Rows("cues")){
                        double from=cue.Num("start",-1),until=cue.Num("end",-1);
                        if(from<0||until<=from||String.IsNullOrWhiteSpace(cue.Str("text")))throw new ArgumentException("字幕内容或时间无效。");
                        text.AppendLine((++i).ToString()).AppendLine(Json.Stamp(from)+" --> "+Json.Stamp(until)).AppendLine(cue.Str("text"));
                        if(cue.Str("secondary")!="")text.AppendLine(cue.Str("secondary"));text.AppendLine();
                    }srt=text.ToString();
                }
                if(srt!="" && !System.Text.RegularExpressions.Regex.IsMatch(srt,@"\d{2}:\d{2}:\d{2},\d{3}\s+-->\s+\d{2}:\d{2}:\d{2},\d{3}"))throw new ArgumentException("字幕须采用 SRT 格式。");
                EffectsRender.ValidateCaptions(srt);
                fx.SubtitleFile="";fx.SubtitleText=srt;break;
            case "subtitles_style":
                fx.SubtitleFont=a.Str("font",fx.SubtitleFont);fx.SubtitleSize=(int)Value(a,"size",fx.SubtitleSize,8,200);
                if(a.ContainsKey("top"))fx.SubtitleTop=a.Flag("top");if(a.ContainsKey("fade"))fx.SubtitleFade=a.Flag("fade");
                if(fx.SubtitleStyle!=null){
                    if(a.ContainsKey("font"))fx.SubtitleStyle.FontFamily=fx.SubtitleFont;
                    if(a.ContainsKey("size"))fx.SubtitleStyle.FontScale=fx.SubtitleSize/288.0;
                    if(a.ContainsKey("fade"))fx.SubtitleStyle.Entrance=fx.SubtitleFade?"fade":"none";
                }
                if(a.ContainsKey("fontScale")||a.ContainsKey("bottomMargin")||a.ContainsKey("backgroundOpacity")||a.ContainsKey("showsSecondary")||a.ContainsKey("entrance")){
                    var style=CaptionAppearance.Edit(fx);style.FontScale=Value(a,"fontScale",style.FontScale,.01,.5);
                    style.BottomMargin=Value(a,"bottomMargin",style.BottomMargin,0,.5);style.BackgroundOpacity=Value(a,"backgroundOpacity",style.BackgroundOpacity,0,1);
                    if(a.ContainsKey("showsSecondary"))style.ShowsSecondary=a.Flag("showsSecondary");
                    if(a.ContainsKey("entrance")){string mode=a.Str("entrance");if(!CaptionAppearance.Modes.Contains(mode))throw new ArgumentException("未知字幕动画");style.Entrance=mode;}
                }break;
            case "timeline_set_clip":
                int idx=(int)Value(a,"index",0,0,p.Clips.Count-1);var clip=p.Clips[idx];
                double start=Value(a,"start",clip.Start,0,604800),end=Value(a,"end",clip.End,.001,604800);
                if(start>=end||end>clip.End && end>EditorRender.Probe(clip.File).Duration+.05)throw new ArgumentException("片段范围无效。");
                clip.Start=start;clip.End=end;clip.Speed=Value(a,"speed",clip.Speed,.125,100);clip.Volume=Value(a,"volume",clip.Volume,0,4);break;
            case "timeline_split":
                double pos=Value(a,"time",0,0,p.Duration),at=0; bool split=false;
                for(int i=0;i<p.Clips.Count;i++){var c=p.Clips[i];if(pos>at+.001&&pos<at+c.Duration-.001){var right=c.Copy();right.Start=c.Start+(pos-at)*c.Speed;c.End=right.Start;p.Clips.Insert(i+1,right);split=true;break;}at+=c.Duration;}
                if(!split)throw new ArgumentException("分割点须在片段内。");break;
            case "settings_set":
                p.Fps=(int)Value(a,"fps",p.Fps,30,60);p.Height=(int)Value(a,"height",p.Height,0,2160);
                fx.Padding=Value(a,"padding",fx.Padding,0,40);fx.Radius=(int)Value(a,"radius",fx.Radius,0,500);
                if(a.ContainsKey("shadow"))fx.Shadow=a.Flag("shadow");if(a.ContainsKey("follow"))fx.FollowCursor=a.Flag("follow");if(a.ContainsKey("clicks"))fx.ClickFeedback=a.Flag("clicks");break;
            case "audio_export":
                string dest=Path.GetFullPath(a.Str("path"));if(!dest.EndsWith(".m4a",StringComparison.OrdinalIgnoreCase)||File.Exists(dest))throw new IOException("请选择新的 .m4a 文件。");
                EditorRender.Export(p,dest,delegate{});return dest;
            case "music_compose":
                string notes=a.Str("notes");double length=GeneratedAudio.Duration(notes);
                fx.Layers.Add(new EffectLayer{Type="Audio",File="",Notes=notes,Start=Value(a,"start",0,0,p.Duration),Duration=length,Volume=Value(a,"volume",.55,0,4),Duck=a.Flag("duck")});break;
            case "motion_design":
                var elements=Json.Codec.Deserialize<List<Map>>(a.Str("elements"));
                if(elements==null||elements.Count==0||elements.Count>96)throw new ArgumentException("动效须包含 1 至 96 个元素。");
                double begin=Value(a,"start",0,0,p.Duration),finish=Value(a,"end",p.Duration,begin,p.Duration);
                if(finish<=begin)throw new ArgumentException("动效的结束时间须大于起点。");
                fx.Layers.Add(new EffectLayer{Type="Motion",BuiltinDesign=true,File=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"motion-runtime","design.html"),
                    Parameters=Json.Codec.Serialize(new {elements=elements}),Start=begin,Duration=finish-begin,Width=100,Height=100,X=50,Y=50,Fill=true,Volume=0});break;
            default:
                double t=Value(a,"start",0,0,p.Duration),stop=Value(a,"end",p.Duration,t,p.Duration);
                if(stop<=t)throw new ArgumentException("结束时间应大于开始时间。");
                double x=Value(a,"x",.5,0,1)*100,y=Value(a,"y",.5,0,1)*100;
                if(n=="zoom_add")fx.Moves.Add(new EffectMove {Start=t,Duration=stop-t,Zoom=Value(a,"scale",1.5,1,5),X=x,Y=y});
                else if(n=="motion3d_add"){double blur=Value(a,"blur",0,0,1);fx.SceneKeys.Add(new SceneKey{Track=SceneTrack.屏幕,Start=t,Duration=stop-t,
                    X=x/100,Y=y/100,Scale=Value(a,"scale",1,.1,8),RotationX=Value(a,"rotationX",0,-75,75),RotationY=Value(a,"rotationY",12,-75,75),
                    RotationZ=Value(a,"rotationZ",0,-180,180),Perspective=Value(a,"perspective",.65,0,2),Blur=blur,Focus=blur>0?SceneFocus.径向:SceneFocus.关闭,FocusFollowsAnchor=true});}
                else {
                    string file="";
                    if(n!="highlight_add"){
                        file=a.Str("path");if(!Path.IsPathRooted(file)){var matches=p.Assets.Where(v=>v.Name==file||Path.GetFileName(v.File)==file).Select(v=>v.File).Distinct().ToArray();if(matches.Length==1)file=matches[0];}
                        if(!Path.IsPathRooted(file)||!File.Exists(file))throw new FileNotFoundException("找不到素材",file);
                        p.RememberAsset(file);
                    }
                    fx.Layers.Add(new EffectLayer{Type=n=="highlight_add"?"Spot":n=="timeline_add_video"?"Video":n=="timeline_add_audio"?"Audio":"Image",
                        File=file,Start=t,Duration=stop-t,X=x,Y=y,Width=Value(a,"width",.35,.01,1)*100,Height=Value(a,"height",.25,.01,1)*100,Volume=Value(a,"volume",1,0,4),Duck=a.Flag("duck")});
                }break;
            }
            if(retime)p.RebuildTimelineLinks();
            p.Validate(false); return new {updated=true};
        }
        public static int Run(string file)
        {
            var encoding=new UTF8Encoding(false);
            Console.SetIn(new StreamReader(Console.OpenStandardInput(),encoding,true));
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),encoding){AutoFlush=true});
            string line;
            while((line=Console.ReadLine())!=null){
                object id=null;
                try {
                    var msg=Json.Codec.DeserializeObject(line) as Map;if(msg==null)throw new InvalidDataException("Invalid JSON-RPC request");
                    id=msg.Get("id"); if(!msg.ContainsKey("id"))continue;
                    string method=msg.Str("method");var param=msg.Obj("params");object result;
                    if(method=="initialize")result=new {protocolVersion=param.Str("protocolVersion","2024-11-05"),capabilities=new {tools=new Map()},serverInfo=new {name="DogSC-Windows",version="0.2.1-preview"}};
                    else if(method=="ping")result=new Map();
                    else if(method=="tools/list")result=new {tools=Definitions.Select(Schema).ToArray()};
                    else if(method=="tools/call"){
                        try{string n=param.Str("name");var a=param.Obj("arguments")??new Map();object val;
                            if(!LiveProjectBridge.TryCall(file,n,a,out val)){
                                var project=EditorProject.Load(file);val=Call(project,n,a);if(!ReadOnly(n))project.Save(file);
                            }
                            result=new {content=new[]{new {type="text",text=Json.Codec.Serialize(val)}}};
                        }catch(Exception e){result=new {isError=true,content=new[]{new {type="text",text=e.GetBaseException().Message}}};}
                    } else {Console.WriteLine(Json.Codec.Serialize(new {jsonrpc="2.0",id=id,error=new {code=-32601,message="Method not found"}}));continue;}
                    Console.WriteLine(Json.Codec.Serialize(new {jsonrpc="2.0",id=id,result=result}));
                }catch(Exception e){Console.WriteLine(Json.Codec.Serialize(new {jsonrpc="2.0",id=id,error=new {code=-32600,message=e.Message}}));}
            }return 0;
        }
    }
}
