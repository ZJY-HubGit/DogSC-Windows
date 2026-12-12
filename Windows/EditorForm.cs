using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using WPF = System.Windows.Controls;

namespace DogSC
{
    public partial class EditorForm : Form
    {
        const string MediaFilter = "视频文件|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v;*.mts;*.ts;*.wmv|所有文件|*.*";
        EditorProject project;
        readonly List<string> undo = new List<string>(), redo = new List<string>();
        string savedState;
        readonly EditorTimeline timeline = new EditorTimeline();

        readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(10, 3, 0, 0), AutoEllipsis = true };
        readonly WPF.MediaElement media = new WPF.MediaElement { LoadedBehavior = WPF.MediaState.Manual, UnloadedBehavior = WPF.MediaState.Manual };
        readonly EditorPreview livePreview;
        bool compose=true;
        double canvasRatio=16/9.0;
        readonly Timer clock = new Timer { Interval = 33 };
        double selectedStart;

        bool playing, ready;
        string openedFile;
        double position;
        int selected;
        readonly List<string> previews = new List<string>();
        readonly Dictionary<string,string> proxyFiles = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        System.Threading.CancellationTokenSource proxyJob;
        readonly LiveProjectBridge bridge;
        public EditorForm(string path) : this(Initial(path)) {}
        static EditorProject Initial(string path)
        {
            if (!String.IsNullOrEmpty(path) && String.Equals(Path.GetExtension(path), ".dogscwin", StringComparison.OrdinalIgnoreCase))
                return EditorProject.Load(path);
            var result = new EditorProject{Fps=PortPreferences.FrameRate,Height=PortPreferences.DefaultHeight};
            result.Effects.SubtitleStyle=new CaptionAppearance();
            result.Effects.PatternId="obsidianGrid";result.Effects.Padding=9.26;result.Effects.Radius=24;result.Effects.Shadow=true;
            if (!String.IsNullOrEmpty(path)) Import(result, path, 0);
            EffectsPresetMenu.ApplyDefault(result);
            return result;
        }
        static void Import(EditorProject target, string path, double offset)
        {
            path = Path.GetFullPath(path);
            var info = EditorRender.Probe(path);
            var clip = new EditorClip { File = path, End = info.Duration };
            target.Clips.Add(clip);
            target.RememberAsset(path,"Video");
            string camera = Path.ChangeExtension(path, ".camera.mp4");
            if (File.Exists(camera)) target.Attach(clip,new EffectLayer { Type = "Video", IsCamera=true, File = camera, Start = offset,
                Duration = Math.Min(info.Duration,EditorRender.Probe(camera).Duration), Volume = 0 },offset);
            string marks = Path.ChangeExtension(path, ".markers.txt");
            if (File.Exists(marks)) foreach (string marker in File.ReadAllLines(marks)) {
                double t;
                if (Double.TryParse(marker, NumberStyles.Float, CultureInfo.InvariantCulture, out t) && t >= 0 && t <= info.Duration) {target.Markers.Add(t + offset);clip.SourceMarkers.Add(t);}
            }
        }

