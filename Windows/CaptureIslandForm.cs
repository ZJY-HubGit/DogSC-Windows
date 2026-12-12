using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DogSC
{
    public sealed partial class CaptureForm {
        public event Action OpenRequested,PhoneRequested,SettingsRequested;
        public event Action<string> RecentRequested;
        public Func<IEnumerable<string>> RecentFiles {get;set;}
        readonly Dictionary<string,CaptureIslandButton> buttons=new Dictionary<string,CaptureIslandButton>();
        readonly ToolTip hints=new ToolTip {InitialDelay=350,ReshowDelay=90};
        CapturePopover pop;
        bool dark,keepOffScreen,layoutDark,islandMoving,layoutDeferred;int layoutPhase=-1,layoutModeWidth;
        Point launchPoint;
        Point? draggedCenter;
        float layoutScale=1;
        const float ButtonScale=1.125f;
        string captureCodec="H.264",draftName="";int limitHeight;bool hideIcons,hideTaskbar;CaptureShell shellVisibility;
        CaptureAudio.Meter peakMeter;readonly Timer meterTick=new Timer{Interval=100};string meterId;
        const int DragMessage=0xa1;
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
        void InitializeIsland(){
            Text="DogSC · 录制";StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
            launchPoint=Cursor.Position;
            FormBorderStyle=FormBorderStyle.None;TopMost=true;ShowInTaskbar=true;MaximizeBox=false;MinimizeBox=false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.UserPaint,true);
            dark=PortPreferences.Dark;BackColor=CaptureStyle.Surface(dark);KeyPreview=true;
            var wheel=IslandButton("mode","选择录制方式",()=>RollMode(1));wheel.Step+=RollMode;
            IslandButton("mic","麦克风",()=>Inputs("mic"));IslandButton("camera","摄像头",()=>Inputs("camera"));IslandButton("sound","系统声音",()=>Inputs("sound"));
            IslandButton("more","保存与录制配置",More);IslandButton("record","开始录制",async ()=>await SelectAndRecord());
            var grip=IslandButton("grip","拖动录制条",()=>{});grip.TabStop=false;grip.Cursor=Cursors.SizeAll;
            grip.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left){ClosePopup();ReleaseCapture();SendMessage(Handle,DragMessage,(IntPtr)2,IntPtr.Zero);}};
            IslandButton("elapsed","录制时间",()=>{}).TabStop=false;
            IslandButton("marker","添加录制标记（Ctrl+Alt+M）",()=>{AddMarker();SyncIsland();});
            IslandButton("memo","备忘录",EditMemo);
            IslandButton("pause","暂停或继续（Ctrl+Alt+P）",async ()=>{if(active==null)await Resume();else await StopOrPause(false);});
            IslandButton("stop","结束录制（Ctrl+Alt+R）",async ()=>await StopOrPause(true));
            IslandButton("progress","取消操作",()=>{if(cancelWork!=null)cancelWork.Cancel();});
            Load+=delegate{
                if(Owner!=null){
                    var work=Screen.FromControl(Owner).WorkingArea;
                    launchPoint=new Point(work.Left+work.Width/2,work.Top+work.Height/2);
                }
                LayoutIsland();
            };
            DpiChanged+=delegate{BeginInvoke(new Action(()=>{if(!IsDisposed){LayoutIsland();Invalidate();}}));};
            KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Escape){if(pop!=null)ClosePopup();else if(plan==null&&!busy)Close();e.Handled=true;}};
            mic.SelectedIndexChanged+=delegate{RefreshMeter();};
            meterTick.Tick+=delegate{
                var b=buttons["mic"];double level=peakMeter==null?0:peakMeter.Read();
                if(Math.Abs(b.Level-level)>=.025 || (b.Level>.01)!=(level>.01)){b.Level=level;b.Invalidate();}
            };
            VisibleChanged+=delegate{UpdateMeterTimer();};Resize+=delegate{
                if(layoutDeferred && WindowState==FormWindowState.Normal && !islandMoving)LayoutIsland();
                UpdateMeterTimer();
            };
            LayoutIsland();
        }
        void RefreshMeter(){string id=mic.SelectedIndex<=0?"off":(mic.SelectedItem as CaptureAudio.Endpoint)==null?"":((CaptureAudio.Endpoint)mic.SelectedItem).Id;
            if(id==meterId)return;meterId=id;if(peakMeter!=null){peakMeter.Dispose();peakMeter=null;}
            if(id!="off" && !Disposing && !IsDisposed)peakMeter=new CaptureAudio.Meter(id.Length==0?null:id);
            buttons["mic"].Level=0;UpdateMeterTimer();
        }
        void UpdateMeterTimer(){if(!Disposing && !IsDisposed)meterTick.Enabled=Visible && WindowState!=FormWindowState.Minimized && layoutPhase==0 && peakMeter!=null;}
        CaptureIslandButton IslandButton(string name,string label,Action callback){
            var b=new CaptureIslandButton(name,label){Dark=dark};
            b.Click+=delegate{callback();};hints.SetToolTip(b,label);buttons.Add(name,b);Controls.Add(b);return b;
        }
        void ClosePopup(){if(pop!=null){var p=pop;pop=null;if(!p.IsDisposed)p.Close();}}
        CapturePopover Popup(int width){ClosePopup();pop=new CapturePopover(width,dark,IslandScale);return pop;}
        void ShowPopup(CapturePopover p,string button){p.FormClosed+=delegate{if(pop==p)pop=null;};p.ShowAt(this,buttons[button]);}
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr handle);
        float WindowScale{get{if(!IsHandleCreated)return 1;try{return Math.Max(1,GetDpiForWindow(Handle)/96f);}catch(EntryPointNotFoundException){return Math.Max(1,DeviceDpi/96f);}}}
        float IslandScale{get{return ButtonScale*WindowScale;}}
        void ApplyRecorderPreferences(){dark=PortPreferences.Dark;BackColor=CaptureStyle.Surface(dark);folder.Text=PortPreferences.RecordingFolder;fps.SelectedIndex=PortPreferences.FrameRate==60?1:0;
            system.Checked=PortPreferences.SystemAudio;pointer.Checked=PortPreferences.Pointer;trace.Checked=PortPreferences.CaptureTrace;}
        void SaveRecorderPreferences(){PortPreferences.RecordingFolder=folder.Text;PortPreferences.FrameRate=int.Parse(fps.Text);PortPreferences.SystemAudio=system.Checked;
            PortPreferences.Pointer=pointer.Checked;PortPreferences.CaptureTrace=trace.Checked;PortPreferences.Save();}
        int Phase(){return saveFailed?3:busy?2:plan==null?0:1;}
        void SyncIsland(){
            if(IsDisposed || Disposing || buttons.Count==0)return;
            int phase=Phase();if(layoutPhase!=phase || layoutDark!=dark || (phase==0 && layoutModeWidth!=ModeWidth))LayoutIsland();
            buttons["mode"].Caption=mode.SelectedIndex==1?"窗口":mode.SelectedIndex==2?"区域":mode.SelectedIndex==3?"设备":"显示器";
            buttons["mic"].Live=mic.SelectedIndex>0;buttons["camera"].Live=camera.SelectedIndex>0;buttons["sound"].Live=system.Checked;
            buttons["pause"].Kind=active==null?"play":"pause";buttons["elapsed"].Live=active!=null;
            buttons["record"].Enabled=!loading;buttons["progress"].Caption=saveFailed?"保存未完成　·　选项":(active==null && segments.Count==0?"正在准备录制…":"正在处理录制…");
            if(saveFailed)hints.SetToolTip(buttons["more"],"重试保存或保留素材并关闭");
            foreach(var b in buttons.Values)if(b.Visible)b.Invalidate();
            if(phase==1 && active==null)UpdateClock(segments.Sum(s=>s.Duration));
        }
        void UpdateClock(double seconds){string text=TimeSpan.FromSeconds(seconds).ToString(seconds>=3600?@"h\:mm\:ss":@"mm\:ss");
            var b=buttons["elapsed"];if(b.Caption!=text){b.Caption=text;b.Invalidate();}
            var marker=buttons["marker"];int count=segments.Sum(s=>s.Markers.Count)+(active==null?0:active.Markers.Count);if(marker.Badge!=count){marker.Badge=count;marker.Invalidate();}
        }
        int ModeWidth{get{return mode.SelectedIndex<=0?91:78;}}
        Rectangle IslandWorkArea(){
            if(draggedCenter.HasValue)return Screen.FromPoint(draggedCenter.Value).WorkingArea;
            if(plan!=null && !plan.CameraOnly){
                if(plan.Window!=IntPtr.Zero)return Screen.FromHandle(plan.Window).WorkingArea;
                if(plan.Bounds.Width>0 && plan.Bounds.Height>0)return Screen.FromRectangle(plan.Bounds).WorkingArea;
            }
            return Screen.FromPoint(launchPoint).WorkingArea;
        }
        void LayoutIsland(){
            if(buttons.Count<12)return;
            if(islandMoving || WindowState==FormWindowState.Minimized){layoutDeferred=true;return;}
            layoutDeferred=false;
            layoutPhase=Phase();layoutDark=dark;layoutModeWidth=ModeWidth;
            var area=IslandWorkArea();float windowScale=WindowScale,d=ButtonScale*windowScale;
            SuspendLayout();foreach(var b in buttons.Values)b.Visible=false;
            Size size=LayoutIslandButtons(d);
            if(size.Width>area.Width){
                d*=area.Width/(float)size.Width;
                size=LayoutIslandButtons(d);
            }
            layoutScale=d;
            int x=draggedCenter.HasValue?draggedCenter.Value.X-size.Width/2:area.Left+(area.Width-size.Width)/2;
            int y=draggedCenter.HasValue?draggedCenter.Value.Y-size.Height/2:area.Top+(int)Math.Round(12*windowScale);
            SetBounds(Math.Max(area.Left,Math.Min(area.Right-size.Width,x)),Math.Max(area.Top,Math.Min(area.Bottom-size.Height,y)),size.Width,size.Height);
            using(var path=CaptureStyle.Shape(0,0,Width,Height,14*d)){var old=Region;Region=new Region(path);if(old!=null)old.Dispose();}
            ResumeLayout();UpdateMeterTimer();Invalidate();
        }
        Size LayoutIslandButtons(float d){
            int h=layoutPhase==0?56:48;
            int x=layoutPhase==0?8:layoutPhase==1?16:8;
            Action<string,int,int> put=(name,w,bh)=>{
                var b=buttons[name];b.ScaleFactor=d;b.Dark=dark;
                int left=(int)Math.Round(x*d),right=(int)Math.Round((x+w)*d);
                b.SetBounds(left,(int)Math.Round((h-bh)*d/2),right-left,(int)Math.Round(bh*d));b.Visible=true;x+=w;};
            if(layoutPhase==0){
                buttons["mode"].Caption=mode.SelectedIndex==1?"窗口":mode.SelectedIndex==2?"区域":mode.SelectedIndex==3?"设备":"显示器";
                put("mode",layoutModeWidth,40);x+=6;put("mic",44,44);put("camera",44,44);put("sound",44,44);put("more",44,44);x+=4;put("record",44,44);put("grip",22,40);x+=8;
            }else if(layoutPhase==1){
                put("elapsed",82,36);put("marker",36,36);put("memo",36,36);put("pause",36,36);put("more",32,36);x+=6;put("stop",36,36);put("grip",22,40);x+=6;
            }else{put("progress",163,36);if(layoutPhase==3)put("more",36,36);put("grip",22,40);x+=6;}
            return new Size((int)Math.Round(x*d),(int)Math.Round(h*d));
        }
        protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ClassStyle|=0x20000;return cp;}}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var path=CaptureStyle.Shape(.5f,.5f,Width-1,Height-1,14*layoutScale))using(var edge=new Pen(dark?Color.FromArgb(65,65,63):Color.FromArgb(232,232,230)))e.Graphics.DrawPath(edge,path);}
        void RollMode(int steps){if(busy || plan!=null)return;ClosePopup();mode.SelectedIndex=((mode.SelectedIndex+steps)%4+4)%4;SyncIsland();}
        void Inputs(string kind){
            if(plan!=null || busy)return;var p=Popup(262);
            string title=kind=="mic"?"麦克风":kind=="camera"?"摄像头":"系统声音";
            ComboBox devices=kind=="mic"?mic:camera;bool on=kind=="sound"?system.Checked:devices.SelectedIndex>0;
            p.Row(title,()=>{
                if(kind=="sound")system.Checked=!system.Checked;
                else if(devices.Items.Count>1)devices.SelectedIndex=on?0:1;
                SyncIsland();Inputs(kind);},on,null,true);
            if(kind!="sound"){
                p.Rule();for(int i=1;i<devices.Items.Count;i++){int option=i;p.Row(devices.Items[i].ToString(),()=>{devices.SelectedIndex=option;SyncIsland();Inputs(kind);},devices.SelectedIndex==i);}
                if(kind=="camera" && on && camera.SelectedIndex>0){var preview=new CaptureCameraPreview(camera.Text);p.Field(preview,138);p.Shown+=delegate{preview.Start();};}
                if(kind=="mic" && on){var wave=new CaptureMeterWave(()=>peakMeter==null?0:peakMeter.Read(),dark);p.Field(wave,34);}
                if(devices.Items.Count<=1)p.Row("刷新设备",async ()=>{await Devices();SyncIsland();Inputs(kind);});
            }ShowPopup(p,kind);
        }
        void More(){
            if(saveFailed){var fail=Popup(230);fail.Row("重试保存",async ()=>await StopOrPause(true));fail.Row("保留素材并关闭",()=>{Reset();DialogResult=DialogResult.Cancel;Close();});ShowPopup(fail,"more");return;}
            if(busy)return;
            if(plan!=null){var take=Popup(236);take.Title("录制操作");take.Row("添加录制标记",AddMarker);take.Row("打开备忘录",EditMemo);take.Row("结束录制",async ()=>await StopOrPause(true));ShowPopup(take,"more");return;}
            var p=Popup(300);p.Row(Path.GetFileName(folder.Text.TrimEnd(Path.DirectorySeparatorChar)),ChooseFolder,false,"folder",false,true);
            var title=new TextBox{Text=draftName,Font=p.Font,BackColor=CaptureStyle.Well(dark),ForeColor=CaptureStyle.Ink(dark),BorderStyle=BorderStyle.FixedSingle,AccessibleName="自动命名"};
            title.TextChanged+=delegate{draftName=title.Text;};p.Field(title,28);
            if(title.TextLength==0)SendCue(title,"自动命名");
            var codecs=new TableLayoutPanel{RowCount=1,ColumnCount=3,BackColor=CaptureStyle.Well(dark)};
            foreach(string item in new[]{"HEVC","H.264","ProRes"}){
                codecs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,33.33f));var b=new Button{Text=item,Dock=DockStyle.Fill,Margin=new Padding(1),FlatStyle=FlatStyle.Flat,BackColor=captureCodec==item?CaptureStyle.Surface(dark):CaptureStyle.Well(dark),ForeColor=CaptureStyle.Ink(dark)};
                b.FlatAppearance.BorderSize=0;string captured=item;b.Click+=delegate{captureCodec=captured;p.Close();More();};codecs.Controls.Add(b);}
            p.Field(codecs,31);
            p.Row((limitHeight==0?"原始画质":limitHeight+"p")+"　·　"+fps.Text+" FPS",Quality,false,"film",false,true);
            p.Row("隐藏桌面文件",()=>{hideIcons=!hideIcons;More();},hideIcons,"display",true);
            p.Row("隐藏任务栏",()=>{hideTaskbar=!hideTaskbar;More();},hideTaskbar,"window",true);
            p.Rule();if(OpenRequested!=null)p.Row("打开项目…",()=>OpenRequested(),false,"folder");
            if(RecentFiles!=null && RecentRequested!=null && (RecentFiles()??new string[0]).Any())p.Row("继续上次项目",Recent,false,"clock");
            p.Row("仅录摄像头",async ()=>{mode.SelectedIndex=3;SyncIsland();await CameraRecord();},false,"camera");
            p.Row("打开备忘录",EditMemo,false,"note");if(SettingsRequested!=null)p.Row("设置…",()=>{SettingsRequested();ApplyRecorderPreferences();SyncIsland();},false,"settings");
            p.Rule();p.Row("退出 DogSC",()=>Close(),false,"close");ShowPopup(p,"more");
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageW")] static extern IntPtr Cue(IntPtr h,uint msg,IntPtr w,string text);
        static void SendCue(TextBox t,string text){Cue(t.Handle,0x1501,(IntPtr)1,text);}
        void ChooseFolder(){using(var pick=new FolderBrowserDialog{SelectedPath=folder.Text})if(pick.ShowDialog(this)==DialogResult.OK)folder.Text=pick.SelectedPath;}
        void Quality(){var p=Popup(248);p.Title("画质");foreach(int n in new[]{0,1080,1440,2160}){int height=n;p.Row(n==0?"原始画质":n+"p",()=>{limitHeight=height;Quality();},limitHeight==n);}
            p.Rule();foreach(int n in new[]{30,60}){int rate=n;p.Row(n+" FPS",()=>{fps.SelectedIndex=rate==60?1:0;Quality();},fps.Text==n.ToString());}
            p.Rule();p.Row("录入系统光标",()=>{pointer.Checked=!pointer.Checked;Quality();},pointer.Checked,"cursor",true);
            p.Row("保存光标轨迹",()=>{trace.Checked=!trace.Checked;Quality();},trace.Checked,"cursorMotion",true);p.Row("编码器　"+encoder.Text,Encoders);ShowPopup(p,"more");}
        void Encoders(){var p=Popup(248);p.Title("编码器");for(int i=0;i<encoder.Items.Count;i++){int n=i;p.Row(encoder.Items[i].ToString(),()=>{encoder.SelectedIndex=n;},encoder.SelectedIndex==i);}ShowPopup(p,"more");}
        void Recent(){var p=Popup(300);p.Title("最近项目");foreach(var f in (RecentFiles()??new string[0]).Take(10)){string path=f;p.Row(Path.GetFileName(path),()=>RecentRequested(path));}ShowPopup(p,"more");}
        void EditMemo(){
            if(prompter!=null && !prompter.IsDisposed){prompter.Activate();return;}
            var p=Popup(300);p.Title("备忘录");var entry=new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,Text=script.Text,AcceptsReturn=true,BackColor=CaptureStyle.Well(dark),ForeColor=CaptureStyle.Ink(dark),BorderStyle=BorderStyle.FixedSingle};
            entry.TextChanged+=delegate{script.Text=entry.Text;};p.Field(entry,125);
            p.Row("录制时显示提词器",()=>{prompt.Checked=!prompt.Checked;if(prompt.Checked && plan!=null && !String.IsNullOrWhiteSpace(script.Text))ShowPrompter();},prompt.Checked);
            ShowPopup(p,plan==null?"more":"memo");entry.Focus();
        }
        void ShowPrompter(){prompter=new CapturePrompt(script.Text);prompter.FormClosed+=delegate{prompter=null;};prompter.Show();}
        async Task SelectAndRecord(){
            if(busy || loading || plan!=null)return;
            if(mode.SelectedIndex==3){var p=Popup(230);p.Title("选择设备");if(PhoneRequested!=null)p.Row("iPhone / iPad（USB）",()=>PhoneRequested());p.Row("仅录摄像头",async ()=>await CameraRecord());ShowPopup(p,"record");return;}
            if(mode.SelectedIndex==2){area=Rectangle.Empty;SelectRegion();if(area.IsEmpty)return;}
            else{
                Targets();if(target.Items.Count==0){MessageBox.Show(this,"没有可用的窗口或显示器。","DogSC");return;}
                var candidates=target.Items.Cast<CaptureNative.Target>().ToList();
                Hide();try{using(var picker=new CaptureSourcePicker(candidates,mode.SelectedIndex==1))
                    {if(picker.ShowDialog()!=DialogResult.OK)return;target.SelectedItem=picker.Selected;}}
                finally{Show();Activate();}
            }
            await Begin();
        }
        async Task CameraRecord(){if(camera.SelectedIndex<=0){
            if(camera.Items.Count<=1){MessageBox.Show(this,"未检测到摄像头。","DogSC");return;}
            var p=Popup(270);p.Title("选择摄像头");for(int i=1;i<camera.Items.Count;i++){int n=i;p.Row(camera.Items[n].ToString(),async ()=>{camera.SelectedIndex=n;SyncIsland();await Begin();});}
            ShowPopup(p,"record");return;
        }await Begin();}
        void RestoreDesktop(){if(shellVisibility!=null){shellVisibility.Dispose();shellVisibility=null;}}
        void DisposeIsland(){foreach(var c in new Control[]{mode,target,camera,mic,fps,encoder,folder,script,system,pointer,trace,prompt})c.Dispose();RestoreDesktop();meterTick.Dispose();if(peakMeter!=null)peakMeter.Dispose();ClosePopup();hints.Dispose();}
    }
    internal sealed class CaptureSourcePicker : Form {
        readonly List<CaptureNative.Target> candidates;readonly bool window;
        Rectangle highlightedBounds,hintBounds;
        readonly string hintText;Size hintSize;
        internal CaptureNative.Target Selected;
        internal CaptureSourcePicker(List<CaptureNative.Target> sources,bool chooseWindow){
            candidates=sources;window=chooseWindow;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;Bounds=SystemInformation.VirtualScreen;
            hintText=(window?"录制窗口":"录制显示器")+"　·　单击开始　　Esc 取消";
            TopMost=true;ShowInTaskbar=false;BackColor=Color.FromArgb(25,25,25);Opacity=.42;DoubleBuffered=true;KeyPreview=true;Cursor=Cursors.Cross;
            MouseMove+=delegate{FindTarget();};Shown+=delegate{FindTarget();};MouseUp+=delegate(object s,MouseEventArgs e){if(e.Button==MouseButtons.Right)DialogResult=DialogResult.Cancel;else if(e.Button==MouseButtons.Left && Selected!=null)DialogResult=DialogResult.OK;};
            KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Escape)DialogResult=DialogResult.Cancel;else if(e.KeyCode==Keys.Enter && Selected!=null)DialogResult=DialogResult.OK;};
        }
        Rectangle Rect(CaptureNative.Target t){return window?CaptureNative.ClientBounds(t.Hwnd):t.Bounds;}
        void FindTarget(){
            Point at=Cursor.Position;CaptureNative.Target next=null;Rectangle bounds=Rectangle.Empty;
            foreach(var target in candidates){var rect=Rect(target);if(rect.Contains(at)){next=target;bounds=rect;break;}}
            if(hintSize.IsEmpty)using(var g=CreateGraphics())hintSize=TextRenderer.MeasureText(g,hintText,SystemFonts.CaptionFont);
            var local=PointToClient(at);
            var label=new Rectangle(Math.Max(0,Math.Min(Width-hintSize.Width,local.X+16)),Math.Max(0,Math.Min(Height-hintSize.Height,local.Y+14)),hintSize.Width,hintSize.Height);
            var oldHint=hintBounds;hintBounds=label;
            if(next==Selected && bounds==highlightedBounds){
                if(next!=null && oldHint!=label){Invalidate(oldHint);Invalidate(label);}
                return;
            }
            Selected=next;highlightedBounds=bounds;Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);if(Selected==null)return;
            var r=RectangleToClient(Rect(Selected));r.Inflate(-2,-2);using(var brush=new SolidBrush(Color.FromArgb(90,90,90)))e.Graphics.FillRectangle(brush,r);
            using(var pen=new Pen(Color.White,4))e.Graphics.DrawRectangle(pen,r);
            TextRenderer.DrawText(e.Graphics,hintText,SystemFonts.CaptionFont,hintBounds,Color.White,Color.Black,TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter);
        }
    }
}







