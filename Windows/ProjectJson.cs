using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    internal static class Json
    {
        public static JavaScriptSerializer Codec { get { return new JavaScriptSerializer { MaxJsonLength=32*1024*1024,RecursionLimit=96 }; } }
        public static object Get(this Map m,string key) {object v; return m!=null && m.TryGetValue(key,out v)?v:null;}
        public static Map Obj(this Map m,string key){return m.Get(key) as Map;}
        public static string Str(this Map m,string key,string def=""){return Convert.ToString(m.Get(key)??def,CultureInfo.InvariantCulture);}
        public static double Num(this Map m,string key,double def=0){double v;return Double.TryParse(m.Str(key),NumberStyles.Float,CultureInfo.InvariantCulture,out v) && !Double.IsNaN(v) && !Double.IsInfinity(v)?v:def;}
        public static bool Flag(this Map m,string key){return Object.Equals(m.Get(key),true);}
        public static IEnumerable<Map> Rows(this Map m,string key){return (m.Get(key) as object[]??new object[0]).OfType<Map>();}
        public static string Stamp(double t){return TimeSpan.FromSeconds(Math.Max(0,t)).ToString(@"hh\:mm\:ss\,fff",CultureInfo.InvariantCulture);}
    }

    internal class MacProject
    {
        const string Primary="00000000-0000-0000-0000-000000000001";
        readonly string folder;
        readonly IWin32Window owner;
        readonly Dictionary<string,string> mediaFiles=new Dictionary<string,string>();
        readonly Dictionary<string,Map> recordings=new Dictionary<string,Map>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,Map> crops=new Dictionary<string,Map>(StringComparer.OrdinalIgnoreCase);
        readonly EditorProject result=new EditorProject();
        MacProject(string f,IWin32Window o){folder=f;owner=o;}
        public static EditorProject Import(string path,IWin32Window owner)
        {
            if(Directory.Exists(path)) path=Path.Combine(path,"project.json");
            string file=Path.GetFullPath(path);
            var root=Json.Codec.DeserializeObject(File.ReadAllText(file)) as Map;
            int version=(int)root.Num("version");
            if(version<23||version>28||root.Obj("timeline")==null) throw new InvalidDataException("此文件不符合 DogSC v0.2.1 的项目格式（23–28）。");
            return new MacProject(Path.GetDirectoryName(file),owner).Read(root);
        }
        string Resolve(string value)
        {
            if(String.IsNullOrWhiteSpace(value)) throw new InvalidDataException("项目缺少素材路径。");
            string path;
            if(mediaFiles.TryGetValue(value,out path)) return path;
            path=Path.GetFullPath(Path.Combine(folder,value.Replace('/',Path.DirectorySeparatorChar)));
            if(!File.Exists(path)) path=Path.Combine(folder,"media",Path.GetFileName(value));
            if(!File.Exists(path)) {
                if(owner==null) throw new FileNotFoundException("项目素材缺失",value);
                using(var dlg=new OpenFileDialog{Title="重新定位素材："+value,FileName=Path.GetFileName(value),InitialDirectory=folder})
                { if(dlg.ShowDialog(owner)!=DialogResult.OK) throw new OperationCanceledException(); path=dlg.FileName; }
            }
            return mediaFiles[value]=path;
        }
        void AttachTrack(Map reference,string type,EditorClip c,double output,Map camera,Map audio)
        {
            if(reference==null || type=="Video"&&camera.Flag("isHidden"))return;
            double offset=reference.Num("startOffset"),source=reference.Num("sourceStartTime"),scale=reference.Num("sourceTimeScale",1);
            if(scale<=0)scale=1;
            double from=Math.Max(c.Start,offset);
            double to=Math.Min(c.End,offset+(reference.Num("sourceEndTime",1e9)-source)/scale);
            if(to<=from) return;
            var layer=new EffectLayer {Type=type, File=Resolve(reference.Str("relativePath")), Start=output+(from-c.Start)/c.Speed, Duration=(to-from)/c.Speed,
                SourceStart=source+(from-offset)*scale, Rate=c.Speed*scale, Volume=type=="Video"||audio.Flag("isMicrophoneMuted")?0:audio.Num("microphoneVolume",1),
                Width=camera.Num("size",.29)*100,X=camera.Obj("position").Num("x",.78)*100,Y=camera.Obj("position").Num("y",.77)*100,Fill=camera.Flag("isFullscreen")};
            if(type=="Video")SceneMotion.ImportCameraBase(layer,camera);
            result.Attach(c,layer,output);
        }
        EditorProject Read(Map root)
        {
            var timeline=root.Obj("timeline"); var seq=timeline.Obj("sourceSequence"); var fx=result.Effects;
            SceneMotion.Import(fx,timeline);
            recordings[Primary]=root.Obj("media") ?? new Map{{"screen",new Map{{"relativePath","media/screen-0001.mp4"}}}};
            crops[Primary]=root.Obj("canvas").Obj("crop");
            foreach(var src in root.Rows("additionalSources")) {recordings[src.Str("id")]=src.Obj("media");crops[src.Str("id")]=src.Obj("crop");}
            var all=seq.Rows("segments").ToList();
            if(seq.Str("kind")!="edited") all.Add(new Map());
            double output=0;
            foreach(var s in all) {
                Map media;
                if(!recordings.TryGetValue(s.Str("sourceID",Primary),out media)) throw new InvalidDataException("项目引用了未知的录制源。");
                bool inserted=s.Obj("media")!=null;
                string file=Resolve(inserted?s.Obj("media").Str("path"):media.Obj("screen").Str("relativePath"));
                double start=s.Num("sourceStart"),length=s.Get("sourceDuration")==null?EditorRender.Probe(file).Duration-start:s.Num("sourceDuration");
                var audio=root.Obj("audio");
                var c=new EditorClip {File=file,Start=start,End=start+length,Speed=s.Num("playbackRate",1),Volume=inserted?1:audio.Flag("isSystemMuted")?0:audio.Num("systemVolume",1)};
                Map crop=s.Obj("crop");
                if(!inserted&&crop==null)crops.TryGetValue(s.Str("sourceID",Primary),out crop);
                if(crop!=null){double x=crop.Num("x"),y=crop.Num("y");c.CropLeft=x*100;c.CropTop=y*100;c.CropRight=Math.Max(0,1-x-crop.Num("width",1))*100;c.CropBottom=Math.Max(0,1-y-crop.Num("height",1))*100;}
                result.Clips.Add(c);
                if(!inserted){
                    var pointer=media.Obj("pointerEvents");
                    if(pointer!=null){
                        string trace=Path.Combine(folder,pointer.Str("relativePath").Replace('/',Path.DirectorySeparatorChar));
                        if(File.Exists(trace)){
                            c.PointerFile=trace;c.PointerTrackScale=pointer.Num("sourceTimeScale",1);if(c.PointerTrackScale<=0)c.PointerTrackScale=1;
                            c.PointerTrackOffset=pointer.Num("startOffset")-pointer.Num("sourceStartTime")/c.PointerTrackScale;
                            var style=root.Obj("cursorStyle");fx.PointerShape=CursorArtwork.FromAsset(style.Str("assetID",style.Str("appearance")));fx.PointerSize=style.Num("size",1);
                            fx.PointerIdle=style.Flag("hideWhenIdle")?style.Num("idleDelay",1):0;
                            string click=style.Str("clickEffectStyle",style.Get("showsClickEffect")!=null&&!style.Flag("showsClickEffect")?"none":"ripple");
                            fx.ClickFeedback=click!="none";fx.PointerClickStyle=click=="glow"?PointerClick.柔和光晕:click=="pulse"?PointerClick.弹性双环:click=="burst"?PointerClick.聚焦微闪:PointerClick.涟漪扩散;
                            fx.PointerClickOpacity=style.Num("clickOpacity",.8);fx.PointerClickScale=style.Num("clickScale",1);fx.PointerClickColor=style.Str("clickColor");
                        }
                    }
                    AttachTrack(media.Obj("camera"),"Video",c,output,root.Obj("camera"),audio);
                    AttachTrack(media.Obj("microphone"),"Audio",c,output,root.Obj("camera"),audio);
                    foreach(var m in root.Rows("recordingMarkers")){
                        double t=m.Num("sourceTime");
                        if(String.Equals(m.Str("sourceID",Primary),s.Str("sourceID",Primary),StringComparison.OrdinalIgnoreCase)&&t>=c.Start&&t<c.End)result.Markers.Add(output+(t-c.Start)/c.Speed);
                    }
                }
                output+=c.Duration;
            }
            var canvas=root.Obj("canvas"); var exp=root.Obj("exportSettings");
            result.VideoCodec=exp.Str("videoCodec","h264");result.Quality=exp.Str("quality","high");
            string[] ratio=canvas.Str("aspectRatio").Split(':');
            double aw,ah;
            if(ratio.Length==2 && Double.TryParse(ratio[0],NumberStyles.Float,CultureInfo.InvariantCulture,out aw)&&Double.TryParse(ratio[1],NumberStyles.Float,CultureInfo.InvariantCulture,out ah)&&ah>0)result.CanvasAspect=aw/ah;
            else if(canvas.Str("aspectRatio")=="自定义"){var custom=canvas.Obj("customAspectRatio");result.CanvasAspect=custom.Num("width",16)/Math.Max(1,custom.Num("height",9));}
            result.Fps=exp.Num("frameRate")==60?60:30;string res=exp.Str("resolution");
            result.Height=res=="1080p"?1080:res=="1440p"?1440:res=="4K"?2160:0;
            fx.Radius=(int)canvas.Num("cornerRadius");fx.Shadow=canvas.Num("shadowStrength")>0;
            fx.Border=(int)canvas.Num("borderWidth");fx.Padding=Math.Min(35,canvas.Num("padding")/10.8);
            var bg=canvas.Obj("backgroundSource");
            if(new[]{"projectImage","systemImage","projectVideo","systemVideo"}.Contains(bg.Str("kind")))fx.BackgroundFile=Resolve(bg.Str("relativePath",bg.Str("absolutePath")));
            string preset=bg.Str("patternPreset",bg.Str("dynamicPreset"));
            switch(preset){
                case "黑曜石网格": fx.PatternId="obsidianGrid";break;
                case "工程白网格": fx.PatternId="engineeringWhiteGrid";break;
                case "暗夜星阵": fx.PatternId="midnightDots";break;
                case "建筑极简点": fx.PatternId="architecturalDots";break;
                case "立体等角网": fx.PatternId="isometricMesh";break;
                case "赛博微流网格":case "旋转十字星阵":fx.PatternId="cyberDriftGrid";break;
                case "星辉漫步点阵":fx.PatternId="starfieldDots";break;
                case "极光流体星云":fx.PatternId="auroraFluid";break;
            }
            fx.PatternScale=canvas.Num("patternScale",1);fx.PatternOpacity=canvas.Num("patternOpacity",1);
            fx.Mockup=canvas.Str("screenFrame");fx.MockupTitle=fx.Mockup.StartsWith("browser")?canvas.Str("screenFrameBrowserAddress"):canvas.Str("screenFrameTitle");
            if(fx.Mockup=="none")fx.Mockup="";
            fx.Opening=OpeningSequence.Import(root.Obj("openingSequence"));
            foreach(var z in timeline.Rows("zoomClips")) fx.Moves.Add(new EffectMove{Start=z.Num("startTime"),Duration=z.Num("endTime")-z.Num("startTime"),
                Zoom=z.Num("scale",1),Ease=z.Num("enterDuration",.3),X=z.Obj("focus").Num("x",.5)*100,Y=z.Obj("focus").Num("y",.5)*100});
            var cameraClips=fx.Layers.Where(l=>l.Type=="Video").ToList();
            var front=new List<EffectLayer>();
            foreach(string key in new[]{"audioClips","videoClips","stickerClips","mosaicClips","animationClips"})
                foreach(var item in timeline.Rows(key).OrderBy(n=>n.Num("layerIndex"))){
                    var timing=item.Obj("timing");var pos=item.Obj("position");
                    var layer=new EffectLayer{Type=key=="audioClips"?"Audio":key=="videoClips"?"Video":key=="stickerClips"?"Image":key=="animationClips"?"Motion":item.Str("style")=="spotlight"?"Spot":"Blur",
                        Start=timing.Num("startTime"),Duration=timing.Num("duration"),Rate=item.Num("playbackRate",1),Volume=item.Flag("isMuted")?0:item.Num("volume",1),Duck=item.Flag("ducksUnderSpeech"),
                        X=pos.Num("x",.5)*100,Y=pos.Num("y",.5)*100,Width=item.Num("width",.3)*100,SourceStart=item.Num("sourceStart"),Radius=(int)item.Num("cornerRadius")};
                    if(key=="mosaicClips"){var r=item.Obj("sourceRect");layer.Width=r.Num("width")*100;layer.Height=r.Num("height")*100; layer.X=r.Num("x")*100+layer.Width/2;layer.Y=r.Num("y")*100+layer.Height/2;}
                    else layer.File=Resolve(item.Str("sourcePath",item.Str("relativePath")));
                    if(key=="animationClips"){
                        var parameters=new Map();var source=item.Obj("properties");
                        if(source!=null)foreach(var prop in source){var wrapped=prop.Value as Map;if(wrapped!=null)foreach(var v in wrapped.Values){var inner=v as Map;if(inner!=null)parameters[prop.Key]=inner.Get("_0");}}
                        if(item.Get("artboard")!=null)parameters["artboard"]=item.Str("artboard");
                        if(item.Get("stateMachine")!=null)parameters["stateMachine"]=item.Str("stateMachine");
                        layer.Parameters=Json.Codec.Serialize(parameters); layer.SourceStart=item.Num("timeOffset");
                        var sound=item.Obj("soundtrack");
                        if(sound!=null&&!String.IsNullOrEmpty(sound.Str("path"))){
                            fx.Layers.Add(new EffectLayer{Type="Audio",File=Resolve(sound.Str("path")),Start=layer.Start,Duration=layer.Duration,Rate=layer.Rate,
                                SourceStart=layer.SourceStart,Volume=sound.Num("volume",1),Fade=sound.Num("fadeIn")});layer.Volume=0;
                        }
                    }
                    if(key=="videoClips"&&item.Str("cameraMode")=="videoInFront")front.Add(layer);else fx.Layers.Add(layer);
                }
            foreach(var cam in cameraClips){fx.Layers.Remove(cam);fx.Layers.Add(cam);}
            fx.Layers.AddRange(front);
            var srt=new StringBuilder();int index=0;
            foreach(var cue in timeline.Rows("subtitleCues")){
                var t=cue.Obj("timing"); double start=t.Num("startTime");
                srt.AppendLine((++index).ToString()).AppendLine(Json.Stamp(start)+" --> "+Json.Stamp(start+t.Num("duration"))).AppendLine(cue.Str("text"));
                if(cue.Str("secondaryText")!="")srt.AppendLine(cue.Str("secondaryText"));srt.AppendLine();
            }
            fx.SubtitleText=srt.ToString();fx.SubtitleStyle=CaptionAppearance.FromMac(timeline.Obj("subtitleStyle"));
            fx.SubtitleFont=fx.SubtitleStyle.Family;fx.SubtitleSize=(int)Math.Round(288*fx.SubtitleStyle.FontScale);fx.SubtitleFade=fx.SubtitleStyle.Entrance=="fade";
            foreach(var asset in timeline.Rows("mediaAssets")){
                string raw=asset.Str("path"),found;
                if(raw.Length==0)continue;
                if(!mediaFiles.TryGetValue(raw,out found))found=Path.GetFullPath(Path.Combine(folder,raw.Replace('/',Path.DirectorySeparatorChar)));
                string k=asset.Str("kind");
                result.RememberAsset(found,k=="video"?"Video":k=="audio"?"Audio":k=="image"?"Image":"Motion",asset.Str("name",Path.GetFileName(found)));
            }
            result.Validate(false);
            if(owner!=null)MessageBox.Show(owner,"已导入 "+result.Clips.Count+" 个主轨片段、"+fx.Layers.Count+" 个叠加和 "+index+" 条字幕。请另存为 Windows 项目。原版的动画、3D、样机、轨道合成和音画校准可能与此预览版不同。","导入 macOS 项目");
            return result;
        }
    }
}
