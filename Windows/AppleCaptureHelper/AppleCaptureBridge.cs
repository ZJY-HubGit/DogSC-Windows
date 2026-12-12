// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace DogSC
{
    internal static class AppleBridge
    {
        static volatile bool stopping;
        static void Progress(string text){Console.WriteLine(text.Replace("\r"," ").Replace("\n"," "));Console.Out.Flush();}
        static void Listen(){try{Console.ReadLine();}catch(IOException){}stopping=true;}
        static void AudioLoop(ulong session,AppleFrameWriter writer,Stopwatch clock)
        {
            byte[] packet=new byte[4096];ulong after=0;
            while(!stopping)
            {
                uint size=(uint)packet.Length;var info=new AppleNative.Packet {Size=AppleNative.Size<AppleNative.Packet>()};
                int r=AppleNative.im_session_copy_next_audio_packet(session,after,ref info,packet,ref size);
                if(r==-3 && size>packet.Length && size<16*1024*1024){packet=new byte[size];continue;}
                if(r!=0 || size==0 || info.Sequence<=after){Thread.Sleep(3);continue;}
                writer.Audio(packet,checked((int)size),info,clock.Elapsed.TotalSeconds,after!=0 && info.Sequence>after+1);
                after=info.Sequence;
            }
        }
        static void Record(ulong session,string dir,string output,int fps,bool audio)
        {
            var wait=Stopwatch.StartNew();uint w=0,h=0;
            long timestamp;
            while(!stopping && wait.Elapsed.TotalSeconds<55)
            {
                var s=AppleNative.GetStatus(session);
                if(s.State==7 || s.State==6)throw new InvalidOperationException(s.Message);
                if(s.Width>1 && s.Height>1 && AppleNative.im_session_get_latest_video_timestamp(session,out timestamp)==0 && timestamp!=0)
                {w=(s.Width+1)&~1u;h=(s.Height+1)&~1u;break;}
                Thread.Sleep(60);
            }
            if(w==0||h==0)throw new IOException(stopping?"录制已取消。":"未收到设备画面。请解锁设备、在手机上信任此电脑并检查 USB 驱动。");
            if((ulong)w*h>48*1024*1024)throw new InvalidDataException("设备报告的画面尺寸无效。");
            byte[] pixels=new byte[checked((int)((long)w*h*3/2))];
            using(var writer=new AppleFrameWriter(dir,(int)w,(int)h,fps))
            {
                var clock=Stopwatch.StartNew();Thread sound=null;string audioError=null,earlyEnd=null;
                long frame=0,lastVideoTime=-1;int nextStatus=0;
                try
                {
                    if(audio)
                    {
                        sound=new Thread(delegate(){try{AudioLoop(session,writer,clock);}catch(Exception ex){audioError=ex.Message;}}){IsBackground=true};sound.Start();
                    }
                    while(!stopping)
                    {
                        double now=clock.Elapsed.TotalSeconds;
                        if(now>=nextStatus)
                        {
                            var s=AppleNative.GetStatus(session);
                            if(s.State==6 || s.State==7) {earlyEnd=s.Message;break;}
                            Progress("录制中 "+TimeSpan.FromSeconds(now).ToString(@"hh\:mm\:ss")+"  "+w+"×"+h+"  "+fps+" FPS");nextStatus=(int)now+1;
                        }
                        long due=(long)(now*fps)+1;
                        if(due<=frame){Thread.Sleep(1);continue;}
                        if(frame>0 && due-frame>5*fps){earlyEnd="编码速度低于实时速度，请改用 30 FPS。";break;}
                        long current;int result=AppleNative.im_session_get_latest_video_timestamp(session,out current);
                        if(result==0 && current!=0 && current!=lastVideoTime)
                        {
                            var info=new AppleNative.Frame{Size=AppleNative.Size<AppleNative.Frame>()};uint size=(uint)pixels.Length;
                            result=AppleNative.im_session_copy_latest_video_frame_nv12(session,ref info,pixels,ref size,w,h);
                            if(result==0 && size==pixels.Length && info.Format==2)lastVideoTime=info.Time;
                        }
                        if(lastVideoTime<0){if(now>8)throw new IOException("无法读取第一帧。");Thread.Sleep(5);continue;}
                        writer.Video(pixels);frame++;
                    }
                }
                catch(Exception e){if(frame==0)throw;earlyEnd=e.Message;}
                finally {stopping=true;if(sound!=null)sound.Join();}
                if(frame==0)throw new IOException("没有录制画面。");
                Progress("正在保存录制…");
                bool withAudio=writer.Finish(output);
                if(earlyEnd!=null)Console.Error.WriteLine("录制已提前结束。"+earlyEnd);
                if(audioError!=null)Console.Error.WriteLine(audioError);
                else if(audio && !withAudio)Console.Error.WriteLine("设备没有提供音频包，本次保存了视频轨。");
            }
        }
        static void Capture(string[] args)
        {
            if(args.Length!=5 || (args[2]!="30" && args[2]!="60"))throw new ArgumentException("录制参数无效。");
            string output=Path.GetFullPath(args[4]);string dir=Path.Combine(Path.GetDirectoryName(output),".dogsc-usb-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);bool complete=false;
            var listener=new Thread(Listen){IsBackground=true};listener.Start();
            try
            {
                var opt=new AppleNative.Options {Size=AppleNative.Size<AppleNative.Options>(),Version=18,Fps=uint.Parse(args[2]),Volume=1,Color=1};
                Progress("正在连接已选择的 USB 设备…");
                ulong session;AppleNative.Check(AppleNative.im_session_create(args[1],ref opt,out session));
                try{Record(session,dir,output,int.Parse(args[2]),args[3]=="audio");complete=true;}
                finally
                {
                    try {int r=AppleNative.im_session_stop(session);if(r!=0)Console.Error.WriteLine("设备关闭："+AppleNative.Error(r));}
                    finally {AppleNative.im_session_destroy(session);}
                }
            }
            finally
            {
                if(complete || !File.Exists(Path.Combine(dir,"video.mkv")))try{Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}
                else Console.Error.WriteLine("未完成的视频片段保留在 "+dir);
            }
        }
        public static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding=new UTF8Encoding(false);
                if(AppleNative.im_api_version()!=18)throw new InvalidOperationException("USB 核心版本不匹配，需要 iPhoneMirror 1.8.3。");
                AppleNative.Check(AppleNative.im_initialize());
                try
                {
                    if(args.Length==1 && args[0]=="list")
                    {
                        var list=AppleNative.Devices().Where(d=>d.Usb!=0 && !String.IsNullOrWhiteSpace(d.Udid)).Select(d=>new {Id=d.Udid,Name=String.IsNullOrWhiteSpace(d.Name)?d.Product:d.Name,Status=d.Status,OS=d.OS}).ToArray();
                        Progress(new JavaScriptSerializer().Serialize(list));
                    }
                    else if(args.Length>0 && args[0]=="record")Capture(args);
                    else throw new ArgumentException("需要 list 或 record 参数。");
                }
                finally{AppleNative.im_shutdown();}
                return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex.GetBaseException().Message);return 1;}
        }
    }
}
