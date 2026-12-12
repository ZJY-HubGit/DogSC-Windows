using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Forms.Integration;
using F=System.Windows.Forms;

namespace DogSC
{
    internal sealed partial class EditorSidebar : F.UserControl
    {
        readonly F.Control assistant;
        readonly ElementHost tabsHost=new ElementHost(),bodyHost=new ElementHost();
        readonly F.Panel pages=new F.Panel();
        readonly Func<EditorProject> current;
        readonly Action<string[]> import;
        readonly Action<EditorAsset,string> place;
        readonly Action library,edit,recognize;
        readonly Action<double> seek;
        readonly string[] keys={"assets","captions","ai"};
        readonly string[] titles={"素材","字幕","AI"};
        string page="assets",filter="",query="",selectedPath="";
        double position;
        bool listView,assetsDirty=true,captionsDirty=true;
        Grid assetsPage,captionsPage;
        internal event Action CollapseRequested;
        internal string ActivePage{get{return page;}}
        internal EditorSidebar(F.Control assistant,Func<EditorProject> current,Action<string[]> importAssets,Action<EditorAsset,string> placeAsset,
                               Action openLibrary,Action<double> seek,Action editCaptions,Action recognize){
            this.assistant=assistant;this.current=current;import=importAssets;place=placeAsset;library=openLibrary;
            this.seek=seek;edit=editCaptions;this.recognize=recognize;
            AutoScaleMode=F.AutoScaleMode.None;Dock=F.DockStyle.Fill;Name="EditorSidebar";AccessibleName="素材、字幕与 AI";
            tabsHost.Name="SidebarHeader";tabsHost.Dock=F.DockStyle.Top;pages.Dock=F.DockStyle.Fill;
            bodyHost.Name="SidebarLibrary";bodyHost.Dock=F.DockStyle.Fill;assistant.Dock=F.DockStyle.Fill;
            pages.Controls.Add(assistant);pages.Controls.Add(bodyHost);Controls.Add(pages);Controls.Add(tabsHost);
            DpiChangedAfterParent+=delegate{SizeHeader();};HandleCreated+=delegate{SizeHeader();};VisibleChanged+=delegate{if(Visible)SizeHeader();};
            RefreshTheme();
        }
        void SizeHeader(){
            double scale=IsHandleCreated?EditorDpi.Scale(this):DeviceDpi/96.0;
            tabsHost.Height=Math.Max(40,(int)Math.Round(40*scale));
        }
        static string T(string cn){return PortLocale.T(cn);}
        static SolidColorBrush Brush(System.Drawing.Color c){var b=new SolidColorBrush(Color.FromArgb(c.A,c.R,c.G,c.B));b.Freeze();return b;}
        static SolidColorBrush ColorBrush(byte r,byte g,byte b){var v=new SolidColorBrush(Color.FromRgb(r,g,b));v.Freeze();return v;}
        static Brush Paper{get{return Brush(MacUi.Panel);}}
        static Brush Ink{get{return Brush(MacUi.Ink);}}
        static Brush Muted{get{return Brush(MacUi.Quiet);}}
        static Brush Well{get{return Brush(MacUi.Inset);}}
        static Brush Line{get{return PortPreferences.Dark?ColorBrush(70,70,75):ColorBrush(224,224,228);}}
        static Brush Selected{get{return PortPreferences.Dark?ColorBrush(67,68,75):ColorBrush(228,229,235);}}
        static TextBlock Label(string text,double size=13,bool bold=false,Brush color=null){
            return new TextBlock{Text=text,FontFamily=MacUi.WpfFont,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                Foreground=color??Ink,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        }
        static ControlTemplate ButtonFace(){
            var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            var box=new FrameworkElementFactory(typeof(Border));box.Name="Face";
            box.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));box.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
            box.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            box.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
            box.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));box.AppendChild(presenter);
            var t=new ControlTemplate(typeof(Button)){VisualTree=box};
            var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};hover.Setters.Add(new Setter(Border.BackgroundProperty,Selected,"Face"));t.Triggers.Add(hover);
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};focus.Setters.Add(new Setter(Border.BorderBrushProperty,Muted,"Face"));t.Triggers.Add(focus);
            var disabled=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};disabled.Setters.Add(new Setter(UIElement.OpacityProperty,.45,"Face"));t.Triggers.Add(disabled);return t;
        }
        ControlTemplate buttonTemplate;
        Button Button(string id,string name,object content,Action action,bool filled=false){
            var b=new Button{Name=id,Content=content,Background=filled?Well:Brushes.Transparent,Foreground=Ink,FontFamily=MacUi.WpfFont,FontSize=13,
                Padding=new Thickness(7,3,7,3),MinHeight=28,BorderThickness=new Thickness(1),BorderBrush=Brushes.Transparent,
                HorizontalContentAlignment=HorizontalAlignment.Center,ToolTip=T(name),Template=buttonTemplate};
            AutomationProperties.SetName(b,T(name));b.Click+=delegate{if(action!=null)action();};return b;
        }
        FrameworkElement Symbol(string icon,string label=null,int size=14){
            var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};row.Children.Add(MacSheet.IconView(icon,size));
            if(!String.IsNullOrEmpty(label)){var word=Label(T(label));word.Margin=new Thickness(5,0,0,0);row.Children.Add(word);}return row;
        }
        void Header(){
            var bar=new DockPanel{LastChildFill=true,Margin=new Thickness(5,0,5,0),Background=Paper};
            var collapse=Button("SidebarCollapse","收起素材面板",Symbol("sidebar"),delegate{var action=CollapseRequested;if(action!=null)action();});
            collapse.Width=31;DockPanel.SetDock(collapse,System.Windows.Controls.Dock.Right);bar.Children.Add(collapse);
            if(page=="assets"){var add=Button("SidebarImport","导入素材",Symbol("plus","导入",12),ChooseFiles);
                DockPanel.SetDock(add,System.Windows.Controls.Dock.Right);bar.Children.Add(add);}
            var group=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Stretch};
            for(int i=0;i<keys.Length;i++){
                string key=keys[i];bool on=key==page;
                var tab=new Grid();var title=Label(T(titles[i]),13,on,on?Ink:Muted);
                var b=Button("SidebarTab"+i,titles[i],title,delegate{SelectPage(key);});
                b.Padding=new Thickness(8,1,8,1);b.MinWidth=32;tab.Children.Add(b);
                if(on)tab.Children.Add(new Border{Height=2,Background=Ink,CornerRadius=new CornerRadius(1),Margin=new Thickness(7,0,7,0),
                    VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false});group.Children.Add(tab);
            }
            bar.Children.Add(group);tabsHost.Child=new Border{Background=Paper,BorderBrush=Line,BorderThickness=new Thickness(0,0,0,1),Child=bar};
        }
        void ChooseFiles(){
            using(var picker=new F.OpenFileDialog{Title=T("导入素材"),Multiselect=true,CheckFileExists=true,
                Filter=T("媒体文件")+"|*.mp4;*.mov;*.m4v;*.mkv;*.avi;*.webm;*.wmv;*.ts;*.mts;*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp;*.tif;*.tiff;*.heic;*.avif;*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg;*.opus;*.aif;*.aiff;*.caf;*.wma;*.dmhtml;*.html;*.htm;*.riv|"+T("所有文件")+"|*.*"})
                if(picker.ShowDialog(FindForm())==F.DialogResult.OK)ImportFiles(picker.FileNames);
        }
        void ImportFiles(string[] files){
            if(files==null || files.Length==0)return;import(files);RefreshProject();
        }
        internal void SelectPage(string name){
            if(!keys.Contains(name))throw new ArgumentOutOfRangeException("name");
            bool change=name!=page;page=name;if(change)Header();ShowPage();
        }
        void ShowPage(){
            bool ai=page=="ai";
            SuspendLayout();try{
                if(ai){bodyHost.Visible=false;assistant.Visible=true;assistant.BringToFront();return;}
                assistant.Visible=false;
                if(page=="assets"){if(assetsDirty || assetsPage==null)BuildAssets();bodyHost.Child=assetsPage;}
                else{if(captionsDirty || captionsPage==null)BuildCaptions();bodyHost.Child=captionsPage;}
                bodyHost.Visible=true;bodyHost.BringToFront();
            }finally{ResumeLayout(true);}
        }
        internal void RefreshProject(){
            assetsDirty=captionsDirty=true;if(!IsDisposed && !Disposing)ShowPage();
        }
        internal void RefreshTheme(){
            BackColor=pages.BackColor=MacUi.Panel;buttonTemplate=ButtonFace();assetsDirty=captionsDirty=true;SizeHeader();Header();ShowPage();
        }
        internal void SetPosition(double value){
            position=value;if(page=="captions" && !captionsDirty)HighlightCue();
        }
        ListBox Scroller(string id){
            var l=new ListBox{Name=id,Background=Brushes.Transparent,Foreground=Ink,BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Padding=new Thickness(0),Focusable=false};
            ScrollViewer.SetCanContentScroll(l,true);ScrollViewer.SetHorizontalScrollBarVisibility(l,ScrollBarVisibility.Disabled);
            VirtualizingStackPanel.SetIsVirtualizing(l,true);VirtualizingStackPanel.SetVirtualizationMode(l,VirtualizationMode.Recycling);
            var style=new Style(typeof(ListBoxItem));style.Setters.Add(new Setter(Control.TemplateProperty,new ControlTemplate(typeof(ListBoxItem)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))}));
            style.Setters.Add(new Setter(UIElement.FocusableProperty,false));style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));l.ItemContainerStyle=style;
            l.ItemTemplate=new DataTemplate{VisualTree=new FrameworkElementFactory(typeof(SidebarRowHost))};return l;
        }
        internal sealed class Row {internal Func<FrameworkElement> Draw;}
        internal sealed class SidebarRowHost : ContentControl{
            public SidebarRowHost(){HorizontalContentAlignment=HorizontalAlignment.Stretch;Focusable=false;DataContextChanged+=delegate{var r=DataContext as Row;Content=r==null?null:r.Draw();};}
        }
    }
}
