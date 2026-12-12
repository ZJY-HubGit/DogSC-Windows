using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DogSC
{
    internal sealed class EditorTimeline : Control
    {
        EditorProject project;
        readonly Dictionary<string,Bitmap> images = new Dictionary<string,Bitmap>();
        readonly Queue<string> loaded = new Queue<string>();
        CancellationTokenSource work;
        double playhead, zoom = 1, left;
        double[] clipEnds=new double[0];
        internal double Duration{get{return clipEnds.Length==0?0:clipEnds[clipEnds.Length-1];}}
        internal int ClipAt(double time){
            int match=Array.BinarySearch(clipEnds,time);
            return match<0?~match:match+1;
        }
        internal double ClipStart(int index){return index<=0?0:clipEnds[index-1];}
        bool waveform=true,blade,labelsCollapsed;
        readonly Control navigation;
        readonly System.Windows.Forms.Timer imageTimer=new System.Windows.Forms.Timer{Interval=90};
        public event Action<double> SplitRequested;
        public event Action ZoomChanged;
        public bool BladeMode {get{return blade;}set{blade=value;Cursor=blade?Cursors.Cross:null;}}
        public Control Navigation {get{return navigation;}}
        internal float LabelWidth{get{return Gutter;}}
        internal double ViewFraction{get{return Duration>Span?left/(Duration-Span):0;}}
        internal void PanFraction(double value){ChangeView(Math.Max(0,Math.Min(1,value))*(Duration-Span));}
        sealed class LaneBlock{public double Start,End;public string Text,Page;public int Order;}
        sealed class Lane
        {
            public string Name,Icon;public Color Fill,Line;
            public readonly List<LaneBlock> Blocks=new List<LaneBlock>();
            public List<LaneBlock> ByTime;
            public double LatestEnd=Double.NegativeInfinity;
            public bool Ordered=true,HasEmpty;
            public int FirstEndingAt(double time){
                int low=0,high=ByTime.Count;
                while(low<high){int mid=low+(high-low)/2;if(ByTime[mid].End<time)low=mid+1;else high=mid;}
                return low;
            }
        }
        readonly List<Lane> lanes=new List<Lane>();
        float scale=1;
        float density=1;
        const int RulerHeight=28,ClipHeight=70,LaneHeight=44;
        public bool Snap = true;
        public event Action<double> Seek;
        public event Action<Point> MenuRequested;
        public event Action<string> FocusLane;
        public bool Waveform{get{return waveform;}}
        public double ZoomLevel{get{return zoom;}}
        public int IdealLogicalHeight{get{return RulerHeight+ClipHeight+Math.Max(1,lanes.Count)*LaneHeight+8;}}
        public void SetDensity(float value){density=value;scale=EditorDpi.Scale(this)*density;Height=(int)Math.Ceiling(IdealLogicalHeight*scale);navigation.Height=(int)Math.Ceiling(18*scale);navigation.Invalidate();Invalidate();}
        public void ZoomTo(double value){zoom=Math.Max(1,Math.Min(64,value));ChangeView(playhead-Span*.5);if(ZoomChanged!=null)ZoomChanged();}
        void ChangeView(double start){
            left=Math.Max(0,Math.Min(Duration-Span,start));navigation.Invalidate();Invalidate();QueueVisibleImages();
        }
        public EditorTimeline()
        {
            DoubleBuffered = true; Dock = DockStyle.Top; BackColor = Color.White;
            AccessibleName = "剪辑时间线"; TabStop = true;
            navigation=new EditorTimelineNavigation(this){Height=18};
            imageTimer.Tick+=delegate{imageTimer.Stop();LoadVisibleImages();};
        }
        public void SetProject(EditorProject p)
        {
            project = p; if (work != null) work.Cancel();
            clipEnds=new double[p.Clips.Count];double end=0;
            for(int i=0;i<clipEnds.Length;i++){end+=p.Clips[i].Duration;clipEnds[i]=end;}
            left=Math.Max(0,Math.Min(Duration-Span,left));
            BuildLanes();scale=EditorDpi.Scale(this)*density;Height=(int)Math.Ceiling(IdealLogicalHeight*scale);
            QueueVisibleImages();navigation.Invalidate();Invalidate();
        }
        public void SetWaveform(bool value) {if(waveform==value)return;waveform=value;QueueVisibleImages();Invalidate();}
        public void SetPosition(double p)
        {
            double previous=playhead;playhead=p;
            if(playhead<left || playhead>left+Span){ChangeView(playhead-Span*.5);return;}
            if(previous==p)return;
            int oldClip=ClipAt(previous),newClip=ClipAt(p);
            if(oldClip!=newClip){InvalidateClip(oldClip);InvalidateClip(newClip);}
            InvalidateHead(previous);InvalidateHead(p);
        }
        void InvalidateClip(int index){
            if(index<0 || index>=clipEnds.Length)return;
            var area=Rectangle.FromLTRB((int)Math.Floor(Pixel(ClipStart(index))-2*scale),(int)Math.Floor(RulerHeight*scale),
                (int)Math.Ceiling(Pixel(clipEnds[index])+2*scale),(int)Math.Ceiling((RulerHeight+ClipHeight)*scale));
            area.Intersect(ClientRectangle);if(area.Width>0 && area.Height>0)Invalidate(area);
        }
        void InvalidateHead(double time){
            int x=(int)Math.Floor(Pixel(time)),margin=(int)Math.Ceiling(4*scale)+2;
            Invalidate(new Rectangle(x-margin,0,2*margin+2,Height));
        }
        double Span { get {return project==null || Duration<=0 ? 1 : Duration/zoom;} }
        float Gutter{get{return (labelsCollapsed?48:(Width/Math.Max(1,scale)>=1000?140:124))*scale;}}
        float Pixel(double t) {return Gutter+(float)((t-left)*Math.Max(1,ClientSize.Width-Gutter)/Span);}
        void BuildLanes(){
            lanes.Clear();
            Action<string,string,string,Color,Color,double,double,string> put=(name,icon,page,fill,line,start,end,label)=>{
                var lane=lanes.FirstOrDefault(l=>l.Name==name && (l.LatestEnd<=start || !l.Blocks.Any(b=>b.Start<end && b.End>start)));
                if(lane==null){lane=new Lane{Name=name,Icon=icon,Fill=fill,Line=line};lanes.Add(lane);}
                if(lane.Blocks.Count>0 && start<lane.Blocks[lane.Blocks.Count-1].Start)lane.Ordered=false;
                if(end<=start)lane.HasEmpty=true;
                lane.LatestEnd=Math.Max(lane.LatestEnd,end);
                lane.Blocks.Add(new LaneBlock{Start=start,End=end,Text=label,Page=page,Order=lane.Blocks.Count});
            };
            foreach(var m in project.Effects.Moves)put("缩放","zoom","zoom",Color.FromArgb(233,244,210),Color.FromArgb(134,176,77),m.Start,m.Start+m.Duration,"缩放 "+EditorRender.Number(m.Zoom)+"× · 手动");
            foreach(var s in project.Effects.SceneKeys)put("3D 运镜","cube","zoom",Color.FromArgb(223,236,250),Color.FromArgb(125,157,197),s.Start,s.Start+s.Duration,s.Track+" · 运镜");
            foreach(var l in project.Effects.Layers){
                bool audio=l.Type=="Audio";string name=audio?"声音":l.IsCamera?"摄像头":l.Type=="Motion"?"动效":l.Type=="Image"?"贴图":l.Type=="Video"?"视频":"效果";
                put(name,audio?"waveform":l.IsCamera?"camera":l.Type=="Motion"?"sparkle":"layers",audio?"audio":l.IsCamera?"camera":l.Type=="Motion"?"animation":"overlay",
                    audio?Color.FromArgb(219,242,233):Color.FromArgb(232,228,247),audio?Color.FromArgb(132,178,154):Color.FromArgb(163,148,197),l.Start,l.Duration>0?l.Start+l.Duration:Duration,
                    String.IsNullOrEmpty(l.File)?name:Path.GetFileNameWithoutExtension(l.File));
            }
            string srt=project.Effects.SubtitleText;
            if(!String.IsNullOrEmpty(srt))foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(srt,@"(\d+:\d\d:\d\d[,.]\d+)\s*-->\s*(\d+:\d\d:\d\d[,.]\d+)[^\r\n]*[\r\n]+([^\r\n]+)")){
                TimeSpan a,b;if(TimeSpan.TryParse(m.Groups[1].Value.Replace(',','.'),out a) && TimeSpan.TryParse(m.Groups[2].Value.Replace(',','.'),out b))
                    put("字幕","subtitle","subtitle",Color.FromArgb(252,236,201),Color.FromArgb(197,165,104),a.TotalSeconds,b.TotalSeconds,m.Groups[3].Value);
            }
            foreach(var lane in lanes)lane.ByTime=lane.Ordered && !lane.HasEmpty?lane.Blocks:
                lane.Blocks.Where(b=>b.End>b.Start).OrderBy(b=>b.Start).ToList();
        }
        static string Key(EditorClip clip,bool wave) {return clip.File + "|" + EditorRender.Number(clip.Start) + "|" + EditorRender.Number(clip.End) + "|" + wave;}
        void QueueVisibleImages(){if(IsDisposed||Disposing)return;imageTimer.Stop();imageTimer.Start();}
        void LoadVisibleImages(){
            if(project==null||project.Clips.Count==0||IsDisposed)return;
            if(work!=null)work.Cancel();
            int first=Math.Min(ClipAt(left),project.Clips.Count-1),last=Math.Min(ClipAt(left+Span),project.Clips.Count-1);
            var clips=project.Clips.GetRange(first,last-first+1).Where(c=>(Width-Gutter)*c.Duration/Span>=4)
                .Select(c=>new EditorClip{File=c.File,Start=c.Start,End=c.End}).ToArray();
            work=new CancellationTokenSource();QueueImages(work,clips,waveform);
        }
        async void QueueImages(CancellationTokenSource job,EditorClip[] clips,bool showWave)
        {
            try {
                foreach (var clip in clips)foreach(bool wave in showWave?new[]{false,true}:new[]{false}) {
                    if(job.IsCancellationRequested || IsDisposed || Disposing)return;
                    string key=Key(clip,wave);
                    if(images.ContainsKey(key))continue;
                    Bitmap image=await Task.Run(()=>ReadImage(clip,wave,job.Token));
                    if(job.IsCancellationRequested || IsDisposed || Disposing){if(image!=null)image.Dispose();return;}
                    while(loaded.Count>=512){string old=loaded.Dequeue(); if(images[old]!=null)images[old].Dispose();images.Remove(old);}
                    images.Add(key,image);loaded.Enqueue(key);Invalidate();
                }
            }
            catch(OperationCanceledException) {}
            finally {if(work==job)work=null;job.Dispose();}
        }
        static Bitmap ReadImage(EditorClip clip,bool wave,CancellationToken token)
        {
            try {
                if(!File.Exists(clip.File) || token.IsCancellationRequested)return null;
                double length=clip.End-clip.Start;
                var args=new StringBuilder("-nostdin -hide_banner -v error -filter_complex_threads 1");
                if(wave) {
                    args.Append(" -ss "+EditorRender.Number(clip.Start)+" -t "+EditorRender.Number(length)+" -i "+EditorRender.Quote(clip.File));
                    // Rectify before reducing the sample rate, preserving the envelope of high-pitched audio.
                    args.Append(" -map 0:a:0 -af "+EditorRender.Quote("aformat=channel_layouts=stereo,aeval=(abs(val(0))+abs(val(1)))/2:c=mono,aresample=1600:first_pts=0")+" -c:a pcm_s16le -f s16le pipe:1");
                } else {
                    var filters=new List<string>();var labels=new StringBuilder();
                    for(int i=0;i<4;i++) {
                        double at=clip.Start+Math.Max(0,(length-.1)*i/3);
                        args.Append(" -threads 1 -ss "+EditorRender.Number(at)+" -i "+EditorRender.Quote(clip.File));
                        string label="[t"+i+"]";labels.Append(label);
                        filters.Add("["+i+":v:0]trim=end_frame=1,setpts=PTS-STARTPTS,scale=120:68:force_original_aspect_ratio=decrease,pad=120:68:(ow-iw)/2:(oh-ih)/2,setsar=1"+label);
                    }
                    filters.Add(labels+"hstack=inputs=4[sheet]");args.Append(" -filter_complex "+EditorRender.Quote(String.Join(";",filters))+" -map [sheet] -frames:v 1 -c:v png -threads 1 -f image2pipe pipe:1");
                }
                var settings=new ProcessStartInfo(EditorRender.Tool("ffmpeg"),args.ToString()) {
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true };
                using(var p=Process.Start(settings))
                using(var cancel=token.Register(delegate {try {if(!p.HasExited)p.Kill();}catch(InvalidOperationException){} }))
                using(var bytes=new MemoryStream()) {
                    var err=p.StandardError.ReadToEndAsync();
                    if(wave){
                        var peaks=ReadPeaks(p.StandardOutput.BaseStream,length);p.WaitForExit();err.Wait();
                        if(p.ExitCode!=0 || token.IsCancellationRequested)return null;
                        var bitmap=new Bitmap(peaks.Length,48);
                        using(var g=Graphics.FromImage(bitmap))using(var pen=new Pen(Color.FromArgb(163,162,161)))for(int i=0;i<peaks.Length;i++){
                            int amp=(int)Math.Round(24*Math.Sqrt(peaks[i]/32768.0));
                            if(amp>0)g.DrawLine(pen,i,24-amp,i,23+amp);
                        }
                        return bitmap;
                    }
                    p.StandardOutput.BaseStream.CopyTo(bytes); p.WaitForExit();err.Wait();
                    if(p.ExitCode!=0 || bytes.Length==0)return null;
                    bytes.Position=0;using(var image=Image.FromStream(bytes))return new Bitmap(image);
                }
            }
            catch(Exception) {return null;}
        }
        static int[] ReadPeaks(Stream stream,double seconds){
            var result=new int[640];long total=Math.Max(1L,(long)Math.Ceiling(seconds*1600)),sample=0;var buffer=new byte[8192];
            int saved=-1,n;while((n=stream.Read(buffer,0,buffer.Length))>0){
                for(int i=0;i<n;i++){
                    if(saved<0){saved=buffer[i];continue;}
                    int peak=Math.Abs((int)(short)(saved|(buffer[i]<<8)));saved=-1;
                    int column=(int)(sample++*result.Length/total);if(column<result.Length && peak>result[column])result[column]=peak;
                }
            }
            return result;
        }
        void DrawLabel(Graphics g,string kind,string title,int count,float y,Color color){
            int side=Math.Max(8,(int)(12*scale));var image=MacUi.Glyph(kind,side,color);
            float x=labelsCollapsed?(Gutter-side)/2:12*scale;if(image!=null)g.DrawImage(image,x,y-side/2,side,side);
            if(labelsCollapsed)return;
            var r=Rectangle.Round(new RectangleF(x+side+7*scale,y-12*scale,Gutter-x-side-35*scale,24*scale));
            var font=MacUi.Font(11,title=="主轨道");var style=TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.PreserveGraphicsClipping;
            if(title.Length>0)TextRenderer.DrawText(g,PortLocale.T(title),font,r,color,style);
            var end=Rectangle.Round(new RectangleF(Gutter-36*scale,y-12*scale,26*scale,24*scale));
            TextRenderer.DrawText(g,count<0?"‹":count.ToString(),MacUi.Font(10),end,MacUi.Quiet,style|TextFormatFlags.Right);
        }
        void Film(Graphics g,Bitmap im,RectangleF r,Rectangle region){
            if(r.Width<=0||r.Height<=0)return;
            float tile=r.Height*120/68,begin=Math.Max(Gutter,region.Left),finish=Math.Min(r.Right,region.Right);
            int first=Math.Max(0,(int)Math.Floor((begin-r.Left)/tile)),last=(int)Math.Ceiling((finish-r.Left)/tile);
            for(int i=first;i<last;i++){
                float x=r.Left+i*tile,w=Math.Min(tile,r.Right-x);
                float progress=(x+.5f*w-r.Left)/r.Width;
                int index=Math.Min(3,(int)(progress*4));
                g.DrawImage(im,new RectangleF(x,r.Y,w,r.Height),new RectangleF(index*120,0,120*w/tile,68),GraphicsUnit.Pixel);
            }
        }
        void ClipBadge(Graphics g,string text,float x,float y,float maxWidth){
            var font=MacUi.Font(10,true);int measured=TextRenderer.MeasureText(text,font,Size.Empty,TextFormatFlags.NoPadding).Width;
            float width=measured+8*scale;if(width>maxWidth)return;
            var chip=new RectangleF(x,y,width,16*scale);
            using(var bg=EditorChip.Shape(chip,4*scale))using(var fill=new SolidBrush(Color.FromArgb(150,53,53,53)))g.FillPath(fill,bg);
            TextRenderer.DrawText(g,text,font,Rectangle.Round(chip),Color.White,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.PreserveGraphicsClipping);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);if(project==null || Width<2 || Height<1)return;
            var g=e.Graphics;scale=EditorDpi.Scale(this)*density;bool dark=PortPreferences.Dark;
            Color ink=dark?Color.Gainsboro:Color.FromArgb(74,75,76),muted=dark?Color.DarkGray:Color.Gray;
            Color ground=dark?Color.FromArgb(36,36,35):Color.FromArgb(252,252,253),line=dark?Color.FromArgb(58,58,58):Color.FromArgb(231,231,233);
            float ruler=RulerHeight*scale,row=ClipHeight*scale,laneHeight=LaneHeight*scale;
            var textFont=MacUi.Font(11);var strong=MacUi.Font(11,true);
            using(var gridPen=new Pen(line))using(var accent=new Pen(Color.FromArgb(192,132,100),Math.Max(1,1.3f*scale)))using(var panel=new SolidBrush(ground)){
                g.SmoothingMode=SmoothingMode.None;g.FillRectangle(panel,e.ClipRectangle);g.SmoothingMode=SmoothingMode.AntiAlias;
                double target=Span*65*scale/Math.Max(80,Width-Gutter);double[] ticks={.1,.2,.5,1,2,5,10,20,30,60,120,300,600,1800,3600,7200,21600,86400,604800};
                double step=ticks.FirstOrDefault(d=>d>=target);if(step<=0)step=604800;
                var zone=g.Save();g.SetClip(new RectangleF(Gutter,0,Math.Max(1,Width-Gutter),Height),CombineMode.Intersect);
                for(double t=Math.Floor(left/step)*step;t<=Math.Min(Duration,left+Span)+step*.01;t+=step){
                    float x=Pixel(t);
                    if(x>e.ClipRectangle.Right+scale || x+110*scale<e.ClipRectangle.Left)continue;
                    g.DrawLine(gridPen,x,ruler-5*scale,x,ruler);
                    var stamp=TimeSpan.FromSeconds(Math.Max(0,t));string label=stamp.ToString(t>=3600?@"h\:mm\:ss":@"m\:ss");
                    if(step<1 && stamp.Milliseconds>=5)label+="."+(stamp.Milliseconds/10).ToString("00");
                    TextRenderer.DrawText(g,label,textFont,Point.Round(new PointF(x+2*scale,3*scale)),muted,TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping);
                }
                double secondsPerPixel=Span/Math.Max(1,ClientSize.Width-Gutter);
                int firstClip=ClipAt(Math.Max(0,left+(e.ClipRectangle.Left-Gutter-2*scale)*secondsPerPixel));
                double at=ClipStart(firstClip);
                for(int i=firstClip;i<project.Clips.Count;i++){
                    var c=project.Clips[i];
                    float x=Pixel(at),right=Pixel(at+c.Duration),y=ruler+3*scale,bottom=ruler+row-3*scale;
                    bool selected=playhead>=at && playhead<at+c.Duration;at=clipEnds[i];
                    if(x>e.ClipRectangle.Right+2*scale)break;
                    if(right<Gutter || x>=Width)continue;
                    var bounds=new RectangleF(x+1*scale,y,Math.Max(1,right-x-2*scale),bottom-y);
                    using(var path=EditorChip.Shape(bounds,6*scale))using(var fill=new SolidBrush(dark?Color.FromArgb(61,61,61):Color.FromArgb(236,237,238))){
                        g.FillPath(fill,path);var clip=g.Save();g.SetClip(path,CombineMode.Intersect);
                        Bitmap im,wave=null;if(waveform && c.Volume>0)images.TryGetValue(Key(c,true),out wave);
                        float band=wave==null?0:bounds.Height*.26f;
                        if(images.TryGetValue(Key(c,false),out im)&&im!=null)Film(g,im,new RectangleF(bounds.X,bounds.Y,bounds.Width,bounds.Height-band),e.ClipRectangle);
                        if(wave!=null){var area=new RectangleF(bounds.X,bounds.Bottom-band,bounds.Width,band);
                            g.FillRectangle(panel,area);g.DrawImage(wave,area);g.DrawLine(gridPen,area.Left,area.Top,area.Right,area.Top);}
                        if(bounds.Width>35*scale){
                            float inset=4*scale;string number="第 "+(i+1)+" 段";ClipBadge(g,number,bounds.X+inset,bounds.Y+inset,bounds.Width-2*inset);
                            string duration=EditorRender.Number(Math.Round(c.Duration,1))+"s";
                            float dw=TextRenderer.MeasureText(duration,MacUi.Font(10,true),Size.Empty,TextFormatFlags.NoPadding).Width+8*scale;
                            if(bounds.Width>dw+57*scale)ClipBadge(g,duration,bounds.Right-inset-dw,bounds.Y+inset,dw+.25f);}
                        g.Restore(clip);using(var edge=new Pen(selected?Color.FromArgb(155,144,133):line,Math.Max(1,scale)))g.DrawPath(edge,path);
                    }
                }
                for(int i=0;i<lanes.Count;i++){
                    var lane=lanes[i];float y=ruler+row+i*laneHeight;g.DrawLine(gridPen,Gutter,y,Width,y);
                    if(y+laneHeight<e.ClipRectangle.Top || y>e.ClipRectangle.Bottom || e.ClipRectangle.Right<Gutter)continue;
                    // A lane contains disjoint intervals. Ignore blocks outside the damaged
                    // strip, allowing for the minimum-width chip, border and anti-aliasing.
                    double bleed=(2+2*scale)*secondsPerPixel;
                    double start=left+(Math.Max(Gutter,e.ClipRectangle.Left)-Gutter)*secondsPerPixel-bleed;
                    double end=left+(Math.Min(Width,e.ClipRectangle.Right)-Gutter)*secondsPerPixel+bleed;
                    var blocks=lane.ByTime;int first=lane.FirstEndingAt(start),last=first;
                    while(last<blocks.Count && blocks[last].Start<=end)last++;
                    if(!lane.Ordered && last-first>1){
                        // At small zoom levels adjacent chips may share pixels. Composite them
                        // in the project's original order even for an out-of-order SRT file.
                        blocks=blocks.GetRange(first,last-first);blocks.Sort((a,b)=>a.Order.CompareTo(b.Order));first=0;last=blocks.Count;
                    }
                    for(int j=first;j<last;j++){var block=blocks[j];
                        float x=Pixel(block.Start),r=Pixel(Math.Min(block.End,Duration));if(r<=Gutter || x>=Width || r<=x)continue;
                        var b=new RectangleF(x+scale,y+4*scale,Math.Max(1,r-x-2*scale),laneHeight-8*scale);
                        using(var shape=EditorChip.Shape(b,5*scale))using(var wash=new SolidBrush(dark?Color.FromArgb(95,lane.Line):lane.Fill))using(var edge=new Pen(lane.Line,scale)){
                            g.FillPath(wash,shape);g.DrawPath(edge,shape);}
                        if(b.Width>=8*scale)TextRenderer.DrawText(g,block.Text,strong,Rectangle.Round(b),dark?Color.WhiteSmoke:Color.FromArgb(61,69,49),
                            TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping);
                    }
                }
                foreach(double mark in project.Markers){float x=Pixel(mark);if(x>=Gutter && x<=Width)g.FillPolygon(Brushes.Goldenrod,new[]{new PointF(x-4*scale,1),new PointF(x+4*scale,1),new PointF(x,9*scale)});}
                float head=Pixel(playhead);
                if(head>=Gutter && head<=Width+1){g.DrawLine(accent,head,3*scale,head,Height);using(var headPath=EditorChip.Shape(new RectangleF(head-4*scale,2*scale,8*scale,15*scale),4*scale))using(var hfill=new SolidBrush(accent.Color))g.FillPath(hfill,headPath);}
                g.Restore(zone);g.FillRectangle(panel,0,0,Gutter-1,Height);g.DrawLine(gridPen,Gutter-1,0,Gutter-1,Height);
                g.DrawLine(gridPen,0,ruler,Width,ruler);g.DrawLine(gridPen,0,ruler+row,Width,ruler+row);
                if(e.ClipRectangle.Left>Gutter+1)return;
                DrawLabel(g,"layers","",-1,ruler/2,muted);DrawLabel(g,"display","主轨道",project.Clips.Count,ruler+row/2,ink);
                for(int i=0;i<lanes.Count;i++){
                    g.DrawLine(gridPen,0,ruler+row+(i+1)*laneHeight,Gutter,ruler+row+(i+1)*laneHeight);
                    DrawLabel(g,lanes[i].Icon,lanes[i].Name,lanes[i].Blocks.Count,ruler+row+(i+.5f)*laneHeight,muted);}
            }
        }
        protected override void WndProc(ref Message m){
            const int WM_CONTEXTMENU=0x007B;
            if(m.Msg==WM_CONTEXTMENU && MenuRequested!=null){
                long packed=m.LParam.ToInt64();
                var screenPoint=packed==-1
                    ?PointToScreen(new Point(Math.Max(0,Math.Min(Width-1,(int)Pixel(playhead))),(int)((RulerHeight+ClipHeight/2)*scale)))
                    :new Point(unchecked((short)packed),unchecked((short)(packed>>16)));
                MenuRequested(screenPoint);
                return;
            }
            base.WndProc(ref m);
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e){
            base.OnMouseDoubleClick(e);if(e.Button!=MouseButtons.Left || blade||e.X<Gutter)return;
            int row=(int)Math.Floor((e.Y/scale-RulerHeight-ClipHeight)/LaneHeight);if(FocusLane==null)return;
            if(row>=0 && row<lanes.Count && lanes[row].Blocks.Count>0)FocusLane(lanes[row].Blocks[0].Page);
            else if(e.Y/scale>=RulerHeight && row<0)FocusLane("clip");
        }
        double TimeAt(int x)
        {
            double t=Math.Max(0,Math.Min(Duration,left+(x-Gutter)*Span/Math.Max(1,Width-Gutter)));
            if(Snap) {
                double near=Span*5*scale/Math.Max(1,Width-Gutter);
                int index=t<near?0:ClipAt(t-near)+1;
                if(index<clipEnds.Length && Math.Abs(t-ClipStart(index))<near)t=ClipStart(index);
                foreach(double mark in project.Markers) if(Math.Abs(t-mark)<near){t=mark;break;}
            }
            return t;
        }
        void SeekPixel(int x){if(project!=null&&Seek!=null)Seek(TimeAt(x));}
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);if(project==null)return;
            if(e.Button==MouseButtons.Left || e.Button==MouseButtons.Right){
                Focus();float y=e.Y/scale;int row=(int)Math.Floor((y-RulerHeight-ClipHeight)/LaneHeight);
                if(e.X<Gutter){
                    if(e.Button==MouseButtons.Left && y<RulerHeight){labelsCollapsed=!labelsCollapsed;navigation.Invalidate();Invalidate();QueueVisibleImages();}
                    else if(row>=0 && row<lanes.Count && lanes[row].Blocks.Count>0 && FocusLane!=null)FocusLane(lanes[row].Blocks[0].Page);
                    return;
                }
                if(e.Button==MouseButtons.Left && blade && y>=RulerHeight && row<0){
                    if(SplitRequested!=null)SplitRequested(TimeAt(e.X));return;
                }
                Capture=e.Button==MouseButtons.Left;SeekPixel(e.X);
                if(row>=0 && row<lanes.Count && FocusLane!=null){var hit=lanes[row].Blocks.FirstOrDefault(b=>b.Start<=playhead && playhead<=b.End);if(hit!=null)FocusLane(hit.Page);}
            }
        }
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture && e.Button==MouseButtons.Left)SeekPixel(e.X);}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);Capture=false;}
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if(project==null || Duration<=0 || Width<=0)return;
            double t=left+Span*(e.X-Gutter)/Math.Max(1,Width-Gutter);
            if((ModifierKeys&Keys.Shift)!=0) left+=e.Delta<0?Span/4:-Span/4;
            else {zoom=Math.Max(1,Math.Min(64,zoom*(e.Delta>0?1.5:1/1.5)));left=t-Span*(e.X-Gutter)/Math.Max(1,Width-Gutter);}
            ChangeView(left);if(ZoomChanged!=null)ZoomChanged();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){imageTimer.Dispose();if(work!=null)work.Cancel();if(!navigation.IsDisposed)navigation.Dispose();foreach(var image in images.Values)if(image!=null)image.Dispose();images.Clear();}
            base.Dispose(disposing);
        }
    }
}
