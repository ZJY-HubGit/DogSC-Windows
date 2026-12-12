using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using F=System.Windows.Forms;

internal static class VerifySidebar
{
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
    static T Get<T>(object o,string n){return (T)o.GetType().GetField(n,All).GetValue(o);}
    static void Set(object o,string n,object v){o.GetType().GetField(n,All).SetValue(o,v);}
    static object Call(object o,string n,params object[] args){return o.GetType().GetMethod(n,All).Invoke(o,args);}
    static void Check(bool v,string text){if(!v)throw new InvalidOperationException(text);}
    static void Pump(int ms){var t=Stopwatch.StartNew();while(t.ElapsedMilliseconds<ms){F.Application.DoEvents();Thread.Sleep(8);}}
    static IEnumerable<T> Visual<T>(DependencyObject root)where T:DependencyObject{
        if(root is T)yield return (T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var c in Visual<T>(VisualTreeHelper.GetChild(root,i)))yield return c;
    }
    static Button Button(ElementHost h,string id){return Visual<Button>(h.Child).First(b=>b.Name==id);}
    static void Click(Button b){Check(b.IsEnabled,"Button disabled: "+b.Name);b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent,b));Pump(110);}
    static void Save(ElementHost header,ElementHost body,string file){
        var top=(FrameworkElement)header.Child;var content=(FrameworkElement)body.Child;
        double width=content.ActualWidth,height=top.ActualHeight+content.ActualHeight;
        if(width<2 || height<2)return;var art=new DrawingVisual();
        using(var g=art.RenderOpen()){g.DrawRectangle(new VisualBrush(top),null,new Rect(0,0,width,top.ActualHeight));
            g.DrawRectangle(new VisualBrush(content),null,new Rect(0,top.ActualHeight,width,content.ActualHeight));}
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(width*1.5),(int)Math.Ceiling(height*1.5),144,144,PixelFormats.Pbgra32);
        bmp.Render(art);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using(var output=File.Create(file))png.Save(output);
    }
    static void Modal(Action open,string type,Action<F.Form> verify){
        Exception failure=null;bool seen=false;using(var timer=new F.Timer{Interval=90}){
            timer.Tick+=delegate{var f=F.Application.OpenForms.Cast<F.Form>().FirstOrDefault(w=>w.GetType().Name==type);if(f==null)return;
                timer.Stop();seen=true;try{verify(f);}catch(Exception e){failure=e;}finally{f.Close();}};
            timer.Start();open();timer.Stop();
        }if(failure!=null)throw failure;Check(seen,"Missing modal "+type);
    }
    [STAThread]static int Main(string[] args){
        try{
            AppDomain.CurrentDomain.UnhandledException+=delegate(object sender,UnhandledExceptionEventArgs e){var ex=e.ExceptionObject as Exception;if(ex!=null)Console.Error.WriteLine("Unhandled "+ex.GetType().FullName+": "+ex.Message+"\n"+ex.StackTrace);};
            System.Windows.Threading.Dispatcher.CurrentDispatcher.UnhandledException+=delegate(object sender,System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e){Console.Error.WriteLine("Dispatcher "+e.Exception.GetType().FullName+": "+e.Exception.Message+"\n"+e.Exception.StackTrace);};
            string dir=args[1];AppDomain.CurrentDomain.SetData("DogSC.PreferencesDirectory",dir);
            F.Application.EnableVisualStyles();F.Application.SetCompatibleTextRenderingDefault(false);var app=Assembly.LoadFrom(args[0]);
            var prefs=app.GetType("DogSC.PortPreferences");prefs.GetField("Dark",All).SetValue(null,false);prefs.GetField("English",All).SetValue(null,false);
            var p=Activator.CreateInstance(app.GetType("DogSC.EditorProject"));var clip=Activator.CreateInstance(app.GetType("DogSC.EditorClip"));
            string movie=Path.Combine(dir,"fixture.mp4");Set(clip,"File",movie);Set(clip,"End",2.0);Get<IList>(p,"Clips").Add(clip);
            Get<object>(p,"Effects").GetType().GetProperty("SubtitleText").SetValue(Get<object>(p,"Effects"),"1\n00:00:00,100 --> 00:00:00,700\n第一条\nTranslation\n\n2\n00:00:01,200 --> 00:00:01,900\n第二条",null);
            using(var guard=new System.Threading.Timer(delegate{Environment.Exit(124);},null,40000,Timeout.Infinite))
            using(var form=(F.Form)Activator.CreateInstance(app.GetType("DogSC.EditorForm"),new object[]{p})){
                Exception issue=null;
                form.Shown+=delegate{form.BeginInvoke((Action)delegate{try{
                Console.WriteLine("Opening editor");Call(form,"OpenSidebar","assets");Pump(850);
                var side=Get<F.Control>(form,"sidebar");var header=Get<ElementHost>(side,"tabsHost");var body=Get<ElementHost>(side,"bodyHost");
                double headerHeight=((FrameworkElement)header.Child).ActualHeight;Check(headerHeight>=38 && headerHeight<=42,"Incorrect native/WPF header height: "+headerHeight);
                Check(side.Visible && Visual<TextBlock>(body.Child).Any(t=>t.Text=="fixture.mp4"),"Legacy recording missing from media page");
                Console.WriteLine("Importing media");Call(side,"ImportFiles",(object)new string[]{Path.Combine(dir,"poster.png")});Pump(500);
                Check(Get<IList>(Get<object>(form,"project"),"Assets").Count==1,"Media import failed");
                var pic=Visual<Button>(body.Child).First(b=>b.Tag!=null && b.Tag.GetType().Name=="EditorAsset" && Get<string>(b.Tag,"Kind")=="Image");
                Click(pic);Check(!Button(body,"SidebarInsertMain").IsEnabled && Button(body,"SidebarInsertLayer").IsEnabled,"Wrong controls for image asset");
                Click(Button(body,"SidebarInsertLayer"));var fx=Get<object>(Get<object>(form,"project"),"Effects");
                Check(((IList)fx.GetType().GetProperty("Layers").GetValue(fx,null)).Count==1,"Overlay did not reach project");
                var search=Visual<TextBox>(body.Child).Single(b=>b.Name=="SidebarSearch");search.Text="does-not-exist";Pump(80);
                Check(Visual<TextBlock>(body.Child).Any(t=>t.IsVisible && t.Text=="没有匹配的素材"),"Search ignored missing item");
                search.Text="";Pump(100);
                var video=Visual<Button>(body.Child).First(b=>b.Tag!=null && b.Tag.GetType().Name=="EditorAsset" && Get<string>(b.Tag,"Kind")=="Video");Click(video);Click(Button(body,"SidebarInsertMain"));
                Check(Get<IList>(Get<object>(form,"project"),"Clips").Count==2,"Main insertion did not reach timeline");
                if(args.Length>2)Save(header,body,Path.Combine(args[2],"assets.png"));
                Console.WriteLine("Reading captions");Click(Button(header,"SidebarTab1"));Pump(140);
                var cue=Visual<Button>(body.Child).First(b=>b.Tag!=null && b.Tag.GetType().Name=="Cue" && Get<string>(b.Tag,"Text")=="第二条");
                Click(cue);Check(Math.Abs(Get<double>(form,"position")-1.2)<.02,"Subtitle click did not seek");
                Check(Visual<TextBlock>(body.Child).Any(t=>t.Text=="Translation"),"Secondary subtitle missing");
                if(args.Length>2)Save(header,body,Path.Combine(args[2],"captions.png"));
                Modal(delegate{Click(Button(body,"SidebarEditCaptions"));},"EffectsForm",delegate(F.Form dialog){
                    var tabs=dialog.Controls.OfType<F.TabControl>().FirstOrDefault();if(tabs!=null)Check(tabs.SelectedTab.Text=="字幕","Editing opened wrong tab");});
                Modal(delegate{Click(Button(body,"SidebarRecognize"));},"SpeechCaptionDialog",delegate{});
                Click(Button(header,"SidebarTab2"));var ai=Get<ElementHost>(side,"assistant");
                var input=Visual<TextBox>(ai.Child).First(t=>t.AcceptsReturn);input.Text="草稿–keep";
                Click(Button(header,"SidebarTab0"));Click(Button(header,"SidebarTab2"));Check(input.IsLoaded && input.Text=="草稿–keep","AI draft lost on tab change");
                Click(Button(header,"SidebarCollapse"));Check(!side.Visible,"Collapse did not hide sidebar");Call(form,"OpenSidebar","ai");Pump(120);
                Check(input.Text=="草稿–keep" && side.Visible && ai.Visible,"Reopening lost AI draft");
                prefs.GetField("Dark",All).SetValue(null,true);Call(side,"RefreshTheme");Click(Button(header,"SidebarTab0"));
                var dark=((SolidColorBrush)((Grid)body.Child).Background).Color;Check(dark.R<80,"Dark mode did not update the media panel");
                // The fixture stays in memory; mark its final serialization as the saved state to dismiss without saving.
                }catch(Exception ex){issue=ex;Console.Error.WriteLine("Sidebar test "+ex.GetBaseException().Message);}
                finally{var project=Get<object>(form,"project");Set(form,"savedState",(string)Call(project,"Serialize"));form.Close();}
                });};
                F.Application.Run(form);if(issue!=null)throw issue;
            }
            Console.WriteLine("PASS real editor sidebar: project media, import, search, image overlay, main insertion, bilingual cues and seek, caption editing and offline-recognition dialogs, AI draft retention across tabs/collapse, dark theme.");return 0;
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException());return 1;}
    }
}
