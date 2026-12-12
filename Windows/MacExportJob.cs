using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using F=System.Windows.Forms;

namespace DogSC
{
    internal sealed class MacExportJob : MacSheet
    {
        static readonly Dictionary<EditorForm,MacExportJob> sessions=new Dictionary<EditorForm,MacExportJob>();
        readonly EditorForm editor;
        readonly EditorProject project;
        readonly string target;
        readonly Action<string> notify;
        readonly StackPanel phase=new StackPanel(),actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        readonly TextBlock detail=Label("",13,false,true);
        volatile bool cancelled;
        bool finished,closeEditor;

        internal static bool Reopen(EditorForm owner){
            MacExportJob job;if(!sessions.TryGetValue(owner,out job))return false;
            if(!job.IsVisible)job.Show();job.Activate();return true;
        }
        internal static void Start(EditorForm owner,EditorProject p,string path,Action<string> notify){
            var job=new MacExportJob(owner,p,path,notify);Own(job,owner);sessions.Add(owner,job);
            owner.FormClosing+=job.EditorClosing;job.Closed+=delegate{owner.FormClosing-=job.EditorClosing;sessions.Remove(owner);};
            job.Show();job.Run();
        }
        MacExportJob(EditorForm owner,EditorProject p,string path,Action<string> update):base("导出",760,530){
            editor=owner;project=p;target=path;notify=update;
            var outer=new DockPanel{Margin=new Thickness(22,16,20,15)};Frame.Child=outer;
            var h=new DockPanel{Height=34,Background=Brushes.Transparent};MoveArea(h);
            var x=ActionButton("",()=>Close());x.Width=34;x.Content=IconView("close",17);x.Padding=new Thickness(0);
            DockPanel.SetDock(x,Dock.Right);h.Children.Add(x);h.Children.Add(Label("导出",17,true));
            DockPanel.SetDock(h,Dock.Top);outer.Children.Add(h);
            actions.Height=40;DockPanel.SetDock(actions,Dock.Bottom);outer.Children.Add(actions);
            var grid=new Grid{Margin=new Thickness(0,13,0,10)};grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(22)});grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(300)});outer.Children.Add(grid);
            var left=new StackPanel();grid.Children.Add(left);
            var img=new Image{Source=owner.ExportPoster(),Stretch=Stretch.Uniform};
            left.Children.Add(new Border{Height=220,Background=Fill,CornerRadius=new CornerRadius(10),Padding=new Thickness(4),Child=img});
            var file=Label(Path.GetFileName(path),14,true);file.Margin=new Thickness(2,13,2,4);left.Children.Add(file);
            left.Children.Add(Label(TimeSpan.FromSeconds(p.Duration).ToString(@"hh\:mm\:ss")+"   ·   "+Path.GetExtension(path).TrimStart('.').ToUpperInvariant(),12,false,true));
            Grid.SetColumn(phase,2);grid.Children.Add(phase);phase.Children.Add(Label("正在导出",18,true));
            detail.Margin=new Thickness(0,9,0,15);phase.Children.Add(detail);
            phase.Children.Add(new ProgressBar{Height=6,IsIndeterminate=true,Foreground=Ink,Background=Fill});
            AddAction("停止导出",Stop,false);AddAction("在后台继续",Hide,true);
            Closing+=delegate(object s,CancelEventArgs e){if(!finished){e.Cancel=true;Dispatcher.BeginInvoke((Action)Hide);}};
        }
        void AddAction(string text,Action action,bool primary){
            var button=ActionButton(text,action,primary);button.Height=36;button.Margin=new Thickness(6,0,0,0);actions.Children.Add(button);
        }
        void Stop(){cancelled=true;detail.Text="正在停止导出…";actions.Children[0].IsEnabled=false;}
        void EditorClosing(object sender,F.FormClosingEventArgs e){
            if(finished||e.Cancel)return;
            e.Cancel=true;
            if(closeEditor)return;
            if(F.MessageBox.Show(editor,"正在导出。要停止导出并关闭编辑器吗？","DogSC",F.MessageBoxButtons.YesNo,F.MessageBoxIcon.Question)==F.DialogResult.Yes){
                closeEditor=true;Stop();
            }
        }
        async void Run(){
            Exception error=null;
            try{
                await Task.Run(delegate{
                    string last=null;
                    EditorRender.Export(project,target,delegate(string step){
                        if(cancelled)throw new OperationCanceledException();
                        if(step==last)return;last=step;
                        Dispatcher.BeginInvoke((Action)delegate{if(!cancelled&&!finished)detail.Text=step;});
                    });
                });
            }catch(Exception ex){error=ex;}
            await Dispatcher.InvokeAsync((Action)delegate{Complete(error);});
        }
        void Complete(Exception error){
            finished=true;
            if(closeEditor){Close();editor.BeginInvoke((Action)editor.Close);return;}
            if(error is OperationCanceledException){notify("已停止导出");Close();return;}
            phase.Children.Clear();actions.Children.Clear();
            if(error!=null){phase.Children.Add(Label("导出失败",18,true));phase.Children.Add(Card(Label(error.GetBaseException().Message,12)));notify("导出失败");}
            else{
                phase.Children.Add(Label("导出完成",18,true));
                phase.Children.Add(Card(Label(target,13)));phase.Children.Add(Label((new FileInfo(target).Length/1000000.0).ToString("0.0")+" MB",12,false,true));
                notify("已导出："+target);
                if(PortPreferences.ExportSound)System.Media.SystemSounds.Asterisk.Play();
                AddAction("显示文件",()=>Process.Start("explorer.exe","/select,"+EditorRender.Quote(target)),false);
            }
            AddAction("完成",Close,true);
        }
    }
}
