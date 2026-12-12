using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DogSC
{
    // Each painted frame carries a 16-bit counter. Decode the picture to distinguish
    // a real motion update from a duplicate frame bearing a new media timestamp.
    internal sealed class CaptureCadenceTest : Form {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);
        readonly Timer draw=new Timer{Interval=5};
        static bool syntheticAudio;
        int tick; readonly Stopwatch sourceClock=Stopwatch.StartNew(); readonly List<double> paints=new List<double>();
        CaptureCadenceTest(){
            Text="DogSC capture cadence test";DoubleBuffered=true;TopMost=true;
            StartPosition=FormStartPosition.CenterScreen; FormBorderStyle=FormBorderStyle.None;
            Size size=Screen.PrimaryScreen.WorkingArea.Size;
            ClientSize=new Size(Math.Min(1280,size.Width),Math.Min(720,size.Height));
            draw.Tick+=delegate{Invalidate();};Shown+=async delegate{await Measure();};
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);tick++;paints.Add(sourceClock.Elapsed.TotalSeconds);
            e.Graphics.Clear(Color.MidnightBlue);
            int x=(tick*8)%ClientSize.Width;
            e.Graphics.FillRectangle(Brushes.Coral,x,64,110,ClientSize.Height-64);
            for(int bit=0;bit<16;bit++)
                e.Graphics.FillRectangle((tick&(1<<bit))!=0?Brushes.White:Brushes.Black,bit*32,0,32,48);
        }
        async Task Measure(){
            string root=Path.Combine(Path.GetTempPath(),"DogSC-cadence-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            timeBeginPeriod(1);draw.Start();
            try{
                await Task.Delay(400);
                var clock=Stopwatch.StartNew();
                var p=new CapturePlan{Bounds=CaptureNative.ClientBounds(Handle),Encoder="自动",Fps=60,Pointer=false};
                using(var s=new CaptureSegment(p,Path.Combine(root,"0001"))){
                    await Task.Run(()=>s.Start());
                    if(syntheticAudio){
                        await Task.Run(()=>{
                            foreach(int rate in new[]{44100,48000}){
                                string path=Path.Combine(s.Folder,rate==44100?"mic.pcm":"system.pcm");
                                CaptureTools.Run("ffmpeg","-v error -f lavfi -i sine=frequency="+(rate==44100?440:260)+":sample_rate="+rate+":duration=24 -f s16le "+CaptureTools.Quote(path),false);
                                s.Audio.Add(new CaptureAudio(path,null,false){Format="s16le",Channels=1,Rate=rate,StartUtc=s.Main.StartUtc});
                            }
                            s.LiveAudio=CaptureLiveAudio.TryStart(s.Audio,s.Main.StartUtc,s.Folder);
                        });
                    }
                    var recording=Stopwatch.StartNew();int firstSteadyId=tick+1;
                    await Task.Delay(8000);int lastSteadyId=tick;var stop=Stopwatch.StartNew();await Task.Run(()=>s.Stop());recording.Stop();
                    if(syntheticAudio && s.EncodedAudio==null)throw new Exception("Live synthetic audio encoding failed");
                    long closeMs=stop.ElapsedMilliseconds;
                    var result=await Task.Run(()=>CaptureExport.Export(root,new List<CaptureSegment>{s}));stop.Stop();draw.Stop();
                    Console.WriteLine("stop to usable video={0}ms, capture close/probe={1}ms, save={2}ms, live synthetic audio={3}",stop.ElapsedMilliseconds,closeMs,stop.ElapsedMilliseconds-closeMs,syntheticAudio);
                    var raw=Path.Combine(root,"counter.raw");
                    CaptureTools.Run("ffmpeg","-v error -i "+CaptureTools.Quote(result)+
                        " -vf crop=512:32:0:0,scale=16:1:flags=area,format=gray -fps_mode passthrough -f rawvideo "+CaptureTools.Quote(raw),false);
                    byte[] frames=File.ReadAllBytes(raw);
                    int total=frames.Length/16;
                    // Measure the period between successful device startup and stop request.
                    int steadyFrames=0,changes=0,run=1,longest=1,previous=-1,heldId=-1;
                    var values=new HashSet<int>();
                    for(int i=0;i<total;i++) {
                        int id=0;for(int bit=0;bit<16;bit++)if(frames[i*16+bit]>128)id|=1<<bit;
                        if (id<firstSteadyId || id>lastSteadyId) continue;
                        steadyFrames++;
                        if(previous>=0 && previous!=id){changes++;run=1;}
                        else if(previous==id){run++;if(run>longest){longest=run;heldId=id;}}
                        previous=id;values.Add(id);
                    }
                    double seconds=steadyFrames/60.0,frequency=(changes+1)/seconds;
                    double worstSourceGap=0;
                    for(int id=firstSteadyId;id<lastSteadyId;id++)worstSourceGap=Math.Max(worstSourceGap,paints[id]-paints[id-1]);
                    Console.WriteLine(String.Format(CultureInfo.InvariantCulture,"source paints={0}, max application paint gap={1:F1}ms, worst held image ID={2}, capture start/stop IDs={3}/{4}",
                        lastSteadyId-firstSteadyId+1,worstSourceGap*1000,heldId,firstSteadyId,lastSteadyId));
                    Console.WriteLine(String.Format(CultureInfo.InvariantCulture,
                        "{0} / {1}, {2}x{3}, container frames={4}, duration={5:F3}s, post-ready wall={6:F3}s, total incl. first-run init/export={7:F3}s, interior frames={8}, distinct visual IDs={9}, actual visual changes/sec={10:F2}, longest held frame={11:F1}ms",
                        s.Method,p.Encoder,p.Bounds.Width,p.Bounds.Height,total,s.Duration,recording.Elapsed.TotalSeconds,clock.Elapsed.TotalSeconds,steadyFrames,values.Count,frequency,longest*1000.0/60));
                    if(seconds<7 || frequency<24 || longest>30)throw new Exception("Insufficient changing frames for this display and capture configuration.");
                }
            }catch(Exception ex){Console.Error.WriteLine(ex.Message);Environment.ExitCode=1;}
            finally{draw.Stop();timeEndPeriod(1);Close();
                string full=Path.GetFullPath(root);
                if(Path.GetDirectoryName(full).TrimEnd('\\').Equals(Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase) &&
                    Path.GetFileName(full).StartsWith("DogSC-cadence-",StringComparison.Ordinal))
                    try{Directory.Delete(full,true);}catch(IOException){}
            }
        }
        [STAThread] static void Main(string[] args){syntheticAudio=Array.IndexOf(args,"--synthetic-audio")>=0;Application.EnableVisualStyles();using(var test=new CaptureCadenceTest())Application.Run(test);}
    }
}

