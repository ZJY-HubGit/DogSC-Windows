using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Windows.Forms;

namespace DogSC
{
    public class EffectFilePicker : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context) { return UITypeEditorEditStyle.Modal; }

        public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
        {
            using (var picker = new OpenFileDialog { Title = "选择素材", CheckFileExists = true })
                return picker.ShowDialog() == DialogResult.OK ? picker.FileName : value;
        }
    }

    public class EffectLayer
    {
        [Category("运镜"),DisplayName("使用摄像头运镜轨道")] public bool IsCamera {get;set;}
        [Category("运镜"),DisplayName("基础摄像头构图")] public CameraPose CameraBase {get;set;}
        [Category("美颜"), DisplayName("磨皮 (0–1)")] public double CameraSmoothing { get; set; }
        [Category("美颜"), DisplayName("美白 (0–1)")] public double CameraWhitening { get; set; }
        [Browsable(false)] public string Id { get; set; }
        [Browsable(false)] public string Type { get; set; }
        [Browsable(false)] public bool BuiltinDesign { get; set; }
        [Category("声音"), DisplayName("合成音符 JSON")] public string Notes { get; set; }
        [Category("动效"), DisplayName("参数 JSON"), Description("例如 {\"title\":\"发布会\",\"accent\":\"#426dff\"}。")] public string Parameters { get; set; }
        [Category("素材"), DisplayName("文件"), Editor(typeof(EffectFilePicker), typeof(UITypeEditor))]
        public string File { get; set; }
        [Category("时间"), DisplayName("开始位置（秒）")] public double Start { get; set; }
        [Category("时间"), DisplayName("素材入点（秒）")] public double SourceStart { get; set; }
        [Category("时间"), DisplayName("持续时间（秒）"), Description("0 表示播放至素材或时间线结束。")] public double Duration { get; set; }
        [Category("时间"), DisplayName("播放速度"), Description("0.125 至 100 倍。")] public double Rate { get; set; }
        [Category("声音"), DisplayName("音量"), Description("0 静音，1 原声，最高 4 倍。")] public double Volume { get; set; }
        [Category("声音"), DisplayName("主音轨讲话时压低音量")] public bool Duck { get; set; }
        [Category("画面"), DisplayName("宽度（画布 %）")] public double Width { get; set; }
        [Category("画面"), DisplayName("高度（画布 %）"), Description("仅用于模糊和高亮区域。")] public double Height { get; set; }
        [Category("画面"), DisplayName("水平中心位置（%）")] public double X { get; set; }
        [Category("画面"), DisplayName("垂直中心位置（%）")] public double Y { get; set; }
        [Category("画面"), DisplayName("蒙版圆角（像素）")] public int Radius { get; set; }
        [Category("画面"), DisplayName("铺满画布")] public bool Fill { get; set; }
        [Category("时间"), DisplayName("淡入淡出（秒）")] public double Fade { get; set; }

        public EffectLayer()
        {
            Id = Guid.NewGuid().ToString("N");
            Type = "Video"; File = ""; Rate = 1; Volume = 1; Width = 32; Height = 25; X = 78; Y = 77;
        }

        public override string ToString()
        {
            string name = Type == "Motion" ? "动效" : Type == "Audio" ? "音频" : Type == "Video" ? "视频" : Type == "Image" ? "图片" : Type == "Blur" ? "模糊" : "聚光";
            return String.Format("{0:0.##}s    {1}   {2}", Start, name, System.IO.Path.GetFileName(File));
        }
    }

    public class EffectMove
    {
        [DisplayName("开始（秒）")] public double Start { get; set; }
        [DisplayName("持续时间（秒）")] public double Duration { get; set; }
        [DisplayName("缩放倍率")] public double Zoom { get; set; }
        [DisplayName("焦点 X（%）")] public double X { get; set; }
        [DisplayName("焦点 Y（%）")] public double Y { get; set; }
        [DisplayName("缓动时间（秒）")] public double Ease { get; set; }
        [DisplayName("退出时间（秒，-1 随进入）")] public double ExitEase {get;set;}
        public EffectMove() { ExitEase=-1; Duration = 3; Ease = 0.4; Zoom = 1.6; X = 50; Y = 50; }
        public override string ToString() { return String.Format("{0:0.##} – {1:0.##}s    ×{2:0.##}", Start, Start + Duration, Zoom); }
    }

    public partial class EffectsSettings
    {
        [Browsable(false)] public List<EffectLayer> Layers { get; set; }
        [Browsable(false)] public List<EffectMove> Moves { get; set; }
        [Category("画布"), DisplayName("留白（短边 %）")] public double Padding { get; set; }
        [Category("画布"), DisplayName("背景颜色"), Description("十六进制颜色，例如 #253049。")] public string Background { get; set; }
        [Category("画布"), DisplayName("背景图片"), Editor(typeof(EffectFilePicker), typeof(UITypeEditor))] public string BackgroundFile { get; set; }
        [Category("画布"), DisplayName("圆角（像素）")] public int Radius { get; set; }
        [Category("画布"), DisplayName("阴影")] public bool Shadow { get; set; }
        [Category("画布"), DisplayName("样机边框（像素）")] public int Border { get; set; }
        [Category("运镜"), DisplayName("自动跟随录制光标")] public bool FollowCursor { get; set; }
        [Category("运镜"), DisplayName("显示录制时的点击反馈")] public bool ClickFeedback { get; set; }
        [Category("运镜"), DisplayName("水平透视（−30 至 30）")] public double Tilt { get; set; }
        [Category("运镜"), DisplayName("开场淡入（秒）")] public double Intro { get; set; }
        [Browsable(false)] public string SubtitleFile { get; set; }
        [Browsable(false)] public string SubtitleText { get; set; }
        [Browsable(false)] public string SubtitleFont { get; set; }
        [Browsable(false)] public int SubtitleSize { get; set; }
        [Browsable(false)] public bool SubtitleTop { get; set; }
        [Browsable(false)] public bool SubtitleFade { get; set; }
        public EffectsSettings()
        {
            Layers = new List<EffectLayer>(); Moves = new List<EffectMove>();
            Background = "#253049"; BackgroundFile = ""; SubtitleFile = ""; SubtitleText = ""; SubtitleFont = "Microsoft YaHei"; SubtitleSize = 20;
        }
    }
}






