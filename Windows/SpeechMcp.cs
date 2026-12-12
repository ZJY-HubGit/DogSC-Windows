using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    internal static class SpeechMcp
    {
        internal static readonly string[] Definitions={
            "audio_transcribe|Offline Whisper transcription of edited source and microphone audio. Returns indexed recognizer word pieces, phrases and an analysisId. Times are output seconds.|language:string,refresh:boolean",
            "audio_analyze_edits|Measure 10 ms RMS/peak waveform bins, quiet intervals, tentative cut interiors, utterances and existing edit joins. Windows up to 300 seconds.|language:string,from:number,to:number,includeWords:boolean,includeWaveform:boolean,refresh:boolean",
            "subtitles_set_from_words|Replace captions from inclusive recognizer indices in cues [{from,to,text?,secondary?,start?,end?,holdToNext?}]. Use analysisId from audio_transcribe.|analysisId:string,cues:array!",
            "subtitles_update_text|Correct named captions with cues [{id,text?,secondary?}]. IDs are returned by subtitles_get with format=cues. Keeps timing.|cues:array!",
            "subtitles_align_to_speech|Trim quiet edges inside existing captions using measured program voice activity. Keeps cue order and text."
        };
        static readonly HashSet<string> names=new HashSet<string>(Definitions.Select(d=>d.Split('|')[0]));
        internal static bool Handles(string n){return names.Contains(n);}
        internal static bool ReadOnly(string n){return n=="audio_transcribe" || n=="audio_analyze_edits";}
        static readonly CultureInfo inv=CultureInfo.InvariantCulture;
        const double Step=.01;
        sealed class Word {
            public int i;public double s,e;public string t;
            public object Result(){return new{i=i,s=s,e=e,t=t.Trim()};}
        }
        internal sealed class Cue {
            public string Id,Text,Secondary;public double Start,End;
            public object Result(){return new{id=Id,start=Start,end=End,text=Text,secondary=Secondary??""};}
        }
        sealed class Wave {
            public float[] Rms,Peak;public double Gate;
            public bool Quiet(int index){return Rms[index]<Gate;}
            public double[] Refine(double start,double end) {
                int a=Math.Max(0,(int)Math.Ceiling(start/Step)),b=Math.Min(Rms.Length,(int)Math.Floor(end/Step));
                while(a<b && Quiet(a))a++;while(b>a && Quiet(b-1))b--;
                if(b-a<3)return new[]{start,end};
                double first=Math.Max(start,a*Step-.035),last=Math.Min(end,b*Step+.07);
                return new[]{first-start>.06?first:start,end-last>.10?last:end};
            }
        }
        sealed class Analysis {
            public string Key,Id,Language;public Wave Levels;public List<Word> Words;public double Duration;
        }
        static readonly List<Analysis> cache=new List<Analysis>();
        static string Hash(string key){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","").ToLowerInvariant();}
        static string FileVersion(string path){var f=new FileInfo(path);return f.FullName+"|"+f.Length+"|"+f.LastWriteTimeUtc.Ticks;}
        static EditorProject Voice(EditorProject p,out string key) {
            var voice=new EditorProject{Fps=p.Fps,Clips=p.Clips.Select(c=>c.Copy()).ToList()};
            var mic=new HashSet<string>(p.Clips.SelectMany(c=>c.Attachments).Where(a=>a.Template.Type=="Audio").Select(a=>a.Template.Id));
            voice.Effects.Layers=p.Effects.Layers.Where(l=>mic.Contains(l.Id) && l.Volume>0).Select(EditorAttachment.CloneLayer).ToList();
            var signature=new StringBuilder();
            foreach(var c in voice.Clips) {signature.AppendLine(Json.Codec.Serialize(new object[]{FileVersion(c.File),c.Start,c.End,c.Speed,c.Volume}));c.Attachments.Clear();}
            foreach(var l in voice.Effects.Layers)signature.AppendLine(Json.Codec.Serialize(new object[]{FileVersion(l.File),l.Start,l.Duration,l.SourceStart,l.Rate,l.Volume,l.Fade}));
            key=Hash(signature.ToString());return voice;
        }
        static Wave Measure(string path){
            var rms=new List<float>();var peak=new List<float>();
            using(var f=new BinaryReader(File.OpenRead(path))){
                if(Encoding.ASCII.GetString(f.ReadBytes(4))!="RIFF")throw new InvalidDataException("无法读取 PCM 波形。");
                f.ReadUInt32();f.ReadBytes(4);
                while(f.BaseStream.Position+8<=f.BaseStream.Length){
                    string tag=Encoding.ASCII.GetString(f.ReadBytes(4));long size=f.ReadUInt32();
                    if(tag!="data"){f.BaseStream.Seek(size+(size%2),SeekOrigin.Current);continue;}
                    long remaining=Math.Min(size,f.BaseStream.Length-f.BaseStream.Position)/2;
                    while(remaining>0){int n=(int)Math.Min(160,remaining),max=0;double squares=0;
                        for(int j=0;j<n;j++){int sample=f.ReadInt16();max=Math.Max(max,Math.Abs(sample));squares+=(double)sample*sample;}
                        rms.Add((float)(20*Math.Log10(Math.Max(.00001,Math.Sqrt(squares/n)/32768))));
                        peak.Add((float)(20*Math.Log10(Math.Max(.00001,max/32768.0))));remaining-=n;
                    }break;
                }
            }
            if(rms.Count==0)throw new InvalidDataException("音轨没有可测量的采样。");
            var ordered=rms.OrderBy(v=>v).ToArray();
            return new Wave{Rms=rms.ToArray(),Peak=peak.ToArray(),Gate=Math.Min(-32,Math.Max(-54,ordered[ordered.Length/6]+10))};
        }
        static string Language(string value){
            string lang=(value??"auto").Trim().ToLowerInvariant().Split('-','_')[0];if(!Regex.IsMatch(lang,"^(auto|[a-z]{2,3})$"))throw new ArgumentException("无效的识别语言。");return lang;
        }
        static Analysis Analyze(EditorProject p,Map a,bool recognize,bool previous) {
            string key;var voice=Voice(p,out key);string requested=a.Str("analysisId");
            string lang=Language(a.Str("language","auto"));
            lock(cache){
                Analysis found=cache.LastOrDefault(v=>v.Key==key && (previous?requested=="" || v.Id==requested:v.Language==lang) && (!recognize || v.Words!=null));
                if(found!=null && !a.Flag("refresh"))return found;
            }
            if(previous){
                if(String.IsNullOrEmpty(requested))throw new ArgumentException("请先对当前时间线调用 audio_transcribe，并传入 analysisId。");
                lang=Language(requested.Split(':')[0]);
            }
            string id=lang+":"+Hash("whisper-tiny-q5_1/v1|"+lang+"|"+key);
            if(requested!="" && id!=requested)throw new ArgumentException("analysisId 与当前音轨不匹配，请重新转写。");
            string dir=Path.Combine(Path.GetTempPath(),"DogSC-SpeechMcp-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
            try {
                string audio=Path.Combine(dir,"mix.m4a"),wave=Path.Combine(dir,"pcm.wav");
                EditorRender.Export(voice,audio,delegate{});
                CaptureTools.Run("ffmpeg","-nostdin -v error -i "+EditorRender.Quote(audio)+" -vn -ac 1 -ar 16000 -c:a pcm_s16le "+EditorRender.Quote(wave),false);
                var result=new Analysis{Key=key,Language=lang,Id=id,Levels=Measure(wave),Duration=p.Duration};
                if(recognize) {
                    result.Words=new List<Word>();
                    if(result.Levels.Rms.Any(x=>x>=result.Levels.Gate)) {
                        var json=Json.Codec.DeserializeObject(WhisperCaptions.Timed(wave,lang)) as Map;
                        foreach(var row in json.Rows("transcription")){
                            string text=row.Str("text");if(String.IsNullOrWhiteSpace(text))continue;
                            var off=row.Obj("offsets");double s=Math.Max(0,off.Num("from",-1)/1000),e=Math.Min(p.Duration,off.Num("to",-1)/1000);
                            if(e<=s)continue;
                            foreach(var w in Pieces(row,text,s,e)){w.i=result.Words.Count;result.Words.Add(w);}
                        }
                    }
                }
                lock(cache){cache.RemoveAll(v=>v.Key==key && v.Language==lang && (result.Words!=null || v.Words==null));cache.Add(result);while(cache.Count>4)cache.RemoveAt(0);}
                return result;
            }finally{Directory.Delete(dir,true);}
        }
        static IEnumerable<Word> Pieces(Map row,string text,double s,double e){
            var fallback=new[]{new Word{s=s,e=e,t=text}};
            if(!Regex.IsMatch(text,@"[\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af]"))return fallback;
            var tokens=row.Rows("tokens").Where(t=>!t.Str("text").StartsWith("[_",StringComparison.Ordinal)).ToList();
            var parsed=new List<Word>();int offset=0;
            for(int i=0;i<tokens.Count;){
                int first=i++;string part=tokens[first].Str("text");
                if(part.IndexOf('\ufffd')>=0){
                    // Whisper BPE may write adjacent partial UTF-8 bytes in separate JSON strings.
                    // Recover those codepoints from the intact segment text and span their measured offsets.
                    while(i<tokens.Count && tokens[i].Str("text").IndexOf('\ufffd')>=0)i++;
                    int next=i==tokens.Count?text.Length:text.IndexOf(tokens[i].Str("text"),offset,StringComparison.Ordinal);
                    if(next<offset)return fallback;part=text.Substring(offset,next-offset);
                }
                if(offset+part.Length>text.Length || String.CompareOrdinal(text,offset,part,0,part.Length)!=0)return fallback;
                offset+=part.Length;double a=Math.Max(s,tokens[first].Obj("offsets").Num("from")/1000),b=Math.Min(e,tokens[i-1].Obj("offsets").Num("to")/1000);
                if(b<=a){if(parsed.Count==0)return fallback;parsed[parsed.Count-1].t+=part;}
                else if(part.Length>0)parsed.Add(new Word{s=a,e=b,t=part});
            }
            return offset==text.Length && parsed.Count>0?(IEnumerable<Word>)parsed:fallback;
        }
        internal static List<Cue> Read(EffectsSettings fx){
            string srt=Source(fx);EffectsRender.ValidateCaptions(srt);var cues=new List<Cue>();
            foreach(var block in Regex.Split(srt.Trim().Replace("\r\n","\n"),@"\n[ \t]*\n+")){
                var rows=block.Split('\n');int k=Array.FindIndex(rows,s=>s.Contains("-->"));if(k<0)continue;
                var pair=rows[k].Split(new[]{"-->"},StringSplitOptions.None);
                Func<string,double> sec=s=>TimeSpan.Parse(s.Trim().Split(' ')[0].Replace(',','.'),inv).TotalSeconds;
                cues.Add(new Cue{Id=(cues.Count+1).ToString(inv),Start=sec(pair[0]),End=sec(pair[1]),Text=rows[k+1],Secondary=String.Join("\n",rows.Skip(k+2))});
            }return cues;
        }
        static string Source(EffectsSettings fx){return !String.IsNullOrWhiteSpace(fx.SubtitleText)?fx.SubtitleText:File.Exists(fx.SubtitleFile)?File.ReadAllText(fx.SubtitleFile):"";}
        internal static object Subtitles(EffectsSettings fx,string format){
            if(format=="srt")return Source(fx);if(format!="cues")throw new ArgumentException("format 应为 srt 或 cues。");
            return new{cues=Read(fx).Select(c=>c.Result()).ToArray()};
        }
        static void Write(EffectsSettings fx,List<Cue> cues) {
            var srt=new StringBuilder();foreach(var c in cues){
                srt.AppendLine(c.Id).AppendLine(EffectsRender.SrtTime(c.Start)+" --> "+EffectsRender.SrtTime(c.End)).AppendLine(c.Text);
                if(!String.IsNullOrEmpty(c.Secondary))srt.AppendLine(c.Secondary);srt.AppendLine();
            }
            EffectsRender.ValidateCaptions(srt.ToString());fx.SubtitleText=srt.ToString();fx.SubtitleFile="";
        }
        static List<Map> Rows(Map a){
            var rows=a.Get("cues") as object[];
            if(rows==null || rows.Length==0 || rows.Any(r=>!(r is Map)))throw new ArgumentException("cues 应包含字幕对象。");return rows.Cast<Map>().ToList();
        }
        static string Editable(Map patch,string name,bool empty){
            string text=patch.Get(name) as string;if(text==null || (!empty && String.IsNullOrWhiteSpace(text)) || Regex.IsMatch(text,@"\r?\n[ \t]*\r?\n"))throw new ArgumentException("字幕文字为空或含有空白分段。");return text.Trim();
        }
        static string Sentence(List<Word> words,int from,int to){return String.Concat(words.Skip(from).Take(to-from+1).Select(w=>w.t)).Trim();}
        static List<Map> Phrases(Analysis a){
            var list=new List<Map>();int from=0;
            for(int i=0;i<a.Words.Count;i++)if(i==a.Words.Count-1 || Regex.IsMatch(a.Words[i].t,@"[.!?。？！][”’]?\s*$") || a.Words[i+1].s-a.Words[i].e>.65){
                list.Add(new Map{{"start",a.Words[from].s},{"end",a.Words[i].e},{"text",Sentence(a.Words,from,i)},{"from",from},{"to",i}});from=i+1;
            }return list;
        }
        static object FromWords(EditorProject p,Map args){
            var analysis=Analyze(p,args,true,true);var rows=Rows(args);var cues=new List<Cue>();int previous=-1;
            foreach(var row in rows){
                if(row.Keys.Except(new[]{"from","to","text","secondary","start","end","holdToNext"}).Any() ||
                    (row.ContainsKey("start") && Double.IsNaN(row.Num("start",Double.NaN))) ||
                    (row.ContainsKey("end") && Double.IsNaN(row.Num("end",Double.NaN))) ||
                    (row.ContainsKey("holdToNext") && !(row.Get("holdToNext") is bool)))throw new ArgumentException("字幕范围包含无效字段或时间。");
                double a=row.Num("from",-1),b=row.Num("to",-1);
                if(a!=Math.Floor(a)||b!=Math.Floor(b)||a<=previous||b<a||b>=analysis.Words.Count)throw new ArgumentException("字词索引越界、重复或顺序错误。");
                previous=(int)b;var edge=analysis.Levels.Refine(analysis.Words[(int)a].s,analysis.Words[(int)b].e);
                cues.Add(new Cue{Id=(cues.Count+1).ToString(inv),Start=row.Num("start",edge[0]),End=row.Num("end",edge[1]),
                    Text=row.ContainsKey("text")?Editable(row,"text",false):Sentence(analysis.Words,(int)a,(int)b),Secondary=row.ContainsKey("secondary")?Editable(row,"secondary",true):""});
            }
            for(int i=0;i<cues.Count;i++){
                var c=cues[i];if(i+1<cues.Count && rows[i].Flag("holdToNext") && !rows[i].ContainsKey("end"))c.End=cues[i+1].Start;
                if(c.Start<0 || c.End>p.Duration+.0005 || c.End-c.Start<.0005 || (i>0 && c.Start<cues[i-1].End-.0005))throw new ArgumentException("字幕起止时间不在时间线内或相互重叠。");
            }
            var gaps=cues.Skip(1).Select((c,i)=>new{previousId=cues[i].Id,nextId=c.Id,start=cues[i].End,end=c.Start,duration=c.Start-cues[i].End,durationFrames=(c.Start-cues[i].End)*p.Fps}).Where(g=>g.duration>.001).ToArray();
            Write(p.Effects,cues);return new{count=cues.Count,analysisId=analysis.Id,videoFrameRate=p.Fps,gaps=gaps,cueTimes=cues.Select(c=>c.Result()).ToArray()};
        }
        static object AnalyzeEdits(EditorProject p,Analysis a,Map args){
            double from=args.Num("from"),to=Math.Min(a.Duration,Math.Min(from+300,args.Num("to",from+180)));if(from<0||to<=from)throw new ArgumentException("请指定有效的输出时间范围。");
            int lo=Math.Max(0,(int)Math.Floor(from/Step)),hi=Math.Min(a.Levels.Rms.Length,(int)Math.Ceiling(to/Step));
            var pauses=new List<object>();var bins=new List<object>();
            for(int i=lo;i<hi;){if(!a.Levels.Quiet(i)){i++;continue;}int j=i+1;while(j<hi && a.Levels.Quiet(j))j++;
                if(j-i>=22){double s=Math.Max(from,i*Step),e=Math.Min(to,j*Step);pauses.Add(new{id="q"+i,start=s,end=e,duration=e-s,suggestedStart=s+.06,suggestedEnd=e-.06});}i=j;}
            if(args.Flag("includeWaveform")){
                int stride=Math.Max(1,(hi-lo+399)/400);
                for(int i=lo;i<hi;i+=stride){int n=Math.Min(stride,hi-i);float max=-100;double sum=0;
                    for(int j=i;j<i+n;j++){max=Math.Max(max,a.Levels.Peak[j]);sum+=Math.Pow(10,a.Levels.Rms[j]/10);}
                    bins.Add(new{start=i*Step,end=Math.Min(to,(i+n)*Step),peakDbFS=max,rmsDbFS=10*Math.Log10(sum/n)});}
            }
            var joins=new List<object>();double t=0;
            foreach(var clip in p.Clips.Take(p.Clips.Count-1)){t+=clip.Duration;if(t<from||t>to)continue;
                int k=Math.Min(a.Levels.Rms.Length,(int)Math.Round(t/Step)),left=k,right=k;
                while(left>0&&a.Levels.Quiet(left-1))left--;while(right<a.Levels.Rms.Length&&a.Levels.Quiet(right))right++;
                joins.Add(new{time=t,leftQuietFrames=(k-left)*Step*p.Fps,rightQuietFrames=(right-k)*Step*p.Fps});}
            return new{analysisId=a.Id,from=from,to=to,videoFrameRate=p.Fps,measurementStep=Step,quietThresholdDbFS=a.Levels.Gate,
                pauses=pauses,joins=joins,waveform=bins,utterances=Phrases(a).Where(r=>r.Num("start")<to && r.Num("end")>from).ToArray(),
                words=args.Flag("includeWords")?a.Words.Where(w=>w.s<to&&w.e>from).Select(w=>w.Result()).ToArray():new object[0]};
        }
        internal static object Call(EditorProject p,string name,Map args){
            if(name=="audio_transcribe" || name=="audio_analyze_edits"){
                var a=Analyze(p,args,true,false);
                if(name=="audio_analyze_edits")return AnalyzeEdits(p,a,args);
                return new{analysisId=a.Id,videoFrameRate=p.Fps,phrases=Phrases(a),words=a.Words.Select(w=>w.Result()).ToArray(),engine="whisper.cpp",timebase="output seconds"};
            }
            if(name=="subtitles_set_from_words")return FromWords(p,args);
            var cues=Read(p.Effects);
            if(name=="subtitles_update_text"){
                var used=new HashSet<string>();foreach(var row in Rows(args)){
                    string id=row.Str("id");var c=cues.FirstOrDefault(v=>v.Id==id);
                    if(c==null || !used.Add(id) || row.Keys.Except(new[]{"id","text","secondary"}).Any() || row.Count<2)throw new ArgumentException("每条更正必须有唯一的现有字幕 ID 和文字字段。");
                    if(row.ContainsKey("text"))c.Text=Editable(row,"text",false);
                    if(row.ContainsKey("secondary"))c.Secondary=Editable(row,"secondary",true);
                }
            }else if(name=="subtitles_align_to_speech"){
                if(cues.Count!=0){var audio=Analyze(p,args,false,false);foreach(var c in cues){
                    var edge=audio.Levels.Refine(c.Start,c.End);c.Start=edge[0];c.End=edge[1];}}
            }else throw new ArgumentException("未知的语音操作。");
            Write(p.Effects,cues);return new{count=cues.Count,cues=cues.Select(c=>c.Result()).ToArray()};
        }
    }
}
