using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Serialization;

namespace DogSC
{
    public class EditorAsset
    {
        public string File, Kind, Name;
        internal static string Infer(string path)
        {
            switch(Path.GetExtension(path).ToLowerInvariant()) {
                case ".mp4": case ".mkv": case ".mov": case ".avi": case ".webm": case ".m4v": case ".ts": case ".mts": case ".wmv":return "Video";
                case ".wav": case ".mp3": case ".aac": case ".m4a": case ".flac": case ".ogg": case ".wma": case ".opus": case ".aiff":case ".aif":case ".caf":return "Audio";
                case ".png": case ".jpg": case ".jpeg": case ".heic": case ".avif": case ".gif": case ".webp": case ".bmp": case ".tif": case ".tiff": return "Image";
                case ".riv": case ".dmhtml": case ".html": case ".htm":return "Motion";
                default:throw new InvalidDataException("无法确定素材类型："+Path.GetFileName(path));
            }
        }
    }
    public class EditorAttachment
    {
        public EffectLayer Template = new EffectLayer();
        [XmlIgnore] public string InsertAfter;
        public double Lower, Upper, SourceOffset, Scale = 1;
        public EditorAttachment Copy() {
            var clone = (EditorAttachment)MemberwiseClone();
            clone.InsertAfter=Template.Id; clone.Template = CloneLayer(Template); clone.Template.Id = Guid.NewGuid().ToString("N"); return clone;
        }
        internal static EffectLayer CloneLayer(EffectLayer source) {
            var clone = new EffectLayer();
            foreach (var p in typeof(EffectLayer).GetProperties().Where(p=>p.CanRead && p.CanWrite)) p.SetValue(clone,p.GetValue(source,null),null);
            return clone;
        }
    }
    public class EditorClip
    {
        public string File;
        public string PointerFile;
        public double Start, End, Speed = 1, Volume = 1;
        public double PointerTrackOffset,PointerTrackScale=1;
        public string DetachedAudioId;
        public double LinkedVolume = 1;
        public double CropLeft, CropRight, CropTop, CropBottom;
        public List<EditorAttachment> Attachments = new List<EditorAttachment>();
        public List<double> SourceMarkers = new List<double>();
        public double Duration { get { return (End - Start) / Speed; } }
        public EditorClip Copy() {
            var copy = (EditorClip)MemberwiseClone();
            copy.Attachments = Attachments.Select(l=>l.Copy()).ToList(); copy.SourceMarkers = new List<double>(SourceMarkers); return copy;
        }
    }

    public class EditorProject
    {
        public List<EditorClip> Clips = new List<EditorClip>();
        public List<EditorAsset> Assets = new List<EditorAsset>();
        public bool LibraryInitialized;
        public EffectsSettings Effects = new EffectsSettings();
        public List<double> Markers = new List<double>();
        public int Height, Fps = 30;
        public string VideoCodec = "h264", Quality = "high";
        public double CanvasAspect;
        [XmlIgnore] public string Location;
        [XmlIgnore] internal string LoadedHash;
        [XmlIgnore] private HashSet<string> priorLinks = new HashSet<string>();
        public double Duration { get { return Clips.Sum(c => c.Duration); } }
        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(EditorProject));

