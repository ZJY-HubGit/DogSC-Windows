using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using F=System.Windows.Forms;

namespace DogSC
{
    internal sealed class MacExport : MacSheet
    {
        readonly EditorProject source,options;
        readonly EditorMedia media;
        readonly TextBlock facts=Label("",12),estimate=Label("",12,false,true),dirText=Label("",12);
        readonly TextBox name=new TextBox{BorderThickness=new Thickness(0),FontSize=12.5,Padding=new Thickness(6),VerticalContentAlignment=VerticalAlignment.Center};
        readonly StackPanel videoOptions=new StackPanel();
        readonly Image poster=new Image{Stretch=Stretch.Uniform};
        readonly int[] heights={0,720,1080,1440,2160};
        readonly string[] qualities={"compact","high","maximum"};
        string folder,chosen;
        bool audio;
        public static string Choose(F.IWin32Window owner,EditorProject p){
            var dialog=new MacExport(p);Own(dialog,owner);
            var editor=owner as EditorForm;if(editor!=null)dialog.poster.Source=editor.ExportPoster();
            if(dialog.ShowDialog()!=true)return null;
            p.Fps=dialog.options.Fps;p.Height=dialog.options.Height;p.VideoCodec=dialog.options.VideoCodec;p.Quality=dialog.options.Quality;
            return dialog.chosen;
        }
        MacExport(EditorProject p):base("导出",760,530){
            source=p;options=EditorProject.Deserialize(p.Serialize());media=EditorRender.Probe(p.Clips[0].File);
            folder=Directory.Exists(PortPreferences.ExportFolder)?PortPreferences.ExportFolder:Path.GetDirectoryName(p.Clips[0].File);
            name.Text=Path.GetFileNameWithoutExtension(p.Location??p.Clips[0].File)+"-导出";
            name.FontFamily=MacUi.WpfFont;name.Foreground=Ink;name.Background=Fill;
            var outer=new DockPanel{Margin=new Thickness(21,13,20,14)};Frame.Child=outer;
            var header=new DockPanel{Height=34,Margin=new Thickness(0,0,0,10),Background=Brushes.Transparent};MoveArea(header);
            var x=ActionButton("",Close);x.Content=IconView("close",17);x.Width=34;x.Padding=new Thickness(0);DockPanel.SetDock(x,Dock.Right);header.Children.Add(x);header.Children.Add(Label("导出",18,true));
            DockPanel.SetDock(header,Dock.Top);outer.Children.Add(header);
            var foot=new DockPanel{Height=44,Margin=new Thickness(0,6,0,0)};var go=ActionButton("开始导出",Accept,true);go.MinWidth=108;go.Height=36;go.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(go,Dock.Right);foot.Children.Add(go);
            var cancel=ActionButton("取消",Close);cancel.Height=36;cancel.Margin=new Thickness(0,0,8,0);cancel.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(cancel,Dock.Right);foot.Children.Add(cancel);
            foot.Children.Add(estimate);DockPanel.SetDock(foot,Dock.Bottom);outer.Children.Add(foot);
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(22)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(300)});outer.Children.Add(grid);
            var left=new StackPanel();grid.Children.Add(left);
            left.Children.Add(new Border{Background=Fill,CornerRadius=new CornerRadius(9),Height=220,Padding=new Thickness(4),Child=poster,ClipToBounds=true});
            var note=Label("导出规格",13,true);note.Margin=new Thickness(0,15,0,7);left.Children.Add(note);left.Children.Add(facts);
            var right=new StackPanel();var scroll=new ScrollViewer{Content=right,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetColumn(scroll,2);grid.Children.Add(scroll);
            Section(right,"导出内容",Segments(new[]{"视频 · MP4","音频 · M4A"},0,i=>{audio=i==1;Refresh();}));
            right.Children.Add(videoOptions);
            Section(videoOptions,"分辨率",Segments(new[]{"原始","720p","1080p","1440p","4K"},Array.IndexOf(heights,p.Height),i=>{options.Height=heights[i];Refresh();}));
            var two=new Grid();two.ColumnDefinitions.Add(new ColumnDefinition());two.ColumnDefinitions.Add(new ColumnDefinition());videoOptions.Children.Add(two);
            var a=new StackPanel{Margin=new Thickness(0,0,5,0)};var b=new StackPanel{Margin=new Thickness(5,0,0,0)};two.Children.Add(a);Grid.SetColumn(b,1);two.Children.Add(b);
            Section(a,"帧率",Segments(new[]{"30","60"},p.Fps==60?1:0,i=>{options.Fps=i==1?60:30;Refresh();}));
            Section(b,"编码",Segments(new[]{"H.264","HEVC"},p.VideoCodec=="hevc"?1:0,i=>{options.VideoCodec=i==1?"hevc":"h264";Refresh();}));
            Section(videoOptions,"画质",Segments(new[]{"紧凑","高","最高"},Array.IndexOf(qualities,p.Quality),i=>{options.Quality=qualities[i];Refresh();}));
            Section(right,"文件",new Border{CornerRadius=new CornerRadius(8),Background=Fill,Padding=new Thickness(4,0,4,0),Child=name});
            var dir=new DockPanel();var browse=ActionButton("更改",delegate{using(var f=new F.FolderBrowserDialog{SelectedPath=folder})if(f.ShowDialog()==F.DialogResult.OK){folder=f.SelectedPath;Refresh();}});
            DockPanel.SetDock(browse,Dock.Right);dir.Children.Add(browse);dir.Children.Add(dirText);right.Children.Add(dir);Refresh();
        }
        static void Section(Panel parent,string label,UIElement control){
            var t=Label(label,13,true);t.Margin=new Thickness(0,2,0,5);parent.Children.Add(t);parent.Children.Add(control);if(control is FrameworkElement)((FrameworkElement)control).Margin=new Thickness(0,0,0,10);
        }
        void Refresh(){
            int w,h;EditorRender.Dimensions(options,media,out w,out h);
            string time=TimeSpan.FromSeconds(source.Duration).ToString(@"hh\:mm\:ss"),codec=audio?"AAC":options.VideoCodec=="hevc"?"HEVC":"H.264",format=audio?"M4A":"MP4";
            facts.Text=time+"    ·    "+(audio?"":w+" × "+h+"    ·    "+options.Fps+" FPS    ·    ")+codec+"    ·    "+format;
            double estimateMB=source.Duration*(audio?192000:192000+w*(double)h*options.Fps*(options.VideoCodec=="hevc"?.055:.085)*(options.Quality=="maximum"?1.8:options.Quality=="compact"?.6:1))/8000000;
            estimate.Text=PortLocale.T("约")+" "+estimateMB.ToString("0.0")+" MB";dirText.Text=Path.GetFileName(folder.TrimEnd('\\'));dirText.ToolTip=folder;videoOptions.Visibility=audio?Visibility.Collapsed:Visibility.Visible;
        }
        void Accept(){
            string value=name.Text.Trim();
            if(value.Length==0||value.IndexOfAny(Path.GetInvalidFileNameChars())>=0||value=="."||value==".."||value.EndsWith(".")){MessageBox.Show(this,"请填写有效的文件名。");name.Focus();return;}
            chosen=Path.Combine(folder,value+(audio?".m4a":".mp4"));
            if(File.Exists(chosen)&&MessageBox.Show(this,"替换已有文件？\n"+chosen,"DogSC",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            DialogResult=true;
        }
    }
}
