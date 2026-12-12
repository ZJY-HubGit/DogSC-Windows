using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace DogSC
{
    public class EffectsForm : Form
    {
        private readonly EffectsSettings original;
        private EffectsSettings settings;
        private PropertyGrid scene = Grid(), layer = Grid(), move = Grid();
        private ListBox layers = new ListBox(), moves = new ListBox();
        private TextBox caption = new TextBox(), font = new TextBox();
        private NumericUpDown size = new NumericUpDown();
        private CheckBox top = new CheckBox();
        private ComboBox entrance = new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=80};
        int initialSize;

        public EffectsForm(EffectsSettings value) : this(value,false) {}
        internal EffectsForm(EffectsSettings value,bool openSubtitles)
        {
            original = value;
            var serializer = new XmlSerializer(typeof(EffectsSettings));
            using (var copy = new MemoryStream())
            {
                serializer.Serialize(copy, value);
                copy.Position = 0; settings = (EffectsSettings)serializer.Deserialize(copy);
            }
            Text = "画面、素材与字幕"; StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi; Font = MacUi.Font(13);
            ClientSize = new Size(800, 540); MinimumSize = new Size(650, 450);
            var tabs = new TabControl { Dock = DockStyle.Fill,DrawMode=TabDrawMode.OwnerDrawFixed,Padding=new Point(14,6) };
            tabs.DrawItem+=DrawTab;
            var scenePage = new TabPage("画布和光标");
            var sceneBar = Bar();
            Add(sceneBar, "保存场景", delegate { Preset(true); }); Add(sceneBar, "载入场景", delegate { Preset(false); });
            scenePage.Controls.Add(scene); scenePage.Controls.Add(sceneBar); tabs.TabPages.Add(scenePage);
            var layerBar = Bar();
            Add(layerBar, "视频", delegate { Media("Video"); });
            Add(layerBar, "动效", delegate { Media("Motion"); }); Add(layerBar, "图片", delegate { Media("Image"); });
            Add(layerBar, "声音", delegate { Media("Audio"); });
            Add(layerBar, "模糊", delegate { Media("Blur"); });
            Add(layerBar, "聚光", delegate { Media("Spot"); });
            Add(layerBar, "上移", delegate { LayerOrder(-1); }); Add(layerBar, "下移", delegate { LayerOrder(1); });
            Add(layerBar, "删除", delegate { if (layers.SelectedIndex >= 0) { settings.Layers.RemoveAt(layers.SelectedIndex); LoadLists(); } });
            tabs.TabPages.Add(ListPage("叠加轨道", layers, layer, layerBar));
            var moveBar = Bar();
            Add(moveBar, "添加缩放", delegate { settings.Moves.Add(new EffectMove()); LoadLists(); moves.SelectedIndex = moves.Items.Count - 1; });
            Add(moveBar, "删除", delegate { if (moves.SelectedIndex >= 0) { settings.Moves.RemoveAt(moves.SelectedIndex); LoadLists(); } });
            tabs.TabPages.Add(ListPage("手动运镜", moves, move, moveBar));
            tabs.TabPages.Add(SceneMotion.Page(()=>settings));
            var subPage = new TabPage("字幕");
            var subBar = Bar();
            Add(subBar, "导入 SRT", delegate { Captions(true); }); Add(subBar, "导出 SRT", delegate { Captions(false); });
            Add(subBar, "插入字幕", delegate { double at = EffectsRender.LastSubtitleEnd(caption.Text); caption.AppendText((caption.Text.Trim().Length == 0 ? "" : "\r\n\r\n") + (EffectsRender.SubtitleCount(caption.Text) + 1) + "\r\n" + EffectsRender.SrtTime(at) + " --> " + EffectsRender.SrtTime(at + 2) + "\r\n字幕文字"); });
            subBar.Controls.Add(new Label {Text="字体", AutoSize=true, Margin=new Padding(8,9,1,0)});
            font.Width = 125; subBar.Controls.Add(font); size.Minimum=8; size.Maximum=72; size.Width=50; subBar.Controls.Add(size);
            top.Text="顶部"; top.AutoSize=true; subBar.Controls.Add(top);
            foreach(var name in CaptionAppearance.ModeLabels)entrance.Items.Add(PortLocale.T(name));subBar.Controls.Add(entrance);
            caption.Dock = DockStyle.Fill; caption.Multiline = true; caption.ScrollBars = ScrollBars.Both;
            caption.AcceptsReturn = true; caption.WordWrap = false;
            subPage.Controls.Add(caption); subPage.Controls.Add(subBar); tabs.TabPages.Add(subPage);
            if(openSubtitles)tabs.SelectedTab=subPage;
            var buttons = Bar(); buttons.Dock = DockStyle.Bottom; buttons.FlowDirection = FlowDirection.RightToLeft;
            var ok = Add(buttons, "应用", Apply); AcceptButton = ok;
            var cancel = Add(buttons, "取消", delegate { DialogResult=DialogResult.Cancel; }); CancelButton = cancel;
            Controls.Add(tabs); Controls.Add(buttons);
            layers.SelectedIndexChanged += delegate { layer.SelectedObject = layers.SelectedItem; };
            moves.SelectedIndexChanged += delegate { move.SelectedObject = moves.SelectedItem; };
            layer.PropertyValueChanged += delegate { if (layers.SelectedIndex >= 0) layers.Items[layers.SelectedIndex] = layer.SelectedObject; };
            move.PropertyValueChanged += delegate { if (moves.SelectedIndex >= 0) moves.Items[moves.SelectedIndex] = move.SelectedObject; };
            Skin(this);
            ok.BackColor=MacUi.Ink;ok.ForeColor=MacUi.Panel;
            LoadAll();
        }

        static void DrawTab(object sender,DrawItemEventArgs e)
        {
            var tabs=(TabControl)sender;if(e.Index<0 || e.Index>=tabs.TabCount)return;
            bool selected=e.Index==tabs.SelectedIndex;
            using(var b=new SolidBrush(MacUi.Panel))e.Graphics.FillRectangle(b,e.Bounds);
            var r=e.Bounds;r.Inflate(-2,-2);e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            EffectsArtwork.Fill(e.Graphics,selected?MacUi.Ink:MacUi.Inset,r,Math.Min(12,r.Height/2));
            TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,MacUi.Font(12,selected),r,selected?MacUi.Panel:MacUi.Quiet,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis);
        }
        static void Skin(Control c)
        {
            c.BackColor=MacUi.Panel;c.ForeColor=MacUi.Ink;
            if(c is Label || c is Button || c is CheckBox || c is TabPage || c is Form)c.Text=PortLocale.T(c.Text);
            var grid=c as PropertyGrid;
            if(grid!=null){
                grid.ViewBackColor=MacUi.Panel;grid.ViewForeColor=MacUi.Ink;grid.LineColor=MacUi.Inset;grid.CategoryForeColor=MacUi.Quiet;
                grid.HelpBackColor=MacUi.Inset;grid.HelpForeColor=MacUi.Ink;return;
            }
            var button=c as Button;
            if(button!=null){button.FlatStyle=FlatStyle.Flat;button.FlatAppearance.BorderSize=0;button.BackColor=MacUi.Inset;return;}
            if(c is TextBox || c is ListBox || c is NumericUpDown){c.BackColor=MacUi.Inset;return;}
            foreach(Control child in c.Controls)Skin(child);
        }

        static FlowLayoutPanel Bar() { return new FlowLayoutPanel { Dock=DockStyle.Top, AutoSize=true, Padding=new Padding(4) }; }
        static PropertyGrid Grid() { return new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false }; }
        static Button Add(Control container, string name, Action click)
        {
            var b = MacUi.DialogButton(name);
            b.Click += delegate { click(); }; container.Controls.Add(b); return b;
        }
        static TabPage ListPage(string name, ListBox list, PropertyGrid grid, FlowLayoutPanel bar)
        {
            var page = new TabPage(name);
            var split = new SplitContainer { Dock=DockStyle.Fill, Width=740, SplitterDistance=260 };
            list.Dock=DockStyle.Fill; list.HorizontalScrollbar = true;
            split.Panel1.Controls.Add(list); split.Panel2.Controls.Add(grid);
            page.Controls.Add(split); page.Controls.Add(bar); return page;
        }
        void LoadLists()
        {
            layers.Items.Clear(); moves.Items.Clear();
            foreach (var l in settings.Layers) layers.Items.Add(l);
            foreach (var m in settings.Moves) moves.Items.Add(m);
            layers.SelectedIndex = layers.Items.Count - 1; moves.SelectedIndex = moves.Items.Count - 1;
        }
        void LoadAll()
        {
            scene.SelectedObject=settings;var st=CaptionAppearance.Read(settings);font.Text=st.Family;initialSize=(int)Math.Max(8,Math.Min(72,Math.Round(st.FontScale*288)));size.Value=initialSize;
            top.Checked=settings.SubtitleTop;entrance.SelectedIndex=Math.Max(0,Array.IndexOf(CaptionAppearance.Modes,st.Entrance));
            caption.Text=settings.SubtitleText;
            if (String.IsNullOrWhiteSpace(caption.Text) && File.Exists(settings.SubtitleFile)) caption.Text=File.ReadAllText(settings.SubtitleFile);
            LoadLists();
        }
        void Media(string type)
        {
            var l = new EffectLayer { Type=type };
            if (type == "Blur" || type == "Spot") { l.X = 50; l.Y = 50; l.Duration = 3; }
            else using (var d = new OpenFileDialog {Title="选择素材", CheckFileExists=true})
            {
                if (type=="Motion") d.Filter="DogSC Motion / Rive (*.dmhtml, *.html, *.riv)|*.dmhtml;*.html;*.htm;*.riv";
                if (d.ShowDialog(this)!=DialogResult.OK) return;
                l.File=d.FileName;
                if(type=="Motion")
                {
                    try {l.Fill=true; l.Duration=MotionBrowser.Duration(l.File); l.Parameters=MotionBrowser.Defaults(l.File);}
                    catch(Exception e){MessageBox.Show(this,e.Message,Text);return;}
                }
            }
            settings.Layers.Add(l); LoadLists();
        }
        void LayerOrder(int delta)
        {
            int index=layers.SelectedIndex, next=index+delta;
            if (index<0 || next<0 || next>=settings.Layers.Count) return;
            var l=settings.Layers[index]; settings.Layers.RemoveAt(index); settings.Layers.Insert(next,l);
            LoadLists(); layers.SelectedIndex=next;
        }
        void StoreCaptions()
        {
            settings.SubtitleText=caption.Text; settings.SubtitleFile="";
            string mode=CaptionAppearance.Modes[Math.Max(0,entrance.SelectedIndex)];var previous=CaptionAppearance.Read(settings);
            if(settings.SubtitleStyle!=null||mode!="none"&&mode!="fade"){
                var st=CaptionAppearance.Edit(settings);if(font.Text!=previous.Family)st.FontFamily=font.Text;
                if((int)size.Value!=initialSize)st.FontScale=(double)size.Value/288;st.Entrance=mode;
            }
            settings.SubtitleFont=font.Text; settings.SubtitleSize=(int)size.Value;
            settings.SubtitleTop=top.Checked; settings.SubtitleFade=mode=="fade";
        }
        void Apply()
        {
            try
            {
                StoreCaptions(); EffectsRender.Validate(settings);
                foreach (var property in typeof(EffectsSettings).GetProperties()) property.SetValue(original,property.GetValue(settings,null),null);
                DialogResult=DialogResult.OK;
            }
            catch (Exception ex) { MessageBox.Show(this,ex.Message,Text); }
        }
        void Preset(bool save)
        {
            using (FileDialog d = save ? (FileDialog)new SaveFileDialog() : new OpenFileDialog())
            {
                d.Filter = "DogSC 场景 (*.dogscene)|*.dogscene";
                if (d.ShowDialog(this)!=DialogResult.OK) return;
                try
                {
                    var s = new XmlSerializer(typeof(EffectsSettings));
                    if (save) { StoreCaptions(); using(var stream=File.Create(d.FileName)) s.Serialize(stream, settings); }
                    else { using(var stream=File.OpenRead(d.FileName)) settings=(EffectsSettings)s.Deserialize(stream); LoadAll(); }
                }
                catch (Exception ex) { MessageBox.Show(this,ex.Message,Text); }
            }
        }
        void Captions(bool import)
        {
            using (FileDialog d = import ? (FileDialog)new OpenFileDialog() : new SaveFileDialog())
            {
                d.Filter="SubRip (*.srt)|*.srt";
                if (d.ShowDialog(this)!=DialogResult.OK) return;
                try
                {
                    if (import) caption.Text=File.ReadAllText(d.FileName).Replace("\r\n","\n").Replace("\n","\r\n");
                    else { EffectsRender.ValidateCaptions(caption.Text); File.WriteAllText(d.FileName,caption.Text,new UTF8Encoding(true)); }
                }
                catch(Exception ex) { MessageBox.Show(this, ex.Message, Text); }
            }
        }
    }
}



