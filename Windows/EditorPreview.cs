using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace DogSC
{
    internal sealed class EditorPreview : Viewbox
    {
        readonly Canvas canvas=new Canvas {Width=640,Height=360,ClipToBounds=true};
        readonly Canvas viewport=new Canvas {ClipToBounds=true,Background=Brushes.Black};
        readonly Canvas sourceFrame=new Canvas {ClipToBounds=true,Background=Brushes.Black};
        readonly MediaElement primary;
        readonly LoopingWallpaper wallpaper=new LoopingWallpaper();
        readonly CursorPreview pointerView=new CursorPreview{IsHitTestVisible=false};
        EditorClip pointerClip;double pointerClipStart;
        readonly Image still=new Image{Stretch=Stretch.Fill,IsHitTestVisible=false};
        CancellationTokenSource stillJob;
        string stillKey;
        string stillFile;
        readonly LinkedList<KeyValuePair<string,BitmapSource>> recentStills=new LinkedList<KeyValuePair<string,BitmapSource>>();
        public event Action FrameReady;
        public bool HasStill {get{return still.Source!=null;}}
        readonly Border chrome=new Border();
        readonly Image mockup=new Image{Stretch=Stretch.Fill,IsHitTestVisible=false};
        readonly CaptionVisual styledSubtitle=new CaptionVisual{IsHitTestVisible=false};
        readonly TextBlock subtitle=new TextBlock{TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,
            Foreground=Brushes.White,FontWeight=FontWeights.Bold,Effect=new DropShadowEffect{Color=Colors.Black,ShadowDepth=1,BlurRadius=3,Opacity=1}};
        readonly Dictionary<EffectLayer,LayerView> layerViews=new Dictionary<EffectLayer,LayerView>();
        readonly EditorLayerCache proxies=new EditorLayerCache();
        bool ticking,lastPlaying;double lastTime,lastRatio;EditorClip lastClip;
        public event Action<string> LayerError;
        readonly List<Cue> cues=new List<Cue>();
        bool orderedCues;int currentCue;
        readonly Dictionary<EffectLayer,SpeechDucking> ducking=new Dictionary<EffectLayer,SpeechDucking>();
        bool enabled=true;
        ImageBrush movingBackground;
        int artHeight=-1;
        EditorProject project;
        sealed class Cue {public double Start,End;public string Text;}
        sealed class LayerView {public FrameworkElement Element;public MediaElement Movie;public Image Motion;public CameraBeautyPreview Beauty;public bool Running,Ready,Finished;public bool? Playing;public double Time,LastSeek=Double.NaN,Gain=1;}
        public EditorPreview(MediaElement main)
        {
            primary=main;main.Stretch=Stretch.Fill;Stretch=Stretch.Uniform;Child=canvas;
            main.ScrubbingEnabled=true;
            canvas.Children.Add(chrome);canvas.Children.Add(mockup);canvas.Children.Add(viewport);viewport.Children.Add(sourceFrame);sourceFrame.Children.Add(main);sourceFrame.Children.Add(still);canvas.Children.Add(subtitle);
            Panel.SetZIndex(subtitle,100000);
            canvas.Children.Add(styledSubtitle);Panel.SetZIndex(styledSubtitle,100001);
            canvas.Children.Insert(0,wallpaper);
            sourceFrame.Children.Add(pointerView);
            proxies.Changed+=delegate{if(!ticking && !lastPlaying && project!=null){At(lastClip,lastTime,false,lastRatio);if(FrameReady!=null)FrameReady();}};
            proxies.Failed+=delegate(string error){if(LayerError!=null)LayerError(error);};
        }
        static BitmapSource ImageSource(string file)
        {
            if(String.IsNullOrWhiteSpace(file) || !File.Exists(file))return null;
            try {
                var image=new BitmapImage();image.BeginInit();image.UriSource=new Uri(file);image.DecodePixelWidth=720;
                image.CacheOption=BitmapCacheOption.OnLoad;image.EndInit();image.Freeze();return image;
            } catch(Exception){return null;}
        }
        public void Reset(EditorProject p,bool compose)
        {
            ClearLayers();project=p;enabled=compose;movingBackground=null;artHeight=-1;cues.Clear();orderedCues=true;currentCue=-1;var fx=p.Effects;
            if(p.Clips.Count==0){StopStill();stillKey=null;stillFile=null;still.Source=null;}
            Brush background=Brushes.Black;
            if(compose){
                try{background=(Brush)new BrushConverter().ConvertFromString(fx.Background);}catch(FormatException){}
                if(LoopingWallpaper.IsVideo(fx.BackgroundFile))wallpaper.SetSource(fx.BackgroundFile);
                else {var picture=ImageSource(fx.BackgroundFile);if(picture!=null)background=new ImageBrush(picture){Stretch=Stretch.UniformToFill};}
                var srt=fx.SubtitleText;
                if(String.IsNullOrEmpty(srt) && File.Exists(fx.SubtitleFile))try{srt=File.ReadAllText(fx.SubtitleFile);}catch(IOException){}
                foreach(string block in Regex.Split((srt??"").Replace("\r\n","\n").Trim(),@"\n[ \t]*\n")){
                    var lines=block.Split('\n');int idx=Array.FindIndex(lines,l=>l.Contains("-->"));if(idx<0)continue;
                    var match=Regex.Match(lines[idx],@"(\d+:\d\d:\d\d[,\.]\d+)\s*-->\s*(\d+:\d\d:\d\d[,\.]\d+)");
                    TimeSpan a,b;if(match.Success && TimeSpan.TryParse(match.Groups[1].Value.Replace(',','.'),CultureInfo.InvariantCulture,out a) &&
                        TimeSpan.TryParse(match.Groups[2].Value.Replace(',','.'),CultureInfo.InvariantCulture,out b)){
                        if(b<=a || (cues.Count>0 && cues[cues.Count-1].End>a.TotalSeconds))orderedCues=false;
                        cues.Add(new Cue{Start=a.TotalSeconds,End=b.TotalSeconds,Text=String.Join("\n",lines.Skip(idx+1))});}
                }
            }
            ducking.Clear();double end=p.Duration;
            foreach(var track in fx.Layers.Where(l=>l.Duck))ducking[track]=new SpeechDucking(track,track.Duration>0?Math.Min(end,track.Start+track.Duration):end,cues.Select(c=>new[]{c.Start,c.End}));
            canvas.Background=background;mockup.Source=null;canvas.Opacity=1;subtitle.Text="";styledSubtitle.Clear();
            try{subtitle.FontFamily=new FontFamily(String.IsNullOrWhiteSpace(fx.SubtitleFont)?"Microsoft YaHei":fx.SubtitleFont);}catch(ArgumentException){}
            chrome.Effect=compose && fx.Shadow?new DropShadowEffect{Color=Colors.Black,Opacity=.7,BlurRadius=15,ShadowDepth=5}:null;
        }
        public void ClearLayers()
        {
            wallpaper.SetSource(null);
            pointerView.Reset();pointerClip=null;
            foreach(var v in layerViews.Values){if(v.Movie!=null)v.Movie.Close();canvas.Children.Remove(v.Element);}layerViews.Clear();proxies.CancelJobs();
        }
        public void DisposeLayerCache(){proxies.Dispose();}
        Cue CueAt(double time){
            // An overlapping or unsorted SRT uses the first matching entry in file order.
            if(!orderedCues){foreach(var cue in cues)if(time>=cue.Start && time<cue.End)return cue;return null;}
            if(currentCue<0 || time<cues[currentCue].Start || (currentCue+1<cues.Count && time>=cues[currentCue+1].Start)){
                int low=0,high=cues.Count;while(low<high){int mid=low+(high-low)/2;if(cues[mid].Start<=time)low=mid+1;else high=mid;}
                currentCue=low-1;
            }
            return currentCue>=0 && time<cues[currentCue].End?cues[currentCue]:null;
        }
        public void StopStill(){
            if(stillJob!=null){stillJob.Cancel();stillJob=null;stillKey=null;}
        }
        public async void SeekFrame(string file,double seconds,bool play){
            still.Visibility=play?Visibility.Collapsed:Visibility.Visible;
            if(play || String.IsNullOrEmpty(file)){StopStill();return;}
            if(stillFile!=file){still.Source=null;stillFile=file;}
            long revision=0;
            try{revision=File.GetLastWriteTimeUtc(file).Ticks;}catch(IOException){}catch(UnauthorizedAccessException){}
            string key=file+"|"+revision+"|"+EditorRender.Number(seconds);
            if(stillKey==key)return;StopStill();stillKey=key;
            for(var item=recentStills.First;item!=null;item=item.Next){
                if(item.Value.Key!=key)continue;
                recentStills.Remove(item);recentStills.AddFirst(item);still.Source=item.Value.Value;
                if(FrameReady!=null)FrameReady();return;
            }
            var job=new CancellationTokenSource();stillJob=job;
            try{
                await Task.Delay(50,job.Token);
                var bitmap=await Task.Run(delegate{
                    var args="-nostdin -v error -ss "+EditorRender.Number(seconds)+" -i "+EditorRender.Quote(file)+
                        " -map 0:v:0 -frames:v 1 -vf "+EditorRender.Quote("scale=w='min(1280,iw)':h='min(720,ih)':force_original_aspect_ratio=decrease")+" -c:v mjpeg -q:v 3 -threads 1 -f image2pipe pipe:1";
                    var start=new ProcessStartInfo(EditorRender.Tool("ffmpeg"),args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                    using(var p=Process.Start(start))using(var cancel=job.Token.Register(delegate{try{if(!p.HasExited)p.Kill();}catch(InvalidOperationException){}}))
                    using(var bytes=new MemoryStream()){
                        var err=p.StandardError.ReadToEndAsync();p.StandardOutput.BaseStream.CopyTo(bytes);p.WaitForExit();err.Wait();
                        if(p.ExitCode!=0 || bytes.Length==0)return null;
                        bytes.Position=0;var frame=new BitmapImage();frame.BeginInit();frame.CacheOption=BitmapCacheOption.OnLoad;frame.StreamSource=bytes;frame.EndInit();frame.Freeze();return frame;
                    }
                },job.Token);
                if(!job.IsCancellationRequested && bitmap!=null){
                    recentStills.AddFirst(new KeyValuePair<string,BitmapSource>(key,bitmap));
                    if(recentStills.Count>4)recentStills.RemoveLast();
                    still.Source=bitmap;if(FrameReady!=null)FrameReady();
                }
            }catch(OperationCanceledException){}catch(IOException){}catch(System.ComponentModel.Win32Exception){}
            finally{if(stillJob==job){stillJob=null;if(recentStills.First==null || recentStills.First.Value.Key!=key)stillKey=null;}job.Dispose();}
        }
        public BitmapSource Poster(int width) {
            if(canvas.ActualWidth<=0 || canvas.ActualHeight<=0)return null;
            int height=Math.Max(1,(int)Math.Round(width*canvas.ActualHeight/canvas.ActualWidth));
            var visual=new DrawingVisual();
            using(var d=visual.RenderOpen())d.DrawRectangle(new VisualBrush(canvas),null,new Rect(0,0,width,height));
            var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);image.Render(visual);image.Freeze();return image;
        }
        public System.Drawing.Bitmap Thumbnail(){
            var image=Poster(230);if(image==null)return null;
            var info=new System.Drawing.Bitmap(image.PixelWidth,image.PixelHeight,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            var bits=info.LockBits(new System.Drawing.Rectangle(0,0,info.Width,info.Height),System.Drawing.Imaging.ImageLockMode.WriteOnly,info.PixelFormat);
            try{image.CopyPixels(Int32Rect.Empty,bits.Scan0,bits.Stride*image.PixelHeight,bits.Stride);}finally{info.UnlockBits(bits);}return info;
        }
        LayerView Create(EffectLayer l,int z)
        {
            var v=new LayerView();
            if(l.Type=="Image")v.Element=new Image{Source=ImageSource(l.File)};
            else if(l.Type=="Blur" || l.Type=="Spot")v.Element=new EditorPreviewRegion(l.Type=="Blur");
            else{
                v.Movie=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Manual,ScrubbingEnabled=true};
                if(l.Type=="Motion"){var grid=new Grid();v.Motion=new Image();v.Movie.Width=v.Movie.Height=0;grid.Children.Add(v.Movie);grid.Children.Add(v.Motion);v.Element=grid;}
                else if(l.IsCamera){v.Beauty=new CameraBeautyPreview(v.Movie);v.Element=v.Beauty;}
                else v.Element=v.Movie;
                v.Movie.MediaOpened+=delegate{v.Ready=true;v.Playing=null;v.LastSeek=Double.NaN;Sync(v,l,true);};
                v.Movie.MediaEnded+=delegate{v.Playing=null;v.LastSeek=Double.NaN;if(v.Motion==null){v.Finished=true;v.Element.Opacity=0;}};
                v.Movie.MediaFailed+=delegate{v.Ready=false;};
            }
            canvas.Children.Add(v.Element);Panel.SetZIndex(v.Element,z);layerViews[l]=v;
            if(v.Movie!=null && l.Type!="Motion" && File.Exists(l.File)){v.Movie.Source=new Uri(l.File);v.Movie.Play();v.Movie.Pause();}
            return v;
        }
        static void Sync(LayerView v,EffectLayer l,bool force)
        {
            if(v.Movie==null || !v.Ready)return;
            bool play=v.Running && !v.Finished;
            if((force && (v.LastSeek!=v.Time || v.Playing!=play)) || Math.Abs(v.Movie.Position.TotalSeconds-v.Time)>.22){
                v.Movie.Position=TimeSpan.FromSeconds(Math.Max(0,v.Time));v.LastSeek=v.Time;
            }
            if(v.Movie.SpeedRatio!=l.Rate)v.Movie.SpeedRatio=l.Rate;
            double volume=Math.Max(0,Math.Min(1,l.Volume*v.Gain));if(v.Movie.Volume!=volume)v.Movie.Volume=volume;
            if(v.Playing!=play){if(play)v.Movie.Play();else v.Movie.Pause();v.Playing=play;}
        }
        public void At(EditorClip clip,double t,bool playing,double outputRatio)
        {
            if(ticking)return;ticking=true;lastClip=clip;lastTime=t;lastPlaying=playing;lastRatio=outputRatio;proxies.BeginPass();
            try{UpdateFrame(clip,t,playing,outputRatio);}finally{proxies.EndPass();ticking=false;}
        }
        static BitmapSource ArtworkSource(System.Drawing.Bitmap bitmap){
            var bits=bitmap.LockBits(new System.Drawing.Rectangle(0,0,bitmap.Width,bitmap.Height),System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try{var img=BitmapSource.Create(bitmap.Width,bitmap.Height,96,96,PixelFormats.Pbgra32,null,bits.Scan0,bits.Stride*bitmap.Height,bits.Stride);img.Freeze();return img;}
            finally{bitmap.UnlockBits(bits);}
        }
        static void ClipRect(FrameworkElement element,double w,double h,double radius)
        {
            var rect=new Rect(0,0,w,h);
            var geometry=element.Clip as RectangleGeometry;
            if(geometry==null){element.Clip=new RectangleGeometry(rect,radius,radius);return;}
            if(geometry.Rect!=rect)geometry.Rect=rect;
            if(geometry.RadiusX!=radius)geometry.RadiusX=radius;
            if(geometry.RadiusY!=radius)geometry.RadiusY=radius;
        }
        void UpdateArtwork(EffectsSettings fx,int w,int h,double time)
        {
            if(artHeight!=h){
                artHeight=h;movingBackground=null;
                if(!String.IsNullOrWhiteSpace(fx.PatternId) && wallpaper.Visibility!=Visibility.Visible){
                    try{using(var bitmap=EffectsArtwork.RenderPreview(fx,w,h,0,false)){
                        var brush=new ImageBrush(ArtworkSource(bitmap)){Stretch=Stretch.Fill};
                        canvas.Background=brush;
                        if(EffectsArtwork.Dynamic(fx.PatternId) && String.IsNullOrEmpty(fx.BackgroundFile))movingBackground=brush;
                    }}catch(ArgumentException){}catch(IOException){}
                }
                if(!String.IsNullOrWhiteSpace(fx.Mockup)){
                    try{using(var bitmap=EffectsArtwork.RenderDecoration(fx,w,h))mockup.Source=ArtworkSource(bitmap);}
                    catch(ArgumentException){}catch(IOException){}
                }
            }
            // Follow the same 1.08x crop and pan used by the exporter's zoompan filter.
            if(movingBackground!=null){
                const double span=1/1.08,margin=(1-span)/2;
                movingBackground.Viewbox=new Rect(margin*(1+Math.Sin(time*.29)),margin*(1+Math.Cos(time*.29)),span,span);
            }
        }
        void UpdateFrame(EditorClip clip,double t,bool playing,double outputRatio)
        {
            if(project==null)return;
            double sw=primary.NaturalVideoWidth,sh=primary.NaturalVideoHeight;
            if((sw<=0||sh<=0) && !playing && still.Source!=null){sw=still.Source.Width;sh=still.Source.Height;}
            if(sw<=0 || sh<=0){sw=16;sh=9;}
            var fx=project.Effects;
            double ratio=enabled && outputRatio>0?outputRatio:sw/sh;
            double w=640,h=w/Math.Max(.125,ratio);canvas.Width=w;canvas.Height=h;
            if(wallpaper.Visibility==Visibility.Visible){wallpaper.Width=w;wallpaper.Height=h;wallpaper.Sync(t,playing);}
            if(enabled)UpdateArtwork(fx,(int)w,(int)h,t);
            mockup.Width=w;mockup.Height=h;
            double pad=enabled?Math.Min(w,h)*fx.Padding/100:0, factor=Math.Max(.05,Math.Min(1-2*pad/w,1-2*pad/h));
            double fw=w*factor,fh=h*factor,px=(w-fw)/2,py=(h-fh)/2;
            double renderedH=project.Height>0?project.Height:sh;double pixelScale=h/Math.Max(1,renderedH);
            double radius=enabled?fx.Radius*pixelScale:0,border=enabled?fx.Border*pixelScale:0;
            viewport.Width=fw;viewport.Height=fh;Canvas.SetLeft(viewport,px);Canvas.SetTop(viewport,py);
            ClipRect(viewport,fw,fh,radius);
            chrome.Background=Brushes.Gainsboro;chrome.CornerRadius=new CornerRadius(radius+border);
            chrome.Width=fw+2*border;chrome.Height=fh+2*border;Canvas.SetLeft(chrome,px-border);Canvas.SetTop(chrome,py-border);
            var opening=enabled?OpeningSequence.Track(fx,"屏幕"):null;
            mockup.Opacity=viewport.Opacity=chrome.Opacity=opening==null?1:opening.At(t,(int)w,(int)h).Alpha;
            bool screenMotion=enabled && (fx.Tilt!=0 || fx.SceneKeys.Any(k=>k.Track==SceneTrack.屏幕) || opening!=null&&t<opening.End);
            if(screenMotion){
                var c=SceneMotion.PreviewCorners(fx,t,(int)w,(int)h,(int)fw,(int)fh);
                var transform=new MatrixTransform((c[2]-c[0])/fw,(c[3]-c[1])/fw,(c[4]-c[0])/fh,(c[5]-c[1])/fh,c[0]-px,c[1]-py);
                viewport.RenderTransform=transform;chrome.RenderTransform=transform;
                var matrix=transform.Matrix;matrix.OffsetX=c[0]-matrix.M11*px-matrix.M21*py;matrix.OffsetY=c[1]-matrix.M12*px-matrix.M22*py;mockup.RenderTransform=new MatrixTransform(matrix);
            }else{viewport.RenderTransform=Transform.Identity;chrome.RenderTransform=Transform.Identity;mockup.RenderTransform=Transform.Identity;}
            sourceFrame.Width=fw;sourceFrame.Height=fh;
            double left=enabled && clip!=null?clip.CropLeft/100:0, top=enabled && clip!=null?clip.CropTop/100:0;
            double cw=sw*(1-left-(enabled && clip!=null?clip.CropRight/100:0)),ch=sh*(1-top-(enabled && clip!=null?clip.CropBottom/100:0));
            double fit=Math.Min(fw/Math.Max(1,cw),fh/Math.Max(1,ch));
            primary.Width=sw*fit;primary.Height=sh*fit;Canvas.SetLeft(primary,(fw-cw*fit)/2-left*sw*fit);Canvas.SetTop(primary,(fh-ch*fit)/2-top*sh*fit);
            still.Width=primary.Width;still.Height=primary.Height;Canvas.SetLeft(still,Canvas.GetLeft(primary));Canvas.SetTop(still,Canvas.GetTop(primary));
            if(clip!=pointerClip){pointerClipStart=project.Clips.TakeWhile(c=>c!=clip).Sum(c=>c.Duration);pointerClip=clip;}
            pointerView.Width=primary.Width;pointerView.Height=primary.Height;Canvas.SetLeft(pointerView,Canvas.GetLeft(primary));Canvas.SetTop(pointerView,Canvas.GetTop(primary));
            double pointerTime=clip==null?0:(clip.Start+(t-pointerClipStart)*clip.Speed-fx.PointerOffset-clip.PointerTrackOffset)*(clip.PointerTrackScale>0?clip.PointerTrackScale:1);
            pointerView.At(clip,enabled?fx:null,pointerTime,Math.Min(fw,fh));
            var m=enabled?fx.Moves.FirstOrDefault(k=>t>=k.Start && t<k.Start+k.Duration):null;
            if(m!=null){
                double e=Math.Min(m.Ease,m.Duration/2),phase=e>0?Math.Min(1,Math.Max(0,Math.Min(t-m.Start,m.Start+m.Duration-t)/e)):1;
                double z=1+(m.Zoom-1)*(.5-.5*Math.Cos(Math.PI*phase));double x=Math.Min(fw*(z-1),Math.Max(0,fw*z*m.X/100-fw/2)),y=Math.Min(fh*(z-1),Math.Max(0,fh*z*m.Y/100-fh/2));
                sourceFrame.RenderTransform=new MatrixTransform(z,0,0,z,-x,-y);
            }else sourceFrame.RenderTransform=Transform.Identity;
            if(!enabled){subtitle.Text="";styledSubtitle.Clear();return;}
            var active=new HashSet<EffectLayer>();int order=0;
            foreach(var l in fx.Layers){
                order++;
                bool generated=l.Type=="Audio" && !String.IsNullOrWhiteSpace(l.Notes) && String.IsNullOrWhiteSpace(l.File);
                bool region=l.Type=="Blur" || l.Type=="Spot",motion=l.Type=="Motion";
                if(t<l.Start || (l.Duration>0 && t>=l.Start+l.Duration) || (!region && !motion && l.Type!="Image" && l.Type!="Video" && l.Type!="Audio") ||
                    (!region && !generated && String.IsNullOrWhiteSpace(l.File)))continue;
                active.Add(l);LayerView v;if(!layerViews.TryGetValue(l,out v))v=Create(l,order);
                if(region){
                    ((EditorPreviewRegion)v.Element).Update(canvas,order,l,w,h,pixelScale);continue;
                }
                if(generated || motion){
                    string sound=proxies.Audio(l);if(sound!=null && (v.Movie.Source==null || v.Movie.Source.LocalPath!=sound)){v.Movie.Source=new Uri(sound);v.Ready=false;v.Movie.Play();v.Movie.Pause();}
                    if(motion){
                        var frame=proxies.Motion(l,t-l.Start,Math.Min(l.Duration>0?l.Duration:project.Duration,project.Duration-l.Start),w/h,playing);
                        v.Motion.Source=frame;
                    }
                }
                double at=l.SourceStart+(t-l.Start)*l.Rate;bool changed=v.Running!=playing || Math.Abs(v.Time-at)>.25;
                if(Math.Abs(v.Time-at)>.25 || !playing)v.Finished=false;
                SpeechDucking envelope;v.Gain=ducking.TryGetValue(l,out envelope)?envelope.Gain(t):1;
                v.Time=at;v.Running=playing;Sync(v,l,changed || !playing);
                if(l.Type=="Audio"){v.Element.Width=v.Element.Height=0;continue;}
                var img=v.Motion??v.Element as Image;double ar=motion?w/h:16/9.0;
                if(img!=null && img.Source!=null && img.Source.Height>0)ar=img.Source.Width/img.Source.Height;
                if(v.Movie!=null && v.Movie.NaturalVideoHeight>0)ar=(double)v.Movie.NaturalVideoWidth/v.Movie.NaturalVideoHeight;
                double lw=l.Fill?w:w*l.Width/100,lh=l.Fill?h:lw/Math.Max(.125,ar);
                double x=l.Fill?0:w*l.X/100-lw/2,y=l.Fill?0:h*l.Y/100-lh/2;
                double lr=l.Radius*pixelScale,opacity=1;
                if(l.IsCamera && (l.CameraBase!=null || fx.SceneKeys.Any(k=>k.Track==SceneTrack.摄像头)||OpeningSequence.Track(fx,"摄像头")!=null)){
                    var box=SceneMotion.PreviewCamera(fx,t,l,(int)w,(int)h,ar);x=box[0];y=box[1];lw=box[2];lh=box[3];lr=box[4];opacity=box[5];
                }
                var sticker=l.Type=="Image"?OpeningSequence.Track(fx,"贴图"):null;
                if(sticker!=null&&t<sticker.End){var box=new[]{x,y,lw,lh,lr,opacity};sticker.At(t,(int)w,(int)h).Rect(box);
                    x=box[0];y=box[1];lw=box[2];lh=box[3];lr=box[4];opacity=box[5];}
                if(img!=null)img.Stretch=l.Fill?Stretch.UniformToFill:Stretch.Fill;else v.Movie.Stretch=l.Fill || l.IsCamera?Stretch.UniformToFill:Stretch.Fill;
                v.Element.Width=lw;v.Element.Height=lh;Canvas.SetLeft(v.Element,x);Canvas.SetTop(v.Element,y);
                ClipRect(v.Element,lw,lh,lr);
                if(v.Beauty!=null && v.Ready)v.Beauty.UpdateFrame(l,at,playing);
                double fade=l.Fade<=0?1:Math.Min(1,(t-l.Start)/l.Fade);if(l.Duration>0 && l.Fade>0)fade=Math.Min(fade,(l.Start+l.Duration-t)/l.Fade);
                v.Element.Opacity=v.Finished?0:Math.Max(0,Math.Min(1,fade*opacity));
            }
            foreach(var l in layerViews.Keys.Where(l=>!active.Contains(l)).ToList()){var v=layerViews[l];if(v.Movie!=null)v.Movie.Close();canvas.Children.Remove(v.Element);layerViews.Remove(l);}
            var cue=CueAt(t);
            if(fx.SubtitleStyle!=null){
                subtitle.Text="";styledSubtitle.Update(fx,cue==null?"":cue.Text,w,h,cue==null?0:t-cue.Start,cue==null?0:cue.End-t);
            }else{
            subtitle.Text=cue==null?"":cue.Text;subtitle.FontSize=Math.Max(7,fx.SubtitleSize*h/288);
            subtitle.Width=w*.9;Canvas.SetLeft(subtitle,w*.05);
            subtitle.Measure(new Size(w*.9,h));Canvas.SetTop(subtitle,fx.SubtitleTop?h*.05:h*.95-subtitle.DesiredSize.Height);}
            canvas.Opacity=fx.Opening==null && fx.Intro>0 && t<fx.Intro?Math.Max(0,t/fx.Intro):1;
        }
    }
}
