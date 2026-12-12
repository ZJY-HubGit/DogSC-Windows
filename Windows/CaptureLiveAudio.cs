using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;

namespace DogSC
{
    // Mirror the original PCM from disk. No device callback depends on the speed or
    // availability of this encoder; the save path can always mix the original files.
    internal sealed class CaptureLiveAudio : IDisposable
    {
        readonly List<NamedPipeServerStream> pipes=new List<NamedPipeServerStream>();
        readonly List<Thread> feeders=new List<Thread>();
        readonly string output;
        readonly double start;
        Process encoder;
        volatile bool stopping, failed;
        long finalDurationTicks=-1;
        CaptureLiveAudio(double start,string folder){this.start=start;output=Path.Combine(folder,"live.m4a");}
        internal static CaptureLiveAudio TryStart(List<CaptureAudio> sources,double videoStart,string folder){
            var job=new CaptureLiveAudio(videoStart,folder);
            try{job.Start(sources);return job;}
            catch(Exception){job.Dispose();return null;}
        }
        void Start(List<CaptureAudio> sources){
            string args="-nostdin -hide_banner -loglevel error -y";
            var labels=new List<string>();var filters=new List<string>();
            for(int i=0;i<sources.Count;i++){
                string name="DogSC-audio-"+Guid.NewGuid().ToString("N");
                var pipe=new NamedPipeServerStream(name,PipeDirection.Out,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
                pipes.Add(pipe);
                var a=sources[i];
                args+=" -thread_queue_size 32 -f "+a.Format+" -ar "+a.Rate+" -ac "+a.Channels+" -probesize 32 -analyzeduration 0 -i "+CaptureTools.Quote(@"\\.\pipe\"+name);
                labels.Add("[a"+i+"]");
                filters.Add("["+i+":a]aresample=48000,aformat=channel_layouts=stereo"+labels[i]);
                feeders.Add(new Thread(()=>Feed(pipe,a)){IsBackground=true,Priority=ThreadPriority.BelowNormal});
            }
            filters.Add(String.Concat(labels)+(sources.Count==1?"anull":"amix=inputs="+sources.Count+":normalize=0,alimiter=limit=0.95:latency=1")+"[mix]");
            args+=" -filter_complex_threads 1 -filter_complex "+CaptureTools.Quote(String.Join(";",filters))+" -map \"[mix]\" -c:a aac -threads:a 1 -b:a 192k "+CaptureTools.Quote(output);
            encoder=new Process{StartInfo=CaptureTools.Tool("ffmpeg",args)};
            encoder.Start();encoder.BeginErrorReadLine();
            try{encoder.PriorityClass=ProcessPriorityClass.BelowNormal;}catch(System.ComponentModel.Win32Exception){}
            foreach(var thread in feeders)thread.Start();
        }
        void Feed(NamedPipeServerStream pipe,CaptureAudio source){
            try{
                pipe.WaitForConnection();
                int bytesPerSample=source.Format=="s16le"?2:source.Format=="s24le"?3:4;
                int frameSize=bytesPerSample*source.Channels;
                byte[] buffer=new byte[Math.Max(1,32768/frameSize)*frameSize],zeros=new byte[buffer.Length];
                long sourceOffset=(long)Math.Round((start-source.StartUtc)*source.Rate);
                long supplied=0;
                using(var input=new FileStream(source.Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite,32768)){
                    input.Position=Math.Max(0,sourceOffset)*frameSize;
                    while(!stopping){
                        long ticks=Interlocked.Read(ref finalDurationTicks);
                        bool final=ticks>=0;
                        long limit=final?(long)Math.Round(ticks*(double)source.Rate/TimeSpan.TicksPerSecond):
                            (long)(Math.Max(0,CaptureAudio.UtcNow()-start-0.5)*source.Rate);
                        if(final && supplied>=limit)break;
                        int count=(int)Math.Min(buffer.Length/frameSize,Math.Max(0,limit-supplied))*frameSize;
                        if(count==0){Thread.Sleep(30);continue;}
                        byte[] data=buffer;
                        if(supplied < -sourceOffset){
                            count=(int)Math.Min(count,(-sourceOffset-supplied)*frameSize);data=zeros;
                        }else{
                            int available=(int)Math.Min(count,Math.Max(0,input.Length-input.Position)/frameSize*frameSize);
                            if(available>0){
                                count=input.Read(buffer,0,available);
                                if(count%frameSize!=0)throw new IOException("音频设备数据不完整。");
                            }else if(final){data=zeros;}
                            else{Thread.Sleep(30);continue;}
                        }
                        if(count>0){pipe.Write(data,0,count);supplied+=count/frameSize;}
                    }
                }
            }catch(Exception){failed=true;}
            finally{pipe.Dispose();}
        }
        internal string Complete(double duration){
            if(failed)return null;
            Interlocked.Exchange(ref finalDurationTicks,(long)Math.Round(duration*TimeSpan.TicksPerSecond));
            if(!encoder.WaitForExit(3500) || encoder.ExitCode!=0 || failed || !File.Exists(output))return null;
            encoder.WaitForExit();
            return output;
        }
        public void Dispose(){
            stopping=true;
            if(encoder!=null)try{if(!encoder.HasExited){encoder.Kill();encoder.WaitForExit();}}catch(InvalidOperationException){}
            foreach(var pipe in pipes)pipe.Dispose();
            foreach(var thread in feeders)if(thread.IsAlive)thread.Join(1000);
            if(encoder!=null){encoder.Dispose();encoder=null;}
        }
    }
}
