using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DogSC
{
    internal sealed class CaptureRegion : Form {
        internal Rectangle Selection;
        Point start, end; bool dragging;
        internal CaptureRegion(){
            FormBorderStyle=FormBorderStyle.None; StartPosition=FormStartPosition.Manual; Bounds=SystemInformation.VirtualScreen;
            TopMost=true; ShowInTaskbar=false; BackColor=Color.Black; Opacity=.38; DoubleBuffered=true;
            Cursor=Cursors.Cross; KeyPreview=true;
            KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Escape)DialogResult=DialogResult.Cancel;};
        }
        Rectangle LocalRect(){return Rectangle.FromLTRB(Math.Min(start.X,end.X),Math.Min(start.Y,end.Y),Math.Max(start.X,end.X),Math.Max(start.Y,end.Y));}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;start=end=e.Location;dragging=Capture=true;}
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(dragging){end=e.Location;Invalidate();}}
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e); if(!dragging)return; end=e.Location;dragging=Capture=false;
            Rectangle r=LocalRect();if(r.Width<8 || r.Height<8){Invalidate();return;}
            Selection=new Rectangle(PointToScreen(r.Location),r.Size);DialogResult=DialogResult.OK;
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(dragging){Rectangle r=LocalRect();using(var pen=new Pen(Color.White,3))e.Graphics.DrawRectangle(pen,r);
                e.Graphics.DrawString(r.Width+" × "+r.Height,SystemFonts.MessageBoxFont,Brushes.White,r.X+6,r.Y+5);}
            else e.Graphics.DrawString("拖动选择录制区域　·　Esc 取消",SystemFonts.CaptionFont,Brushes.White,PointToClient(Cursor.Position)+new Size(20,20));
        }
    }

    internal sealed class CapturePrompt : Form {
        readonly Label previous=new Label(), current=new Label(), next=new Label();
        readonly Timer timer=new Timer(); readonly string[] lines; int row;
        internal CapturePrompt(string text){
            lines=text.Split(new[]{"\r\n","\n"},StringSplitOptions.RemoveEmptyEntries);
            Text="DogSC 提词器"; TopMost=true; Size=new Size(510,220); BackColor=Color.FromArgb(28,30,35);
            var table=new TableLayoutPanel {Dock=DockStyle.Fill,RowCount=4,ColumnCount=1}; Controls.Add(table);
            foreach(Label label in new[]{previous,current,next}){ label.Dock=DockStyle.Fill;label.TextAlign=ContentAlignment.MiddleCenter;label.AutoEllipsis=true;
                label.ForeColor=label==current?Color.White:Color.Silver; label.Font=new Font("Microsoft YaHei UI",label==current?15:10); table.Controls.Add(label);}
            table.RowStyles.Add(new RowStyle(SizeType.Percent,24));table.RowStyles.Add(new RowStyle(SizeType.Percent,52));
            table.RowStyles.Add(new RowStyle(SizeType.Percent,24));table.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
            var bar=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false};
            var back=MacUi.DialogButton("上一行");var forward=MacUi.DialogButton("下一行");var run=MacUi.DialogButton("自动朗读");
            var speed=new NumericUpDown {Minimum=1,Maximum=60,Value=4,Width=44}; var unit=new Label {Text="秒 / 行",AutoSize=true,ForeColor=Color.White};
            bar.Controls.AddRange(new Control[]{back,forward,run,speed,unit});table.Controls.Add(bar);
            back.Click+=delegate{MoveRow(-1);};forward.Click+=delegate{MoveRow(1);};run.Click+=delegate{timer.Enabled=!timer.Enabled;run.Text=timer.Enabled?"暂停":"自动朗读";};
            speed.ValueChanged+=delegate{timer.Interval=(int)speed.Value*1000;}; timer.Interval=4000;
            timer.Tick+=delegate{if(row+1<lines.Length)MoveRow(1);else {timer.Stop();run.Text="自动朗读";}};MoveRow(0);
            Shown+=delegate{if(!CaptureNative.SetWindowDisplayAffinity(Handle,0x11))Text+="（当前系统可能录入此窗）";};
        }
        void MoveRow(int by){if(lines.Length==0)return;row=Math.Max(0,Math.Min(lines.Length-1,row+by));current.Text=lines[row];
            previous.Text=row>0?lines[row-1]:"";next.Text=row+1<lines.Length?lines[row+1]:"";}
        protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    }

    public sealed partial class CaptureForm : Form {
        public string RecordingPath {get;private set;}
        readonly ComboBox mode=Combo(),target=Combo(),camera=Combo(),mic=Combo(),fps=Combo(),encoder=Combo();
        readonly CheckBox system=Check("录制系统声音"),pointer=Check("录入系统光标"),trace=Check("保存光标轨迹"),prompt=Check("录制时显示提词器");
        readonly TextBox script=new TextBox {Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill};
        readonly TextBox folder=new TextBox {Dock=DockStyle.Fill,ReadOnly=true};
        string status;
        readonly Timer timer=new Timer{Interval=30};
        readonly List<CaptureSegment> segments=new List<CaptureSegment>();
        CaptureSegment active,pendingStop;
        CapturePlan plan;
        CapturePrompt prompter;
        Rectangle area;
        string session;
        bool busy,loading,saveFailed; System.Threading.CancellationTokenSource cancelWork;
        int registered;
        static ComboBox Combo(){return new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};}
        static CheckBox Check(string text){return new CheckBox{Text=text,AutoSize=true,Anchor=AnchorStyles.Left};}
        public CaptureForm(){
            InitializeIsland();
            mode.Items.AddRange(new object[]{"显示器","窗口","区域","仅摄像头"});mode.SelectedIndexChanged+=delegate{Targets();};mode.SelectedIndex=0;
            fps.Items.AddRange(new object[]{"30","60"});fps.SelectedIndex=0;
            encoder.Items.AddRange(new object[]{"自动","软件 H.264","NVIDIA","Intel","AMD"});encoder.SelectedIndex=0;
            camera.Items.Add("关闭");camera.SelectedIndex=0;mic.Items.Add("关闭");mic.SelectedIndex=0;
            ApplyRecorderPreferences();
            FormClosing+=delegate(object s,FormClosingEventArgs e){
                if(busy){e.Cancel=true;if(cancelWork!=null)cancelWork.Cancel();return;}
                if(saveFailed){Reset();return;} if(plan!=null){e.Cancel=true;BeginInvoke(new Action(async delegate{await StopOrPause(true);}));}
            };
            timer.Tick+=delegate{Tick();};Shown+=async delegate{SyncIsland();await Devices();SyncIsland();};
            status="Ctrl+Alt+R 结束录制　·　Ctrl+Alt+P 暂停或继续　·　Ctrl+Alt+M 标记";
        }
        static string SafeTitle(string text){
            string name=new string((text??"").Where(c=>!Path.GetInvalidFileNameChars().Contains(c)).Take(96).ToArray()).Trim().TrimEnd('.');
            if(Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase))name="_"+name;
            return name;
        }
        void Targets(){
            if(mode.SelectedIndex<0)return;target.Items.Clear();

            if(mode.SelectedIndex==0)foreach(var screen in Screen.AllScreens)target.Items.Add(new CaptureNative.Target{Bounds=screen.Bounds,Name=screen.DeviceName+"　"+screen.Bounds.Width+" × "+screen.Bounds.Height+(screen.Primary?"（主显示器）":"")});
            if(mode.SelectedIndex==1)foreach(var w in CaptureNative.Windows())target.Items.Add(w);
            if(mode.SelectedIndex==2)target.Items.Add(area.IsEmpty?"尚未选择区域":area.ToString());
            if(mode.SelectedIndex==3)target.Items.Add("使用下方摄像头");
            if(target.Items.Count>0)target.SelectedIndex=0;
        }
        void SelectRegion(){
            WindowState=FormWindowState.Minimized;
            try {using(var picker=new CaptureRegion())if(picker.ShowDialog()==DialogResult.OK)area=picker.Selection;}
            finally {WindowState=FormWindowState.Normal;Activate();Targets();}
        }
        async Task Devices(){
            if(loading || busy)return;loading=true;SyncIsland();
            try{
                var microphones=await Task.Run(()=>{try{return CaptureAudio.Microphones();}catch(COMException){return new List<CaptureAudio.Endpoint>();}catch(InvalidCastException){return new List<CaptureAudio.Endpoint>();}});
                if(IsDisposed || Disposing)return;
                mic.Items.Clear();mic.Items.Add("关闭");mic.Items.Add("系统默认麦克风");foreach(var m in microphones)mic.Items.Add(m);mic.SelectedIndex=0;
                string text=await Task.Run(delegate{
                    var info=CaptureTools.Tool("ffmpeg","-hide_banner -list_devices true -f dshow -i dummy");
                    using(var p=Process.Start(info)){var names=p.StandardError.ReadToEndAsync();if(!p.WaitForExit(7000)){p.Kill();p.WaitForExit();throw new IOException("摄像头枚举超时，可继续录屏或刷新设备列表。");}return names.Result;}
                });
                if(IsDisposed || Disposing)return;
                camera.Items.Clear();camera.Items.Add("关闭");
                foreach(Match m in Regex.Matches(text,"(?m)\\] \"(.+?)\" \\((?:video|none)\\)"))
                    if(!camera.Items.Contains(m.Groups[1].Value))camera.Items.Add(m.Groups[1].Value);
                camera.SelectedIndex=0;
            }catch(Exception ex){if(!IsDisposed)status=ex.Message;}
            finally{loading=false;if(!IsDisposed)SyncIsland();}
        }
        async Task Begin(){
            if(busy || loading)return;
            var selected=target.SelectedItem as CaptureNative.Target;
            if(mode.SelectedIndex==2 && area.IsEmpty)SelectRegion();
            if(mode.SelectedIndex==2 && area.IsEmpty)return;
            if(mode.SelectedIndex<=1 && selected==null){status="请选择可用的录制对象。";return;}
            if(mode.SelectedIndex==3 && camera.SelectedIndex<=0){status="请先选择摄像头。";return;}
            if(prompt.Checked && String.IsNullOrWhiteSpace(script.Text)){EditMemo();return;}
            SaveRecorderPreferences();
            var input=mic.SelectedItem as CaptureAudio.Endpoint;
            var next=new CapturePlan {Bounds=selected!=null?selected.Bounds:area,Window=selected==null?IntPtr.Zero:selected.Hwnd,
                Camera=camera.SelectedIndex>0?camera.SelectedItem.ToString():null,MicId=input==null?null:input.Id,CameraOnly=mode.SelectedIndex==3,
                Microphone=mic.SelectedIndex>0,SystemAudio=system.Checked,Fps=int.Parse(fps.Text),Encoder=encoder.Text,Pointer=pointer.Checked,Trace=trace.Checked,Codec=captureCodec,MaxHeight=limitHeight,Title=SafeTitle(draftName)};
            try{session=Path.Combine(folder.Text,DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")+" "+Guid.NewGuid().ToString("N").Substring(0,6));Directory.CreateDirectory(session);}
            catch(Exception ex){Fail(ex);return;}
            try{if((hideIcons || hideTaskbar) && !next.CameraOnly && next.Window==IntPtr.Zero){shellVisibility=new CaptureShell();shellVisibility.Begin(hideIcons,hideTaskbar);}}
            catch(Exception ex){RestoreDesktop();Fail(ex);return;}
            plan=next;
            registered=0;
            if(CaptureNative.RegisterHotKey(Handle,1,0x4003,(uint)Keys.M))registered|=1;
            if(CaptureNative.RegisterHotKey(Handle,2,0x4003,(uint)Keys.R))registered|=2;
            if(CaptureNative.RegisterHotKey(Handle,3,0x4003,(uint)Keys.P))registered|=4;
            keepOffScreen=!CaptureNative.SetWindowDisplayAffinity(Handle,0x11);
            if(prompt.Checked)ShowPrompter();
            await Resume();
        }
        async Task Resume(){
            if(busy || plan==null)return;
            busy=true;cancelWork=new System.Threading.CancellationTokenSource();
            CaptureSegment segment=null;Exception startupError=null;
            try{
                segment=new CaptureSegment(plan,Path.Combine(session,(segments.Count+1).ToString("D4")+"-"+Guid.NewGuid().ToString("N").Substring(0,4)));
                status="正在打开采集设备…";
                SyncIsland();if(keepOffScreen)WindowState=FormWindowState.Minimized;
                await Task.Run(()=>segment.Start(cancelWork.Token));cancelWork.Token.ThrowIfCancellationRequested();active=segment;

                timer.Start();Tick();SyncIsland();
            } catch(Exception ex){startupError=ex;}
            try{
                if(startupError!=null){
                    if(segment!=null)await Task.Run(()=>segment.Dispose());
                    WindowState=FormWindowState.Normal;Activate();
                    if(segments.Count==0)Reset();
                    if(startupError is OperationCanceledException)status="已取消启动";else Fail(startupError);
                }
            }finally{cancelWork.Dispose();cancelWork=null;busy=false;SyncIsland();}
        }
        async Task StopOrPause(bool finish){
            if(busy || plan==null)return;busy=true;timer.Stop();SyncIsland();
            try{
                saveFailed=false;var s=active??pendingStop;active=null;
                if(s!=null){
                    pendingStop=s;
                    status="正在结束当前片段…";await Task.Run(()=>s.Stop());segments.Add(s);pendingStop=null;
                }
                WindowState=FormWindowState.Normal;Activate();
                if(!finish){
                    status="已暂停";
                }else{
                    RestoreDesktop();if(prompter!=null){prompter.Close();prompter=null;}
                    cancelWork=new System.Threading.CancellationTokenSource();status="正在保存视频与声音…";SyncIsland();
                    RecordingPath=await Task.Run(()=>CaptureExport.Export(session,segments,cancelWork.Token));
                    Reset();busy=false;DialogResult=DialogResult.OK;Close();
                }
            }catch(Exception ex){
                WindowState=FormWindowState.Normal;Activate();string recover=session;
                if(segments.Count>0 || pendingStop!=null){
                    saveFailed=true;
                    status=ex is OperationCanceledException?"保存已取消，可重试。":"保存未完成，可重试。";
                }else Reset();
                if(!(ex is OperationCanceledException))Fail(new IOException(ex.Message+"\n已采集素材保存在："+recover));
            }finally{if(cancelWork!=null){cancelWork.Dispose();cancelWork=null;}busy=false;SyncIsland();}
        }
        void Tick(){
            if(active==null)return;
            double now=CaptureAudio.UtcNow();
            Rectangle bounds=plan.Window==IntPtr.Zero?plan.Bounds:CaptureNative.ClientBounds(plan.Window);
            if(active.Trace!=null && bounds.Width>0 && bounds.Height>0){
                Point p=Cursor.Position;double x=Math.Max(0,Math.Min(1,(p.X-bounds.X)/(double)bounds.Width)),y=Math.Max(0,Math.Min(1,(p.Y-bounds.Y)/(double)bounds.Height));
                try { active.Trace.WriteLine(CaptureTools.Number(now)+","+CaptureTools.Number(x)+","+CaptureTools.Number(y)+","+((CaptureNative.GetAsyncKeyState(1)&0x8000)!=0?"1":"0")); }
                catch(IOException){active.Trace.Dispose();active.Trace=null;status="光标轨迹写入失败";}
            }
            double seconds=Math.Max(0,now-active.Main.StartUtc)+segments.Sum(s=>s.Duration);
            string hot=(registered&2)!=0?"　Ctrl+Alt+R 结束":"　还原窗口可结束";
            status="录制 "+TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss")+hot+((registered&1)!=0?"　Ctrl+Alt+M 标记":"")+"　"+active.Method+" / "+plan.Encoder+"　标记 "+(active.Markers.Count+segments.Sum(s=>s.Markers.Count));
            Text="● "+status;UpdateClock(seconds);
            if(active.Main.Exited || (active.Camera!=null && active.Camera.Exited) || active.Audio.Any(a=>a.Error!=null))
                BeginInvoke(new Action(async delegate{await StopOrPause(true);}));
        }
        void AddMarker(){if(!busy && active!=null)active.Markers.Add(CaptureAudio.UtcNow());}
        protected override void WndProc(ref Message m){
            if(m.Msg==0x0216)islandMoving=true; // WM_MOVING is sent during a native drag.
            if(m.Msg==0x0232 && islandMoving){ // WM_EXITSIZEMOVE has the final window bounds.
                islandMoving=false;draggedCenter=new Point(Left+Width/2,Top+Height/2);
                LayoutIsland();
            }
            if(m.Msg==0x312 && !busy && plan!=null){
                if(m.WParam.ToInt32()==1)AddMarker();
                else if(m.WParam.ToInt32()==2)BeginInvoke(new Action(async delegate{await StopOrPause(true);}));
                else if(m.WParam.ToInt32()==3)BeginInvoke(new Action(async delegate{if(active==null)await Resume();else await StopOrPause(false);}));
            }
            base.WndProc(ref m);
        }
        void Reset(){
            RestoreDesktop();if(prompter!=null){prompter.Close();prompter=null;}
            foreach(var s in segments)s.Dispose();segments.Clear();
            if(pendingStop!=null){pendingStop.Dispose();pendingStop=null;}
            for(int i=1;i<=3;i++)CaptureNative.UnregisterHotKey(Handle,i);
            CaptureNative.SetWindowDisplayAffinity(Handle,0);
            plan=null;active=null;saveFailed=false;timer.Stop();
            Text="DogSC · 录制";
        }
        void Fail(Exception ex){status="录制未完成";string message=ex.Message; if(message.Length>1800)message=message.Substring(message.Length-1800);
            MessageBox.Show(this,message,"DogSC · 录制",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        protected override void Dispose(bool disposing){if(disposing){timer.Dispose();DisposeIsland();}base.Dispose(disposing);}
    }
}












