using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace DogSC
{
    public partial class EditorForm
    {
        void AssetBin()
        {
            Stop();string before=project.Serialize();
            var copy=EditorProject.Deserialize(before);
            if(!copy.LibraryInitialized) {
                foreach(var c in copy.Clips)copy.RememberAsset(c.File,"Video");
                foreach(var l in copy.Effects.Layers.Where(l=>!String.IsNullOrWhiteSpace(l.File)))copy.RememberAsset(l.File,l.Type);
                copy.LibraryInitialized=true;
            }
            using(var bin=new EditorLibrary(copy)) {
                bin.ShowDialog(this);
                if(bin.Placement!=null) {
                    var placed=EditorProject.Deserialize(copy.Serialize());
                    try {Place(placed,bin.Selection,bin.Placement);copy=placed;}
                    catch(Exception e){MessageBox.Show(this,e.GetBaseException().Message,"放置素材",MessageBoxButtons.OK,MessageBoxIcon.Information);}
                }
            }
            copy.Location=project.Location;copy.LoadedHash=project.LoadedHash;project=copy;Push(before);RefreshTimeline(position);
        }
        internal static void InsertMain(EditorProject p,string path,double at)
        {
            p.CaptureTimelineLinks();
            double head=0;int i=0;
            for(;i<p.Clips.Count;i++){
                var c=p.Clips[i];double end=head+c.Duration;
                if(at<=head+.00001)break;
                if(at<end-.00001){
                    double source=c.Start+(at-head)*c.Speed;var right=c.Copy();c.End=source;right.Start=source;
                    p.Clips.Insert(i+1,right);i++;break;
                }
                head=end;
            }
            Import(p,path,at);var inserted=p.Clips[p.Clips.Count-1];p.Clips.RemoveAt(p.Clips.Count-1);p.Clips.Insert(i,inserted);p.RebuildTimelineLinks();
        }
        void Place(EditorProject p,EditorAsset a,string placement)
        {
            if(placement=="Main"){InsertMain(p,a.File,position);return;}
            if(position>=p.Duration)throw new InvalidOperationException("请在主轨的有效时间内添加叠加素材。");
            var l=new EffectLayer {File=a.File,Type=a.Kind,Start=position,Fill=placement=="Full",Volume=1};
            if(a.Kind=="Image")l.Duration=Math.Min(4,p.Duration-position);
            if(a.Kind=="Motion"){l.Duration=Math.Min(MotionBrowser.Duration(a.File),p.Duration-position);l.Fill=true;}
            p.Effects.Layers.Add(l);
        }
    }

    internal sealed class EditorLibrary : Form
    {
        readonly EditorProject project;
        readonly ListView list = new ListView {Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,MultiSelect=false,HideSelection=false,ShowItemToolTips=true};
        readonly Button main,overlay,full,resolve,remove;
        readonly Label filePath=new Label{Dock=DockStyle.Bottom,Height=38,Padding=new Padding(8),AutoEllipsis=true};
        public EditorAsset Selection {get {return list.SelectedItems.Count==0?null:(EditorAsset)list.SelectedItems[0].Tag;}}
        public string Placement;
        public EditorLibrary(EditorProject p)
        {
            SuspendLayout();AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);Font=new Font("Microsoft YaHei UI",9);
            project=p;Text="项目素材箱";StartPosition=FormStartPosition.CenterParent;Size=new Size(800,460);MinimumSize=new Size(540,320);
            var bar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(4)};
            Add(bar,"导入文件…",delegate {using(var d=new OpenFileDialog {Multiselect=true,Filter="视频、图像、音频与动效|*.mp4;*.mov;*.m4v;*.mkv;*.avi;*.webm;*.wmv;*.ts;*.mts;*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp;*.tif;*.tiff;*.heic;*.avif;*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg;*.opus;*.aif;*.aiff;*.caf;*.wma;*.dmhtml;*.html;*.htm;*.riv|所有文件|*.*"})if(d.ShowDialog(this)==DialogResult.OK)ImportFiles(d.FileNames);});
            main=Add(bar,"插入主轨",delegate {Place("Main");});
            overlay=Add(bar,"添加叠加",delegate {Place("Layer");});
            full=Add(bar,"铺满画布",delegate {Place("Full");});
            resolve=Add(bar,"重新定位…",Relink);
            remove=Add(bar,"移出素材箱",delegate{var a=Selection;if(a!=null){project.Assets.Remove(a);Reload(null);}});
            list.Columns.Add("素材名称",300);list.Columns.Add("类型",100);list.Columns.Add("文件位置",450);
            list.SelectedIndexChanged+=delegate {SelectionChanged();};
            list.DoubleClick+=delegate{if(Selection!=null)Attempt(delegate{Place(Selection.Kind=="Video"?"Main":"Layer");});};
            AllowDrop=true;DragEnter+=delegate(object o,DragEventArgs e){if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
            DragDrop+=delegate(object o,DragEventArgs e){Attempt(delegate{ImportFiles((string[])e.Data.GetData(DataFormats.FileDrop));});};
            Controls.Add(list);Controls.Add(filePath);Controls.Add(bar);ResumeLayout(true);Reload(null);
        }
        Button Add(Control parent,string label,Action action) {
            var b=MacUi.DialogButton(label);b.Click+=delegate{Attempt(action);};parent.Controls.Add(b);return b;
        }
        void Attempt(Action a){try{a();}catch(Exception e){MessageBox.Show(this,e.GetBaseException().Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Information);}}
        void Place(string where){
            var a=Selection;if(a==null)return;
            if(!File.Exists(a.File))throw new FileNotFoundException("找不到素材，请先重新定位。",a.File);
            if(where!="Main" && project.Clips.Count==0)throw new InvalidOperationException("先插入一个视频到主轨。");
            Placement=where;DialogResult=DialogResult.OK;
        }
        void ImportFiles(string[] files){
            if(files==null || files.Length==0)return;
            foreach(string f in files){if(!File.Exists(f))throw new FileNotFoundException("请拖入媒体文件。",f);EditorAsset.Infer(f);}
            foreach(string f in files)project.RememberAsset(f);Reload(files[0]);
        }
        void Relink(){
            var a=Selection;if(a==null)return;
            using(var d=new OpenFileDialog{Title="为 "+a.Name+" 选择新文件"}) {
                if(d.ShowDialog(this)!=DialogResult.OK)return;string path=d.FileName,old=a.File;
                if(EditorAsset.Infer(path)!=a.Kind)throw new InvalidDataException("请选择同一类型的素材。");
                var linked=project.Clips.Where(c=>String.Equals(c.File,old,StringComparison.OrdinalIgnoreCase)).ToList();
                if(linked.Count>0){
                    double duration=EditorRender.Probe(path).Duration;
                    if(linked.Any(c=>c.End>duration+.12))throw new InvalidDataException("替换素材短于已剪辑的片段。");
                }
                foreach(var clip in linked)clip.File=path;
                foreach(var l in project.Effects.Layers.Concat(project.Clips.SelectMany(c=>c.Attachments).Select(t=>t.Template)))
                    if(String.Equals(l.File,old,StringComparison.OrdinalIgnoreCase))l.File=path;
                if(String.Equals(project.Effects.BackgroundFile,old,StringComparison.OrdinalIgnoreCase))project.Effects.BackgroundFile=path;
                project.Assets.RemoveAll(v=>v!=a && String.Equals(v.File,path,StringComparison.OrdinalIgnoreCase));
                a.File=path;Reload(path);
            }
        }
        void Reload(string selected){
            list.BeginUpdate();list.Items.Clear();
            foreach(var a in project.Assets){
                string kind=a.Kind=="Video"?"视频":a.Kind=="Image"?"图像":a.Kind=="Audio"?"音频":"动效";
                bool exists=File.Exists(a.File);
                var item=new ListViewItem(new[]{a.Name,kind,exists?a.File:"文件缺失 · "+a.File}){Tag=a,ToolTipText=a.File};
                if(!exists)item.ForeColor=Color.Firebrick;list.Items.Add(item);if(a.File==selected)item.Selected=true;
            }
            list.EndUpdate();if(list.SelectedItems.Count==0 && list.Items.Count>0)list.Items[0].Selected=true;
            SelectionChanged();
        }
        void SelectionChanged(){
            var a=Selection;resolve.Enabled=remove.Enabled=a!=null;
            bool exists=a!=null && File.Exists(a.File);
            main.Enabled=exists && a.Kind=="Video";overlay.Enabled=exists && project.Clips.Count>0;
            full.Enabled=overlay.Enabled && (a.Kind=="Video" || a.Kind=="Image");
            overlay.Text=a!=null && a.Kind=="Audio"?"添加到音轨":"添加叠加";
            filePath.Text=a==null?"可将视频、音频、图片或动效文件拖入素材箱。":a.File;
        }
    }
}
