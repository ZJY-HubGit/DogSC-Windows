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
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle=System.Windows.Shapes.Rectangle;
using W=System.Windows;
using F=System.Windows.Forms;

// Time the UI-side composition update, independent of a monitor's refresh rate and codec throughput.
// Supply a DogSC executable and a synthetic six-second clip. The app's export path is not used.
internal static class VerifyPreviewWork
{
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static object Call(object o,string m,params object[] args){return o.GetType().GetMethod(m,All).Invoke(o,args);}
    static T Field<T>(object o,string n){return (T)o.GetType().GetField(n,All).GetValue(o);}
    static void Set(object o,string n,object v){o.GetType().GetProperty(n).SetValue(o,v,null);}
    static void Pump(int ms){var sw=Stopwatch.StartNew();while(sw.ElapsedMilliseconds<ms){F.Application.DoEvents();Thread.Sleep(5);}}
    static BitmapSource Poster(Viewbox view){view.UpdateLayout();Pump(30);return (BitmapSource)Call(view,"Poster",640);}
    static byte[] Pixels(BitmapSource b){var pixels=new byte[b.PixelWidth*b.PixelHeight*4];b.CopyPixels(pixels,b.PixelWidth*4,0);return pixels;}
    static void Save(BitmapSource image,string path){var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));using(var outFile=File.Create(path))enc.Save(outFile);}
    static void WaitStill(Image image,ImageSource previous){
        var wait=Stopwatch.StartNew();while((image.Source==null || image.Source==previous)&&wait.ElapsedMilliseconds<5500)Pump(20);
        Check(image.Source!=null && image.Source!=previous,"Timed out awaiting the decoded paused frame");
    }
    [STAThread]static int Main(string[] args){
        try{if(args.Length!=4)throw new ArgumentException("Use: VerifyPreviewWork.exe DogSC.exe source.mp4 alternate.mp4 output-prefix");
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            var app=Assembly.LoadFrom(Path.GetFullPath(args[0]));var media=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Manual};
            string file=Path.GetFullPath(args[1]);var p=Activator.CreateInstance(app.GetType("DogSC.EditorProject",true));
            var clip=Activator.CreateInstance(app.GetType("DogSC.EditorClip",true));clip.GetType().GetField("File").SetValue(clip,file);clip.GetType().GetField("End").SetValue(clip,6.0);
            Field<IList>(p,"Clips").Add(clip);var settings=Field<object>(p,"Effects");
            Set(settings,"Padding",8.0);Set(settings,"Radius",14);Set(settings,"PatternId","auroraFluid");
            var layer=Activator.CreateInstance(app.GetType("DogSC.EffectLayer",true));Set(layer,"Type","Blur");Set(layer,"Width",25.0);Set(layer,"Height",45.0);Set(layer,"Duration",6.0);
            ((IList)settings.GetType().GetProperty("Layers").GetValue(settings,null)).Add(layer);
            var view=(Viewbox)Activator.CreateInstance(app.GetType("DogSC.EditorPreview",true),All,null,new object[]{media},null);
            var window=new Window{Width=760,Height=470,Title="DogSC preview fixture",ShowInTaskbar=false,Content=view};window.Show();
            try{
                Call(view,"Reset",p,true);bool opened=false;media.MediaOpened+=delegate{opened=true;};media.Source=new Uri(file);media.Play();
                var timeout=Stopwatch.StartNew();while(!opened&&timeout.ElapsedMilliseconds<4500)Pump(20);Check(opened,"Native media did not open");
                var canvas=Field<Canvas>(view,"canvas");var viewport=Field<Canvas>(view,"viewport");
                Type tickType=typeof(Action<,,,>).MakeGenericType(clip.GetType(),typeof(double),typeof(bool),typeof(double));
                var tick=Delegate.CreateDelegate(tickType,view,view.GetType().GetMethod("At",All));var parms=new object[]{clip,0d,true,16d/9};
                var samples=new List<double>();long backgroundChanges=0,regionChanges=0,clipChanges=0;
                for(int pass=0;pass<4;pass++){
                    Brush lastBackground=null,lastRegion=null;Geometry lastClip=null;
                    long spent=0;int bgCount=0,regionCount=0,clipCount=0;
                    for(int i=0;i<360;i++){
                        parms[1]=i/60.0;long then=Stopwatch.GetTimestamp();tick.DynamicInvoke(parms);spent+=Stopwatch.GetTimestamp()-then;
                        if(i%30==0)Pump(2);
                        object reg=canvas.Children.Cast<UIElement>().Single(e=>e.GetType().Name=="EditorPreviewRegion");var brush=Field<Rectangle>(reg,"softened").Fill;
                        if(!ReferenceEquals(lastBackground,canvas.Background))bgCount++;if(!ReferenceEquals(lastRegion,brush))regionCount++;if(!ReferenceEquals(lastClip,viewport.Clip))clipCount++;
                        lastBackground=canvas.Background;lastRegion=brush;lastClip=viewport.Clip;
                    }
                    if(pass>0){samples.Add(spent*1000.0/Stopwatch.Frequency);backgroundChanges=bgCount;regionChanges=regionCount;clipChanges=clipCount;}
                }
                samples.Sort();Console.WriteLine("360 UI updates median {0:F1} ms for 6 s timeline; backgrounds {1}, blur brushes {2}, viewport clips {3}",samples[1],backgroundChanges,regionChanges,clipChanges);
                media.Pause();var still=Field<Image>(view,"still");Call(view,"SeekFrame",file,.25,false);WaitStill(still,null);
                // The paused still is the frame under comparison. Suppress the independent native
                // decoder at the anti-aliased clip edge so both processes sample identical pixels.
                media.Opacity=0;
                var first=still.Source;Call(view,"At",clip,.25,false,16d/9);
                Save(Poster(view),args[3]+"-dynamic-a.png");
                var nativePan=view.GetType().GetField("movingBackground",All);
                if(nativePan!=null){
                    const double span=1/1.08,margin=(1-span)/2;var b=((ImageBrush)nativePan.GetValue(view)).Viewbox;
                    Check(Math.Abs(b.Width-span)<.000001 && Math.Abs(b.X-margin*(1+Math.Sin(.25*.29)))<.000001,"First preview crop differs from export");
                }
                Call(view,"SeekFrame",file,1.4,false);WaitStill(still,first);var second=still.Source;Call(view,"At",clip,1.4,false,16d/9);Save(Poster(view),args[3]+"-dynamic-b.png");
                if(nativePan!=null){
                    var b=((ImageBrush)nativePan.GetValue(view)).Viewbox;Check(Math.Abs(b.Y-(1-1/1.08)/2*(1+Math.Cos(1.4*.29)))<.000001,"Seeked preview crop differs from export");
                }
                Set(settings,"PatternId","architecturalDots");Call(view,"Reset",p,true);Call(view,"At",clip,1.4,false,16d/9);
                var staticImage=Poster(view);Save(staticImage,args[3]+"-static.png");
                Set(layer,"X",82.0);Call(view,"At",clip,1.4,false,16d/9);
                var moved=Poster(view);Save(moved,args[3]+"-moved.png");Check(!Pixels(moved).SequenceEqual(Pixels(staticImage)),"Moving the blur region did not change its rendered pixels");
                media.Opacity=1;Call(view,"SeekFrame",file,1.4,true);Check(still.Visibility==Visibility.Collapsed,"Still did not yield to playback");
                Call(view,"SeekFrame",file,2.5,false);Call(view,"SeekFrame",Path.GetFullPath(args[2]),.1,false);WaitStill(still,second);var alternate=still.Source;
                Check(!Pixels((BitmapSource)alternate).SequenceEqual(Pixels((BitmapSource)second)),"Switching source left the old pixels");
                Pump(250);Check(still.Source==alternate,"Cancelled seek overwrote the new clip");
                Call(view,"SeekFrame",file,.25,false);
                if(nativePan!=null)Check(still.Source==first,"Revisiting a cached frame did not update synchronously");
                else WaitStill(still,alternate);
                var movieLayer=Activator.CreateInstance(layer.GetType());Set(movieLayer,"Type","Video");Set(movieLayer,"File",file);Set(movieLayer,"SourceStart",.2);Set(movieLayer,"Duration",3.0);Set(movieLayer,"Rate",1.5);Set(movieLayer,"Volume",.4);
                ((IList)settings.GetType().GetProperty("Layers").GetValue(settings,null)).Add(movieLayer);Call(view,"Reset",p,true);Call(view,"At",clip,1.0,false,16d/9);
                object movieView=Field<IDictionary>(view,"layerViews")[movieLayer];var movie=Field<MediaElement>(movieView,"Movie");
                timeout.Restart();while(!Field<bool>(movieView,"Ready")&&timeout.ElapsedMilliseconds<5000)Pump(30);
                Check(Field<bool>(movieView,"Ready"),"Overlay media did not open");
                Call(view,"At",clip,1.0,false,16d/9);Pump(90);Check(Math.Abs(movie.Position.TotalSeconds-1.7)<.12 && Math.Abs(movie.Volume-.4)<.001 && movie.SpeedRatio==1.5,"Paused overlay time, rate or volume differs");
                Call(view,"At",clip,1.0,true,16d/9);Pump(270);Check(movie.Position.TotalSeconds>1.86,"Overlay playback did not advance");
                Call(view,"At",clip,.5,false,16d/9);Pump(100);double paused=movie.Position.TotalSeconds;Pump(120);
                Check(Math.Abs(paused-.95)<.12 && Math.Abs(paused-movie.Position.TotalSeconds)<.05,"Reverse seek or pause of overlay failed");
                Console.WriteLine("Paused decoding, region pixels, cancellation, switch source, revisit, resume, overlay seek/rate/volume passed.");
            }finally{Call(view,"StopStill");Call(view,"ClearLayers");Call(view,"DisposeLayerCache");media.Close();window.Close();}
            return 0;
        }catch(Exception e){var cause=e.GetBaseException();Console.Error.WriteLine(cause.GetType().Name+" "+cause.Message+" "+cause.StackTrace);return 1;}
    }
}
