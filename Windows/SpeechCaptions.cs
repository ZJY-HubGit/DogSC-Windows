using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Speech.Recognition;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DogSC
{
    public static class SpeechCaptions
    {
        public static void Edit(IWin32Window owner, EditorProject project) {
            project.Validate(true);
            using(var f=new SpeechCaptionDialog(project)) f.ShowDialog(owner);
        }

        internal static string Stamp(TimeSpan time) {
            long ms=Math.Max(0,(long)Math.Round(time.TotalMilliseconds));
            return String.Format(CultureInfo.InvariantCulture,"{0:00}:{1:00}:{2:00},{3:000}",ms/3600000,ms/60000%60,ms/1000%60,ms%1000);
        }

        internal static string Recognize(RecognizerInfo recognizer,string wave,TimeSpan duration,Action<string> progress,CancellationToken cancellation) {
            using(var engine=new SpeechRecognitionEngine(recognizer))
            using(var completed=new ManualResetEvent(false)) {
                var srt=new StringBuilder(); int index=0; Exception error=null;
                engine.LoadGrammar(new DictationGrammar()); engine.SetInputToWaveFile(wave);
                engine.EndSilenceTimeout=TimeSpan.FromMilliseconds(650);
                engine.SpeechRecognized+=delegate(object s,SpeechRecognizedEventArgs e){
                    var result=e.Result;
                    if(result.Audio==null || String.IsNullOrWhiteSpace(result.Text))return;
                    var from=result.Audio.AudioPosition;
                    var until=from+result.Audio.Duration;
                    if(until>duration)until=duration;
                    if(until<=from)return;
                    lock(srt)srt.AppendLine((++index).ToString(CultureInfo.InvariantCulture))
                        .AppendLine(Stamp(from)+" --> "+Stamp(until)).AppendLine(result.Text.Trim()).AppendLine();
                };
                engine.RecognizeCompleted+=delegate(object s,RecognizeCompletedEventArgs e){error=e.Error;completed.Set();};
                cancellation.ThrowIfCancellationRequested();
                engine.RecognizeAsync(RecognizeMode.Multiple);
                using(cancellation.Register(engine.RecognizeAsyncCancel)) {
                    while(!completed.WaitOne(250)){
                        var at=engine.AudioPosition;
                        progress("正在识别 "+Stamp(at)+" / "+Stamp(duration));
                    }
                }
                cancellation.ThrowIfCancellationRequested();
                if(error!=null)throw new InvalidOperationException(error.Message,error);
                lock(srt)return srt.ToString().TrimEnd();
            }
        }
    }

    internal sealed class SpeechCaptionDialog : Form
    {
        sealed class Language {
            internal RecognizerInfo SystemEngine;
            internal string Code,Name;
            public override string ToString(){return Name;}
        }
        readonly EditorProject project;
        readonly ComboBox languages=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};
        readonly TextBox caption=new TextBox{Dock=DockStyle.Fill,Multiline=true,ScrollBars=ScrollBars.Both,AcceptsReturn=true,WordWrap=false};
        readonly Label status=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        readonly Button generate=MacUi.DialogButton("识别时间线"),apply=MacUi.DialogButton("应用字幕"),cancel=MacUi.DialogButton("关闭");
        CancellationTokenSource cancellation;
        internal SpeechCaptionDialog(EditorProject project){
            this.project=project;apply.Enabled=false;SuspendLayout();AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
            Text="从时间线语音生成字幕";StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(575,415);MinimumSize=new Size(440,330);
            Font=new Font("Microsoft YaHei UI",9.5f);AutoScaleMode=AutoScaleMode.Dpi;
            var panel=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),RowCount=4,ColumnCount=2};
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute,38));panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute,35));panel.RowStyles.Add(new RowStyle(SizeType.Absolute,46));Controls.Add(panel);
            panel.Controls.Add(new Label{Text="本机识别语言",AutoSize=true,Anchor=AnchorStyles.Left},0,0);panel.Controls.Add(languages,1,0);
            panel.Controls.Add(caption,0,1);panel.SetColumnSpan(caption,2);panel.Controls.Add(status,0,2);panel.SetColumnSpan(status,2);
            var actions=new FlowLayoutPanel{Dock=DockStyle.Fill};actions.Controls.AddRange(new Control[]{generate,apply,cancel});panel.Controls.Add(actions,0,3);panel.SetColumnSpan(actions,2);
            status.Text="生成后可在此校对文字和时间，再应用至时间线。";
            try{
                if(WhisperCaptions.Available){
                    foreach(var item in new[]{new[]{"auto","自动检测"},new[]{"zh","中文"},new[]{"en","英语"},new[]{"ja","日语"}})
                        languages.Items.Add(new Language{Code=item[0],Name="Whisper · "+item[1]});
                }
                try{
                    foreach(var item in SpeechRecognitionEngine.InstalledRecognizers())
                        languages.Items.Add(new Language{SystemEngine=item,Code=item.Culture.Name,Name="Windows · "+item.Description});
                }catch(PlatformNotSupportedException){}
                if(languages.Items.Count>0){
                    var preferred=languages.Items.Cast<Language>().FirstOrDefault(r=>r.Code=="auto") ??
                        languages.Items.Cast<Language>().FirstOrDefault(r=>r.Code==CultureInfo.CurrentUICulture.Name);
                    languages.SelectedItem=preferred??languages.Items[0];
                }else {generate.Enabled=false;status.Text="未检测到识别引擎，请检查 Whisper 文件或 Windows 语言包。";}
            }catch(Exception e){if(languages.Items.Count==0)generate.Enabled=false;else languages.SelectedIndex=0;status.Text=e.Message;}
            generate.Click+=async delegate{await Generate();};
            apply.Click+=delegate{project.Effects.SubtitleText=caption.Text;project.Effects.SubtitleFile="";DialogResult=DialogResult.OK;};
            cancel.Click+=delegate{if(cancellation!=null)cancellation.Cancel();else Close();};
            FormClosing+=delegate(object s,FormClosingEventArgs e){if(cancellation!=null){e.Cancel=true;cancellation.Cancel();}};
            ResumeLayout(true);
        }
        async Task Generate(){
            var recognizer=languages.SelectedItem as Language;if(cancellation!=null || recognizer==null)return;
            var tokenSource=new CancellationTokenSource();cancellation=tokenSource;
            generate.Enabled=languages.Enabled=apply.Enabled=false;caption.ReadOnly=true;cancel.Text="取消识别";
            string temp=Path.Combine(Path.GetTempPath(),"dogsc-speech-"+Guid.NewGuid().ToString("N"));
            var progress=new Progress<string>(s=>{if(!IsDisposed && cancellation==tokenSource)status.Text=s;});
            Action<string> report=((IProgress<string>)progress).Report;
            try {
                string text=await Task.Run(delegate{
                    Directory.CreateDirectory(temp);
                    string audio=Path.Combine(temp,"timeline.m4a"), wave=Path.Combine(temp,"speech.wav");
                    EditorRender.Export(project,audio,msg=>{tokenSource.Token.ThrowIfCancellationRequested();report(msg);});
                    tokenSource.Token.ThrowIfCancellationRequested();report("正在准备语音识别音频…");
                    using(var p=System.Diagnostics.Process.Start(CaptureTools.Tool("ffmpeg","-v error -nostdin -i "+EditorRender.Quote(audio)+
                        " -vn -ac 1 -ar 16000 -c:a pcm_s16le "+EditorRender.Quote(wave)))) {
                        var errors=p.StandardError.ReadToEndAsync();
                        while(!p.WaitForExit(150)){if(tokenSource.IsCancellationRequested){p.Kill();p.WaitForExit();tokenSource.Token.ThrowIfCancellationRequested();}}
                        if(p.ExitCode!=0)throw new IOException(errors.Result);
                    }
                    return recognizer.SystemEngine==null ? WhisperCaptions.Transcribe(wave,recognizer.Code,report,tokenSource.Token) :
                        SpeechCaptions.Recognize(recognizer.SystemEngine,wave,TimeSpan.FromSeconds(project.Duration),report,tokenSource.Token);
                });
                if(text.Length>0){caption.Text=text;apply.Enabled=true;status.Text="识别完成，请校对字幕。";}
                else status.Text="未识别到语音。请检查音轨和识别语言。";
            }catch(OperationCanceledException){status.Text="识别已取消。";}
            catch(Exception e){status.Text="识别未完成";MessageBox.Show(this,e.GetBaseException().Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Information);}
            finally{
                foreach(string name in new[]{"timeline.m4a","speech.wav"})try{File.Delete(Path.Combine(temp,name));}catch(IOException){}catch(UnauthorizedAccessException){}
                try{if(Directory.Exists(temp))Directory.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
                cancellation=null;tokenSource.Dispose();cancel.Text="关闭";generate.Enabled=languages.Enabled=true;apply.Enabled=caption.TextLength>0;caption.ReadOnly=false;
            }
        }
    }
}

