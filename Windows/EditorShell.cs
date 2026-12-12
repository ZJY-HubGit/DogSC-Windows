using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Media.Imaging;
using W=System.Windows;
using WC=System.Windows.Controls;
using WM=System.Windows.Media;

namespace DogSC
{
    internal static class EditorDpi
    {
        [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr window);
        public static float Scale(Control c){try{uint d=GetDpiForWindow(c.Handle);if(d>0)return d/96f;}catch(EntryPointNotFoundException){}using(var g=c.CreateGraphics())return g.DpiX/96f;}
    }
    internal sealed class EditorZoomRail:Control
    {
        readonly EditorTimeline track;
        public EditorZoomRail(EditorTimeline t){track=t;Size=new Size(85,29);DoubleBuffered=true;AccessibleName="时间线缩放";Margin=Padding.Empty;}
        protected override void OnPaint(PaintEventArgs e){
            float s=EditorDpi.Scale(this),r=5.6f*s,y=Height/2f;var g=e.Graphics;g.Clear(Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(PortPreferences.Dark?Color.DimGray:Color.Gainsboro,Math.Max(1,2*s)))g.DrawLine(pen,r+2,y,Width-r-2,y);
            float x=r+2+(float)(Math.Log(track.ZoomLevel,2)/6)*(Width-2*r-4);
            using(var b=new SolidBrush(PortPreferences.Dark?Color.DarkGray:Color.White))using(var p=new Pen(Color.LightGray)) {g.FillEllipse(b,x-r,y-r,2*r,2*r);g.DrawEllipse(p,x-r,y-r,2*r,2*r);}
        }
        void Change(int x){track.ZoomTo(Math.Pow(64,Math.Max(0,Math.Min(1,x/(double)Math.Max(1,Width)))));Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);Capture=true;Change(e.X);}
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture)Change(e.X);}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);Capture=false;}
    }
    internal class EditorChip : Button
    {
        public string Glyph;
        public bool Tinted,Solid;
        public Color SolidColor=Color.Empty;
        Bitmap image;
        string imageKey;
        bool over;
        public EditorChip(string glyph,string text,int width) {
            Glyph=glyph;Text=text;Width=(int)Math.Round(width*1.12);Height=32;Margin=new Padding(1,0,1,0);Font=MacUi.Font(13.5f,true);
            FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);
        }
        internal static GraphicsPath Shape(RectangleF r,float radius) {
            var p=new GraphicsPath();float d=Math.Min(Math.Min(r.Width,r.Height),2*radius);
            if(d<1){p.AddRectangle(r);return p;}p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
            p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;Invalidate();}
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;g.Clear(Parent==null?MacUi.Panel:Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;float s=EditorDpi.Scale(this);
            Color ink=PortPreferences.Dark?Color.FromArgb(236,236,232):Color.FromArgb(37,38,38);
            Color fg=Solid?(PortPreferences.Dark?Color.Black:Color.White):ink;
            Color bg=Solid?(SolidColor.IsEmpty?ink:SolidColor):(PortPreferences.Dark?Color.FromArgb(61,61,60):Color.FromArgb(237,237,238));
            if(!Enabled)fg=Color.Gray;
            if(Solid||Tinted||over)using(var path=Shape(new RectangleF(0,1,Width-1,Height-2),12*s))using(var fill=new SolidBrush(bg))g.FillPath(fill,path);
            int icon=(int)Math.Round(16*s),gap=Text.Length==0 || String.IsNullOrEmpty(Glyph)?0:(int)(5*s);
            int textWidth=String.IsNullOrEmpty(Text)?0:TextRenderer.MeasureText(Text,Font,Size.Empty,TextFormatFlags.NoPadding).Width;
            int x=Math.Max((int)(3*s),(Width-textWidth-(Glyph==null?0:icon)-gap)/2);
            if(!String.IsNullOrEmpty(Glyph)){
                string key=Glyph+icon+fg.ToArgb();if(imageKey!=key){image=MacUi.Glyph(Glyph,icon,fg);imageKey=key;}
                if(image!=null)g.DrawImage(image,x,(Height-icon)/2,icon,icon);x+=icon+gap;
            }
            if(textWidth>0) TextRenderer.DrawText(g,Text,Font,new Rectangle(x,0,Width-x-2,Height),fg,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
        }
    }

    public partial class EditorForm
    {
        EffectsInspector inspector;
        EditorChip nameChip,saveChip,selectChip,bladeChip,waveChip,snapChip,undoChip,redoChip,previewChip;
        EditorChip assistantChip,presetChip,appearanceChip,sidebarChip,captureChip;
        EditorSidebar sidebar;
        EditorAssistantPanel assistantPanel;
        Splitter sidebarGrip;
        bool sidebarOpen=PortPreferences.SidebarOpen,fittingWorkspace;
        double sidebarWidth=PortPreferences.SidebarWidth;
        Panel topChrome,trackChrome,stageRow,inspectFrame,trackPanel;
        ToolTip shellTips=new ToolTip();
        WC.Grid stage;
        WC.Border transport;
        WC.StackPanel transportItems;
        WC.TextBlock clockText,ratioText;
        WC.Slider stageSeek;
        bool syncingStageSeek;
        WC.Image playIcon;
        WC.TextBlock stageToast;
        WC.Border toastBack;
        Timer toastTime;
        bool shellLoading;
        Bitmap inspectorPicture;
        DateTime lastPicture=DateTime.MinValue;
        double shownDuration=Double.NaN,shownPosition=Double.NaN;
        string durationText;
        readonly Dictionary<string,BitmapSource> shellImages=new Dictionary<string,BitmapSource>();
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
        Color Surface {get{return PortPreferences.Dark?Color.FromArgb(37,37,36):Color.FromArgb(252,252,252);}}
        Color Ink {get{return PortPreferences.Dark?Color.WhiteSmoke:Color.FromArgb(38,38,38);}}
        WM.SolidColorBrush Brush(int r,int g,int b){return new WM.SolidColorBrush(WM.Color.FromRgb((byte)r,(byte)g,(byte)b));}
        BitmapSource UiImage(string glyph,int pixelSize,Color color) {
            string key=glyph+"|"+pixelSize+"|"+color.ToArgb();BitmapSource image;
            if(!shellImages.TryGetValue(key,out image))using(var stream=new MemoryStream()){
                var bitmap=MacUi.Glyph(glyph,pixelSize,color);
                bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);stream.Position=0;
                var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.StreamSource=stream;b.EndInit();b.Freeze();shellImages[key]=image=b;
            }
            return image;
        }
        void DragTitle(object o,MouseEventArgs e){if(e.Button==MouseButtons.Left){ReleaseCapture();SendMessage(Handle,0xa1,new IntPtr(2),IntPtr.Zero);}}
        void Maximize(){WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;}
        EditorChip Chip(Control parent,string glyph,string text,string hint,int width,Action action){
            var b=new EditorChip(glyph,text,width);shellTips.SetToolTip(b,hint);b.AccessibleName=hint;b.Click+=delegate{Safe(action);};parent.Controls.Add(b);return b;
        }
        FlowLayoutPanel Strip(DockStyle dock){
            return new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=dock,WrapContents=false,Margin=Padding.Empty,Padding=new Padding(3,6,3,2)};
        }
        void BuildWorkspace(MenuStrip menus,ToolStripMenuItem edit,ToolStripMenuItem wave,ToolStripMenuItem snap,ToolStripMenuItem live)
        {
            FormBorderStyle=FormBorderStyle.None;KeyPreview=true;
            MainMenuStrip=menus;menus.Visible=false;Controls.Add(menus);
            BackColor=Surface;topChrome=new Panel{Dock=DockStyle.Top,Height=42,BackColor=Surface};
            var left=Strip(DockStyle.Left);var right=Strip(DockStyle.Right);topChrome.Controls.Add(left);topChrome.Controls.Add(right);
            topChrome.MouseDown+=DragTitle;topChrome.DoubleClick+=delegate{Maximize();};
            var titleMenu=new ContextMenuStrip();
            foreach(ToolStripMenuItem section in menus.Items){
                var group=new ToolStripMenuItem(section.Text);
                foreach(ToolStripMenuItem choice in section.DropDownItems){
                    var action=choice;var entry=new ToolStripMenuItem(choice.Text,null,delegate{action.PerformClick();});
                    if(choice.ShortcutKeys!=Keys.None)entry.ShortcutKeyDisplayString=new KeysConverter().ConvertToString(choice.ShortcutKeys);
                    group.DropDownItems.Add(entry);
                }
                titleMenu.Items.Add(group);
            }
            titleMenu.Items.Add(new ToolStripSeparator());titleMenu.Items.Add("最小化",null,delegate{WindowState=FormWindowState.Minimized;});
            titleMenu.Items.Add("最大化 / 还原",null,delegate{Maximize();});titleMenu.Items.Add("关闭窗口",null,delegate{Close();});
            sidebarChip=Chip(left,"sidebar","","展开或收起素材、字幕和 AI 侧栏",32,delegate{SetSidebarOpen(!sidebarOpen);});
            captureChip=Chip(left,"display","","添加录制",38,delegate{Stop();using(var recorder=new CaptureForm())if(recorder.ShowDialog(this)==DialogResult.OK && !String.IsNullOrEmpty(recorder.RecordingPath))AddPaths(new[]{recorder.RecordingPath});});
            var fileChip=Chip(left,"folder","⌄","项目与窗口菜单",45,delegate{});fileChip.Click+=delegate{titleMenu.Show(fileChip,0,fileChip.Height);};
            nameChip=Chip(left,"pencil","","项目另存为",158,delegate{Save(true);});
            saveChip=Chip(left,"check","已保存","保存项目",73,delegate{Save(false);});saveChip.Tinted=true;
            undoChip=Chip(left,"undo","","撤销",30,delegate{History(undo,redo);});redoChip=Chip(left,"redo","","重做",30,delegate{History(redo,undo);});
            assistantChip=Chip(right,"wand","AI 助手","AI 助手",82,Assistant);assistantChip.Tinted=true;
            shellTips.SetToolTip(assistantChip,"AI 助手  (Ctrl+K)");
            presetChip=Chip(right,"presets","场景预设","场景预设",86,delegate{});presetChip.Click+=delegate{EffectsPresetMenu.Show(presetChip,()=>project,ChangeFromInspector);};
            appearanceChip=Chip(right,"sun","","外观设置",28,delegate{PortPreferences.ShowSettings(this);ApplyShellTheme();});
            Chip(right,"settings","","设置",28,delegate{PortPreferences.ShowSettings(this);ApplyShellTheme();});
            Chip(right,"trash","","删除所选片段",28,Remove);
            Chip(right,"export","导出","导出视频或音频",66,delegate{Render(false);}).Solid=true;
            captionButtons=CreateCaptionButtons();topChrome.Controls.Add(captionButtons);
            trackChrome=new Panel{Dock=DockStyle.Top,Height=37,BackColor=Surface};
            var tl=Strip(DockStyle.Left);var tr=Strip(DockStyle.Right);var mid=Strip(DockStyle.None);
            trackChrome.Controls.Add(tl);trackChrome.Controls.Add(tr);trackChrome.Controls.Add(mid);
            trackChrome.Layout+=delegate{
                int freeLeft=tl.Width,freeRight=trackChrome.ClientSize.Width-tr.Width;
                mid.Location=new Point(Math.Max(freeLeft,Math.Min((trackChrome.ClientSize.Width-mid.Width)/2,freeRight-mid.Width)),0);
            };
            selectChip=Chip(tl,"select","选择","选择工具",67,delegate{SetBladeMode(false);});
            bladeChip=Chip(tl,"scissors","切割","切割工具，点击主轨分割",67,delegate{SetBladeMode(true);});selectChip.Tinted=true;
            Chip(tl,"undo","","撤销",28,delegate{History(undo,redo);});
            Chip(tl,"trash","","删除片段",28,Remove);
            var more=Chip(tl,"chevron","","片段操作",28,delegate{});
            more.Click+=delegate{ShowTrackActions(edit,more,null);};
            timeline.MenuRequested+=point=>ShowTrackActions(edit,timeline,point);
            waveChip=Chip(mid,"waveform","波形","显示或隐藏片段音频波形",58,delegate{wave.Checked=!wave.Checked;});
            snap.Checked=PortPreferences.Snapping;timeline.Snap=snap.Checked;
            snapChip=Chip(tr,"magnet","吸附","吸附到边界和标记",58,delegate{snap.Checked=!snap.Checked;});
            previewChip=Chip(tr,"eye","预览","切换实时合成预览",58,delegate{live.Checked=!live.Checked;});
            var slider=new EditorZoomRail(timeline);
            timeline.ZoomChanged+=delegate{slider.Invalidate();};
            Chip(tr,"fit","全部","缩放到完整时间线",56,delegate{timeline.ZoomTo(1);slider.Invalidate();});
            Chip(tr,"minus","","缩小时间线",24,delegate{timeline.ZoomTo(timeline.ZoomLevel/1.5);slider.Invalidate();});
            tr.Controls.Add(slider);Chip(tr,"plus","","放大时间线",24,delegate{timeline.ZoomTo(timeline.ZoomLevel*1.5);slider.Invalidate();});
            trackPanel=new Panel{Dock=DockStyle.Bottom,Height=164,BackColor=Surface};
            var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};timeline.Dock=DockStyle.Top;scroll.Controls.Add(timeline);
            timeline.Navigation.Dock=DockStyle.Bottom;
            trackPanel.Controls.Add(scroll);trackPanel.Controls.Add(timeline.Navigation);trackPanel.Controls.Add(trackChrome);
            stageRow=new Panel{Dock=DockStyle.Fill};
            inspectFrame=new Panel{Dock=DockStyle.Right,Width=267,Padding=new Padding(1,0,0,0),BackColor=Color.Gainsboro};
            inspector=new EffectsInspector(()=>project,ChangeFromInspector,InspectorInvoke,()=>position){Dock=DockStyle.Fill};inspectFrame.Controls.Add(inspector);
            inspector.PreviewRequested+=delegate{lastPicture=DateTime.MinValue;UpdateShellClock();};
            assistantPanel=new EditorAssistantPanel(()=>project,TryApplyAssistant,TryUndoAssistant);
            sidebar=new EditorSidebar(assistantPanel,()=>project,
                paths=>ChangeSidebarAssets(p=>{foreach(var path in paths)p.RememberAsset(path);}),
                (asset,where)=>ChangeSidebarAssets(p=>Place(p,asset,where)),AssetBin,t=>SeekTo(t,false),
                ()=>OpenEffects(true),AutoCaptions){Dock=DockStyle.Left};
            sidebar.CollapseRequested+=delegate{SetSidebarOpen(false);};
            sidebar.SelectPage(PortPreferences.SidebarPage);
            sidebarGrip=new Splitter{Dock=DockStyle.Left,Width=4,MinSize=240,MinExtra=260,TabStop=false,BackColor=MacUi.Inset,AccessibleName="调整侧栏宽度"};
            sidebarGrip.SplitterMoved+=delegate{if(!fittingWorkspace && sidebarOpen){sidebarWidth=Math.Max(240,Math.Min(480,sidebar.Width/EditorDpi.Scale(this)));FitWorkspace();}};
            sidebarGrip.DoubleClick+=delegate{sidebarWidth=280;FitWorkspace();};
            var viewport=new ElementHost{Dock=DockStyle.Fill,Child=BuildStage()};
            stageRow.Controls.Add(viewport);stageRow.Controls.Add(sidebarGrip);stageRow.Controls.Add(sidebar);stageRow.Controls.Add(inspectFrame);
            Controls.Add(stageRow);Controls.Add(trackPanel);Controls.Add(topChrome);Controls.SetChildIndex(menus,Controls.Count-1);
            timeline.FocusLane+=delegate(string page){if(page=="clip")Safe(Trim);else if(page=="subtitle")OpenSidebar("captions");else ShowInspectorPage(page);};
            var tip=new Timer{Interval=2600};toastTime=tip;tip.Tick+=delegate{tip.Stop();toastBack.Visibility=W.Visibility.Collapsed;};
            status.TextChanged+=delegate{if(status.Text.Contains(" · ") || String.IsNullOrEmpty(status.Text))return;stageToast.Text=status.Text;toastBack.Visibility=W.Visibility.Visible;tip.Stop();tip.Start();};
            Resize+=delegate{if(IsHandleCreated && WindowState!=FormWindowState.Minimized){UpdateMaximizeButton();FitWorkspace();}};
            FormClosed+=delegate{
                tip.Dispose();shellTips.Dispose();if(inspectorPicture!=null)inspectorPicture.Dispose();
                if(sidebar.ActivePage!=PortPreferences.SidebarPage || sidebarOpen!=PortPreferences.SidebarOpen || Math.Abs(sidebarWidth-PortPreferences.SidebarWidth)>.5){
                    PortPreferences.SidebarPage=sidebar.ActivePage;PortPreferences.SidebarOpen=sidebarOpen;PortPreferences.SidebarWidth=sidebarWidth;
                    try{PortPreferences.Save();}catch(IOException){}catch(UnauthorizedAccessException){}
                }
            };
            ApplyShellTheme();
        }
        void FitWorkspace(){
            if(sidebar==null || fittingWorkspace)return;fittingWorkspace=true;
            try{
            float s=EditorDpi.Scale(this);
            double height=ClientSize.Height/s,width=ClientSize.Width/s;
            // The inspector paints and hit-tests in a 260-unit design space; its width scales both together.
            inspectFrame.Width=(int)(Math.Max(224,Math.Min(403,ClientSize.Width/s*.1512))*s);
            inspectFrame.Visible=!sidebarOpen || width>=1030;
            sidebarGrip.MinSize=(int)Math.Round(240*s);sidebarGrip.MinExtra=(int)Math.Round(260*s);
            sidebarGrip.Width=(int)Math.Round(4*s);
            double maxSidebar=Math.Max(240,width-(inspectFrame.Visible?inspectFrame.Width/s:0)-300);
            sidebar.Width=(int)Math.Round(Math.Min(sidebarWidth,maxSidebar)*s);
            sidebar.Visible=sidebarGrip.Visible=sidebarOpen;
            int header=(int)Math.Round(Math.Max(29,Math.Min(44,height*.035))*1.12),tools=(int)Math.Round(Math.Max(28,Math.Min(39,height*.033))*1.12);
            topChrome.Height=(int)(s*header);trackChrome.Height=(int)(s*tools);
            captionButtons.Width=3*(int)Math.Round(46*s);
            foreach(var bar in new[]{topChrome,trackChrome}){
                int available=bar.Height;
                foreach(FlowLayoutPanel group in bar.Controls.OfType<FlowLayoutPanel>()){
                    group.Padding=new Padding((int)(3*s),(int)(2*s),(int)(3*s),0);
                    foreach(Control b in group.Controls)b.Height=Math.Max(18,available-(int)(4*s));
                }
            }
            FitTitleCommands(s);
            float density=(float)Math.Min(1,Math.Max(.78,height/920.0));timeline.SetDensity(density);
            trackPanel.Height=trackChrome.Height+Math.Min((int)(s*height*.29),Math.Max((int)(s*Math.Min(170,height*.18)),timeline.Height))+timeline.Navigation.Height;
            }finally{fittingWorkspace=false;}
        }
        void SetBladeMode(bool value){
            timeline.BladeMode=value;selectChip.Tinted=!value;bladeChip.Tinted=value;
            selectChip.Invalidate();bladeChip.Invalidate();timeline.Focus();
        }
        void SetSidebarOpen(bool open){sidebarOpen=open;FitWorkspace();sidebarChip.Tinted=open;sidebarChip.Invalidate();}
        void OpenSidebar(string page){SetSidebarOpen(true);sidebar.SelectPage(page);}
        void ShowInspectorPage(string page){
            if(sidebarOpen && ClientSize.Width/EditorDpi.Scale(this)<1030)SetSidebarOpen(false);
            inspector.ShowPage(page);
        }
        void FitTitleCommands(float scale){
            double width=topChrome.ClientSize.Width/scale;
            captureChip.Visible=width>=880;
            appearanceChip.Visible=width>=760;
            undoChip.Visible=redoChip.Visible=width>=690;
            saveChip.Width=(int)Math.Round((width<780?38:82)*scale);
            saveChip.Text=width<780?String.Empty:saveChip.Glyph=="check"?"已保存":"保存";
            presetChip.Text=width>=800?PortLocale.T("场景预设"):String.Empty;
            presetChip.Width=(int)Math.Round((width>=800?96:38)*scale);
            assistantChip.Text=PortLocale.T("AI 助手");
            assistantChip.Width=(int)Math.Round((PortPreferences.English?118:92)*scale);
            var left=(FlowLayoutPanel)nameChip.Parent;
            var right=(FlowLayoutPanel)assistantChip.Parent;
            int reserved=captionButtons.Width+right.GetPreferredSize(Size.Empty).Width+left.Padding.Horizontal+nameChip.Margin.Horizontal;
            foreach(Control c in left.Controls)if(c!=nameChip && c.Visible)reserved+=c.Width+c.Margin.Horizontal;
            int space=topChrome.ClientSize.Width-reserved-(int)Math.Round(12*scale);
            nameChip.Visible=space>=48*scale;
            if(nameChip.Visible)nameChip.Width=Math.Min((int)Math.Round(177*scale),space);
        }
        void OpenAtDesktopSize(){
            var area=Screen.FromControl(this).WorkingArea;float s=EditorDpi.Scale(this);
            MinimumSize=new Size(Math.Min(MinimumSize.Width,area.Width),Math.Min(MinimumSize.Height,area.Height));
            int w=Math.Min(area.Width,(int)(s*Math.Min(1930,Math.Max(840,area.Width/s*.965))));
            int h=Math.Min(area.Height,(int)(s*Math.Min(area.Height/s*.96,Math.Max(600,w/s/1.94))));
            Size=new Size(w,h);Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
        }
        void ChangeFromInspector(Action change){
            if(shellLoading)return;Stop();string before=project.Serialize();Safe(delegate {change();project.Validate(false);Push(before);RefreshTimeline(position);});
        }
        void InspectorInvoke(string key){Safe(delegate{switch(key){case "effects":EditEffects();break;case "library":AssetBin();break;case "trim":Trim();break;case "output":Settings();break;case "assistant":Assistant();break;case "captions":AutoCaptions();break;case "openingPreview":SeekTo(0,true);break;}});}
        void ApplyShellTheme(){
            BackColor=topChrome.BackColor=trackChrome.BackColor=trackPanel.BackColor=Surface;
            ApplyCaptionTheme();
            if(sidebar!=null){sidebar.RefreshTheme();assistantPanel.RefreshTheme();assistantPanel.RefreshConnection();sidebarGrip.BackColor=MacUi.Inset;}
            if(stage!=null){
                stage.Background=PortPreferences.Dark?Brush(32,32,32):Brush(248,248,247);
                transport.Background=WM.Brushes.Transparent;
                stageSeek.Background=PortPreferences.Dark?Brush(66,65,64):Brush(222,222,220);
                stageSeek.Foreground=PortPreferences.Dark?Brush(214,152,111):Brush(181,126,91);
                clockText.Foreground=PortPreferences.Dark?WM.Brushes.WhiteSmoke:Brush(40,40,40);
                foreach(var item in transportItems.Children.OfType<WC.Border>()){
                    var contents=(WC.StackPanel)item.Child;var icon=contents.Children.OfType<WC.Image>().First();
                    bool solid=(bool)item.Tag;icon.Source=UiImage((string)icon.Tag,32,solid?Color.White:Ink);
                    foreach(var label in contents.Children.OfType<WC.TextBlock>())label.Foreground=clockText.Foreground;
                }
            }
            Invalidate(true);if(inspector!=null)inspector.RefreshValues();
        }
        void UpdateShellProject(){
            if(inspector==null)return;shellLoading=true;
            try{
                bool clean=project.Serialize()==savedState;
                nameChip.Text=project.Location!=null?Path.GetFileNameWithoutExtension(project.Location):project.Clips.Count>0?Path.GetFileNameWithoutExtension(project.Clips[0].File):"未命名项目";
                saveChip.Text=clean?"已保存":"保存";saveChip.Glyph=clean?"check":"download";undoChip.Enabled=undo.Count>0;redoChip.Enabled=redo.Count>0;
                waveChip.Tinted=timeline.Waveform;snapChip.Tinted=timeline.Snap;previewChip.Tinted=compose;
                sidebarChip.Tinted=sidebarOpen;sidebar.RefreshProject();
                ratioText.Text=project.CanvasAspect==0?"自适应":Math.Abs(project.CanvasAspect-16/9.0)<.01?"16:9":Math.Abs(project.CanvasAspect-9/16.0)<.01?"9:16":project.CanvasAspect.ToString("0.##")+":1";
                timeline.Invalidate();inspector.RefreshValues();FitWorkspace();UpdateShellClock();
            }finally{shellLoading=false;}
        }
        void UpdateShellClock(){
            if(clockText==null)return;
            double duration=PlaybackDuration;
            if(shownDuration!=duration || shownPosition!=position){
                if(shownDuration!=duration){shownDuration=duration;durationText=Stamp(duration);}
                shownPosition=position;clockText.Text=Stamp(position)+" / "+durationText;
                sidebar.SetPosition(position);
                syncingStageSeek=true;stageSeek.Maximum=Math.Max(.001,duration);stageSeek.Value=position;syncingStageSeek=false;
            }
            string playbackGlyph=playing?"pause":"play";
            if((string)playIcon.Tag!=playbackGlyph){playIcon.Tag=playbackGlyph;playIcon.Source=UiImage(playbackGlyph,32,Color.White);}
            if(WindowState!=FormWindowState.Minimized && (ready || livePreview.HasStill) && inspector!=null && inspectFrame.Visible && inspector.NeedsPreview && (DateTime.UtcNow-lastPicture).TotalMilliseconds>550) {
                lastPicture=DateTime.UtcNow;
                try{
                    var frame=livePreview.Thumbnail();
                    if(frame!=null){var prior=inspectorPicture;inspectorPicture=frame;inspector.SetPreview(frame);if(prior!=null)prior.Dispose();}
                }catch(InvalidOperationException){}
            }
        }
        internal WM.ImageSource ExportPoster(){return ready || livePreview.HasStill?livePreview.Poster(720):null;}
        WC.Grid BuildStage(){
            stage=new WC.Grid();stage.RowDefinitions.Add(new WC.RowDefinition());
            stage.RowDefinitions.Add(new WC.RowDefinition{Height=new W.GridLength(15)});
            stage.RowDefinitions.Add(new WC.RowDefinition{Height=new W.GridLength(42)});
            livePreview.Margin=new W.Thickness(18,15,18,0);stage.Children.Add(livePreview);
            stageSeek=new WC.Slider{Minimum=0,Maximum=1,IsMoveToPointEnabled=true,Margin=new W.Thickness(18,0,18,0),
                VerticalAlignment=W.VerticalAlignment.Center,Height=15,ToolTip="定位播放头",SmallChange=1.0/30,LargeChange=1};
            stageSeek.Template=(WC.ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'><Grid Background='Transparent'>"+
                "<Border Height='2' Background='{TemplateBinding Background}' VerticalAlignment='Center'/><Track x:Name='PART_Track'>"+
                "<Track.DecreaseRepeatButton><RepeatButton Focusable='False' Command='{x:Static Slider.DecreaseLarge}' Background='{TemplateBinding Foreground}'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Height='2' Background='{TemplateBinding Background}'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>"+
                "<Track.Thumb><Thumb Width='6' Height='6' Background='{TemplateBinding Foreground}'><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='{TemplateBinding Background}' CornerRadius='3'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>"+
                "<Track.IncreaseRepeatButton><RepeatButton Focusable='False' Command='{x:Static Slider.IncreaseLarge}' Opacity='0'/></Track.IncreaseRepeatButton></Track></Grid></ControlTemplate>");
            System.Windows.Automation.AutomationProperties.SetName(stageSeek,"定位播放头");
            stageSeek.ValueChanged+=delegate{if(!syncingStageSeek && PlaybackDuration>0)SeekTo(stageSeek.Value,false);};
            WC.Grid.SetRow(stageSeek,1);stage.Children.Add(stageSeek);
            transport=new WC.Border{HorizontalAlignment=W.HorizontalAlignment.Left,VerticalAlignment=W.VerticalAlignment.Center,Padding=new W.Thickness(0),Margin=new W.Thickness(12,0,6,0)};
            transportItems=new WC.StackPanel{Orientation=WC.Orientation.Horizontal};transport.Child=transportItems;
            ratioText=new WC.TextBlock{FontSize=12,FontFamily=MacUi.WpfFont,VerticalAlignment=W.VerticalAlignment.Center};
            StageAction("aspect",ratioText,"画布比例",Settings,false);StageAction("crop",new WC.TextBlock{Text="裁切",FontSize=12,FontFamily=MacUi.WpfFont},"调整素材裁切",Trim,false);
            StageAction("plus",new WC.TextBlock{Text="添加",FontSize=12,FontFamily=MacUi.WpfFont},"添加素材",delegate{OpenSidebar("assets");},false);
            StageAction("sliders",null,"画面设置",delegate{ShowInspectorPage("frame");},false);
            StageAction("previousFrame",null,"上一帧",delegate{SeekTo(position-1.0/project.Fps,false);},false);
            playIcon=StageAction("play",null,"播放/暂停",TogglePlay,true);StageAction("nextFrame",null,"下一帧",delegate{SeekTo(position+1.0/project.Fps,false);},false);
            clockText=new WC.TextBlock{VerticalAlignment=W.VerticalAlignment.Center,FontSize=12,FontWeight=W.FontWeights.SemiBold,Margin=new W.Thickness(6,0,6,0),FontFamily=MacUi.WpfFont};
            transportItems.Children.Add(clockText);WC.Grid.SetRow(transport,2);stage.Children.Add(transport);
            stage.SizeChanged+=delegate{
                double width=stage.ActualWidth;
                foreach(var item in transportItems.Children.OfType<WC.Border>()){
                    var contents=(WC.StackPanel)item.Child;
                    foreach(var label in contents.Children.OfType<WC.TextBlock>())label.Visibility=width>=490 || (label==ratioText && width>=375)?W.Visibility.Visible:W.Visibility.Collapsed;
                    item.Padding=new W.Thickness(width>=425?8:4,6,width>=425?8:4,6);
                }
                clockText.FontSize=width>=375?12:10;
            };
            stageToast=new WC.TextBlock{Foreground=WM.Brushes.White,FontFamily=MacUi.WpfFont,FontSize=12,TextWrapping=W.TextWrapping.Wrap};
            toastBack=new WC.Border{Background=Brush(44,44,45),CornerRadius=new W.CornerRadius(10),Padding=new W.Thickness(12,6,12,6),Child=stageToast,HorizontalAlignment=W.HorizontalAlignment.Center,VerticalAlignment=W.VerticalAlignment.Top,Margin=new W.Thickness(12),Visibility=W.Visibility.Collapsed};
            stage.Children.Add(toastBack);return stage;
        }
        WC.Image StageAction(string glyph,WC.TextBlock label,string hint,Action action,bool solid) {
            var icon=new WC.Image{Tag=glyph,Width=16,Height=16,VerticalAlignment=W.VerticalAlignment.Center,Source=UiImage(glyph,32,solid?Color.White:Ink)};
            var content=new WC.StackPanel{Orientation=WC.Orientation.Horizontal};content.Children.Add(icon);
            if(label!=null){label.Margin=new W.Thickness(4,0,0,0);label.Foreground=PortPreferences.Dark?WM.Brushes.WhiteSmoke:WM.Brushes.Black;content.Children.Add(label);}
            var border=new WC.Border{Tag=solid,Child=content,CornerRadius=new W.CornerRadius(18),Padding=new W.Thickness(8,6,8,6),
                Background=solid?Brush(38,38,38):WM.Brushes.Transparent,Margin=new W.Thickness(1,0,1,0),ToolTip=hint};
            border.MouseLeftButtonDown+=delegate(object s,System.Windows.Input.MouseButtonEventArgs e){e.Handled=true;Safe(action);};
            transportItems.Children.Add(border);return icon;
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(key==Keys.Space && captionButtons!=null && captionButtons.ContainsFocus)return base.ProcessCmdKey(ref msg,key);
            if(sidebar!=null && sidebar.ContainsFocus){
                var focused=System.Windows.Input.Keyboard.FocusedElement;
                if((focused is System.Windows.Controls.Primitives.TextBoxBase || focused is WC.PasswordBox) &&
                    (key & Keys.Alt)==0 && ((key & Keys.Control)==0 || new[]{Keys.A,Keys.C,Keys.V,Keys.X,Keys.Z,Keys.Y,Keys.Left,Keys.Right,Keys.Back,Keys.Delete}.Contains(key&Keys.KeyCode)))return false;
            }
            if(MainMenuStrip!=null)foreach(ToolStripMenuItem group in MainMenuStrip.Items)foreach(ToolStripMenuItem item in group.DropDownItems)
                if(item.ShortcutKeys!=Keys.None && item.ShortcutKeys==key){item.PerformClick();return true;}
            if(key==Keys.Space){TogglePlay();return true;}if(key==Keys.Left || key==Keys.Right){SeekTo(position+(key==Keys.Left?-1:1)/(double)project.Fps,false);return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void WndProc(ref Message m){
            base.WndProc(ref m);
            if(m.Msg==0x24 && m.LParam!=IntPtr.Zero){SetMaximizedWorkArea(m.HWnd,m.LParam);return;}
            if(m.Msg!=0x84 || (int)m.Result!=1 || WindowState==FormWindowState.Maximized)return;
            var p=PointToClient(new Point((short)(m.LParam.ToInt64()&65535),(short)((m.LParam.ToInt64()>>16)&65535)));
            bool l=p.X<6,r=p.X>=ClientSize.Width-6,t=p.Y<6,b=p.Y>=ClientSize.Height-6;
            if(t || b || l || r)m.Result=new IntPtr(t?(l?13:r?14:12):b?(l?16:r?17:15):l?10:11);
        }
    }
}
