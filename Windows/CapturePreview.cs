using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DogSC {
    internal sealed class CaptureMeterWave : Control {
        readonly Func<float> read;readonly bool dark;readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=90};
        readonly float[] levels=new float[40];
        internal CaptureMeterWave(Func<float> read,bool dark){this.read=read;this.dark=dark;DoubleBuffered=true;
            timer.Tick+=delegate{Array.Copy(levels,1,levels,0,levels.Length-1);levels[levels.Length-1]=this.read();Invalidate();};timer.Start();}
        protected override void OnPaint(PaintEventArgs e){e.Graphics.Clear(CaptureStyle.Well(dark));float cy=Height/2f;
            using(var bar=new Pen(dark?Color.FromArgb(78,212,142):Color.FromArgb(25,117,71),Math.Max(2,Width/120f)))
                for(int i=0;i<levels.Length;i++){float x=(i+.5f)*Width/levels.Length,y=(1+(float)Math.Sqrt(levels[i])*cy*.8f);e.Graphics.DrawLine(bar,x,cy-y,x,cy+y);}}
        protected override void Dispose(bool dispose){if(dispose)timer.Dispose();base.Dispose(dispose);}
    }
    internal sealed class CaptureCameraPreview : Control {
        readonly string name;Process child;Bitmap frame;string message="正在连接摄像头…";int pending;
        volatile bool closed;
        internal CaptureCameraPreview(string name){this.name=name;DoubleBuffered=true;AccessibleName="摄像头预览";BackColor=Color.FromArgb(28,28,27);}
        internal void Start(){
            try{var info=CaptureTools.Tool("ffmpeg","-nostdin -v error -f dshow -rtbufsize 48M -i "+CaptureTools.Quote("video="+name)+
                " -an -vf fps=8,scale=320:180:force_original_aspect_ratio=decrease,pad=320:180:-1:-1 -pix_fmt bgr24 -f rawvideo -");
                info.RedirectStandardOutput=true;child=Process.Start(info);var process=child;
                process.ErrorDataReceived+=delegate{};process.BeginErrorReadLine();Task.Run(()=>Read(process));}
            catch(Exception){message="无法连接摄像头";Invalidate();}
        }
        void Read(Process process){
            byte[] data=new byte[320*180*3];
            try{using(var stream=process.StandardOutput.BaseStream){while(!closed){
                int offset=0;while(offset<data.Length){int count=stream.Read(data,offset,data.Length-offset);if(count==0)return;offset+=count;}
                if(closed || Interlocked.CompareExchange(ref pending,1,0)!=0)continue;
                var image=new Bitmap(320,180,PixelFormat.Format24bppRgb);
                var bits=image.LockBits(new Rectangle(0,0,320,180),ImageLockMode.WriteOnly,PixelFormat.Format24bppRgb);
                try{Marshal.Copy(data,0,bits.Scan0,data.Length);}finally{image.UnlockBits(bits);}
                try{BeginInvoke(new Action(()=>{if(!closed){if(frame!=null)frame.Dispose();frame=image;Invalidate();}else image.Dispose();Interlocked.Exchange(ref pending,0);}));}
                catch(InvalidOperationException){image.Dispose();break;}
            }}}catch(IOException){}catch(InvalidOperationException){}finally{
                if(!closed && IsHandleCreated)try{BeginInvoke(new Action(()=>{if(!closed){message="摄像头未能提供预览";Invalidate();}}));}catch(InvalidOperationException){}
            }
        }
        protected override void OnPaint(PaintEventArgs e){e.Graphics.Clear(BackColor);
            if(frame!=null)e.Graphics.DrawImage(frame,ClientRectangle);else TextRenderer.DrawText(e.Graphics,message,Font,ClientRectangle,Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);}
        protected override void Dispose(bool disposing){if(disposing){closed=true;
            if(child!=null){try{if(!child.HasExited){child.Kill();child.WaitForExit(1500);}}catch(InvalidOperationException){}child.Dispose();child=null;}
            if(frame!=null){frame.Dispose();frame=null;}}base.Dispose(disposing);}
    }
}
