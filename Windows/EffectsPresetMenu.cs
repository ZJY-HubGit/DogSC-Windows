using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using System.Windows;
using System.Windows.Controls;
using F=System.Windows.Forms;

namespace DogSC
{
    public class EffectsPresetDocument
    {
        public string Name;
        public EffectsSettings Appearance=new EffectsSettings();
        public double Aspect,Left,Right,Top,Bottom,Volume=1;
        public CameraPose Camera;
        [XmlIgnore]public string Folder;
    }
    internal static class EffectsPresetMenu
    {
        static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DogSC.Windows.Port","Scenes");
        static readonly XmlSerializer Codec=new XmlSerializer(typeof(EffectsPresetDocument));
        static readonly string[] Settings={"Padding","Background","BackgroundFile","Radius","Shadow","Border","Tilt","Intro","FollowCursor","ClickFeedback",
                "PointerShape","PointerSize","PointerIdle","PointerOffset","PointerClickStyle","PointerClickColor","PointerClickScale","PointerClickOpacity","PatternId","PatternScale","PatternOpacity","Mockup","MockupTitle"};
        static void Transfer(EffectsSettings from,EffectsSettings to){foreach(var prop in Settings){var p=typeof(EffectsSettings).GetProperty(prop);p.SetValue(to,p.GetValue(from,null),null);}to.Opening=from.Opening==null?null:from.Opening.Copy();}
        static EffectsPresetDocument Read(string directory)
        {
            using(var f=File.OpenRead(Path.Combine(directory,"scene.xml"))){var p=(EffectsPresetDocument)Codec.Deserialize(f);p.Folder=directory;return p;}
        }
        static IEnumerable<EffectsPresetDocument> All()
        {
            if(!Directory.Exists(Root))yield break;
            foreach(var dir in Directory.GetDirectories(Root)){
                Guid id;if(!Guid.TryParseExact(Path.GetFileName(dir),"N",out id))continue;
                EffectsPresetDocument entry;try{entry=Read(dir);}catch(IOException){continue;}catch(InvalidOperationException){continue;}
                yield return entry;
            }
        }
        static string DefaultId(){string f=Path.Combine(Root,"default.txt");return File.Exists(f)?File.ReadAllText(f).Trim():"";}
        public static void ApplyDefault(EditorProject project)
        {
            try{Guid id;if(Guid.TryParseExact(DefaultId(),"N",out id))Apply(project,Read(Path.Combine(Root,id.ToString("N"))));}catch(IOException){}catch(InvalidOperationException){}
        }
        static void Apply(EditorProject p,EffectsPresetDocument doc)
        {
            var a=doc.Appearance;string former=p.Effects.BackgroundFile;Transfer(a,p.Effects);
            if(!String.IsNullOrEmpty(a.BackgroundFile)){string copy=Path.Combine(doc.Folder,Path.GetFileName(a.BackgroundFile));p.Effects.BackgroundFile=File.Exists(copy)?copy:former;}
            p.CanvasAspect=doc.Aspect;
            foreach(var clip in p.Clips){clip.CropLeft=doc.Left;clip.CropRight=doc.Right;clip.CropTop=doc.Top;clip.CropBottom=doc.Bottom;clip.Volume=doc.Volume;}
            if(doc.Camera!=null)foreach(var l in p.Effects.Layers.Where(l=>l.IsCamera)){var c=doc.Camera;l.CameraBase=new CameraPose{X=c.X,Y=c.Y,Size=c.Size,Opacity=c.Opacity,Shape=c.Shape,Roundness=c.Roundness};}
        }
        static void Save(EditorProject p,string name,EffectsPresetDocument existing)
        {
            string dir=existing==null?Path.Combine(Root,Guid.NewGuid().ToString("N")):existing.Folder;
            Directory.CreateDirectory(dir);var doc=new EffectsPresetDocument{Name=name,Aspect=p.CanvasAspect,Folder=dir};Transfer(p.Effects,doc.Appearance);
            var clip=p.Clips.FirstOrDefault();if(clip!=null){doc.Left=clip.CropLeft;doc.Right=clip.CropRight;doc.Top=clip.CropTop;doc.Bottom=clip.CropBottom;doc.Volume=clip.Volume;}
            var camera=p.Effects.Layers.FirstOrDefault(l=>l.IsCamera);if(camera!=null)doc.Camera=camera.CameraBase;
            string source=doc.Appearance.BackgroundFile;if(!String.IsNullOrWhiteSpace(source)){
                string asset=Guid.NewGuid().ToString("N")+Path.GetExtension(source);File.Copy(source,Path.Combine(dir,asset));doc.Appearance.BackgroundFile=asset;}
            string dest=Path.Combine(dir,"scene.xml"),temp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
            try{using(var f=File.Create(temp))Codec.Serialize(f,doc);if(File.Exists(dest))File.Replace(temp,dest,null);else File.Move(temp,dest);}
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        static void Edit(F.Control owner,EditorProject p,EffectsPresetDocument doc)
        {
            var dialog=new PresetSheet(doc==null?null:doc.Name,p);
            MacSheet.Own(dialog,owner);
            if(dialog.ShowDialog()!=true)return;
            try{if(All().Any(d=>String.Equals(d.Name,dialog.Value,StringComparison.CurrentCultureIgnoreCase)&&(doc==null||d.Folder!=doc.Folder)))throw new IOException("预设名称已存在，请换一个名称。");
                Save(p,dialog.Value,doc);}catch(Exception e){F.MessageBox.Show(owner,e.GetBaseException().Message,"场景预设");}
        }
        public static void Show(F.Control anchor,Func<EditorProject> project,Action<Action> change)
        {
            var menu=new F.ContextMenuStrip {Font=MacUi.Font(12.5f),BackColor=MacUi.Panel,ForeColor=MacUi.Ink,ShowImageMargin=false};
            var docs=All().OrderBy(d=>d.Name).ToList();string current=DefaultId();
            foreach(var doc in docs){var entry=doc;var item=(F.ToolStripMenuItem)menu.Items.Add(doc.Name+(Path.GetFileName(doc.Folder)==current?"  ★":""));
                item.DropDownItems.Add("应用此预设",null,delegate{change(()=>Apply(project(),entry));});
                item.DropDownItems.Add("更新此预设…",null,delegate{Edit(anchor,project(),entry);});
                bool isDefault=Path.GetFileName(doc.Folder)==current;
                item.DropDownItems.Add(isDefault?"取消新录制默认":"设为新录制默认",null,delegate{Directory.CreateDirectory(Root);File.WriteAllText(Path.Combine(Root,"default.txt"),isDefault?"":Path.GetFileName(entry.Folder));});}
            if(docs.Count>0)menu.Items.Add(new F.ToolStripSeparator());
            menu.Items.Add("另存为新预设…",null,delegate{Edit(anchor,project(),null);});
            menu.Closed+=delegate{menu.Dispose();};menu.Show(anchor,0,anchor.Height);
        }
        sealed class PresetSheet:MacSheet
        {
            readonly TextBox name;public string Value{get{return name.Text.Trim();}}
            public PresetSheet(string previous,EditorProject p):base(previous==null?"保存场景预设":"更新场景预设",480,410)
            {
                var body=new StackPanel{Margin=new Thickness(24)};Frame.Child=body;var title=Label(Title,16,true);body.Children.Add(title);MoveArea(title);
                var lead=Label("把这套配置留给下一次录制。",12,false,true);lead.Margin=new Thickness(0,6,0,17);body.Children.Add(lead);
                body.Children.Add(Label("预设名称",12,true));name=new TextBox{Text=previous??"",FontFamily=MacUi.WpfFont,FontSize=13,Padding=new Thickness(7,4,7,4),Margin=new Thickness(0,5,0,10)};
                body.Children.Add(name);var summary=new StackPanel();foreach(var row in new[]{new[]{"layout","画布与屏幕","比例、裁切、样机、描边与阴影"},new[]{"camera","摄像头","基础构图、位置、大小与外观"},new[]{"cursorMotion","光标与运镜","光标样式、点击反馈、开场"},new[]{"speaker","声音与背景","音量与背景资源副本"}}){
                    var entry=new DockPanel{Margin=new Thickness(0,6,0,5)};var ico=IconView(row[0],15);ico.Margin=new Thickness(0,0,10,0);DockPanel.SetDock(ico,Dock.Left);entry.Children.Add(ico);
                    var labels=new StackPanel();labels.Children.Add(Label(row[1],12,true));labels.Children.Add(Label(row[2],10.5,false,true));entry.Children.Add(labels);summary.Children.Add(entry);}
                body.Children.Add(Card(summary));
                var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var cancel=ActionButton("取消",Close);cancel.Margin=new Thickness(0,0,7,0);
                var commit=ActionButton(previous==null?"保存预设":"更新预设",()=>DialogResult=true,true);commit.IsDefault=true;commit.IsEnabled=!String.IsNullOrWhiteSpace(name.Text);
                name.TextChanged+=delegate{commit.IsEnabled=!String.IsNullOrWhiteSpace(name.Text);};buttons.Children.Add(cancel);buttons.Children.Add(commit);body.Children.Add(buttons);Loaded+=delegate{name.Focus();};
            }
        }
    }
}