        public EditorForm(EditorProject data)
        {
            SuspendLayout(); AutoScaleMode=AutoScaleMode.Dpi; AutoScaleDimensions=new SizeF(96,96);
            project = data ?? new EditorProject();
            savedState = project.Location == null && project.Clips.Count > 0 ? "" : project.Serialize();
            Font = MacUi.Font(12);
            Size = new Size(1376,834); MinimumSize = new Size(840,600); StartPosition = FormStartPosition.CenterScreen;
            var menu = new MenuStrip();
            var file = new ToolStripMenuItem("文件");
            Item(file, "显示素材侧栏", Keys.Control | Keys.L, delegate{OpenSidebar("assets");});
            Item(file, "管理项目素材…", Keys.None, AssetBin);
            Item(file, "导入视频…", Keys.Control | Keys.I, Add);
            Item(file, "保存项目", Keys.Control | Keys.S, delegate { Save(false); });
            Item(file, "项目另存为…", Keys.Control | Keys.Shift | Keys.S, delegate { Save(true); });
            Item(file, "导出视频或音频…", Keys.Control | Keys.E, delegate { Render(false); });
            var edit = new ToolStripMenuItem("剪辑");
            Func<bool> hasClip=()=>Current!=null;
            TrackItem(edit,"撤销","undo",Keys.Control|Keys.Z,()=>History(undo,redo),()=>undo.Count>0);
            TrackItem(edit,"重做","redo",Keys.Control|Keys.Y,()=>History(redo,undo),()=>redo.Count>0);
            TrackItem(edit,"从播放头分割","scissors",Keys.Control|Keys.B,Split,CanSplit,true);
            TrackItem(edit,"调整片段…","sliders",Keys.Control|Keys.T,Trim,hasClip);
            TrackItem(edit,"复制片段","duplicate",Keys.Control|Keys.D,Duplicate,hasClip);
            TrackItem(edit,"删除片段","trash",Keys.Delete,Remove,hasClip);
            TrackItem(edit,"恢复完整片段","refresh",Keys.None,Restore,hasClip);
            TrackItem(edit,"分离／重新关联声音","link",Keys.None,Detach,hasClip);
            TrackItem(edit,"添加时间标记","bookmark",Keys.Control|Keys.M,AddMark,hasClip,true);
            TrackItem(edit,"查看时间标记…","list",Keys.None,Marks,()=>project.Markers.Count>0);
            var wave=TrackItem(edit,"时间线显示波形","waveform",Keys.None,null,null,true);
            wave.CheckOnClick=true;wave.Checked=timeline.Waveform;
            wave.CheckedChanged+=delegate{timeline.SetWaveform(wave.Checked);if(waveChip!=null){waveChip.Tinted=wave.Checked;waveChip.Invalidate();}};
            var snap=TrackItem(edit,"吸附到片段边界和标记","magnet",Keys.None,null);
            snap.CheckOnClick=true;
            snap.CheckedChanged+=delegate{timeline.Snap=snap.Checked;if(snapChip!=null){snapChip.Tinted=snap.Checked;snapChip.Invalidate();}};
            var effects = new ToolStripMenuItem("画面与声音");
            Item(effects, "画面、叠加、音乐与字幕…", Keys.None, EditEffects);
            var live=new ToolStripMenuItem("实时预览画布、素材与字幕"){CheckOnClick=true,Checked=true};
            live.CheckedChanged+=delegate{compose=live.Checked;RefreshTimeline(position);};effects.DropDownItems.Add(live);
            Item(effects, "复制播放头的效果", Keys.Control | Keys.C, CopyEffect);
            Item(effects, "粘贴效果到播放头", Keys.Control | Keys.V, delegate {PasteEffect(false);});
            Item(effects, "粘贴效果属性", Keys.Control | Keys.Shift | Keys.V, delegate {PasteEffect(true);});
            Item(effects, "画幅、分辨率与帧率…", Keys.None, Settings);
            Item(effects, "循环预览当前片段", Keys.Control | Keys.Space, ClipPreview);
            Item(effects, "渲染完整合成预览", Keys.None, delegate { Render(true); });
            effects.DropDownOpening+=delegate {effects.DropDownItems[effects.DropDownItems.Count-1].Text="渲染完整合成预览（"+Stamp(project.Duration)+"）";};
            var ai = new ToolStripMenuItem("AI 助手");
            Item(ai, "编辑当前项目…", Keys.Control | Keys.K, Assistant);
            Item(ai, "从时间线语音生成字幕…", Keys.None, AutoCaptions);
            menu.Items.AddRange(new ToolStripItem[] { file, edit, effects, ai });
            livePreview = new EditorPreview(media);
            BuildWorkspace(menu,edit,wave,snap,live);
            livePreview.FrameReady+=delegate{if(!IsDisposed && !Disposing){lastPicture=DateTime.MinValue;livePreview.At(Current,position,playing,canvasRatio);UpdateShellClock();}};
            livePreview.LayerError+=delegate(string message){if(!IsDisposed && !Disposing)status.Text="素材预览："+message;};
            timeline.Seek += delegate(double t) { SeekTo(t,false); };
            timeline.SplitRequested+=delegate(double t){Safe(delegate{SeekTo(t,false);Split();});};
            media.MediaOpened += delegate { ready = true; ApplyPlayback();livePreview.At(Current,position,playing,canvasRatio); };
            media.MediaEnded += delegate { Next(); };
            media.MediaFailed += delegate { StartProxy(); };
            clock.Tick += delegate {
                var clip = Current; if (!playing || !ready || clip == null) return;
                double t = media.Position.TotalSeconds;
                if (t >= clip.End - 0.012) { Next(); return; }
                position = Math.Max(selectedStart,selectedStart + (t - clip.Start)/clip.Speed);
                UpdateTime();
            };
            AllowDrop = true;
            DragEnter += delegate(object o,DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += delegate(object o,DragEventArgs e) { Safe(delegate { AddPaths((string[])e.Data.GetData(DataFormats.FileDrop)); }); };
            FormClosing += delegate(object o,FormClosingEventArgs e) {
                if (project.Serialize() != savedState) {
                    var result = MessageBox.Show(this,"保存对项目的修改？","DogSC",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
                    if (result == DialogResult.Cancel || (result == DialogResult.Yes && !Save(false))) e.Cancel = true;
                }
            };
            bridge = new LiveProjectBridge(this,()=>project.Location,McpCall);
            FormClosed += delegate { if(proxyJob!=null)proxyJob.Cancel();bridge.Dispose(); clock.Stop(); clock.Dispose();livePreview.StopStill();livePreview.ClearLayers();livePreview.DisposeLayerCache(); media.Close(); foreach (string f in previews) try { File.Delete(f); } catch (IOException) {} };
            Shown += delegate { OpenAtDesktopSize();RefreshTimeline(0);bridge.Update(); };
            ResumeLayout(true);
        }

        EditorClip Current { get { return selected >= 0 && selected < project.Clips.Count ? project.Clips[selected] : null; } }
        double StartOf(int index) { return project.Clips.Take(index).Sum(c => c.Duration); }
        double SourceTime() { return Math.Min(Current.End, Math.Max(Current.Start,Current.Start + (position - selectedStart)*Current.Speed)); }
        double PlaybackDuration {get{return timeline.Duration;}}
        static string Stamp(double s) { return TimeSpan.FromSeconds(Math.Max(0,s)).ToString(s >= 3600 ? @"h\:mm\:ss\.ff" : @"mm\:ss\.ff", CultureInfo.InvariantCulture); }
        void Safe(Action action) { try { action(); } catch(Exception e) { MessageBox.Show(this,e.Message,"DogSC",MessageBoxButtons.OK,MessageBoxIcon.Error); } }
        void Item(ToolStripMenuItem parent,string label,Keys keys,Action action) { parent.DropDownItems.Add(new ToolStripMenuItem(label,null,delegate { Safe(action); }) { ShortcutKeys = keys }); }
        Button Button(string name,Action action) { var b=MacUi.DialogButton(name);b.Click += delegate { Safe(action); }; return b; }
        void Push(string before) {
            if (before == project.Serialize()) return;
            undo.Add(before); if (undo.Count > 60) undo.RemoveAt(0); redo.Clear();
        }
        void History(List<string> from,List<string> to) {
            if (from.Count == 0) return;
            string path = project.Location, hash = project.LoadedHash; to.Add(project.Serialize()); project = EditorProject.Deserialize(from[from.Count - 1]); from.RemoveAt(from.Count - 1);
            project.Location = path; project.LoadedHash = hash; RefreshTimeline(position);
        }
        void RefreshTimeline(double t) {
            playing=false;clock.Stop();media.Pause();
            canvasRatio=project.CanvasAspect;
            if(canvasRatio<=0 && project.Clips.Count>0){
                var first=project.Clips[0];
                try {var info=EditorRender.Probe(first.File);canvasRatio=info.Width*(1-(first.CropLeft+first.CropRight)/100)/(info.Height*(1-(first.CropTop+first.CropBottom)/100));}
                catch(Exception){canvasRatio=16/9.0;}
            }
            livePreview.Reset(project,compose);
            timeline.SetProject(project);
            if (project.Clips.Count == 0) { media.Close(); openedFile = null; ready = false; }
            SeekTo(t,false);
            Text = (project.Serialize() != savedState ? "* " : "") + (project.Location == null ? "未命名项目" : Path.GetFileNameWithoutExtension(project.Location)) + " · DogSC 剪辑";
            UpdateShellProject();
            status.Text = (compose?"实时预览":"主轨预览")+"    ·    " + project.Clips.Count + " 个片段    ·    " + project.Effects.Layers.Count + " 个叠加层    ·    " + project.Fps + " FPS";
        }
        void SeekTo(double t,bool run) {
            if (Double.IsNaN(t)) t = 0;
            position=Math.Min(Math.Max(0,t),PlaybackDuration);
            selected=Math.Max(0,Math.Min(timeline.ClipAt(position+.0000001),project.Clips.Count-1));
            selectedStart=timeline.ClipStart(selected);
            var c = Current;
            playing = run && c != null; UpdateTime();
            if (c == null) return;
            livePreview.SeekFrame(c.File,Math.Max(c.Start,Math.Min(c.End-1.0/project.Fps,SourceTime())),playing);

            if (openedFile != c.File) {
                if(proxyJob!=null){proxyJob.Cancel();proxyJob=null;}ready = false;clock.Stop();media.Close(); openedFile = c.File;
                if (!File.Exists(c.File)) { status.Text = "找不到素材，可右键重新定位：" + c.File; return; }
                string proxy;
                media.Source = new Uri(Path.GetFullPath(proxyFiles.TryGetValue(c.File,out proxy)?proxy:c.File)); media.Play(); media.Pause();
            } else ApplyPlayback();
        }
        async void StartProxy() {
            ready=false;
            string file=openedFile;
            if (String.IsNullOrEmpty(file) || !File.Exists(file) || proxyJob!=null || IsDisposed || Disposing) return;
            if(proxyFiles.ContainsKey(file)){Stop();status.Text="系统播放器无法打开预览，可使用「生成合成预览」。";return;}
            var job=new System.Threading.CancellationTokenSource();proxyJob=job;
            string output=Path.Combine(Path.GetTempPath(),"dogsc-play-"+Guid.NewGuid().ToString("N")+".mp4");
            status.Text="正在生成兼容系统播放器的预览："+Path.GetFileName(file);
            try {
                await Task.Run(delegate {EditorRender.CreatePlaybackProxy(file,output,job.Token.ThrowIfCancellationRequested);});
                job.Token.ThrowIfCancellationRequested();if(IsDisposed || Disposing || openedFile!=file)return;
                proxyFiles[file]=output;previews.Add(output);
                media.Source=new Uri(output);media.Play();media.Pause();status.Text="主轨预览："+Path.GetFileName(file);
            }catch(OperationCanceledException) {}
            catch(Exception ex){if(!IsDisposed && !Disposing){Stop();status.Text="预览生成失败："+ex.GetBaseException().Message;}}
            finally {if(proxyJob==job)proxyJob=null;job.Dispose();if(!proxyFiles.ContainsValue(output))try{File.Delete(output);}catch(IOException){}}
        }
        void ApplyPlayback() {
            var c = Current; if (!ready || c == null) return;
            media.Position = TimeSpan.FromSeconds(SourceTime()); media.SpeedRatio = c.Speed; media.Volume = Math.Min(1,c.Volume);
            if (playing) media.Play(); else media.Pause();
            clock.Enabled=playing;
        }
        void UpdateTime() { UpdateShellClock();timeline.SetPosition(position);livePreview.At(Current,position,playing,canvasRatio); }
        void Stop() { playing = false;clock.Stop();media.Pause();UpdateShellClock();livePreview.At(Current,position,false,canvasRatio);
            if(Current!=null)livePreview.SeekFrame(Current.File,Math.Max(Current.Start,Math.Min(Current.End-1.0/project.Fps,SourceTime())),false); }
        void TogglePlay() { if (playing) Stop(); else SeekTo(position >= project.Duration - 0.015 ? 0 : position,true); }
        void Next() { if (!playing) return; if (selected + 1 >= project.Clips.Count) { Stop(); position = project.Duration; UpdateTime(); } else SeekTo(StartOf(selected+1),true); }
        void Add() { using (var d = new OpenFileDialog { Filter = MediaFilter, Multiselect = true }) if (d.ShowDialog(this) == DialogResult.OK) AddPaths(d.FileNames); }
        void AddPaths(string[] paths) {
            if (paths == null || paths.Length == 0) return;
            string before = project.Serialize(); EditorProject edited = EditorProject.Deserialize(before);
            edited.CaptureTimelineLinks(); foreach(string file in paths) Import(edited,file,edited.Duration); edited.RebuildTimelineLinks();
            edited.Location = project.Location; edited.LoadedHash = project.LoadedHash; double t = project.Duration; project = edited; Push(before); RefreshTimeline(t);
        }
        void Duplicate() { if (Current == null) return; string before = project.Serialize(); project.CaptureTimelineLinks(); var copy = Current.Copy(); if (copy.DetachedAudioId != null) copy.Volume = copy.LinkedVolume; copy.DetachedAudioId = null; project.Clips.Insert(selected+1,copy); project.RebuildTimelineLinks(); Push(before); RefreshTimeline(StartOf(selected+1)); }
        void Remove() { if (Current == null) return; string before = project.Serialize(); double t = StartOf(selected); project.CaptureTimelineLinks(); project.Clips.RemoveAt(selected); project.RebuildTimelineLinks(); Push(before); RefreshTimeline(t); }
        void MoveClip(int delta) {
            int target = selected + delta; if (Current == null || target < 0 || target >= project.Clips.Count) return;
            var clip = Current; string before = project.Serialize(); project.CaptureTimelineLinks(); project.Clips.RemoveAt(selected); project.Clips.Insert(target,clip); project.RebuildTimelineLinks(); Push(before); RefreshTimeline(StartOf(target));
        }
        bool CanSplit(){
            var c=Current;if(c==null)return false;
            double cut=SourceTime();return Math.Min(cut-c.Start,c.End-cut)>=c.Speed/project.Fps*.5;
        }
        void Split() {
            var c = Current; if (c == null) return; double cut = SourceTime();
            if (!CanSplit()) { status.Text = "将播放头移到片段中间再分割。"; return; }
            string before = project.Serialize(); project.CaptureTimelineLinks(); var right = c.Copy(); c.End = cut; right.Start = cut;
            project.Clips.Insert(selected+1,right); project.RebuildTimelineLinks(); Push(before); RefreshTimeline(StartOf(selected+1));
        }
        void Restore() { if (Current == null) return; double end = EditorRender.Probe(Current.File).Duration; string before = project.Serialize(); project.CaptureTimelineLinks(); Current.Start = 0; Current.End = end; Current.Speed = 1; Current.CropBottom = Current.CropLeft = Current.CropRight = Current.CropTop = 0; project.RebuildTimelineLinks(); Push(before); RefreshTimeline(StartOf(selected)); }
        void Trim() {
            if (Current == null) return; Stop(); var c = Current; var before = project.Serialize();
            var draft=c.Copy();
            using (var d = new EditorClipDialog(draft,EditorRender.Probe(c.File).Duration)) if (d.ShowDialog(this) == DialogResult.OK) {
                project.CaptureTimelineLinks(); c.Start=draft.Start;c.End=draft.End;c.Speed=draft.Speed;c.Volume=draft.Volume;
                c.CropLeft=draft.CropLeft;c.CropTop=draft.CropTop;c.CropRight=draft.CropRight;c.CropBottom=draft.CropBottom;
                project.RebuildTimelineLinks(); Push(before); RefreshTimeline(StartOf(selected));
            }
        }
        void Relink() {
            if (Current == null) return; using (var d = new OpenFileDialog { Filter = MediaFilter }) if (d.ShowDialog(this) == DialogResult.OK) {
                string before = project.Serialize(), old = Current.File; double length = EditorRender.Probe(d.FileName).Duration;
                foreach(var c in project.Clips.Where(c => c.File == old)) if (c.End > length+.12) throw new InvalidOperationException("替换素材短于现有剪辑的出点。");
                foreach(var c in project.Clips.Where(c => c.File == old)) c.File = d.FileName;
                foreach(var l in project.Effects.Layers.Where(l => l.File == old)) l.File = d.FileName;
                Push(before); RefreshTimeline(position);
            }
        }
        void Detach() {
            if (Current == null) return; var c = Current; string before = project.Serialize();
            if (String.IsNullOrEmpty(c.DetachedAudioId)) {
                if (!EditorRender.Probe(c.File).HasAudio) {status.Text="此素材没有音轨。";return;}
                var l = new EffectLayer { Type = "Audio", File = c.File, Start = StartOf(selected), SourceStart = c.Start, Duration = c.Duration, Rate = c.Speed, Volume = c.Volume };
                c.LinkedVolume = c.Volume; c.Volume = 0; c.DetachedAudioId = l.Id; project.Effects.Layers.Add(l);
            } else {
                string linked = c.DetachedAudioId;
                project.Effects.Layers.RemoveAll(l => l.Id == linked);
                foreach (var fragment in project.Clips.Where(v=>v.DetachedAudioId==linked)) { fragment.DetachedAudioId = null; fragment.Volume = fragment.LinkedVolume; }
            }
            Push(before); RefreshTimeline(position);
        }
        void AddMark() { if(Current==null)return;string before = project.Serialize(); project.CaptureTimelineLinks();Current.SourceMarkers.Add(SourceTime());project.RebuildTimelineLinks(); Push(before); RefreshTimeline(position); }
        void Marks() {
            if (project.Markers.Count == 0) { status.Text = "尚无时间标记。可在播放头位置按 Ctrl+M 添加。"; return; }
            using (var f = new Form { Text="时间标记",Size=new Size(300,340),StartPosition=FormStartPosition.CenterParent }) {
                var list = new ListBox {Dock=DockStyle.Fill}; var marks = project.Markers.OrderBy(m => m).ToArray();
                list.Items.AddRange(marks.Select(Stamp).ToArray()); list.DoubleClick += delegate {if (list.SelectedIndex>=0) {SeekTo(marks[list.SelectedIndex],false); f.Close();}};
                var jump = Button("跳转",delegate {if(list.SelectedIndex>=0){SeekTo(marks[list.SelectedIndex],false); f.Close();}}); jump.Dock=DockStyle.Bottom;
                f.Controls.Add(list); f.Controls.Add(jump); f.ShowDialog(this);
            }
        }
        void Settings() { string before = project.Serialize(); using (var d = new EditorOutputDialog(project)) if (d.ShowDialog(this) == DialogResult.OK) {Push(before); RefreshTimeline(position);} }
        void EditEffects(){OpenEffects(false);}
        void OpenEffects(bool captions) { Stop(); string before = project.Serialize(); var copy = EditorProject.Deserialize(before); using(var d = new EffectsForm(copy.Effects,captions)) if(d.ShowDialog(this)==DialogResult.OK){ project.Effects=copy.Effects; foreach (var l in copy.Effects.Layers.Where(l=>!String.IsNullOrWhiteSpace(l.File)))project.RememberAsset(l.File,l.Type); Push(before); RefreshTimeline(position); } }
        void Assistant(){OpenSidebar("ai");assistantPanel.FocusComposer();}
        bool TryApplyAssistant(string expected,EditorProject proposed){
            if(proposed==null || project.Serialize()!=expected)return false;
            proposed.Validate(false);string after=proposed.Serialize();if(after==expected)return false;
            proposed.Location=project.Location;proposed.LoadedHash=project.LoadedHash;
            project=proposed;Push(expected);RefreshTimeline(position);return true;
        }
        bool TryUndoAssistant(string expectedAfter,string expectedBefore){
            if(undo.Count==0 || undo[undo.Count-1]!=expectedBefore || project.Serialize()!=expectedAfter)return false;
            History(undo,redo);return true;
        }
        void ChangeSidebarAssets(Action<EditorProject> change){
            Safe(delegate{
                Stop();string before=project.Serialize();var copy=EditorProject.Deserialize(before);
                copy.Location=project.Location;copy.LoadedHash=project.LoadedHash;
                change(copy);copy.Validate(false);if(before==copy.Serialize())return;
                project=copy;Push(before);RefreshTimeline(position);
            });
        }
        void AutoCaptions() { Stop(); string before = project.Serialize(); SpeechCaptions.Edit(this,project); Push(before); RefreshTimeline(position); }
        bool Save(bool saveAs) {
            try {
                string target = project.Location;
                if (saveAs || String.IsNullOrEmpty(target)) using (var d = new SaveFileDialog { Filter="DogSC Windows 项目|*.dogscwin",DefaultExt="dogscwin",FileName=String.IsNullOrEmpty(target)?"录屏剪辑.dogscwin":Path.GetFileName(target) }) {
                    if(d.ShowDialog(this)!=DialogResult.OK) return false; target=d.FileName;
                }
                project.Save(target); savedState=project.Serialize();assistantPanel.ProjectSaved(); RefreshTimeline(position); bridge.Update(); return true;
            } catch(Exception e) { MessageBox.Show(this,e.Message,"保存失败",MessageBoxButtons.OK,MessageBoxIcon.Error); return false; }
        }
        internal Func<object> McpCall(string name,Dictionary<string,object> args) {
            string before=project.Serialize(),path=project.Location;
            return delegate{
                var copy=EditorProject.Deserialize(before);copy.Location=path;
                object value=ProjectMcp.Call(copy,name,args);
                if(!ProjectMcp.ReadOnly(name))Invoke((Action)delegate{
                    if(IsDisposed||project.Location!=path||project.Serialize()!=before)throw new IOException("编辑期间工程已更改，请读取最新时间线后再应用。");
                    Stop();copy.LoadedHash=project.LoadedHash;project=copy;Push(before);RefreshTimeline(position);
                });
                return value;
            };
        }
        void Render(bool preview) {
            if(!preview && MacExportJob.Reopen(this))return;
            project.Validate(true); Stop();
            string target;
            var copy = EditorProject.Deserialize(project.Serialize()); copy.Location=project.Location;
            if (preview) { target = Path.Combine(Path.GetTempPath(),"DogSC-preview-" + Guid.NewGuid().ToString("N") + ".mp4"); copy.Height = Math.Min(720,EditorRender.Probe(Current.File).Height) >= 720 ? 720 : 0;copy.VideoCodec="h264";copy.Fps=30;copy.Quality="compact"; }
            else {
                string before=project.Serialize();target=MacExport.Choose(this,project);
                Push(before);RefreshTimeline(position);if(String.IsNullOrEmpty(target))return;
                copy=EditorProject.Deserialize(project.Serialize());copy.Location=project.Location;
                MacExportJob.Start(this,copy,target,message=>status.Text=message);
                return;
            }
            using (var d=new EditorExportDialog(copy,target)) if (d.ShowDialog(this)==DialogResult.OK) {
                if(preview) { previews.Add(target); using(var f=new EditorMovie(target)) f.ShowDialog(this); }
                else status.Text = "已导出：" + target;
            }
        }
        void ClipPreview() {
            if(Current==null)return; Stop();string file;
            if(!proxyFiles.TryGetValue(Current.File,out file))file=Current.File;
            using(var view=new EditorMovie(file,Current.Start,Current.End,Current.Speed))view.ShowDialog(this);
        }
    }
}
