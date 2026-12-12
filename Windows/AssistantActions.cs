using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DogSC
{
    internal sealed class AssistantActions : Form
    {
        readonly EditorProject project;
        readonly ComboBox provider=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList};
        readonly TextBox endpoint=new TextBox(),key=new TextBox {UseSystemPasswordChar=true},model=new TextBox();
        readonly ComboBox choices=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=160,Dock=DockStyle.Right,Visible=false,AccessibleName="选择可用模型"};
        readonly TextBox request=new TextBox {Multiline=true,ScrollBars=ScrollBars.Vertical,AcceptsReturn=true};
        readonly TextBox review=new TextBox {Multiline=true,ScrollBars=ScrollBars.Vertical,ReadOnly=true};
        readonly CheckBox remember=new CheckBox {Text="在此电脑记住密钥",AutoSize=true};
        readonly Button generate=Button("生成修改方案"),apply=Button("应用修改"),speech=Button("从声音生成字幕…"),
            check=Button("检查 CLI"),login=Button("登录 Codex"),save=Button("保存连接"),cancel=Button("取消请求");
        readonly TableLayoutPanel grid=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=2,RowCount=10};
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        CancellationTokenSource pending;
        EditorProject proposal;
        string apiDraft,cliDraft;
        int previousProvider=-1;
        bool switching;

        static Button Button(string text){return MacUi.DialogButton(text);}
        static FlowLayoutPanel Strip(params Control[] controls){
            var strip=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
            strip.Controls.AddRange(controls);return strip;
        }
        void AddRow(int index,string title,Control input){
            grid.Controls.Add(new Label{Text=title,AutoSize=true,Anchor=AnchorStyles.Left},0,index);
            input.Dock=DockStyle.Fill;grid.Controls.Add(input,1,index);
        }
        public static bool Edit(IWin32Window owner,EditorProject p){using(var f=new AssistantActions(p))return f.ShowDialog(owner)==DialogResult.OK;}
        sealed class SettingsOwner : IWin32Window {public IntPtr Handle{get;private set;}internal SettingsOwner(IntPtr h){Handle=h;}}
        internal static void Configure(IntPtr handle){
            using(var f=new AssistantActions(null))f.ShowDialog(new SettingsOwner(handle));
        }
        internal static void OpenGuide(){
            string file=Path.Combine(Path.GetDirectoryName(typeof(AssistantActions).Assembly.Location),"AI使用说明.txt");
            if(!File.Exists(file)){MessageBox.Show("未找到 AI使用说明.txt，请从完整的 DogSC 发布包启动。","AI 使用说明");return;}
            Process.Start("notepad.exe",EditorRender.Quote(file));
        }
        AssistantActions(EditorProject p)
        {
            SuspendLayout();
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
            project=p;bool editing=p!=null;
            Text=editing?"DogSC · AI 剪辑助手":"DogSC · AI 连接设置";
            Font=new Font("Microsoft YaHei UI",9.5f);StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(666,editing?572:434);MinimumSize=new Size(550,editing?425:390);
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,90));grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<=4;i++)grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
            grid.RowStyles.Add(new RowStyle(editing?SizeType.Percent:SizeType.Absolute,editing?40:0));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,editing?45:0));grid.RowStyles.Add(new RowStyle(SizeType.Percent,60));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
            Controls.Add(grid);AddRow(0,"连接方式",provider);AddRow(1,"API 地址",endpoint);AddRow(2,"API 密钥",key);
            var modelRow=new TableLayoutPanel{ColumnCount=2,RowCount=1,Margin=Padding.Empty,AutoSize=true};
            modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            model.Dock=DockStyle.Fill;modelRow.Controls.Add(model,0,0);modelRow.Controls.Add(choices,1,0);
            choices.SelectedIndexChanged+=delegate{if(choices.SelectedIndex>0)model.Text=(string)choices.SelectedItem;};
            AddRow(3,"",remember);AddRow(4,"模型 ID",modelRow);AddRow(5,"",Strip(check,login,save));
            if(editing){AddRow(6,"剪辑要求",request);AddRow(7,"",Strip(generate,cancel));}
            AddRow(8,editing?"修改预览":"连接信息",review);
            var help=Button("AI 使用说明");help.Click+=delegate{OpenGuide();};
            var close=Button("关闭");close.Click+=delegate{Close();};
            var bottom=editing?Strip(apply,speech,help):Strip(close,help);grid.Controls.Add(bottom,0,9);grid.SetColumnSpan(bottom,2);
            provider.Items.AddRange(new[]{"本机 Codex CLI","兼容 Chat Completions 的 API"});
            apiDraft=PortPreferences.ApiModel;cliDraft=PortPreferences.CliModel;
            endpoint.Text=PortPreferences.ApiUrl;LoadKey();
            provider.SelectedIndexChanged+=delegate{
                if(previousProvider==0)cliDraft=model.Text;else if(previousProvider==1)apiDraft=model.Text;
                switching=true;model.Text=IsApi?apiDraft:cliDraft;switching=false;previousProvider=provider.SelectedIndex;
                choices.Visible=false;choices.Items.Clear();
                ClearPlan();RefreshControls();
                review.Text=IsApi?"填入服务地址和模型 ID。可点“读取模型”查看这个账号可用的 ID。":"首次使用可先检查 CLI；模型 ID 留空会使用 Codex 自己的模型设置。";
            };
            endpoint.TextChanged+=delegate{LoadKey();choices.Visible=false;choices.Items.Clear();ClearPlan();};
            request.TextChanged+=delegate{ClearPlan();};key.TextChanged+=delegate{ClearPlan();};
            model.TextChanged+=delegate{if(!switching)ClearPlan();};
            provider.SelectedIndex=PortPreferences.Provider;
            generate.Click+=async delegate{await Generate();};check.Click+=async delegate{await CheckConnection();};
            cancel.Click+=delegate{if(pending!=null)pending.Cancel();};
            save.Click+=delegate{try{SaveConnection();review.Text=proposal==null?"已保存连接设置。":review.Text+"\r\n已保存连接设置。";}catch(Exception e){ClearPlan();review.Text=e.Message;}};
            login.Click+=async delegate{
                if(pending!=null)return;
                BeginWork("正在打开 Codex 登录窗口…");
                try{await Task.Run(()=>AssistantCli.Login());if(!IsDisposed)review.Text="请在 Codex 登录窗口完成登录，然后回来生成方案。";}
                catch(Exception e){if(!IsDisposed)review.Text=e.Message;}finally{EndWork();}
            };
            speech.Click+=delegate{
                try{string before=project.Serialize();SpeechCaptions.Edit(this,project);if(project.Serialize()!=before)DialogResult=DialogResult.OK;}
                catch(Exception e){review.Text=e.Message;}
            };
            apply.Click+=delegate{
                if(proposal==null)return;
                project.Clips=proposal.Clips;project.Assets=proposal.Assets;project.Effects=proposal.Effects;project.Markers=proposal.Markers;
                project.LibraryInitialized=proposal.LibraryInitialized;project.Height=proposal.Height;project.Fps=proposal.Fps;
                project.VideoCodec=proposal.VideoCodec;project.Quality=proposal.Quality;project.CanvasAspect=proposal.CanvasAspect;
                DialogResult=DialogResult.OK;
            };
            FormClosing+=delegate{lifetime.Cancel();};
            Shown+=delegate{
                // The native combo box adopts its monitor font once its window handle exists.
                grid.RowStyles[0].SizeType=SizeType.Absolute;
                grid.RowStyles[0].Height=Math.Max(provider.Height,provider.PreferredHeight)+provider.Margin.Vertical;
                grid.PerformLayout();
            };
            ResumeLayout(true);
        }
        bool IsApi{get{return provider.SelectedIndex==1;}}
        void LoadKey(){key.Text=AssistantCredentials.Read(endpoint.Text);remember.Checked=AssistantCredentials.Remembered(endpoint.Text);}
        void ClearPlan(){proposal=null;apply.Enabled=false;review.Clear();}
        void RefreshControls(){
            bool idle=pending==null;
            endpoint.Enabled=key.Enabled=remember.Enabled=idle && IsApi;
            for(int row=1;row<=3;row++){
                grid.GetControlFromPosition(0,row).Visible=IsApi;grid.GetControlFromPosition(1,row).Visible=IsApi;
            }
            login.Visible=!IsApi;check.Text=IsApi?"读取模型":"检查 CLI";
            provider.Enabled=model.Enabled=check.Enabled=save.Enabled=login.Enabled=generate.Enabled=speech.Enabled=request.Enabled=idle;
            choices.Enabled=idle;
            apply.Enabled=idle && proposal!=null;cancel.Visible=!idle;
        }
        void SaveConnection(){
            if(IsApi){
                var url=endpoint.Text.Trim();AssistantCredentials.Set(url,key.Text.Trim(),remember.Checked);
                PortPreferences.ApiUrl=url;PortPreferences.ApiModel=model.Text.Trim();
            }else PortPreferences.CliModel=model.Text.Trim();
            PortPreferences.Provider=provider.SelectedIndex;PortPreferences.Save();
        }
        void BeginWork(string status){ClearPlan();pending=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);RefreshControls();review.Text=status;}
        void EndWork(){if(pending!=null){pending.Dispose();pending=null;}if(!IsDisposed && !Disposing)RefreshControls();}
        async Task CheckConnection(){
            if(pending!=null)return;
            BeginWork(IsApi?"正在读取服务的模型列表…":"正在检查本机 Codex CLI…");var token=pending.Token;
            try{
                if(IsApi){
                    var ids=await AssistantApi.Models(endpoint.Text.Trim(),key.Text.Trim(),token);if(IsDisposed)return;
                    if(ids.Length==1 && String.IsNullOrWhiteSpace(model.Text))model.Text=ids[0];
                    choices.Items.Clear();choices.Items.Add("选模型…");choices.Items.AddRange(ids);
                    choices.SelectedIndex=0;choices.Visible=true;
                    review.Text="从模型框右侧的列表选择一个模型，也可直接填写模型 ID。\r\n"+String.Join("\r\n",ids);
                }else{
                    string status=await Task.Run(()=>AssistantCli.Check(token),token);if(!IsDisposed)review.Text=status;
                }
            }catch(OperationCanceledException){if(!IsDisposed)review.Text="已取消检查。";}
            catch(Exception e){if(!IsDisposed)review.Text=e.Message;}finally{EndWork();}
        }
        async Task Generate()
        {
            if(project==null || pending!=null)return;
            if(String.IsNullOrWhiteSpace(request.Text)){ClearPlan();review.Text="请输入剪辑要求，例如：在第 2 秒分割主轨。";request.Focus();return;}
            bool api=IsApi;string address=endpoint.Text.Trim(),secret=key.Text.Trim(),engine=model.Text.Trim(),instruction=request.Text;
            BeginWork("正在生成修改方案…");var token=pending.Token;
            try{
                if(api && engine.Length==0)throw new ArgumentException("请填写服务提供方的模型 ID，可先点“读取模型”。");
                string saveWarning="";
                try{SaveConnection();}
                catch(UnauthorizedAccessException){saveWarning="本次连接设置无法写入用户目录。\r\n";}
                catch(IOException){saveWarning="本次连接设置无法写入用户目录。\r\n";}
                catch(System.Security.Cryptography.CryptographicException){saveWarning="本次密钥仅在内存中使用。\r\n";}
                string preview="",prompt=await Task.Run(()=>AssistantPlan.Prompt(project,instruction),token);
                string answer=api?await Api(address,secret,engine,prompt,token):await Task.Run(()=>Codex(engine,prompt,token),token);
                var result=await Task.Run(()=>AssistantPlan.Preview(project,answer,out preview),token);
                token.ThrowIfCancellationRequested();if(IsDisposed)return;
                proposal=result;review.Text=saveWarning+preview;
            }catch(OperationCanceledException){if(!IsDisposed)review.Text="已取消生成，可以修改要求后重试。";}
            catch(Exception e){if(!IsDisposed)review.Text=e.Message;}finally{EndWork();}
        }
        static Task<string> Api(string address,string secret,string model,string prompt,CancellationToken ct)
        {
            return AssistantApi.Complete(address,secret,model,prompt,ct);
        }
        static string Codex(string engine,string prompt,CancellationToken ct)
        {
            return AssistantCli.Run(engine,prompt,ct);
        }
    }
}
