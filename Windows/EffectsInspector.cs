using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace DogSC
{
    internal sealed partial class EffectsInspector : Panel
    {
        readonly Func<EditorProject> project;
        readonly Action<Action> change;
        readonly Action<string> invoke;
        readonly Func<double> time;
        readonly Surface face;
        readonly ToolTip tip=new ToolTip();
        readonly List<Hit> hits=new List<Hit>();
        readonly List<string> wallpapers=new List<string>();
        readonly Dictionary<string,Bitmap> thumbs=new Dictionary<string,Bitmap>();
        string page="frame",sub="背景",backTab="动效",mode="缩放",help="";
        Image preview; Graphics g;float scale=1,y;
        RectangleF previewArea;
        bool previewOnScreen;
        internal event Action PreviewRequested;
        internal bool NeedsPreview {
            get{
                if(!Visible || previewArea.IsEmpty || face==null)return false;
                var r=new RectangleF(face.Left+previewArea.X*scale,face.Top+previewArea.Y*scale,previewArea.Width*scale,previewArea.Height*scale);
                return r.IntersectsWith(ClientRectangle);
            }
        }
        Hit pressed;PointF point,origin; int focus=-1;
        const float W=260,M=11,Body=238;
        static Color Ink{get{return MacUi.Ink;}}static Color Soft{get{return MacUi.Quiet;}}static Color PanelColor{get{return MacUi.Panel;}}
        static Color Group{get{return MacUi.Inset;}}static Color Well{get{return PortPreferences.Dark?Color.FromArgb(62,62,66):Color.White;}}
        static Color OnInk{get{return PortPreferences.Dark?Color.FromArgb(35,35,38):Color.White;}}
        static readonly string[] KeysList={"frame","opening","zoom","cursor","camera","audio"}, Titles={"画面","开场","运镜","光标","摄像头","声音"},Icons={"scene","opening","zoom","cursorMotion","camera","speaker"};
        sealed class Hit{public RectangleF R;public string Name;public Action<float,float> Commit;public bool Drag;}
        sealed class Surface:Control
        {
            public Surface(){SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.Selectable,true);TabStop=true;}
            protected override bool IsInputKey(Keys key){return key==Keys.Left||key==Keys.Right||key==Keys.Up||key==Keys.Down||base.IsInputKey(key);}
        }
        internal EffectsInspector(Func<EditorProject> project,Action<Action> change,Action<string> invoke,Func<double> time)
        {
            this.project=project;this.change=change;this.invoke=invoke;this.time=time;Dock=DockStyle.Fill;AutoScroll=true;BackColor=PanelColor;
            face=new Surface{Name="EffectsInspectorSurface",AccessibleRole=AccessibleRole.Pane,AccessibleName="画面与运镜检查器",BackColor=PanelColor};Controls.Add(face);
            face.Paint+=delegate(object o,PaintEventArgs e){PaintPage(e.Graphics);};Resize+=delegate{fit();};HandleCreated+=delegate{fit();};
            Scroll+=delegate{CheckPreviewVisibility();};
            face.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;face.Focus();point=origin=Pos(e);pressed=Find(point);focus=hits.IndexOf(pressed);if(pressed!=null){face.Capture=true;face.Invalidate();}};
            face.MouseMove+=delegate(object sender,MouseEventArgs e){point=Pos(e);var hit=Find(point);
                string note=hit==null?"":hit.Name;if(note!=help){help=note;tip.SetToolTip(face,note);}
                if(pressed!=null && pressed.Drag)face.Invalidate();};
            face.MouseUp+=delegate(object sender,MouseEventArgs e){var selected=pressed;pressed=null;face.Capture=false;point=Pos(e);
                if(selected!=null && (selected.Drag || selected.R.Contains(point)))Apply(selected,point);face.Invalidate();};
            face.KeyDown+=delegate(object sender,KeyEventArgs e){if(hits.Count==0)return;if(e.KeyCode==Keys.Down || e.KeyCode==Keys.Right)focus=(focus+1)%hits.Count;
                else if(e.KeyCode==Keys.Up||e.KeyCode==Keys.Left)focus=(focus+hits.Count-1)%hits.Count;
                else if((e.KeyCode==Keys.Enter||e.KeyCode==Keys.Space) && focus>=0&&focus<hits.Count){var h=hits[focus];Apply(h,new PointF(h.R.X+h.R.Width/2,h.R.Y+h.R.Height/2));}
                else return;face.Invalidate();e.Handled=true;};
        }
        void Apply(Hit h,PointF p){try{h.Commit((p.X-h.R.X)/Math.Max(1,h.R.Width),(p.Y-h.R.Y)/Math.Max(1,h.R.Height));}catch(Exception e){MessageBox.Show(FindForm(),e.Message,"DogSC");}}
        PointF Pos(MouseEventArgs e){return new PointF(e.X/scale,e.Y/scale);}
        Hit Find(PointF p){for(int i=hits.Count-1;i>=0;i--)if(hits[i].R.Contains(p))return hits[i];return null;}
        void fit(){if(face==null || ClientSize.Width<2)return;face.Width=Math.Max(80,ClientSize.Width);scale=face.Width/W;face.Height=Math.Max(face.Height,ClientSize.Height);face.Invalidate();}
        protected override void Dispose(bool disposing){if(disposing){tip.Dispose();foreach(var b in thumbs.Values)if(b!=null)b.Dispose();}base.Dispose(disposing);}
        void CheckPreviewVisibility(){
            bool show=NeedsPreview;
            if(show && !previewOnScreen && IsHandleCreated && PreviewRequested!=null)
                BeginInvoke((Action)delegate{if(!IsDisposed && NeedsPreview && PreviewRequested!=null)PreviewRequested();});
            previewOnScreen=show;
        }
        public void SetPreview(Image image){preview=image;if(!face.IsDisposed && NeedsPreview)face.Invalidate(Rectangle.Ceiling(new RectangleF(previewArea.X*scale,previewArea.Y*scale,previewArea.Width*scale,previewArea.Height*scale)));}
        public void RefreshValues(){if(!face.IsDisposed)face.Invalidate();}
        public void ShowPage(string name)
        {
            string key=name??"frame";if(key=="motion")key="zoom";if(key=="sound")key="audio";
            if(key=="background"||key=="layout"||key=="mockup"){sub=key=="layout"?"布局":key=="mockup"?"样机":"背景";key="frame";}
            if(page!=key){previewArea=RectangleF.Empty;previewOnScreen=false;}
            page=key;AutoScrollPosition=Point.Empty;focus=-1;face.Invalidate();
        }
        void Change(Action edit){change(edit);face.Invalidate();}
        EditorProject P{get{return project();}} EffectsSettings S{get{return P.Effects;}}
        void PaintPage(Graphics drawing)
        {
            g=drawing;g.Clear(PanelColor);g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.ScaleTransform(scale,scale);hits.Clear();previewArea=RectangleF.Empty;y=5;
            if(P==null){g=null;return;}int index=Array.IndexOf(KeysList,page);
            float x=M, active=60, single=(Body-active)/5;
            for(int i=0;i<KeysList.Length;i++){
                bool on=i==index;float w=index<0?Body/6:on?active:single;int n=i;
                var rect=new RectangleF(x,y,w,32);if(on)Fill(rect,Ink,16);
                Color color=on?OnInk:Soft;
                if(on){Icon(Icons[i],rect.X+10,rect.Y+9,14,color);DrawLabel(Titles[i],rect.X+26,rect.Y,rect.Width-29,rect.Height,11,color,true);}
                else Icon(Icons[i],rect.X+(w-15)/2,rect.Y+8.5f,15,color);
                HitArea(Titles[i],rect,delegate{ShowPage(KeysList[n]);});x+=w;
            }
            y+=44;string title=index<0?page=="subtitle"?"字幕":page=="animation"?"动效":"叠加":Titles[index];
            DrawLabel(title,M+2,y,150,31,26,Ink,true);string scope=page=="zoom"?(mode=="缩放"?"缩放片段":"屏幕 3D"):"全片";float tag=scope.Length>2?58:34;
            var badge=new RectangleF(W-M-tag,y+8,tag,18);Fill(badge,Group,9);Centered(scope,badge,10,Soft,true);y+=44;
            switch(page){
                case "frame":FramePage();break;case "zoom":MotionPage();break;case "camera":CameraPage();break;case "audio":SoundPage();break;case "cursor":CursorPage();break;case "opening":OpeningPage();break;
                default:AdditionalPage();break;
            }
            if(face.Focused && focus>=0 && focus<hits.Count && Control.MouseButtons==MouseButtons.None && ShowFocusCues){var rr=hits[focus].R;using(var pen=new Pen(Soft,1){DashStyle=DashStyle.Dot})g.DrawRectangle(pen,rr.X,rr.Y,rr.Width,rr.Height);}
            int height=Math.Max(ClientSize.Height,(int)Math.Ceiling((y+12)*scale));
            if(face.Height!=height){face.Height=height;BeginInvoke((Action)fit);}g=null;CheckPreviewVisibility();
        }
        void Fill(RectangleF rect,Color color,float r){EffectsArtwork.Fill(g,color,rect,r);}
        void Icon(string name,float x,float top,float size,Color color){g.DrawImage(MacUi.Glyph(name,Math.Max(8,(int)Math.Round(size*scale)),color),x,top,size,size);}
        void DrawLabel(string text,float x,float top,float width,float height,float size,Color color,bool bold=false,StringAlignment align=StringAlignment.Near)
        {
            using(var brush=new SolidBrush(color))using(var fmt=new StringFormat{Alignment=align,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap})
                g.DrawString(PortLocale.T(text??""),MacUi.Font(size*96f/g.DpiY,bold),brush,new RectangleF(x,top,width,height),fmt);
        }
        void Centered(string s,RectangleF r,float size,Color c,bool bold=false){DrawLabel(s,r.X,r.Y,r.Width,r.Height,size,c,bold,StringAlignment.Center);}
        void HitArea(string name,RectangleF rect,Action action){HitArea(name,rect,delegate(float a,float b){action();},false);}
        void HitArea(string name,RectangleF rect,Action<float,float> action,bool drag){hits.Add(new Hit{R=rect,Name=name,Commit=action,Drag=drag});}
        void Section(string text){y+=5;DrawLabel(text,M+2,y,Body,18,10,Soft);y+=21;}
        void Segment(string[] labels,string[] glyphs,string active,Action<int> select,float x=M,float width=Body)
        {
            var track=new RectangleF(x,y,width,28);Fill(track,Group,14);float each=width/labels.Length;
            for(int i=0;i<labels.Length;i++){
                int n=i;var r=new RectangleF(x+each*i+1,y+1,each-2,26);bool on=labels[i]==active;
                if(on)Fill(r,Ink,13);Color color=on?OnInk:Soft;
                if(glyphs!=null){float textWidth=labels[i].Length*10.2f;float start=r.X+(r.Width-textWidth-17)/2;
                    Icon(glyphs[i],start,y+8,12,color);DrawLabel(labels[i],start+16,y,textWidth+5,28,10.7f,color,on);}
                else Centered(labels[i],r,11,color,on);
                HitArea(labels[i],r,delegate{select(n);face.Invalidate();});
            }y+=34;
        }
        void ActionRow(string name,Action action,string icon="chevron",float x=M,float w=Body)
        {
            var r=new RectangleF(x,y,w,29);Fill(r,Group,10);DrawLabel(name,x+10,y,w-36,29,11,Ink);Icon(icon,r.Right-23,y+8,13,Soft);
            HitArea(name,r,action);y+=35;
        }
        void Preview(bool focusEdit)
        {
            float height=focusEdit?137:113;var r=new RectangleF(M,y,Body,height);previewArea=r;Fill(r,Group,11);
            var inner=focusEdit?new RectangleF(M+6,y+6,Body-12,height-12):new RectangleF(M+37,y+15,Body-74,height-30);
            if(preview!=null){float f=Math.Min(inner.Width/preview.Width,inner.Height/preview.Height);
                inner=new RectangleF(inner.X+(inner.Width-preview.Width*f)/2,inner.Y+(inner.Height-preview.Height*f)/2,preview.Width*f,preview.Height*f);
                var state=g.Save();using(var p=EffectsArtwork.Round(inner,focusEdit?3:6)){g.SetClip(p);g.DrawImage(preview,inner);}g.Restore(state);}
            if(focusEdit){var move=SelectedMove(false);float cx=inner.X+inner.Width*(float)(move==null?.5:move.X/100),cy=inner.Y+inner.Height*(float)(move==null?.5:move.Y/100);
                g.FillEllipse(Brushes.White,cx-8,cy-8,16,16);g.FillEllipse(Brushes.Black,cx-3,cy-3,6,6);
                HitArea("拖动设置焦点",inner,(a,b)=>Change(delegate{var m=SelectedMove(true);m.X=Clamp(a)*100;m.Y=Clamp(b)*100;S.FollowCursor=false;}),true);}
            y+=height+8;
        }
        static double Clamp(double x){return Math.Max(0,Math.Min(1,x));}
        void Bar(string name,double value,double min,double max,string unit,Action<double> set,float x=M+9,float w=Body-18)
        {
            DrawLabel(name,x,y,w,17,10.5f,Soft);y+=18;
            var r=new RectangleF(x,y,w,21);double pct=Clamp((value-min)/(max-min));if(pressed!=null&&pressed.Name==name&&pressed.Drag)pct=Clamp((point.X-pressed.R.X)/pressed.R.Width);
            Fill(r,Well,11);float fill=(float)(r.Width*pct);if(fill>=2)Fill(new RectangleF(x+1,y+1,Math.Max(2,fill-2),19),Ink,9);
            string val=(min+(max-min)*pct).ToString(max-min>20?"0":"0.##")+unit;
            var textRect=fill>43?new RectangleF(x,y,fill,21):r;Centered(val,textRect,10,fill>43?OnInk:Ink,true);
            HitArea(name,r,(a,b)=>Change(delegate{set(Math.Round(min+Clamp(a)*(max-min),2));}),true);y+=28;
        }
        void TileGroup(float h){Fill(new RectangleF(M,y,Body,h),Group,12);y+=8;}
        void Toggle(string name,bool on,Action<bool> setter)
        {
            var r=new RectangleF(M,y,Body,33);DrawLabel(name,M+3,y,Body-48,33,12,Ink);var t=new RectangleF(r.Right-35,y+8,31,17);
            Fill(t,on?Ink:Group,9);Fill(new RectangleF(t.X+(on?16:2),t.Y+2,13,13),on?OnInk:Soft,6.5f);
            HitArea(name,r,()=>Change(()=>setter(!on)));y+=35;
        }
        void FramePage()
        {
            var pages=new[]{"背景","布局","样机"};
            Segment(pages,new[]{"layers","layout","window"},sub,i=>sub=pages[i]);
            Preview(false);
            if(sub=="背景") {BackgroundPage();return;}
            if(sub=="布局")
            {
                Section("屏幕布局");TileGroup(112);
                Bar("边距",S.Padding,0,45,"%",v=>S.Padding=v);
                Bar("圆角",S.Radius,0,160," px",v=>S.Radius=(int)v);y+=8;
                Toggle("阴影",S.Shadow,v=>S.Shadow=v);
                ActionRow("画幅与分辨率",()=>invoke("output"),"aspect");
                ActionRow("裁切画面",()=>invoke("trim"),"crop");return;
            }
            Section("外框");string[] names={"无边框","macOS 窗口","浏览器","iPhone","iPad"}, ids={"","windowLight","browserLight","devicePhone","deviceTablet"};
            for(int i=0;i<ids.Length;i++){int n=i;string curr=S.Mockup??"";bool selected=i==0?String.IsNullOrEmpty(curr):curr.StartsWith(ids[i].Replace("Light",""));
                ActionRow(names[i],()=>Change(()=>{S.Mockup=ids[n];if(n!=0){if(S.Padding<5)S.Padding=8;if(S.Radius==0)S.Radius=16;}
                }),selected?"check":"chevron");}
            if((S.Mockup??"").StartsWith("window")||(S.Mockup??"").StartsWith("browser")){
                Toggle("深色外观",S.Mockup.EndsWith("Dark"),v=>S.Mockup=S.Mockup.StartsWith("window")?(v?"windowDark":"windowLight"):(v?"browserDark":"browserLight"));
                ActionRow("标题  "+S.MockupTitle,()=>TextPopover("标题",S.MockupTitle,v=>Change(()=>S.MockupTitle=v)),"pencil");}
        }
        void BackgroundPage()
        {
            Section("背景素材");string[] tabs={"壁纸","网格","动效","自定"};
            int rows=backTab=="网格"?2:1;float span=backTab=="网格"||backTab=="动效"?rows*69+150:backTab=="壁纸"?126:138;
            TileGroup(span);
            Segment(tabs,new[]{"image","grid","waveform","photoAdd"},backTab,i=>backTab=tabs[i],M+6,Body-12);
            if(backTab=="壁纸"){
                LoadWallpapers();if(wallpapers.Count==0)ActionRow("选择壁纸…",ChooseImage,"image",M+8,Body-16);
                else {var files=wallpapers.Take(3).ToArray();Tiles(files,files.Select(s=>Path.GetFileNameWithoutExtension(s)).ToArray(),true);}
                if(wallpapers.Count>0)ActionRow("浏览壁纸…",ChooseImage,"folder",M+8,Body-16);y+=4;return;
            }
            if(backTab=="自定"){
                ActionRow("选择图片或视频…",ChooseImage,"photoAdd",M+8,Body-16);
                ActionRow("纯色背景",()=>{
                    using(var d=new ColorDialog{FullOpen=true,Color=ColorTranslator.FromHtml(S.Background)})if(d.ShowDialog(FindForm())==DialogResult.OK)
                        Change(()=>{S.BackgroundFile="";S.PatternId="";S.Background=ColorTranslator.ToHtml(d.Color);PadForBackground();});
                },"eyedropper",M+8,Body-16);return;
            }
            bool motion=backTab=="动效";
            Tiles(motion?EffectsArtwork.Flows:EffectsArtwork.Patterns,motion?new[]{"流金缓移网格","暖星漫步点阵","蓝白流体云幕"}:new[]{"深色网格","浅色网格","深色点阵","浅色点阵","等角网格"},false);
            Bar("图案大小",S.PatternScale,.4,3,"×",v=>S.PatternScale=v);
            Bar("不透明度",S.PatternOpacity*100,0,100,"%",v=>S.PatternOpacity=v/100);y+=8;
        }
        void Tiles(string[] keys,string[] names,bool image)
        {
            float side=(Body-28)/3;for(int i=0;i<keys.Length;i++)
            {
                int n=i;var rect=new RectangleF(M+8+(side+6)*(i%3),y,side,side);
                var state=g.Save();using(var path=EffectsArtwork.Round(rect,7)){g.SetClip(path);g.TranslateTransform(rect.X,rect.Y);
                    if(image){Bitmap b;if(!thumbs.TryGetValue(keys[i],out b)){try{using(var src=Image.FromFile(keys[i]))b=new Bitmap(src,128,85);}catch(Exception){b=null;}thumbs[keys[i]]=b;}if(b!=null)g.DrawImage(b,0f,0f,side,side);}
                    else EffectsArtwork.Pattern(g,(int)Math.Ceiling(side),(int)Math.Ceiling(side),keys[i],1,1,0,true);
                }g.Restore(state);
                var label=new RectangleF(rect.X+3,rect.Bottom-28,rect.Width-6,25);Fill(label,Color.FromArgb(153,0,0,0),8);
                string name=names[i];if(name.Length>5)name=name.Substring(0,4)+"\n"+name.Substring(4);
                using(var b=new SolidBrush(Color.White))using(var f=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})g.DrawString(name,MacUi.Font(9.5f*96/g.DpiY,true),b,label,f);
                if((image?S.BackgroundFile:S.PatternId)==keys[i])using(var p=new Pen(Ink,2))using(var path=EffectsArtwork.Round(rect,7))g.DrawPath(p,path);
                HitArea(names[i],rect,()=>Change(()=>{S.PatternId=image?"":keys[n];S.BackgroundFile=image?keys[n]:"";PadForBackground();}));
                if(i%3==2 || i==keys.Length-1)y+=side+7;
            }
            y+=4;
        }
        void PadForBackground(){if(S.Padding==0)S.Padding=8.5;}
        void ChooseImage()
        {
            using(var d=new OpenFileDialog{Filter="背景图片或视频|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.mp4;*.mov;*.m4v;*.mkv;*.webm;*.avi;*.wmv;*.mts;*.m2ts"})if(d.ShowDialog(FindForm())==DialogResult.OK){
                string path=d.FileName;if(LoopingWallpaper.IsVideo(path))EditorRender.Probe(path);else using(var verify=Image.FromFile(path)){}
                Change(()=>{S.BackgroundFile=path;S.PatternId="";PadForBackground();});}
        }
        void LoadWallpapers()
        {
            if(wallpapers.Count>0)return;
            var current=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop","Wallpaper",null) as string;
            if(!String.IsNullOrEmpty(current) && File.Exists(current))wallpapers.Add(current);
            string win=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Web","Wallpaper");
            if(Directory.Exists(win))try{foreach(var f in Directory.EnumerateFiles(win,"*.jpg",SearchOption.AllDirectories).Take(64))if(!wallpapers.Contains(f))wallpapers.Add(f);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        void TextPopover(string title,string value,Action<string> apply)
        {
            var sheet=new EffectsValueSheet(title,value,null,title.EndsWith("JSON",StringComparison.OrdinalIgnoreCase));
            MacSheet.Own(sheet,FindForm());
            if(sheet.ShowDialog()==true)apply(sheet.Value);
        }
        void AdditionalPage()
        {
            Preview(false);
            if(page=="subtitle"){
                Section("全部字幕的样式");
                var style=CaptionAppearance.Read(S);
                ActionRow("字体　"+style.Family,()=>{using(var f=new FontDialog())if(f.ShowDialog(FindForm())==DialogResult.OK)Change(()=>CaptionAppearance.Edit(S).FontFamily=f.Font.Name);},"text");
                int fi=Array.IndexOf(CaptionAppearance.Fonts,style.FontDesign);
                Segment(CaptionAppearance.FontLabels,null,String.IsNullOrWhiteSpace(style.FontFamily)&&fi>=0?CaptionAppearance.FontLabels[fi]:"",i=>Change(()=>{
                    var st=CaptionAppearance.Edit(S);st.FontFamily="";st.FontDesign=CaptionAppearance.Fonts[i];}));
                Toggle("粗体",style.Bold,v=>CaptionAppearance.Edit(S).Bold=v);
                ActionRow("文字颜色  "+style.TextColor,()=>{using(var d=new ColorDialog{Color=Color.FromArgb(style.ColorValue.R,style.ColorValue.G,style.ColorValue.B),FullOpen=true})
                    if(d.ShowDialog(FindForm())==DialogResult.OK)Change(()=>CaptionAppearance.Edit(S).TextColor=String.Format("#{0:X2}{1:X2}{2:X2}",d.Color.R,d.Color.G,d.Color.B));},"palette");
                TileGroup(156);Bar("字号",style.FontScale*100,2,9,"%",v=>CaptionAppearance.Edit(S).FontScale=v/100);
                Bar("底框",100*style.BackgroundOpacity,0,100,"%",v=>CaptionAppearance.Edit(S).BackgroundOpacity=v/100);
                Bar("离底部",style.BottomMargin*100,2,60,"%",v=>CaptionAppearance.Edit(S).BottomMargin=v/100);
                int mi=Array.IndexOf(CaptionAppearance.Modes,style.Entrance);
                Segment(CaptionAppearance.ModeLabels,null,CaptionAppearance.ModeLabels[Math.Max(0,mi)],i=>Change(()=>CaptionAppearance.Edit(S).Entrance=CaptionAppearance.Modes[i]));
                Toggle("显示第二语言",style.ShowsSecondary,v=>CaptionAppearance.Edit(S).ShowsSecondary=v);
                Toggle("在顶部显示",S.SubtitleTop,v=>S.SubtitleTop=v);
                ActionRow("编辑双语字幕／导入 SRT",()=>invoke("effects"),"subtitle");ActionRow("识别语音字幕",()=>invoke("captions"),"waveform");return;
            }
            var l=S.Layers.LastOrDefault(a=>!a.IsCamera && a.Type!="Audio" && ((page=="animation")== (a.Type=="Motion")) && a.Start<=time() && (a.Duration==0 || time()<a.Start+a.Duration));
            if(l!=null)
            {
                if(l.Type=="Blur"||l.Type=="Spot"){
                    Section("区域效果");string[] names={"柔化","突出"};Segment(names,new[]{"regionBlur","spotlight"},l.Type=="Blur"?names[0]:names[1],i=>Change(()=>l.Type=i==0?"Blur":"Spot"));
                }
                Section("位置与尺寸");TileGroup(160);
                Bar("位置 X",l.X,0,100,"%",v=>l.X=v);Bar("位置 Y",l.Y,0,100,"%",v=>l.Y=v);Bar("宽度",l.Width,1,100,"%",v=>l.Width=v);
                if(l.Type=="Video"||l.Type=="Image"||l.Type=="Motion")
                {
                    Section("布局");string[] source={"画中画","铺满画布"};Segment(source,new[]{"layout","expand"},l.Fill?source[1]:source[0],i=>Change(()=>l.Fill=i==1));
                    TileGroup(107);Bar("蒙版圆角",l.Radius,0,160," px",v=>l.Radius=(int)v);Bar("进入与退出",l.Fade,0,3,"s",v=>l.Fade=v);
                    if(l.Type=="Video") {Section("声音与速度");TileGroup(107);Bar("播放速度",l.Rate,.125,8,"×",v=>l.Rate=v);Bar("音量",l.Volume*100,0,200,"%",v=>l.Volume=v/100);}
                    if(l.Type=="Motion") ActionRow("动效参数",()=>TextPopover("动效参数 JSON",l.Parameters,v=>Change(()=>l.Parameters=v)),"sliders");
                }
                Section("叠放顺序"); string[] orders={"置底","下移","上移","置顶"};Segment(orders,null,"",i=>Change(()=>{
                    int before=S.Layers.IndexOf(l);S.Layers.Remove(l);int after=i==0?0:i==1?Math.Max(0,before-1):i==2?Math.Min(S.Layers.Count,before+1):S.Layers.Count;S.Layers.Insert(after,l);
                }));
            }
            ActionRow("编辑轨道",()=>invoke("effects"),"layers");ActionRow("素材箱",()=>invoke("library"),"folder");
        }
    }
}



