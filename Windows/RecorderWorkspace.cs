using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DogSC
{
    internal sealed class RecorderWorkspace : IDisposable
    {
        readonly NotifyIcon tray;
        Form active;
        public RecorderWorkspace(){
            tray=new NotifyIcon{Text="DogSC",Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath),ContextMenuStrip=new ContextMenuStrip(),Visible=true};
            tray.DoubleClick+=delegate{Activate();};tray.ContextMenuStrip.Items.Add("显示 DogSC",null,delegate{Activate();});
            tray.ContextMenuStrip.Items.Add("设置…",null,delegate{if(active!=null&&active.Enabled)PortPreferences.ShowSettings(active);});
            tray.ContextMenuStrip.Items.Add(new ToolStripSeparator());tray.ContextMenuStrip.Items.Add("关闭窗口",null,delegate{if(active!=null&&active.Enabled)active.Close();});
        }
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
        void Activate(){if(active!=null && !active.IsDisposed){if(active.WindowState==FormWindowState.Minimized)ShowWindow(active.Handle,9);active.Activate();}}
        public void Run(string path){
            while(true){
                if(path!=null){
                    try{
                        path=Path.GetFullPath(path);bool mac=Directory.Exists(path)||String.Equals(Path.GetFileName(path),"project.json",StringComparison.OrdinalIgnoreCase);
                        // The import UI needs an owner even when it is the first window of a cold launch.
                        var owner=new Win32Window();
                        using(var f=mac?new EditorForm(MacProject.Import(path,owner)):new EditorForm(path)){
                            active=f;f.Icon=tray.Icon;PortPreferences.Remember(path);f.ShowDialog();active=null;
                        }
                    }catch(OperationCanceledException){}catch(Exception e){MessageBox.Show(e.GetBaseException().Message,"DogSC",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                    path=null;
                }
                using(var f=new CaptureForm()){
                    active=f;f.Icon=tray.Icon;f.RecentFiles=PortPreferences.RecentFiles;
                    Action<string> edit=delegate(string selected){if(String.IsNullOrEmpty(selected))return;path=selected;f.DialogResult=DialogResult.Retry;f.Close();};
                    f.OpenRequested+=delegate{using(var dlg=new OpenFileDialog{Title="打开视频或项目",Filter="视频与项目|*.mp4;*.mov;*.mkv;*.avi;*.wmv;*.webm;*.m4v;*.dogscwin;project.json|所有文件|*.*"})
                        if(dlg.ShowDialog(f)==DialogResult.OK)edit(dlg.FileName);};
                    f.RecentRequested+=edit;f.SettingsRequested+=delegate{PortPreferences.ShowSettings(f);};
                    f.PhoneRequested+=delegate{using(var phone=new AppleCaptureForm())if(phone.ShowDialog(f)==DialogResult.OK)edit(phone.RecordingPath);};
                    DialogResult r=f.ShowDialog();active=null;if(r==DialogResult.OK)path=f.RecordingPath;
                    if(path==null)return;
                }
            }
        }
        sealed class Win32Window : IWin32Window {public IntPtr Handle{get{return IntPtr.Zero;}}}
        public void Dispose(){tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Dispose();}
    }
}
