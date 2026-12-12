// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace DogSC
{
    internal sealed class AppleFrameWriter : IDisposable
    {
        readonly string working;readonly int fps;Process video;Stream input;FileStream pcm;readonly StringBuilder errors=new StringBuilder();
        int bits, channels,rate; long writtenFrames;
        static string N(double x){return x.ToString("0.########",CultureInfo.InvariantCulture);}
        static ProcessStartInfo FF(string dir,string args)
        {
            string path=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","ffmpeg.exe"));
            if(!File.Exists(path))throw new FileNotFoundException("需要同一 DogSC 文件夹中的 ffmpeg.exe。",path);
            return new ProcessStartInfo(path,"-hide_banner -loglevel error -nostdin -y "+args){WorkingDirectory=dir,CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,StandardErrorEncoding=Encoding.UTF8};
        }
        internal AppleFrameWriter(string dir,int width,int height,int fps)
        {
            working=dir;this.fps=fps;
            var start=FF(dir,"-f rawvideo -pix_fmt nv12 -video_size "+width+"x"+height+" -framerate "+fps+" -i pipe:0 -vf scale=in_range=full:out_range=tv -colorspace bt709 -color_primaries bt709 -color_trc bt709 -c:v libx264 -preset ultrafast -crf 17 -pix_fmt yuv420p video.mkv");
            start.RedirectStandardInput=true; video=new Process{StartInfo=start};video.ErrorDataReceived+=delegate(object s,DataReceivedEventArgs e){if(e.Data!=null)lock(errors){if(errors.Length>4000)errors.Remove(0,1700);errors.AppendLine(e.Data);}};
            video.Start();video.BeginErrorReadLine();input=video.StandardInput.BaseStream;
        }
        internal void Video(byte[] frame){input.Write(frame,0,frame.Length);writtenFrames++;}
        internal void Audio(byte[] data,int bytes,AppleNative.Packet p,double receivedAt,bool discontinuity)
        {
            if(p.Rate<8000 || p.Rate>192000 || p.Channels<1 || p.Channels>8 || (p.Bits!=16 && p.Bits!=24 && p.Bits!=32)) throw new InvalidDataException("手机音频的 PCM 格式不受支持。");
            if(pcm==null) {bits=p.Bits;channels=p.Channels;rate=(int)p.Rate;pcm=File.Create(Path.Combine(working,"device.pcm")); discontinuity=true;}
            if(bits!=p.Bits || channels!=p.Channels || rate!=p.Rate)throw new InvalidDataException("录制过程中手机音频格式发生变化。");
            int alignment=channels*bits/8;
            if(bytes%alignment!=0)throw new InvalidDataException("手机音频包长度无效。");
            if(discontinuity)
            {
                long start=Math.Max(0,(long)Math.Round(receivedAt*rate)*alignment-bytes);
                if(start>pcm.Position) {pcm.SetLength(start);pcm.Position=start;}
            }
            pcm.Write(data,0,bytes);
        }
        internal bool Finish(string output)
        {
            input.Close();input=null;video.WaitForExit();if(video.ExitCode!=0)throw new IOException("手机画面编码失败。"+errors);
            if(writtenFrames==0)throw new IOException("没有收到画面。");
            bool hasAudio=pcm!=null && pcm.Length>0; if(pcm!=null){pcm.Dispose();pcm=null;}
            string args="-i video.mkv "+(hasAudio?"-f s"+bits+"le -ar "+rate+" -ac "+channels+" -i device.pcm -map 0:v -map 1:a -c:a aac -b:a 192k -af apad ":"-map 0:v ")+
                "-c:v copy -t "+N(writtenFrames/(double)fps)+" -movflags +faststart completed.mp4";
            using(var merge=Process.Start(FF(working,args)))
            {
                string e=merge.StandardError.ReadToEnd();merge.WaitForExit();if(merge.ExitCode!=0)throw new IOException("合并设备音视频失败。"+e);
            }
            string result=Path.Combine(working,"completed.mp4");
            if(File.Exists(output))File.Replace(result,output,null);else File.Move(result,output);
            return hasAudio;
        }
        public void Dispose()
        {
            if(pcm!=null)pcm.Dispose();
            if(input!=null)try{input.Close();}catch(IOException){}
            if(video!=null){if(!video.HasExited && !video.WaitForExit(1500)){video.Kill();video.WaitForExit();}video.Dispose();}
        }
    }
}
