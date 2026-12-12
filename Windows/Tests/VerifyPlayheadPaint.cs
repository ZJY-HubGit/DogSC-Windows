using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
// Compile with the release app.manifest to use the same DPI context as DogSC.
internal static class VerifyPlayheadPaint {
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
    static string Hash(Bitmap image){using(var bytes=new MemoryStream()){image.Save(bytes,ImageFormat.Bmp);using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(bytes.ToArray()));}}
    static void Draw(Control timeline,Bitmap image,Rectangle rect){
        using(var graphics=Graphics.FromImage(image)){graphics.PageUnit=GraphicsUnit.Pixel;graphics.SetClip(rect);
            timeline.GetType().GetMethod("OnPaint",Flags).Invoke(timeline,new object[]{new PaintEventArgs(graphics,rect)});}
    }
    static string Stamp(double value){return TimeSpan.FromSeconds(value).ToString(@"hh\:mm\:ss\,fff");}
    static void Cue(StringBuilder text,int index,double begin,double end){
        text.AppendLine(index.ToString()).Append(Stamp(begin)).Append(" --> ").AppendLine(Stamp(end)).Append("Caption ").AppendLine(index.ToString()).AppendLine();
    }
    static void DenseCaptions(object project,Type model){
        var srt=new StringBuilder();int number=0;
        for(int i=0;i<1500;i++){
            // Most timestamps arrive in order. These adjacent inversions and overlaps exercise
            // imported subtitles whose stored order is different from their order on screen.
            int j=i%50==12?i+1:i%50==13?i-1:i;
            Cue(srt,++number,j,j+.95);if(i%30==0)Cue(srt,++number,j+.3,j+1.3);
        }
        var fx=model.GetField("Effects").GetValue(project);fx.GetType().GetProperty("SubtitleText").SetValue(fx,srt.ToString(),null);
    }
    [STAThread]static int Main(string[] args){
        try{
            AppDomain.CurrentDomain.SetData("DogSC.PreferencesDirectory",Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")));
            var app=Assembly.LoadFrom(Path.GetFullPath(args[0]));var type=app.GetType("DogSC.EditorTimeline");
            var model=app.GetType("DogSC.EditorProject");var project=Activator.CreateInstance(model);
            var clips=(IList)model.GetField("Clips").GetValue(project);var ct=app.GetType("DogSC.EditorClip");
            bool native=args.Length>=2 && args[1]=="--dense-native";
            bool dense=args.Length>=2 && (args[1]=="--dense" || args[1]=="--dense-zoom" || native);if(dense)DenseCaptions(project,model);
            for(int i=0;i<15;i++){var c=Activator.CreateInstance(ct);ct.GetField("File").SetValue(c,"unavailable-test-media.mp4");ct.GetField("End").SetValue(c,dense?100.0:3.0);clips.Add(c);}
            using(var timeline=(Control)Activator.CreateInstance(type)){
                timeline.Width=1250;var handle=timeline.Handle;type.GetMethod("SetProject").Invoke(timeline,new[]{project});
                if(native){
                    using(var window=new Form{Text="DogSC · synthetic timeline benchmark",ShowInTaskbar=false,ClientSize=new Size(1250,timeline.Height+8)}){
                        window.Controls.Add(timeline);window.Show();Application.DoEvents();int paints=0;
                        timeline.Paint+=delegate{paints++;};
                        var samples=new List<double>();int first=timeline.Width*2/3;
                        for(int pass=0;pass<4;pass++){
                            var watch=Stopwatch.StartNew();for(int i=0;i<30;i++){
                                timeline.Invalidate(new Rectangle(first+i,0,14,timeline.Height));timeline.Update();
                            }watch.Stop();if(pass>0)samples.Add(watch.Elapsed.TotalMilliseconds);
                        }
                        if(paints!=120)throw new Exception("Expected 120 WM_PAINT events, received "+paints);
                        samples.Sort();Console.WriteLine("Native WinForms 1,550 cues, 30 WM_PAINT median "+samples[1].ToString("F1")+" ms");return 0;
                    }
                }
                if(dense && args[1]=="--dense-zoom")type.GetMethod("ZoomTo").Invoke(timeline,new object[]{32d});
                var rects=new List<Rectangle>();timeline.Invalidated+=delegate(object s,InvalidateEventArgs e){rects.Add(e.InvalidRect);};
                using(var incremental=new Bitmap(timeline.Width,timeline.Height,PixelFormat.Format24bppRgb)){
                    Draw(timeline,incremental,timeline.ClientRectangle);
                    if(dense){
                        Console.WriteLine("Initial full paint "+Hash(incremental));
                        var dirty=new Rectangle(timeline.Width*2/3,0,14,timeline.Height);var samples=new List<double>();
                        for(int pass=0;pass<4;pass++){
                            var sw=Stopwatch.StartNew();for(int i=0;i<30;i++)Draw(timeline,incremental,dirty);sw.Stop();
                            if(pass>0)samples.Add(sw.Elapsed.TotalMilliseconds);
                        }
                        samples.Sort();Console.WriteLine("1,550 subtitle blocks: 30 narrow playhead repaints median "+samples[1].ToString("F1")+" ms");
                        Console.WriteLine("Full paint "+Hash(incremental));
                    }
                    foreach(double t in dense?new double[]{.5,13,100,101,1200,552.75,1500,0}:new double[]{.5,1.7,2.89,3,6.4,6.8,10.3,35.3,45,45,.66}){
                        rects.Clear();type.GetMethod("SetPosition").Invoke(timeline,new object[]{t});
                        foreach(var r in rects)Draw(timeline,incremental,r);
                        using(var reference=new Bitmap(timeline.Width,timeline.Height,PixelFormat.Format24bppRgb)){
                            Draw(timeline,reference,timeline.ClientRectangle);
                            if(Hash(incremental)!=Hash(reference)){
                                int minX=timeline.Width,minY=timeline.Height,maxX=0,maxY=0,count=0;
                                for(int y=0;y<timeline.Height;y++)for(int x=0;x<timeline.Width;x++)if(incremental.GetPixel(x,y)!=reference.GetPixel(x,y)){
                                    minX=Math.Min(minX,x);minY=Math.Min(minY,y);maxX=Math.Max(maxX,x);maxY=Math.Max(maxY,y);count++;}
                                throw new Exception("dirty repaint differs at "+t+"s ("+String.Join(",",rects)+") in "+count+" pixels "+minX+","+minY+" to "+maxX+","+maxY);
                            }
                        }
                    }
                }
            }Console.WriteLine("PASS incremental timeline pixels match full repaint at playhead seeks and clip boundaries");return 0;
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException().Message);return 1;}
    }
}
