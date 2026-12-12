using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace DogSC
{
    public sealed class AppleCaptureForm : Form
    {
        public string RecordingPath {get;private set;}
        public sealed class Phone
        {
            public string Id {get;set;}public string Name {get;set;}public string Status {get;set;}public string OS {get;set;}
            public override string ToString(){return (String.IsNullOrWhiteSpace(Name)?"iPhone / iPad":Name)+(String.IsNullOrWhiteSpace(OS)?"":"  ·  "+OS);}
        }
        readonly ComboBox devices=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};
        readonly ComboBox rate=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=90};
        readonly CheckBox audio=new CheckBox {Text="录制设备声音",AutoSize=true,Checked=true,Margin=new Padding(10,6,0,0)};
        readonly Button refresh=MacUi.DialogButton("刷新"),driver=MacUi.DialogButton("打开 USB 驱动管理器"),
            start=MacUi.DialogButton("开始录制"),stop=MacUi.DialogButton("停止并保存");
        readonly Label status=new Label{Text="",Dock=DockStyle.Fill,AutoEllipsis=true};
        Process running;bool busy,stopSent;
        static string Folder {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ios-runtime");}}
        static string Quote(string text){if(text.Contains("\""))throw new ArgumentException("文件路径无效。");return "\""+text+"\"";}
        static ProcessStartInfo Helper(string args)
        {
            string exe=Path.Combine(Folder,"DogSC.AppleBridge.exe");
            if(!File.Exists(exe))throw new FileNotFoundException("缺少 iPhone / iPad 录制组件，请保留完整的 DogSC 文件夹。");
            return new ProcessStartInfo(exe,args) {WorkingDirectory=Folder,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        }
        public AppleCaptureForm()
        {
            Text="通过 USB 录制 iPhone / iPad";Font=new Font("Microsoft YaHei UI",9.5f);StartPosition=FormStartPosition.CenterParent;
            AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(540,238);MinimumSize=new Size(450,270);
            var layout=new TableLayoutPanel{ColumnCount=2,RowCount=5,Padding=new Padding(14),Dock=DockStyle.Fill};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var explain=new Label{Text="用数据线连接设备，解锁后在设备上点“信任”。首次使用需要 Apple Devices（或 Apple Mobile Device Support）和该设备的 USB 捕获驱动。",AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(0,0,0,10)};
            layout.Controls.Add(explain,0,0);layout.SetColumnSpan(explain,2);
            layout.Controls.Add(devices,0,1);layout.Controls.Add(refresh,1,1);
            var options=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true};rate.Items.AddRange(new object[]{"30 FPS","60 FPS"});rate.SelectedIndex=0;
            options.Controls.Add(rate);options.Controls.Add(audio);layout.Controls.Add(options,0,2);layout.SetColumnSpan(options,2);
            layout.Controls.Add(status,0,3);layout.SetColumnSpan(status,2);
            var bar=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};
            bar.Controls.Add(stop);bar.Controls.Add(start);bar.Controls.Add(driver);layout.Controls.Add(bar,0,4);layout.SetColumnSpan(bar,2);
            Controls.Add(layout);start.Enabled=stop.Enabled=false;
            Shown+=async delegate{await RefreshDevices();};
            refresh.Click+=async delegate{await RefreshDevices();};
            start.Click+=async delegate{await Record();};
            stop.Click+=delegate{StopRecording();};
            driver.Click+=delegate
            {
                try
                {
                    string exe=Path.Combine(Folder,"iPhoneMirror.Driver.exe");
                    if(!File.Exists(exe))throw new FileNotFoundException("找不到 USB 驱动管理器。");
                    Process.Start(new ProcessStartInfo(exe){UseShellExecute=true,WorkingDirectory=Folder});
                }
                catch(Exception e){MessageBox.Show(this,e.Message,Text);}
            };
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(running!=null){e.Cancel=true;StopRecording();}};
        }
        void SetBusy(bool value)
        {
            busy=value;devices.Enabled=rate.Enabled=audio.Enabled=refresh.Enabled=driver.Enabled=!busy;
            start.Enabled=!busy && devices.SelectedItem!=null;stop.Enabled=running!=null && !stopSent;
        }
        async Task RefreshDevices()
        {
            if(busy)return;SetBusy(true);status.Text="正在查找 USB 设备…";
            try
            {
                var list=await Task.Run(delegate
                {
                    using(var p=Process.Start(Helper("list")))
                    {
                        var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
                        if(!p.WaitForExit(18000)){p.Kill();p.WaitForExit();throw new TimeoutException("设备查询超时。");}
                        if(p.ExitCode!=0)throw new IOException(stderr.Result.Trim());
                        return new JavaScriptSerializer().Deserialize<List<Phone>>(stdout.Result);
                    }
                });
                if(IsDisposed)return;devices.Items.Clear();foreach(var phone in list)devices.Items.Add(phone);
                if(list.Count>0){devices.SelectedIndex=0;status.Text=list[0].Status;}
                else status.Text="未找到已连接的 iPhone 或 iPad。请检查数据线、信任状态和驱动，然后刷新。";
            }
            catch(Exception e){if(!IsDisposed)status.Text=e.GetBaseException().Message;}
            finally{if(!IsDisposed)SetBusy(false);}
        }
        void StopRecording()
        {
            if(running==null || stopSent)return;stopSent=true;stop.Enabled=false;status.Text="正在停止并保存…";
            try{running.StandardInput.WriteLine("stop");running.StandardInput.Flush();}catch(IOException){}catch(InvalidOperationException){}
        }
        async Task Record()
        {
            var phone=devices.SelectedItem as Phone;if(phone==null||busy)return;
            using(var save=new SaveFileDialog{Title="保存设备录像",Filter="MP4 视频 (*.mp4)|*.mp4",AddExtension=true,DefaultExt="mp4",FileName="DogSC-iPhone-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".mp4"})
            {
                if(save.ShowDialog(this)!=DialogResult.OK)return;
                string output=save.FileName;stopSent=false;SetBusy(true);
                try
                {
                    var p=new Process{StartInfo=Helper("record "+Quote(phone.Id)+" "+(rate.SelectedIndex==1?"60":"30")+" "+(audio.Checked?"audio":"silent")+" "+Quote(output))};
                    using(p)
                    {
                        p.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e)
                        {
                            if(e.Data==null || IsDisposed || !IsHandleCreated)return;
                            try{BeginInvoke((Action)delegate{if(!IsDisposed && running==p && !stopSent)status.Text=e.Data;});}catch(InvalidOperationException){}
                        };
                        p.Start();running=p;SetBusy(true);
                        p.BeginOutputReadLine();var errors=p.StandardError.ReadToEndAsync();
                        await Task.Run((Action)p.WaitForExit);string error=(await errors).Trim();
                        running=null;
                        if(p.ExitCode!=0)throw new IOException(String.IsNullOrWhiteSpace(error)?"设备录制失败。":error);
                        if(error.Length>0)MessageBox.Show(this,error,Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
                        RecordingPath=output;DialogResult=DialogResult.OK;
                    }
                }
                catch(Exception ex){status.Text=ex.GetBaseException().Message;MessageBox.Show(this,status.Text,Text);}
                finally{running=null;if(!IsDisposed)SetBusy(false);}
            }
        }
    }
}