        public string Serialize()
        {
            using (StringWriter writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture))
            {
                Serializer.Serialize(writer, this);
                return writer.ToString();
            }
        }

        public static EditorProject Deserialize(string xml)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 32 * 1024 * 1024 };
            using (var input = new StringReader(xml))
            using (var reader = XmlReader.Create(input, settings))
                return (EditorProject)Serializer.Deserialize(reader);
        }

        public static EditorProject Load(string file)
        {
            file = Path.GetFullPath(file);
            byte[] content = System.IO.File.ReadAllBytes(file);
            EditorProject result;
            using (var bytes = new MemoryStream(content))
            using (var reader = new StreamReader(bytes, Encoding.UTF8, true)) result = Deserialize(reader.ReadToEnd());
            string folder = Path.GetDirectoryName(file);
            foreach (EditorClip clip in result.Clips) {
                clip.File = Path.GetFullPath(Path.Combine(folder, clip.File));
                if (!String.IsNullOrWhiteSpace(clip.PointerFile)) clip.PointerFile = Path.GetFullPath(Path.Combine(folder, clip.PointerFile));
            }
            result.MapEffectPaths(path => Path.GetFullPath(Path.Combine(folder, path)));
            result.Location = file;
            result.LoadedHash = Hash(content);
            result.Validate(false);
            return result;
        }

        public void Attach(EditorClip clip, EffectLayer layer, double clipTime)
        {
            double lower = clip.Start + (layer.Start - clipTime) * clip.Speed;
            double scale = layer.Rate / clip.Speed;
            clip.Attachments.Add(new EditorAttachment { Template = EditorAttachment.CloneLayer(layer),
                Lower = lower, Upper = lower + layer.Duration * clip.Speed, Scale = scale, SourceOffset = layer.SourceStart - lower * scale });
            Effects.Layers.Add(layer);
        }

        public void CaptureTimelineLinks()
        {
            priorLinks = new HashSet<string>(Clips.SelectMany(c=>c.Attachments).Select(l=>l.Template.Id));
            // Old projects store output markers only. Anchor them to media on first edit.
            if (Clips.All(c=>c.SourceMarkers.Count==0)) {
                double start=0;
                for(int i=0;i<Clips.Count;i++) {
                    var c=Clips[i]; double end=start+c.Duration;
                    foreach(double m in Markers.Where(m=>m>=start && (m<end || (i==Clips.Count-1 && m==end)))) c.SourceMarkers.Add(c.Start+(m-start)*c.Speed);
                    start=end;
                }
            }
            var visible = Effects.Layers.ToDictionary(l=>l.Id);
            double t=0;
            foreach (var clip in Clips) {
                for (int i=clip.Attachments.Count-1;i>=0;i--) {
                    var a=clip.Attachments[i]; EffectLayer layer;
                    double lower=Math.Max(clip.Start,a.Lower), upper=Math.Min(clip.End,a.Upper);
                    if (!visible.TryGetValue(a.Template.Id,out layer)) {
                        if(upper>lower)clip.Attachments.RemoveAt(i);
                        continue;
                    }
                    // User changes to a linked track's timing turn it into an independent layer.
                    if(Math.Abs(layer.Start-(t+(lower-clip.Start)/clip.Speed))>.001 || Math.Abs(layer.Rate-a.Scale*clip.Speed)>.001 ||
                        Math.Abs(layer.Duration-(upper-lower)/clip.Speed)>.001 || Math.Abs(layer.SourceStart-(a.SourceOffset+lower*a.Scale))>.001) {
                        priorLinks.Remove(a.Template.Id); clip.Attachments.RemoveAt(i); continue;
                    }
                    a.Template=EditorAttachment.CloneLayer(layer);
                }
                t+=clip.Duration;
            }
        }
        public void RebuildTimelineLinks()
        {
            var replacements = new Dictionary<string,EffectLayer>();
            var extra = new Dictionary<string,List<EffectLayer>>();
            var marks = new List<double>();
            double t=0;
            foreach (var clip in Clips) {
                foreach(double source in clip.SourceMarkers.Where(v=>v>=clip.Start && v<=clip.End))marks.Add(t+(source-clip.Start)/clip.Speed);
                foreach(var a in clip.Attachments) {
                    double from=Math.Max(clip.Start,a.Lower),to=Math.Min(clip.End,a.Upper); if(to<=from)continue;
                    var l=EditorAttachment.CloneLayer(a.Template);
                    l.Start=t+(from-clip.Start)/clip.Speed; l.Duration=(to-from)/clip.Speed;
                    l.SourceStart=Math.Max(0,a.SourceOffset+from*a.Scale);l.Rate=a.Scale*clip.Speed;replacements[l.Id]=l;
                    if(a.InsertAfter!=null){List<EffectLayer> list;if(!extra.TryGetValue(a.InsertAfter,out list))extra[a.InsertAfter]=list=new List<EffectLayer>();list.Add(l);a.InsertAfter=null;}
                }
                t+=clip.Duration;
            }
            var ordered=new List<EffectLayer>();
            foreach(var current in Effects.Layers) {
                EffectLayer replace;
                if(replacements.TryGetValue(current.Id,out replace)){ordered.Add(replace);replacements.Remove(current.Id);}
                else if(!priorLinks.Contains(current.Id))ordered.Add(current);
                List<EffectLayer> copies;if(extra.TryGetValue(current.Id,out copies))foreach(var l in copies){ordered.Add(l);replacements.Remove(l.Id);}
            }
            ordered.AddRange(replacements.Values);Effects.Layers=ordered; Markers=marks.Distinct().OrderBy(v=>v).ToList();priorLinks.Clear();
        }

        public void Validate(bool requireClips)
        {
            if (Fps != 30 && Fps != 60) throw new InvalidDataException("帧率须为 30 或 60 FPS");
            if (Height != 0 && Height != 720 && Height != 1080 && Height != 1440 && Height != 2160) throw new InvalidDataException("输出分辨率无效");
            if (!(CanvasAspect >= 0 && CanvasAspect <= 8)) throw new InvalidDataException("画布宽高比无效");
            if ((VideoCodec != "h264" && VideoCodec != "hevc") || (Quality != "compact" && Quality != "high" && Quality != "maximum")) throw new InvalidDataException("视频编码或质量选项无效");
            if (Clips == null || (requireClips && Clips.Count == 0)) throw new InvalidDataException("请先加入视频片段");
            foreach (EditorClip clip in Clips)
            {
                if (clip == null || String.IsNullOrEmpty(clip.File) || !(clip.End > clip.Start && clip.Start >= 0 && clip.End <= 604800) ||
                    !(clip.Speed >= 0.125 && clip.Speed <= 100 && clip.Volume >= 0 && clip.Volume <= 4) ||
                    !(clip.CropLeft >= 0 && clip.CropRight >= 0 && clip.CropLeft + clip.CropRight <= 95 && clip.CropTop >= 0 && clip.CropBottom >= 0 && clip.CropTop + clip.CropBottom <= 95))
                    throw new InvalidDataException("片段路径、时间、倍速或音量无效");
            }
        }

        internal static string Relativize(string file, string folder)
        {
            var root = new Uri(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar);
            var target = new Uri(Path.GetFullPath(file));
            var relative = root.MakeRelativeUri(target);
            return relative.IsAbsoluteUri ? file : Uri.UnescapeDataString(relative.ToString()).Replace('/', Path.DirectorySeparatorChar);
        }

        private void MapEffectPaths(Func<string,string> map)
        {
            if (Effects == null) Effects = new EffectsSettings();
            foreach (var layer in Effects.Layers) if (!String.IsNullOrEmpty(layer.File)) layer.File = map(layer.File);
            foreach (var link in Clips.SelectMany(c=>c.Attachments)) if (!String.IsNullOrEmpty(link.Template.File)) link.Template.File=map(link.Template.File);
            if (!String.IsNullOrEmpty(Effects.BackgroundFile)) Effects.BackgroundFile = map(Effects.BackgroundFile);
            if (!String.IsNullOrEmpty(Effects.SubtitleFile)) Effects.SubtitleFile = map(Effects.SubtitleFile);
            foreach(var asset in Assets)if(!String.IsNullOrWhiteSpace(asset.File))asset.File=map(asset.File);
        }
        public EditorAsset RememberAsset(string file,string kind=null,string displayName=null)
        {
            file=Path.GetFullPath(file);
            var existing=Assets.FirstOrDefault(a=>String.Equals(a.File,file,StringComparison.OrdinalIgnoreCase));
            if(existing!=null)return existing;
            var asset=new EditorAsset { File=file,Kind=kind??EditorAsset.Infer(file),Name=String.IsNullOrWhiteSpace(displayName)?Path.GetFileName(file):displayName };
            Assets.Add(asset);return asset;
        }

        static string Hash(byte[] content)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(content)).Replace("-", "");
        }

        public void Save(string file)
        {
            Validate(false);
            file = Path.GetFullPath(file);
            string folder = Path.GetDirectoryName(file);
            EditorProject copy = Deserialize(Serialize());
            foreach (EditorClip clip in copy.Clips) {
                clip.File = Relativize(clip.File, folder);
                if (!String.IsNullOrWhiteSpace(clip.PointerFile)) clip.PointerFile = Relativize(clip.PointerFile, folder);
            }
            copy.MapEffectPaths(path => Relativize(path, folder));
            string temporary = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var writer = new StreamWriter(temporary, false, new System.Text.UTF8Encoding(false)))
                    Serializer.Serialize(writer, copy);
                using (var gate = new Mutex(false, @"Local\DogSCProject" + Hash(Encoding.UTF8.GetBytes(file.ToUpperInvariant()))))
                {
                    try { if (!gate.WaitOne(5000)) throw new IOException("另一个窗口正在保存项目，请稍后重试。"); }
                    catch (AbandonedMutexException) {}
                    try
                    {
                        bool exists = System.IO.File.Exists(file);
                        if (LoadedHash != null && String.Equals(Location, file, StringComparison.OrdinalIgnoreCase) &&
                            (!exists || Hash(System.IO.File.ReadAllBytes(file)) != LoadedHash))
                            throw new IOException("项目已在另一个窗口或 MCP 中更改。请另存为副本，或重新打开项目以载入最新修改。");
                        string nextHash = Hash(System.IO.File.ReadAllBytes(temporary));
                        if (exists) System.IO.File.Replace(temporary, file, null);
                        else System.IO.File.Move(temporary, file);
                        Location = file; LoadedHash = nextHash;
                    }
                    finally { gate.ReleaseMutex(); }
                }
            }
            finally { if (System.IO.File.Exists(temporary)) System.IO.File.Delete(temporary); }
        }
    }
}
