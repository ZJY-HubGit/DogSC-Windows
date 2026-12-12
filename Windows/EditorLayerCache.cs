using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DogSC
{
    // Bounded, disposable preview proxies. Final export uses its requested dimensions and frame rate.
    internal sealed class EditorLayerCache : IDisposable
    {
        const int Fps=12,FramesPerChunk=24,MaxEntries=12;
        const long MaxPixels=18000000,MaxAudioBytes=140*1024*1024;
        readonly SemaphoreSlim slots=new SemaphoreSlim(2);
        readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
        readonly Dictionary<string,Entry> entries=new Dictionary<string,Entry>();
        readonly Dictionary<string,Stamp> stamps=new Dictionary<string,Stamp>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> wanted=new HashSet<string>();
        long sequence;
        bool disposed;
        public event Action Changed;
        public event Action<string> Failed;
        sealed class Entry {
            public CancellationTokenSource Job=new CancellationTokenSource();
            public BitmapSource[] Frames;
            public string AudioFile,Folder;
            public long Touched,Bytes,Pixels;
            public int RequestedFrame;
            public bool Done;
        }
        sealed class Stamp { public string Id;public DateTime Checked; }
        static void RemoveFolder(string folder){
            if(String.IsNullOrEmpty(folder))return;
            try{if(Directory.Exists(folder))Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        string Revision(string file){
            if(String.IsNullOrWhiteSpace(file))return "";
            Stamp s;DateTime now=DateTime.UtcNow;
            if(stamps.TryGetValue(file,out s) && now-s.Checked<TimeSpan.FromSeconds(1))return s.Id;
            var info=new FileInfo(file);
            string key=info.Exists?file+":"+info.Length+":"+info.LastWriteTimeUtc.Ticks:file;
            stamps[file]=new Stamp{Id=key,Checked=now};return key;
        }
        Entry Get(string key,Func<Entry,CancellationToken,Task> run)
        {
            wanted.Add(key);Entry e;
            if(!entries.TryGetValue(key,out e)){
                e=new Entry {Folder=Path.Combine(Path.GetTempPath(),"dogsc-live-"+Guid.NewGuid().ToString("N"))};
                entries.Add(key,e);Start(e,run);
            }
            e.Touched=++sequence;return e;
        }
        async void Start(Entry entry,Func<Entry,CancellationToken,Task> run){
            var token=entry.Job.Token;bool held=false;
            try{
                await slots.WaitAsync(token);held=true;
                await Task.Run(async delegate{token.ThrowIfCancellationRequested();Directory.CreateDirectory(entry.Folder);await run(entry,token).ConfigureAwait(false);},token);
                if(!token.IsCancellationRequested && !disposed){entry.Done=true;if(Changed!=null)Changed();}
            }catch(OperationCanceledException){}
            catch(Exception ex){if(!token.IsCancellationRequested && !disposed){entry.Done=true;if(Failed!=null)Failed(ex.GetBaseException().Message);}}
            finally {if(held)slots.Release();if(token.IsCancellationRequested || entry.Frames!=null || entry.AudioFile==null)RemoveFolder(entry.Folder);
                entry.Job.Dispose();entry.Job=null;}
        }
        public void BeginPass(){wanted.Clear();}
        void Drop(string key){
            Entry e=entries[key];entries.Remove(key);
            if(e.Job!=null)e.Job.Cancel();else RemoveFolder(e.Folder);
        }
        public void EndPass(){
            if(disposed || entries.Count==0)return;
            foreach(string key in entries.Where(kv=>!kv.Value.Done && !wanted.Contains(kv.Key)).Select(kv=>kv.Key).ToArray())Drop(key);
            long pixels=entries.Values.Sum(e=>e.Pixels),bytes=entries.Values.Sum(e=>e.Bytes);
            if(entries.Count<=MaxEntries && pixels<=MaxPixels && bytes<=MaxAudioBytes)return;
            foreach(var kv in entries.OrderBy(kv=>kv.Value.Touched).ToArray()){
                if(entries.Count<=MaxEntries && pixels<=MaxPixels && bytes<=MaxAudioBytes)break;
                if(wanted.Contains(kv.Key))continue;pixels-=kv.Value.Pixels;bytes-=kv.Value.Bytes;Drop(kv.Key);
            }
        }
        public string Audio(EffectLayer layer){
            string notes=layer.Notes,source=layer.File;
            if(disposed || layer.Volume<=0 || (layer.Type=="Motion" && (String.IsNullOrWhiteSpace(source)||Path.GetExtension(source).Equals(".riv",StringComparison.OrdinalIgnoreCase))))return null;
            string key="audio|"+Revision(source)+"|"+notes;
            var entry=Get(key,async delegate(Entry e,CancellationToken token){
                string path=Path.Combine(e.Folder,"preview.wav");
                bool written;
                if(!String.IsNullOrWhiteSpace(notes)){GeneratedAudio.Write(notes,path,token);written=true;}
                else{written=MotionScore.Write(source,path,token);}
                token.ThrowIfCancellationRequested();
                if(written){long length=new FileInfo(path).Length;await dispatcher.InvokeAsync(delegate{if(!token.IsCancellationRequested){e.AudioFile=path;e.Bytes=length;}});}
            });
            return entry.AudioFile;
        }
        public BitmapSource Motion(EffectLayer layer,double local,double seconds,double ratio,bool playing){
            if(disposed || local<0 || seconds<=0)return null;
            int width=ratio>=1?400:Math.Max(32,(int)(400*ratio)),height=ratio>=1?Math.Max(32,(int)(400/ratio)):400;
            int frame=(int)Math.Floor(local*Fps+.00001),chunk=frame/FramesPerChunk;
            int total=Math.Max(1,(int)Math.Ceiling(seconds*Fps));
            string variant="motion|"+Revision(layer.File)+"|"+layer.Parameters+"|"+layer.SourceStart+"|"+layer.Rate+"|"+width+"x"+height+"|"+total+"|";
            Func<int,Entry> request=delegate(int part){
                int first=part*FramesPerChunk,count=Math.Min(FramesPerChunk,total-first);
                if(count<=0)return null;
                return Get(variant+part,async delegate(Entry e,CancellationToken token){
                    var data=new BitmapSource[count];
                    await dispatcher.InvokeAsync(delegate{e.Frames=data;});
                    MotionBrowser.PreviewFrames(layer,e.Folder,width,height,layer.SourceStart+first*layer.Rate/Fps,count,Fps,delegate(int i,byte[] png){
                        token.ThrowIfCancellationRequested();BitmapSource image;
                        using(var s=new MemoryStream(png)){var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.StreamSource=s;b.EndInit();b.Freeze();image=b;}
                        dispatcher.Invoke(delegate{if(!token.IsCancellationRequested){data[i]=image;e.Pixels+=(long)image.PixelWidth*image.PixelHeight;if((i==0 || i==e.RequestedFrame) && Changed!=null)Changed();}});
                    },token);
                });
            };
            Entry active=request(chunk);
            if(active!=null)active.RequestedFrame=frame%FramesPerChunk;
            if(playing && active!=null && active.Frames!=null && active.Frames[0]!=null && frame%FramesPerChunk>=FramesPerChunk/3)request(chunk+1);
            if(active==null || active.Frames==null)return null;
            int idx=Math.Min(active.Frames.Length-1,frame%FramesPerChunk);
            while(idx>0 && active.Frames[idx]==null)idx--;
            return active.Frames[idx];
        }
        public void CancelJobs(){wanted.Clear();EndPass();}
        public void Dispose(){if(disposed)return;disposed=true;foreach(string key in entries.Keys.ToArray())Drop(key);stamps.Clear();}
    }
}
