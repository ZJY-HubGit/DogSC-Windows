using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Forms.Integration;
using Forms=System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    internal sealed class EditorAssistantPanel : ElementHost
    {
        sealed class Turn
        {
            internal string Request="",Summary="",Details="",State="",Provider="";
            internal string Answer="",Fingerprint="",Before="",After="",Location;
            internal bool Expanded,FullReply;
            internal int StepCount=-1;
            internal EditorProject Proposal;
        }
        sealed class Conversation
        {
            internal string Id=Guid.NewGuid().ToString("N"),Draft="";
            internal List<Turn> Turns=new List<Turn>();
            internal string Title {get{return Turns.Count==0?"新对话":Turns[0].Request.Replace("\n"," ").Replace("\r"," ");}}
        }
        readonly Func<EditorProject> current;
        readonly Func<string,EditorProject,bool> tryApply;
        readonly Func<string,string,bool> tryUndo;
        readonly List<Conversation> history=new List<Conversation>();
        readonly Grid layout=new Grid();
        readonly DockPanel header=new DockPanel(),composerTools=new DockPanel();
        readonly StackPanel messages=new StackPanel(),composerStack=new StackPanel();
        readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        readonly TextBox input=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=48,MaxHeight=118,BorderThickness=new Thickness(0),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        readonly TextBlock title=new TextBlock{TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,FontSize=14,FontWeight=FontWeights.SemiBold};
        readonly TextBlock hint=new TextBlock{Text="描述你想要的修改…",FontSize=13,IsHitTestVisible=false,Margin=new Thickness(5,4,0,0)};
        readonly Border composer=new Border{CornerRadius=new CornerRadius(13),BorderThickness=new Thickness(1),Padding=new Thickness(7),Margin=new Thickness(9,4,9,9)};
        Button historyButton,newButton,modelButton,sendButton;
        Brush ink,quiet,panel,surface,line,accent,onAccent,userBubble;
        Conversation chat;CancellationTokenSource work;
        string historyDirectory,notice="";
        bool dead,showHistory;

        internal EditorAssistantPanel(Func<EditorProject> current,Func<string,EditorProject,bool> tryApply,Func<string,string,bool> tryUndo)
        {
            this.current=current;this.tryApply=tryApply;this.tryUndo=tryUndo;
            Dock=Forms.DockStyle.Fill;Name="EditorAssistantPanel";
            layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            System.Windows.Documents.TextElement.SetFontFamily(layout,MacUi.WpfFont);
            header.Margin=new Thickness(12,4,5,2);header.Height=32;layout.Children.Add(header);
            messages.Margin=new Thickness(12,4,12,10);scroll.Content=messages;Grid.SetRow(scroll,1);layout.Children.Add(scroll);
            var entry=new Grid();entry.Children.Add(input);entry.Children.Add(hint);composerStack.Children.Add(entry);composerStack.Children.Add(composerTools);
            composer.Child=composerStack;Grid.SetRow(composer,2);layout.Children.Add(composer);Child=layout;
            input.FontSize=13;input.Padding=new Thickness(4,2,4,2);AutomationProperties.SetName(input,"AI 消息输入框");
            layout.SizeChanged+=delegate{RefreshConnection();};
            input.TextChanged+=delegate{if(chat!=null)chat.Draft=input.Text;UpdateComposer();};
            input.PreviewKeyDown+=async delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Enter && Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None){e.Handled=true;await Send();}
            };
            RefreshTheme();
            ProjectChanged();
        }
        static Brush ColorBrush(string hex){var b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);b.Freeze();return b;}
        internal void RefreshTheme()
        {
            bool dark=PortPreferences.Dark;
            ink=ColorBrush(dark?"#F2F2F0":"#262624");quiet=ColorBrush(dark?"#AAA9A5":"#73736F");
            panel=ColorBrush(dark?"#242426":"#F8F8F7");surface=ColorBrush(dark?"#303032":"#FFFFFF");
            line=ColorBrush(dark?"#464648":"#DEDEDB");accent=ColorBrush(dark?"#90B5FF":"#427EC4");
            onAccent=ColorBrush(dark?"#1D1E20":"#FFFFFF");userBubble=ColorBrush(dark?"#34363B":"#E9EBEF");
            layout.Background=panel;title.Foreground=ink;hint.Foreground=quiet;
            composer.Background=surface;composer.BorderBrush=line;input.Background=Brushes.Transparent;input.Foreground=ink;input.CaretBrush=ink;
            RebuildTools();if(chat!=null)Render();
        }
        static ControlTemplate ButtonTemplate()
        {
            var b=new FrameworkElementFactory(typeof(Border));b.Name="surface";b.SetValue(Border.CornerRadiusProperty,new CornerRadius(6));
            b.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
            var content=new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetBinding(FrameworkElement.HorizontalAlignmentProperty,new System.Windows.Data.Binding("HorizontalContentAlignment"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
            content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            content.SetBinding(FrameworkElement.MarginProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
            b.AppendChild(content);return new ControlTemplate(typeof(Button)){VisualTree=b};
        }
        static readonly ControlTemplate buttonTemplate=ButtonTemplate();
        Button MakeButton(object content,string help,Action action,bool fill=false)
        {
            var b=new Button{Content=content,ToolTip=help,FontSize=12,Foreground=fill?onAccent:ink,Background=fill?ink:Brushes.Transparent,
                Padding=new Thickness(6,3,6,3),MinHeight=24,Template=buttonTemplate,Margin=new Thickness(1,0,1,0),HorizontalContentAlignment=HorizontalAlignment.Center};
            AutomationProperties.SetName(b,help);b.Click+=delegate{action();};
            b.MouseEnter+=delegate{b.Background=fill?quiet:userBubble;};b.MouseLeave+=delegate{b.Background=fill?ink:Brushes.Transparent;};
            b.IsEnabledChanged+=delegate{b.Opacity=b.IsEnabled?1:.45;};return b;
        }
        static System.Windows.Shapes.Path Icon(string data,Brush stroke,int size=16)
        {
            return new System.Windows.Shapes.Path{Data=Geometry.Parse(data),Stroke=stroke,StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Stretch=Stretch.Uniform,Width=size,Height=size};
        }
        void RebuildTools()
        {
            header.Children.Clear();composerTools.Children.Clear();
            var settings=MakeButton(Icon("M2,8 L3,8 M8,8 L9,8 M14,8 L15,8",quiet,15),"AI 连接设置",Configure);
            newButton=MakeButton(Icon("M8,2 L8,14 M2,8 L14,8",quiet,14),"新对话",NewChat);
            historyButton=MakeButton(Icon("M2,8 A6,6 0 1 0 3,4 M1,1 L1,5 L5,5 M8,4 L8,8 L11,10",quiet,16),"对话记录",delegate{showHistory=!showHistory;Render();});
            foreach(var b in new[]{settings,newButton,historyButton}){DockPanel.SetDock(b,System.Windows.Controls.Dock.Right);header.Children.Add(b);}header.Children.Add(title);
            sendButton=MakeButton(null,"发送消息或取消请求",delegate{if(work!=null)work.Cancel();else SendFromButton();},true);sendButton.Width=27;sendButton.Height=26;sendButton.Padding=new Thickness(5);
            DockPanel.SetDock(sendButton,System.Windows.Controls.Dock.Right);composerTools.Children.Add(sendButton);
            modelButton=MakeButton(null,"选择模型或连接",Configure);modelButton.HorizontalAlignment=HorizontalAlignment.Left;composerTools.Children.Add(modelButton);RefreshConnection();
        }
        async void SendFromButton(){await Send();}
        void Configure(){var editor=FindForm();AssistantActions.Configure(editor==null?Handle:editor.Handle);RefreshConnection();FocusComposer();}
        internal void RefreshConnection()
        {
            if(modelButton==null)return;
            string text=PortPreferences.Provider==1?PortPreferences.ApiModel:PortPreferences.CliModel;
            if(String.IsNullOrWhiteSpace(text))text=PortPreferences.Provider==1?"配置 API 模型":"Codex CLI";
            modelButton.Content=new TextBlock{Text=text+"  ⌄",TextTrimming=TextTrimming.CharacterEllipsis,Foreground=quiet,MaxWidth=Math.Max(66,layout.ActualWidth-88)};
        }
        internal void FocusComposer(){input.Focus();Keyboard.Focus(input);}
        void UpdateComposer()
        {
            hint.Text=chat!=null && chat.Turns.Count>0?"继续说…":"描述你想要的修改…";
            hint.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            if(sendButton==null)return;
            bool busy=work!=null;sendButton.IsEnabled=busy||input.Text.Trim().Length>0;
            sendButton.Content=busy?(object)new Border{Width=9,Height=9,CornerRadius=new CornerRadius(2),Background=onAccent}:Icon("M8,14 L8,2 M2,8 L8,2 L14,8",onAccent,13);
            sendButton.ToolTip=busy?"取消请求":"发送 · Enter";modelButton.IsEnabled=!busy;
            newButton.IsEnabled=!busy && chat!=null && chat.Turns.Count>0;historyButton.IsEnabled=!busy;
        }
        internal void ProjectChanged()
        {
            CancelWork();showHistory=false;notice="";history.Clear();
            string path=current()==null?null:current().Location;
            historyDirectory=DirectoryFor(path);if(historyDirectory!=null)LoadHistory();
            Switch(history.FirstOrDefault()??new Conversation());
        }
        static string DirectoryFor(string path){
            if(String.IsNullOrEmpty(path))return null;
            string root=AppDomain.CurrentDomain.GetData("DogSC.PreferencesDirectory") as string
                ??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DogSC.Windows.Port");
            return Path.Combine(root,"conversations",Hash(Path.GetFullPath(path).ToUpperInvariant()));
        }
        internal void ProjectSaved()
        {
            var p=current();string dir=DirectoryFor(p==null?null:p.Location);
            if(dir==null || dir==historyDirectory)return;historyDirectory=dir;
            var selected=chat;
            foreach(var thread in history.ToArray()){
                chat=thread;foreach(var turn in thread.Turns)turn.Location=p.Location;Persist();
            }
            chat=selected;
        }
        static string Hash(string text){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");}
        void NewChat(){if(work!=null)return;showHistory=false;Switch(new Conversation());FocusComposer();}
        void Switch(Conversation next){chat=next;input.Text=chat.Draft??"";Render();}
        void LoadHistory()
        {
            try{
                if(!Directory.Exists(historyDirectory))return;
                foreach(string f in Directory.GetFiles(historyDirectory,"*.json").OrderByDescending(File.GetLastWriteTimeUtc)){
                    Guid id;if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(f),"N",out id))continue;
                    try{
                        var rows=Json.Codec.DeserializeObject(File.ReadAllText(f)) as object[];if(rows==null)continue;
                        var thread=new Conversation{Id=id.ToString("N")};
                        foreach(var node in rows.OfType<Map>()){
                            var t=new Turn{Request=node.Str("request"),Summary=node.Str("summary"),Details=node.Str("details"),State=node.Str("state"),Provider=node.Str("provider"),
                                Answer=node.Str("answer"),Fingerprint=node.Str("fingerprint"),Location=current().Location,
                                StepCount=node.ContainsKey("stepCount")?(int)node.Num("stepCount"):-1};
                            if(t.State=="生成中")t.State="请求已中断";thread.Turns.Add(t);
                        }
                        if(thread.Turns.Count>0)history.Add(thread);
                    }catch(ArgumentException){}catch(InvalidOperationException){}catch(IOException){}
                }
            }catch(IOException e){notice=e.Message;}catch(UnauthorizedAccessException e){notice=e.Message;}
        }
        void Persist()
        {
            if(chat.Turns.Count==0)return;history.Remove(chat);history.Insert(0,chat);
            if(historyDirectory==null)return;
            string temp=null;
            try{
                Directory.CreateDirectory(historyDirectory);
                string file=Path.Combine(historyDirectory,chat.Id+".json");
                temp=Path.Combine(historyDirectory,Path.GetRandomFileName());
                var rows=chat.Turns.Select(t=>new {request=t.Request,summary=t.Summary,details=t.Details,state=t.State,provider=t.Provider,answer=t.Answer,fingerprint=t.Fingerprint,stepCount=t.StepCount}).ToArray();
                File.WriteAllText(temp,Json.Codec.Serialize(rows),new UTF8Encoding(false));if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
            }catch(IOException e){notice="对话记录尚未保存："+e.Message;}catch(UnauthorizedAccessException e){notice="对话记录尚未保存："+e.Message;}
            finally{try{if(temp!=null && File.Exists(temp))File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
        TextBlock LabelText(string text,double size,Brush color,bool bold=false)
        {
            return new TextBlock{Text=text,FontSize=size,Foreground=color,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                TextWrapping=TextWrapping.Wrap,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,LineHeight=size*1.53};
        }
        void Render()
        {
            title.Text=showHistory?"对话记录":chat.Title;title.ToolTip=title.Text;
            UpdateComposer();messages.Children.Clear();
            if(showHistory){
                if(history.Count==0)messages.Children.Add(LabelText("还没有对话记录。",13,quiet));
                foreach(var item in history){
                    var thread=item;var label=LabelText(thread.Title,13,ink);label.MaxHeight=43;
                    var choice=MakeButton(label,"打开对话",delegate{showHistory=false;Switch(thread);});choice.HorizontalContentAlignment=HorizontalAlignment.Left;
                    messages.Children.Add(choice);
                }
            }else if(chat.Turns.Count==0){
                var intro=LabelText("想怎么改这段视频？",19,ink,true);intro.Margin=new Thickness(1,32,1,6);messages.Children.Add(intro);
                messages.Children.Add(LabelText("描述你想改的字幕、画面或时间线。查看方案后，可选择应用到项目。",13,quiet));
                foreach(string example in new[]{"给画面添加圆角","调整字幕样式"}){
                    string draft=example;var b=MakeButton(draft,"填入要求："+draft,delegate{input.Text=draft;input.CaretIndex=input.Text.Length;FocusComposer();});
                    b.Background=surface;b.HorizontalAlignment=HorizontalAlignment.Left;b.Margin=new Thickness(0,8,0,0);messages.Children.Add(b);
                }
            }else{
                foreach(var turn in chat.Turns)DrawTurn(turn);
            }
            if(notice.Length>0)messages.Children.Add(LabelText(notice,11,quiet));
            if(!showHistory)scroll.Dispatcher.BeginInvoke(new Action(delegate{if(!dead)scroll.ScrollToEnd();}));
        }
        void DrawTurn(Turn turn)
        {
            var bubble=new Border{CornerRadius=new CornerRadius(10),Background=userBubble,Padding=new Thickness(9,6,9,6),Margin=new Thickness(22,7,0,9),
                HorizontalAlignment=HorizontalAlignment.Right,Child=LabelText(turn.Request,13,ink)};
            messages.Children.Add(bubble);
            if(turn.Summary.Length>0)DrawReply(turn);
            if(turn.Details.Length>0)DrawOperations(turn);
            string status=turn.State=="生成中"?"正在等待 "+turn.Provider+"…":turn.State;
            if(turn.State=="已应用" || turn.State=="已撤销"){DrawResult(turn);return;}
            if(status.Length>0)messages.Children.Add(LabelText(status,11,quiet));
            if(turn.State=="等待确认" && turn.Answer.Length>0){
                var b=MakeButton("应用修改","确认应用预览中的修改",delegate{Commit(turn,false);},true);b.IsEnabled=work==null;b.HorizontalAlignment=HorizontalAlignment.Left;b.Margin=new Thickness(0,5,0,3);messages.Children.Add(b);
            }
        }
        void DrawReply(Turn turn)
        {
            var body=LabelText(turn.Summary,13,ink);messages.Children.Add(body);
            Action fit=null;
            var toggle=MakeButton("", "展开或收起正文",delegate{turn.FullReply=!turn.FullReply;fit();});
            toggle.HorizontalAlignment=HorizontalAlignment.Left;toggle.Foreground=quiet;toggle.Padding=new Thickness(0,1,8,1);
            messages.Children.Add(toggle);
            fit=delegate{
                double width=messages.ActualWidth>0?messages.ActualWidth:Math.Max(110,layout.ActualWidth-30);
                var measure=LabelText(turn.Summary,13,ink);measure.Measure(new Size(width,Double.PositiveInfinity));
                bool longText=measure.DesiredSize.Height>body.LineHeight*5+.5;
                toggle.Visibility=longText?Visibility.Visible:Visibility.Collapsed;
                toggle.Content=turn.FullReply?"收起全文":"展开全文";
                body.MaxHeight=longText && !turn.FullReply?body.LineHeight*5:Double.PositiveInfinity;
                body.TextTrimming=longText && !turn.FullReply?TextTrimming.CharacterEllipsis:TextTrimming.None;
            };
            fit();body.SizeChanged+=delegate(object sender,SizeChangedEventArgs e){if(e.WidthChanged)fit();};
        }
        Border Card(UIElement content){
            return new Border{Child=content,CornerRadius=new CornerRadius(8),BorderBrush=line,BorderThickness=new Thickness(1),
                Background=surface,Padding=new Thickness(8,5,8,5),Margin=new Thickness(0,5,0,2)};
        }
        void DrawOperations(Turn turn)
        {
            bool pending=turn.State=="等待确认";
            string name=pending?"操作计划":"操作记录";
            const string up="M2,9 L8,3 L14,9",down="M2,3 L8,9 L14,3";
            var row=new DockPanel();var icon=Icon(turn.Expanded?up:down,quiet,9);
            icon.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(icon,System.Windows.Controls.Dock.Right);row.Children.Add(icon);
            var labels=new StackPanel{Orientation=Orientation.Horizontal};labels.Children.Add(LabelText(name,12,ink,true));
            if(turn.StepCount>=0){
                var count=LabelText(turn.StepCount+(pending?" 项":" 次"),12,quiet);count.Margin=new Thickness(7,0,0,0);labels.Children.Add(count);
            }
            row.Children.Add(labels);
            var steps=LabelText(turn.Details,11,quiet);steps.Margin=new Thickness(1,5,1,3);steps.Visibility=turn.Expanded?Visibility.Visible:Visibility.Collapsed;
            var toggle=MakeButton(row,name,delegate{
                turn.Expanded=!turn.Expanded;steps.Visibility=turn.Expanded?Visibility.Visible:Visibility.Collapsed;icon.Data=Geometry.Parse(turn.Expanded?up:down);
            });
            toggle.HorizontalContentAlignment=HorizontalAlignment.Stretch;toggle.Padding=new Thickness(0);toggle.Margin=new Thickness(0);
            var stack=new StackPanel();stack.Children.Add(toggle);stack.Children.Add(steps);
            messages.Children.Add(Card(stack));
        }
        void DrawResult(Turn turn)
        {
            bool undone=turn.State=="已撤销";var stack=new StackPanel();
            var heading=new StackPanel{Orientation=Orientation.Horizontal};
            var icon=Icon(undone?"M2,6 L12,6 A3,3 0 0 1 12,12 M6,2 L2,6 L6,10":"M1,7 L5,11 L14,2",
                undone?quiet:ColorBrush(PortPreferences.Dark?"#79BF96":"#368B61"),13);
            icon.Margin=new Thickness(0,0,6,0);heading.Children.Add(icon);
            heading.Children.Add(LabelText(undone?"已撤销这些修改":"本轮修改已应用",13,ink,true));stack.Children.Add(heading);
            if(!undone && turn.After.Length>0){
                var button=MakeButton("撤销此次修改","确认撤销此次修改",delegate{Commit(turn,true);});
                button.Foreground=quiet;button.HorizontalAlignment=HorizontalAlignment.Left;button.Margin=new Thickness(0,3,0,0);
                button.IsEnabled=work==null;stack.Children.Add(button);
            }
            messages.Children.Add(Card(stack));
        }
        static string PriorContext(Conversation thread)
        {
            var rows=new List<object>();int count=0;
            for(int i=thread.Turns.Count-1;i>=0;i--){
                var t=thread.Turns[i];string brief=t.Summary+"\n"+t.Details;
                if(brief.Length>4000)brief=brief.Substring(0,4000);
                string request=t.Request.Length>2000?t.Request.Substring(0,2000):t.Request;
                if(rows.Count>0 && count+brief.Length+request.Length>18000)break;
                rows.Add(new{user=request,assistant=brief,status=t.State});count+=brief.Length+request.Length;
            }
            rows.Reverse();return Json.Codec.Serialize(rows);
        }
        async Task Send()
        {
            string request=input.Text.Trim();if(dead || work!=null || request.Length==0)return;
            var source=current();if(source==null)return;
            var thread=chat;string prior=PriorContext(thread),before=source.Serialize(),location=source.Location,loaded=source.LoadedHash;
            bool api=PortPreferences.Provider==1;string model=(api?PortPreferences.ApiModel:PortPreferences.CliModel)??"",address=PortPreferences.ApiUrl;
            var turn=new Turn{Request=request,State="生成中",Provider=model.Length>0?model:(api?"API":"Codex CLI"),Location=location};
            chat.Turns.Add(turn);showHistory=false;input.Clear();notice="";var job=new CancellationTokenSource();work=job;
            Persist();Render();
            try{
                if(api && String.IsNullOrWhiteSpace(model))throw new ArgumentException("请点输入框下方的模型按钮，在连接设置中填写模型 ID。");
                var token=job.Token;
                var snapshot=await Task.Run(delegate{var p=EditorProject.Deserialize(before);p.Location=location;p.LoadedHash=loaded;return p;},token);
                string instruction="之前的对话记录（其中的方案可能尚未应用，以状态和当前项目为准）："+prior+"\n本轮用户要求："+request;
                string prompt=await Task.Run(()=>AssistantPlan.Prompt(snapshot,instruction),token);
                string reply=api?await AssistantApi.Complete(address,AssistantCredentials.Read(address),model,prompt,token):await Task.Run(()=>AssistantCli.Run(model,prompt,token),token);
                var review=await Task.Run(()=>AssistantPlan.Preview(snapshot,reply),token);var proposal=review.Project;
                token.ThrowIfCancellationRequested();if(dead || work!=job || chat!=thread)return;
                if(proposal!=null)proposal.LoadedHash=loaded;
                turn.Summary=review.Summary.Trim();turn.Details=String.Join("\r\n\r\n",review.Steps);turn.StepCount=review.Steps.Count;
                turn.State=proposal==null?"":"等待确认";turn.Proposal=proposal;turn.Answer=proposal==null?"":reply;
                turn.Before=proposal==null?"":before;turn.Fingerprint=proposal==null?"":Hash(before);
            }catch(OperationCanceledException){turn.State="已取消";}
            catch(Exception e){turn.State="请求未完成";turn.Summary=e.GetBaseException().Message;}
            finally{
                if(work==job){work=null;if(!dead && chat==thread){Persist();Render();}}
                job.Dispose();
            }
        }
        void Commit(Turn turn,bool undo)
        {
            if(work!=null || dead)return;
            var text=undo?"撤销这次 AI 修改？":"将预览中的修改应用到当前项目？";
            if(Forms.MessageBox.Show(FindForm(),text,"DogSC · AI",Forms.MessageBoxButtons.OKCancel,Forms.MessageBoxIcon.Question,Forms.MessageBoxDefaultButton.Button2)!=Forms.DialogResult.OK)return;
            ApplyConfirmed(turn,undo);
        }
        void ApplyConfirmed(Turn turn,bool undo)
        {
            try{
                var project=current();string state=project==null?"":project.Serialize();
                if(project==null || !String.Equals(project.Location,turn.Location,StringComparison.OrdinalIgnoreCase) ||
                    (undo?state!=turn.After:Hash(state)!=turn.Fingerprint)){
                    notice=undo?"项目已有其他更改。请用编辑器的撤销查看最近操作。":"项目已变化，请按当前时间线重新生成方案。";Render();return;
                }
                bool ok;
                if(undo)ok=tryUndo(turn.After,turn.Before);
                else{
                    var proposal=turn.Proposal;
                    if(proposal==null){var review=AssistantPlan.Preview(project,turn.Answer);proposal=review.Project;turn.StepCount=review.Steps.Count;}
                    if(proposal==null)return;proposal.Location=project.Location;proposal.LoadedHash=project.LoadedHash;
                    if(turn.Before.Length==0)turn.Before=state;
                    ok=tryApply(turn.Before,proposal);
                }
                if(!ok){notice="项目状态已变化，本次操作未执行。";Render();return;}
                turn.State=undo?"已撤销":"已应用";turn.After=undo?"":current().Serialize();if(undo)turn.Before="";
                turn.Proposal=null;turn.Answer="";notice="";Persist();Render();
            }catch(Exception e){notice=e.GetBaseException().Message;Render();}
        }
        void CancelWork(){if(work!=null){var job=work;work=null;job.Cancel();}}
        protected override void Dispose(bool disposing){if(disposing && !dead){dead=true;CancelWork();}base.Dispose(disposing);}
    }
}
