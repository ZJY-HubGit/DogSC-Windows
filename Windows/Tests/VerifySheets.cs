using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using F=System.Windows.Forms;

internal class VerifySheets
{
    static readonly BindingFlags all=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static string saveDir;
    static void Check(bool value,string detail){if(!value)throw new Exception(detail);}
    static void Pump(int ms){var sw=Stopwatch.StartNew();while(sw.ElapsedMilliseconds<ms){F.Application.DoEvents();Thread.Sleep(15);}}
    static IEnumerable<T> Children<T>(DependencyObject obj) where T:DependencyObject{
        if(obj is T)yield return (T)obj;
        foreach(object child in LogicalTreeHelper.GetChildren(obj)){
            var element=child as DependencyObject;if(element==null)continue;
            foreach(T match in Children<T>(element))yield return match;
        }
    }
    static void Click(Window window,string title){
        var button=Children<Button>(window).First(b=>b.IsVisible && Object.Equals(b.Content,title));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(40);
    }
    static void Save(Window window,string filename){
        window.UpdateLayout();
        var view=(FrameworkElement)window.Content;int w=(int)Math.Ceiling(view.ActualWidth),h=(int)Math.Ceiling(view.ActualHeight);
        var image=new RenderTargetBitmap(w*2,h*2,192,192,PixelFormats.Pbgra32);image.Render(view);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using(var output=File.Create(Path.Combine(saveDir,filename)))encoder.Save(output);
    }
    static Window Sheet(string type){
        return PresentationSource.CurrentSources.OfType<HwndSource>().Select(s=>s.RootVisual as Window)
            .FirstOrDefault(w=>w!=null&&w.IsVisible&&w.GetType().Name==type);
    }
    [STAThread] static int Main(string[] args){
        if(args.Length==4){
            var config=new AppDomainSetup{ApplicationBase=Path.GetDirectoryName(args[0])};
            var sub=AppDomain.CreateDomain("DogSC packaged app",null,config);
            // WPF retains native resources for the lifetime of its application domain.
            // The isolated verification process terminates after all result files have closed.
            int status=sub.ExecuteAssembly(Assembly.GetExecutingAssembly().Location,args.Concat(new[]{"child"}).ToArray());
            Console.Out.Flush();Console.Error.Flush();Environment.Exit(status);return status;
        }
        try{return Test(args);}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    static int Test(string[] args){
        saveDir=args[2];Directory.CreateDirectory(saveDir);
        F.Application.EnableVisualStyles();F.Application.SetCompatibleTextRenderingDefault(false);
        var app=Assembly.LoadFrom(args[0]);var ui=app.GetType("DogSC.MacUi");
        int icons=0;
        using(var stream=app.GetManifestResourceStream("MacIcons"))using(var reader=new StreamReader(stream)){
            string line;while((line=reader.ReadLine())!=null){
                string id=line.Split('\t')[0];
                var bmp=(Bitmap)ui.GetMethod("Glyph",all).Invoke(null,new object[]{id,40,System.Drawing.Color.Black});
                Check(Enumerable.Range(0,40).Any(y=>Enumerable.Range(0,40).Any(x=>bmp.GetPixel(x,y).A>30)),id+" empty bitmap");
                icons++;
            }
        }
        Check(icons==118,"Unexpected icon count "+icons);
        var prefs=app.GetType("DogSC.PortPreferences");
        prefs.GetField("ExportFolder",all).SetValue(null,saveDir);prefs.GetField("ExportSound",all).SetValue(null,false);
        var settings=(Window)Activator.CreateInstance(app.GetType("DogSC.MacSettings"),true);settings.Show();Pump(180);Save(settings,"settings.png");
        for(int i=0;i<7;i++){
            var button=(Button)settings.GetType().GetMethod("Nav",all).Invoke(settings,new object[]{i});
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));settings.UpdateLayout();
            Check(Children<TextBlock>(settings).Count()>=10,"Settings tab "+i+" incomplete");
        }
        settings.Close();
        var editor=(F.Form)Activator.CreateInstance(app.GetType("DogSC.EditorForm"),new object[]{args[1]});editor.Show();Pump(1650);
        var timer=new F.Timer{Interval=130};Exception error=null;int state=0;
        timer.Tick+=delegate{
            try{
                var options=Sheet("MacExport");
                if(state!=0||options==null)return;
                state=1;Click(options,"音频 · M4A");Check(Children<Button>(options).Where(b=>Object.Equals(b.Content,"4K")).All(b=>!b.IsVisible),"Audio-only options");
                Click(options,"视频 · MP4");Save(options,"export.png");
                Children<TextBox>(options).Single().Text=args[3];
                Click(options,"开始导出");
            }catch(Exception ex){error=ex;if(Sheet("MacExport")!=null)Sheet("MacExport").Close();}
        };
        timer.Start();
        try{editor.GetType().GetMethod("Render",all).Invoke(editor,new object[]{false});}
        finally{timer.Stop();timer.Dispose();}
        if(error!=null)throw error;
        Check(state==1,"Export sheet not reached");
        var job=Sheet("MacExportJob");Check(job!=null,"Progress sheet missing");
        if(Children<Button>(job).Any(b=>Object.Equals(b.Content,"在后台继续"))){
            Click(job,"在后台继续");Check(!job.IsVisible,"Background export not hidden");
            editor.GetType().GetMethod("Render",all).Invoke(editor,new object[]{false});Check(job.IsVisible,"Background export not reopened");
        }
        var sw=Stopwatch.StartNew();
        while(sw.Elapsed.TotalSeconds<100&&!Children<Button>(job).Any(b=>Object.Equals(b.Content,"完成")))Pump(100);
        Check(File.Exists(Path.Combine(saveDir,args[3]+".mp4")),"Export did not finish: "+String.Join(" ",Children<TextBlock>(job).Select(t=>t.Text)));
        Save(job,"export-done.png");Click(job,"完成");editor.Dispose();
        Console.WriteLine(icons+" glyphs rendered. Seven settings panels and video/audio options opened. Background, reopen, completed export and dismiss verified.");return 0;
    }
}
