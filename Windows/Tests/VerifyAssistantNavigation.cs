using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using F=System.Windows.Forms;

// Loads a real WPF settings page and WinForms editor in an owned process. Keyboard
// messages are posted only to that editor; modifier state is scoped to this thread.
internal static class VerifyAssistantNavigation
{
    const string Model="fixture-navigation-model";
    static readonly BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr handle,int message,IntPtr key,IntPtr flags);
    [DllImport("user32.dll")]static extern bool GetKeyboardState(byte[] keys);
    [DllImport("user32.dll")]static extern bool SetKeyboardState(byte[] keys);
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static void Pump(int ms){var timer=Stopwatch.StartNew();while(timer.ElapsedMilliseconds<ms){F.Application.DoEvents();Thread.Sleep(10);}}
    static T Field<T>(object obj,string name){return (T)obj.GetType().GetField(name,Fields).GetValue(obj);}
    static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject{
        if(root is T)yield return (T)root;
        foreach(var item in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach(var match in Children<T>(item))yield return match;
    }
    static void ClickWpf(Window win,string name){
        var target=Children<Button>(win).Single(b=>b.IsVisible&&(Equals(name,b.Content)||Children<TextBlock>(b).Any(t=>t.Text==name)));
        target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,target));
    }
    static void Modal(Action open,Action<F.Form> inspect)
    {
        Exception error=null;bool seen=false;
        using(var poll=new F.Timer{Interval=50}){
            poll.Tick+=delegate{
                var form=F.Application.OpenForms.Cast<F.Form>().FirstOrDefault(f=>f.GetType().FullName=="DogSC.AssistantActions"&&f.Visible);
                if(form==null)return;poll.Stop();
                try{inspect(form);seen=true;}catch(Exception e){error=e;}finally{form.Close();}
            };
            poll.Start();open();Pump(160);poll.Stop();
        }
        if(error!=null)throw error;Check(seen,"Assistant dialog did not open");
    }
    static void CtrlK(F.Form editor){
        byte[] old=new byte[256];Check(GetKeyboardState(old),"Could not capture test thread modifier state");byte[] pressed=(byte[])old.Clone();
        pressed[0x11]=pressed[0xa2]=0x80;Check(SetKeyboardState(pressed),"Could not set Ctrl on test thread");
        try{Check(PostMessage(editor.Handle,0x100,new IntPtr(0x4b),new IntPtr(0x00250001)),"Could not post K to the owned editor");
            Pump(450);
        }finally{SetKeyboardState(old);}
    }
    static void Test(string path,string tmp)
    {
        AppDomain.CurrentDomain.SetData("DogSC.PreferencesDirectory",tmp);
        Environment.SetEnvironmentVariable("OPENAI_API_KEY",null);Environment.SetEnvironmentVariable("OPENAI_BASE_URL","http://127.0.0.1:1/unused");Environment.SetEnvironmentVariable("OPENAI_MODEL",null);
        var app=Assembly.LoadFrom(path);var options=(Window)Activator.CreateInstance(app.GetType("DogSC.MacSettings",true),true);
        try{
            options.Show();Pump(220);ClickWpf(options,"AI");Pump(60);
            Modal(()=>ClickWpf(options,"配置连接"),form=>{
                Check(form.Text.Contains("连接设置"),"Wrong dialog from Settings");
                Field<F.ComboBox>(form,"provider").SelectedIndex=1;Field<F.TextBox>(form,"endpoint").Text="http://127.0.0.1:1/v1";
                Field<F.TextBox>(form,"model").Text=Model;Field<F.Button>(form,"save").PerformClick();
                Check(Field<F.TextBox>(form,"review").Text.Contains("已保存"),"Saving the test model failed: "+Field<F.TextBox>(form,"review").Text);
            });
            Check(options.IsVisible&&Children<Button>(options).Any(b=>Equals("配置连接",b.Content)),"Settings did not regain its AI page");
        }finally{options.Close();}
        var p=Activator.CreateInstance(app.GetType("DogSC.EditorProject",true));var clip=Activator.CreateInstance(app.GetType("DogSC.EditorClip",true));
        string media=Path.Combine(tmp,"source.mp4"),file=Path.Combine(tmp,"navigation.dogscwin");
        var si=new ProcessStartInfo(Path.Combine(Path.GetDirectoryName(path),"ffmpeg.exe"),"-nostdin -v error -f lavfi -i color=s=160x96:r=10:d=1 -c:v libx264 -pix_fmt yuv420p \""+media+"\""){UseShellExecute=false,CreateNoWindow=true};
        using(var ff=Process.Start(si)){if(!ff.WaitForExit(10000)){ff.Kill();throw new TimeoutException("Fixture encoder timed out");}Check(ff.ExitCode==0,"Fixture encoding failed");}
        clip.GetType().GetField("File").SetValue(clip,media);clip.GetType().GetField("End").SetValue(clip,1.0);((IList)p.GetType().GetField("Clips").GetValue(p)).Add(clip);
        p.GetType().GetMethod("Save").Invoke(p,new object[]{file});
        using(var editor=(F.Form)Activator.CreateInstance(app.GetType("DogSC.EditorForm",true),new object[]{file})){
            editor.Show();editor.Activate();Pump(380);
            var sidebar=Field<F.Control>(editor,"sidebar");
            var assistant=Field<F.Control>(editor,"assistantPanel");
            var input=Field<TextBox>(assistant,"input");
            Action<string> select=page=>sidebar.GetType().GetMethod("SelectPage",Fields).Invoke(sidebar,new object[]{page});
            CtrlK(editor);
            Check(editor.Enabled && sidebar.Visible && assistant.Visible && input.IsKeyboardFocusWithin,
                "Ctrl+K did not open the embedded AI sidebar and focus its composer");
            Check(Children<TextBlock>(Field<Button>(assistant,"modelButton")).Any(t=>t.Text.Contains(Model)),
                "Embedded assistant did not load the connection saved in Settings");
            const string draft="请保留当前草稿。";
            input.Text=draft;
            select("assets");Pump(80);Check(!assistant.Visible && sidebar.Visible,"Assets tab left AI controls on top");
            select("captions");Pump(80);Check(!assistant.Visible && sidebar.Visible,"Captions tab left AI controls on top");
            CtrlK(editor);Check(assistant.Visible && input.IsKeyboardFocusWithin && input.Text==draft,"Returning to AI lost the draft or focus");
            var max=editor.Controls.Find("CaptionMaximize",true).Single() as F.Button;
            Check(max!=null && max.Visible,"Caption buttons are missing");max.PerformClick();Pump(60);
            Check(editor.WindowState==F.FormWindowState.Maximized,"Maximize failed");max.PerformClick();Pump(60);
            Check(editor.WindowState==F.FormWindowState.Normal && assistant.Visible,"Restore lost the AI sidebar");
            editor.Close();
        }
    }
    [STAThread]static int Main(string[] args){
        string sandbox=null;
        try{
            if(args.Length==1){
                string app=Path.GetFullPath(args[0]);sandbox=Path.Combine(Path.GetTempPath(),"DogSC-SettingsNavigation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(sandbox);
                var domain=AppDomain.CreateDomain("IsolatedNavigation",null,new AppDomainSetup{ApplicationBase=Path.GetDirectoryName(app)});
                int code=domain.ExecuteAssembly(Assembly.GetExecutingAssembly().Location,new[]{"--owned",app,sandbox});
                return code;
            }
            if(args.Length!=3||args[0]!="--owned")throw new ArgumentException("Usage: VerifyAssistantNavigation.exe DogSC.exe");
            F.Application.EnableVisualStyles();F.Application.SetCompatibleTextRenderingDefault(false);
            using(var timeout=new System.Threading.Timer(delegate{Environment.Exit(124);},null,25000,Timeout.Infinite)){Test(args[1],args[2]);}
            Console.WriteLine("PASS Settings > AI > Configure, embedded editor Ctrl+K focus and saved model, draft across Assets/Captions/AI, maximize and restore");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException());return 1;}
        finally{if(sandbox!=null){
            foreach(string name in new[]{"source.mp4","navigation.dogscwin","preferences.json"}){string f=Path.Combine(sandbox,name);if(File.Exists(f))File.Delete(f);}
            if(Directory.Exists(sandbox)&&Directory.GetFileSystemEntries(sandbox).Length==0)Directory.Delete(sandbox);
        }}
    }
}
