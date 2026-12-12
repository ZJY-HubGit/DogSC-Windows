using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using WPF = System.Windows.Controls;

namespace DogSC
{
    internal class EditorDialog : Form
    {
        protected TableLayoutPanel Grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(14) };
        protected int Rows;
        protected EditorDialog(string title, int height)
        {
            SuspendLayout(); AutoScaleMode=AutoScaleMode.Dpi; AutoScaleDimensions=new SizeF(96,96);
            Text = title; ClientSize = new Size(400,height); Font = new Font("Microsoft YaHei UI",9F);
            StartPosition=FormStartPosition.CenterParent; MinimizeBox=false; MaximizeBox=false; FormBorderStyle=FormBorderStyle.FixedDialog;
            Grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48)); Grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));
            Controls.Add(Grid);
        }
        protected void Row(string title, Control control)
        {
            Grid.RowStyles.Add(new RowStyle(SizeType.Absolute,35));
            Grid.Controls.Add(new Label { Text=title,TextAlign=ContentAlignment.MiddleLeft,Dock=DockStyle.Fill },0,Rows);
            control.Anchor=AnchorStyles.Left|AnchorStyles.Right; Grid.Controls.Add(control,1,Rows++);
        }
        protected void Done(Func<bool> accept)
        {
            var cancel=MacUi.DialogButton("取消");cancel.DialogResult=DialogResult.Cancel;
            var ok=MacUi.DialogButton("确定");
            ok.Click+=delegate { if(accept()) DialogResult=DialogResult.OK; };
            var buttons=new FlowLayoutPanel { Dock=DockStyle.Bottom, FlowDirection=FlowDirection.RightToLeft, Height=45, Padding=new Padding(0,3,10,0) };
            buttons.Controls.Add(cancel); buttons.Controls.Add(ok); Controls.Add(buttons); AcceptButton=ok; CancelButton=cancel;
            ResumeLayout(true);
        }
        protected static NumericUpDown Numeric(double v,double min,double max,decimal step,int places)
        {
            return new NumericUpDown { Minimum=(decimal)min,Maximum=(decimal)max,Value=(decimal)Math.Min(max,Math.Max(v,min)),Increment=step,DecimalPlaces=places };
        }
    }
    internal class EditorClipDialog : EditorDialog
    {
        public EditorClipDialog(EditorClip c,double duration) : base("调整片段 · "+Path.GetFileName(c.File),370)
        {
            var start=Numeric(c.Start,0,duration,0.1M,3); Row("素材入点（秒）",start);
            var end=Numeric(c.End,0,duration,0.1M,3); Row("素材出点（秒）",end);
            var speed=Numeric(c.Speed,0.125,100,0.125M,3); Row("播放速度（倍）",speed);
            var volume=Numeric(c.Volume*100,0,400,5,0); Row("原声音量（%）",volume);
            var left=Numeric(c.CropLeft,0,90,1,1); Row("裁掉左边（%）",left);
            var right=Numeric(c.CropRight,0,90,1,1); Row("裁掉右边（%）",right);
            var top=Numeric(c.CropTop,0,90,1,1); Row("裁掉上边（%）",top);
            var bottom=Numeric(c.CropBottom,0,90,1,1); Row("裁掉下边（%）",bottom);
            Done(delegate {
                if(end.Value<=start.Value || left.Value+right.Value>95 || top.Value+bottom.Value>95) { MessageBox.Show(this,"出点必须晚于入点，画面宽度和高度须各保留至少 5%。"); return false; }
                c.Start=(double)start.Value; c.End=(double)end.Value; c.Speed=(double)speed.Value; c.Volume=(double)volume.Value/100;
                c.CropLeft=(double)left.Value; c.CropRight=(double)right.Value; c.CropTop=(double)top.Value; c.CropBottom=(double)bottom.Value; return true;
            });
        }
    }
    internal class EditorOutputDialog : EditorDialog
    {
        public EditorOutputDialog(EditorProject p) : base("导出设置",310)
        {
            int[] heights={0,720,1080,1440,2160};
            var res=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList }; res.Items.AddRange(new[]{"原始素材","720p","1080p","1440p","2160p（4K）"}); res.SelectedIndex=Math.Max(0,Array.IndexOf(heights,p.Height)); Row("输出分辨率",res);
            double[] aspects={0,16/9.0,9/16.0,1,4/3.0,3/4.0,21/9.0};
            var aspect=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList}; aspect.Items.AddRange(new[]{"跟随第一个素材","16∶9","9∶16","1∶1","4∶3","3∶4","21∶9","自定义"});
            int initial=Array.FindIndex(aspects, a=>Math.Abs(a-p.CanvasAspect)<.001);aspect.SelectedIndex=initial<0?aspects.Length:initial;Row("画布比例",aspect);
            var custom=Numeric(p.CanvasAspect>0?p.CanvasAspect:16/9.0,.125,8,.01M,4);custom.Enabled=initial<0;aspect.SelectedIndexChanged+=delegate {custom.Enabled=aspect.SelectedIndex==aspects.Length;};Row("自定义宽高比",custom);
            var fps=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList }; fps.Items.AddRange(new[]{"30 FPS","60 FPS"}); fps.SelectedIndex=p.Fps==60?1:0; Row("帧率",fps);
            var codec=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList };codec.Items.AddRange(new[]{"H.264","HEVC（H.265）"});codec.SelectedIndex=p.VideoCodec=="hevc"?1:0;Row("视频编码",codec);
            var qualities=new[]{"compact","high","maximum"};var quality=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList };quality.Items.AddRange(new[]{"体积优先","高质量","极致"});quality.SelectedIndex=Array.IndexOf(qualities,p.Quality);Row("画质",quality);
            Done(delegate {p.Height=heights[res.SelectedIndex]; p.Fps=fps.SelectedIndex==1?60:30; p.CanvasAspect=custom.Enabled?(double)custom.Value:aspects[aspect.SelectedIndex];p.VideoCodec=codec.SelectedIndex==0?"h264":"hevc";p.Quality=qualities[quality.SelectedIndex];return true;});
        }
    }
    internal class EditorExportDialog : Form
    {
        volatile bool cancel;
        bool finished;
        readonly Label description=new Label { Text="准备导出…", Dock=DockStyle.Top, Height=32, AutoEllipsis=true };
        public EditorExportDialog(EditorProject p,string output)
        {
            Text="DogSC · 正在渲染"; ClientSize=new Size(490,128); StartPosition=FormStartPosition.CenterParent; FormBorderStyle=FormBorderStyle.FixedDialog; MaximizeBox=false; MinimizeBox=false;
            Padding=new Padding(14); Font=new Font("Microsoft YaHei UI",9F);
            var bar=new ProgressBar { Style=ProgressBarStyle.Marquee, Dock=DockStyle.Top,Height=17 };
            var stop=MacUi.DialogButton("取消导出");stop.Dock=DockStyle.Bottom;
            Action stopRender=delegate {cancel=true;stop.Enabled=false;description.Text="正在取消…";};
            stop.Click+=delegate {stopRender();}; Controls.Add(bar); Controls.Add(description); Controls.Add(stop);
            FormClosing+=delegate(object o,FormClosingEventArgs e){if(!finished){stopRender();e.Cancel=true;}};
            Shown+=async delegate {
                Exception failure=null;
                try {
                    string previous=null;
                    await Task.Run(delegate {EditorRender.Export(p,output,delegate(string s) {
                        if(cancel)throw new OperationCanceledException();
                        if(previous!=s) {previous=s;BeginInvoke((Action)delegate {if(!cancel)description.Text=s;});}
                    });});
                }
                catch(Exception e) { failure=e; }
                finished=true;
                if(failure!=null && !(failure is OperationCanceledException)) MessageBox.Show(this,failure.Message,"导出失败",MessageBoxButtons.OK,MessageBoxIcon.Error);
                DialogResult=failure==null?DialogResult.OK:DialogResult.Cancel;
            };
        }
    }
    internal class EditorMovie : Form
    {
        public EditorMovie(string path,double start=0,double end=Double.MaxValue,double speed=1)
        {
            bool loop=end<Double.MaxValue;
            Text=(loop?"片段循环预览":"合成预览")+" · DogSC"; Size=new Size(860,550); StartPosition=FormStartPosition.CenterParent;
            var movie=new WPF.MediaElement {Source=new Uri(path),LoadedBehavior=WPF.MediaState.Manual};
            var host=new ElementHost { Dock=DockStyle.Fill, Child=movie, BackColor=Color.Black };
            var play=MacUi.DialogButton("暂停");play.Dock=DockStyle.Bottom;bool playing=true;
            play.Click+=delegate {if(playing)movie.Pause();else movie.Play();playing=!playing;play.Text=playing?"暂停":"播放";};
            Action restart=delegate {movie.Position=TimeSpan.FromSeconds(start);movie.SpeedRatio=speed;movie.Play();};
            var timer=new Timer{Interval=40};timer.Tick+=delegate {if(loop && playing && movie.Position.TotalSeconds>=end)restart();};
            movie.MediaOpened+=delegate {restart();timer.Start();};
            movie.MediaEnded+=delegate {if(loop)restart();else{playing=false;movie.Stop();play.Text="重新播放";}};
            movie.MediaFailed+=delegate {play.Enabled=false;play.Text="无法在系统播放器中播放此文件";};
            Controls.Add(host);Controls.Add(play);Shown+=delegate {movie.Play();};FormClosed+=delegate {timer.Stop();timer.Dispose();movie.Close();};
        }
    }
}
