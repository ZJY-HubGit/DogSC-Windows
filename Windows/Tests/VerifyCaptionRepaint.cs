using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class VerifyCaptionRepaint
{
    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static object Call(object obj,string name,params object[] args){return obj.GetType().GetMethod(name,Instance).Invoke(obj,args);}
    static void Check(bool ok,string msg){if(!ok)throw new InvalidDataException(msg);}
    static void Layout(FrameworkElement element){element.Measure(new Size(480,270));element.Arrange(new Rect(0,0,480,270));element.UpdateLayout();}
    static string Pixels(FrameworkElement element){
        Layout(element);var image=new RenderTargetBitmap(480,270,96,96,PixelFormats.Pbgra32);image.Render(element);var pixels=new byte[480*270*4];image.CopyPixels(pixels,480*4,0);
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(pixels)).Replace("-","");
    }
    [STAThread]static int Main(string[] args){
        try{
            var app=Assembly.LoadFrom(Path.GetFullPath(args[0]));var settings=Activator.CreateInstance(app.GetType("DogSC.EffectsSettings",true));
            var appearance=app.GetType("DogSC.CaptionAppearance",true);var visualType=app.GetType("DogSC.CaptionVisual",true);
            var results=new StringBuilder();int dirty=0;
            foreach(string mode in new[]{"none","fade","rise","pop","typewriter"}){
                var style=Activator.CreateInstance(appearance);appearance.GetField("Entrance").SetValue(style,mode);
                settings.GetType().GetProperty("SubtitleStyle").SetValue(settings,style,null);
                var v=(FrameworkElement)Activator.CreateInstance(visualType);
                foreach(double at in new[]{0,.08,.22,1.3,2.0,2.82,2.99,1.0}){
                    Call(v,"Update",settings,"示例字幕 · Test caption",480d,270d,at,3-at);results.Append(Pixels(v));
                }
                for(int i=0;i<100;i++){double at=1.2+i*.005;Call(v,"Update",settings,"示例字幕 · Test caption",480d,270d,at,3-at);if(!v.IsArrangeValid)dirty++;Layout(v);}
                Call(v,"Update",settings,"",480d,270d,0d,0d);results.Append(Pixels(v));
                for(int i=0;i<100;i++){Call(v,"Update",settings,"",480d,270d,0d,0d);if(!v.IsArrangeValid)dirty++;Layout(v);}
            }
            using(var h=SHA256.Create())Console.WriteLine("45 caption pose hashes combined "+Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(results.ToString()))));
            Console.WriteLine("Repeated hold/empty ticks invalidating layout "+dirty+" / 1000");
            var previewType=app.GetType("DogSC.EditorPreview",true);
            if(previewType.GetMethod("CueAt",Instance)!=null){
                Check(dirty==0,"Stable captions were repeatedly invalidated");var view=Activator.CreateInstance(previewType,Instance,null,new object[]{new MediaElement()},null);
                foreach(bool ordered in new[]{true,false}){
                    var project=Activator.CreateInstance(app.GetType("DogSC.EditorProject"));var fx=project.GetType().GetField("Effects").GetValue(project);
                    string srt=ordered?"1\n00:00:01,000 --> 00:00:02,000\nA\n\n2\n00:00:03,000 --> 00:00:04,000\nB":"1\n00:00:02,000 --> 00:00:04,000\nB\n\n2\n00:00:01,000 --> 00:00:03,000\nA";
                    fx.GetType().GetProperty("SubtitleText").SetValue(fx,srt,null);Call(view,"Reset",project,true);
                    var times=new[]{3.5,0,2.5,1.0,4.0,2.0,3.0,1.9};
                    var expected=ordered?new[]{"B","","","A","","","B","A"}:new[]{"B","","B","A","","B","B","A"};
                    for(int i=0;i<times.Length;i++){var active=Call(view,"CueAt",times[i]);Check((active==null?"":(string)active.GetType().GetField("Text").GetValue(active))==expected[i],"Incorrect subtitle at "+times[i]);}
                }
                Call(view,"ClearLayers");Call(view,"DisposeLayerCache");Console.WriteLine("PASS caption lookup during forward/backward seeks, gaps, overlaps and exact boundaries");
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException().Message);return 1;}
    }
}
