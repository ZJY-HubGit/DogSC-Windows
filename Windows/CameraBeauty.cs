using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.FaceAnalysis;
using Windows.Storage.Streams;

namespace DogSC
{
    // Shared analysis for the capture preview, editor and export. Windows supplies face boxes.
    // Within each box the darkest local features anchor the eye/brow and lip protection.
    internal sealed class CameraFaceMask
    {
        sealed class Track { public RectangleF Box; public PointF[] Features; public double Seen; public bool Matched; }
        readonly List<Track> tracks = new List<Track>();
        FaceDetector detector;
        double previousTime = -1;

        static T Wait<T>(IAsyncOperation<T> operation)
        {
            try {
                while (operation.Status == AsyncStatus.Started) Thread.Sleep(1);
                return operation.GetResults();
            } finally { operation.Close(); }
        }

        internal byte[] Detect(byte[] gray, int width, int height, double time)
        {
            if (detector == null) {
                if (!FaceDetector.IsSupported) throw new NotSupportedException("此 Windows 环境未提供人脸检测组件，无法启用摄像头美颜。");
                detector = Wait(FaceDetector.CreateAsync());
            }
            var boxes = new List<RectangleF>();
            using (var bitmap = new SoftwareBitmap(BitmapPixelFormat.Gray8, width, height))
            using (var writer = new DataWriter()) {
                writer.WriteBytes(gray);
                bitmap.CopyFromBuffer(writer.DetachBuffer());
                foreach (var face in Wait(detector.DetectFacesAsync(bitmap))) {
                    var b = face.FaceBox; boxes.Add(new RectangleF(b.X, b.Y, b.Width, b.Height));
                }
            }
            return Geometry(gray, width, height, time, boxes);
        }

        static RectangleF Approach(RectangleF from, RectangleF to, float alpha)
        {
            return new RectangleF(from.X+(to.X-from.X)*alpha,from.Y+(to.Y-from.Y)*alpha,
                from.Width+(to.Width-from.Width)*alpha,from.Height+(to.Height-from.Height)*alpha);
        }

        static PointF Feature(byte[] gray, int width, int height, RectangleF face, float cx, float cy, float rx, float ry)
        {
            int x0=Math.Max(0,(int)(face.X+(cx-rx)*face.Width)), x1=Math.Min(width,(int)(face.X+(cx+rx)*face.Width)+1);
            int y0=Math.Max(0,(int)(face.Y+(cy-ry)*face.Height)), y1=Math.Min(height,(int)(face.Y+(cy+ry)*face.Height)+1);
            double mean=0;
            for(int y=y0;y<y1;y++) for(int x=x0;x<x1;x++) mean+=gray[y*width+x];
            mean/=Math.Max(1,(x1-x0)*(y1-y0));
            double sx=0,sy=0,mass=0;
            for(int y=y0;y<y1;y++) for(int x=x0;x<x1;x++) {
                double w=Math.Max(0,mean-gray[y*width+x]);w*=w;mass+=w;sx+=w*x;sy+=w*y;
            }
            if(mass<1)return new PointF(cx,cy);
            return new PointF((float)((sx/mass-face.X)/face.Width),(float)((sy/mass-face.Y)/face.Height));
        }

        internal static double Ramp(double lo,double hi,double x)
        {
            double p=Math.Max(0,Math.Min(1,(x-lo)/(hi-lo)));return p*p*(3-2*p);
        }

        internal static double Skin(double r,double g,double b)
        {
            double cb=.5-.168736*r-.331264*g+.5*b,cr=.5+.5*r-.418688*g-.081312*b;
            return Ramp(.25,.32,cb)*(1-Ramp(.53,.60,cb))*Ramp(.50,.55,cr)*(1-Ramp(.78,.86,cr));
        }

        internal byte[] Geometry(byte[] gray,int width,int height,double time,IEnumerable<RectangleF> boxes)
        {
            if(time<previousTime || time-previousTime>.35)tracks.Clear();
            float alpha=(float)(1-Math.Exp(-Math.Max(.015,time-previousTime)/.075));
            previousTime=time;
            foreach(var t in tracks)t.Matched=false;
            foreach(var face in boxes) {
                if(face.Width<2 || face.Height<2)continue;
                var features=new[]{Feature(gray,width,height,face,.30f,.37f,.16f,.10f),
                    Feature(gray,width,height,face,.70f,.37f,.16f,.10f),Feature(gray,width,height,face,.5f,.76f,.19f,.09f)};
                Track best=null;double bestDistance=.75;
                foreach(var candidate in tracks) {
                    if(candidate.Matched)continue;
                    var b=candidate.Box;double dx=(b.X+b.Width/2)-(face.X+face.Width/2),dy=(b.Y+b.Height/2)-(face.Y+face.Height/2);
                    double distance=Math.Sqrt(dx*dx+dy*dy)/Math.Max(face.Width,b.Width)+.3*Math.Abs(Math.Log(b.Width/face.Width));
                    if(distance<bestDistance){best=candidate;bestDistance=distance;}
                }
                if(best==null){best=new Track{Box=face,Features=features};tracks.Add(best);}
                else {
                    best.Box=Approach(best.Box,face,alpha);
                    for(int i=0;i<features.Length;i++)best.Features[i]=new PointF(best.Features[i].X+(features[i].X-best.Features[i].X)*alpha,
                        best.Features[i].Y+(features[i].Y-best.Features[i].Y)*alpha);
                }
                best.Seen=time;best.Matched=true;
            }
            tracks.RemoveAll(t=>time-t.Seen>.7);
            var result=new byte[width*height];
            foreach(var track in tracks) {
                var f=track.Box;double opacity=1-Ramp(.4,.7,time-track.Seen);
                for(int y=Math.Max(0,(int)f.Top);y<Math.Min(height,(int)Math.Ceiling(f.Bottom));y++)
                for(int x=Math.Max(0,(int)f.Left);x<Math.Min(width,(int)Math.Ceiling(f.Right));x++) {
                    double u=(x+.5-f.X)/f.Width,v=(y+.5-f.Y)/f.Height,ex=(u-.5)/.46,ey=(v-.5)/.5;
                    double mask=(1-Ramp(.88,1,ex*ex+ey*ey))*opacity;
                    for(int i=0;i<3 && mask>0;i++) {
                        var p=track.Features[i];double dx=(u-p.X)/(i==2?.205:.16),dy=(v-p.Y)/(i==2?.085:.105);
                        mask*=Ramp(.7,1.25,dx*dx+dy*dy);
                    }
                    result[y*width+x]=Math.Max(result[y*width+x],(byte)Math.Round(mask*255));
                }
            }
            return result;
        }
    }
}
