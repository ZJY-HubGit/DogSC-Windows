using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace DogSC
{
    internal static class VerifyCaptureSave
    {
        static string root,video,matroska;
        const int Seconds=24;
        static string Q(string x){return CaptureTools.Quote(x);}
        static void FF(string args){CaptureTools.Run("ffmpeg","-hide_banner -v error -y "+args,false);}
        static void Check(bool ok,string msg){if(!ok)throw new InvalidDataException(msg);}
        static string Session(string name){string dir=Path.Combine(root,name);Directory.CreateDirectory(dir);return dir;}
        static CaptureSegment Segment(string session,int index,string source,double start){
            var s=new CaptureSegment(new CapturePlan{Title="台灣 test",Fps=30},Path.Combine(session,index.ToString("D4")));
            string path=Path.Combine(s.Folder,"main"+Path.GetExtension(source));File.Copy(source,path);
            s.Main=new CaptureVideo(path){StartUtc=start};s.Duration=CaptureTools.Duration(path);s.Markers.Add(start+.25);
            File.WriteAllLines(Path.Combine(s.Folder,"trace.csv"),new[]{CaptureTools.Number(start+.12)+",0.5,0.5,1","damaged line"});return s;
        }
        static CaptureAudio Tone(CaptureSegment seg,string name,int rate,double offset,double pitch){
            var a=new CaptureAudio(Path.Combine(seg.Folder,name+".pcm"),null,false){StartUtc=seg.Main.StartUtc+offset,Rate=rate,Channels=1,Format="s16le"};
            using(var writer=new BinaryWriter(File.Create(a.Path))){
                for(int n=0;n<(Seconds+2)*rate;n++){
                    double t=n/(double)rate+offset;
                    double gate=t%2.0;
                    writer.Write((short)(gate>=.60 && gate<.79?8192*Math.Sin(2*Math.PI*pitch*t):0));
                }
            }
            seg.Audio.Add(a);return a;
        }
        static string Export(string dir,params CaptureSegment[] parts){return CaptureExport.Export(dir,parts.ToList());}
        static void Duration(string file,double d){Check(Math.Abs(CaptureTools.Duration(file)-d)<.06,"Unexpected media duration: "+file);}
        static byte[] DecodeAudio(string path){
            string samples=Path.Combine(root,Guid.NewGuid().ToString("N")+".pcm");
            FF("-i "+Q(path)+" -map 0:a -ac 1 -ar 48000 -f s16le "+Q(samples));
            return File.ReadAllBytes(samples);
        }
        static void CheckAudio(string path,double boundary=0){
            byte[] bytes=DecodeAudio(path);const int rate=48000;
            foreach(double time in new[]{.60,4.60,20.60}.Select(x=>x+boundary)){
                int p=(int)((time-.12)*rate),end=(int)((time+.05)*rate);
                while(p<end && Math.Abs((int)BitConverter.ToInt16(bytes,p*2))<300)p++;
                Check(Math.Abs(p/(double)rate-time)<.005,"AAC onset offset at "+time+": "+(p/(double)rate-time));
            }
        }
        static void NoAudio(){
            string dir=Session("direct");using(var s=Segment(dir,1,video,10000)){
                byte[] expected=File.ReadAllBytes(s.Main.File);
                string baseline=Path.Combine(root,"old-part.mp4"),final=Path.Combine(root,"old-result.mp4");
                var watch=Stopwatch.StartNew();
                FF("-i "+Q(matroska)+" -map 0:v:0 -c:v copy "+Q(baseline));
                FF("-i "+Q(baseline)+" -map 0 -c copy -movflags +faststart "+Q(final));
                long previous=watch.ElapsedMilliseconds;watch.Restart();string result=Export(dir,s);watch.Stop();
                Duration(result,Seconds);Check(expected.SequenceEqual(File.ReadAllBytes(result)),"Direct path rewrote the recorded video");
                Console.WriteLine("24s 1280x720/30 video only: old remuxes={0}ms, direct publish={1}ms, bytes={2}",previous,watch.ElapsedMilliseconds,expected.Length);
            }
        }
        static void Audio(){
            string dir=Session("audio");double start=CaptureAudio.UtcNow()-Seconds-4;
            using(var s=Segment(dir,1,matroska,start)){
                Tone(s,"mic",44100,-.2,440);Tone(s,"system",48000,.115,260);
                s.LiveAudio=CaptureLiveAudio.TryStart(s.Audio,start,s.Folder);Check(s.LiveAudio!=null,"Failed to start live encoder");
                // Let the mirror process audio already captured before Stop, as during a recording.
                Thread.Sleep(1500);
                string reference=Path.Combine(root,"reference.mp4"),oldFinal=Path.Combine(root,"old-mixed.mp4");
                var watch=Stopwatch.StartNew();s.PrepareMain(reference,CancellationToken.None);FF("-i "+Q(reference)+" -map 0 -c copy -movflags +faststart "+Q(oldFinal));long baseline=watch.ElapsedMilliseconds;
                watch.Restart();s.Stop();Check(s.EncodedAudio!=null,"Live encoder fell back");string result=Export(dir,s);watch.Stop();
                Duration(result,Seconds);CheckAudio(result);CheckAudio(reference);
                byte[] l=DecodeAudio(reference),r=DecodeAudio(result);
                double lr=0,ll=0,rr=0;
                for(int i=0;i+1<Math.Min(l.Length,r.Length);i+=2){
                    double x=BitConverter.ToInt16(l,i),y=BitConverter.ToInt16(r,i);ll+=x*x;rr+=y*y;lr+=x*y;
                }
                double correlation=lr/Math.Sqrt(ll*rr);
                Check(correlation>.99,"Live mic/system mix differs from (or slips against) the offline reference: "+correlation);
                Console.WriteLine("Decoded dual-track reference correlation={0:F5}",correlation);
                Console.WriteLine("24s mic+system: old offline mix+two muxes={0}ms, live finish+single mux incl duration probe={1}ms",baseline,watch.ElapsedMilliseconds);
            }
            dir=Session("abort-live");using(var s=Segment(dir,1,matroska,CaptureAudio.UtcNow())){
                var a=Tone(s,"mic",44100,0,440);
                s.LiveAudio=CaptureLiveAudio.TryStart(s.Audio,s.Main.StartUtc,s.Folder);
                Check(s.LiveAudio!=null,"Cannot start abort test");
                Thread.Sleep(50);var stop=Stopwatch.StartNew();s.LiveAudio.Dispose();s.LiveAudio=null;
                Check(stop.ElapsedMilliseconds<2500 && File.Exists(a.Path) && File.Exists(s.Main.File),"Live abort lost input or left a blocked pipe");
                Console.WriteLine("Aborted active live mix in {0}ms; original microphone and video available",stop.ElapsedMilliseconds);
            }
            dir=Session("retry");using(var s=Segment(dir,1,matroska,start)){
                Tone(s,"mic",48000,0,300);s.EncodedAudio=Path.Combine(s.Folder,"missing.m4a");
                string collision=Path.Combine(dir,"台灣 test.mp4");File.WriteAllText(collision,"existing");
                try{Export(dir,s);throw new Exception("Clobbered destination");}catch(IOException){}
                Check(File.ReadAllText(collision)=="existing" && File.Exists(s.Main.File) && File.Exists(s.Audio[0].Path) && !File.Exists(Path.ChangeExtension(collision,".markers.txt")),"Failed publication lost raw input or left partial sidecars");
                File.Delete(collision);
                using(var cancel=new CancellationTokenSource()){cancel.Cancel();try{CaptureExport.Export(dir,new List<CaptureSegment>{s},cancel.Token);throw new Exception("Expected cancellation");}catch(OperationCanceledException){}}
                Check(!Directory.EnumerateDirectories(dir,".dogsc-pending-*").Any(),"Pending files left behind");
                string result=Export(dir,s);CheckAudio(result);Duration(result,Seconds);
            }
        }
        static void Camera(){
            string dir=Session("camera");using(var s=Segment(dir,1,video,2000)){
                string cam=Path.Combine(s.Folder,"camera.mkv");File.Copy(matroska,cam);s.Duration=6;s.Camera=new CaptureVideo(cam){StartUtc=1999.47};
                string copy=Path.Combine(root,"cam-copy.mp4"),encoded=Path.Combine(root,"cam-enc.mp4");
                var watch=Stopwatch.StartNew();s.PrepareCamera(encoded,false,CancellationToken.None);long old=watch.ElapsedMilliseconds;
                watch.Restart();s.PrepareCamera(copy,true,CancellationToken.None);watch.Stop();Duration(copy,6);
                string hashArgs=" -frames:v 1 -map 0:v -f hash -";
                string a=CaptureTools.Run("ffmpeg","-v error -ss 0.53 -i "+Q(cam)+hashArgs,true),b=CaptureTools.Run("ffmpeg","-v error -i "+Q(copy)+hashArgs,true);
                Check(a==b,"Camera edit list showed the wrong frame");
                Console.WriteLine("6s trimmed camera: prior full encode={0}ms, exact-frame stream copy including coverage probe={1}ms",old,watch.ElapsedMilliseconds);
                s.Camera.StartUtc=2001;
                string pad=Path.Combine(root,"cam-pad.mp4");s.PrepareCamera(pad,true,CancellationToken.None);Duration(pad,6);
            }
        }
        static void Paused(){
            string dir=Session("paused");using(var a=Segment(dir,1,matroska,1000))using(var b=Segment(dir,2,matroska,3000)){
                Tone(a,"mic",48000,0,400);Tone(b,"mic",48000,0,600);
                string file=Export(dir,a,b);Duration(file,2*Seconds);CheckAudio(file);CheckAudio(file,Seconds);
                string[] marks=File.ReadAllLines(Path.ChangeExtension(file,".markers.txt"));Check(marks.SequenceEqual(new[]{"0.25","24.25"}),"Bad joined marker times");
                var trace=File.ReadAllLines(Path.ChangeExtension(file,".cursor.csv"));Check(trace.Length==3 && trace[2].StartsWith("24.12,"),"Bad joined cursor time");
            }
        }
        static void RecoveryAndFormats(){
            foreach(string format in new[]{"HEVC","ProRes"}){
                string dir=Session(format);
                string ext=format=="ProRes"?".mov":".mp4";
                using(var seg=new CaptureSegment(new CapturePlan{Codec=format},Path.Combine(dir,"0001"))){
                    seg.Main=new CaptureVideo(Path.Combine(seg.Folder,"main"+ext));
                    seg.Main.Start("-f lavfi -i testsrc2=s=320x180:r=30:d=1",30,"软件 H.264",format);
                    seg.Main.Finish();seg.Duration=seg.Main.RecordedDuration();
                    string file=Export(dir,seg);
                    string codec=CaptureTools.Run("ffprobe","-v error -select_streams v -show_entries stream=codec_name -of csv=p=0 "+Q(file),true).Trim();
                    Check(codec==(format=="HEVC"?"hevc":"prores"),"Direct recording changed codec");
                    Duration(file,1);Check(Math.Abs(seg.Duration-1)<.001,"Bad CFR duration for "+format);
                }
            }
            string capture=Path.Combine(root,"interrupted.mp4");
            using(var v=new CaptureVideo(capture)){
                v.Start("-re -f lavfi -i testsrc2=s=320x180:r=30",30,"软件 H.264");
                v.WaitReady();Thread.Sleep(3800);v.Process.Kill();v.Process.WaitForExit();
            }
            double saved=CaptureTools.Duration(capture);Check(saved>=1.9,"Interrupted MP4 lost already completed fragments");
            FF("-i "+Q(capture)+" -frames:v 1 -f null -");
            Console.WriteLine("HEVC/ProRes finalized OK; recovered {0:F2}s after abrupt capture termination",saved);
        }
        static int Main(string[] args){
            try{
                root=args[0];video=Path.Combine(root,"capture.mp4");matroska=Path.Combine(root,"capture.mkv");
                FF("-f lavfi -i testsrc2=s=1280x720:r=30:d="+Seconds+" -c:v libx264 -preset ultrafast -tune zerolatency -crf 21 -g 60 -movflags +hybrid_fragmented+frag_keyframe -frag_duration 2000000 "+Q(video));
                FF("-i "+Q(video)+" -map 0:v -c copy "+Q(matroska));
                NoAudio();Audio();Camera();Paused();RecoveryAndFormats();Console.WriteLine("PASS capture save, aligned audio, camera, pause, cancellation, recovery");return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
