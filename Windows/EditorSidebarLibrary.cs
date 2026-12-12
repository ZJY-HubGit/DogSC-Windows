using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DogSC
{
    internal sealed partial class EditorSidebar
    {
        readonly SidebarThumbnails thumbnails=new SidebarThumbnails();
        readonly HashSet<Button> assetButtons=new HashSet<Button>(),cueButtons=new HashSet<Button>();
        List<EditorAsset> assets=new List<EditorAsset>();
        List<SpeechMcp.Cue> cues=new List<SpeechMcp.Cue>();
        ListBox assetList,cueList;
        TextBlock resultMessage;
        Button mainButton,layerButton;
        int columns=2,activeCue=-1;
        static Grid GridPage(){
            var grid=new Grid{Background=Paper};grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            grid.RowDefinitions.Add(new RowDefinition());grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});return grid;
        }
        static void At(Grid grid,UIElement item,int row){Grid.SetRow(item,row);grid.Children.Add(item);}
        static string Kind(string kind){return kind=="Video"?T("视频"):kind=="Image"?T("图片"):kind=="Audio"?T("音频"):T("动效");}
        static string Icon(string kind){return kind=="Video"?"film":kind=="Audio"?"waveform":kind=="Image"?"photoAdd":"sparkle";}
        static List<EditorAsset> Sources(EditorProject p){
            var result=new List<EditorAsset>();if(p==null)return result;
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string,string,string> add=(file,kind,name)=>{
                if(!String.IsNullOrWhiteSpace(file) && seen.Add(file))result.Add(new EditorAsset{File=file,Kind=kind,Name=String.IsNullOrWhiteSpace(name)?Path.GetFileName(file):name});
            };
            foreach(var a in p.Assets)add(a.File,a.Kind,a.Name);
            // Older projects populated their media bin only when the standalone library first opened.
            if(!p.LibraryInitialized){foreach(var c in p.Clips)add(c.File,"Video",null);
                foreach(var layer in p.Effects.Layers.Where(l=>new[]{"Video","Audio","Image","Motion"}.Contains(l.Type)))add(layer.File,layer.Type,null);}
            return result;
        }
        void BuildAssets(){
            assetsDirty=false;assets=Sources(current());assetButtons.Clear();
            assetsPage=GridPage();assetsPage.AllowDrop=true;
            assetsPage.PreviewDragOver+=delegate(object o,DragEventArgs e){if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Effects=DragDropEffects.Copy;e.Handled=true;}};
            assetsPage.Drop+=delegate(object o,DragEventArgs e){if(e.Data.GetDataPresent(DataFormats.FileDrop)){ImportFiles(e.Data.GetData(DataFormats.FileDrop) as string[]);e.Handled=true;}};
            var top=new StackPanel{Margin=new Thickness(10,9,10,5)};At(assetsPage,top,0);
            var tools=new DockPanel();
            var libraryButton=Button("SidebarOpenLibrary","项目素材箱",Symbol("folder"),library);DockPanel.SetDock(libraryButton,System.Windows.Controls.Dock.Right);tools.Children.Add(libraryButton);
            var view=Button("SidebarMediaView",listView?"网格视图":"列表视图",Symbol(listView?"grid":"list"),delegate{listView=!listView;assetsDirty=true;ShowPage();});
            DockPanel.SetDock(view,System.Windows.Controls.Dock.Right);tools.Children.Add(view);
            tools.Children.Add(Label(T("项目素材")+"  "+assets.Count,13,true));top.Children.Add(tools);
            var filters=new WrapPanel{Margin=new Thickness(0,2,0,6)};
            foreach(string type in new[]{"","Video","Image","Audio","Motion"}){
                string selected=type,title=type.Length==0?T("全部"):Kind(type);var choice=Button("SidebarFilter"+(type.Length==0?"All":type),title,Label(title,12,type==filter),delegate{filter=selected;assetsDirty=true;ShowPage();});
                choice.MinHeight=25;choice.Padding=new Thickness(6,1,6,1);choice.Background=type==filter?Well:Brushes.Transparent;filters.Children.Add(choice);
            }top.Children.Add(filters);
            var searchGrid=new DockPanel{LastChildFill=true};
            var loupe=MacSheet.IconView("search",13);loupe.Margin=new Thickness(3,0,5,0);DockPanel.SetDock(loupe,System.Windows.Controls.Dock.Left);searchGrid.Children.Add(loupe);
            var field=new Grid();var search=new TextBox{Name="SidebarSearch",FontFamily=MacUi.WpfFont,FontSize=13,Background=Brushes.Transparent,
                Foreground=Ink,CaretBrush=Ink,BorderThickness=new Thickness(0),Padding=new Thickness(1,4,1,4),Text=query,VerticalContentAlignment=VerticalAlignment.Center};
            AutomationProperties.SetName(search,T("搜索素材"));field.Children.Add(search);
            var hint=Label(T("搜索素材"),13,false,Muted);hint.Margin=new Thickness(3,0,0,0);hint.IsHitTestVisible=false;
            hint.Visibility=query.Length==0?Visibility.Visible:Visibility.Collapsed;field.Children.Add(hint);searchGrid.Children.Add(field);
            top.Children.Add(new Border{Background=Well,CornerRadius=new CornerRadius(7),Padding=new Thickness(5,0,4,0),Child=searchGrid});
            var region=new Grid{Margin=new Thickness(8,3,8,4)};assetList=Scroller("SidebarAssets");region.Children.Add(assetList);
            resultMessage=Label("",13,false,Muted);resultMessage.HorizontalAlignment=HorizontalAlignment.Center;resultMessage.VerticalAlignment=VerticalAlignment.Center;
            resultMessage.TextWrapping=TextWrapping.Wrap;region.Children.Add(resultMessage);At(assetsPage,region,1);
            var bottom=new Grid{Margin=new Thickness(9,5,9,7)};bottom.ColumnDefinitions.Add(new ColumnDefinition());bottom.ColumnDefinitions.Add(new ColumnDefinition());
            mainButton=Button("SidebarInsertMain","插入主轨",T("插入主轨"),delegate{Place("Main");},true);
            layerButton=Button("SidebarInsertLayer","添加叠加",T("添加叠加"),delegate{Place("Overlay");},true);
            mainButton.Margin=new Thickness(0,0,3,0);layerButton.Margin=new Thickness(3,0,0,0);Grid.SetColumn(layerButton,1);
            bottom.Children.Add(mainButton);bottom.Children.Add(layerButton);At(assetsPage,bottom,2);
            search.TextChanged+=delegate{query=search.Text;hint.Visibility=query.Length==0?Visibility.Visible:Visibility.Collapsed;PopulateAssets();};
            var list=assetList;list.SizeChanged+=delegate{if(assetList!=list)return;int count=Math.Max(1,Math.Min(4,(int)(list.ActualWidth/119)));
                if(count!=columns){columns=count;if(!listView)PopulateAssets();}};
            PopulateAssets();
        }
        void Place(string where){
            var a=assets.FirstOrDefault(x=>String.Equals(x.File,selectedPath,StringComparison.OrdinalIgnoreCase));
            if(a==null || !File.Exists(a.File))return;place(a,where);
        }
        void Selection(){
            foreach(var b in assetButtons){var item=b.Tag as EditorAsset;b.BorderBrush=item!=null && item.File==selectedPath?Muted:Brushes.Transparent;}
            var chosen=assets.FirstOrDefault(x=>x.File==selectedPath);
            bool ready=chosen!=null && File.Exists(chosen.File);mainButton.IsEnabled=ready&&chosen.Kind=="Video";
            layerButton.IsEnabled=ready && current()!=null && current().Clips.Count>0;layerButton.Content=T(chosen!=null && chosen.Kind=="Audio"?"添加到音轨":"添加叠加");
            AutomationProperties.SetName(layerButton,(string)layerButton.Content);
        }
        void PopulateAssets(){
            if(assetList==null)return;
            var visible=assets.Where(a=>(filter==""||filter==a.Kind)&&(query.Length==0||a.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
            if(!visible.Any(a=>a.File==selectedPath))selectedPath=visible.Count==0?"":visible[0].File;
            int n=listView?1:Math.Max(1,columns);var rows=new List<Row>();
            for(int i=0;i<visible.Count;i+=n){
                var row=visible.GetRange(i,Math.Min(n,visible.Count-i));int width=n;
                rows.Add(new Row{Draw=delegate{
                    var grid=new Grid{Margin=new Thickness(0,1,0,2)};
                    for(int k=0;k<width;k++)grid.ColumnDefinitions.Add(new ColumnDefinition());
                    for(int k=0;k<row.Count;k++){var card=AssetCard(row[k]);Grid.SetColumn(card,k);grid.Children.Add(card);}return grid;
                }});
            }
            assetList.ItemsSource=rows;resultMessage.Text=assets.Count==0?T("拖入媒体文件，或点击「导入」"):T("没有匹配的素材");
            resultMessage.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;Selection();
        }
        Button AssetCard(EditorAsset a){
            bool listed=listView;
            var box=new Grid{Height=listed?46:87};
            if(listed){box.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(55)});box.ColumnDefinitions.Add(new ColumnDefinition());}
            else{box.RowDefinitions.Add(new RowDefinition{Height=new GridLength(58)});box.RowDefinitions.Add(new RowDefinition());}
            var image=new Image{Stretch=Stretch.UniformToFill};var thumb=new Grid{ClipToBounds=true};thumb.Children.Add(MacSheet.IconView(Icon(a.Kind),listed?16:23));thumb.Children.Add(image);
            box.Children.Add(new Border{Background=Well,CornerRadius=new CornerRadius(6),Child=thumb,ClipToBounds=true});
            var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=listed?new Thickness(7,0,1,0):new Thickness(1,3,1,0)};
            labels.Children.Add(Label(a.Name,12,true));if(listed)labels.Children.Add(Label(Kind(a.Kind),11,false,Muted));
            if(listed)Grid.SetColumn(labels,1);else Grid.SetRow(labels,1);box.Children.Add(labels);
            var b=Button("",a.Name,box,delegate{selectedPath=a.File;Selection();});
            b.Tag=a;b.Padding=new Thickness(3);b.Margin=new Thickness(1);b.ToolTip=a.Name+"\n"+a.File;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.BorderBrush=a.File==selectedPath?Muted:Brushes.Transparent;
            b.Loaded+=async delegate{
                assetButtons.Add(b);
                if(a.Kind!="Video"&&a.Kind!="Image")return;
                var frame=await thumbnails.Get(a.File);if(!IsDisposed && b.IsLoaded && frame!=null)image.Source=frame;
            };b.Unloaded+=delegate{assetButtons.Remove(b);};
            b.MouseDoubleClick+=delegate(object o,MouseButtonEventArgs e){
                if(e.ChangedButton!=MouseButton.Left)return;selectedPath=a.File;Selection();
                if(a.Kind=="Video" && mainButton.IsEnabled)Place("Main");else if(layerButton.IsEnabled)Place("Overlay");e.Handled=true;
            };
            return b;
        }
        void BuildCaptions(){
            captionsDirty=false;activeCue=-1;cueButtons.Clear();captionsPage=GridPage();
            var top=new Grid{Margin=new Thickness(10,11,10,7)};top.ColumnDefinitions.Add(new ColumnDefinition());top.ColumnDefinitions.Add(new ColumnDefinition());
            var editButton=Button("SidebarEditCaptions","编辑字幕",Symbol("subtitle","编辑字幕",13),edit,true);
            var asr=Button("SidebarRecognize","语音识别",Symbol("waveform","语音识别",13),recognize,true);
            Grid.SetColumn(asr,1);editButton.Margin=new Thickness(0,0,3,0);asr.Margin=new Thickness(3,0,0,0);
            top.Children.Add(editButton);top.Children.Add(asr);At(captionsPage,top,0);
            string error=null;var p=current();cues=new List<SpeechMcp.Cue>();
            if(p!=null)try{cues=SpeechMcp.Read(p.Effects).OrderBy(c=>c.Start).ToList();}
                catch(FormatException e){error=e.Message;}catch(IOException e){error=e.Message;}catch(UnauthorizedAccessException e){error=e.Message;}
            if(cues.Count==0){
                var empty=Label(error??T("还没有字幕"),13,false,Muted);empty.TextAlignment=TextAlignment.Center;empty.TextWrapping=TextWrapping.Wrap;
                empty.Margin=new Thickness(12);At(captionsPage,empty,1);return;
            }
            cueList=Scroller("SidebarCaptions");cueList.Margin=new Thickness(9,0,9,6);
            cueList.ItemsSource=cues.Select(c=>new Row{Draw=delegate{return CueButton(c);}}).ToList();At(captionsPage,cueList,1);
            HighlightCue();
        }
        Button CueButton(SpeechMcp.Cue cue){
            var lines=new StackPanel();
            lines.Children.Add(Label(EffectsRender.SrtTime(cue.Start).Replace(',','.')+"  –  "+EffectsRender.SrtTime(cue.End).Replace(',','.'),10.5,false,Muted));
            var words=Label(cue.Text,13);words.TextWrapping=TextWrapping.Wrap;words.Margin=new Thickness(0,3,0,0);lines.Children.Add(words);
            if(!String.IsNullOrWhiteSpace(cue.Secondary)){var secondary=Label(cue.Secondary,12,false,Muted);secondary.TextWrapping=TextWrapping.Wrap;lines.Children.Add(secondary);}
            var b=Button("","跳转到字幕",lines,delegate{seek(cue.Start);});b.Tag=cue;b.Padding=new Thickness(8,5,8,5);b.Margin=new Thickness(0,2,0,2);
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;AutomationProperties.SetName(b,cue.Text);
            b.Loaded+=delegate{cueButtons.Add(b);b.Background=activeCue>=0 && activeCue<cues.Count && cues[activeCue]==cue?Selected:Well;};b.Unloaded+=delegate{cueButtons.Remove(b);};return b;
        }
        void HighlightCue(){
            int lo=0,hi=cues.Count;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(cues[mid].Start<=position)lo=mid+1;else hi=mid;}
            int idx=lo-1;if(idx>=0 && position>=cues[idx].End)idx=-1;
            if(idx==activeCue)return;activeCue=idx;
            foreach(var b in cueButtons)b.Background=idx>=0&&cues[idx]==b.Tag?Selected:Well;
        }
    }
}
