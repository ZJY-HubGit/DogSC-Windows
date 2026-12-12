using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DogSC
{
    internal sealed partial class EffectsInspector
    {
        EffectMove SelectedMove(bool create)
        {
            double t=time();var m=S.Moves.LastOrDefault(k=>t>=k.Start && t<k.Start+k.Duration);
            if(m==null && create){double start=Math.Max(0,Math.Min(t,P.Duration-.1));m=new EffectMove{Start=start,Duration=Math.Max(.1,Math.Min(3,P.Duration-start)),Zoom=1.35,Ease=.7};S.Moves.Add(m);}return m;
        }
        SceneKey Key(SceneTrack track,bool create)
        {
            double t=time();var k=S.SceneKeys.LastOrDefault(a=>a.Track==track && t>=a.Start && t<a.Start+a.Duration);
            if(k==null && create){double start=Math.Max(0,Math.Min(t,P.Duration-.1));k=new SceneKey{Track=track,Start=start,Duration=Math.Max(.1,Math.Min(3,P.Duration-start))};S.SceneKeys.Add(k);}return k;
        }
        void MotionPage()
        {
            string[] focusMode={"自动跟随","手动定位"};Segment(focusMode,null,S.FollowCursor?focusMode[0]:focusMode[1],i=>Change(()=>S.FollowCursor=i==0));
            Preview(true);var move=SelectedMove(false);
            DrawLabel("X    "+(move==null?50:move.X).ToString("0")+"%",M+1,y,Body/2,23,11,Ink);
            DrawLabel("Y    "+(move==null?50:move.Y).ToString("0")+"%",M+Body/2,y,Body/2-23,23,11,Ink,false,StringAlignment.Far);
            Icon("target",W-M-17,y+4,15,Soft);HitArea("焦点居中",new RectangleF(W-M-24,y,24,23),()=>Change(()=>{var m=SelectedMove(true);m.X=m.Y=50;}));y+=29;
            var hint=new RectangleF(M,y,Body,25);Fill(hint,Group,12);Icon("cursorMotion",M+8,y+6,13,Soft);
            DrawLabel("录制鼠标位置 · 调整焦点切换为手动定位",M+26,y,Body-32,25,9.8f,Soft);y+=32;
            Section("运镜类型");var types=new[]{"缩放","屏幕 3D"};Segment(types,new[]{"zoom","cube"},mode,i=>mode=types[i]);
            if(mode!="缩放"){Screen3D();return;}
            Section("缩放曲线");
            float groupTop=y;TileGroup(254);double z=move==null?1.35:move.Zoom,
                rise=move==null?.7:move.Ease,fall=move==null?.7:move.ExitEase<0?move.Ease:move.ExitEase;
            DrawCurve(z,rise,fall,move==null?3:move.Duration);
            float col=Body/3;Dial(M+col*.5f,"放大",z,1,6,"×",v=>SelectedMove(true).Zoom=v);
            Dial(M+col*1.5f,"进入",rise,0,3,"s",v=>SelectedMove(true).Ease=v);
            Dial(M+col*2.5f,"退出",fall,0,3,"s",v=>SelectedMove(true).ExitEase=v);
            y+=88;
            DrawLabel("设定时长均可完整播放。",M+9,y,Body-18,18,9.5f,Soft);y+=20;
            var btn=new RectangleF(M+9,y,Body-18,24);Fill(btn,Well,12);Centered("将倍率应用到全部缩放",btn,10.7f,Ink,true);HitArea("将倍率应用到全部缩放",btn,()=>Change(()=>{foreach(var k in S.Moves)k.Zoom=z;}));
            y=Math.Max(y+32,groupTop+258);
            ActionRow(move==null?"在播放头添加缩放":"片段时间　"+move.Start.ToString("0.##")+"s – "+(move.Start+move.Duration).ToString("0.##")+"s",
                ()=>{if(move==null)Change(()=>SelectedMove(true));else invoke("effects");},move==null?"plus":"chevron");
        }
        void DrawCurve(double zoom,double enter,double exit,double duration)
        {
            float x=M+10,w=Body-20,top=y+4,h=95,baseY=top+h-9;
            using(var pen=new Pen(Color.FromArgb(60,Soft),.7f){DashStyle=DashStyle.Dot})for(int i=0;i<4;i++){float yy=top+7+i*18;g.DrawLine(pen,x+1,yy,x+w,yy);}
            for(int i=0;i<4;i++)DrawLabel(new[]{"6×","4×","3×","2×"}[i],x+w-23,top+i*18,23,13,8,Soft,false,StringAlignment.Far);
            float a=x+w*(float)Math.Min(.48,Math.Max(.025,enter/Math.Max(.1,duration))),b=x+w*(1-(float)Math.Min(.48,Math.Max(.025,exit/Math.Max(.1,duration))));
            float plateau=baseY-(float)(Math.Log(Math.Max(1.02,zoom))/Math.Log(6))*(h-12);
            using(var path=new GraphicsPath()){
                path.AddBezier(x,baseY,x+(a-x)*.6f,baseY,x+(a-x)*.45f,plateau,a,plateau);path.AddLine(a,plateau,b,plateau);
                path.AddBezier(b,plateau,b+(x+w-b)*.55f,plateau,b+(x+w-b)*.5f,baseY,x+w,baseY);
                using(var stroke=new Pen(Ink,2))g.DrawPath(stroke,path);
                path.AddLine(x+w,baseY,x,baseY);path.CloseFigure();using(var wash=new SolidBrush(Color.FromArgb(23,Ink)))g.FillPath(wash,path);
            }
            foreach(var p in new[]{new PointF(a,plateau),new PointF(b,plateau),new PointF(x+w,baseY)}){
                g.FillEllipse(Well==Color.White?Brushes.White:Brushes.Gray,p.X-4,p.Y-4,8,8);using(var pen=new Pen(Ink,2))g.DrawEllipse(pen,p.X-4,p.Y-4,8,8);}
            var plot=new RectangleF(x,top,w,h);HitArea("拖动曲线调整倍率与缓动",plot,(xx,yy)=>Change(()=>{
                var m=SelectedMove(true);m.Zoom=Math.Round(1+Clamp((baseY-top-yy*h)/(h-12))*5,2);
                if(xx<.5)m.Ease=Clamp(xx)*m.Duration;else m.ExitEase=(1-Clamp(xx))*m.Duration;
            }),true);
            DrawLabel("进入",x,baseY+6,40,16,9,Soft);Centered("保持",new RectangleF(x+40,baseY+6,w-80,16),9,Soft);DrawLabel("退出",x+w-40,baseY+6,40,16,9,Soft,false,StringAlignment.Far);y+=114;
        }
        void Dial(float cx,string label,double val,double min,double max,string unit,Action<double> set)
        {
            float cy=y+24,r=23;var box=new RectangleF(cx-r,cy-r,r*2,r*2);
            double pct=Clamp((val-min)/(max-min));
            if(pressed!=null && pressed.Name==label && pressed.Drag)pct=Clamp(pct+(origin.Y-point.Y)/95);
            using(var basePen=new Pen(Color.FromArgb(52,Soft),2.6f){StartCap=LineCap.Round,EndCap=LineCap.Round})g.DrawArc(basePen,box,134,272);
            using(var pen=new Pen(Ink,2.4f){StartCap=LineCap.Round,EndCap=LineCap.Round}){
                if(pct>0)g.DrawArc(pen,box,134,(float)(272*pct));double a=(134+272*pct)*Math.PI/180;
                g.DrawLine(pen,cx+(float)Math.Cos(a)*15,cy+(float)Math.Sin(a)*15,cx+(float)Math.Cos(a)*9.5f,cy+(float)Math.Sin(a)*9.5f);
            }
            Centered((min+pct*(max-min)).ToString("0.##")+unit,new RectangleF(cx-35,y+48,70,17),10.7f,Ink,true);
            Centered(label,new RectangleF(cx-35,y+64,70,17),10.2f,Soft);
            HitArea(label,new RectangleF(cx-34,y,68,81),(a,b)=>{
                if(Math.Abs(origin.Y-point.Y)<3){NumberPopover(label,val,min,max,v=>Change(()=>set(v)));return;}
                double v2=Math.Round(min+Clamp((val-min)/(max-min)+(origin.Y-point.Y)/95)*(max-min),2);
                Change(()=>set(v2));},true);
        }
        void NumberPopover(string label,double initial,double min,double max,Action<double> apply)
        {
            double selected=initial;
            var sheet=new EffectsValueSheet(label,initial.ToString("0.##"),s=>Double.TryParse(s,out selected) && selected>=min && selected<=max);
            MacSheet.Own(sheet,FindForm());
            if(sheet.ShowDialog()==true)apply(selected);
        }
        void Screen3D()
        {
            var k=Key(SceneTrack.屏幕,false)??new SceneKey();
            Section("屏幕姿态");TileGroup(204);
            Bar("左右倾斜",k.RotationY,-60,60,"°",v=>Key(SceneTrack.屏幕,true).RotationY=v);
            Bar("上下倾斜",k.RotationX,-60,60,"°",v=>Key(SceneTrack.屏幕,true).RotationX=v);
            Bar("平面旋转",k.RotationZ,-90,90,"°",v=>Key(SceneTrack.屏幕,true).RotationZ=v);
            Bar("透视深度",k.Perspective,0,2,"×",v=>Key(SceneTrack.屏幕,true).Perspective=v);y+=10;
            Section("聚焦虚化");var names=Enum.GetNames(typeof(SceneFocus));Segment(names,null,k.Focus.ToString(),i=>Change(()=>Key(SceneTrack.屏幕,true).Focus=(SceneFocus)i));
            TileGroup(57);Bar("虚化强度",k.Blur*100,0,100,"%",v=>Key(SceneTrack.屏幕,true).Blur=v/100);y+=5;
            ActionRow("编辑运镜片段",()=>invoke("effects"),"sliders");
        }
        void CameraPage()
        {
            var camera=S.Layers.FirstOrDefault(l=>l.IsCamera);
            Preview(false);if(camera==null){Section("摄像头轨道");ActionRow("选择或添加叠加视频",()=>invoke("effects"),"camera");return;}
            var layout=camera.CameraBase??new CameraPose();Action<Action<CameraPose>> edit=a=>Change(()=>{if(camera.CameraBase==null)camera.CameraBase=new CameraPose();a(camera.CameraBase);});
            Section("构图");var names=new[]{"原始","正方形","圆形"};Segment(names,new[]{"display","shapeRounded","shapeCircle"},layout.Shape.ToString(),i=>edit(c=>c.Shape=(CameraFrame)i));
            TileGroup(210);Bar("大小",layout.Size*100,1,120,"%",v=>{if(camera.CameraBase==null)camera.CameraBase=layout;layout.Size=v/100;});
            Bar("位置 X",layout.X*100,0,100,"%",v=>{camera.CameraBase=layout;layout.X=v/100;});Bar("位置 Y",layout.Y*100,0,100,"%",v=>{camera.CameraBase=layout;layout.Y=v/100;});
            Bar("圆角",layout.Roundness*100,0,100,"%",v=>{camera.CameraBase=layout;layout.Roundness=v/100;});y+=9;
            ActionRow("摄像头运镜",()=>invoke("effects"),"camera");
            Section("美颜");TileGroup(109);
            Bar("磨皮",camera.CameraSmoothing*100,0,100,"%",v=>{foreach(var l in S.Layers.Where(l=>l.IsCamera))l.CameraSmoothing=v/100;});
            Bar("美白",camera.CameraWhitening*100,0,100,"%",v=>{foreach(var l in S.Layers.Where(l=>l.IsCamera))l.CameraWhitening=v/100;});y+=9;
        }
        void SoundPage()
        {
            Section("声音");double volume=P.Clips.Count==0?1:P.Clips[0].Volume;
            TileGroup(66);Bar("原声",volume*100,0,200,"%",v=>{foreach(var c in P.Clips)c.Volume=v/100;});y+=10;
            var tracks=S.Layers.Where(l=>l.Type=="Audio"||l.Type=="Video" && !l.IsCamera).ToList();
            foreach(var layer in tracks){Section(String.IsNullOrEmpty(layer.File)?"合成声音":System.IO.Path.GetFileName(layer.File));TileGroup(59);
                Bar("音量",layer.Volume*100,0,200,"%",v=>layer.Volume=v/100);Toggle("有声时压低音乐",layer.Duck,v=>layer.Duck=v);}
            ActionRow("添加音乐或音效",()=>invoke("effects"),"plus");ActionRow("生成语音字幕",()=>invoke("captions"),"subtitle");
        }
        void CursorPage()
        {
            Section("指针样式");
            ActionRow(S.PointerShape.ToString(),()=>PointerOptions(typeof(CursorShape),S.PointerShape,v=>Change(()=>S.PointerShape=(CursorShape)v)),"cursor");
            TileGroup(160);Bar("指针大小",S.PointerSize>0?S.PointerSize:1,.2,6,"×",v=>S.PointerSize=v);
            Bar("静止隐藏",S.PointerIdle,0,10,"s",v=>S.PointerIdle=v);Bar("时间校准",S.PointerOffset,-2,2,"s",v=>S.PointerOffset=v);y+=9;
            Toggle("点击反馈",S.ClickFeedback,v=>S.ClickFeedback=v);Toggle("自动跟随",S.FollowCursor,v=>S.FollowCursor=v);
            if(S.ClickFeedback){
                ActionRow(S.PointerClickStyle.ToString(),()=>PointerOptions(typeof(PointerClick),S.PointerClickStyle,v=>Change(()=>S.PointerClickStyle=(PointerClick)v)),"sparkle");
                TileGroup(112);Bar("点击大小",S.PointerClickScale,.4,3,"×",v=>S.PointerClickScale=v);
                Bar("不透明度",S.PointerClickOpacity*100,5,100,"%",v=>S.PointerClickOpacity=v/100);
                ActionRow("点击颜色",()=>{using(var color=new ColorDialog{Color=CursorArtwork.ColorOf(S),FullOpen=true})if(color.ShowDialog(FindForm())==DialogResult.OK)Change(()=>S.PointerClickColor=ColorTranslator.ToHtml(color.Color));},"eyedropper");
            }
        }
        void PointerOptions(Type type,object current,Action<object> choose){
            var menu=new ContextMenuStrip();foreach(object value in Enum.GetValues(type)){
                object item=value;var option=new ToolStripMenuItem(item.ToString()){Checked=item.Equals(current)};option.Click+=delegate{choose(item);};menu.Items.Add(option);
            }menu.Closed+=delegate{menu.Dispose();};menu.Show(Cursor.Position);
        }
        void OpeningPage()
        {
            Preview(false);Section("开场动效");
            if(S.Opening==null&&S.Intro>0){
                Toggle("启用淡入",true,v=>S.Intro=v?1:0);TileGroup(60);Bar("淡入时长",S.Intro,0,6,"s",v=>S.Intro=v);
                ActionRow("切换到分层开场",()=>Change(()=>{S.Opening=new OpeningSequence{Enabled=true,Duration=Math.Max(.4,Math.Min(8,S.Intro))};S.Intro=0;}),"sparkle");return;
            }
            var op=S.Opening;Toggle("启用开场",op!=null&&op.Enabled,v=>{if(S.Opening==null)S.Opening=new OpeningSequence();S.Opening.Enabled=v;});
            if(op==null || !op.Enabled)return;
            Section("动效预设");Segment(OpeningSequence.Presets,null,op.Preset,i=>Change(()=>op.Preset=OpeningSequence.Presets[i]));
            Section("运动曲线");string[] curves={"平滑","利落","柔和"};
            Segment(curves,null,curves[Math.Max(0,Array.IndexOf(OpeningSequence.Curves,op.Curve))],i=>Change(()=>op.Curve=OpeningSequence.Curves[i]));
            TileGroup(op.Included.Length>1?108:60);Bar("总时长",op.Duration,.4,8,"s",v=>{op.Duration=v;op.Normalize();});
            if(op.Included.Length>1)Bar("元素间隔",op.Stagger,0,op.MaxStagger,"s",v=>op.Stagger=v);
            Section("元素与顺序");foreach(string id in op.Order){string role=id;Toggle(role,op.Included.Contains(role),v=>{
                op.Included=v?op.Included.Concat(new[]{role}).Distinct().ToArray():op.Included.Where(x=>x!=role).ToArray();op.Normalize();});}
            ActionRow("排列顺序",()=>{var menu=new ContextMenuStrip();foreach(string first in OpeningSequence.Roles)foreach(string second in OpeningSequence.Roles.Where(r=>r!=first)){
                string[] arrangement={first,second,OpeningSequence.Roles.First(r=>r!=first&&r!=second)};var opt=new ToolStripMenuItem(String.Join(" → ",arrangement)){Checked=op.Order.SequenceEqual(arrangement)};
                opt.Click+=delegate{Change(()=>op.Order=arrangement);};menu.Items.Add(opt);}menu.Closed+=delegate{menu.Dispose();};menu.Show(Cursor.Position);},"layers");
            ActionRow("预览开场",()=>invoke("openingPreview"),"play");
        }
    }
}

