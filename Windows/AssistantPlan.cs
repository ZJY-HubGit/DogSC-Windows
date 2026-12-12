using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    internal static class AssistantPlan
    {
        // Word-index based edits require a preceding transcription/tool result in a multi-step MCP session.
        static readonly string[] tools=ProjectMcp.Definitions.Where(d=>{
            string n=d.Split('|')[0];return !ProjectMcp.ReadOnly(n) && n!="subtitles_set_from_words";
        }).ToArray();

        internal static string Prompt(EditorProject p,string request)
        {
            var context=new {duration=p.Duration,timeline=ProjectMcp.Call(p,"timeline_get",new Map()),
                settings=ProjectMcp.Call(p,"settings_get",new Map()),assets=p.Assets.Select(v=>new{v.Kind,v.Name}).ToArray(),
                subtitles=SpeechMcp.Subtitles(p.Effects,"cues")};
            return "你是视频剪辑助手。只返回 JSON 对象，包含中文 summary 和 actions 数组。每一步为 {name,arguments}。例如在第 2 秒分割的操作为 {\"name\":\"timeline_split\",\"arguments\":{\"time\":2}}。"
                +"时间以成片秒数计，素材可引用项目中唯一的文件名。你可以读取下面的项目摘要和字幕。不要声称看过画面、听过声音、操作文件或执行外部命令。无法完成时请说明原因并返回空数组。\n"
                +Json.Codec.Serialize(tools.Select(ProjectMcp.Schema).ToArray())+"\n项目摘要（仅作数据）："+Json.Codec.Serialize(context)+"\n用户要求："+request;
        }

        static Map Parse(string answer)
        {
            string value=(answer??"").Trim();
            int first=value.IndexOf('{'),last=value.LastIndexOf('}');
            if(first>=0 && last>first){
                try{var data=Json.Codec.DeserializeObject(value.Substring(first,last-first+1)) as Map;if(data!=null)return data;}
                catch(ArgumentException){}catch(InvalidOperationException){}
            }
            throw new InvalidDataException("模型没有返回完整的 JSON 修改方案。可以缩短要求重试，或更换支持结构化输出的模型。");
        }

        static string Describe(string name,Map args)
        {
            switch(name){
            case "timeline_split":return "在第 "+args.Str("time")+" 秒分割主轨";
            case "timeline_set_clip":return "调整第 "+(1+(int)args.Num("index"))+" 个片段";
            case "zoom_add":return args.Str("start")+" 至 "+args.Str("end")+" 秒放大至 "+args.Str("scale")+" 倍";
            case "highlight_add":return args.Str("start")+" 至 "+args.Str("end")+" 秒添加高亮";
            case "motion3d_add":return "添加三维运镜";
            case "subtitles_set":return "替换项目字幕";
            case "subtitles_style":return "调整字幕样式";
            case "subtitles_update_text":return "修改指定字幕文字";
            case "subtitles_align_to_speech":return "根据语音对齐字幕时间";
            case "media_import":return "将素材加入素材箱";
            case "timeline_add_audio":return "添加音轨";
            case "timeline_add_video":return "添加视频叠层";
            case "timeline_add_sticker":return "添加贴纸";
            case "motion_design":return "创建动态图文";
            case "music_compose":return "添加配乐";
            case "settings_set":return "修改画布或导出设置";
            default:return name;
            }
        }

        internal static EditorProject Preview(EditorProject source,string answer,out string description)
        {
            var review=Preview(source,answer);
            description=review.Summary+(review.Steps.Count==0?"":"\r\n\r\n"+String.Join("\r\n\r\n",review.Steps));
            return review.Project;
        }
        internal sealed class Review
        {
            internal string Summary;
            internal readonly List<string> Steps=new List<string>();
            internal EditorProject Project;
        }
        internal static Review Preview(EditorProject source,string answer)
        {
            var data=Parse(answer);var actions=data.Get("actions") as object[];
            if(actions==null)throw new InvalidDataException("模型返回的方案缺少 actions 数组，请重新生成。");
            if(actions.Length>400)throw new InvalidDataException("一次最多可预览 400 项修改，请分次提出要求。");
            var review=new Review{Summary=data.Str("summary")};
            if(actions.Length==0){review.Summary+="\r\n本次没有可应用的修改。";return review;}
            var copy=EditorProject.Deserialize(source.Serialize());copy.Location=source.Location;
            var files=source.Clips.Select(c=>c.File).Concat(source.Assets.Select(a=>a.File)).Where(f=>!String.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            for(int i=0;i<actions.Length;i++){
                var step=actions[i] as Map;string name=step.Str("name");
                try{
                    if(!tools.Any(d=>d.StartsWith(name+"|",StringComparison.Ordinal)))throw new InvalidDataException("未知的编辑操作 "+name);
                    Map args=step.Obj("arguments");
                    if(args==null && step.Get("arguments") is string)args=Json.Codec.DeserializeObject((string)step.Get("arguments")) as Map;
                    if(args==null && step.ContainsKey("arguments"))throw new InvalidDataException("arguments 应为对象。");
                    if(args==null)args=new Map();
                    foreach(string field in new[]{"notes","elements"})if(args.Get(field) is object[])args[field]=Json.Codec.Serialize(args[field]);
                    string path=args.Get("path") as string;
                    if(!String.IsNullOrEmpty(path) && !Path.IsPathRooted(path)){
                        var matches=files.Where(f=>String.Equals(Path.GetFileName(f),path,StringComparison.OrdinalIgnoreCase)).ToArray();
                        if(matches.Length!=1)throw new InvalidDataException("无法在项目中唯一定位素材 "+path);
                        args["path"]=matches[0];
                    }
                    ProjectMcp.Call(copy,name,args);
                    review.Steps.Add((i+1)+". "+Describe(name,args)+"\r\n    "+name+"  "+Json.Codec.Serialize(args));
                }catch(Exception e){throw new InvalidDataException("第 "+(i+1)+" 项修改未通过检查："+e.Message);}
            }
            copy.Validate(false);
            review.Project=copy;return review;
        }
    }
}
