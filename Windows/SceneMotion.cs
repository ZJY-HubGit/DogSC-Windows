using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    public partial class EffectsSettings {
        List<SceneKey> sceneKeys=new List<SceneKey>();
        [Browsable(false)] public List<SceneKey> SceneKeys {get{return sceneKeys;}set{sceneKeys=value??new List<SceneKey>();}}
    }
    public enum SceneTrack { 屏幕, 摄像头 }
    public enum SceneEase { 线性, 二次方缓动, 三次方缓动, 五次平滑, 弹簧, 自定义曲线 }
    public enum SceneFocus { 关闭, 径向, 线性 }
    public enum CameraFrame { 原始, 正方形, 圆形, 横向, 纵向, 全屏 }
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public class CameraPose {
        [DisplayName("布局")] public CameraFrame Shape {get;set;}
        [DisplayName("水平停靠（0–1）")] public double X {get;set;}
        [DisplayName("垂直停靠（0–1）")] public double Y {get;set;}
        [DisplayName("大小（短边比例）")] public double Size {get;set;}
        [DisplayName("圆度（0–1）")] public double Roundness {get;set;}
        [DisplayName("不透明度（0–1）")] public double Opacity {get;set;}
        public CameraPose(){Shape=CameraFrame.正方形;X=.86;Y=.82;Size=.35;Roundness=.5;Opacity=1;}
        public override string ToString(){return Shape.ToString();}
    }
    public class SceneKey {
        [Browsable(false)] public string Id{get;set;}
        [Browsable(false)] public string GroupId{get;set;}
        [Category("片段"),DisplayName("作用轨道")] public SceneTrack Track{get;set;}
        [Category("片段"),DisplayName("开始（秒）")] public double Start{get;set;}
        [Category("片段"),DisplayName("持续时间（秒）")] public double Duration{get;set;}
        [Category("片段"),DisplayName("进入时长（秒）")] public double Enter{get;set;}
        [Category("片段"),DisplayName("回落时长（0 保持）")] public double Return{get;set;}
        [Category("片段"),DisplayName("缓动曲线")] public SceneEase Easing{get;set;}
        [Browsable(false)] public double EnterOffset{get;set;}
        [Browsable(false)] public double ReturnOffset{get;set;}
        [Category("自定义曲线")] public double X1{get;set;}
        [Category("自定义曲线")] public double Y1{get;set;}
        [Category("自定义曲线")] public double X2{get;set;}
        [Category("自定义曲线")] public double Y2{get;set;}
        [Category("屏幕"),DisplayName("焦点 X（0–1）")] public double X{get;set;}
        [Category("屏幕"),DisplayName("焦点 Y（0–1）")] public double Y{get;set;}
        [Category("屏幕"),DisplayName("平面缩放")] public double Scale{get;set;}
        [Category("屏幕"),DisplayName("上下倾斜（度）")] public double RotationX{get;set;}
        [Category("屏幕"),DisplayName("左右倾斜（度）")] public double RotationY{get;set;}
        [Category("屏幕"),DisplayName("平面旋转（度）")] public double RotationZ{get;set;}
        [Category("屏幕"),DisplayName("透视深度（0–2）")] public double Perspective{get;set;}
        [Category("景深"),DisplayName("虚化形状")] public SceneFocus Focus{get;set;}
        [Category("景深"),DisplayName("跟随运镜焦点")] public bool FocusFollowsAnchor{get;set;}
        [Category("景深"),DisplayName("清晰中心 X（0–1）")] public double FocusX{get;set;}
        [Category("景深"),DisplayName("清晰中心 Y（0–1）")] public double FocusY{get;set;}
        [Category("景深"),DisplayName("清晰区宽度")] public double FocusSize{get;set;}
        [Category("景深"),DisplayName("过渡柔和度")] public double Softness{get;set;}
        [Category("景深"),DisplayName("虚化强度")] public double Blur{get;set;}
        [Category("景深"),DisplayName("暗角强度")] public double Dimming{get;set;}
        [Category("景深"),DisplayName("线性方向（度）")] public double Angle{get;set;}
        [Category("摄像头"),DisplayName("目标构图")] public CameraPose Camera{get;set;}
        public SceneKey(){Id=Guid.NewGuid().ToString();Duration=2;Enter=.55;Return=.55;Easing=SceneEase.三次方缓动;X1=.65;X2=.35;Y2=1;
            X=Y=FocusX=FocusY=.5;Scale=1;RotationY=16;Perspective=.65;FocusSize=.4;Softness=.5;Blur=.55;Camera=new CameraPose();}
        public override string ToString(){return String.Format("{0:0.##} – {1:0.##} 秒　{2}",Start,Start+Duration,Track);}
    }
    internal static partial class SceneMotion {
        internal static void Validate(EffectsSettings e){
            foreach(var k in e.SceneKeys){
                if(k==null || k.Camera==null || !Within(k.Start,0,864000) || !Within(k.Duration,.001,864000) || !Within(k.Enter,0,600) || !Within(k.Return,0,600) ||
                    !Within(k.Scale,.01,100) || !Within(k.Perspective,0,2) || !Within(k.FocusSize,.01,1) || !Within(k.Camera.Size,.01,1.2) ||
                    new[]{k.RotationX,k.RotationY,k.RotationZ,k.Angle}.Any(v=>!Within(v,-360,360)) ||
                    new[]{k.X,k.Y,k.FocusX,k.FocusY,k.Softness,k.Blur,k.Dimming,k.Camera.X,k.Camera.Y,k.Camera.Roundness,k.Camera.Opacity,k.EnterOffset,k.ReturnOffset,k.X1,k.X2,k.Y1,k.Y2}.Any(v=>!Within(v,0,1)))
                    throw new ArgumentException("运镜参数超出有效范围，请检查时间、角度、比例和焦点位置。");
            }
        }
        static bool Within(double x,double low,double high){return x>=low && x<=high;}
        static CameraPose CameraFrom(Map layout,Map t){
            string shape=layout.Str("kind")=="fullscreen"?"fullscreen":layout.Str("shape","original");
            CameraFrame f=shape=="fullscreen"?CameraFrame.全屏:(shape=="square"||shape=="方形"||shape=="连续圆角")?CameraFrame.正方形:(shape=="circle"||shape=="圆形")?CameraFrame.圆形:
                (shape=="horizontal"||shape=="横向"||shape=="圆角矩形")?CameraFrame.横向:(shape=="vertical"||shape=="纵向")?CameraFrame.纵向:CameraFrame.原始;
            var p=t.Obj("position");return new CameraPose{X=p.Num("x",.86),Y=p.Num("y",.82),Shape=f,Size=t.Num("size",.35),Roundness=t.Num("roundness",.5),Opacity=t.Num("opacity",1)};
        }
        internal static void ImportCameraBase(EffectLayer layer,Map camera){
            layer.IsCamera=true;
            var layout=new Map{{"kind",camera.Flag("isFullscreen")?"fullscreen":"shape"},{"shape",camera.Str("shape","original")}};
            layer.CameraBase=CameraFrom(layout,camera);
            var beauty=camera.Obj("beauty");
            layer.CameraSmoothing=Math.Max(0,Math.Min(1,beauty.Num("smoothing")));
            layer.CameraWhitening=Math.Max(0,Math.Min(1,beauty.Num("whitening")));
        }
        internal static void Import(EffectsSettings settings,Map timeline){
            foreach(var mode in new[]{SceneTrack.屏幕,SceneTrack.摄像头})foreach(var item in timeline.Rows(mode==SceneTrack.屏幕?"screenMotionClips":"cameraMotionClips")){
                var timing=item.Obj("timing");var t=item.Obj("target");var p=t.Obj("position");var curve=timing.Obj("customCurve");
                var k=new SceneKey{Track=mode,Id=item.Str("id",Guid.NewGuid().ToString()),GroupId=item.Str("groupID"),
                    Start=timing.Num("startTime"),Duration=timing.Num("duration",.7),Enter=timing.Num("leadInDuration",timing.Num("duration",.7)),Return=timing.Num("returnDuration"),
                    EnterOffset=timing.Num("leadInProgressOffset"),ReturnOffset=timing.Num("returnProgressOffset"),X1=curve.Num("x1",.65),Y1=curve.Num("y1"),X2=curve.Num("x2",.35),Y2=curve.Num("y2",1),
                    X=p.Num("x",.5),Y=p.Num("y",.5),Scale=t.Num("scale",1),RotationX=t.Num("rotationX"),RotationY=t.Num("rotationY"),RotationZ=t.Num("rotationZ"),Perspective=t.Num("perspective",.65)};
                SceneEase ease;if(Enum.TryParse(timing.Str("easing"),out ease))k.Easing=ease;
                if(mode==SceneTrack.摄像头)k.Camera=CameraFrom(t.Obj("layout"),t);
                var focus=item.Obj("focusEffect");
                if(focus!=null){k.Focus=focus.Str("shape","linear")=="linear"?SceneFocus.线性:SceneFocus.径向;k.FocusFollowsAnchor=focus.Str("target")!="fixed" && focus.Get("shape")!=null;
                    k.FocusX=focus.Obj("center").Num("x",.5);k.FocusY=focus.Obj("center").Num("y",.5);k.Angle=focus.Num("angleDegrees");k.FocusSize=focus.Num("size",.45);
                    k.Blur=focus.Num("blur",.35);k.Softness=focus.Num("softness",.5);k.Dimming=focus.Get("shape")==null?0:focus.Num("dimming",.18);}
                settings.SceneKeys.Add(k);
            }
        }
        internal static TabPage Page(Func<EffectsSettings> current){
            var page=new TabPage("3D 与摄像头运镜");var bar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true};
            var split=new SplitContainer{Dock=DockStyle.Fill,Width=680,SplitterDistance=225};var list=new ListBox{Dock=DockStyle.Fill};
            var grid=new PropertyGrid{Dock=DockStyle.Fill,ToolbarVisible=false};
            Action reload=delegate{int index=list.SelectedIndex;list.Items.Clear();list.Items.AddRange(current().SceneKeys.Cast<object>().ToArray());
                if(list.Items.Count>0)list.SelectedIndex=Math.Min(Math.Max(index,0),list.Items.Count-1);else grid.SelectedObject=null;};
            foreach(var track in new[]{SceneTrack.屏幕,SceneTrack.摄像头}){
                var selected=track;var b=new Button{Text="添加"+track+"运镜",AutoSize=true};b.Click+=delegate{var all=current().SceneKeys;
                    var last=all.Where(k=>k.Track==selected).OrderBy(k=>k.Start).LastOrDefault();var kf=new SceneKey{Track=selected,Start=last==null?0:last.Start+last.Duration};
                    if(selected==SceneTrack.摄像头){kf.Camera.X=.24;kf.Camera.Size=.48;}all.Add(kf);reload();list.SelectedIndex=list.Items.Count-1;};bar.Controls.Add(b);}
            var remove=new Button{Text="删除",AutoSize=true};remove.Click+=delegate{if(list.SelectedIndex>=0){current().SceneKeys.RemoveAt(list.SelectedIndex);reload();}};bar.Controls.Add(remove);
            list.SelectedIndexChanged+=delegate{grid.SelectedObject=list.SelectedItem;};grid.PropertyValueChanged+=delegate{if(list.SelectedIndex>=0)list.Items[list.SelectedIndex]=grid.SelectedObject;};
            page.Enter+=delegate{reload();};split.Panel1.Controls.Add(list);split.Panel2.Controls.Add(grid);page.Controls.Add(split);page.Controls.Add(bar);return page;
        }
    }
}

