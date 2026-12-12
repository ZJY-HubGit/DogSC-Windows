using System;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using F=System.Windows.Forms;

namespace DogSC
{
    internal class MacSheet : Window
    {
        protected readonly Border Frame;
        protected static SolidColorBrush Brush(System.Drawing.Color c){return new SolidColorBrush(Color.FromArgb(c.A,c.R,c.G,c.B));}
        protected static SolidColorBrush Paper{get{return Brush(MacUi.Panel);}}
        protected static SolidColorBrush Fill{get{return Brush(MacUi.Inset);}}
        protected static SolidColorBrush Ink{get{return Brush(MacUi.Ink);}}
        protected static SolidColorBrush Muted{get{return Brush(MacUi.Quiet);}}
        protected static SolidColorBrush Line{get{return new SolidColorBrush(PortPreferences.Dark?Color.FromRgb(73,73,78):Color.FromRgb(225,225,229));}}
        protected static readonly ControlTemplate ButtonTemplate=(ControlTemplate)XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='face' Background='{TemplateBinding Background}' CornerRadius='8' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='face' Property='Opacity' Value='0.80'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='face' Property='Opacity' Value='0.6'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
        public MacSheet(string title,double width,double height){
            Title=PortLocale.T(title);WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
            ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterScreen;ShowInTaskbar=false;
            FontFamily=MacUi.WpfFont;FontSize=13;Foreground=Ink;UseLayoutRounding=true;
            double scale=Math.Min(1,Math.Min((SystemParameters.WorkArea.Width-20)/width,(SystemParameters.WorkArea.Height-20)/height));
            Width=width*scale;Height=height*scale;
            Frame=new Border{Width=width-4,Height=height-4,CornerRadius=new CornerRadius(13),Background=Paper,BorderBrush=Line,BorderThickness=new Thickness(1),
                ClipToBounds=true,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            Content=new Viewbox{Stretch=Stretch.Uniform,Child=Frame};
            PreviewKeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Escape){e.Handled=true;Close();}};
        }
        public static void Own(Window w,F.IWin32Window owner){if(owner!=null && owner.Handle!=IntPtr.Zero){new WindowInteropHelper(w).Owner=owner.Handle;w.WindowStartupLocation=WindowStartupLocation.CenterOwner;}}
        protected static TextBlock Label(string value,double size,bool bold=false,bool secondary=false){
            return new TextBlock{Text=PortLocale.T(value),FontFamily=MacUi.WpfFont,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                Foreground=secondary?Muted:Ink,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        }
        protected static Button ActionButton(string title,Action click,bool primary=false){
            var b=new Button{Content=PortLocale.T(title),Template=ButtonTemplate,FontFamily=MacUi.WpfFont,FontSize=13.5,Padding=new Thickness(14,5,14,5),
                Foreground=primary?Paper:Ink,Background=primary?Ink:Fill,MinHeight=32,HorizontalContentAlignment=HorizontalAlignment.Center};
            b.Click+=delegate{click();};return b;
        }
        protected internal static Image IconView(string kind,int size){
            // Render at double density so the same glyph stays crisp on a Retina-scale screen.
            var bmp=MacUi.Glyph(kind,size*2,MacUi.Ink);
            var r=new System.Drawing.Rectangle(0,0,bmp.Width,bmp.Height);
            var data=bmp.LockBits(r,ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try{var src=BitmapSource.Create(r.Width,r.Height,192,192,PixelFormats.Pbgra32,null,data.Scan0,data.Stride*r.Height,data.Stride);src.Freeze();
                return new Image{Width=size,Height=size,Source=src,Stretch=Stretch.Uniform};}
            finally{bmp.UnlockBits(data);}
        }
        protected void MoveArea(UIElement e){e.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs m){if(m.ChangedButton==MouseButton.Left && m.ButtonState==MouseButtonState.Pressed)try{DragMove();}catch(InvalidOperationException){}};}
        protected static Border Card(UIElement content,int radius=10){return new Border{CornerRadius=new CornerRadius(radius),Background=Fill,Padding=new Thickness(12,4,12,4),Child=content,Margin=new Thickness(0,5,0,13)};}
        protected static ComboBox Choice(string[] options,int selected,Action<int> change){
            var cb=new ComboBox{ItemsSource=options.Select(PortLocale.T).ToArray(),SelectedIndex=Math.Max(0,selected),MinWidth=100,MinHeight=27,FontFamily=MacUi.WpfFont,FontSize=12};
            cb.SelectionChanged+=delegate{if(cb.SelectedIndex>=0)change(cb.SelectedIndex);};return cb;
        }
        protected static Border Segments(string[] labels,int active,Action<int> change){
            var strip=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=labels.Length};
            Action<int> select=delegate(int n){for(int i=0;i<strip.Children.Count;i++){var b=(Button)strip.Children[i];b.Background=i==n?Ink:Brushes.Transparent;b.Foreground=i==n?Paper:Muted;}};
            for(int i=0;i<labels.Length;i++){int n=i;var b=ActionButton(labels[i],delegate{select(n);change(n);});b.MinHeight=28;b.Padding=new Thickness(7,3,7,3);strip.Children.Add(b);}
            select(active);return new Border{Background=Fill,CornerRadius=new CornerRadius(9),Padding=new Thickness(3),Child=strip};
        }
        protected static Button Switch(bool state,Action<bool> change){
            var thumb=new Border{Width=16,Height=16,Background=Brushes.White,CornerRadius=new CornerRadius(8)};
            var track=new Border{CornerRadius=new CornerRadius(12),Width=35,Height=21,Padding=new Thickness(3,2,3,2),Child=thumb};
            Action redraw=delegate{thumb.HorizontalAlignment=state?HorizontalAlignment.Right:HorizontalAlignment.Left;track.Background=state?new SolidColorBrush(Color.FromRgb(103,100,217)):Line;};
            var b=ActionButton("",delegate{state=!state;change(state);redraw();});b.Content=track;b.Padding=new Thickness(0);b.Background=Brushes.Transparent;redraw();return b;
        }
        protected static UIElement Row(string title,UIElement control,string detail=null){
            var dock=new DockPanel{MinHeight=50,Margin=new Thickness(3,1,3,1)};if(control!=null){DockPanel.SetDock(control,Dock.Right);if(control is FrameworkElement)((FrameworkElement)control).VerticalAlignment=VerticalAlignment.Center;dock.Children.Add(control);}
            var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,5,13,5)};stack.Children.Add(Label(title,13,true));if(detail!=null)stack.Children.Add(Label(detail,11,false,true));dock.Children.Add(stack);return dock;
        }
    }

    internal sealed class MacSettings : MacSheet,F.IWin32Window
    {
        readonly string[] pages={"通用","编辑与导出","录制","AI","快捷键","权限","关于 DogSC"};
        readonly string[] glyphs={"settings","editorLayout","record","sparkle","keyboard","shield","info"};
        int selected;
        bool compact;
        IntPtr F.IWin32Window.Handle{get{return new WindowInteropHelper(this).Handle;}}
        const double PreferredWidth=860,PreferredHeight=610,CaptionHeight=36;
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        public MacSettings():base("设置",PreferredWidth,PreferredHeight){
            AllowsTransparency=false;WindowStyle=WindowStyle.SingleBorderWindow;ResizeMode=ResizeMode.CanMinimize;ShowInTaskbar=true;
            Background=Paper;((Viewbox)Content).Child=null;Content=null;Frame.Width=Frame.Height=Double.NaN;Frame.HorizontalAlignment=HorizontalAlignment.Stretch;
            Frame.VerticalAlignment=VerticalAlignment.Stretch;Frame.CornerRadius=new CornerRadius(0);Content=Frame;
            WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=CaptionHeight,UseAeroCaptionButtons=false,
                GlassFrameThickness=new Thickness(0),ResizeBorderThickness=new Thickness(0),CornerRadius=new CornerRadius(0)});
            SourceInitialized+=delegate{FitMonitor(new WindowInteropHelper(this).Owner);};
            DpiChanged+=delegate{Dispatcher.BeginInvoke(new Action(()=>FitMonitor(IntPtr.Zero)));};
            SizeChanged+=delegate{bool narrow=ActualWidth<620;if(compact!=narrow){compact=narrow;Build();}};
            Build();
        }
        void FitMonitor(IntPtr parent){
            var hwnd=parent!=IntPtr.Zero?parent:new WindowInteropHelper(this).Handle;
            var area=F.Screen.FromHandle(hwnd).WorkingArea;double dpi=96;
            try{var value=GetDpiForWindow(hwnd);if(value>0)dpi=value;}
            catch(EntryPointNotFoundException){var source=PresentationSource.FromVisual(this);if(source!=null && source.CompositionTarget!=null)dpi=96*source.CompositionTarget.TransformToDevice.M11;}
            Width=Math.Min(PreferredWidth,Math.Max(1,area.Width*96/dpi-12));
            Height=Math.Min(PreferredHeight,Math.Max(1,area.Height*96/dpi-12));
        }
        Button CaptionButton(bool close){
            string name=close?(PortPreferences.English?"Close":"关闭"):(PortPreferences.English?"Minimize":"最小化");
            var b=new Button{Name=close?"SettingsClose":"SettingsMinimize",Width=46,Height=CaptionHeight,Padding=new Thickness(0),
                Foreground=Ink,Background=Brushes.Transparent,BorderThickness=new Thickness(0),ToolTip=name,
                VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center};
            AutomationProperties.SetName(b,name);WindowChrome.SetIsHitTestVisibleInChrome(b,true);
            var content=new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);content.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
            var border=new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));border.AppendChild(content);
            var template=new ControlTemplate(typeof(Button)){VisualTree=border};
            string[] colors=close?new[]{"#C42B1C","#A52018"}:PortPreferences.Dark?new[]{"#414145","#343437"}:new[]{"#E6E6E9","#DADADF"};
            for(int i=0;i<2;i++){var trigger=new Trigger{Property=i==0?IsMouseOverProperty:Button.IsPressedProperty,Value=true};
                trigger.Setters.Add(new Setter(Control.BackgroundProperty,new BrushConverter().ConvertFromString(colors[i])));if(close)trigger.Setters.Add(new Setter(Control.ForegroundProperty,Brushes.White));template.Triggers.Add(trigger);}
            b.Template=template;b.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");b.FontSize=10;
            b.Content=close?"\uE8BB":"\uE921";b.Click+=delegate{if(close)Close();else SystemCommands.MinimizeWindow(this);};return b;
        }
        UIElement TitleBar(){
            var bar=new Grid{Height=CaptionHeight,Background=Paper};
            var text=Label("设置",13,true);text.Margin=new Thickness(15,0,95,0);bar.Children.Add(text);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            actions.Children.Add(CaptionButton(false));actions.Children.Add(CaptionButton(true));bar.Children.Add(actions);return bar;
        }
        static void Enlarge(UIElement control,string label){
            if(control==null)return;
            var b=control as Button;
            if(b!=null){b.MinHeight=36;b.MinWidth=52;b.FontSize=14;AutomationProperties.SetName(b,PortLocale.T(label)+(b.Content is string && !String.IsNullOrEmpty((string)b.Content)?" "+b.Content:""));
                if(b.Content is string)b.Padding=new Thickness(15,5,15,5);return;}
            var combo=control as ComboBox;
            if(combo!=null){combo.MinHeight=36;combo.MinWidth=112;combo.FontSize=14;combo.VerticalContentAlignment=VerticalAlignment.Center;AutomationProperties.SetName(combo,PortLocale.T(label));return;}
            var border=control as Border;var panel=border==null?null:border.Child as Panel;
            if(panel!=null)foreach(var segment in panel.Children.OfType<Button>()){segment.MinHeight=32;segment.MinWidth=42;segment.FontSize=14;}
        }
        void Build(){
            Title=PortLocale.T("设置");Frame.Background=Paper;Frame.BorderBrush=Line;Background=Paper;
            var shell=new DockPanel();Frame.Child=shell;var header=TitleBar();DockPanel.SetDock(header,Dock.Top);shell.Children.Add(header);
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(compact?58:202)});grid.ColumnDefinitions.Add(new ColumnDefinition());shell.Children.Add(grid);
            var sidebar=new DockPanel{Background=Fill,Margin=new Thickness(0)};grid.Children.Add(sidebar);
            var last=Nav(pages.Length-1);DockPanel.SetDock(last,Dock.Bottom);sidebar.Children.Add(last);
            var tabs=new StackPanel{Margin=new Thickness(0,10,0,0)};for(int i=0;i<pages.Length-1;i++)tabs.Children.Add(Nav(i));
            sidebar.Children.Add(new ScrollViewer{Content=tabs,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            var panel=new StackPanel{Margin=compact?new Thickness(13,16,13,16):new Thickness(30,21,30,25)};
            var scroll=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Grid.SetColumn(scroll,1);grid.Children.Add(scroll);
            string[] leads={"语言、外观和文件放在哪里","预览、时间线与导出偏好","新录制默认带上哪些声音和画面","连接剪辑助手","在录制和编辑时快速操作","管理摄像头和麦克风权限","录得清楚，剪得轻松，运镜自然。"};
            var title=Label(pages[selected],26,true);panel.Children.Add(title);var lead=Label(leads[selected],14,false,true);lead.Margin=new Thickness(0,5,0,17);panel.Children.Add(lead);
            var items=new StackPanel();panel.Children.Add(Card(items));
            Action<string,UIElement,string> row=(name,value,hint)=>{
                if(items.Children.Count>0)items.Children.Add(new Border{Height=1,Background=Line});Enlarge(value,name);
                var item=(DockPanel)Row(name,value,hint);item.MinHeight=58;var labels=(StackPanel)item.Children[item.Children.Count-1];
                foreach(var label in labels.Children.OfType<TextBlock>())label.FontSize+=1;
                items.Children.Add(item);};
            Action redraw=delegate{PortPreferences.Save();Build();};
            switch(selected){
                case 0:
                    row("语言",Choice(new[]{"简体中文","English"},PortPreferences.English?1:0,i=>{PortPreferences.English=i==1;redraw();}),null);
                    row("外观",Segments(new[]{"浅色","深色"},PortPreferences.Dark?1:0,i=>{PortPreferences.Dark=i==1;redraw();}),null);
                    row("录制文件夹",Folder(true),PortPreferences.RecordingFolder);break;
                case 1:
                    row("时间线吸附",Switch(PortPreferences.Snapping,b=>{PortPreferences.Snapping=b;PortPreferences.Save();}),"拖动时吸附到播放头和片段边缘");
                    row("导出到",Folder(false),PortPreferences.ExportFolder);
                    int[] heights={0,1080,1440,2160};row("默认分辨率",Choice(new[]{"原始","1080p","1440p","4K"},Array.IndexOf(heights,PortPreferences.DefaultHeight),i=>{PortPreferences.DefaultHeight=heights[i];PortPreferences.Save();}),null);
                    row("导出完成时播放提示音",Switch(PortPreferences.ExportSound,b=>{PortPreferences.ExportSound=b;PortPreferences.Save();}),null);break;
                case 2:
                    row("录制系统声音",Switch(PortPreferences.SystemAudio,b=>{PortPreferences.SystemAudio=b;PortPreferences.Save();}),"电脑播放的声音");
                    row("录制帧率",Segments(new[]{"30","60"},PortPreferences.FrameRate==60?1:0,i=>{PortPreferences.FrameRate=i==0?30:60;PortPreferences.Save();}),null);
                    row("录制系统光标",Switch(PortPreferences.Pointer,b=>{PortPreferences.Pointer=b;PortPreferences.Save();}),null);
                    row("保存光标轨迹",Switch(PortPreferences.CaptureTrace,b=>{PortPreferences.CaptureTrace=b;PortPreferences.Save();}),"用于自动跟随与点击反馈");break;
                case 3:
                    row("连接方式",ActionButton("配置连接",delegate{AssistantActions.Configure(new WindowInteropHelper(this).Handle);Build();}),
                        PortPreferences.Provider==1?"当前使用兼容 Chat Completions 的 API":"当前使用本机 Codex CLI");
                    row("剪辑助手",Label("Ctrl + K",13),"在编辑器顶栏点「AI 助手」，输入要求后预览修改。");
                    row("AI 使用说明",ActionButton("打开",AssistantActions.OpenGuide),"连接设置、离线语音字幕和常见问题");break;
                case 4:
                    foreach(var pair in new[]{"录制标记|Ctrl + Alt + M","暂停 / 继续录制|Ctrl + Alt + P","结束录制|Ctrl + Alt + R","分割片段|Ctrl + B","素材箱|Ctrl + L","AI 助手|Ctrl + K","保存项目|Ctrl + S","导出|Ctrl + E","撤销|Ctrl + Z"}){var s=pair.Split('|');row(s[0],Label(s[1],13),null);}break;
                case 5:
                    row("摄像头",ActionButton("打开设置",()=>Process.Start("ms-settings:privacy-webcam")),"允许桌面应用访问摄像头");
                    row("麦克风",ActionButton("打开设置",()=>Process.Start("ms-settings:privacy-microphone")),"允许桌面应用访问麦克风");break;
                case 6:
                    row("DogSC for Windows",Label("v0.2.1",14,true),"基于上游 v0.2.1 · Windows x64 移植预览版");
                    row("使用说明",ActionButton("打开",()=>Process.Start("notepad.exe",EditorRender.Quote(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"使用说明.txt")))),null);
                    row("开源许可",ActionButton("查看",()=>Process.Start("explorer.exe",EditorRender.Quote(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Licenses")))),null);break;
            }
        }
        Button Folder(bool recording){return ActionButton("更改",delegate{using(var picker=new F.FolderBrowserDialog{SelectedPath=recording?PortPreferences.RecordingFolder:PortPreferences.ExportFolder}){
            if(picker.ShowDialog(this)!=F.DialogResult.OK)return;if(recording)PortPreferences.RecordingFolder=picker.SelectedPath;else PortPreferences.ExportFolder=picker.SelectedPath;PortPreferences.Save();Build();}});}
        Button Nav(int index){
            var b=ActionButton("",()=>{selected=index;Build();});b.Margin=new Thickness(compact?5:9,1,compact?5:9,index==pages.Length-1?9:1);b.Height=42;b.Padding=new Thickness(compact?0:12,0,compact?0:12,0);
            b.HorizontalContentAlignment=compact?HorizontalAlignment.Center:HorizontalAlignment.Left;
            string caption=PortLocale.T(pages[index]);b.ToolTip=caption;AutomationProperties.SetName(b,caption);b.Name="SettingsPage"+index;
            b.Background=selected==index?Line:Brushes.Transparent;var stack=new StackPanel{Orientation=Orientation.Horizontal};stack.Children.Add(IconView(glyphs[index],19));
            if(!compact){var t=Label(pages[index],15,selected==index);t.Margin=new Thickness(10,0,0,0);stack.Children.Add(t);}
            b.Content=stack;return b;
        }
    }
}
